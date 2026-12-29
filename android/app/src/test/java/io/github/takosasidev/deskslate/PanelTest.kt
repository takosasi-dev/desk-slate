// T1 パネルの単体テスト: パネルのメッセージの読み書き(ベクタは frames.json と同じ形。ButtonLive と force は手書き)、ページの決め方
// (ShowPage と自動の切り替えのオンとオフ・force・左右)、ボタンに出す値、押下の追跡(pressId・2 秒の応答なし・遅れた結果)、結果の文、
// 記号 57 個の名前と 8 色(PC の PanelLimits と同じ名前)。
package io.github.takosasidev.deskslate

import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathNode
import androidx.compose.ui.graphics.vector.VectorPath
import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.Hex
import org.json.JSONArray
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.File
import java.math.BigDecimal
import java.math.RoundingMode
import java.net.ProtocolException

class PanelTest {
    private val vectors = JSONArray(
        """
        [
          {"name": "panel_layout_two_pages", "type": 81, "payloadHex": "7B227061676573223A5B7B226964223A22702D776F726B222C226E616D65223A225C75344635435C7536393644222C22726F7773223A332C22636F6C73223A352C22627574746F6E73223A5B7B226964223A22622D6D6F6465222C22726F77223A302C22636F6C223A302C226C6162656C223A225C75344635435C75363936445C75333045325C75333046435C7533304339222C22636F6C6F72223A22626C7565222C2269636F6E223A22706C6179227D2C7B226964223A22622D6275696C64222C22726F77223A312C22636F6C223A322C226C6162656C223A224275696C64222C22636F6C6F72223A2267726179227D5D7D2C7B226964223A22702D656D707479222C226E616D65223A22456D707479222C22726F7773223A322C22636F6C73223A322C22627574746F6E73223A5B5D7D5D7D", "encodedHex": "51000001347B227061676573223A5B7B226964223A22702D776F726B222C226E616D65223A225C75344635435C7536393644222C22726F7773223A332C22636F6C73223A352C22627574746F6E73223A5B7B226964223A22622D6D6F6465222C22726F77223A302C22636F6C223A302C226C6162656C223A225C75344635435C75363936445C75333045325C75333046435C7533304339222C22636F6C6F72223A22626C7565222C2269636F6E223A22706C6179227D2C7B226964223A22622D6275696C64222C22726F77223A312C22636F6C223A322C226C6162656C223A224275696C64222C22636F6C6F72223A2267726179227D5D7D2C7B226964223A22702D656D707479222C226E616D65223A22456D707479222C22726F7773223A322C22636F6C73223A322C22627574746F6E73223A5B5D7D5D7D"},
          {"name": "button_press", "type": 82, "payloadHex": "7B22627574746F6E4964223A22622D6D6F6465222C2270726573734964223A377D", "encodedHex": "52000000217B22627574746F6E4964223A22622D6D6F6465222C2270726573734964223A377D"},
          {"name": "button_result_ok", "type": 83, "payloadHex": "7B2270726573734964223A372C226F6B223A747275657D", "encodedHex": "53000000177B2270726573734964223A372C226F6B223A747275657D"},
          {"name": "button_result_exit_code", "type": 83, "payloadHex": "7B2270726573734964223A382C226F6B223A66616C73652C22726561736F6E223A22657869745F636F6465222C2264657461696C223A2233227D", "encodedHex": "530000003A7B2270726573734964223A382C226F6B223A66616C73652C22726561736F6E223A22657869745F636F6465222C2264657461696C223A2233227D"},
          {"name": "show_page", "type": 84, "payloadHex": "7B22706167654964223A22702D656D707479227D", "encodedHex": "54000000147B22706167654964223A22702D656D707479227D"}
        ]
        """,
    )

    /** ベクタの枠を読み、type と中身を返す(枠の書き方も同じバイトになることを確かめる)。 */
    private fun frame(name: String): ByteArray {
        for (i in 0 until vectors.length()) {
            val c = vectors.getJSONObject(i)
            if (c.getString("name") != name) continue
            val encoded = Hex.parse(c.getString("encodedHex"))
            val f = FrameCodec.read(ByteArrayInputStream(encoded))!!
            assertEquals(name, c.getInt("type"), f.type)
            assertArrayEquals(name, Hex.parse(c.getString("payloadHex")), f.payload)
            assertArrayEquals(name, encoded, FrameCodec.encode(f.type, f.payload))
            return f.payload
        }
        throw AssertionError("no vector $name")
    }

    private val layout = PanelLayout(
        listOf(
            PanelPage(
                "p-work", "作業", 3, 5,
                listOf(PanelButton("b-mode", 0, 0, "作業モード", "blue", "play"), PanelButton("b-build", 1, 2, "Build", "gray", null)),
            ),
            PanelPage("p-empty", "Empty", 2, 2, emptyList()),
        ),
    )

    private fun expectProtocolError(json: String, parse: (ByteArray) -> Any) {
        try {
            parse(json.toByteArray())
            fail(json)
        } catch (_: ProtocolException) {
        }
    }

    // ---- メッセージ ----

    @Test
    fun typeNumbersMatchSpec() {
        assertEquals(0x51, DsType.PANEL_LAYOUT)
        assertEquals(0x52, DsType.BUTTON_PRESS)
        assertEquals(0x53, DsType.BUTTON_RESULT)
        assertEquals(0x54, DsType.SHOW_PAGE)
    }

    @Test
    fun panelLayoutFromPc() {
        assertEquals(layout, PanelLayout.parse(frame("panel_layout_two_pages")))
    }

    @Test
    fun buttonPressIsTheSameBytesAsPc() {
        assertArrayEquals(frame("button_press"), ButtonPress("b-mode", 7).toJson())
    }

