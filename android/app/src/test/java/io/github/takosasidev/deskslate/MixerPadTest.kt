// ミキサー・読み取り・写真・パッドの単体テスト: メッセージの読み書き(PC の System.Text.Json の書き方 = camelCase・record の引数の順・
// null は省く・false は省かない、で作った文字列とバイト)、写真のかたまりの分け方、フェーダーの間引き、パッドの指の判定、テンキーの並び、
// 読み取りの履歴。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.Hex
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.net.ProtocolException
import java.nio.ByteBuffer
import kotlin.random.Random

class MixerPadTest {
    private fun json(o: ByteArray) = String(o, Charsets.UTF_8)

    // ---- ミキサー ----

    @Test
    fun mixerStateFromPc() {
        val p = """{"master":{"volume":72,"muted":false},"rows":[{"key":"system","name":"システム音","volume":40,"muted":false,"active":false},""" +
            """{"key":"chrome.exe","name":"chrome","volume":30,"muted":true,"active":true}],"noDevice":false}"""
        val m = MixerState.parse(p.toByteArray())
        assertEquals(MixerChannel(72, false), m.master)
        assertEquals(
            listOf(MixerRow("system", "システム音", 40, false, false), MixerRow("chrome.exe", "chrome", 30, true, true)),
            m.rows,
        )
        assertFalse(m.noDevice)
    }

    @Test
    fun mixerStateNoDeviceAndMissingFlag() {
        assertTrue(MixerState.parse("""{"master":{"volume":0,"muted":false},"rows":[],"noDevice":true}""".toByteArray()).noDevice)
        // Core が noDevice を足す前の形も読める(既定は偽)。範囲の外の音量は丸める
        val m = MixerState.parse("""{"master":{"volume":130,"muted":false},"rows":[{"key":"a.exe","name":"a","volume":-5,"muted":false,"active":true}]}""".toByteArray())
        assertFalse(m.noDevice)
        assertEquals(100, m.master.volume)
        assertEquals(0, m.rows[0].volume)
    }

    @Test
    fun mixerStateMissingFieldIsProtocolError() {
        listOf(
            """{"rows":[]}""",
            """{"master":{"volume":1,"muted":false},"rows":[{"key":"a.exe","name":"a","volume":1,"muted":false}]}""", // active が無い
            "[]",
        ).forEach {
            try {
                MixerState.parse(it.toByteArray())
                fail(it)
            } catch (_: ProtocolException) {
            }
        }
    }

    @Test
    fun mixerSetWritesOnlyTheGivenField() {
        assertEquals("""{"key":"chrome.exe","volume":40}""", json(MixerSet("chrome.exe", volume = 40).toJson()))
        assertEquals("""{"key":"master","muted":true}""", json(MixerSet(MixerState.MASTER, muted = true).toJson()))
        assertEquals("""{"key":"master","volume":100}""", json(MixerSet("master", volume = 150).toJson()))
    }

    @Test
    fun faderSendsAtMostEvery50msAndTheLastValueOnRelease() {
        val f = FaderThrottle()
        assertEquals(10, f.move(10, 1_000))
        assertNull(f.move(20, 1_010))
        assertNull(f.move(30, 1_030))
        assertEquals(1_050L, f.flushAt())
        assertNull(f.flush(1_049))
        assertEquals(30, f.flush(1_050))
        assertNull(f.flushAt())
        assertEquals(40, f.move(40, 1_100))
        // 離したら、送ったばかりの値でも必ず送る
        assertEquals(40, f.release(1_110))
        assertNull(f.release(1_120))
    }

    @Test
    fun faderHoldsTheLocalValueWhileDraggingAndForAGrace() {
        val f = FaderThrottle()
        assertFalse(f.holding(0))
        f.move(55, 1_000)
        assertTrue(f.holding(60_000)) // 動かしている間はずっと
        assertNull(f.holdEndsAt())
        f.release(2_000)
        assertTrue(f.holding(2_000 + FaderThrottle.GRACE_MS - 1))
        assertFalse(f.holding(2_000 + FaderThrottle.GRACE_MS))
        assertEquals(2_000 + FaderThrottle.GRACE_MS, f.holdEndsAt())
    }

