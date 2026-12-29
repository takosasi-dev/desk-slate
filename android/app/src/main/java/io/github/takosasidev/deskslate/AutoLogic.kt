// 前面のアプリに合わせた切り替え(ShowPage・AutoScreen)と知らせ(DashAlert)を受けた後の決まり: 替わる前にいた所を覚え、離れたら戻す。
// 戻すのは、その切り替えで出した画面のままの時だけ(手で動かした画面は奪わない)。触れている間(指でめくったページが止まるまでを含む)と打っている間に届いた物は待たせ、手が離れてから行う。
// UiState を作り直すだけの純粋な部分(時計も通信も持たない)。どの順に起きても決まりを破らない事は AutoOrderTest.kt が総当たりで見る。
package io.github.takosasidev.deskslate

/** パネルのページを替える前にいた所と、替えて出したページ([shown])。 */
data class PageFrom(val pageId: String?, val trail: List<String>, val shown: String)

/** ダッシュボードへ替える前にいた所と、替えて出したダッシュボードのページ([shown])。[now] は、手で動かさなければ今出ているページ(知らせで別のページへ移ることがある)。 */
data class TabFrom(val tab: Tab?, val dashPageId: String?, val shown: String, val now: String = shown)

/** 指が画面のどこかに触れている間か。替えると、触っている物が画面から消えて、押した事が届かない・PC のキーやマウスまで離れる・途中の音量で止まる。 */
internal val UiState.touching: Boolean get() = finger || holding != null || dialing

/** 知らせで画面が替わるか(設定がオフの時と、ダッシュボードのタブが無い時は、印を付けるだけ)。 */
internal val UiState.alertOpens: Boolean get() = autoDash && Tab.DASHBOARD in Tabs.visible(features)

/**
 * PC から届いた。[finger] は画面に触れているか、[typing] はキーボードが出ているか(別の窓なので、打つ指は画面に届かない)。切り替えは、どちらの間も待つ。
 * 知らせは、打っているだけなら待たせない(キーボードを出したまま置いた端末でも見えるように)。待たせていた切り替えを先に済ませて、後から隠されないようにする。
 */
internal fun UiState.arrived(m: AutoMove, finger: Boolean, typing: Boolean): UiState = when {
    finger || (typing && m !is DashAlert) -> copy(finger = true)
    m is DashAlert && alertOpens -> onFinger(false)
    else -> this
}.onAuto(m)

/** 触れた・離れた・キーボードが出た・閉じた。待たせている知らせは、打っているだけなら開く([arrived] と同じ)。待たせる物が無い間は何も替えない(替わると、出ている画面を組み直す)。 */
internal fun UiState.hands(finger: Boolean, typing: Boolean): UiState {
    val on = finger || (typing && later.none { it is DashAlert })
    return if (this.finger == on || (on && later.isEmpty())) this else onFinger(on)
}

/** 切り替えか知らせが届いた。ボタン(ページへ移る)からの物は、触っていても「自動」がオフでも、すぐ移る。 */
fun UiState.onAuto(m: AutoMove): UiState = when {
    m is DashAlert -> onDashAlert(m)
    m is ShowPage && m.force -> onPage(Pages.onShowPage(layout, pageId, m.pageId, autoPage, force = true))
    !autoPage -> this
    touching -> copy(later = later + m)
    else -> auto(m)
}

/** 待ち始めた・手が離れた。 */
internal fun UiState.onFinger(on: Boolean): UiState = if (on) copy(finger = true) else copy(finger = false).turnLater()

/** 手が離れた: 待たせていた切り替えを届いた順に行い、知らせはその後で開く(隠されない)。まだ触れている物があれば、待ち続ける。 */
internal fun UiState.turnLater(): UiState =
    if (touching) this else later.sortedBy { it is DashAlert }.fold(copy(later = emptyList())) { st, m -> st.auto(m) }

/**
 * 手で別の所へ動いた([page]・[dash] は、そのページも手で選んだか)。待たせていた切り替えは済んだ事にする: 手で選んだ所は替えず、覚えと、選んでいない方のページだけを進める
 * (覚えないと、つなぎ直すたびに PC が同じ物を送り直して、選んだ所を奪う)。知らせは待たせたまま(手が離れたら開く)。
 */
