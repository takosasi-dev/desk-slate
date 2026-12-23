// 目玉の 4 機能の端末側の単体テスト: 新しいメッセージの読み書き、今あるメッセージの「無くてよい項目」の読み方(古い PC とつないでも今までどおり)、
// 状態での見た目の差し替え、ボタンの絵の覚え方の上限、再生中の曲の位置の進め方、打った文の送る前の確かめ。
package io.github.takosasidev.deskslate

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class HeadlineTest {
    private fun bytes(s: String) = s.toByteArray(Charsets.UTF_8)

    private fun str(b: ByteArray) = String(b, Charsets.UTF_8)

    // ---- 番号 ----

    @Test
    fun typeNumbers() {
        assertEquals(listOf(0x58, 0x59, 0x5A, 0x5B), listOf(DsType.NOW_PLAYING, DsType.NOW_PLAYING_ART, DsType.MEDIA_COMMAND, DsType.BUTTON_ART))
        assertEquals(listOf(0x86, 0x87, 0x88, 0x89), listOf(DsType.TEXT_SEND, DsType.TEXT_RESULT, DsType.CLIPBOARD_GET, DsType.CLIPBOARD_TEXT))
    }

    // ---- Features ----

    private val sixOn = """"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false"""

    @Test
    fun featuresFromOldPcHaveNoTextPorts() {
        val f = Features.parse(bytes("{$sixOn}"))
        assertFalse(f.typeText)
        assertFalse(f.typeEnter)
        assertFalse(f.clipRead)
    }

    @Test
    fun featuresTextPortsOnlyWhenTrue() {
        val f = Features.parse(bytes("""{$sixOn,"typeText":true,"typeEnter":true,"clipRead":true}"""))
        assertEquals(Features(true, true, true, true, true, false, typeText = true, typeEnter = true, clipRead = true), f)
        // 真偽でない値・null は偽
        val g = Features.parse(bytes("""{$sixOn,"typeText":1,"typeEnter":null,"clipRead":"true"}"""))
        assertEquals(Triple(false, false, false), Triple(g.typeText, g.typeEnter, g.clipRead))
    }

    // ---- PanelLayout の On* と art ----

    private fun layout(button: String) = PanelLayout.parse(bytes("""{"pages":[{"id":"p","name":"P","rows":2,"cols":2,"buttons":[$button]}]}"""))

    @Test
    fun panelButtonFromOldPcHasNoOnLookOrArt() {
        val b = layout("""{"id":"b","row":0,"col":0,"label":"L","color":"red","icon":"mute"}""").button("b")!!
        assertEquals(PanelButton("b", 0, 0, "L", "red", "mute"), b)
    }

    @Test
    fun panelButtonOnLookAndArt() {
        val b = layout("""{"id":"b","row":0,"col":1,"label":"L","color":"gray","onLabel":"ON","onColor":"red","onIcon":"micOff","art":"0123456789ABCDEF"}""").button("b")!!
        assertEquals("ON", b.onLabel)
        assertEquals("red", b.onColor)
        assertEquals("micOff", b.onIcon)
        assertEquals("0123456789abcdef", b.art)
    }

    @Test
    fun panelButtonBadArtAndNonTextOnLookAreIgnored() {
        val b = layout("""{"id":"b","row":0,"col":0,"label":"L","color":"gray","onLabel":5,"onColor":null,"art":"xyz"}""").button("b")!!
        assertNull(b.onLabel)
        assertNull(b.onColor)
        assertNull(b.art)
        assertNull(layout("""{"id":"b","row":0,"col":0,"label":"L","color":"gray","art":"0123456789abcde"}""").button("b")!!.art)
    }

    // ---- ButtonLive の states ----

    @Test
    fun buttonLiveFromOldPcHasNoStates() {
        val l = ButtonLive.parse(bytes("""{"values":{"a":"MUTE"}}"""))
        assertEquals(mapOf("a" to "MUTE"), l.values)
        assertTrue(l.states.isEmpty())
    }

    @Test
    fun buttonLiveStatesSkipNonBoolean() {
        val l = ButtonLive.parse(bytes("""{"values":{},"states":{"a":true,"b":false,"c":"true","d":1}}"""))
        assertEquals(mapOf("a" to true, "b" to false), l.states)
        assertTrue(ButtonLive.parse(bytes("""{"values":{},"states":[1]}""")).states.isEmpty())
    }

    @Test
    fun liveStatesMergeAddsAndRemoves() {
        var lit = LiveStates.merge(emptySet(), mapOf("a" to true, "b" to true, "c" to false))
        assertEquals(setOf("a", "b"), lit)
        lit = LiveStates.merge(lit, mapOf("a" to false))
        assertEquals(setOf("b"), lit)
        // 変わった物が無ければそのまま
        assertEquals(setOf("b"), LiveStates.merge(lit, emptyMap()))
    }

    @Test
    fun buttonFaceSwapsOnlyWhenLit() {
        val b = PanelButton("b", 0, 0, "Mic", "gray", "mic", onLabel = "Muted", onColor = "red", onIcon = "micOff")
        assertEquals(ButtonFace("Mic", "gray", "mic", false), buttonFace(b, false))
        assertEquals(ButtonFace("Muted", "red", "micOff", true), buttonFace(b, true))
        // On* の無い項目は普段のまま(点いていることは lit で分かる)
        val plain = PanelButton("c", 0, 0, "Run", "teal", null)
        assertEquals(ButtonFace("Run", "teal", null, true), buttonFace(plain, true))
        // 絵: 点いている間の絵が無ければ、点いている間の記号、それも無ければ普段の絵のまま
        val pic = PanelButton("p", 0, 0, "Mic", "gray", null, art = "0123456789abcdef")
        assertEquals("0123456789abcdef", buttonFace(pic, false).art)
        assertEquals("0123456789abcdef", buttonFace(pic, true).art)
        assertEquals("fedcba9876543210", buttonFace(pic.copy(onArt = "fedcba9876543210"), true).art)
        val named = buttonFace(pic.copy(onIcon = "micOff"), true)
        assertEquals(null to "micOff", named.art to named.icon)
    }

    // ---- 再生中の曲 ----

    @Test
    fun nowPlayingFull() {
        val np = NowPlaying.parse(bytes("""{"title":"T","artist":"A","playing":true,"positionMs":1500,"durationMs":200000,"artId":3}"""))
        assertEquals(NowPlaying("T", "A", true, 1500, 200000, 3), np)
    }

    @Test
    fun nowPlayingEmptyAndLenient() {
        val np = NowPlaying.parse(bytes("""{"title":"","artist":"","playing":false}"""))
        assertEquals(NowPlaying("", "", false), np)
        assertNull(NowPlayingClock.song(np))
        // 形の違う項目は無いもの
        assertEquals(NowPlaying("", "", false), NowPlaying.parse(bytes("""{"title":1,"playing":"yes","positionMs":"x","canSeek":"true"}""")))
    }

    @Test
    fun nowPlayingArtId() {
        assertEquals(256L, NowPlayingArt.parse(byteArrayOf(0, 0, 1, 0, 0xFF.toByte())))
        assertEquals(0xFFFF_FFFEL, NowPlayingArt.parse(byteArrayOf(-1, -1, -1, -2, 1)))
        assertNull(NowPlayingArt.parse(byteArrayOf(0, 0, 0, 1)))
    }

    @Test
    fun mediaCommandJson() {
        assertEquals("""{"command":"playPause"}""", str(MediaCommand(MediaCommand.PLAY_PAUSE).toJson()))
        assertEquals("""{"command":"next"}""", str(MediaCommand(MediaCommand.NEXT).toJson()))
        assertEquals("""{"command":"prev"}""", str(MediaCommand(MediaCommand.PREV).toJson()))
    }

    @Test
    fun positionAdvancesOnlyWhilePlaying() {
        val playing = NowPlaying("T", "A", true, positionMs = 10_000, durationMs = 60_000)
        assertEquals(12_500L, NowPlayingClock.position(playing, receivedAt = 1_000, now = 3_500))
        val paused = playing.copy(playing = false)
        assertEquals(10_000L, NowPlayingClock.position(paused, receivedAt = 1_000, now = 3_500))
        // 長さで止める・時計が戻っても減らさない・位置が無ければ null
        assertEquals(60_000L, NowPlayingClock.position(playing, receivedAt = 0, now = 999_999))
        assertEquals(10_000L, NowPlayingClock.position(playing, receivedAt = 5_000, now = 1_000))
        assertNull(NowPlayingClock.position(NowPlaying("T", "A", true), 0, 1_000))
        // 長さが分からなければ止めない
        assertEquals(15_000L, NowPlayingClock.position(NowPlaying("T", "A", true, 10_000), 0, 5_000))
    }

    @Test
    fun fractionAndClock() {
        assertEquals(0.25f, NowPlayingClock.fraction(15_000, 60_000)!!, 0.0001f)
        assertEquals(1f, NowPlayingClock.fraction(70_000, 60_000)!!, 0.0001f)
        assertNull(NowPlayingClock.fraction(1, null))
        assertNull(NowPlayingClock.fraction(1, 0))
        assertEquals("0:00", NowPlayingClock.clock(0))
        assertEquals("3:07", NowPlayingClock.clock(187_999))
        assertEquals("1:02:03", NowPlayingClock.clock(3_723_000))
    }

    @Test
    fun songNeedsTitle() {
        val np = NowPlaying("T", "", false)
        assertEquals(np, NowPlayingClock.song(np))
        assertNull(NowPlayingClock.song(null))
    }

    // ---- ボタンの絵 ----

    @Test
    fun buttonArtMarkIsLowerHex() {
        val p = byteArrayOf(0x01, 0x23, 0x45, 0x67, 0x89.toByte(), 0xAB.toByte(), 0xCD.toByte(), 0xEF.toByte(), 0x50)
        assertEquals("0123456789abcdef", ButtonArt.parse(p))
        assertNull(ButtonArt.parse(p.copyOf(8)))
    }

    @Test
    fun artMemoKeepsAtMostMax() {
        var m: Map<String, Int> = emptyMap()
        for (i in 0 until ArtMemo.MAX + 6) m = ArtMemo.put(m, "k$i", i)
        assertEquals(ArtMemo.MAX, m.size)
        assertNull(m["k0"])
        assertNull(m["k5"])
        assertEquals(6, m["k6"])
        assertEquals(ArtMemo.MAX + 5, m["k${ArtMemo.MAX + 5}"])
    }

    @Test
    fun artMemoReplacingMakesItNewest() {
        var m = mapOf("a" to 1, "b" to 2)
        m = ArtMemo.put(m, "a", 3, max = 2)
        m = ArtMemo.put(m, "c", 4, max = 2)
        assertEquals(mapOf("a" to 3, "c" to 4), m)
    }

    @Test
    fun artUsableLimits() {
        assertTrue(ArtMemo.usable(64 * 1024, 256, 256))
        assertFalse(ArtMemo.usable(64 * 1024 + 1, 96, 96))
        assertFalse(ArtMemo.usable(1000, 257, 96))
        assertFalse(ArtMemo.usable(1000, 96, 0))
        assertFalse(ArtMemo.usable(0, 96, 96))
    }

    // ---- 端末で打った文 ----

    @Test
    fun textSendJson() {
        assertEquals(
            """{"sendId":1,"text":"a\nb","mode":"type","enter":true}""",
            str(TextSend(1, "a\nb", TextSend.TYPE, enter = true).toJson()),
        )
        // enter は偽なら書かない・クリップボードでは書かない
        assertEquals("""{"sendId":2,"text":"x","mode":"type"}""", str(TextSend(2, "x", TextSend.TYPE).toJson()))
        assertEquals("""{"sendId":3,"text":"日本語","mode":"clipboard"}""", str(TextSend(3, "日本語", TextSend.CLIPBOARD, enter = true).toJson()))
    }

    @Test
    fun textResultAndClipboard() {
        assertEquals(TextResult(4, true, null), TextResult.parse(bytes("""{"sendId":4,"ok":true}""")))
        assertEquals(TextResult(5, false, "busy"), TextResult.parse(bytes("""{"sendId":5,"ok":false,"reason":"busy"}""")))
        assertEquals("""{"requestId":7}""", str(ClipboardGet(7).toJson()))
        assertEquals(ClipboardText(7, true, "hi", null), ClipboardText.parse(bytes("""{"requestId":7,"ok":true,"text":"hi"}""")))
        assertEquals(ClipboardText(8, false, null, "not_found"), ClipboardText.parse(bytes("""{"requestId":8,"ok":false,"reason":"not_found"}""")))
    }

    @Test
    fun clipStateCutsAt4096() {
        val c = ClipState.of(ClipboardText(1, true, "a".repeat(5000), null))
        assertEquals(ScanState.OK, c.state)
        assertEquals(TextRules.MAX_CLIPBOARD, c.text!!.length)
        val f = ClipState.of(ClipboardText(2, false, null, "not_found"))
        assertEquals(ScanState.FAILED to "not_found", f.state to f.reason)
    }

    @Test
    fun textRules() {
        assertEquals(TextRules.EMPTY, TextRules.problem("", TextSend.TYPE, true))
        assertNull(TextRules.problem("a".repeat(1000), TextSend.TYPE, false))
        assertEquals(TextRules.TOO_LONG, TextRules.problem("a".repeat(1001), TextSend.TYPE, true))
        assertNull(TextRules.problem("a".repeat(4096), TextSend.CLIPBOARD, false))
        assertEquals(TextRules.TOO_LONG, TextRules.problem("a".repeat(4097), TextSend.CLIPBOARD, false))
        // 改行とタブ: Enter を許していなければ打てない(クリップボードは構わない)
        assertEquals(TextRules.NEEDS_ENTER, TextRules.problem("a\nb", TextSend.TYPE, false))
        assertEquals(TextRules.NEEDS_ENTER, TextRules.problem("a\tb", TextSend.TYPE, false))
        assertNull(TextRules.problem("a\nb", TextSend.CLIPBOARD, false))
        assertNull(TextRules.problem("a\n".repeat(20), TextSend.TYPE, true))
        assertEquals(TextRules.TOO_MANY_BREAKS, TextRules.problem("a\n".repeat(21), TextSend.TYPE, true))
    }

    // ---- ダッシュボードの media ----

    @Test
    fun dashMediaIsTextOnly() {
        val t = DashTileDef("m", DashKind.MEDIA, "Now", null)
        val f = DashFormat.face(t, DashTileValue("ok", null, "Song — Band", null))
        assertEquals(TileFace(null, null, listOf("Song — Band"), null), f)
        assertEquals(DashFormat.NONE, DashFormat.face(t, null).big)
        assertEquals(2 to 1, DashGrid.span(DashKind.MEDIA, null))
    }
}