    @Test
    fun buttonResults() {
        assertEquals(ButtonResult(7, ok = true, reason = null, detail = null), ButtonResult.parse(frame("button_result_ok")))
        assertEquals(ButtonResult(8, ok = false, reason = "exit_code", detail = "3"), ButtonResult.parse(frame("button_result_exit_code")))
    }

    @Test
    fun showPage() {
        assertEquals(ShowPage("p-empty"), ShowPage.parse(frame("show_page")))
    }

    @Test
    fun unknownFieldsAreIgnoredAndNullIconIsNone() {
        val l = PanelLayout.parse(
            """{"pages":[{"id":"p","name":"n","rows":2,"cols":2,"extra":1,"buttons":[{"id":"b","row":1,"col":1,"label":"x","color":"red","icon":null,"more":"y"}]}],"v":2}""".toByteArray(),
        )
        assertEquals(PanelButton("b", 1, 1, "x", "red", null), l.pages[0].buttons[0])
        assertEquals(ButtonResult(1, true, null, null), ButtonResult.parse("""{"pressId":1,"ok":true,"reason":null,"x":0}""".toByteArray()))
    }

    @Test
    fun rowsAndColsAreClampedAndOutsideButtonsDropped() {
        val l = PanelLayout.parse(
            """{"pages":[{"id":"p","name":"n","rows":9,"cols":0,"buttons":[
                {"id":"in","row":5,"col":1,"label":"a","color":"red"},
                {"id":"out","row":6,"col":0,"label":"b","color":"red"},
                {"id":"neg","row":-1,"col":0,"label":"c","color":"red"}]}]}""".toByteArray(),
        )
        val p = l.pages[0]
        assertEquals(6, p.rows)
        assertEquals(2, p.cols)
        assertEquals(listOf("in"), p.buttons.map { it.id })
    }

    @Test
    fun missingRequiredFieldsAreProtocolExceptions() {
        listOf(
            """{}""",
            """{"pages":[{"id":"p","name":"n","cols":2,"buttons":[]}]}""", // rows が無い
            """{"pages":[{"id":"p","name":"n","rows":2,"cols":2}]}""", // buttons が無い
            """{"pages":[{"id":"p","name":"n","rows":2,"cols":2,"buttons":[{"id":"b","row":0,"col":0,"color":"red"}]}]}""", // label が無い
            """{"pages":[{"id":"p","name":"n","rows":"x","cols":2,"buttons":[]}]}""", // 型が違う
            "not json",
        ).forEach { expectProtocolError(it, PanelLayout::parse) }
        expectProtocolError("""{"ok":true}""", ButtonResult::parse)
        expectProtocolError("""{"pressId":1}""", ButtonResult::parse)
        expectProtocolError("""{}""", ShowPage::parse)
    }

    // ---- ページの決め方 ----

    @Test
    fun newLayoutKeepsCurrentPageOrFallsBackToFirst() {
        assertEquals("p-empty", Pages.afterLayout(layout, "p-empty"))
        assertEquals("p-work", Pages.afterLayout(layout, "gone"))
        assertEquals("p-work", Pages.afterLayout(layout, null))
        assertNull(Pages.afterLayout(PanelLayout(emptyList()), "p-work"))
    }

    @Test
    fun showPageFollowsOnlyWhenAutoIsOn() {
        assertEquals("p-empty", Pages.onShowPage(layout, "p-work", "p-empty", auto = true))
        // オフなら無視(FR-11)
        assertEquals("p-work", Pages.onShowPage(layout, "p-work", "p-empty", auto = false))
        // 並びに無いページと、並びがまだ無いときも今のまま
        assertEquals("p-work", Pages.onShowPage(layout, "p-work", "gone", auto = true))
        assertNull(Pages.onShowPage(null, null, "p-work", auto = true))
    }

    @Test
    fun showPageForceReadsTrueOnly() {
        // PC の ShowPageMsg は Force が null なら書かない(WhenWritingNull)
        assertEquals(ShowPage("p-empty", force = true), ShowPage.parse("""{"pageId":"p-empty","force":true}""".toByteArray()))
        assertEquals(ShowPage("p-empty", force = false), ShowPage.parse("""{"pageId":"p-empty","force":false}""".toByteArray()))
        assertEquals(ShowPage("p-empty", force = false), ShowPage.parse("""{"pageId":"p-empty","force":null}""".toByteArray()))
        assertEquals(ShowPage("p-empty", force = false), ShowPage.parse("""{"pageId":"p-empty","force":"true"}""".toByteArray()))
        assertEquals(ShowPage("p-empty", force = false), ShowPage.parse("""{"pageId":"p-empty"}""".toByteArray()))
    }

    @Test
    fun forceMovesEvenWhenAutoIsOff() {
        // ボタン(ページへ移る)からの物は「自動で切り替える」がオフでも移る
        assertEquals("p-empty", Pages.onShowPage(layout, "p-work", "p-empty", auto = false, force = true))
        assertEquals("p-empty", Pages.onShowPage(layout, "p-work", "p-empty", auto = true, force = true))
        assertEquals("p-work", Pages.onShowPage(layout, "p-work", "p-empty", auto = false, force = false))
        // force でも並びに無いページへは移らない
        assertEquals("p-work", Pages.onShowPage(layout, "p-work", "gone", auto = false, force = true))
        assertNull(Pages.onShowPage(null, null, "p-work", auto = false, force = true))
    }

    // ---- フォルダ ----

    /** a と b はふつうのページ、f と g はフォルダ。 */
    private val folders = PanelLayout(
        listOf(PanelPage("f", "道具", 2, 2, emptyList(), folder = true), PanelPage("a", "A", 2, 2, emptyList()), PanelPage("b", "B", 2, 2, emptyList()), PanelPage("g", "録画", 2, 2, emptyList(), folder = true)),
    )

