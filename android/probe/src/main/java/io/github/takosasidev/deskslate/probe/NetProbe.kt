// ネットの測り方の調べ(追補5 Phase 0 の §8.2): Wi-Fi に結びつけたソケットで、接続(tcp)と名前の問い合わせ(dns)ができるか、Wi-Fi が切れた時に別の道で届いてしまわないか、ping を実行できるか。
// 相手は、端末が知っているルーターと DNS、画面に入れた物だけ。DNS の答えの中身は出さない(届いたかと時間だけ。追補5 INV-5)。
package io.github.takosasidev.deskslate.probe

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.security.SecureRandom

/** DNS の問い合わせ 1 つ(A だけ)と、答えの見分け。単体テストから同じ物を呼ぶ。 */
object Dns {
    fun query(id: Int, name: String): ByteArray {
        val out = ByteArrayOutputStream()
        fun u16(v: Int) { out.write(v shr 8 and 0xFF); out.write(v and 0xFF) }
        u16(id)
        u16(0x0100) // 再帰を頼む
        u16(1); u16(0); u16(0); u16(0)
        for (label in name.trim('.').split('.')) {
            val b = label.toByteArray(Charsets.US_ASCII)
            require(b.size in 1..63) { "名前の形が違う" }
            out.write(b.size)
            out.write(b)
        }
        out.write(0)
        u16(1); u16(1) // A、IN
        return out.toByteArray()
    }

    /** 同じ ID の答えか(RCODE は問わない)。 */
    fun answers(id: Int, reply: ByteArray, length: Int): Boolean =
        length >= 12 && (reply[0].toInt() and 0xFF shl 8 or (reply[1].toInt() and 0xFF)) == id && reply[2].toInt() and 0x80 != 0
}

class NetProbe(context: Context, private val log: (String) -> Unit) {
    private companion object {
        const val TIMEOUT_MS = 1500
        val PORTS = listOf(53, 80, 443)
    }

    private val manager = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager

    /** 前に見た Wi-Fi(切った後に、結びつけがどう失敗するかを見る)。 */
    private var known: Network? = null
    private var hosts = emptyList<Pair<String, Int>>()
    private var servers = emptyList<String>()

    /** 画面の外の糸で呼ぶ。[extra] は「host:port」の並び、[name] は DNS で聞く名前。 */
    fun run(extra: List<Pair<String, Int>>, name: String) {
        @Suppress("DEPRECATION") // 今つながっている物を一度に見るだけ。代わりの登録の口は、届くのを待つ物しかない
        val all = manager.allNetworks.toList()
        log("ネットワークの数: ${all.size}")
        for (n in all) log("ネットワーク $n: ${kind(n)} / ${describe(manager.getLinkProperties(n))}")
        val wifi = all.firstOrNull { manager.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true }
        if (wifi != null) {
            known = wifi
            val link = manager.getLinkProperties(wifi)
            hosts = gateway(link)?.let { g -> PORTS.map { g to it } }.orEmpty()
            servers = link?.dnsServers.orEmpty().filterIsInstance<Inet4Address>().mapNotNull { it.hostAddress }
        }
        val targets = hosts + extra
        if (targets.isEmpty() && servers.isEmpty()) {
            log("Wi-Fi が無く、相手も分からない。Wi-Fi につないでから 1 回測り、その後 Wi-Fi を切ってもう 1 回測ってください")
            return
        }
        if (wifi == null) log("Wi-Fi が無い。前に見た相手で、別の道から届いてしまわないかを見る")
        measure(if (wifi != null) "Wi-Fi に結ぶ" else "切れた Wi-Fi に結ぶ", known, targets, name)
        measure("結ばない", null, targets, name)
        ping(targets.firstOrNull()?.first ?: servers.first())
    }

    private fun measure(how: String, network: Network?, targets: List<Pair<String, Int>>, name: String) {
        for ((host, port) in targets) log("$how tcp $host:$port: ${tcp(network, host, port)}")
        for (s in servers) log("$how dns $s: ${dns(network, s, name)}")
    }

    private fun tcp(network: Network?, host: String, port: Int): String = timed {
        Socket().use { s ->
            network?.bindSocket(s)
            // 名前は、結んだネットワークの DNS で引く
            s.connect(InetSocketAddress(network?.getByName(host) ?: InetAddress.getByName(host), port), TIMEOUT_MS)
            "届いた(自分の側 ${s.localAddress.hostAddress})"
        }
    }

    private fun dns(network: Network?, server: String, name: String): String = timed {
        DatagramSocket().use { s ->
            network?.bindSocket(s)
            s.soTimeout = TIMEOUT_MS
            val id = SecureRandom().nextInt(0x10000)
            val q = Dns.query(id, name)
            s.send(DatagramPacket(q, q.size, InetAddress.getByName(server), 53))
            val r = DatagramPacket(ByteArray(1500), 1500)
            s.receive(r)
            if (Dns.answers(id, r.data, r.length)) "答えが届いた" else "ID の違う答え"
        }
    }

    private fun timed(work: () -> String): String {
        val t = System.nanoTime()
        val said = try {
            work()
        } catch (e: IOException) {
            "失敗 ${e.javaClass.simpleName}: ${e.message}"
        } catch (e: IllegalArgumentException) {
            "失敗 ${e.message}"
        }
        return "$said ${(System.nanoTime() - t) / 1_000_000} ms"
    }

    private fun ping(host: String) {
        val said = timed {
            // 時間切れは ping に任せる(-w)。待つ長さを決められる waitFor は Android 8 から
            val p = ProcessBuilder("/system/bin/ping", "-c", "1", "-W", "2", "-w", "4", host).redirectErrorStream(true).start()
            val text = p.inputStream.bufferedReader().readText().lines().firstOrNull { "received" in it || "ermi" in it || "nknown" in it }.orEmpty()
            "終了コード ${p.waitFor()} $text"
        }
        log("ping $host: $said")
    }

    private fun kind(n: Network): String {
        val c = manager.getNetworkCapabilities(n) ?: return "?"
        return listOf(
            NetworkCapabilities.TRANSPORT_WIFI to "Wi-Fi", NetworkCapabilities.TRANSPORT_CELLULAR to "携帯の回線",
            NetworkCapabilities.TRANSPORT_ETHERNET to "有線", NetworkCapabilities.TRANSPORT_VPN to "VPN",
        ).filter { c.hasTransport(it.first) }.joinToString("+") { it.second }.ifEmpty { "ほか" }
    }

    private fun gateway(link: LinkProperties?): String? =
        link?.routes?.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }?.gateway?.hostAddress

    private fun describe(link: LinkProperties?): String {
        link ?: return "中身が取れない"
        val own = link.linkAddresses.map { it.address }.filterIsInstance<Inet4Address>().joinToString { it.hostAddress.orEmpty() }
        return "${link.interfaceName} 自分 $own / ルーター ${gateway(link)} / DNS ${link.dnsServers.joinToString { it.hostAddress.orEmpty() }}"
    }
}