    /** 何本ものつまみ: 覚えるのは、動かしている物と、離してからしばらくの物だけ。 */
    @Test
    fun faderBoardKeepsOnlyTheOnesInUse() {
        val b = FaderBoard(graceMs = 2_000)
        assertEquals(10, b.move("a", 10, 1_000))
        assertNull(b.move("a", 20, 1_010))
        assertEquals(50, b.move("b", 50, 1_020))
        assertTrue(b.touched)
        assertEquals(mapOf("a" to 20, "b" to 50), b.held(1_020))
        assertEquals(1_050L, b.nextDue())
        assertEquals(mapOf("a" to 20), b.flush(1_050))
        assertEquals(emptyMap<String, Int>(), b.flush(1_060))
        assertEquals(20, b.release("a", 1_100))
        assertNull(b.release("a", 1_110)) // 離すのは 1 回だけ
        assertNull(b.release("none", 1_110))
        assertEquals(50, b.release("b", 1_200))
        assertFalse(b.touched)
        assertEquals(3_100L, b.nextDue())
        assertEquals(mapOf("b" to 50), b.held(3_100))
        assertEquals(emptyMap<String, Int>(), b.held(3_200))
        assertNull(b.nextDue())
        // 断られた・切れた: 手元の値をすぐ捨てる
        b.move("a", 1, 4_000)
        b.clear()
        assertEquals(emptyMap<String, Int>(), b.held(4_000))
        // 1 本だけ捨てる(真ん中へ戻すために押したつまみ)。ほかの物は残る
        b.move("a", 1, 5_000)
        b.release("a", 5_000)
        b.move("b", 2, 5_000)
        b.forget("a")
        b.forget("none")
        assertEquals(mapOf("b" to 2), b.held(5_010))
    }

    @Test
    fun pcValuesApplyOnlyToRowsNotBeingMoved() {
        val pc = MixerState(MixerChannel(70, false), listOf(MixerRow("a.exe", "a", 10, true, true), MixerRow("b.exe", "b", 20, false, true)))
        val shown = MixerView.merge(pc, mapOf("a.exe" to 90, MixerState.MASTER to 5))
        assertEquals(MixerChannel(5, false), shown.master)
        assertEquals(MixerRow("a.exe", "a", 90, true, true), shown.rows[0]) // ミュートは PC の値のまま
        assertEquals(pc.rows[1], shown.rows[1])
        assertEquals(true, MixerView.muted(pc, "a.exe"))
        assertNull(MixerView.muted(pc, "gone.exe"))
        assertTrue(MixerView.withMuted(pc, MixerState.MASTER, true).master.muted)
        assertEquals(33, MixerView.withVolume(pc, "b.exe", 33).rows[1].volume)
    }

    // ---- 読み取りと写真 ----

    @Test
    fun scanTextAndResult() {
        assertEquals("""{"scanId":1,"format":"EAN_13","text":"4901234567894"}""", json(ScanText(1, "EAN_13", "4901234567894").toJson()))
        // 端末の JSONObject は「/」を「\/」にするが、読めば同じ文字(PC の System.Text.Json も読める)
        val url = ScanText(2, "QR_CODE", "https://example.com/a?b=1").toJson()
        assertTrue(json(url).contains("\\/"))
        assertEquals("https://example.com/a?b=1", JSONObject(json(url)).getString("text"))
        val odd = "引用\"と\\と\n"
        assertEquals(odd, JSONObject(json(ScanText(3, "QR_CODE", odd).toJson())).getString("text"))
        assertEquals(ScanResult(1, true, null), ScanResult.parse("""{"scanId":1,"ok":true}""".toByteArray()))
        assertEquals(ScanResult(7, false, "not_typable"), ScanResult.parse("""{"scanId":7,"ok":false,"reason":"not_typable"}""".toByteArray()))
    }