    @Test
    fun foldersAreNotInTheRowOfPagesAndNeverTheFirstPage() {
        assertEquals(listOf("a", "b"), Pages.row(folders).map { it.id })
        assertEquals("a", Pages.afterLayout(folders, null))
        assertEquals("a", Pages.afterLayout(folders, "gone"))
        // 開いている間に並びが届いても、フォルダのまま
        assertEquals("f", Pages.afterLayout(folders, "f"))
        // 全部がフォルダの並び(PC は作らない)でも、何も出ない画面にはしない
        val only = PanelLayout(folders.pages.filter { it.folder })
        assertEquals(listOf("f", "g"), Pages.row(only).map { it.id })
        assertEquals("f", Pages.afterLayout(only, null))
    }

    @Test
    fun folderRemembersThePageItWasOpenedFrom() {
        assertEquals(listOf("b"), Pages.trail(folders, "b", "f", emptyList()))
        // フォルダの中のフォルダ: 1 つずつ戻る
        assertEquals(listOf("b", "f"), Pages.trail(folders, "f", "g", listOf("b")))
        // 途中のフォルダへ戻るボタンなら、道もそこまで戻す(行き来しても伸びない)
        assertEquals(listOf("b"), Pages.trail(folders, "g", "f", listOf("b", "f")))
        // 同じフォルダをもう一度開いても伸びない
        assertEquals(listOf("b"), Pages.trail(folders, "f", "f", listOf("b")))
        // ふつうのページへ出たら忘れる
        assertEquals(emptyList<String>(), Pages.trail(folders, "f", "a", listOf("b")))
        assertEquals(emptyList<String>(), Pages.trail(folders, "a", "b", emptyList()))
        assertEquals(emptyList<String>(), Pages.trail(null, "f", "g", listOf("b")))
    }

    /** 固定のボタンは同じ ID で何ページにもあり、升の数はページごとに違う。フォルダは、押した時に見えていた鍵から開く。 */
    @Test
    fun folderOpensFromTheKeyOnThePageItWasPressedOn() {
        fun page(id: String, rows: Int, cols: Int, vararg keys: PanelButton) = PanelPage(id, id, rows, cols, keys.toList())
        val pin = PanelButton("pin", 1, 1, "道具", "gray", "folder")
        val l = PanelLayout(listOf(page("a", 2, 2, pin), page("b", 4, 5, pin, PanelButton("only-b", 0, 0, "x", "gray", null))))
        assertEquals(TransformOrigin(0.75f, 0.75f), l.spotOf("a", "pin"))
        assertEquals(TransformOrigin(0.3f, 0.375f), l.spotOf("b", "pin"))
        // 押したページに無い(PC から替わった、並びが替わった)なら、ほかのページの物。どこにも無ければ真ん中
        assertEquals(TransformOrigin(0.1f, 0.125f), l.spotOf("a", "only-b"))
        assertEquals(TransformOrigin(0.75f, 0.75f), l.spotOf(null, "pin"))
        assertEquals(TransformOrigin.Center, l.spotOf("a", "gone"))
        assertEquals(TransformOrigin.Center, l.spotOf("a", null))
    }

    @Test
    fun backGoesToTheLastPageThatStillExists() {
        assertEquals("b", Pages.back(folders, listOf("b")))
        assertEquals("f", Pages.back(folders, listOf("b", "f")))
        assertEquals("b", Pages.back(folders, listOf("b", "gone")))
        // 来た道が無い(つなぎ直した後など)なら、先頭のふつうのページ
        assertEquals("a", Pages.back(folders, emptyList()))
        assertEquals("a", Pages.back(folders, listOf("gone")))
    }

    @Test
    fun deletedFolderFallsBackToThePageItWasOpenedFrom() {
        val without = PanelLayout(folders.pages.filter { it.id != "f" })
        assertEquals("b", Pages.afterLayout(without, "f", listOf("b")))
        assertEquals("a", Pages.afterLayout(without, "f", emptyList()))
        // 戻る先のページだけが消えた: 開いているフォルダはそのままで、消えた分は道から落ちる
        val noB = PanelLayout(folders.pages.filter { it.id != "b" })
        assertEquals("f", Pages.afterLayout(noB, "f", listOf("b")))
        assertEquals(emptyList<String>(), Pages.trail(noB, "f", "f", listOf("b")))
    }

    @Test
    fun movingBetweenPagesKeepsTheWayBackInTheState() {
        val st = UiState(layout = folders, pageId = "b").onPage("f")
        assertEquals("f" to listOf("b"), st.pageId to st.trail)
        assertEquals("a" to emptyList<String>(), st.onPage("a").let { it.pageId to it.trail })
    }

    // ---- 音量のつまみとタイマーの知らせ ----

    @Test
    fun dialShowsTheFingerThenThePcAndMinusWhenUnknown() {
        val st = UiState(levels = mapOf("d" to 40, "gone" to -1), dials = mapOf("d" to 62))
        assertEquals(62, st.dialLevel("d"))
        assertEquals(40, st.copy(dials = emptyMap()).dialLevel("d"))
        assertEquals(-1, st.dialLevel("gone"))
        assertEquals(-1, st.dialLevel("none"))
    }

    /** 真ん中のあるつまみ: 50 が 0、上が +、下が -(半角のハイフン。輪の中に入る幅)。真ん中の近くでは、真ん中に吸い付く。 */
    @Test
    fun aMidDialShowsTheSideAndCatchesAtTheMiddle() {
        assertEquals(listOf("-100", "-50", "-2", "0", "+2", "+50", "+100"), listOf(0, 25, 49, 50, 51, 75, 100).map(MidDial::number))
        assertEquals(listOf(47, 50, 50, 50, 50, 50, 53), (47..53).map(MidDial::caught))
        assertEquals(listOf(0, 100), listOf(0, 100).map(MidDial::caught))
    }

