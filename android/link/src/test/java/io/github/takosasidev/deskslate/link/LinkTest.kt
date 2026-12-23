// link の純粋な部品(枠・メッセージ・Base64・ペアリングの番号)の単体テスト。
// docs/test-vectors の frames.json・pairing.json があれば読み、無ければそのテストは飛ばす(Assume)。
package io.github.takosasidev.deskslate.link

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.File
import java.net.ProtocolException
import java.util.Random

class LinkTest {
    // ---- FrameCodec ----

    @Test
    fun encodeWritesTypeAndBigEndianLength() {
        assertEquals("1100000003010203", Hex.of(FrameCodec.encode(0x11, byteArrayOf(1, 2, 3))))
        assertEquals("1200000000", Hex.of(FrameCodec.encode(0x12, ByteArray(0))))
    }

    @Test
    fun readsFramesBackToBackThenNullAtEnd() {
        val out = ByteArrayOutputStream()
        FrameCodec.write(out, 0x30, Messages.ping(42))
        FrameCodec.write(out, 0x12, ByteArray(0))
        val input = ByteArrayInputStream(out.toByteArray())
        val a = FrameCodec.read(input)!!
        assertEquals(0x30, a.type)
        assertEquals(42L, Messages.parsePing(a.payload))
        val b = FrameCodec.read(input)!!
        assertEquals(0x12, b.type)
        assertEquals(0, b.payload.size)
        assertNull(FrameCodec.read(input))
    }

    @Test(expected = EOFException::class)
    fun endInsideFrameIsEof() {
        FrameCodec.read(ByteArrayInputStream(Hex.parse("110000000501")))
    }

    @Test
    fun lengthOverLimitThrowsWithoutReadingPayload() {
        // ヘッダーだけ(中身は無い)。中身を読みに行けば EOFException になるので、FrameTooLarge が出れば読んでいない
        try {
            FrameCodec.read(ByteArrayInputStream(Hex.parse("1100400001")))
            fail()
        } catch (e: FrameTooLargeException) {
            assertEquals(FrameCodec.MAX_PAYLOAD + 1L, e.length)
        }
        try {
            FrameCodec.read(ByteArrayInputStream(Hex.parse("11FFFFFFFF")))
            fail()
        } catch (e: FrameTooLargeException) {
            assertEquals(0xFFFF_FFFFL, e.length)
        }
    }

    @Test(expected = EOFException::class)
    fun lengthExactlyAtLimitIsAccepted() {
        FrameCodec.read(ByteArrayInputStream(Hex.parse("1100400000"))) // 上限ちょうどは受ける(中身が無いので EOF)
    }

