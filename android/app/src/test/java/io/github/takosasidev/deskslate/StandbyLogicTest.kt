// 画面いっぱいの時計の決まり(Standby)の試験: 何分触られなければ出すか、出してはいけない時、画面を点けておく時、一緒に出すタイマー。
package io.github.takosasidev.deskslate

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StandbyLogicTest {
    /** つながっていて、「5 分」を選んでいる。 */
    private fun on(tab: Tab? = Tab.PANEL, minutes: Int = 5) =
        UiState(screen = Screen.TABS, link = Link.ON, tab = tab, clockAfterMin = minutes)

    private fun button(id: String, dial: Boolean = false, onLabel: String? = null) =
        PanelButton(id, 0, 0, "名 $id", "gray", null, dial = dial, onLabel = onLabel)

    @Test
    fun whileWaitingForThePcOneMinuteIsEnoughWhateverTheSettingSays() {
        assertEquals(60_000L, Standby.waitMs(on().copy(link = Link.LOST)))
        assertEquals(60_000L, Standby.waitMs(on(Tab.DASHBOARD, minutes = 0).copy(link = Link.LOST)))
        assertEquals(60_000L, Standby.waitMs(Samples.home(Samples.PC).copy(busy = true)))
        assertNull("探していないホーム", Standby.waitMs(Samples.home(Samples.PC)))
    }

    @Test
    fun whileConnectedItIsOffUntilChosenAndThenWaitsThatLong() {
        assertNull("選んでいなければ出さない", Standby.waitMs(on(minutes = 0)))
        assertEquals("何も変えていない人には出さない", 0, UiState().clockAfterMin)
        for (t in listOf(Tab.PANEL, Tab.MIXER, Tab.PAD)) assertEquals(t.name, 5 * 60_000L, Standby.waitMs(on(t)))
        assertEquals(60_000L, Standby.waitMs(on(minutes = 1)))
    }

    @Test
    fun theDashboardAndTheCameraAreNeverCovered() {
        assertNull(Standby.waitMs(on(Tab.DASHBOARD)))
        assertNull(Standby.waitMs(on(Tab.SCAN)))
        assertNull("出すタブが無い", Standby.waitMs(on(null)))
    }

    @Test
    fun nothingThatNeedsTheScreenIsCovered() {
        assertNull("設定", Standby.waitMs(on().copy(settingsOpen = true)))
        assertNull("非常停止", Standby.waitMs(on().copy(panic = true)))
        assertNull("鳴っているタイマー", Standby.waitMs(on().copy(ringing = listOf(Ring("tea", 1)))))
        assertNull("押したまま", Standby.waitMs(on().copy(holding = "talk")))
        assertNull("なぞっている", Standby.waitMs(on().copy(dialing = true)))
    }

    @Test
    fun theScreenStaysLitForTheDashboardAndForTheChosenClockButNotForever() {
        fun lit(ui: UiState, typing: Boolean = false) = Standby.staysLit(ui, typing)
        assertTrue(lit(on(Tab.DASHBOARD, minutes = 0)))
        assertFalse("選んでいなければ、今までどおり端末に任せる", lit(on(Tab.PANEL, minutes = 0)))
        for (t in listOf(Tab.PANEL, Tab.MIXER, Tab.PAD, Tab.DASHBOARD)) assertTrue(t.name, lit(on(t)))
        assertFalse("カメラを点けたまま、画面まで点け続けない", lit(on(Tab.SCAN)))
        for (l in listOf(Link.LOST, Link.OFF)) assertFalse("切れたまま一晩点け続けない", lit(on(Tab.DASHBOARD).copy(link = l)))
        // 時計を出せないまま置かれた時は任せる。ダッシュボードは、どちらの間も見ている物なので点けておく
        for (t in listOf(Tab.PANEL, Tab.MIXER, Tab.PAD)) {
            assertFalse("$t 非常停止", lit(on(t).copy(panic = true)))
            assertFalse("$t キーボード", lit(on(t), typing = true))
        }
        assertTrue(lit(on(Tab.DASHBOARD).copy(panic = true), typing = true))
    }

    @Test
    fun runningTimersComeSoonestFirstAndOnlyThree() {
        val pages = listOf(
            PanelPage("p1", "1", 2, 3, listOf("tea", "bath", "long", "last", "paused", "idle").map { button(it) } + button("vol", dial = true) + button("count")),
            PanelPage("p2", "2", 2, 3, listOf(button("tea"), button("rice", onLabel = "炊飯中"))),
        )
        val ui = on().copy(
            layout = PanelLayout(pages),
            live = mapOf("tea" to "2:31", "bath" to "12:05", "long" to "1:04:32", "last" to "23:59:59", "paused" to "0:10", "idle" to "3:00", "vol" to "45%", "count" to "17", "rice" to "0:09"),
            lit = setOf("tea", "bath", "long", "last", "vol", "count", "rice"),
            levels = mapOf("tea" to 84, "bath" to 60, "long" to 90, "last" to 100, "paused" to 5, "vol" to 45, "rice" to 1, "idle" to ButtonLive.NO_LEVEL),
        )
        assertEquals(
            "同じボタンは 1 本。止めている物・始めていない物・つまみ・数は出さない",
            listOf(RunningTimer("炊飯中", "0:09"), RunningTimer("名 tea", "2:31"), RunningTimer("名 bath", "12:05")), Standby.timers(ui),
        )
        assertEquals("切れた後の、止まったままの値は出さない", emptyList<RunningTimer>(), Standby.timers(ui.copy(link = Link.LOST)))
        assertEquals(emptyList<RunningTimer>(), Standby.timers(ui.copy(layout = null)))
        assertEquals("1 時間を超える物の順", listOf("1:04:32", "23:59:59"), Standby.timers(ui.copy(lit = setOf("last", "long"))).map { it.left })
    }
}
