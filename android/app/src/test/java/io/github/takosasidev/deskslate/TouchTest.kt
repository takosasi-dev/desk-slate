// 画面を PC の上で触って確かめる(窓も端末も使わない): 番号の升が電話の幅に収まる、つまみをなぞっても押した事にならない、
// 鍵はすばやく押しても沈んで見える、札の印はめくる指に付いて動く、フォルダの間は下の列が動かない、鳴っているタイマーの帯を押すと止まる。
package io.github.takosasidev.deskslate

import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.activity.ComponentActivity
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.SemanticsNodeInteraction
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.click
import androidx.compose.ui.test.getUnclippedBoundsInRoot
import androidx.compose.ui.test.hasContentDescription
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onLast
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.swipeLeft
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.unit.dp
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = TABLET)
class TouchTest {
    @get:Rule(order = 0)
    val activity = EmptyActivityRule()

    @get:Rule(order = 1)
    val compose = createAndroidComposeRule<ComponentActivity>()

    private val connector: Connector get() = Connector.get(ApplicationProvider.getApplicationContext())

    /** ペアリングの 6 桁は、電話の縦でも全部見える(PC の画面の番号と見比べる物なので、1 桁も切れてはいけない)。 */
    @Test
    @Config(qualifiers = PHONE)
    fun 番号は電話の幅でも_6_桁とも見える() {
        compose.mainClock.autoAdvance = false // 灯の明滅が終わらない
        compose.setContent { DeskSlateTheme { PairingScreen(UiState(screen = Screen.PAIRING, busy = true, pairCode = "482913"), connector) } }
        compose.mainClock.advanceTimeBy(1_000)
        val width = compose.onRoot().getUnclippedBoundsInRoot().right
        for (d in "482913") {
            val at = compose.onNodeWithText(d.toString()).getUnclippedBoundsInRoot()
            assertTrue("$d は ${at.left}〜${at.right}、画面の幅は $width", at.left >= 0.dp && at.right <= width && at.right > at.left)
        }
    }

    // ---- 音量のつまみ ----

    private val calls = ArrayList<String>()
    private val actions = KeyActions(
        press = { calls += "press $it" }, long = { calls += "long $it" }, holdDown = { calls += "down $it" }, holdUp = { calls += "up $it" },
        dialMove = { id, v -> calls += "move $id $v" }, dialEnd = { calls += "end $it" },
        turnBegin = { calls += "begin $it" }, turnMove = { id, n -> calls += "turn $id $n" }, turnEnd = { calls += "end $it" },
    )

    /** 押した・なぞった記録から、離す知らせを除いた物(離す知らせは、触っていなくても何度来てもよい。送る側が 1 回にする)。 */
    private val touched get() = calls.filter { !it.startsWith("end") }

    /** PC から届いている音量(出した後に替えられる)。 */
    private var dialLevel by mutableStateOf(0)

    private fun showDial(level: Int, enabled: Boolean = true, mid: Boolean = false, lit: Set<String> = emptySet(), fit: KeyFit = KeyFit.of(204f, 149f)) {
        val dial = PanelButton("vol", 0, 0, "ゲーム", "teal", "game", dial = true, mid = mid)
        dialLevel = level
        compose.setContent {
            DeskSlateTheme {
                androidx.compose.foundation.layout.Box(Modifier.size(420.dp, 310.dp)) {
                    ButtonGrid(
                        PanelPage("p", "P", 2, 2, listOf(dial)), fit, emptyMap(), emptySet(), mapOf("vol" to "45%"), lit, mapOf("vol" to dialLevel), emptyMap(), emptyMap(),
                        holding = null, enabled = enabled, on = actions,
                    )
                }
            }
        }
        compose.waitForIdle()
        calls.clear()
    }

    private val dialKey get() = compose.onNode(hasContentDescription("ゲーム の音量"))

    @Test
    fun つまみは軽く押すと押した事になり_音量は動かない() {
        showDial(45)
        dialKey.performClick()
        compose.waitForIdle()
        assertEquals(listOf("press vol"), touched)
    }

