// 指でめくるのと画面の切り替えが重なった時を、本物の順(メイン スレッドの列と、1 コマごとの組み直し)で確かめる(窓も端末も使わない)。
// Compose の試験の土台(FingerTest)は、指の動きをその場で最後まで処理するので、「なぞるのと離すのがまとめて届く」「離した直後に切り替えが届く」の順が本物と違う。
// 1 コマの長さを変えて、動きの重い端末も見る。環境変数 ORDER_SEEDS で、でたらめに触る回数を増やせる。
package io.github.takosasidev.deskslate

import android.os.Looper
import android.os.SystemClock
import android.provider.Settings
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import androidx.compose.runtime.MutableState
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.InternalComposeUiApi
import androidx.compose.ui.platform.ViewRootForTest
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getAllSemanticsNodes
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowChoreographer
import org.robolectric.shadows.ShadowSystemClock
import java.time.Duration
import kotlin.math.abs
import kotlin.math.sign
import kotlin.random.Random

@OptIn(ExperimentalComposeUiApi::class, InternalComposeUiApi::class)
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = TABLET)
class RealOrderTest {
    private lateinit var host: ActivityController<MainActivity>
    private lateinit var connector: Connector

    /** 1 コマの長さ(ミリ秒)。 */
    private var frame = 16L

    private fun slot(name: String) = Connector::class.java.getDeclaredField(name).apply { isAccessible = true }

    @Suppress("UNCHECKED_CAST")
    private val state: MutableState<UiState> get() = slot("ui\$delegate").get(connector) as MutableState<UiState>

    private val drawn = View::class.java.getDeclaredField("mPrivateFlags").apply { isAccessible = true }

    private fun start() {
        ShadowChoreographer.setPaused(true)
        ShadowChoreographer.setFrameDelay(Duration.ofMillis(frame))
        host = Robolectric.buildActivity(MainActivity::class.java).setup()
        connector = Connector.get(host.get())
        // 試験の土台は絵を描かないので、本物なら描く時に行う大きさの計り直しを、描く直前に行い、描いた事にする(しないと、次に描き直しを求めても届かない)
        val content = host.get().findViewById<View>(android.R.id.content)
        content.viewTreeObserver.addOnPreDrawListener {
            roots(content).forEach {
                it.measureAndLayoutForTest()
                drawn.setInt(it.view, drawn.getInt(it.view) and Int.MAX_VALUE) // PFLAG_INVALIDATED(いちばん上のビット)
            }
            true
        }
        step(200)
    }

    @After
    fun forget() {
        pace(16)
        settle(UiState()) // Connector は試験をまたいで 1 つ
        step(100)
        slot("turned").set(connector, null)
        host.close()
        step(300)
    }

    private fun settle(ui: UiState) {
        Connector::class.java.getDeclaredMethod("settle", UiState::class.java).apply { isAccessible = true }.invoke(connector, ui)
    }

    private fun set(change: (UiState) -> UiState) {
        state.value = change(state.value)
    }

    private fun arrive(m: AutoMove) = set { if (m is DashAlert) connector.onAlert(it, m) else connector.onAutoMove(it, m) }

    private fun pace(ms: Long) {
        frame = ms
        ShadowChoreographer.setFrameDelay(Duration.ofMillis(ms))
    }

    /** 1 コマ進むたびに、出ているタブとページの列の位置を足す。 */
    private var trace: ArrayList<Pair<Tab?, Float?>>? = null

