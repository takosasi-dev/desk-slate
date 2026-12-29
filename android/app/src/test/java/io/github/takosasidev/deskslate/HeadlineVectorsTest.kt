// 目玉の 4 機能の例(docs/test-vectors/frames.json に PC 担当が足した物)を、端末の読み書きで通す。
// ファイルがあれば読み、無ければ飛ばす(link の LinkTest と同じ読み方。テストの作業フォルダは android/app)。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.Hex
import org.json.JSONArray
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.File

class HeadlineVectorsTest {
    private val cases: JSONArray by lazy {
        val file = File("../../docs/test-vectors/frames.json")
        assumeTrue("frames.json はまだ無い", file.isFile)
        JSONArray(file.readText())
    }

    /** その名前の例の type と中身(枠の書き方も同じバイトになることを確かめる)。 */
    private fun frame(name: String, type: Int): ByteArray {
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            if (c.getString("name") != name) continue
            val encoded = Hex.parse(c.getString("encodedHex"))
            val f = FrameCodec.read(ByteArrayInputStream(encoded))!!
            assertEquals(name, type, f.type)
            assertArrayEquals(name, Hex.parse(c.getString("payloadHex")), f.payload)
            assertArrayEquals(name, encoded, FrameCodec.encode(f.type, f.payload))
            return f.payload
        }
        throw AssertionError("no vector $name")
    }

    @Test
    fun featuresWithTextPorts() {
        assertEquals(
            Features(true, true, true, true, true, false, typeText = true, typeEnter = true, clipRead = true),
            Features.parse(frame("features_type_text", DsType.FEATURES)),
        )
        // 前からある例(新しい項目が無い)は偽
        val old = Features.parse(frame("features", DsType.FEATURES))
        assertFalse(old.typeText || old.typeEnter || old.clipRead)
    }

    @Test
    fun panelLayoutOnLookAndArt() {
        val l = PanelLayout.parse(frame("panel_layout_on_art", DsType.PANEL_LAYOUT))
        assertEquals(
            PanelButton("b-mute", 0, 0, "消音する", "blue", "volumeUp", onLabel = "消音中", onColor = "red", onIcon = "mute"),
            l.button("b-mute"),
        )
        // 絵のボタンは記号を持たず、印だけ
        assertEquals(PanelButton("b-app", 0, 1, "メモ帳", "gray", null, art = "0123456789abcdef"), l.button("b-app"))
        assertEquals(ButtonFace("消音中", "red", "mute", true), buttonFace(l.button("b-mute")!!, true))
        // 自分の画像: 普段の絵と、状態が真の間の絵
        val p = PanelLayout.parse(frame("panel_layout_pictures", DsType.PANEL_LAYOUT))
        assertEquals(PanelButton("b-mic", 0, 0, "マイク", "gray", null, onLabel = "消音中", art = "0123456789abcdef", onArt = "fedcba9876543210"), p.button("b-mic"))
        assertEquals(PanelButton("b-pic", 0, 1, "配信", "blue", null, art = "0123456789abcdef"), p.button("b-pic"))
    }

    /** 長く押した時の動作: 並びの印と、長く押した押下(PC の記録と同じバイト)。印の無いボタンは今までどおり。 */
    @Test
    fun longPress() {
        val l = PanelLayout.parse(frame("panel_layout_long", DsType.PANEL_LAYOUT))
        assertEquals(PanelButton("b-long", 0, 0, "録画", "red", "camera", long = true), l.button("b-long"))
        assertEquals(PanelButton("b-plain", 0, 1, "再生", "blue", null), l.button("b-plain"))
        assertArrayEquals(frame("button_press_long", DsType.BUTTON_PRESS), ButtonPress("b-long", 9, long = true).toJson())
        assertArrayEquals(frame("button_press", DsType.BUTTON_PRESS), ButtonPress("b1", 7).toJson())
    }

    @Test
    fun buttonLiveStates() {
        val b = ButtonLive.parse(frame("button_live_states", DsType.BUTTON_LIVE))
        assertEquals(mapOf("b-song" to "Sample Song"), b.values)
        assertEquals(mapOf("b-song" to true, "b-app" to false), b.states)
        assertEquals(setOf("b-song"), LiveStates.merge(setOf("b-app"), b.states))
    }

    /** 音量のつまみとフォルダのページ(並びの印)、つまみの今の数、動かした時に送る物。 */
    @Test
    fun dialAndFolder() {
        val l = PanelLayout.parse(frame("panel_layout_folder_dial", DsType.PANEL_LAYOUT))
        assertEquals(PanelButton("b-dial", 0, 0, "音量", "blue", "volumeUp", dial = true), l.button("b-dial"))
        assertEquals(listOf(false, true), l.pages.map { it.folder })
        assertEquals("道具", l.pages[1].name)
        val b = ButtonLive.parse(frame("button_live_levels", DsType.BUTTON_LIVE))
        assertEquals(mapOf("b-dial" to "45%", "b-gone" to "—"), b.values)
        assertEquals(mapOf("b-dial" to true, "b-gone" to false), b.states)
        assertEquals(mapOf("b-dial" to 45, "b-gone" to -1), b.levels)
        assertArrayEquals(frame("dial_set", DsType.DIAL_SET), DialSet("b-dial", 45).toJson())
        // 前からある例(印が無い)は、ふつうのボタンとページ
        val old = PanelLayout.parse(frame("panel_layout_long", DsType.PANEL_LAYOUT))
        assertFalse(old.pages.any { p -> p.folder || p.buttons.any { it.dial } })
        assertEquals(emptyMap<String, Int>(), ButtonLive.parse(frame("button_live_states", DsType.BUTTON_LIVE)).levels)
    }

    @Test
    fun keyDial() {
        val l = PanelLayout.parse(frame("panel_layout_turn", DsType.PANEL_LAYOUT))
        val keys = l.pages.flatMap { it.buttons }
        assertEquals(PanelButton("b-turn", 0, 0, "拡大", "blue", "search", turn = true), keys[0])
        assertFalse(keys[1].turn)
        assertArrayEquals(frame("dial_turn", DsType.DIAL_TURN), DialTurn("b-turn", -3).toJson())
        assertEquals(RejectMsg(DsType.DIAL_TURN, "blocked_app"), RejectMsg.parse(frame("reject_dial_turn_blocked", DsType.REJECT)))
    }

    /** 前面のアプリに合わせて替わって戻る知らせと、真ん中のあるつまみの印。 */
    @Test
    fun autoScreenAndMidDial() {
        assertEquals(ShowPage("p2", back = true), ShowPage.parse(frame("show_page_back", DsType.SHOW_PAGE)))
        assertEquals(AutoScreen("d2", back = true), AutoScreen.parse(frame("auto_screen", DsType.AUTO_SCREEN)))
        assertEquals(AutoScreen(restore = true), AutoScreen.parse(frame("auto_screen_restore", DsType.AUTO_SCREEN)))
        val l = PanelLayout.parse(frame("panel_layout_mid", DsType.PANEL_LAYOUT))
        assertEquals(listOf(true to true, true to false), listOf("b-mid", "b-vol").map { l.button(it)!!.let { b -> b.dial to b.mid } })
    }

    @Test
    fun weatherAndObs() {
        val v = DashData.parse(frame("dash_data_weather", DsType.DASH_DATA)).tiles.getValue("t-sky")
        assertEquals(7.6, v.value!!, 0.0)
        assertEquals(
            DashWeather(
                "rain", true, 11, 4, 40, "見本の町",
                listOf(WeatherHour("15:00", "rain", 8, 60), WeatherHour("18:00", "cloudy", 6, null)), listOf(WeatherDay("2026-12-26", "clear", 12, 1, 0)),
            ),
            v.weather,
        )
        assertEquals("obs_offline", ButtonResult.parse(frame("button_result_obs_offline", DsType.BUTTON_RESULT)).reason)
        assertEquals(R.string.result_obs_offline, overlayText(Overlay(false, "obs_offline", null, 0)).id)
    }

    @Test
    fun timerDone() {
        assertEquals(TimerDone("b-timer"), TimerDone.parse(frame("timer_done", DsType.TIMER_DONE)))
    }

    @Test
    fun nowPlaying() {
        assertEquals(
            NowPlaying("Sample Song", "Sample Artist", true, 30_000, 180_000, 1),
            NowPlaying.parse(frame("now_playing", DsType.NOW_PLAYING)),
        )
        assertEquals(NowPlaying("Sample Song", "", false, 1_500, 180_000, canSeek = true), NowPlaying.parse(frame("now_playing_seekable", DsType.NOW_PLAYING)))
        val empty = NowPlaying.parse(frame("now_playing_empty", DsType.NOW_PLAYING))
        assertEquals(NowPlaying("", "", false), empty)
        assertNull(NowPlayingClock.song(empty))
    }

    @Test
    fun nowPlayingArtAndButtonArt() {
        val art = frame("now_playing_art", DsType.NOW_PLAYING_ART)
        assertEquals(1L, NowPlayingArt.parse(art))
        assertEquals(0xFF.toByte(), art[NowPlayingArt.HEADER]) // JPEG の頭
        val b = frame("button_art", DsType.BUTTON_ART)
        assertEquals("0123456789abcdef", ButtonArt.parse(b))
        assertEquals(0x89.toByte(), b[ButtonArt.HEADER]) // PNG の頭
    }

    @Test
    fun mediaCommandAndReject() {
        assertArrayEquals(frame("media_command", DsType.MEDIA_COMMAND), MediaCommand(MediaCommand.NEXT).toJson())
        assertArrayEquals(frame("media_command_seek", DsType.MEDIA_COMMAND), MediaCommand(MediaCommand.SEEK, 90_000).toJson())
        assertEquals(RejectMsg(DsType.MEDIA_COMMAND, "panic"), RejectMsg.parse(frame("reject_media_command_panic", DsType.REJECT)))
    }

    @Test
    fun textSendWritesTheSameBytes() {
        assertArrayEquals(frame("text_send_type_enter", DsType.TEXT_SEND), TextSend(1, "こんにちは", TextSend.TYPE, enter = true).toJson())
        assertArrayEquals(frame("text_send_clipboard_no_enter", DsType.TEXT_SEND), TextSend(2, "abc", TextSend.CLIPBOARD).toJson())
    }

    @Test
    fun textResultAndClipboard() {
        assertEquals(TextResult(1, true, null), TextResult.parse(frame("text_result_ok", DsType.TEXT_RESULT)))
        assertEquals(TextResult(3, false, "disabled"), TextResult.parse(frame("text_result_disabled", DsType.TEXT_RESULT)))
        assertArrayEquals(frame("clipboard_get", DsType.CLIPBOARD_GET), ClipboardGet(5).toJson())
        assertEquals(ClipboardText(5, true, "Sample clipboard text", null), ClipboardText.parse(frame("clipboard_text", DsType.CLIPBOARD_TEXT)))
        assertEquals(ClipboardText(6, false, null, "not_found"), ClipboardText.parse(frame("clipboard_text_not_found", DsType.CLIPBOARD_TEXT)))
    }
}
