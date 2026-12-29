// 触らない間の時計を、本物の MainActivity の上で触って確かめる(窓も端末も使わない。PC とつながった状態は Connector に置く):
// 決めた時間で出る、触ると戻るだけで下の物は押されない、触れたままの間は出ない、画面が替わったら見せる、切れても出したまま、下の画面は動きを止める。
// 画面を点けたままにするのは、時計を出せる間だけ。
package io.github.takosasidev.deskslate

import android.view.MotionEvent
import android.view.WindowManager
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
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
class StandbyClockTest {
    @get:Rule
    val compose = createAndroidComposeRule<MainActivity>()

    private val connector: Connector get() = Connector.get(compose.activity)

    @Suppress("UNCHECKED_CAST")
    private val state: MutableState<UiState> get() = field("ui\$delegate") as MutableState<UiState>

    private fun field(name: String): Any? = Connector::class.java.getDeclaredField(name).apply { isAccessible = true }.get(connector)

    @After
    fun forget() {
        compose.runOnUiThread { state.value = UiState() } // Connector は試験をまたいで 1 つ
    }

    private fun show(ui: UiState) {
        compose.mainClock.autoAdvance = false
        set { ui }
        step(500)
    }

    private fun set(change: (UiState) -> UiState) = compose.runOnUiThread { state.value = change(state.value) }

    private fun step(ms: Long) {
        compose.runOnUiThread { Snapshot.sendApplyNotifications() }
        compose.mainClock.advanceTimeBy(ms)
    }

    private fun touch(action: Int, at: Offset) = compose.runOnUiThread {
        MotionEvent.obtain(0, 0, action, at.x, at.y, 0).let {
            compose.activity.dispatchTouchEvent(it)
            it.recycle()
        }
    }

    private fun tap(at: Offset) {
        touch(MotionEvent.ACTION_DOWN, at)
        step(32)
        touch(MotionEvent.ACTION_UP, at)
        step(500)
    }

    /** 画面いっぱいの時計が出ているか(読み上げソフトには「画面を出す」と読まれる)。 */
    private val covered: Boolean
        get() = compose.onAllNodes(SemanticsMatcher("時計") { it.config.getOrNull(SemanticsActions.OnClick)?.label == "画面を出す" }).fetchSemanticsNodes().isNotEmpty()

    private val lit: Boolean get() = compose.activity.window.attributes.flags and WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON != 0

    private fun middle(): Offset = compose.onRoot().fetchSemanticsNode().boundsInWindow.center

    /** 「1 分」を選んで、このタブを出している。 */
    private fun chosen(tab: Tab) = Samples.on(tab).copy(clockAfterMin = 1)

    @Test
    fun 決めた時間で時計になり_触ると戻るだけで_下の物は押されない() {
        show(chosen(Tab.PANEL))
        val chip = compose.onNodeWithText("通話").fetchSemanticsNode().boundsInWindow.center
        step(58_000)
        assertFalse("まだ 1 分経っていない", covered)
        step(3_000)
        assertTrue(covered)
        assertEquals("下の画面は、読み上げの相手にしない", 0, compose.onAllNodesWithText("通話").fetchSemanticsNodes().size)
        tap(chip)
        assertFalse(covered)
        assertEquals("時計を消した 1 回では、下の札は押されない", "p1", connector.ui.pageId)
        tap(chip)
        assertEquals("次からは普通に押せる", "p2", connector.ui.pageId)
        step(58_000)
        assertFalse("触った時から数え直す", covered)
        step(3_000)
        assertTrue(covered)
    }

    @Test
    fun 選んでいなければ_いつまでも元の画面のまま() {
        show(Samples.on(Tab.PANEL))
        step(200_000)
        assertFalse(covered)
        assertFalse("画面を点けたままにもしない", lit)
    }

    @Test
    fun 触れたままの間は時計にならず_離してから数える() {
        show(chosen(Tab.PAD))
        touch(MotionEvent.ACTION_DOWN, middle())
        step(90_000)
        assertFalse(covered)
        touch(MotionEvent.ACTION_UP, middle())
        step(58_000)
        assertFalse(covered)
        step(3_000)
        assertTrue(covered)
    }

    @Test
    fun 前面のアプリに合わせて画面が替わったら_時計をどけて見せる() {
        show(chosen(Tab.PANEL))
        step(61_000)
        assertTrue(covered)
        set { it.onAuto(ShowPage("p3", back = true)) }
        step(500)
        assertFalse(covered)
        step(61_000)
        assertTrue("そのままなら、また時計になる", covered)
        set { it.onAuto(AutoScreen("d2", back = true)) }
        step(500)
        assertFalse(covered)
        step(200_000)
        assertFalse("ダッシュボードは覆わない", covered)
    }

    @Test
    fun タイマーが鳴ったら時計をどける() {
        show(chosen(Tab.PANEL))
        step(61_000)
        set { it.copy(ringing = listOf(Ring("tea", Long.MAX_VALUE))) }
        step(500)
        assertFalse(covered)
        step(200_000)
        assertFalse("鳴っている間は出さない", covered)
    }

    @Test
    fun 出ている間に切れても出したまま_戻ったら元の画面を見せる() {
        show(chosen(Tab.PANEL))
        step(61_000)
        assertTrue(lit)
        set { LinkFlow.lost(it, 1) }
        repeat(30) {
            step(16)
            assertTrue("切れた時に、元の画面がちらついた", covered)
        }
        step(70_000)
        assertTrue(covered)
        assertFalse("切れたまま、画面を点け続けない", lit)
        set { it.copy(link = Link.ON, busy = false) }
        step(500)
        assertFalse(covered)
        assertTrue(lit)
    }

    @Test
    fun 切れてから出す時は_1_分待つ() {
        show(Samples.on(Tab.PANEL).copy(clockAfterMin = 15))
        step(50_000)
        set { LinkFlow.lost(it, 1) }
        step(58_000)
        assertFalse(covered)
        step(3_000)
        assertTrue(covered)
        tap(middle())
        assertFalse("待っている間も、触れば元の画面", covered)
    }

    /** 時計を出せない間まで点けておくと、選んだせいで、止めたままの画面が一晩光り続ける。 */
    @Test
    fun 非常停止の間と_キーボードを出したままの間は_時計にならず_点けたままにもしない() {
        val ui = chosen(Tab.PAD)
        show(ui)
        assertTrue(lit)
        set { it.copy(panic = true) }
        step(61_000)
        assertFalse(covered)
        assertFalse("非常停止", lit)
        set { ui }
        step(500)
        assertTrue(lit)
        keyboard(700)
        step(61_000)
        assertFalse(covered)
        assertFalse("キーボードを出したまま", lit)
        keyboard(0)
        step(61_000)
        assertTrue(covered)
        assertTrue(lit)
    }

    private fun keyboard(px: Int) = compose.runOnUiThread { keyboard(compose.activity, px) }

    @Test
    fun 時計が覆っている間は_音の高さを送ってもらわない() {
        show(chosen(Tab.MIXER))
        assertEquals(true, field("metersWanted"))
        step(61_000)
        assertTrue(covered)
        assertEquals(false, field("metersWanted"))
        tap(middle())
        assertEquals(true, field("metersWanted"))
    }
}