    /** 輪の目盛り: 真ん中の 1 本はいつも点き、そこから動かした側へ点いていく。 */
    @Test
    fun aMidDialLightsFromTheMiddle() {
        fun lit(value: Float) = (0 until 25).filter { MidDial.lit(value / 100f * 24, it, 12) >= 1f }
        assertEquals(listOf(12), lit(50f))
        assertEquals((12..24).toList(), lit(100f))
        assertEquals((0..12).toList(), lit(0f))
        assertEquals((12..18).toList(), lit(75f))
        assertEquals("途中は、先の 1 本が半分だけ点く", 0.5f, MidDial.lit(13.5f, 14, 12), 0.001f)
        assertEquals(0f, MidDial.lit(13.5f, 11, 12), 0f)
    }

    @Test
    fun dialLevelsAreReadLooselyAndClampedWhenSent() {
        assertEquals(0x5C, DsType.TIMER_DONE)
        assertEquals(0x5D, DsType.DIAL_SET)
        // 数でない物はその項目だけ飛ばす。levels が無い・形が違うのは古い PC と同じ
        assertEquals(mapOf("a" to 45, "b" to -1), ButtonLive.parse("""{"values":{},"levels":{"a":45,"b":-1,"c":"9","d":null}}""".toByteArray()).levels)
        assertEquals(emptyMap<String, Int>(), ButtonLive.parse("""{"values":{},"levels":[]}""".toByteArray()).levels)
        assertEquals("""{"buttonId":"d","volume":100}""", String(DialSet("d", 140).toJson(), Charsets.UTF_8))
        assertEquals("""{"buttonId":"d","volume":0}""", String(DialSet("d", -3).toJson(), Charsets.UTF_8))
    }

    @Test
    fun ringingEndsWhenTheTimerLeavesZeroOrDisappears() {
        val ringing = listOf(Ring("t1", 9_000), Ring("t2", 9_000))
        // 知らせの前に送られた値が後から届いても、まだ鳴っている
        assertEquals(ringing, Ringing.afterLive(ringing, mapOf("t1" to "0:02"), mapOf("t1" to "0:01")))
        assertEquals(ringing, Ringing.afterLive(ringing, mapOf("t1" to "0:01"), mapOf("t1" to "0:00")))
        // 変わった物だけが届く(何も書いていなければ、そのまま)
        assertEquals(ringing, Ringing.afterLive(ringing, mapOf("t1" to "0:00", "t2" to "0:00"), emptyMap()))
        // 止めた・1 分が過ぎた・もう一度始めた
        assertEquals(listOf("t2"), Ringing.afterLive(ringing, mapOf("t1" to "0:00", "t2" to "0:00"), mapOf("t1" to "3:00")).map { it.buttonId })
        // ボタンが消えた
        val l = PanelLayout(listOf(PanelPage("p", "P", 1, 1, listOf(PanelButton("t2", 0, 0, "麺", "red", null)))))
        assertEquals(listOf("t2"), Ringing.afterLayout(ringing, l).map { it.buttonId })
    }

    @Test
    fun ringingNeverStaysForeverEvenIfThePcSaysNothing() {
        val one = Ringing.start(emptyList(), "t1", 1_000)
        val two = Ringing.start(one, "t2", 5_000)
        assertEquals(listOf("t1", "t2"), two.map { it.buttonId })
        // PC が点滅させる 1 分の間は出し続ける
        assertEquals(two, Ringing.tick(two, 61_000))
        assertEquals(listOf("t2"), Ringing.tick(two, 1_000 + Ringing.MAX_MS).map { it.buttonId })
        assertEquals(emptyList<Ring>(), Ringing.tick(two, 5_000 + Ringing.MAX_MS))
        // 同じタイマーがまた鳴ったら、後ろに回して数え直す
        val again = Ringing.start(two, "t1", 30_000)
        assertEquals(listOf("t2" to 5_000 + Ringing.MAX_MS, "t1" to 30_000 + Ringing.MAX_MS), again.map { it.buttonId to it.until })
        assertEquals(listOf("t1"), Ringing.stop(again, "t2").map { it.buttonId })
    }

    /** フォルダの中にいる間も、札と列は、戻る先のふつうのページを指す(先頭へ流して戻って来ない)。 */
    @Test
    fun theRowStaysOnThePageAFolderWasOpenedFrom() {
        assertEquals("b", Pages.base(folders, "b", emptyList()))
        assertEquals("b", Pages.base(folders, "f", listOf("b")))
        assertEquals("b", Pages.base(folders, "g", listOf("b", "f")))
        // 来た道が分からなければ先頭
        assertEquals("a", Pages.base(folders, "f", emptyList()))
        assertEquals("a", Pages.base(folders, "f", listOf("gone")))
        assertEquals("a", Pages.base(folders, null, emptyList()))
        assertEquals(null, Pages.base(PanelLayout(emptyList()), null, emptyList()))

        assertEquals("f", Pages.folder(folders, "f")?.id)
        assertEquals(null, Pages.folder(folders, "a"))
        assertEquals(null, Pages.folder(folders, "gone"))
        // 全部がフォルダなら、ふつうのページとして並べる(戻る先が無い)
        val only = PanelLayout(folders.pages.filter { it.folder })
        assertEquals(null, Pages.folder(only, "g"))
        assertEquals("g", Pages.base(only, "g", emptyList()))
    }