    @Test
    fun frameVectors() {
        val file = vector("frames.json")
        val cases = JSONArray(file.readText())
        assertTrue(cases.length() >= 8)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val name = c.getString("name")
            if (c.has("headerHex")) {
                val tooLarge = c.optBoolean("tooLarge")
                try {
                    FrameCodec.read(ByteArrayInputStream(Hex.parse(c.getString("headerHex"))))
                    fail(name)
                } catch (e: FrameTooLargeException) {
                    assertTrue(name, tooLarge)
                } catch (e: EOFException) {
                    assertFalse(name, tooLarge)
                }
                continue
            }
            val type = c.getInt("type")
            val payload = Hex.parse(c.getString("payloadHex"))
            val encoded = Hex.parse(c.getString("encodedHex"))
            assertArrayEquals(name, encoded, FrameCodec.encode(type, payload))
            val back = FrameCodec.read(ByteArrayInputStream(encoded))!!
            assertEquals(name, type, back.type)
            assertArrayEquals(name, payload, back.payload)
            checkPayload(name, type, payload)
        }
    }

    /** 中身を読めるか、端末が送る物は同じ値の JSON を作れるかを確かめる(JSON はバイトではなく値で比べる)。 */
    private fun checkPayload(name: String, type: Int, payload: ByteArray) {
        val text = String(payload, Charsets.UTF_8)
        when (type) {
            MessageType.HELLO -> {
                val o = JSONObject(text)
                val screen = o.getJSONObject("screen")
                assertEquals(name, APP_ID, o.getString("app"))
                val hello = HelloMsg(
                    o.getInt("protocolVersion"), o.getString("deviceId"), if (o.has("token")) o.getString("token") else null,
                    o.getString("deviceName"), o.getString("appVersion"),
                    ScreenInfo(screen.getInt("widthPx"), screen.getInt("heightPx"), screen.getInt("densityDpi")),
                )
                assertSameJson(name, o, Messages.toJson(hello))
            }
            MessageType.PAIR_REQUEST -> {
                val o = JSONObject(text)
                val m = PairRequestMsg(o.getInt("protocolVersion"), o.getString("deviceId"), o.getString("deviceName"), o.getString("clientNonce"))
                assertSameJson(name, o, Messages.toJson(m))
            }
            MessageType.HELLO_ACK -> Messages.parseHelloAck(payload).let { assertEquals(name, it.ok, it.reason == null) }
            MessageType.PAIR_CHALLENGE -> assertEquals(name, 16, Base64Codec.decode(Messages.parsePairChallenge(payload).serverNonce).size)
            MessageType.PAIR_ACCEPT -> assertEquals(name, 32, Base64Codec.decode(Messages.parsePairAccept(payload).token).size)
            MessageType.PAIR_REJECT, MessageType.BYE -> {
                val r = Messages.parseReason(payload)
                assertTrue(name, r.reason in Messages.REASONS)
                assertSameJson(name, JSONObject(text), Messages.toJson(r))
            }
            MessageType.NOTICE -> Messages.parseNotice(payload)
            MessageType.PING -> assertArrayEquals(name, payload, Messages.ping(Messages.parsePing(payload)))
            MessageType.PONG -> Messages.parsePong(payload).let { (t1, t2) -> assertArrayEquals(name, payload, Messages.pong(t1, t2)) }
        }
    }

    private fun assertSameJson(name: String, expected: JSONObject, actual: ByteArray) {
        val a = JSONObject(String(actual, Charsets.UTF_8))
        assertTrue("$name: $expected != $a", sameJson(expected, a))
    }

    private fun sameJson(a: Any?, b: Any?): Boolean = when {
        a is JSONObject && b is JSONObject ->
            keysOf(a) == keysOf(b) && keysOf(a).all { sameJson(a.get(it), b.get(it)) }
        a is JSONArray && b is JSONArray -> a.length() == b.length() && (0 until a.length()).all { sameJson(a.get(it), b.get(it)) }
        a is Number && b is Number -> a.toLong() == b.toLong() && a.toDouble() == b.toDouble()
        else -> a == b
    }

    private fun keysOf(o: JSONObject): Set<String> = o.keys().asSequence().map { it as String }.toSet()

    // ---- Messages ----

    @Test
    fun helloUsesSpecKeysAndOmitsNullToken() {
        val hello = HelloMsg(1, "dev", null, "d-01J", "0.1.0", ScreenInfo(2560, 1600, 400))
        val o = JSONObject(String(Messages.toJson(hello), Charsets.UTF_8))
        // decoder は無く、app が "deskslate"(DeskSlate の §9.3)
        assertEquals(setOf("protocolVersion", "app", "deviceId", "deviceName", "appVersion", "screen"), keysOf(o))
        assertEquals("deskslate", o.getString("app"))
        assertEquals(2560, o.getJSONObject("screen").getInt("widthPx"))
        assertEquals(400, o.getJSONObject("screen").getInt("densityDpi"))

        val withToken = JSONObject(String(Messages.toJson(hello.copy(token = "AAAA")), Charsets.UTF_8))
        assertEquals("AAAA", withToken.getString("token"))
    }

    @Test
    fun parsesHelloAckWithAndWithoutReason() {
        val ok = Messages.parseHelloAck("""{"ok":true,"pcInstanceId":"p","pcName":"PC","appVersion":"0.1.0","touchEnabled":false}""".toByteArray())
        assertTrue(ok.ok)
        assertNull(ok.reason)
        val ng = Messages.parseHelloAck("""{"ok":false,"reason":"busy","pcInstanceId":"p","pcName":"PC","appVersion":"0.1.0","touchEnabled":true}""".toByteArray())
        assertEquals("busy", ng.reason)
        assertTrue(ng.reason in Messages.REASONS)
    }

    /** PC の待ち受けの番号は、言わない PC もある。番号に使えない値は、言わなかったのと同じ。 */
    @Test
    fun helloAckPort() {
        fun port(field: String) =
            Messages.parseHelloAck("""{"ok":true,"pcInstanceId":"p","pcName":"PC","appVersion":"0.2.0","touchEnabled":false$field}""".toByteArray()).port
        assertEquals(50000, port(""","port":50000"""))
        for (none in listOf("", ""","port":null""", ""","port":0""", ""","port":-1""", ""","port":65536""", ""","port":"x"""")) assertNull(none, port(none))
    }

    @Test
    fun missingFieldOrBrokenJsonIsProtocolException() {
        for (text in listOf("""{"ok":true}""", "not json", """{"token":1}""".substring(0, 5))) {
            try {
                Messages.parseHelloAck(text.toByteArray())
                fail(text)
            } catch (_: ProtocolException) {
            }
        }
    }

    @Test
    fun parsesNotice() {
        val n = Messages.parseNotice("""{"kind":"panic","value":true}""".toByteArray())
        assertEquals("panic", n.kind)
        assertEquals(true, n.value)
        assertNull(Messages.parseNotice("""{"kind":"x","value":null}""".toByteArray()).value)
    }

    @Test
    fun pingPong() {
        try {
            Messages.parsePing(ByteArray(7))
            fail()
        } catch (_: ProtocolException) {
        }
        assertEquals(-5L, Messages.parsePing(Messages.ping(-5)))
        assertEquals(3L to 4L, Messages.parsePong(Messages.pong(3, 4)))
        assertEquals("0000000000000003" + "0000000000000004", Hex.of(Messages.pong(3, 4)))
    }

    @Test
    fun reasonsMatchSpec() {
        assertEquals(11, Messages.REASONS.size) // TabSpan の 13 から映像の no_source と decoder を除いた
        assertEquals("user", Messages.REASONS.last())
        assertEquals("shutdown", Messages.parseReason(Messages.toJson(ReasonMsg("shutdown"))).reason)
    }

    // ---- Base64 ----

    @Test
    fun base64MatchesJdk() {
        val r = Random(1)
        for (n in 0..40) {
            val bytes = ByteArray(n).also(r::nextBytes)
            val text = java.util.Base64.getEncoder().encodeToString(bytes)
            assertEquals(text, Base64Codec.encode(bytes))
            assertArrayEquals(bytes, Base64Codec.decode(text))
        }
        for (bad in listOf("A", "AB=C", "A*==", "ああああ")) {
            try {
                Base64Codec.decode(bad)
                fail(bad)
            } catch (_: ProtocolException) {
            }
        }
    }

    // ---- PairingCode ----

    @Test
    fun pairingCodeKnownValues() {
        // 期待値は Python の hashlib で別に計算した物
        val cert = ByteArray(64) { it.toByte() }
        val c1 = ByteArray(16) { it.toByte() }
        val s1 = ByteArray(16) { (it + 16).toByte() }
        assertEquals("456957", PairingCode.compute(cert, "11111111-2222-3333-4444-555555555555", c1, s1))
        val cert2 = Hex.parse("30820100") + ByteArray(200) { 0xAB.toByte() }
        assertEquals("567297", PairingCode.compute(cert2, "dev-あ", ByteArray(16) { -1 }, ByteArray(16)))
    }

    @Test
    fun pairingVectors() {
        val cases = JSONArray(vector("pairing.json").readText())
        assertTrue(cases.length() >= 3)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val code = PairingCode.compute(
                Hex.parse(c.getString("certDerHex")), c.getString("deviceId"),
                Hex.parse(c.getString("clientNonceHex")), Hex.parse(c.getString("serverNonceHex")),
            )
            assertEquals(c.toString(), c.getString("code"), code)
        }
    }

    private fun vector(name: String): File {
        val file = File("../../docs/test-vectors/$name") // テストの作業フォルダは android/link
        assumeTrue("$name はまだ無い", file.isFile)
        return file
    }
}
