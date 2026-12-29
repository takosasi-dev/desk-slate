// 画面いっぱいの時計(StandbyClock)の決まり: 触られないまま何分で出すか、その間に画面を点けておくか、一緒に出すタイマー。
// UiState を読むだけの純粋な部分(時計も Compose も参照しない)。待つのは DeviceClock.kt の rememberStandby、触った時刻を渡すのは MainActivity。
package io.github.takosasidev.deskslate

/** 時計に出す、動いているタイマー。[left] は残りの文字(PC が送る「2:31」「1:04:32」)。 */
data class RunningTimer(val label: String, val left: String) {
    val seconds: Long get() = left.split(':').fold(0L) { sum, part -> sum * 60 + (part.toLongOrNull() ?: 0) }
}

object Standby {
    /** PC を待ったまま触られずに、時計にするまで。 */
    private const val WAITING_MS = 60_000L

    /** 指が触れている間の「触った時刻」。離れるまで数え始めない(なぞり続けている画面を、時計で覆わない)。 */
    const val FINGER = Long.MAX_VALUE

    /** 一緒に出すタイマーの数。 */
    private const val TIMERS = 3

    /** つながっている間に時計を重ねてよいタブ。置いたまま見る画面(ダッシュボード)と、カメラの画面(読み取り)は覆わない。 */
    private val TABS = setOf(Tab.PANEL, Tab.MIXER, Tab.PAD)

    /** 触られないまま、これだけ経ったら時計にする(ms)。null は時計にしない。つながっている間は、設定で選んだ時だけ。 */
    fun waitMs(ui: UiState): Long? = when {
        LinkFlow.waiting(ui) -> WAITING_MS
        ui.link != Link.ON || ui.clockAfterMin <= 0 || ui.tab !in TABS -> null
        // 見せておく物がある間と、押している・なぞっている途中
        ui.settingsOpen || ui.panic || ui.ringing.isNotEmpty() || ui.touching -> null
        else -> ui.clockAfterMin * 60_000L
    }

    /**
     * 画面を点けたままにするか(FR-22): 置いたまま見るダッシュボードと、時計にする設定の時。PC から値が来ている間だけ(切れたまま一晩点け続けない)。
     * 時計を出せないまま置かれた時(非常停止・キーボードを出したまま([typing]))は、端末に任せる。
     */
    fun staysLit(ui: UiState, typing: Boolean): Boolean =
        ui.link == Link.ON && (ui.tab == Tab.DASHBOARD || (ui.clockAfterMin > 0 && ui.tab in TABS && !ui.panic && !typing))

    /** 動いているタイマー: 先に終わる順に [TIMERS] 本まで。同じボタンが何ページにあっても 1 本。切れた後の値は止まったままなので出さない。 */
    fun timers(ui: UiState): List<RunningTimer> =
        if (ui.link != Link.ON) {
            emptyList()
        } else {
            ui.layout?.pages.orEmpty().flatMap { it.buttons }.distinctBy { it.id }
                // 残りの割合(levels)を持つのは、つまみのほかはタイマーだけ。点いているのは走っている間だけ(途中で止めた物は消えている)
                .filter { !it.dial && it.id in ui.lit && (ui.levels[it.id] ?: 0) > 0 }
                .mapNotNull { b -> ui.live[b.id]?.let { RunningTimer(b.onLabel ?: b.label, it) } }
                .sortedBy { it.seconds }.take(TIMERS)
        }
}