    /** フォルダを開いている間に、前面のアプリに合わせた切り替えが来たら、そのページへ出る(戻り道は残さない)。 */
    @Test
    fun anAutomaticSwitchLeavesTheFolder() {
        val inside = UiState(layout = folders, pageId = "b").onPage("f")
        val moved = inside.onPage(Pages.onShowPage(folders, inside.pageId, "a", auto = true))
        assertEquals("a" to emptyList<String>(), moved.pageId to moved.trail)
        val stays = inside.onPage(Pages.onShowPage(folders, inside.pageId, "a", auto = false))
        assertEquals("f" to listOf("b"), stays.pageId to stays.trail)
    }

    /** 押して話すの途中で前面のアプリが替わっても、離すまでページを替えない(替えるとボタンが消えて、PC のキーまで離れる)。 */
    @Test
    fun anAutomaticSwitchWaitsWhileAButtonIsHeld() {
        val held = UiState(layout = folders, pageId = "b", holding = "talk")
        val later = held.onAuto(ShowPage("a", force = false))
        assertEquals("押している間は、そのまま", "b" to "talk", later.pageId to later.holding)
        val up = later.released()
        assertEquals("離したら移る", "a" to null, up.pageId to up.holding)
        assertEquals("覚えておくのは 1 回だけ", "b", up.onPage("b").released().pageId)

        // その間にもう一度替わったら、新しいほう(元のアプリへ戻ったなら、今のページのまま)
        assertEquals("b", later.onAuto(ShowPage("b", force = false)).released().pageId)
        // 並びが送り直されても忘れない。行き先が消えたら、今のまま
        assertEquals("a", later.onPage(Pages.afterLayout(folders, later.pageId, later.trail)).released().pageId)
        assertEquals("b", later.copy(layout = PanelLayout(folders.pages.filter { it.id != "a" })).released().pageId)
        // その間に自分で替えたら、そちら
        assertEquals("f", later.onPage("f").released().pageId)
    }

    /** 音量のつまみをなぞっている間も同じ。指が離れる(両方の指があれば、両方が離れる)まで、ページもタブも替えない。 */
    @Test
    fun anAutomaticSwitchWaitsWhileADialIsTurned() {
        val turning = UiState(layout = folders, pageId = "b").dialTouch(true)
        val later = turning.onAuto(ShowPage("a", force = false))
        assertEquals("b", later.pageId)
        assertEquals("まだなぞっている", "b", later.dialTouch(true).pageId)
        assertEquals("離したら移る", "a", later.dialTouch(false).pageId)
        assertEquals("覚えておくのは 1 回だけ", "b", later.dialTouch(false).onPage("b").dialTouch(false).pageId)

        val both = later.copy(holding = "talk")
        assertEquals("b", both.dialTouch(false).pageId)
        assertEquals("a", both.dialTouch(false).released().pageId)
        assertEquals("a", both.released().dialTouch(false).pageId)
    }

    /** 待つのは、押している間の、自動の切り替えだけ。 */
    @Test
    fun onlyAnAutomaticSwitchWaitsAndOnlyWhileHeld() {
        val free = UiState(layout = folders, pageId = "b")
        assertEquals("a", free.onAuto(ShowPage("a", force = false)).pageId)
        val held = free.copy(holding = "talk")
        // 別の指でページのボタンを押した
        assertEquals("a", held.onAuto(ShowPage("a", force = true)).pageId)
        // 自動の切り替えがオフ・知らないページなら、離しても移らない
        assertEquals("b", held.copy(autoPage = false).onAuto(ShowPage("a", force = false)).released().pageId)
        assertEquals("b", held.onAuto(ShowPage("gone", force = false)).released().pageId)
    }

    // ---- ボタンに出す値(ButtonLive 0x55) ----

    @Test
    fun buttonLiveReadsStringsAndSkipsOthers() {
        assertEquals(0x55, DsType.BUTTON_LIVE)
        // PC の ButtonLiveMsg を MessageJson で書いた形(日本語は \u にしない)
        assertEquals(
            ButtonLive(mapOf("b-clock" to "12:34", "b-cpu" to "37%", "b-mute" to "消音")),
            ButtonLive.parse("""{"values":{"b-clock":"12:34","b-cpu":"37%","b-mute":"消音"}}""".toByteArray()),
        )
        // 毎秒届くので甘く読む: 文字でない値はその項目だけ飛ばす
        assertEquals(ButtonLive(mapOf("a" to "1")), ButtonLive.parse("""{"values":{"a":"1","b":2,"c":null,"d":{}},"x":0}""".toByteArray()))
        assertEquals(ButtonLive(emptyMap()), ButtonLive.parse("""{"values":{}}""".toByteArray()))
        listOf("""{}""", """{"values":[]}""", """{"values":"x"}""", "not json").forEach { expectProtocolError(it, ButtonLive::parse) }
    }

    @Test
    fun liveValuesAreMergedNotReplaced() {
        // つないだ直後は全部、その後は変わった物だけ届く
        var live = Live.merge(emptyMap(), mapOf("clock" to "12:34", "cpu" to "10%"))
        live = Live.merge(live, mapOf("cpu" to "11%"))
        assertEquals(mapOf("clock" to "12:34", "cpu" to "11%"), live)
        // 空の文字はその値を消す(仮決め)
        live = Live.merge(live, mapOf("clock" to ""))
        assertEquals(mapOf("cpu" to "11%"), live)
        // 並びに無い ID も残す(並びより先に届いた物・トグルで並びが送り直された時)
        assertEquals("1", Live.merge(live, mapOf("later" to "1"))["later"])
    }

    @Test
    fun liveTextIsOneShortLineOrNothing() {
        val values = mapOf(
            "clock" to "12:34", "blank" to "  ", "lines" to "a\nb\tc", "long" to "0123456789abcdefghijXYZ",
            "wide" to "😀".repeat(21),
        )
        assertEquals("12:34", Live.text(values, "clock"))
        // 届いていないボタンは今のまま(値の行を出さない)
        assertNull(Live.text(values, "none"))
        assertNull(Live.text(values, "blank"))
        assertEquals("a b c", Live.text(values, "lines"))
        assertEquals("0123456789abcdefghij", Live.text(values, "long"))
        // サロゲートの組を割らない
        assertEquals("😀".repeat(20), Live.text(values, "wide"))
    }

