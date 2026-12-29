// 前面のアプリに合わせた切り替え(AutoLogic.kt)の試験: 替わる前の画面を覚えて、離れたら戻す。手で動かした画面は奪わない。
// 指が画面に触れている間は待つ(知らせ(DashAlert)も)。「自動」がオフ・知らないページ・使えないタブなら何もしない。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.PcEntry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Test

class AutoScreenTest {
    private val all = Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false)

    private fun page(id: String, folder: Boolean = false) = PanelPage(id, id, 2, 3, emptyList(), folder)

    private val panel = PanelLayout(listOf(page("a"), page("b"), page("g"), page("f", folder = true)))
    private val dash = DashLayout(listOf(DashPageDef("d1", "PC", emptyList()), DashPageDef("d2", "ゲーム", emptyList())))

    /** パネルの b を出している。ダッシュボードは、前に d1 を見た。 */
    private val onB = UiState(
        screen = Screen.TABS, link = Link.ON, features = all, tab = Tab.PANEL, layout = panel, pageId = "b", dashLayout = dash, dashPageId = "d1",
    )

    private val game = AutoScreen("d2", back = true)
    private val restore = AutoScreen(restore = true)

    /** 今出している所(タブ・パネルのページ・ダッシュボードのページ)。 */
    private fun at(st: UiState) = Triple(st.tab, st.pageId, st.dashPageId)

    @Test
    fun aGameBringsTheDashboardAndLeavingItBringsTheButtonsBack() {
        val playing = onB.onAuto(game)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(playing))
        val back = playing.onAuto(restore)
        assertEquals("前のボタンに戻る。ダッシュボードも、前に見ていたページ", at(onB), at(back))
        assertEquals("2 回目も同じ", Triple(Tab.DASHBOARD, "b", "d2"), at(back.onAuto(game)))
        assertEquals("戻した後に、もう一度は戻さない", at(back), at(back.onAuto(restore)))

        // ダッシュボードの別のページを見ていた時も、そこへ戻る
        val watching = onB.copy(tab = Tab.DASHBOARD)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(watching.onAuto(game).onAuto(restore)))
    }

    @Test
    fun openingTheDashboardClearsItsMark() {
        assertEquals(false, onB.copy(dashMark = true).onAuto(game).dashMark)
    }

    @Test
    fun aPanelPageComesAndGoesTheSameWay() {
        val playing = onB.onAuto(ShowPage("g", back = true))
        assertEquals(Triple(Tab.PANEL, "g", "d1"), at(playing))
        assertEquals("b", playing.onAuto(restore).pageId)

        // 開いていたフォルダへも、戻り道ごと戻る
        val inside = onB.onPage("f")
        val out = inside.onAuto(ShowPage("g", back = true))
        assertEquals("g" to emptyList<String>(), out.pageId to out.trail)
        val again = out.onAuto(restore)
        assertEquals("f" to listOf("b"), again.pageId to again.trail)
    }

    /** ダッシュボードとパネルのページの決まりが、同じアプリに両方ある(届く順は、いつもダッシュボードが先)。 */
    @Test
    fun bothPartsSwitchAndReturnTogether() {
        val playing = onB.onAuto(game).onAuto(ShowPage("g", back = true))
        assertEquals(Triple(Tab.DASHBOARD, "g", "d2"), at(playing))
        assertEquals(at(onB), at(playing.onAuto(restore)))
        // 片方だけを手で動かしていたら、動かしていない方だけが戻る
        assertEquals(Triple(Tab.DASHBOARD, "a", "d2"), at(playing.onPage("a")))
        assertEquals(Triple(Tab.PANEL, "a", "d1"), at(playing.onPage("a").onAuto(restore)))
    }

    @Test
    fun aScreenMovedByHandIsLeftAlone() {
        val playing = onB.onAuto(game)
        // 別のタブへ: 見えている画面はそのまま。次にダッシュボードを開いた時は、前に見ていたページ
        assertEquals(Triple(Tab.MIXER, "b", "d1"), at(playing.onTab(Tab.MIXER).onAuto(restore)))
        // ダッシュボードの別のページへ
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(playing.copy(dashPageId = "d1").onAuto(restore)))
        // パネルの別のページへ
        val paged = onB.onAuto(ShowPage("g", back = true))
        assertEquals("a", paged.onPage("a").onAuto(restore).pageId)
        // どの時も覚えは捨てるので、次のゲームではまた替わる
        val later = playing.onTab(Tab.MIXER).onAuto(restore)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(later.onAuto(game)))
        assertEquals(Tab.MIXER, later.onAuto(game).onAuto(restore).tab)
    }

    /** 替わったページからフォルダを開いたまま離れた: フォルダはそのまま。閉じた時に出るのは、離れたアプリのページではなく、前にいた所。 */
    @Test
    fun aFolderOpenedFromTheSwitchedPageLeadsBackToTheFirstPlace() {
        val two = onB.copy(layout = PanelLayout(panel.pages + page("e", folder = true)))
        fun left(from: UiState, vararg opened: String) =
            opened.fold(from.onAuto(ShowPage("g", back = true))) { st, id -> st.onPage(id) }.onAuto(restore).let { it.pageId to it.trail }
        assertEquals("f" to listOf("b"), left(two, "f"))
        assertEquals("フォルダの中のフォルダ", "e" to listOf("b", "f"), left(two, "f", "e"))
        assertEquals("前にいた所もフォルダ", "e" to listOf("b", "f"), left(two.onPage("f"), "e"))
        assertEquals("前にいたのと同じフォルダ", "f" to listOf("b"), left(two.onPage("f"), "f"))
        assertEquals("もう替わったページとは関わりのない所", "f" to listOf("a"), left(two, "a", "f"))
    }

    /** 替わっている間に知らせが来て、ダッシュボードの中で別のページへ移った: 手で動かした訳ではないので、離れたら前のボタンに戻る。 */
    @Test
    fun anAlertWhileSwitchedDoesNotLoseTheWayBack() {
        val quake = DashAlert("t3", "quake", "見本")
        val tiled = onB.copy(dashLayout = DashLayout(dash.pages + DashPageDef("d3", "知らせ", listOf(DashTileDef("t3", "quakeBanner", "地震", null)))))
        val alerted = tiled.onAuto(game).onDashAlert(quake)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d3"), at(alerted))
        assertEquals(at(tiled), at(alerted.onAuto(restore)))
        // つなぎ直した PC が同じ切り替えを送り直しても、知らせのページは奪わず、戻る先も変わらない
        assertEquals(at(alerted), at(alerted.onAuto(game)))
        assertEquals(at(tiled), at(alerted.onAuto(game).onAuto(restore)))
        // 知らせの後に手で動かした・手で別のタブへ移った後の知らせは、戻さない
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(alerted.copy(dashPageId = "d1").onAuto(restore)))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d3"), at(tiled.onAuto(game).onTab(Tab.MIXER).onDashAlert(quake).onAuto(restore)))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d3"), at(alerted.onTab(Tab.MIXER).onDashAlert(quake).onAuto(restore)))
        // 知らせが開いたのが、切り替えで出していたのと同じページでも
        val same = onB.copy(dashLayout = DashLayout(listOf(dash.pages[0], DashPageDef("d2", "ゲーム", listOf(DashTileDef("t3", "quakeBanner", "地震", null))))))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(same.onAuto(game).onTab(Tab.MIXER).onDashAlert(quake).onAuto(restore)))
        assertEquals("動かしていなければ、同じページの知らせでも戻る", at(same), at(same.onAuto(game).onDashAlert(quake).onAuto(restore)))
        assertEquals("知らせの後に、手でゲームのページへ戻した", at(tiled), at(alerted.onDashPage("d2").onAuto(restore)))
        assertEquals("開かない設定なら、手で出し直した時と同じ", at(same), at(same.copy(autoDash = false).onAuto(game).onTab(Tab.MIXER).onDashAlert(quake).onTab(Tab.DASHBOARD).onAuto(restore)))
    }

    /** 知らせのページから手で別のタブへ行き、手で戻ってきた: そこは手で選んだ所なので、ゲームを離れても奪わない(ゲームのページへ戻った時は、離れたら戻す)。 */
    @Test
    fun comingBackToTheAlertPageByHandIsAChoice() {
        val quake = DashAlert("t3", "quake", "見本")
        val tiled = onB.copy(dashLayout = DashLayout(dash.pages + DashPageDef("d3", "知らせ", listOf(DashTileDef("t3", "quakeBanner", "地震", null)))))
        val away = tiled.onAuto(game).onDashAlert(quake).onTab(Tab.MIXER)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d3"), at(away.onTab(Tab.DASHBOARD).onAuto(restore)))
        assertEquals("戻らなければ、前に見ていたページ", Triple(Tab.MIXER, "b", "d1"), at(away.onAuto(restore)))
        assertEquals("そこからゲームのページへ戻った", at(tiled), at(away.onTab(Tab.DASHBOARD).onDashPage("d2").onAuto(restore)))
        assertEquals(at(tiled), at(tiled.onAuto(game).onTab(Tab.MIXER).onTab(Tab.DASHBOARD).onAuto(restore)))
    }

    /** 端末の設定を開いたままでも、開く知らせは見える(閉じるまで気づけない所に出さない)。 */
    @Test
    fun anAlertThatOpensClosesTheSettings() {
        val alert = DashAlert("t1", "quake", "見本")
        val open = onB.copy(settingsOpen = true)
        assertEquals(false, open.onDashAlert(alert).settingsOpen)
        val held = open.onFinger(true).onDashAlert(alert)
        assertEquals("触れている間は、そのまま", true, held.settingsOpen)
        assertEquals(false, held.onFinger(false).settingsOpen)
        assertEquals("印を付けるだけの設定", true, open.copy(autoDash = false).onDashAlert(alert).settingsOpen)
        assertEquals("ダッシュボードのタブが無い", true, open.copy(features = all.copy(dashboard = false)).onDashAlert(alert).settingsOpen)
        assertEquals("前面のアプリでの切り替えでは閉じない", true, open.onAuto(game).settingsOpen)
    }

    /** つなぎ直すたびに、PC は今の切り替えを送り直す。その間に手で動かした画面を奪わない。 */
    @Test
    fun theSameSwitchAgainDoesNothing() {
        val moved = onB.onAuto(game).onTab(Tab.PANEL)
        assertEquals(at(moved), at(moved.onAuto(game)))
        val paged = onB.onAuto(ShowPage("g", back = true)).onPage("a")
        assertEquals("a", paged.onAuto(ShowPage("g", back = true)).pageId)
        assertEquals("戻す知らせの後なら、また替わる", "g", paged.onAuto(restore).onAuto(ShowPage("g", back = true)).pageId)
        // 戻さない決まりは、今までどおり、そのアプリが前に出るたびに替える
        assertEquals("g", onB.onAuto(ShowPage("g")).onPage("a").onAuto(ShowPage("g")).pageId)
    }

    /** 別のゲームへ移った: PC は、戻してから次を出す。最後に戻る先は、初めにいた所。 */
    @Test
    fun anotherGameStillReturnsToTheFirstPlace() {
        val second = onB.onAuto(game).onAuto(restore).onAuto(AutoScreen("d1", back = true))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(second))
        assertEquals(at(onB), at(second.onAuto(restore)))
        // 1 つの知らせに両方あれば、戻してから出す
        assertEquals(at(onB), at(onB.onAuto(game).onAuto(AutoScreen("d1", back = true, restore = true)).onAuto(restore)))
    }

    @Test
    fun aSwitchWithoutBackStays() {
        val st = onB.onAuto(AutoScreen("d2")).onAuto(ShowPage("g"))
        assertEquals(Triple(Tab.DASHBOARD, "g", "d2"), at(st))
        assertEquals(at(st), at(st.onAuto(restore)))
    }

    @Test
    fun nothingHappensWhenAutoIsOffAndTurningItOffForgets() {
        val off = onB.onAutoSetting(false)
        for (m in listOf(game, restore, ShowPage("g", back = true), ShowPage("g"))) assertSame("$m", off, off.onAuto(m))
        assertEquals("ボタン(ページへ移る)は、オフでも効く", "g", off.onAuto(ShowPage("g", force = true)).pageId)

        val playing = onB.onAuto(game).onAuto(ShowPage("g", back = true))
        val again = playing.onAutoSetting(false).onAutoSetting(true)
        assertEquals("切った時に覚えを捨てる", at(playing), at(again.onAuto(restore)))
        assertEquals("手が離れるのを待たせていた物も", at(onB), at(onB.onFinger(true).onAuto(game).onAutoSetting(false).onFinger(false)))
    }

    @Test
    fun placesThatCannotBeShownAreIgnored() {
        assertSame(onB, onB.onAuto(AutoScreen("gone", back = true)))
        assertSame(onB, onB.onAuto(ShowPage("gone", back = true)))
        assertSame(onB, onB.onAuto(AutoScreen()))
        val noDash = onB.copy(features = all.copy(dashboard = false))
        assertSame(noDash, noDash.onAuto(game))
        // つないだ直後で、ダッシュボードの並びがまだ届いていない: 先に替えておく(届いた時に、無いページなら先頭になる)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(onB.copy(dashLayout = null).onAuto(game)))
    }

    /** 戻る先が、遊んでいる間に無くなっていた。 */
    @Test
    fun aPlaceThatIsGoneFallsBack() {
        val paged = onB.onAuto(ShowPage("g", back = true)).copy(layout = PanelLayout(panel.pages.filter { it.id != "b" }))
        assertEquals("a", paged.onAuto(restore).pageId)
        val mixer = onB.copy(tab = Tab.MIXER).onAuto(game)
        val noMixer = mixer.copy(features = all.copy(mixer = false), dashLayout = DashLayout(dash.pages.filter { it.id != "d1" }))
        assertEquals("使えないタブへは戻らない", Triple(Tab.DASHBOARD, "b", "d2"), at(noMixer.onAuto(restore)))
    }

    // ---- 押している間・なぞっている間 ----

    @Test
    fun switchesWaitForTheFingerAndThenHappenInOrder() {
        val held = onB.copy(holding = "talk").onAuto(game).onAuto(ShowPage("g", back = true))
        assertEquals(at(onB), at(held))
        val up = held.released()
        assertEquals(Triple(Tab.DASHBOARD, "g", "d2"), at(up))
        // 押している間に離れた分は、離した時に 1 回だけ行う(次のゲームの途中で押して離しても、戻らない)
        val left = onB.onAuto(game).copy(holding = "talk").onAuto(restore).released()
        assertEquals(at(onB), at(left))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(left.onAuto(game).copy(holding = "talk").released()))
        assertEquals("戻る先は、押していた時の画面", at(onB), at(up.onAuto(restore)))

        // 押している間に、始めて、離れた
        assertEquals(at(onB), at(held.onAuto(restore).released()))
        // 遊びながら押している間に、別のゲームへ
        val swapped = onB.onAuto(game).copy(dialing = true).onAuto(restore).onAuto(AutoScreen("d1", back = true))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(swapped))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(swapped.dialTouch(false)))
        assertEquals(at(onB), at(swapped.dialTouch(false).onAuto(restore)))
    }

    /** 画面のどこに触れていても待つ。押しているボタンやつまみを先に離しても、最後の指が離れるまでは替えない。 */
    @Test
    fun anyFingerOnTheScreenHoldsASwitchBack() {
        val touched = onB.onFinger(true).onAuto(game)
        assertEquals(at(onB), at(touched))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(touched.onFinger(false)))
        val talking = onB.onFinger(true).copy(holding = "talk").onAuto(game).released()
        assertEquals("指が外へ出て、ボタンだけ離れた", at(onB), at(talking))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d2"), at(talking.onFinger(false)))
        assertEquals("つまみだけ離れた", at(onB), at(onB.onFinger(true).dialTouch(true).onAuto(game).dialTouch(false)))
        assertEquals("ボタン(ページへ移る)は待たない", "g", onB.onFinger(true).onAuto(ShowPage("g", force = true)).pageId)
        assertEquals("触れている間に切れても、指は指のまま", true, LinkFlow.lost(touched, 1_000).finger)
    }

    /** 知らせ(DashAlert)も待つ。ほかの切り替えの後で開き(隠されない)、待つ間に手で動いても開く。設定がオフなら、離しても開かない。 */
    @Test
    fun anAlertWaitsForTheFingerToo() {
        val quake = DashAlert("t3", "quake", "見本")
        val tiled = onB.copy(dashLayout = DashLayout(dash.pages + DashPageDef("d3", "知らせ", listOf(DashTileDef("t3", "quakeBanner", "地震", null)))))
        val both = tiled.onFinger(true).onAuto(game).onDashAlert(quake)
        assertEquals(at(tiled) to true, at(both) to both.dashMark)
        val up = both.onFinger(false)
        assertEquals(Triple(Tab.DASHBOARD, "b", "d3") to false, at(up) to up.dashMark)
        assertEquals("離れたら、触れていた時の画面へ", at(tiled), at(up.onAuto(restore)))

        val first = tiled.onFinger(true).onDashAlert(quake)
        val leaving = tiled.onAuto(game).onFinger(true).onDashAlert(quake).onAuto(restore)
        for (st in listOf(first.onAuto(game), first.onAuto(restore), both.onAuto(restore), leaving, both.onTab(Tab.MIXER))) {
            val shown = st.onFinger(false)
            assertEquals(Triple(Tab.DASHBOARD, "b", "d3") to false, at(shown) to shown.dashMark)
        }
        assertEquals("前面のアプリに合わせない設定でも", "d3", tiled.onAutoSetting(false).arrived(quake, finger = true, typing = false).onFinger(false).dashPageId)
        assertEquals("その設定を切った時も、待たせた知らせは残る", "d3", both.onAutoSetting(false).onFinger(false).dashPageId)
        val off = tiled.copy(autoDash = false).onFinger(true).onDashAlert(quake).onFinger(false)
        assertEquals(at(tiled) to true, at(off) to off.dashMark)
    }

    /** 待っている間に、もう片方の手で別の所へ動いた: そこを残し、待たせていた物は済んだ事にする(つなぎ直すたびに同じ物が送り直されるので、覚えていないと奪われる。「戻す」を忘れると、次の切り替えが無視される)。 */
    @Test
    fun aPlaceChosenWhileASwitchWaitsIsKeptAndTheSwitchCountsAsDone() {
        val held = onB.copy(holding = "talk").onAuto(game)
        val mixer = held.onTab(Tab.MIXER).released()
        assertEquals("見えていないダッシュボードは、ゲームのページ(手で開けば出る)", Triple(Tab.MIXER, "b", "d2"), at(mixer))
        assertSame("送り直されても奪われない", mixer, mixer.onAuto(game))
        assertEquals("離れたら、出なかったページの跡も残さない", Triple(Tab.MIXER, "b", "d1"), at(mixer.onAuto(restore)))

        val rule = ShowPage("g", back = true)
        val paged = onB.copy(holding = "talk").onAuto(rule).onPage("a").released()
        assertEquals("a", paged.pageId)
        assertSame(paged, paged.onAuto(rule))
        assertEquals("a", paged.onAuto(restore).pageId)
        assertEquals("タブだけを選んだ時は、ページは決まりのとおり", Triple(Tab.PANEL, "g", "d1"), at(onB.copy(tab = Tab.MIXER).onFinger(true).onAuto(rule).onTab(Tab.PANEL)))

        val folder = onB.onAuto(rule).onFinger(true).onAuto(restore).onPage("f")
        assertEquals("離れるのを待つ間に開いたフォルダからは、離れたアプリのページへ戻らない", "f" to listOf("b"), folder.pageId to folder.trail)
        val dashed = onB.copy(tab = Tab.MIXER).onAuto(game).onTab(Tab.MIXER).onFinger(true).onAuto(restore).onTab(Tab.DASHBOARD).onFinger(false)
        assertEquals("離れるのを待つ間に手で開いたダッシュボードは、開いたまま", Triple(Tab.DASHBOARD, "b", "d1"), at(dashed))
        assertEquals("同じ所を選び直しただけなら、忘れない", Tab.DASHBOARD, held.onTab(Tab.PANEL).released().tab)

        val watching = onB.copy(tab = Tab.DASHBOARD, dashLayout = DashLayout(dash.pages + DashPageDef("d3", "空", emptyList()))).onFinger(true).onAuto(game)
        assertEquals("ダッシュボードのページを選んだ時も", "d3", watching.onDashPage("d3").onFinger(false).dashPageId)
        assertEquals("d2", watching.onDashPage("d1").onFinger(false).dashPageId)

        val leaving = onB.onAuto(game).onTab(Tab.PANEL).copy(holding = "talk").onAuto(restore).onTab(Tab.MIXER).released()
        assertEquals(Tab.MIXER, leaving.tab)
        assertEquals("次のゲームで替わる", Tab.DASHBOARD, leaving.onAuto(game).tab)
    }

    /** 手で動いて済ませた切り替えは、見ていない知らせの印も、開いたフォルダからの戻り道も替えない。 */
    @Test
    fun aSwitchDoneByHandLeavesTheMarkAndTheWayBack() {
        assertEquals("ダッシュボードは、まだ見ていない", true, onB.copy(dashMark = true).onFinger(true).onAuto(game).onTab(Tab.MIXER).dashMark)
        val folder = onB.onFinger(true).onAuto(ShowPage("g", back = true)).onPage("f")
        assertEquals("f" to listOf("b"), folder.pageId to folder.trail)
    }

    // ---- 切れてから、またつながるまで ----

    @Test
    fun theReturnSurvivesALostLinkButNotAnotherPc() {
        val pc = PcEntry("pc-a", "机の PC", "FP", "TOKEN")
        val playing = onB.copy(shownPc = pc).onAuto(game)
        val lost = LinkFlow.lost(playing.copy(holding = "talk").onAuto(ShowPage("g")), 1_000)
        assertEquals("待たせていた切り替えは忘れる", emptyList<AutoMove>(), lost.later)
        assertEquals("切れただけでは、替わった画面のまま", at(playing), at(lost))
        val again = LinkFlow.ready(LinkFlow.joined(lost, pc), all, null)
        assertEquals("つなぎ直した PC が、同じ切り替えを送り直しても動かず、離れたら戻る", at(onB), at(again.onAuto(game).onAuto(restore)))

        // 触れている間に「戻す」が待っていたまま切れた: PC は伝え終えたと思っていて、つなぎ直しても「戻す」を付けない
        val cut = LinkFlow.lost(playing.onFinger(true).onAuto(restore).onAuto(AutoScreen("d1", back = true)), 1_000)
        assertEquals(at(onB), at(cut))
        assertEquals("1 通で「戻して出す」でも、戻すだけ", at(onB), at(LinkFlow.lost(playing.onFinger(true).onAuto(AutoScreen("d1", back = true, restore = true)), 1_000)))
        val next = LinkFlow.ready(LinkFlow.joined(cut.onFinger(false), pc), all, null).onAuto(AutoScreen("d1", back = true))
        assertEquals(Triple(Tab.DASHBOARD, "b", "d1"), at(next))
        assertEquals(at(onB), at(next.onAuto(restore)))

        // 知らせも伝え終えている: 待ったまま切れたら、ここで開く
        val tiled = playing.copy(dashLayout = DashLayout(dash.pages + DashPageDef("d3", "知らせ", listOf(DashTileDef("t3", "quakeBanner", "地震", null)))))
        assertEquals("d3", LinkFlow.lost(tiled.onFinger(true).onDashAlert(DashAlert("t3", "quake", "見本")), 1_000).dashPageId)

        val other = LinkFlow.joined(lost, PcEntry("pc-b", "別の PC", "FP2", "TOKEN2"))
        assertNull(other.pageFrom)
        assertNull(other.tabFrom)
    }

    /** 切ってホームへ戻った(「自動でつなぐ」がオフで裏に回った時も): 次に開くのは、替わる前に見ていたページ。 */
    @Test
    fun goingHomeKeepsThePagesFromBeforeTheSwitch() {
        val playing = onB.onAuto(game).onAuto(ShowPage("g", back = true))
        val home = LinkFlow.cleared(playing)
        assertEquals(Triple<Tab?, String?, String?>(null, "b", "d1"), at(home))
        assertNull(home.layout)
        assertEquals("手で動かした後なら、そのページ", "a", LinkFlow.cleared(playing.onPage("a")).pageId)
    }

    // ---- 読み書き ----

    @Test
    fun theMessageIsReadLoosely() {
        assertEquals(0x5F, DsType.AUTO_SCREEN)
        assertEquals(AutoScreen("d2", back = true), AutoScreen.parse("""{"dashPageId":"d2","back":true,"extra":1}""".toByteArray()))
        assertEquals("形の違う値は無い物とする", AutoScreen(), AutoScreen.parse("""{"dashPageId":5,"back":"yes","restore":null}""".toByteArray()))
        assertEquals(ShowPage("p", force = false, back = false), ShowPage.parse("""{"pageId":"p","back":1}""".toByteArray()))
    }
}