    @Test
    fun photoBeginEndResult() {
        val sha = PhotoChunks.sha256Hex("abc".toByteArray())
        assertEquals("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", sha)
        assertEquals("""{"photoId":1,"bytes":3,"sha256":"$sha"}""", json(PhotoBegin(1, 3, sha).toJson()))
        assertEquals("""{"photoId":1}""", json(PhotoEnd(1).toJson()))
        assertEquals(
            PhotoResult(1, true, null, "DeskSlate_20261125_210000.jpg"),
            PhotoResult.parse("""{"photoId":1,"ok":true,"fileName":"DeskSlate_20261125_210000.jpg"}""".toByteArray()),
        )
        assertEquals(PhotoResult(2, false, "hash_mismatch", null), PhotoResult.parse("""{"photoId":2,"ok":false,"reason":"hash_mismatch"}""".toByteArray()))
        // u32 の最大の番号も JSON の数で書く
        assertEquals("""{"photoId":4294967295}""", json(PhotoEnd(0xFFFF_FFFFL).toJson()))
    }

    @Test
    fun photoChunkOffsets() {
        val k = PhotoChunks.CHUNK
        assertEquals(emptyList<Int>(), PhotoChunks.offsets(0))
        assertEquals(listOf(0), PhotoChunks.offsets(1))
        assertEquals(listOf(0), PhotoChunks.offsets(k))
        assertEquals(listOf(0, k), PhotoChunks.offsets(k + 1))
        assertEquals(80, PhotoChunks.offsets(PhotoChunks.MAX_BYTES).size)
        assertEquals(256 * 1024, k)
        assertEquals(20 * 1024 * 1024, PhotoChunks.MAX_BYTES)
    }

    @Test
    fun photoChunksReassembleToTheOriginal() {
        val bytes = Random(7).nextBytes(PhotoChunks.CHUNK * 2 + 1234)
        val out = ByteArray(bytes.size)
        for (off in PhotoChunks.offsets(bytes.size)) {
            val f = PhotoChunks.frame(0x01020304, bytes, off)
            val b = ByteBuffer.wrap(f)
            assertEquals(0x01020304, b.int)
            assertEquals(off, b.int)
            assertTrue(f.size - 8 <= PhotoChunks.CHUNK)
            b.get(out, off, f.size - 8)
        }
        assertArrayEquals(bytes, out)
        // 先頭 8 バイトはビッグエンディアン(photoId 1、offset 262144)
        assertEquals("0000000100040000AB", Hex.of(PhotoChunks.frame(1, ByteArray(PhotoChunks.CHUNK + 1) { 0xAB.toByte() }, PhotoChunks.CHUNK)))
        // u32 の上のほうの番号も 4 バイトに収まる
        assertEquals("FFFFFFFF", Hex.of(PhotoChunks.frame(0xFFFF_FFFFL, ByteArray(1), 0)).substring(0, 8))
    }

    @Test
    fun photoIdStartsAt1AndWraps() {
        assertEquals(1L, PhotoChunks.nextId(0))
        assertEquals(2L, PhotoChunks.nextId(1))
        assertEquals(1L, PhotoChunks.nextId(0xFFFF_FFFFL))
    }

    @Test
    fun scanHistoryKeeps20NewestFirst() {
        var h = emptyList<ScanHistoryItem>()
        for (i in 1L..25L) h = ScanLog.add(h, ScanHistoryItem(i, "EAN_13", "$i", ScanState.SENDING))
        assertEquals(20, h.size)
        assertEquals(25L, h.first().scanId)
        assertEquals(6L, h.last().scanId)
        h = ScanLog.result(h, ScanResult(25, true, null))
        h = ScanLog.result(h, ScanResult(24, false, "blocked_app"))
        h = ScanLog.result(h, ScanResult(1, true, null)) // もう無い番号は何もしない
        assertEquals(ScanState.OK, h[0].state)
        assertEquals(ScanState.FAILED to "blocked_app", h[1].state to h[1].reason)
        h = ScanLog.failed(h, 23)
        assertEquals(ScanState.FAILED to ScanLog.SEND_FAILED, h[2].state to h[2].reason)
        // 切れた: 結果の届いていない行だけ送れなかったにする(届いた結果は変えない)
        h = ScanLog.dropped(h)
        assertEquals(ScanState.OK, h[0].state)
        assertEquals("blocked_app", h[1].reason)
        assertTrue(h.none { it.state == ScanState.SENDING })
        val unsent = ScanLog.dropped(listOf(ScanHistoryItem(1, "QR_CODE", "x", ScanState.UNSENT)))
        assertEquals(ScanState.UNSENT, unsent[0].state)
    }