    // ---- 押下と結果 ----

    @Test
    fun pressIdGrowsWithEveryPressAndAcrossSessions() {
        val t = PressTracker()
        assertEquals(1L, t.press("a", 0))
        assertEquals(2L, t.press("a", 10))
        assertEquals(3L, t.press("b", 20))
        t.clear()
        assertEquals(4L, t.press("a", 30))
    }

    @Test
    fun sameButtonIsPendingUntilResultOrNoResponse() {
        // 結果待ちの間は同じボタンを送らない(Connector.press が pending を見る)。別のボタンは押せる
        val t = PressTracker()
        assertFalse(t.pending("a"))
        val id = t.press("a", 1_000)
        assertTrue(t.pending("a"))
        assertFalse(t.pending("b"))
        t.result(ButtonResult(id, false, "not_approved", null), 1_050)
        assertFalse(t.pending("a"))
        t.press("a", 2_000)
        assertTrue(t.pending("a"))
        t.tick(2_000 + PressTracker.ACK_MS) // 応答なし: 待ちは終わり、押し直せる
        assertFalse(t.pending("a"))
        t.press("a", 5_000)
        t.clear() // セッションが変わったら待ちも消える
        assertFalse(t.pending("a"))
    }

    @Test
    fun waitingListsTheButtonsWhoseResultIsStillOpen() {
        val t = PressTracker()
        val a = t.press("a", 0)
        t.press("b", 100)
        t.press("held", 100, hold = true) // 押したままのボタンは沈んだ鍵が答え
        assertEquals(setOf("a", "b"), t.waiting)
        t.result(ButtonResult(a, true, null, null), 300)
        assertEquals(setOf("b"), t.waiting)
        t.tick(2_100) // 応答なし: もう待っていない
        assertTrue(t.waiting.isEmpty())
    }

    @Test
    fun successIsShownForOneSecondAndFailureLongEnoughToRead() {
        val t = PressTracker()
        val id = t.press("a", 1_000)
        assertTrue(t.result(ButtonResult(id, true, null, null), 1_300))
        assertEquals(Overlay(true, null, null, 2_300), t.overlays["a"])
        assertEquals(2_300L, t.nextDue())
        assertFalse(t.tick(2_299))
        assertTrue(t.tick(2_300))
        assertTrue(t.overlays.isEmpty())
        assertNull(t.nextDue())
        // 断りと失敗は理由を読むので長く
        val b = t.press("b", 5_000)
        t.result(ButtonResult(b, false, "not_found", null), 5_100)
        assertEquals(Overlay(false, "not_found", null, 7_600), t.overlays["b"])
    }

    @Test
    fun noResultForTwoSecondsIsNoResponse() {
        // AC-46 の端末側: 結果が 2 秒返らないボタンが「応答なし」になる
        val t = PressTracker()
        t.press("a", 1_000)
        assertEquals(3_000L, t.nextDue())
        assertFalse(t.tick(2_999))
        assertNull(t.overlays["a"])
        assertTrue(t.tick(3_000))
        val o = t.overlays["a"]!!
        assertEquals(PressTracker.NO_RESPONSE, o.reason)
        assertEquals(R.string.result_no_response, overlayText(o).id)
        assertFalse(t.tick(5_499))
        assertTrue(t.tick(5_500))
        assertTrue(t.overlays.isEmpty())
    }

    @Test
    fun lateResultStillReplacesNoResponse() {
        // スクリプトは終わるまで結果が来ない: 応答なしの後でも、届いた結果を重ねる
        val t = PressTracker()
        val id = t.press("a", 0)
        t.tick(2_000)
        assertTrue(t.result(ButtonResult(id, false, "exit_code", "3"), 2_500))
        assertEquals(Overlay(false, "exit_code", "3", 5_000), t.overlays["a"])
        // 2 回目の結果と知らない番号は捨てる
        assertFalse(t.result(ButtonResult(id, true, null, null), 2_600))
        assertFalse(t.result(ButtonResult(99, true, null, null), 2_600))
        assertEquals(Overlay(false, "exit_code", "3", 5_000), t.overlays["a"])
    }

    @Test
    fun newPressClearsTheButtonsOldResultOnly() {
        val t = PressTracker()
        val a = t.press("a", 0)
        val b = t.press("b", 0)
        t.result(ButtonResult(a, true, null, null), 100)
        t.result(ButtonResult(b, true, null, null), 100)
        t.press("a", 200)
        assertNull(t.overlays["a"])
        assertNotNull(t.overlays["b"])
    }

    @Test
    fun clearDropsPendingAndOverlays() {
        val t = PressTracker()
        val id = t.press("a", 0)
        t.clear()
        assertFalse(t.tick(5_000))
        assertFalse(t.result(ButtonResult(id, true, null, null), 100))
        assertTrue(t.overlays.isEmpty())
    }

    // ---- 押している間だけのボタン(docs/protocol.md の PanelLayout と ButtonHold) ----

