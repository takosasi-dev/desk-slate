// 前面のアプリに合わせた切り替えと知らせの決まり(AutoLogic.kt)を、出来事の順番の総当たりで確かめる: 触れる・打つ・ゲームの始まりと終わり・別のゲームへの乗り換え・知らせ・手で動く・切れる、がどの順に来ても、
// 触れている間は画面が動かない。知らせは必ず見える。手で選んだ所は奪われない。離れたアプリの画面は、どこにも残らない。
// 1 つずつの場面は AutoScreenTest.kt、本物の指とキーボードは FingerTest.kt。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.PcEntry
import org.junit.Assert.assertEquals
import org.junit.Test

class AutoOrderTest {
    private val all = Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false)
    private val pc = PcEntry("pc-a", "机の PC", "FP", "TOKEN")

    private fun page(id: String, folder: Boolean = false) = PanelPage(id, id, 2, 3, emptyList(), folder)

    /** パネルの b を出している。d3 は知らせのタイルのあるページ。 */
    private val start = UiState(
        screen = Screen.TABS, link = Link.ON, shownPc = pc, features = all, tab = Tab.PANEL,
        layout = PanelLayout(listOf(page("a"), page("b"), page("g"), page("h"), page("f", folder = true))), pageId = "b",
        dashLayout = DashLayout(
            listOf(
                DashPageDef("d1", "PC", emptyList()), DashPageDef("d2", "ゲーム", emptyList()), DashPageDef("d4", "ゲーム 2", emptyList()),
                DashPageDef("d3", "知らせ", listOf(DashTileDef("t3", "quakeBanner", "地震", null))),
            ),
        ),
        dashPageId = "d1",
    )

    /** そのゲームの間だけの画面: ダッシュボードのページと、パネルのページ。 */
    private val goals = mapOf(1 to ("d2" to "g"), 2 to ("d4" to "h"))

    private val restore = AutoScreen(restore = true)
    private val quake = DashAlert("t3", "quake", "見本")
    private val alertPlace = Tab.DASHBOARD to "d3"

    /** 今いる所の全部(見えていないタブのページも)。 */
    private data class Spot(val tab: Tab?, val page: String?, val trail: List<String>, val dash: String?)

    private fun spot(st: UiState) = Spot(st.tab, st.pageId, st.trail, st.dashPageId)

    /**
     * 端末と、外から見て分かる事。[game] は前面のゲーム(0 = 無し)。[alerted] は、この指が触れている間に(画面を替える)知らせが来た。[due] は、ゲームの画面をまだ出していない(手でも動いていない)。
     * [home] は、ゲームが始まった時にいた所(手で動いたら、もう比べない)。[chosen] は、手で選んだままの所(次のゲームか、画面を替える知らせまで)。[hand] は、手で選んだ事のあるページ。
     */
    private data class World(
        val st: UiState, val finger: Boolean = false, val typing: Boolean = false, val game: Int = 0, val alerted: Boolean = false, val due: Boolean = false,
        val home: Spot? = null, val chosen: Pair<Tab?, String?>? = null, val hand: Set<String> = emptySet(),
    ) {
        val free get() = !finger && !typing
    }

    private enum class Ev(val label: String) {
        FINGER("指"), KEYS("キーボード"), GAME1("ゲーム 1"), GAME2("ゲーム 2"), LEAVE("離れる"), ALERT("知らせ"), LINK("切れてつなぐ"), AWAY("切れている間に離れてつなぐ"),
        MIXER("ミキサーへ"), PANEL("パネルへ"), DASH("ダッシュボードへ"), PAGE("a へ"), GPAGE("g へ"), FOLDER("フォルダへ"), BACK("フォルダから戻る"), D1("d1 へ"), D2("d2 へ"),
    }

    private fun rules(game: Int): List<AutoMove> = goals[game]?.let { (dash, page) -> listOf(AutoScreen(dash, back = true), ShowPage(page, back = true)) } ?: emptyList()

    /** 今のゲームの物でない、ゲームの画面(手で選んだ事のある物は、居てよい)。 */
    private fun World.others(): Set<String> = (goals - game).values.flatMap { it.toList() }.toSet() - hand

    private fun World.receive(moves: List<AutoMove>) = moves.fold(st) { s, m -> s.arrived(m, finger, typing) }

    /** ゲーム [n] が前面に来た(0 = 離れた)。PC は、別の行き先を伝えてある時は、先に戻す。 */
    private fun World.play(n: Int): World? {
        if (n == game) return null
        val back = copy(st = receive(listOfNotNull(restore.takeIf { game != 0 })))
        return back.copy(
            st = back.receive(rules(n)), game = n, due = n != 0, chosen = chosen.takeIf { n == 0 && it?.second !in goals.values.flatMap { g -> g.toList() } },
            home = if (n == 0) home.takeIf { !alerted } else home ?: spot(back.st).takeIf { restore !in back.st.later },
        )
    }

    /** 切れて、つなぎ直した。PC は、今の決まりだけを送り直す(知らせは伝え終えたと見ている)。行き先が無ければ、覚えを消させる。 */
    private fun World.linked(now: Int): World =
        copy(st = LinkFlow.ready(LinkFlow.joined(LinkFlow.lost(st, 1_000), pc), all, null).copy(lostAt = 0, nowPlayingAt = 0), alerted = false, home = home.takeIf { !alerted }, due = due && now != 0)
            .let { it.copy(st = it.receive(if (now == 0) listOf(restore) else rules(now)), game = now) }

    /** 手で動いた。同じ所を選び直しただけなら null(動いていない)。[id] は、名指しで選んだページ。 */
    private fun World.move(next: UiState, id: String? = null): World? = if (next.tab == st.tab && next.pageId == st.pageId && next.dashPageId == st.dashPageId) null else
        copy(st = next, due = false, home = null, chosen = if (alerted) null else next.place, hand = hand + listOfNotNull(id))

    private fun World.after(e: Ev): World? = when (e) {
        Ev.FINGER -> copy(st = st.hands(!finger, typing), finger = !finger, alerted = false, due = due && !alerted)
        Ev.KEYS -> copy(st = st.hands(finger, !typing), typing = !typing)
        Ev.GAME1 -> play(1)
        Ev.GAME2 -> play(2)
        Ev.LEAVE -> play(0)
        Ev.ALERT -> if (!st.autoDash) copy(st = receive(listOf(quake))) else copy(st = receive(listOf(quake)), alerted = finger, due = due && finger, home = home.takeIf { game != 0 }, chosen = null)
        Ev.LINK -> linked(game)
        Ev.AWAY -> if (game == 0) null else linked(0).copy(chosen = chosen.takeIf { it?.second !in goals.values.flatMap { g -> g.toList() } })
        Ev.MIXER -> move(st.onTab(Tab.MIXER))
        Ev.PANEL -> move(st.onTab(Tab.PANEL))
        Ev.DASH -> move(st.onTab(Tab.DASHBOARD))
        Ev.PAGE -> if (st.tab != Tab.PANEL) null else move(st.onPage("a"))
        Ev.GPAGE -> if (st.tab != Tab.PANEL) null else move(st.onPage("g"), "g")
        Ev.FOLDER -> if (st.tab != Tab.PANEL) null else move(st.onPage("f"))
        Ev.BACK -> if (st.tab != Tab.PANEL || st.pageId != "f") null else move(st.onFolderBack())
        Ev.D1 -> if (st.tab != Tab.DASHBOARD) null else move(st.onDashPage("d1"))
        Ev.D2 -> if (st.tab != Tab.DASHBOARD) null else move(st.onDashPage("d2"), "d2")
    }

    /** 手で名指しした所。フォルダの「戻る」は、行き先を選んでいない。 */
    private val picks = mapOf(
        Ev.PAGE to (Tab.PANEL to "a"), Ev.GPAGE to (Tab.PANEL to "g"), Ev.FOLDER to (Tab.PANEL to "f"), Ev.D1 to (Tab.DASHBOARD to "d1"), Ev.D2 to (Tab.DASHBOARD to "d2"),
    )

    /** [w] で [e] が起きて [n] になった。破った決まりの名前(無ければ null)。 */
    private fun broken(w: World, e: Ev, n: World): String? {
        val moved = n.st.place != w.st.place
        val waiting = w.st.later.isNotEmpty()
        val opens = w.st.autoDash
        val play = e == Ev.GAME1 || e == Ev.GAME2 || e == Ev.LEAVE
        return when {
            e == Ev.ALERT && !opens && (moved || n.st.later != w.st.later) -> "設定がオフなのに、知らせで動いた"
            // 触れている・打っている間
            moved && w.finger && (play || e == Ev.ALERT || e == Ev.KEYS) -> "触れている間に替わった"
            moved && w.typing && (play || (e == Ev.FINGER && !w.alerted)) -> "打っている間に替わった"
            moved && (e == Ev.FINGER && !w.finger || e == Ev.KEYS && !w.typing) -> "触れた・打ち始めただけで替わった"
            moved && !waiting && (e == Ev.FINGER || e == Ev.KEYS || e == Ev.LINK) -> "何も待っていないのに替わった"
            n.free && (n.st.later.isNotEmpty() || n.st.finger) -> "手が離れても待っている"
            // 知らせ
            e == Ev.ALERT && opens && !w.finger && n.st.place != alertPlace -> "知らせが開かない"
            w.alerted && !n.finger && n.st.place != alertPlace -> "待たせた知らせが開かない"
            w.alerted && e == Ev.LINK && n.st.place != alertPlace -> "待たせた知らせが、切れた時に消えた"
            e == Ev.ALERT && (w.finger || !opens) && n.st.dashMark != (w.st.dashMark || w.st.tab != Tab.DASHBOARD) -> "知らせの印"
            opens && !n.finger && n.st.dashMark -> "開いたのに印が残っている"
            // 手で選んだ所
            e == Ev.MIXER && n.st.tab != Tab.MIXER || e == Ev.PANEL && n.st.tab != Tab.PANEL || e == Ev.DASH && n.st.tab != Tab.DASHBOARD -> "手で選んだタブにいない"
            picks[e]?.let { it != n.st.place } == true -> "手で選んだページにいない"
            n.chosen != null && n.chosen != n.st.place -> "手で選んだ所が奪われた"
            e >= Ev.MIXER && n.st.later.any { it !is DashAlert } -> "手で動いたのに、切り替えが待っている"
            // ゲームの間と、離れた後
            n.free && goals[n.game]?.let { it != n.st.tabFrom?.shown to n.st.pageFrom?.shown } == true -> "ゲームの間なのに覚えが無い"
            w.due && n.due && n.free && !w.alerted && (e == Ev.FINGER || e == Ev.KEYS) && n.st.place != Tab.DASHBOARD to goals[n.game]?.first -> "ゲームの画面が出ない"
            n.free && n.game == 0 && (n.st.tabFrom != null || n.st.pageFrom != null) -> "離れたのに覚えが残っている"
            n.free && n.others().any { it == n.st.dashPageId || it == n.st.pageId || it in n.st.trail } -> "離れたアプリの画面が残っている"
            n.free && n.game == 0 && n.home != null && n.home != spot(n.st) -> "元の所に戻らない"
            else -> null
        }
    }

    private class Node(val w: World, val prev: Node?, val e: Ev?) {
        fun way(): String = generateSequence(this) { it.prev }.mapNotNull { it.e?.label }.toList().reversed().joinToString(" → ")
    }

    /** [from] から [depth] 回までの出来事の、全部の並びを試す(同じ状態からの続きは 1 回だけ)。破った決まりごとに、いちばん短い並びを書く(無ければ空)。 */
    private fun search(from: UiState, depth: Int): String {
        val found = sortedMapOf<String, String>()
        val seen = hashSetOf(World(from))
        var level = listOf(Node(World(from), null, null))
        repeat(depth) {
            level = level.flatMap { node ->
                Ev.entries.mapNotNull { e ->
                    val n = node.w.after(e) ?: return@mapNotNull null
                    // 離れて手も離れたら、次のゲームは新しく数える
                    val next = Node(if (n.free) n.copy(due = false, home = n.home.takeIf { n.game != 0 }) else n, node, e)
                    val bad = broken(node.w, e, n)
                    if (bad != null) found.getOrPut(bad) { next.way() }
                    next.takeIf { bad == null && seen.add(it.w) }
                }
            }
        }
        println("$depth 回まで ${seen.size} 通り")
        return found.entries.joinToString("\n") { (rule, way) -> "$rule: $way" }
    }

    @Test
    fun everyOrderOfEventsKeepsTheRules() = assertEquals("", search(start, 7))

    /** 設定「知らせでダッシュボードに切り替える」がオフ: 知らせは印を付けるだけで、待たせている切り替えにも、手で選んだ所にも触らない。 */
    @Test
    fun alertsThatOnlyMarkChangeNothingElse() = assertEquals("", search(start.copy(autoDash = false), 7))
}