internal fun UiState.handed(page: Boolean = false, dash: Boolean = false): UiState =
    later.filter { it !is DashAlert }.fold(copy(later = emptyList())) { st, m ->
        val to = st.auto(m)
        to.copy(
            tab = st.tab, dashMark = st.dashMark,
            pageId = if (page) st.pageId else to.pageId,
            trail = if (page && to.pageId != st.pageId) st.trail else to.trail,
            dashPageId = if (dash) st.dashPageId else to.dashPageId,
        )
    }.copy(later = later.filter { it is DashAlert })

/** 切れた: 待たせていた物のうち、PC が伝え終えたと見ている物(「戻す」と知らせ)だけを、触れていてもここで行う。ほかは忘れる(今の決まりは、つなぎ直した時にまた届く)。 */
internal fun UiState.cut(): UiState = copy(
    finger = false, holding = null, dialing = false,
    later = later.filter { it is DashAlert || (it is AutoScreen && it.restore) }.map { if (it is AutoScreen) AutoScreen(restore = true) else it },
).turnLater().copy(finger = finger)

/** 設定「前面のアプリに合わせて画面を切り替える」。オフにしたら、覚えと待たせていた切り替えも捨てる(知らせは別の設定)。 */
fun UiState.onAutoSetting(on: Boolean): UiState =
    if (on) copy(autoPage = true) else copy(autoPage = false, later = later.filter { it is DashAlert }, pageFrom = null, tabFrom = null)

private fun UiState.auto(m: AutoMove): UiState = when (m) {
    is ShowPage -> showPage(m)
    is AutoScreen -> (if (m.restore) restored() else this).let { if (m.dashPageId == null) it else it.showDash(m.dashPageId, m.back) }
    is DashAlert -> onDashAlert(m)
}

private fun UiState.showPage(m: ShowPage): UiState = when {
    layout?.page(m.pageId) == null -> this
    !m.back -> toPage(m.pageId)
    // つなぎ直すたびに同じ物が届く。その間に手で動かした画面を奪わない(下の showDash も同じ)
    pageFrom?.shown == m.pageId -> this
    else -> toPage(m.pageId).copy(pageFrom = PageFrom(pageId, trail, m.pageId))
}

/** 並びがまだ届いていない間(つないだ直後)も替える(届いた時に無いページなら、先頭になる)。前回のタブ(lastTab)には覚えない。 */
private fun UiState.showDash(id: String, back: Boolean): UiState = when {
    Tab.DASHBOARD !in Tabs.visible(features) || dashLayout?.let { it.page(id) == null } == true -> this
    back && tabFrom?.shown == id -> this
    else -> copy(tab = Tab.DASHBOARD, dashPageId = id, dashMark = false, tabFrom = if (back) TabFrom(tab, dashPageId, id) else tabFrom)
}

/**
 * 覚えた所へ戻す。覚えは、戻しても戻さなくても捨てる。見えていないタブのページも、替えたままなら戻しておく。
 * 替えたページから開いたフォルダはそのままにし、戻り道の中のそのページだけを、前にいた所に取り替える(閉じた時に、離れたアプリのページを出さない)。
 */
internal fun UiState.restored(): UiState {
    var st = copy(pageFrom = null, tabFrom = null)
    if (pageFrom != null && layout != null) {
        val id = Pages.afterLayout(layout, pageFrom.pageId, pageFrom.trail)
        val way = Pages.trail(layout, null, id, pageFrom.trail)
        when (pageFrom.shown) {
            pageId -> st = st.copy(pageId = id, trail = way)
            in trail -> st = st.copy(trail = (way + listOfNotNull(id) + trail.drop(trail.indexOf(pageFrom.shown) + 1)).takeWhile { it != pageId })
        }
    }
    if (tabFrom != null && dashPageId == tabFrom.now) {
        st = st.copy(
            tab = if (tab == Tab.DASHBOARD) tabFrom.tab.takeIf { it in Tabs.visible(features) } ?: tab else tab,
            dashPageId = dashLayout?.page(tabFrom.dashPageId)?.id ?: dashPageId,
        )
    }
    return st
}