    @Test
    fun holdIsReadFromLayoutAndFalseWhenMissing() {
        val l = PanelLayout.parse(
            """{"pages":[{"id":"p","name":"n","rows":2,"cols":2,"buttons":[
                {"id":"b1","row":0,"col":0,"label":"押して話す","color":"green","icon":"mic","hold":true},
                {"id":"b2","row":0,"col":1,"label":"x","color":"red"},
                {"id":"b3","row":1,"col":0,"label":"y","color":"red","hold":false},
                {"id":"b4","row":1,"col":1,"label":"z","color":"red","hold":"true"}]}]}""".toByteArray(),
        )
        assertEquals(PanelButton("b1", 0, 0, "押して話す", "green", "mic", hold = true), l.button("b1"))
        assertEquals(listOf(true, false, false, false), listOf("b1", "b2", "b3", "b4").map { l.button(it)!!.hold })
        assertNull(l.button("gone"))
        // 今のベクタ(hold の項目なし)は偽のまま読める
        assertFalse(PanelLayout.parse(frame("panel_layout_two_pages")).pages[0].buttons.any { it.hold })
    }

    @Test
    fun buttonHoldJsonKeepsTheContractOrder() {
        assertEquals(0x57, DsType.BUTTON_HOLD)
        assertEquals("""{"buttonId":"b1","pressId":7,"down":true}""", String(ButtonHold("b1", 7, true).toJson(), Charsets.UTF_8))
        assertEquals("""{"buttonId":"b1","pressId":7,"down":false}""", String(ButtonHold("b1", 7, false).toJson(), Charsets.UTF_8))
    }

    @Test
    fun holdResendsEvery400msWithTheSamePressIdUntilUp() {
        val h = HoldTracker()
        assertNull(h.nextDue())
        assertTrue(h.down("b1", 7, 1_000))
        assertEquals(HoldTracker.Held("b1", 7), h.held)
        assertEquals(1_400L, h.nextDue())
        assertNull(h.resend(1_399))
        assertEquals(HoldTracker.Held("b1", 7), h.resend(1_400))
        assertEquals(1_800L, h.nextDue())
        // 遅れて呼ばれても、次は呼んだ時から 400 ms 後(続けて送らない)
        assertEquals(HoldTracker.Held("b1", 7), h.resend(1_950))
        assertNull(h.resend(2_000))
        assertEquals(2_350L, h.nextDue())
        // 離す: 1 回だけ返し、送り直しも止まる
        assertEquals(HoldTracker.Held("b1", 7), h.up("b1"))
        assertNull(h.held)
        assertNull(h.nextDue())
        assertNull(h.resend(5_000))
    }

    @Test
    fun upIsReturnedOnlyOnceWhateverEndsTheHold() {
        // 離した・外へ出た(up(id))、断られた・非常停止・切断・並びの入れ替え(up())が重なっても、down=false は 1 回
        val h = HoldTracker()
        h.down("b1", 3, 0)
        val ends = listOf(h.up(), h.up("b1"), h.up(), h.up("b1"))
        assertEquals(listOf(HoldTracker.Held("b1", 3), null, null, null), ends)
        // 押し直しは新しい押下
        assertTrue(h.down("b1", 4, 100))
        assertEquals(HoldTracker.Held("b1", 4), h.up("b1"))
    }

    @Test
    fun onlyOneHoldAtATime() {
        val h = HoldTracker()
        assertTrue(h.down("b1", 1, 0))
        // 別の指で別の hold のボタン: 送らない。その指を離しても、先の押下は離さない
        assertFalse(h.down("b2", 2, 10))
        assertNull(h.up("b2"))
        assertEquals(HoldTracker.Held("b1", 1), h.held)
    }

    @Test
    fun holdResultOkIsNotShownButRefusalAndNoResponseAre() {
        val t = PressTracker()
        // 成功: 重ねない(沈んだ鍵が答え)
        val a = t.press("b1", 0, hold = true)
        assertTrue(t.result(ButtonResult(a, true, null, null), 50))
        assertNull(t.overlays["b1"])
        // 断られた: 今までどおり重ねる
        val b = t.press("b1", 1_000, hold = true)
        assertTrue(t.result(ButtonResult(b, false, "disabled", null), 1_050))
        assertEquals(Overlay(false, "disabled", null, 3_550), t.overlays["b1"])
        // 最初の down=true に 2 秒返らなければ「応答なし」。その後に成功が届いたら消す
        val c = t.press("b1", 3_000, hold = true)
        assertTrue(t.tick(5_000))
        assertEquals(PressTracker.NO_RESPONSE, t.overlays["b1"]!!.reason)
        assertTrue(t.result(ButtonResult(c, true, null, null), 5_100))
        assertNull(t.overlays["b1"])
        // pressId は普通のボタンと同じ連番
        assertEquals(c + 1, t.press("b2", 6_000))
    }

    @Test
    fun holdStopsOnPanicDisconnectAndLayoutChange() {
        val f = Features(panel = true, mixer = false, dashboard = false, scan = false, pad = false, panic = false)
        val l = PanelLayout(listOf(PanelPage("p", "n", 2, 2, listOf(PanelButton("b1", 0, 0, "t", "green", null, hold = true)))))
        assertTrue(panelOpen(true, f, false, l, "b1"))
        assertFalse(panelOpen(true, f, true, l, "b1")) // 非常停止
        assertFalse(panelOpen(false, f, false, l, "b1")) // 切れた(認証の前)
        assertFalse(panelOpen(true, f.copy(panel = false), false, l, "b1")) // 機能「パネル」がオフ
        assertFalse(panelOpen(true, null, false, l, "b1"))
        assertFalse(panelOpen(true, f, false, PanelLayout(listOf(PanelPage("p", "n", 2, 2, emptyList()))), "b1")) // 並びから消えた
        assertFalse(panelOpen(true, f, false, null, "b1"))
        // 閉じたら離す: Connector と同じ順(送り直しの時刻に関所を見て、偽なら up)
        val h = HoldTracker()
        h.down("b1", 9, 0)
        val open = panelOpen(true, f, true, l, "b1")
        val released = if (open) null else h.up()
        assertEquals(HoldTracker.Held("b1", 9), released)
        assertNull(h.resend(400))
    }