    // ---- パッド ----

    @Test
    fun padInputBinaryMatchesPcPadEvent() {
        assertEquals("01000AFFFC", Hex.of(PadInput.move(10, -4)))
        assertEquals("02FF880028", Hex.of(PadInput.scroll(-120, 40)))
        assertEquals("030101", Hex.of(PadInput.button(PadInput.LEFT, true)))
        assertEquals("030200", Hex.of(PadInput.button(PadInput.RIGHT, false)))
        assertEquals("0401", Hex.of(PadInput.click(PadInput.LEFT)))
        assertEquals("0402", Hex.of(PadInput.click(PadInput.RIGHT)))
        assertEquals("05044E756D37", Hex.of(PadInput.key("Num7")))
        assertEquals("05094261636B7370616365", Hex.of(PadInput.key("Backspace")))
        // i16 に収める
        assertEquals("017FFF8000", Hex.of(PadInput.move(40_000, -40_000)))
    }

    /** Core が frames.json に足した例(w3-core、2026-11-25)の payload と同じになる。 */
    @Test
    fun matchesCoreFrameVectors() {
        assertEquals("""{"key":"discord.exe","volume":40}""", json(MixerSet("discord.exe", volume = 40).toJson()))
        assertEquals("""{"key":"master","muted":true}""", json(MixerSet("master", muted = true).toJson()))
        assertEquals("""{"scanId":5,"format":"EAN_13","text":"4901234567894"}""", json(ScanText(5, "EAN_13", "4901234567894").toJson()))
        assertEquals(
            """{"photoId":1,"bytes":1048576,"sha256":"9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"}""",
            json(PhotoBegin(1, 1048576, "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08").toJson()),
        )
        assertEquals("0200000028", Hex.of(PadInput.scroll(0, 40)))
        assertEquals("0402", Hex.of(PadInput.click(PadInput.RIGHT)))
        val m = MixerState.parse(
            ("""{"master":{"volume":88,"muted":false},"rows":[{"key":"chrome.exe","name":"chrome","volume":80,"muted":false,"active":true},""" +
                """{"key":"system","name":"システム音","volume":12,"muted":false,"active":false}],"noDevice":false}""").toByteArray(),
        )
        assertEquals(MixerRow("system", "システム音", 12, false, false), m.rows[1])
    }

    @Test
    fun padResult() {
        assertEquals(PadResult(false, "blocked_app"), PadResult.parse("""{"ok":false,"reason":"blocked_app"}""".toByteArray()))
        assertEquals(PadResult(false, "unknown_key"), PadResult.parse("""{"ok":false,"reason":"unknown_key"}""".toByteArray()))
    }

    @Test
    fun numpadHas17KeysWithPcNames() {
        val names = Numpad.ROWS.flatten()
        assertEquals(17, names.size)
        assertEquals(
            (0..9).map { "Num$it" }.toSet() + setOf("NumDecimal", "NumAdd", "NumSubtract", "NumMultiply", "NumDivide", "NumEnter", "Backspace"),
            names.toSet(),
        )
        assertEquals(listOf("Num7", "Num8", "Num9", "NumDivide"), Numpad.ROWS[0])
        assertEquals(listOf("7", "8", "9", "/"), Numpad.ROWS[0].map(Numpad::label))
        assertEquals(listOf("0", ".", "NumEnter", "+"), Numpad.ROWS[3].map { if (it == "NumEnter") it else Numpad.label(it) })
    }

    private val slop = 25f // 10 dp(2.5 倍)

    private fun p(id: Long, x: Float, y: Float, down: Boolean = true) = PadPointer(id, x, y, down)

