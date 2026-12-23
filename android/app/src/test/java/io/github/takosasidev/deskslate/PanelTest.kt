// T1 パネルの単体テスト: パネルのメッセージの読み書き(ベクタは frames.json と同じ形。ButtonLive と force は手書き)、ページの決め方
// (ShowPage と自動の切り替えのオンとオフ・force・左右)、ボタンに出す値、押下の追跡(pressId・2 秒の応答なし・遅れた結果)、結果の文、
// 記号 48 個の名前と 8 色(PC の PanelLimits と同じ名前)。
package io.github.takosasidev.deskslate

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
            ),
            Glyphs.ICON_NAMES,
        )
        Glyphs.ICON_NAMES.forEach { assertNotNull(it, Glyphs.icon(it)) }
        assertEquals(48, Glyphs.ICON_NAMES.map { Glyphs.icon(it) }.toSet().size)
        assertNull(Glyphs.icon("rocket"))
        assertNull(Glyphs.icon("Play"))
        assertNull(Glyphs.icon(null))
    }

    /** PC の下絵と記号の選びは、この絵を書き出した docs/test-vectors/key-icons.json をそのまま描く。絵を直した時は、落ちた後にできる build/key-icons.json を写す。 */
    @Test
    fun iconShapesAreTheOnesThePcDraws() {
        val icons = Glyphs.ICON_NAMES.joinToString(",\n") { "    \"$it\": \"${lines(Glyphs.icon(it)!!)}\"" }
        val now = "{\n  \"note\": \"ボタンの記号 48 個の線(24×24 の升、太さ 1.8、端は丸)。端末の Glyphs.kt から書き出した物で、PC の下絵もこれを描く\",\n  \"icons\": {\n$icons\n  }\n}\n"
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