    // ---- 結果の文(画面設計書 §4.2 の表) ----

    private fun text(ok: Boolean, reason: String?, detail: String? = null) = overlayText(Overlay(ok, reason, detail, 0))

    @Test
    fun resultTextsFollowTheScreenDesign() {
        assertEquals(R.string.result_ok, text(true, null).id)
        mapOf(
            "not_approved" to R.string.result_not_approved,
            "not_found" to R.string.result_not_found,
            "busy" to R.string.result_busy,
            "timeout" to R.string.result_timeout,
            "blocked_app" to R.string.key_blocked_app,
            "panic" to R.string.result_stopped,
            "disabled" to R.string.result_disabled,
            "unknown_button" to R.string.result_unknown_button,
            PressTracker.NO_RESPONSE to R.string.result_no_response,
            // 表に無い物(仮決め)
            "launch_failed" to R.string.result_launch_failed,
            "long_press" to R.string.result_long_press,
            "something_new" to R.string.result_failed,
        ).forEach { (reason, id) -> assertEquals(reason, id, text(false, reason).id) }
        assertEquals(R.string.result_failed, text(false, null).id)
        val exit = text(false, "exit_code", "3")
        assertEquals(R.string.result_exit_code, exit.id)
        assertEquals(listOf("3"), exit.args.toList())
        assertEquals(listOf("?"), text(false, "exit_code").args.toList())
    }

    @Test
    fun overlayTones() {
        assertEquals(Tone.OK, overlayTone(Overlay(true, null, null, 0)))
        assertEquals(Tone.IDLE, overlayTone(Overlay(false, PressTracker.NO_RESPONSE, null, 0)))
        assertEquals(Tone.IDLE, overlayTone(Overlay(false, "long_press", null, 0))) // 失敗ではなく、押し方の案内
        assertEquals(Tone.PROBLEM, overlayTone(Overlay(false, "busy", null, 0)))
    }

    // ---- 記号と色(PC の PanelLimits.Icons・Colors と同じ名前) ----

    @Test
    fun iconNamesMatchPcAndAllHaveGlyphs() {
        assertEquals(
            listOf(
                "play", "pause", "next", "prev", "volumeUp", "volumeDown", "mute", "mic", "folder",
                "file", "web", "terminal", "code", "keyboard", "camera", "star", "home", "power",
                "micOff", "lock", "sleep", "pages", "text", "toggle", "layers",
                "monitor", "headphones", "chat", "mail", "calendar", "clock", "search", "copy", "paste",
                "save", "undo", "refresh", "trash", "settings", "game", "record", "image", "music",
                "bell", "bulb", "sun", "heart", "bolt",
                "sound", "stop", "timer", "stopwatch", "plus", "minus", "shuffle", "back", "close",
            ),
            Glyphs.ICON_NAMES,
        )
        Glyphs.ICON_NAMES.forEach { assertNotNull(it, Glyphs.icon(it)) }
        assertEquals(57, Glyphs.ICON_NAMES.map { Glyphs.icon(it) }.toSet().size)
        assertNull(Glyphs.icon("rocket"))
        assertNull(Glyphs.icon("Play"))
        assertNull(Glyphs.icon(null))
    }

    /** PC の下絵と記号の選びは、この絵を書き出した docs/test-vectors/key-icons.json をそのまま描く。絵を直した時は、落ちた後にできる build/key-icons.json を写す。 */
    @Test
    fun iconShapesAreTheOnesThePcDraws() {
        val icons = Glyphs.ICON_NAMES.joinToString(",\n") { "    \"$it\": \"${lines(Glyphs.icon(it)!!)}\"" }
        val now = "{\n  \"note\": \"ボタンの記号 57 個の線(24×24 の升、太さ 1.8、端は丸)。端末の Glyphs.kt から書き出した物で、PC の下絵もこれを描く\",\n  \"icons\": {\n$icons\n  }\n}\n"
        val shared = File("../../docs/test-vectors/key-icons.json")
        if (!shared.exists() || shared.readText().replace("\r\n", "\n") != now) {
            File("build/key-icons.json").writeText(now)
            fail("記号の絵が key-icons.json と違う。android/app/build/key-icons.json を docs/test-vectors/ へ写す")
        }
    }

    /** 記号の線を、SVG と WPF に共通の書き方にする。 */
    private fun lines(icon: ImageVector) = (icon.root.single() as VectorPath).pathData.joinToString("") {
        when (it) {
            is PathNode.MoveTo -> "M" + numbers(it.x, it.y)
            is PathNode.LineTo -> "L" + numbers(it.x, it.y)
            is PathNode.QuadTo -> "Q" + numbers(it.x1, it.y1, it.x2, it.y2)
            is PathNode.CurveTo -> "C" + numbers(it.x1, it.y1, it.x2, it.y2, it.x3, it.y3)
            is PathNode.ArcTo -> "A" + numbers(it.horizontalEllipseRadius, it.verticalEllipseRadius, it.theta, if (it.isMoreThanHalf) 1f else 0f, if (it.isPositiveArc) 1f else 0f, it.arcStartX, it.arcStartY)
            is PathNode.Close -> "Z"
            else -> error("PC で描けない線: $it")
        }
    }

    private fun numbers(vararg values: Float) = values.joinToString(" ") { BigDecimal(it.toDouble()).setScale(3, RoundingMode.HALF_UP).stripTrailingZeros().toPlainString() }

    @Test
    fun eightColorsAreDistinctAndUnknownIsGray() {
        val names = listOf("gray", "red", "orange", "yellow", "green", "teal", "blue", "purple")
        assertEquals(8, names.map { Palette.key(it) }.toSet().size)
        assertEquals(Palette.key("gray"), Palette.key("pink"))
    }
}