    private fun step(ms: Long) {
        var left = ms
        do {
            val now = minOf(frame, left)
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(now))
            trace?.let { it += connector.ui.tab to pagerAt() }
            left -= now
        } while (left > 0)
    }

    /** [ui] を出し直す(前の回の指・待ち・動きを残さない)。 */
    private fun show(ui: UiState) {
        pace(16)
        if (isDown) up()
        connector.finger(false)
        connector.typing(false)
        settle(UiState())
        step(200)
        slot("turned").set(connector, null)
        slot("noticeLater").setBoolean(connector, false)
        set { ui }
        step(600)
    }

    private var x = 0f
    private var y = 0f
    private var downAt = 0L
    private var isDown = false

    /** [late] = 起きてから届くまでの遅れ(メイン スレッドが止まっていた間)。 */
    private fun send(action: Int, late: Long = 0) {
        val now = SystemClock.uptimeMillis() - late
        if (action == MotionEvent.ACTION_DOWN) downAt = now
        MotionEvent.obtain(downAt, now, action, x, y, 0).let {
            host.get().dispatchTouchEvent(it)
            it.recycle()
        }
    }

    private fun down() {
        x = host.get().window.decorView.width / 2f
        y = host.get().window.decorView.height / 2f
        isDown = true
        send(MotionEvent.ACTION_DOWN)
    }

    /** 何も無い隅に触れる(札やタブを押す指の代わり)。 */
    private fun corner() {
        x = 2f
        y = 2f
        isDown = true
        send(MotionEvent.ACTION_DOWN)
    }

    private fun move(dx: Float, every: Long) {
        if (every > 0) step(every)
        x += dx
        send(MotionEvent.ACTION_MOVE)
    }

    private fun up(cancel: Boolean = false) {
        isDown = false
        send(if (cancel) MotionEvent.ACTION_CANCEL else MotionEvent.ACTION_UP)
    }

    private fun flick(dx: Float = -60f) {
        down()
        step(16)
        repeat(6) { move(dx, 16) }
        up()
    }

    private fun roots(v: View): List<ViewRootForTest> = when (v) {
        is ViewRootForTest -> listOf(v)
        is ViewGroup -> (0 until v.childCount).flatMap { roots(v.getChildAt(it)) }
        else -> listOf()
    }

    /** ページの列が今どこにあるか(2.5 = 3 枚目と 4 枚目の間)。列が無ければ null。タブが替わる一瞬は 2 つあるので、今のタブの枚数の物を選ぶ。 */
    private fun pagerAt(): Float? {
        val pages = (if (connector.ui.tab == Tab.PANEL) connector.ui.layout?.let { Pages.row(it).size } else connector.ui.dashLayout?.pages?.size) ?: return null
        return roots(host.get().findViewById(android.R.id.content)).flatMap { it.semanticsOwner.getAllSemanticsNodes(false) }
            .filter { SemanticsProperties.HorizontalScrollAxisRange in it.config && SemanticsProperties.SelectableGroup !in it.config && SemanticsActions.ScrollBy in it.config }
            .map { it.config[SemanticsProperties.HorizontalScrollAxisRange] to it.size.width + 30f } // ページの幅と、間の 12dp
            .lastOrNull { (r, w) -> pages == 1 || abs(r.maxValue() - (pages - 1) * w) < 40f }
            ?.let { (r, w) -> r.value() / w }
    }

    /** 覚えているページの番号(フォルダの中・ページの無いタブなら null)。 */
    private fun wantAt(): Int? = connector.ui.run {
        when (tab) {
            Tab.PANEL -> layout?.let { l -> Pages.row(l).indexOfFirst { it.id == pageId }.takeIf { it >= 0 } }
            Tab.DASHBOARD -> dashLayout?.let { l -> l.pages.indexOfFirst { it.id == dashPageId }.takeIf { it >= 0 } }
            else -> null
        }
    }

    /** 指を離して全部が止まった後の決まりのうち、破っている物。 */
    private fun broken(): String? {
        val want = if (connector.ui.settingsOpen || connector.ui.screen != Screen.TABS) null else wantAt()
        val at = pagerAt()
        return when {
            slot("turned").get(connector) != null -> "めくっている印が残った"
            slot("fingerDown").getBoolean(connector) -> "触れている印が残った"
            slot("noticeLater").getBoolean(connector) -> "小窓を閉じる約束が残った"
            connector.ui.later.isNotEmpty() -> "待たせた物が残った ${connector.ui.later}"
            connector.ui.finger -> "待ち続けている"
            want != null && (at == null || abs(at - want) > 0.0005f) -> "$want のはずが $at が出ている"
            else -> null
        }
    }

    private fun here() = "${connector.ui.tab}/${connector.ui.place.second}"

    /** [body] の間に、ページの列の動く向きが変わった回数(はじいた勢いで少し行き過ぎて戻るのも 1 回)。 */
    private fun turns(body: () -> Unit): Int {
        val seen = ArrayList<Pair<Tab?, Float?>>()
        trace = seen
        body()
        trace = null
        var last = 0f
        var n = 0
        for ((a, b) in seen.zipWithNext()) {
            val by = if (a.first == b.first && a.second != null && b.second != null) b.second!! - a.second!! else 0f
            if (a.first != b.first) last = 0f
            if (abs(by) < 0.0005f) continue
            if (last != 0f && sign(by) != last) n++
            last = sign(by)
        }
        return n
    }

    private val alert = DashAlert(Samples.DASH.pages[0].tiles[6].id, "monitor", "見本")
    private val quake = DashAlert(Samples.DASH.pages[2].tiles[0].id, "quake", "見本")
    private val restore = AutoScreen(restore = true)
    private val moves = listOf(null, ShowPage("p4"), ShowPage("p4", back = true), AutoScreen("d2", back = true), alert)

    /** 動きが重いと、触れてから離すまでの動きが 1 度に届く。めくったと分かるのは、その後の番。待たせていた切り替えが、先に動いてはいけない。 */
    @Test
    fun なぞるのと離すのがまとめて届いても_めくった先にいる() {
        start()
        val bad = ArrayList<String>()
        for (ms in listOf(16L, 80L)) for (alone in listOf(3, 1, 0)) for (m in moves) {
            show(Samples.on(Tab.PANEL))
            pace(ms)
            down()
            step(16)
            m?.let(::arrive)
            repeat(alone) {
                move(-60f, 16)
                step(0)
            }
            val rest = 6 - alone
            ShadowSystemClock.advanceBy(Duration.ofMillis(rest * 8L))
            repeat(rest) { i ->
                x -= 60f
                send(MotionEvent.ACTION_MOVE, late = (rest - 1 - i) * 8L)
            }
            up()
            step(1_600)
            val got = "${here()} パネルは ${connector.ui.pageId} ${broken()}"
            if (got != "${if (m is DashAlert) "DASHBOARD/d1" else "PANEL/p2"} パネルは p2 null") bad += "1 コマ $ms・初めの $alone 個だけ別に届く・$m: $got"
        }
        assertEquals("", bad.joinToString("\n"))
    }

    /** はじいて離した後の、どの時に届いても、めくった先か切り替え先に、まっすぐ着く。 */
    @Test
    fun はじいた後のどの時に届いても_行ったり来たりしない() {
        start()
        val bad = ArrayList<String>()
        for ((tab, targets) in listOf(
            Tab.PANEL to listOf(ShowPage("p4", back = true), ShowPage("p1"), AutoScreen("d2", back = true)),
            Tab.DASHBOARD to listOf(AutoScreen("d3", back = true), AutoScreen("d1", back = true), quake),
        )) for (m in targets) for (ms in listOf(16L, 80L)) for (t in 0L..480L step 48) {
            show(Samples.on(tab))
            pace(ms)
            flick()
            val n = turns {
                if (t > 0) step(t)
                arrive(m)
                step(1_600)
            }
            val ends = setOf(if (tab == Tab.PANEL) "PANEL/p2" else "DASHBOARD/d2", if (m is ShowPage) "PANEL/${m.pageId}" else "DASHBOARD/${(m as? AutoScreen)?.dashPageId ?: "d3"}")
            if (here() !in ends || n > 1 || broken() != null) bad += "1 コマ $ms・離して $t ミリ秒・$m: ${here()} 向きの変わり $n ${broken()}"
        }
        assertEquals("", bad.joinToString("\n"))
    }

    /** 引いて元のページへ戻しただけなら、何も選んでいない。待たせていた切り替えへ移る。 */
    @Test
    fun 引いて戻しただけなら_待たせていた切り替えへ移る() {
        start()
        val bad = ArrayList<String>()
        for (ms in listOf(16L, 100L)) for (hold in listOf(0L, 200L)) for (m in moves) {
            show(Samples.on(Tab.PANEL))
            pace(ms)
            down()
            step(16)
            repeat(5) { move(-40f, 16) }
            m?.let(::arrive)
            repeat(4) { move(35f, 32) }
            if (hold > 0) step(hold)
            up()
            step(1_600)
            val goal = when (m) {
                null -> "PANEL/p1"
                is ShowPage -> "PANEL/p4"
                is AutoScreen -> "DASHBOARD/d2"
                else -> "DASHBOARD/d1"
            }
            if (here() != goal || broken() != null) bad += "1 コマ $ms・止めて $hold ミリ秒・$m: ${here()} ${broken()}"
        }
        assertEquals("", bad.joinToString("\n"))
    }

    // ---- でたらめに触る ----

    private val row = listOf("p1", "p2", "p3", "p4", "p5", "p6")
    private val dash = listOf("d1", "d2", "d3")

    /** 1 手を選んで行い、何をしたかを返す。 */
    private fun act(r: Random, links: Boolean): String = when (r.nextInt(if (links) 24 else 20)) {
        0, 1 -> ShowPage(if (r.nextInt(8) == 0) "f1" else row[r.nextInt(6)], back = r.nextBoolean(), force = r.nextInt(5) == 0).let { arrive(it); "$it" }
        2 -> AutoScreen(dash[r.nextInt(3)], back = r.nextBoolean(), restore = r.nextBoolean()).let { arrive(it); "$it" }
        3 -> { arrive(restore); "戻す" }
        4 -> (if (r.nextBoolean()) alert else quake).let { arrive(it); "知らせ ${it.kind}" }
        5 -> { connector.onTimerDone(TimerDone("tea")); "タイマー" }
        6, 7, 8 -> if (isDown) { val c = r.nextInt(6) == 0; up(c); if (c) "取り消し" else "離す" } else { down(); "触れる" }
        9, 10 -> if (!isDown) "" else {
            val by = listOf(-150f, -60f, -20f, -4f, 4f, 20f, 60f, 150f)[r.nextInt(8)]
            val n = r.nextInt(1, 7)
            val every = listOf(0L, 4L, 8L, 16L)[r.nextInt(4)]
            repeat(n) { move(by, every) }
            "$n 回 $by ずつ($every ミリ秒おき)"
        }
        11, 12 -> if (isDown) "" else tap(r)
        13 -> r.nextBoolean().let { connector.typing(it); if (it) "打ち始める" else "打ち終わる" }
        14 -> {
            host.pause()
            if (isDown && r.nextBoolean()) up(cancel = true)
            step(r.nextLong(0, 40))
            host.resume()
            "裏へ回って戻る"
        }
        20 -> { settle(LinkFlow.lost(connector.ui, SystemClock.uptimeMillis())); "切れる" }
        21 -> if (connector.ui.link != Link.LOST) "" else {
            settle(LinkFlow.joined(connector.ui, Samples.PC))
            step(r.nextLong(0, 40))
            set { LinkFlow.ready(it, Samples.on(Tab.PANEL).features!!, Tab.PANEL) }
            "つながる"
        }
        22 -> {
            val ids = row.shuffled(r).take(r.nextInt(1, 7)).sorted() + "f1"
            val l = PanelLayout(ids.map { id -> Samples.PANEL.pages.single { it.id == id } })
            set { it.copy(layout = l).toPage(Pages.afterLayout(l, it.pageId, it.trail)) }
            "パネルが $ids に"
        }
        23 -> {
            val ids = dash.shuffled(r).take(r.nextInt(1, 4)).sorted()
            val l = DashLayout(ids.map { id -> Samples.DASH.pages.single { it.id == id } })
            set { it.copy(dashLayout = l, dashPageId = DashPages.afterLayout(l, it.dashPageId)) }
            "ダッシュボードが $ids に"
        }
        else -> listOf(0L, 3L, 8L, 16L, 48L, 100L, 160L, 250L, 400L)[r.nextInt(9)].let { if (it > 0) step(it); "$it ミリ秒" }
    }

    /** 札・タブ・設定を押す(離した時に選ばれ、その後で「離れた」が伝わる)。 */
    private fun tap(r: Random): String {
        val ui = connector.ui
        val (name, go) = when (r.nextInt(7)) {
            0, 1 -> (row + "f1")[r.nextInt(7)].let { id -> "札 $id" to { if (ui.tab == Tab.PANEL && !ui.settingsOpen) connector.openPage(id) } }
            2, 3 -> dash[r.nextInt(3)].let { id -> "札 $id" to { if (ui.tab == Tab.DASHBOARD && !ui.settingsOpen) connector.openDashPage(id) } }
            4 -> "フォルダから戻る" to { if (ui.tab == Tab.PANEL && ui.layout?.let { Pages.folder(it, ui.pageId) } != null) connector.closeFolder() }
            5 -> "設定" to { if (ui.settingsOpen) connector.closeSettings() else connector.openSettings() }
            else -> listOf(Tab.PANEL, Tab.DASHBOARD, Tab.MIXER)[r.nextInt(3)].let { t -> "タブ $t" to { if (!ui.settingsOpen) connector.selectTab(t) } }
        }
        corner()
        go()
        up()
        return name
    }

    /** 今のページの隣へはじく・切り替えが届く、がまだ効くか。効かなければ、その文。 */
    private fun stillWorks(): String? {
        val pages = connector.ui.layout?.let { Pages.row(it) }?.map { it.id }.orEmpty()
        if (connector.ui.settingsOpen || connector.ui.tab != Tab.PANEL || pages.size < 2) return null
        val from = wantAt() ?: return null
        val to = if (from < pages.lastIndex) from + 1 else from - 1
        flick(if (to > from) -60f else 60f)
        step(1_200)
        if (connector.ui.pageId != pages[to] || broken() != null) return "次に $from から $to へはじいても ${here()} ${broken()}"
        if (!connector.ui.autoPage) return null
        arrive(ShowPage(pages[from]))
        step(1_200)
        return if (connector.ui.pageId != pages[from] || broken() != null) "次の切り替えが効かない: ${here()} ${broken()}" else null
    }

    private fun fuzz(from: Int, links: Boolean, vararg paces: Long) {
        start()
        val bad = ArrayList<String>()
        repeat(System.getenv("ORDER_SEEDS")?.toInt() ?: 60) { i ->
            val r = Random(from + i)
            show(Samples.on(if (r.nextBoolean()) Tab.PANEL else Tab.DASHBOARD))
            pace(paces[r.nextInt(paces.size)])
            val log = arrayListOf("1 コマ $frame ミリ秒・${connector.ui.tab}")
            repeat(r.nextInt(4, 18)) { log += act(r, links) }
            if (isDown) up()
            connector.typing(false)
            if (connector.ui.link == Link.LOST) {
                settle(LinkFlow.joined(connector.ui, Samples.PC))
                set { LinkFlow.ready(it, Samples.on(Tab.PANEL).features!!, Tab.PANEL) }
            }
            val n = turns { step(2_400) }
            val asked = log.count { "force=true" in it } // ボタン(ページへ移る)で移った分は、待たせていた物より先に、1 回ずつ見せる
            val why = broken() ?: if (n > 1 + asked) "行ったり来たり $n 回" else stillWorks()
            if (why != null) bad += "種 ${from + i}: $why ← ${log.filter { it.isNotEmpty() }.joinToString(" → ")}"
        }
        assertEquals("", bad.sortedBy { it.length }.take(5).joinToString("\n"))
    }

    @Test
    fun でたらめに触っても_止まれば_いるはずの所にいる() = fuzz(0, links = false, 16)

    @Test
    fun でたらめに触っても_止まれば_いるはずの所にいる_動きの重い端末() = fuzz(100_000, links = false, 33, 50, 80, 100)

    @Test
    fun でたらめに触っても_止まれば_いるはずの所にいる_切れる_並びが替わる() = fuzz(200_000, links = true, 16, 16, 50, 100)

    /** 端末の設定(開発者向けオプション)で、動きを切っている。 */
    @Test
    fun でたらめに触っても_止まれば_いるはずの所にいる_動きを切った端末() {
        Settings.Global.putFloat(RuntimeEnvironment.getApplication().contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 0f)
        fuzz(300_000, links = true, 16, 50)
    }
}