    @Test
    fun つまみを上へなぞると音量だけが上がり_押した事にならない() {
        showDial(45)
        dialKey.performTouchInput {
            down(center)
            repeat(12) { moveBy(Offset(0f, -10.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertTrue("$calls", touched.isNotEmpty() && touched.all { it.startsWith("move vol ") })
        val values = touched.map { it.substringAfterLast(' ').toInt() }
        assertEquals("上がり続ける", values.sorted(), values)
        // 0 から 100 が 240dp。120dp なぞったので、指が動き出すまでの遊びの分だけ 50 より少なく上がる
        assertTrue("$values", values.last() in 85..95)
        assertTrue("離した知らせ: $calls", calls.last() == "end vol")
    }

    /** 声とゲームのつまみ: 値は真ん中からの振れで見せ、軽く押すと真ん中へ戻す(消音の見た目にも、読み上げにもしない)。 */
    @Test
    fun 真ん中のあるつまみは_振れた側を見せ_押す案内も真ん中に戻すになる() {
        showDial(75, mid = true, lit = setOf("vol"))
        compose.onNodeWithText("+50", useUnmergedTree = true).assertExists()
        val key = compose.onNode(hasContentDescription("ゲーム"))
        assertEquals("+50", key.fetchSemanticsNode().config[androidx.compose.ui.semantics.SemanticsProperties.StateDescription])
        val tap = compose.onNode(androidx.compose.ui.test.hasClickAction()).fetchSemanticsNode().config[SemanticsActions.OnClick]
        assertEquals("真ん中に戻す", tap.label)
        key.performTouchInput {
            down(center)
            repeat(4) { moveBy(Offset(0f, 10.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertTrue("$calls", touched.isNotEmpty() && touched.all { it.startsWith("move vol ") } && touched.last().substringAfterLast(' ').toInt() < 75)
    }

    /** 絵の中で、鍵の真ん中より左と右にある、点いた目盛りの色の点の数(真ん中の目盛りは数えない)。 */
    private fun litSides(): Pair<Int, Int> {
        val key = compose.onNode(hasContentDescription("ゲーム")).fetchSemanticsNode().boundsInWindow
        val bitmap = picture()
        val gap = with(compose.density) { 10.dp.toPx() }
        fun count(from: Float, to: Float) = (from.toInt() until to.toInt()).sumOf { x ->
            (key.top.toInt() until key.bottom.toInt()).count { y -> bitmap.getPixel(x, y) == Palette.Accent.toArgb() }
        }
        return count(key.left, key.center.x - gap) to count(key.center.x + gap, key.right)
    }

    /** ボタンに別の「点く」印が足してあっても、消音の灰色にはしない(点いた色のまま)。 */
    private fun lightsOnlyTheSideItLeansTo(fit: KeyFit) {
        showDial(75, mid = true, lit = setOf("vol"), fit = fit)
        litSides().let { (left, right) -> assertTrue("右へ寄せた: 左 $left・右 $right", left == 0 && right > 0) }
        dialLevel = 25
        compose.waitForIdle()
        litSides().let { (left, right) -> assertTrue("左へ寄せた: 左 $left・右 $right", left > 0 && right == 0) }
    }

    @Test
    fun 真ん中のあるつまみは_寄せた側の目盛りだけが点く() = lightsOnlyTheSideItLeansTo(KeyFit.of(204f, 149f))

    @Test
    fun 真ん中のあるつまみは_輪の入らない低い升でも_寄せた側だけが点く() = lightsOnlyTheSideItLeansTo(KeyFit.of(120f, 60f))

    /** 見ないで戻せるように、真ん中の前後 2 では真ん中に吸い付く。その外では吸い付かない。 */
    @Test
    fun 真ん中のあるつまみは_真ん中に吸い付いた値を送る() {
        showDial(60, mid = true)
        compose.onNode(hasContentDescription("ゲーム")).performTouchInput {
            down(center)
            repeat(40) { moveBy(Offset(0f, 1.5.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        val sent = touched.map { it.substringAfterLast(' ').toInt() }.toSet()
        assertTrue("$sent", sent.containsAll(listOf(53, 50, 47)) && sent.none { it in listOf(48, 49, 51, 52) })
    }

    /** 下の端を越えてなぞっても 0 で止まる。升の外まで出てよい。 */
    @Test
    fun つまみを下へ大きくなぞると_0_で止まる() {
        showDial(30)
        dialKey.performTouchInput {
            down(center)
            repeat(20) { moveBy(Offset(0f, 20.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertEquals("move vol 0", touched.last())
        assertTrue(touched.none { it.startsWith("press") })
    }

    @Test
    fun 動かせないつまみは_なぞっても送らず_押せば理由を聞ける() {
        showDial(ButtonLive.NO_LEVEL)
        dialKey.performTouchInput {
            down(center)
            repeat(8) { moveBy(Offset(0f, -10.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertEquals(emptyList<String>(), touched)
        compose.onNodeWithText("—", useUnmergedTree = true).assertExists()
        dialKey.performClick()
        compose.waitForIdle()
        assertEquals(listOf("press vol"), touched)
    }

    @Test
    fun 非常停止の間のつまみは_押しても_なぞっても何も送らない() {
        showDial(45, enabled = false)
        dialKey.performTouchInput {
            click()
            down(center)
            repeat(8) { moveBy(Offset(0f, -10.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertEquals(emptyList<String>(), touched)
    }

    // ---- キーのつまみ ----

    private fun showTurn(enabled: Boolean = true, fit: KeyFit = KeyFit.of(204f, 149f)): SemanticsNodeInteraction {
        compose.setContent {
            DeskSlateTheme {
                androidx.compose.foundation.layout.Box(Modifier.size(420.dp, 310.dp)) {
                    ButtonGrid(
                        PanelPage("p", "P", 2, 2, listOf(PanelButton("zoom", 0, 0, "拡大・縮小", "orange", "search", turn = true))), fit,
                        emptyMap(), emptySet(), emptyMap(), emptySet(), emptyMap(), emptyMap(), emptyMap(), holding = null, enabled = enabled, on = actions,
                    )
                }
            }
        }
        compose.waitForIdle()
        calls.clear()
        return compose.onNode(hasContentDescription("拡大・縮小"))
    }

    private val turned get() = calls.filter { it.startsWith("turn") }.sumOf { it.substringAfterLast(' ').toInt() }

    @Test
    fun キーのつまみは_なぞった長さの分だけ段を送り_押した事にならない() {
        val key = showTurn()
        key.performTouchInput {
            down(center)
            repeat(12) { moveBy(Offset(0f, -10.dp.toPx())) }
        }
        compose.waitForIdle()
        // 12dp で 1 段。指が動き出すまでの遊び(18dp ほど)の分だけ、120dp の 10 段より少ない
        assertTrue("$calls", turned in 8..9 && calls.first() == "begin zoom" && calls.none { it.startsWith("press") || it.startsWith("end") })
        // 止めたままでは何も送らない
        val before = calls.toList()
        compose.mainClock.advanceTimeBy(3_000)
        assertEquals(before, calls)
        // 下へ戻すと負の段。離した後に滑って回り続けない
        val top = turned
        key.performTouchInput { repeat(12) { moveBy(Offset(0f, 10.dp.toPx())) } }
        assertTrue("$calls", turned - top in -10..-9)
        key.performTouchInput { up() }
        compose.waitForIdle()
        val end = calls.toList()
        assertEquals("end zoom", end.last())
        compose.mainClock.advanceTimeBy(3_000)
        assertEquals(end, calls)
    }

    @Test
    fun キーのつまみは_低い升でも回せて_軽く押すと押した事になる() {
        val key = showTurn(fit = KeyFit.of(120f, 60f))
        key.performTouchInput {
            down(center)
            repeat(6) { moveBy(Offset(0f, 10.dp.toPx())) }
            up()
        }
        assertTrue("$calls", turned in -4..-3)
        calls.clear()
        key.performClick()
        compose.waitForIdle()
        assertEquals(listOf("press zoom"), touched)
    }

    @Test
    fun 非常停止の間のキーのつまみは何も送らない() {
        showTurn(enabled = false).performTouchInput {
            click()
            down(center)
            repeat(8) { moveBy(Offset(0f, -10.dp.toPx())) }
            up()
        }
        compose.waitForIdle()
        assertEquals(emptyList<String>(), touched)
    }

    /** 読み上げでは、なぞる代わりに「1 段回す」を選べる。 */
    @Test
    fun キーのつまみは読み上げでも回せる() {
        val key = showTurn()
        val steps = key.fetchSemanticsNode().config[SemanticsActions.CustomActions]
        assertEquals(listOf("1 段上へ回す", "1 段下へ回す"), steps.map { it.label })
        compose.runOnUiThread { steps.forEach { it.action() } }
        assertEquals(listOf("begin zoom", "turn zoom 1", "end zoom", "begin zoom", "turn zoom -1", "end zoom"), calls)
    }

    /** 変えた状態を画面に知らせてから、時計を進める(知らせないと、次の 1 回は前の画面のまま進む)。 */
    private fun step(ms: Long) {
        compose.runOnUiThread { Snapshot.sendApplyNotifications() }
        compose.mainClock.advanceTimeBy(ms)
    }

    // ---- 押した手応え ----

    private var held by mutableStateOf<String?>(null)

    /** 本物の画面と同じ、めくれる入れ物の中に置く(この中だと、Compose の「押した」の知らせは 100 ミリ秒遅れ、すばやい 1 回では出ない)。 */
    private fun showKey(button: PanelButton): SemanticsNodeInteraction {
        val on = KeyActions(
            actions.press, actions.long, dialMove = actions.dialMove, dialEnd = actions.dialEnd,
            turnBegin = actions.turnBegin, turnMove = actions.turnMove, turnEnd = actions.turnEnd,
            holdDown = {
                calls += "down $it"
                held = it
            },
            holdUp = {
                calls += "up $it"
                held = null
            },
        )
        compose.mainClock.autoAdvance = false
        compose.setContent {
            DeskSlateTheme {
                HorizontalPager(rememberPagerState { 2 }, Modifier.size(420.dp, 310.dp)) {
                    if (it == 0) ButtonGrid(
                        PanelPage("p", "P", 2, 2, listOf(button)), KeyFit.of(204f, 149f), emptyMap(), emptySet(), emptyMap(), emptySet(), mapOf("vol" to 45), emptyMap(), emptyMap(),
                        held, enabled = true, on = on,
                    )
                }
            }
        }
        step(500)
        calls.clear()
        return if (button.dial) dialKey else compose.onNodeWithText(button.label)
    }

    /** 今の画面の絵。 */
    private fun picture(): Bitmap {
        val view = compose.activity.window.decorView
        return Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888).also { compose.runOnUiThread { view.draw(Canvas(it)) } }
    }

    /** 鍵の面の沈み具合(0 = 上、1 = 底)。面の下に見えている側面の厚みを、絵の点の色で測る。 */
    private fun SemanticsNodeInteraction.depth(): Float {
        val bitmap = picture()
        val at = fetchSemanticsNode().boundsInWindow
        val x = (at.left + at.width / 4).toInt()
        val side = generateSequence(at.bottom.toInt() - 1) { it - 1 }.takeWhile { bitmap.getPixel(x, it) == Palette.KeyShade.toArgb() }.count()
        return 1f - side / with(compose.density) { 4.dp.toPx() }
    }

    private fun depths(key: SemanticsNodeInteraction, frames: Int) = List(frames) {
        step(16)
        key.depth()
    }

    @Test
    fun すばやく押しても_鍵は底まで沈んでから戻る() {
        val key = showKey(PanelButton("web", 0, 0, "ブラウザ", "blue", "web"))
        assertEquals("触る前", 0f, key.depth(), 0.05f)
        key.performTouchInput { down(center) }
        step(16)
        key.performTouchInput { up() }
        val seen = depths(key, 25)
        assertTrue("押してすぐに沈む: $seen", seen.take(5).max() > 0.95f)
        assertEquals("元に戻る: $seen", 0f, seen.last(), 0.05f)
        assertEquals(listOf("press web"), calls)
    }

    /** ページをめくり始めたら、触れた鍵は戻る(押した事にもしない)。 */
    @Test
    fun なぞってめくり始めると_鍵は戻る() {
        val key = showKey(PanelButton("web", 0, 0, "ブラウザ", "blue", "web"))
        key.performTouchInput {
            down(center)
            repeat(4) { moveBy(Offset(-12.dp.toPx(), 0f), delayMillis = 8) }
        }
        assertEquals(0f, depths(key, 16).last(), 0.05f)
        key.performTouchInput { up() }
        step(500)
        assertEquals(emptyList<String>(), calls)
    }

    /** 長押しの動作は、離すのを待たずに働く。働いたことが分かるように、鍵もその時に戻る。 */
    @Test
    fun 長く押すと_働いた所で鍵が戻る() {
        val key = showKey(PanelButton("mute", 0, 0, "ミュート", "red", "mute", long = true))
        key.performTouchInput { down(center) }
        assertTrue("押している間は沈んだまま", depths(key, 12).last() > 0.95f)
        val seen = depths(key, 40)
        assertEquals(listOf("long mute"), calls)
        assertEquals("まだ指は離していない: $seen", 0f, seen.last(), 0.05f)
        key.performTouchInput { up() }
        step(300)
        assertEquals(listOf("long mute"), calls)
    }

    /** 押している間だけの鍵は、触れているかではなく、受け付けている間だけ沈む(断られたら、指が触れたままでも戻る)。 */
    @Test
    fun 押している間だけの鍵は_受け付けている間だけ沈む() {
        val key = showKey(PanelButton("talk", 0, 0, "話す", "green", "mic", hold = true))
        key.performTouchInput { down(center) }
        assertTrue(depths(key, 40).last() > 0.95f)
        compose.runOnUiThread { held = null } // 断られた
        assertEquals(0f, depths(key, 20).last(), 0.05f)
        key.performTouchInput { up() }
        step(300)
        assertEquals(listOf("down talk", "up talk"), calls)
    }

    /** つまみをなぞっている間は、升の外まで出ても沈んだまま。離すと戻る。 */
    @Test
    fun つまみは_なぞっている間は沈んだまま() {
        val key = showKey(PanelButton("vol", 0, 0, "ゲーム", "teal", "game", dial = true))
        key.performTouchInput {
            down(center)
            repeat(12) { moveBy(Offset(0f, -10.dp.toPx())) }
        }
        assertTrue(depths(key, 20).last() > 0.95f)
        key.performTouchInput { up() }
        assertEquals(0f, depths(key, 25).last(), 0.05f)
        assertTrue("$calls", calls.none { it.startsWith("press") } && calls.last() == "end vol")
    }

    /** すばやくはじくと、動かし始めと終わりが同じコマの中で届く。それでも沈んだまま残らない。 */
    @Test
    fun つまみをはじいても_沈んだまま残らない() {
        val key = showKey(PanelButton("vol", 0, 0, "ゲーム", "teal", "game", dial = true))
        key.performTouchInput {
            down(center)
            repeat(3) { moveBy(Offset(0f, -30.dp.toPx()), delayMillis = 0) }
            up()
        }
        assertTrue("$calls", calls.any { it.startsWith("move") })
        assertEquals(0f, depths(key, 25).last(), 0.05f)
    }

    /** 狭い画面の細いマイクの列でも、鍵の字は切れない。 */
    @Test
    @Config(qualifiers = PHONE)
    fun 細いマイクの列でも_消音中の字が全部見える() {
        val ui = Samples.on(Tab.MIXER).let { it.copy(mixer = it.mixer!!.copy(micMuted = true)) }
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { TabsScreen(ui, connector) } }
        step(500)
        val texts = ArrayList<TextLayoutResult>()
        compose.onAllNodesWithText("消音中", useUnmergedTree = true).onLast().performSemanticsAction(SemanticsActions.GetTextLayoutResult) { it(texts) }
        assertTrue("省略された: ${texts.single().size}", !texts.single().isLineEllipsized(0))
    }

    // ---- 枠(札の印・タブ・つながった時) ----

    private fun showTabs(first: UiState): (UiState) -> Unit {
        var ui by mutableStateOf(first)
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { TabsScreen(ui, connector) } }
        return { compose.runOnUiThread { ui = it } }
    }

    /** 選んだページの札の、枠の左端(dp)。札の上の縁の高さで、枠の色の点を左から探す(左のレールは飛ばす)。 */
    private fun chipMark(): Float {
        val bitmap = picture()
        val dp = compose.density.density
        val y = (6.75f * dp).toInt()
        return ((90 * dp).toInt() until bitmap.width).first { bitmap.getPixel(it, y) == Palette.Accent.toArgb() } / dp
    }

    /** ページをなぞっている間、上の札の印も指と一緒に動く。戻せば戻る。 */
    @Test
    fun 札の印は_めくる指に付いて動く() {
        showTabs(Samples.on(Tab.PANEL))
        step(1_000)
        val from = chipMark()
        val root = compose.onRoot()
        root.performTouchInput {
            down(center)
            repeat(10) { moveBy(Offset(-width * 0.04f, 0f)) }
        }
        step(32)
        val half = chipMark()
        assertTrue("$from → $half", half > from + 15f)
        root.performTouchInput {
            repeat(10) { moveBy(Offset(width * 0.04f, 0f)) }
            up()
        }
        step(1_000)
        assertEquals(from, chipMark(), 1f)
    }

    /** 前の中身が消えきる前に戻ってもよい(同じタブの中身が 2 つできて落ちない)。残るのは、最後に選んだタブだけ。 */
    @Test
    fun タブをすばやく行き来しても_最後に選んだ物だけが残る() {
        val show = showTabs(Samples.on(Tab.PANEL))
        step(1_000)
        for (t in listOf(Tab.MIXER, Tab.PANEL, Tab.DASHBOARD, Tab.PANEL, Tab.PAD, Tab.MIXER, Tab.PANEL)) {
            show(Samples.on(t))
            step(40)
        }
        step(1_000)
        compose.onNodeWithText("ブラウザ", useUnmergedTree = true).assertIsDisplayed()
        for (gone in listOf("左", "右")) assertTrue(compose.onAllNodesWithText(gone, useUnmergedTree = true).fetchSemanticsNodes().isEmpty())
    }

    /** つながった時だけ、鍵が左上から順に現れる。タブを替えて戻っても、また隠したりはしない。 */
    @Test
    fun 鍵が順に現れるのは_つながった時の_1_度だけ() {
        val show = showTabs(Samples.on(Tab.PANEL))
        fun hidden(label: String): Boolean {
            val at = compose.onNodeWithText(label).fetchSemanticsNode().boundsInWindow
            return picture().getPixel((at.left + at.width / 4).toInt(), (at.bottom - 12 * compose.density.density).toInt()) == Palette.Bg.toArgb()
        }
        step(80)
        assertTrue("右下はまだ", hidden("貼り付け"))
        assertTrue("左上はもう見える", !hidden("再生中"))
        step(600)
        assertTrue(!hidden("貼り付け"))
        show(Samples.on(Tab.MIXER))
        step(600)
        show(Samples.on(Tab.PANEL))
        step(32)
        assertTrue("戻った時は隠さない", !hidden("貼り付け"))
    }

    /** 升の大きさは画素に丸められる。まだ現れていない鍵の縁が、1 点の線になって先に見えたりしない(400 dpi では丸めが出ない)。 */
    @Test
    @Config(qualifiers = "ja-w1024dp-h640dp-land-200dpi")
    fun まだ現れていない鍵は_縁の_1_点も見えない() {
        showTabs(Samples.on(Tab.PANEL))
        step(80)
        val early = picture()
        val last = compose.onNodeWithText("貼り付け").fetchSemanticsNode().boundsInWindow
        for (x in last.left.toInt() - 2..last.right.toInt() + 2) for (y in last.top.toInt() - 2..last.bottom.toInt() + 2) {
            assertEquals("($x, $y) 鍵は $last", Integer.toHexString(Palette.Bg.toArgb()), Integer.toHexString(early.getPixel(x, y)))
        }
    }

    // ---- 曲・パッド・タイル ----

    private fun shown(text: String) = compose.onAllNodesWithText(text, useUnmergedTree = true).fetchSemanticsNodes().size

    /** 曲が変わると、題は前の物が消えながら次の物が現れる。続けて飛ばしても、残るのは最後の曲だけ。 */
    @Test
    fun 曲の題は入れ替わり_続けて飛ばしても最後の曲だけが残る() {
        fun song(title: String) = Samples.on(Tab.MIXER).let { it.copy(nowPlaying = Samples.SONG.copy(title = title)) }
        var ui by mutableStateOf(song("一曲目"))
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { DockBar(ui, connector, onSong = {}, low = false) } }
        step(500)
        compose.runOnUiThread { ui = song("二曲目") }
        step(48)
        assertEquals("前の題がまだ薄く見えている", 1, shown("一曲目"))
        for (t in listOf("三曲目", "四曲目", "五曲目")) {
            compose.runOnUiThread { ui = song(t) }
            step(32)
        }
        step(600)
        compose.onNodeWithText("五曲目", useUnmergedTree = true).assertIsDisplayed()
        for (gone in listOf("一曲目", "二曲目", "三曲目", "四曲目")) assertEquals(gone, 0, shown(gone))
    }

    /** 軽く叩くと、叩いた所に輪が広がって消える(クリックになった印)。なぞっただけでは出ない。 */
    @Test
    fun パッドを軽く叩くと輪が広がり_なぞっただけでは出ない() {
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { PadTab(Samples.on(Tab.PAD), connector, PAD_TOUCH, Modifier.fillMaxSize()) } }
        step(300)
        val before = picture()
        val at = Offset(before.width * 0.2f, before.height * 0.2f)
        fun changed(): Int = picture().let { p ->
            val r = (70 * compose.density.density).toInt()
            (at.x.toInt() - r..at.x.toInt() + r step 2).count { p.getPixel(it, at.y.toInt() + 3) != before.getPixel(it, at.y.toInt() + 3) }
        }
        val root = compose.onRoot()
        root.performTouchInput { click(at) }
        step(96)
        assertTrue("輪が見える", changed() > 0)
        step(500)
        assertEquals("消える", 0, changed())
        root.performTouchInput {
            down(at)
            repeat(6) { moveBy(Offset(20.dp.toPx(), 0f)) }
            repeat(6) { moveBy(Offset(-20.dp.toPx(), 0f)) }
            up()
        }
        step(96)
        assertEquals("なぞっただけ", 0, changed())
    }

    /** 悪くなった時だけ、タイルの地が 1 回明るむ。開いた時にもう悪い物と、良くなった時は光らない。 */
    @Test
    fun タイルは悪くなった時だけ_1_回光る() {
        val tile = DashTileDef("t", DashKind.CPU, "CPU", "%")
        var state by mutableStateOf("warn")
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { ValueTile(tile, DashTileValue(state, 90.0, null, null), null, 300f, 200f, {}, Modifier.size(300.dp, 200.dp)) } }
        // 角の丸みと枠の内側、字の無い所
        fun lit() = (compose.density.density * 8).toInt().let { x -> picture().getPixel(x, (compose.density.density * 100).toInt()) != Palette.Surface.toArgb() }
        step(64)
        assertTrue("開いた時", !lit())
        fun change(to: String): Boolean {
            compose.runOnUiThread { state = to }
            step(64)
            return lit()
        }
        assertTrue("注意 → 異常", change("bad"))
        step(1_000)
        assertTrue("光は 1 回で消える", !lit())
        assertTrue("異常 → 正常", !change("ok"))
        assertTrue("正常 → 注意", change("warn"))
    }

    // ---- フォルダ ----

    private val sounds = PanelPage("f", "効果音", 2, 2, listOf(PanelButton("s1", 0, 0, "拍手", "orange", "sound")), folder = true)
    private val work = PanelPage("a", "作業", 2, 2, listOf(PanelButton("open", 1, 1, "効果音を開く", "orange", "folder"), PanelButton("web", 0, 0, "ブラウザ", "blue", "web")))
    private val chat = PanelPage("b", "通話", 2, 2, listOf(PanelButton("leave", 0, 0, "抜ける", "red", "power")))

    /** 開く時・閉じる時の途中も、終わった後も、指が下のページに抜けない。フォルダは列に出ない。 */
    @Test
    fun フォルダの間は_なぞっても下の列が動かない() {
        connector.openPage("a")
        var ui by mutableStateOf(UiState(screen = Screen.TABS, link = Link.ON, tab = Tab.PANEL, layout = PanelLayout(listOf(work, sounds, chat)), pageId = "a"))
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { PanelPages(ui, connector, Modifier.fillMaxSize()) } }
        step(500)
        compose.onNodeWithText("ブラウザ", useUnmergedTree = true).assertIsDisplayed()

        compose.runOnUiThread { ui = ui.onPage("f") }
        // 開く途中(前のページがまだ薄く見えている間)
        step(48)
        compose.onRoot().performTouchInput { swipeLeft(durationMillis = 40) }
        step(1_500)
        assertEquals("途中でなぞっても、ページは替わらない", "a", connector.ui.pageId)
        compose.onNodeWithText("拍手", useUnmergedTree = true).assertIsDisplayed()
        assertTrue("前のページは消えている", compose.onAllNodesWithText("ブラウザ", useUnmergedTree = true).fetchSemanticsNodes().isEmpty())

        // 開いた後
        compose.onRoot().performTouchInput { swipeLeft() }
        step(1_500)
        assertEquals("a", connector.ui.pageId)

        // 戻ると、来たページに出る(並びの先頭からめくって来ない)
        compose.runOnUiThread { ui = ui.onPage("b").onPage("f").onPage("b") }
        step(1_500)
        compose.onNodeWithText("抜ける", useUnmergedTree = true).assertIsDisplayed()
        assertEquals("a", connector.ui.pageId)
    }

    // ---- 鳴っているタイマーの帯 ----

    @Test
    fun タイマーの帯は名前を出し_どこを押しても古い物から止める() {
        val stopped = ArrayList<String>()
        val layout = PanelLayout(listOf(PanelPage("p", "P", 2, 2, listOf(PanelButton("t1", 0, 0, "お茶", "green", "timer"), PanelButton("t2", 0, 1, "", "gray", "timer")))))
        var ui by mutableStateOf(UiState(link = Link.ON, tab = Tab.MIXER, layout = layout))
        compose.mainClock.autoAdvance = false
        compose.setContent {
            DeskSlateTheme {
                TopBar(ui, portrait = false, onStopTimer = {
                    stopped += it
                    ui = ui.copy(ringing = Ringing.stop(ui.ringing, it))
                }) {}
            }
        }
        step(500)
        assertTrue(compose.onAllNodesWithText("止める", useUnmergedTree = true).fetchSemanticsNodes().isEmpty())

        compose.runOnUiThread { ui = ui.copy(ringing = listOf(Ring("t1", 99), Ring("t2", 99))) }
        step(500)
        compose.onNodeWithText("「お茶」の時間です(ほか 1 件)", useUnmergedTree = true).assertIsDisplayed().performTouchInput { click() }
        step(500)
        assertEquals(listOf("t1"), stopped)
        // 名前の無いボタンは「タイマー」と呼ぶ
        compose.onNodeWithText("「タイマー」の時間です", useUnmergedTree = true).assertIsDisplayed()
        // 非常停止の帯が先
        compose.runOnUiThread { ui = ui.copy(panic = true) }
        step(500)
        assertTrue(compose.onAllNodesWithText("止める", useUnmergedTree = true).fetchSemanticsNodes().isEmpty())
        compose.runOnUiThread { ui = ui.copy(panic = false, ringing = emptyList()) }
        step(500)
        assertNull(ui.ringing.firstOrNull())
        assertTrue(compose.onAllNodesWithText("止める", useUnmergedTree = true).fetchSemanticsNodes().isEmpty())
    }
}