    @Test
    fun oneFingerShortTapIsLeftClick() {
        val g = PadGesture(slop)
        assertEquals(emptyList<PadOut>(), g.event(0, listOf(p(1, 100f, 100f))))
        assertEquals(emptyList<PadOut>(), g.event(50, listOf(p(1, 104f, 103f)))) // 動きの上限の中
        assertEquals(listOf<PadOut>(PadOut.Click(PadInput.LEFT)), g.event(150, listOf(p(1, 104f, 103f, down = false))))
    }

    @Test
    fun longPressIsNotAClick() {
        val g = PadGesture(slop)
        g.event(0, listOf(p(1, 100f, 100f)))
        assertEquals(emptyList<PadOut>(), g.event(PadGesture.TAP_MS + 1, listOf(p(1, 100f, 100f, down = false))))
    }

    @Test
    fun twoFingerShortTapIsRightClick() {
        val g = PadGesture(slop)
        g.event(0, listOf(p(1, 100f, 100f)))
        g.event(30, listOf(p(1, 100f, 100f), p(2, 300f, 100f)))
        assertEquals(emptyList<PadOut>(), g.event(120, listOf(p(1, 100f, 100f, down = false), p(2, 301f, 100f))))
        assertEquals(listOf<PadOut>(PadOut.Click(PadInput.RIGHT)), g.event(160, listOf(p(2, 301f, 100f, down = false))))
    }

    @Test
    fun oneFingerMoveSendsTheWholeDistanceOnceOverTheSlop() {
        val g = PadGesture(slop)
        g.event(0, listOf(p(1, 100f, 100f)))
        assertEquals(emptyList<PadOut>(), g.event(10, listOf(p(1, 110f, 100f)))) // まだ上限の中
        assertEquals(listOf<PadOut>(PadOut.Move(30, -4)), g.event(20, listOf(p(1, 130f, 96f))))
        assertEquals(listOf<PadOut>(PadOut.Move(5, 0)), g.event(30, listOf(p(1, 135f, 96f))))
        // 動いた後に離しても、クリックにしない
        assertEquals(emptyList<PadOut>(), g.event(40, listOf(p(1, 135f, 96f, down = false))))
    }

    @Test
    fun slowMovesKeepTheFraction() {
        val g = PadGesture(slop)
        g.event(0, listOf(p(1, 0f, 0f)))
        g.event(10, listOf(p(1, 30f, 0f))) // 動き始め
        var sum = 0
        var x = 30f
        repeat(10) {
            x += 0.5f
            g.event(20L + it, listOf(p(1, x, 0f))).forEach { o -> sum += (o as PadOut.Move).dx }
        }
        assertEquals(5, sum) // 0.5 × 10。毎回丸めると 0 になる
    }

    @Test
    fun twoFingerMoveScrollsUntilAllFingersLeave() {
        val g = PadGesture(slop)
        g.event(0, listOf(p(1, 100f, 100f), p(2, 200f, 100f)))
        assertEquals(listOf<PadOut>(PadOut.Scroll(0, 40)), g.event(20, listOf(p(1, 100f, 140f), p(2, 200f, 140f))))
        // 1 本離れても、残りの指はスクロールのまま
        g.event(30, listOf(p(1, 100f, 140f, down = false), p(2, 200f, 140f)))
        assertEquals(listOf<PadOut>(PadOut.Scroll(0, 10)), g.event(40, listOf(p(2, 200f, 150f))))
        assertEquals(emptyList<PadOut>(), g.event(50, listOf(p(2, 200f, 150f, down = false))))
        // 次のなぞりは移動に戻る
        g.event(100, listOf(p(3, 0f, 0f)))
        assertEquals(listOf<PadOut>(PadOut.Move(0, 30)), g.event(110, listOf(p(3, 0f, 30f))))
    }

    @Test
    fun eventsWithoutFingersDoNothing() {
        assertEquals(emptyList<PadOut>(), PadGesture(slop).event(0, listOf(p(1, 0f, 0f, down = false))))
    }
}
