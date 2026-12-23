// 接続とペアリングの枠の中身(TabSpan の仕様書 §9.3 と同じ形。Hello だけ decoder を除き app を足す。DeskSlate の §9.3)。
// JSON のキーは camelCase、null の項目は書かない。必須の項目が無い・型が違う・形が壊れている → ProtocolException。
// 機能のメッセージ(0x41 以降)はここに置かない(INV-14。app の Protocol.kt)。
package io.github.takosasidev.deskslate.link

import org.json.JSONException
import org.json.JSONObject
import java.net.ProtocolException
import java.nio.ByteBuffer

object MessageType {
    const val HELLO = 0x01
    const val HELLO_ACK = 0x02
    const val PAIR_REQUEST = 0x03
    const val PAIR_CHALLENGE = 0x04
    const val PAIR_ACCEPT = 0x05
    const val PAIR_REJECT = 0x06
    const val PING = 0x30
    const val PONG = 0x31
    const val BYE = 0x3F
    const val NOTICE = 0x40
}

const val PROTOCOL_VERSION = 1

/** Hello の app。PC はこれが無い・違う Hello に HelloAck(reason=version) を返す。 */
const val APP_ID = "deskslate"

data class ScreenInfo(val widthPx: Int, val heightPx: Int, val densityDpi: Int)
data class HelloMsg(
    val protocolVersion: Int, val deviceId: String, val token: String?, val deviceName: String,
    val appVersion: String, val screen: ScreenInfo,
)
/**
 * [touchEnabled] は TabSpan と同じ形のため残る項目(DeskSlate の PC はいつも false を送る)。
 * [port] は PC の待ち受けの番号(0.2.0 より前の PC は言わない)。USB の口の番号はいつも同じなので、LAN でつなぐ番号はここで知る。
 */
data class HelloAckMsg(
    val ok: Boolean, val reason: String?, val pcInstanceId: String, val pcName: String,
    val appVersion: String, val touchEnabled: Boolean, val port: Int? = null,
)
data class PairRequestMsg(val protocolVersion: Int, val deviceId: String, val deviceName: String, val clientNonce: String)
data class PairChallengeMsg(val pcInstanceId: String, val pcName: String, val serverNonce: String)
data class PairAcceptMsg(val token: String)
data class ReasonMsg(val reason: String)
/** [value] は JSON の値そのまま(真偽なら Boolean)。 */
data class NoticeMsg(val kind: String, val value: Any?)

object Messages {
    /** Bye・HelloAck・PairReject の reason の値(TabSpan の物から映像の no_source と decoder を除いた。PC の Link も使わない)。 */
    val REASONS = arrayOf(
        "version", "auth", "busy", "blocked", "unpaired", "usb_only", "not_accepting",
        "full", "denied", "shutdown", "user",
    )

    // ---- 端末が送る JSON ----

    fun toJson(m: HelloMsg): ByteArray = JSONObject()
        .put("protocolVersion", m.protocolVersion)
        .put("app", APP_ID)
        .put("deviceId", m.deviceId)
        .put("token", m.token) // null なら put は項目を消す(書かない)
        .put("deviceName", m.deviceName)
        .put("appVersion", m.appVersion)
        .put("screen", JSONObject().put("widthPx", m.screen.widthPx).put("heightPx", m.screen.heightPx).put("densityDpi", m.screen.densityDpi))
        .bytes()

    fun toJson(m: PairRequestMsg): ByteArray = JSONObject()
        .put("protocolVersion", m.protocolVersion)
        .put("deviceId", m.deviceId)
        .put("deviceName", m.deviceName)
        .put("clientNonce", m.clientNonce)
        .bytes()

    fun toJson(m: ReasonMsg): ByteArray = JSONObject().put("reason", m.reason).bytes()

    // ---- 端末が受ける JSON ----

    fun parseHelloAck(p: ByteArray): HelloAckMsg = json(p) {
        HelloAckMsg(
            it.getBoolean("ok"), it.optStringOrNull("reason"), it.getString("pcInstanceId"), it.getString("pcName"),
            it.getString("appVersion"), it.getBoolean("touchEnabled"), it.optInt("port").takeIf { p -> p in 1..65535 },
        )
    }

    fun parsePairChallenge(p: ByteArray): PairChallengeMsg = json(p) {
        PairChallengeMsg(it.getString("pcInstanceId"), it.getString("pcName"), it.getString("serverNonce"))
    }

    fun parsePairAccept(p: ByteArray): PairAcceptMsg = json(p) { PairAcceptMsg(it.getString("token")) }

    /** PairReject と Bye。 */
    fun parseReason(p: ByteArray): ReasonMsg = json(p) { ReasonMsg(it.getString("reason")) }

    fun parseNotice(p: ByteArray): NoticeMsg = json(p) { NoticeMsg(it.getString("kind"), if (it.isNull("value")) null else it.get("value")) }

    /** JSON の中身を読む共通の口(app の機能のメッセージも使う)。JSON が壊れていれば ProtocolException。 */
    inline fun <T> json(p: ByteArray, read: (JSONObject) -> T): T = try {
        read(JSONObject(String(p, Charsets.UTF_8)))
    } catch (e: JSONException) {
        throw ProtocolException("bad json: ${e.message}")
    }

    // ---- バイナリ ----

    fun ping(t1Us: Long): ByteArray = ByteBuffer.allocate(8).putLong(t1Us).array()

    fun parsePing(p: ByteArray): Long {
        if (p.size < 8) throw ProtocolException("Ping too short: ${p.size}")
        return ByteBuffer.wrap(p).long
    }

    fun pong(t1Us: Long, t2Us: Long): ByteArray = ByteBuffer.allocate(16).putLong(t1Us).putLong(t2Us).array()

    fun parsePong(p: ByteArray): Pair<Long, Long> {
        if (p.size < 16) throw ProtocolException("Pong too short: ${p.size}")
        val b = ByteBuffer.wrap(p)
        return b.long to b.long
    }

    private fun JSONObject.bytes() = toString().toByteArray(Charsets.UTF_8)

    private fun JSONObject.optStringOrNull(key: String): String? = if (isNull(key)) null else getString(key)
}
