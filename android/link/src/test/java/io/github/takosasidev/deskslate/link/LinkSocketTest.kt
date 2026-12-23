// LinkSocket を本物の TLS(127.0.0.1、その場で作る証明書)で確かめる: 送りが詰まっても読みと次の接続を待たせない、
// 閉じれば待っていた送りは失敗として返る、finish は順に送ってから閉じる、指紋が違えば何も送らずに断る。
package io.github.takosasidev.deskslate.link

import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.BeforeClass
import org.junit.Test
import java.io.Closeable
import java.io.File
import java.io.IOException
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.nio.file.Files
import java.security.KeyStore
import java.util.concurrent.CountDownLatch
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import kotlin.concurrent.thread

class LinkSocketTest {
    companion object {
        private const val PASS = "changeit"
        private lateinit var dir: File
        private lateinit var server: SSLContext
        private lateinit var fingerprint: String

        /** 試験の間だけ使う証明書を、JDK の keytool でその場に作る(鍵をリポジトリに置かない)。 */
        @BeforeClass
        @JvmStatic
        fun makeCertificate() {
            dir = Files.createTempDirectory("deskslate-link").toFile()
            val file = File(dir, "peer.p12")
            val tool = File(System.getProperty("java.home"), "bin/keytool").path
            val made = ProcessBuilder(
                tool, "-genkeypair", "-alias", "peer", "-keyalg", "RSA", "-keysize", "2048", "-dname", "CN=DeskSlate test", "-validity", "2",
                "-storetype", "PKCS12", "-keystore", file.path, "-storepass", PASS, "-keypass", PASS,
            ).redirectErrorStream(true).start()
            val out = made.inputStream.readBytes()
            assertEquals(String(out), 0, made.waitFor())
            val keys = KeyStore.getInstance("PKCS12").apply { file.inputStream().use { load(it, PASS.toCharArray()) } }
            fingerprint = Hex.of(sha256(keys.getCertificate("peer").encoded))
            val managers = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()).apply { init(keys, PASS.toCharArray()) }
            server = SSLContext.getInstance("TLSv1.2").apply { init(managers.keyManagers, null, null) }
        }

        @AfterClass
        @JvmStatic
        fun removeCertificate() {
            dir.deleteRecursively()
        }
    }

    /** 1 本だけ受けて [block] を動かす相手。受けの窓を小さくして、読まない相手をすぐ詰まらせる。 */
    private class Peer(block: (SSLSocket) -> Unit) : Closeable {
        private val listener = server.serverSocketFactory.createServerSocket().apply {
            receiveBufferSize = 8 * 1024
            bind(InetSocketAddress(LinkSocket.LOOPBACK, 0))
        }
        val port: Int get() = listener.localPort

        init {
            thread(isDaemon = true) {
                try {
                    listener.accept().use { block(it as SSLSocket) }
                } catch (_: IOException) {
                    // 断られた・閉じられた
                }
            }
        }

        override fun close() = listener.close()
    }

    private fun connect(peer: Peer, readTimeoutMs: Int = 1_000) = LinkSocket.connect(peer.port, setOf(fingerprint), readTimeoutMs)

    @Test(timeout = 30_000)
    fun aStuckWriteDoesNotHoldUpReading() {
        val done = CountDownLatch(1)
        Peer { s ->
            // 読まずに送るだけの相手(眠った PC や、固まったアプリ)
            repeat(10) {
                FrameCodec.write(s.outputStream, 1, byteArrayOf(it.toByte()))
                Thread.sleep(30)
            }
            done.await()
        }.use { peer ->
            val sock = connect(peer)
            val gaveUp = CountDownLatch(1)
            repeat(20) { sock.post(9, ByteArray(1 shl 20)) }
            sock.post(9, ByteArray(1 shl 20)) { gaveUp.countDown() }
            repeat(10) { assertEquals(it, sock.read()!!.payload[0].toInt()) }
            assertThrows(SocketTimeoutException::class.java) { sock.read() }
            assertEquals("まだ詰まっている", 1L, gaveUp.count)
            sock.close()
            assertTrue("閉じれば、待っていた送りは失敗として返る", gaveUp.await(5, TimeUnit.SECONDS))
            done.countDown()
        }
    }

    @Test(timeout = 30_000)
    fun finishSendsTheRestInOrderAndThenCloses() {
        val seen = LinkedBlockingQueue<Int>()
        Peer { s ->
            try {
                while (true) seen += (FrameCodec.read(s.inputStream) ?: break).type
            } catch (_: IOException) {
                // 終わりの合図の無い閉じ方
            }
            seen += -1
        }.use { peer ->
            val sock = connect(peer)
            sock.post(1)
            sock.post(2, byteArrayOf(7))
            sock.finish(listOf(3 to byteArrayOf(8), 4 to ByteArray(0)))
            assertEquals(listOf(1, 2, 3, 4, -1), List(5) { seen.poll(5, TimeUnit.SECONDS) })
            val refused = CountDownLatch(1)
            sock.post(5) { refused.countDown() }
            assertTrue("閉じた後の送りも失敗として返る", refused.await(5, TimeUnit.SECONDS))
        }
    }

    @Test(timeout = 30_000)
    fun anotherCertificateIsRefusedBeforeAnythingIsSent() {
        val seen = LinkedBlockingQueue<Int>()
        Peer { s ->
            try {
                seen += FrameCodec.read(s.inputStream)?.type ?: -1
            } catch (_: IOException) {
                seen += -1
            }
        }.use { peer ->
            assertThrows(FingerprintMismatchException::class.java) { LinkSocket.connect(peer.port, setOf("00".repeat(32)), 1_000) }
            assertEquals(-1, seen.poll(5, TimeUnit.SECONDS))
        }
    }
}
