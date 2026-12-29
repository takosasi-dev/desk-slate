// 切れてからまた使えるまでの決まり(時刻は引数でもらう純粋な部分): 切れても今の画面を見るだけで残し(LOST)、同じ PC とつながったら続きから、
// 別の PC なら捨てる。操作できるのは機能の一覧が届いてから(ON)。つなぎ直しはあきらめず、間合いだけを延ばす。
// 待ち時間の時計や送りは Connector が持つ(ここは UiState を作り直すだけ)。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.PcEntry

/** つながりの段階。OFF = 見せる物が無い(ホーム)、LOST = 切れた(前の画面を見るだけで残し、つなぎ直す)、ON = 操作できる。 */
enum class Link { OFF, LOST, ON }

object LinkFlow {
    private const val FAST_MS = 2_000L
    private const val SLOW_MS = 10_000L
    /** これを過ぎたら間合いを延ばす(PC が一晩眠っていても、起きれば触らずに戻る)。 */
    const val SLOW_AFTER_MS = 5 * 60_000L

    /** PC を待っているところか: 切れた画面を残してつなぎ直している、またはホームで登録済みの PC を探している。 */
    fun waiting(st: UiState): Boolean = st.link == Link.LOST || (st.screen == Screen.HOME && st.busy && st.pcs.isNotEmpty())

    /** つなぎ直しの次の 1 巡までの待ち。[waitedMs] は切れてから(探し始めてから)の時間。 */
    fun retryDelay(waitedMs: Long): Long = if (waitedMs < SLOW_AFTER_MS) FAST_MS else SLOW_MS

    /** 切れた([now] は端末の単調な時計)。使えていた画面は残し、まだ使えていなかったなら何も残さずホームで待つ。 */
    fun lost(st: UiState, now: Long): UiState = when (st.link) {
        Link.ON -> settled(st.cut(), now).copy(link = Link.LOST, lostAt = now, busy = true, message = null)
        Link.LOST -> settled(st, now).copy(busy = true)
        Link.OFF -> cleared(st).copy(busy = true)
    }

    /**
     * 合図(HelloAck)が通った。操作はまだ(機能の一覧を待つ)。同じ PC なら画面を残し、PC が変わった分だけ送ってくる値を空に戻す。
     * 別の PC なら前の PC の物をすべて捨てる。
     */
    fun joined(st: UiState, pc: PcEntry): UiState =
        if (st.link == Link.LOST && st.shownPc?.pcInstanceId == pc.pcInstanceId) {
            st.copy(
                shownPc = pc, live = emptyMap(), lit = emptySet(), levels = emptyMap(), dashMark = false,
                nowPlaying = null, nowPlayingAt = 0, nowPlayingArt = null,
            )
        } else {
            cleared(st).copy(shownPc = pc, busy = true)
        }

    /** 機能の一覧が届いた(つないだ直後と、PC の設定が変わった時): ここから操作できる。出すタブは、出していた物 → [last](覚えている物)の順。 */
    fun ready(st: UiState, f: Features, last: Tab?): UiState = st.copy(
        screen = Screen.TABS, link = Link.ON, busy = false, message = null,
        features = f, panic = f.panic, tab = Tabs.pick(Tabs.visible(f), st.tab ?: last),
        // パネルを切った PC は値を送らなくなり(タイマーが止まったことも届かない)、入れ直すと、今ある値だけを送ってくる
    ).let { if (f.panel) it else it.copy(live = emptyMap(), lit = emptySet(), levels = emptyMap(), ringing = emptyList()) }

    /** PC の物をすべて捨ててホームへ(切断・断られた・別の PC)。読み取りの履歴と、次に開くページ(前面のアプリに合わせて替わる前の物)は端末の物なので残す。 */
    fun cleared(st: UiState): UiState = settled(st.restored(), 0).copy(
        screen = Screen.HOME, link = Link.OFF, lostAt = 0, shownPc = null, features = null, tab = null, panic = false,
        layout = null, trail = emptyList(), pageFrom = null, tabFrom = null, live = emptyMap(), lit = emptySet(), levels = emptyMap(), buttonArt = emptyMap(), mixer = null,
        dashLayout = null, dashData = null, dashAt = 0, dashMark = false, trends = emptyMap(), trendAt = 0, nowPlaying = null, nowPlayingAt = 0, nowPlayingArt = null,
    )

    /** セッションの終わりの片付け: 送っている途中だった物は「送れなかった」にし、押した結果・動かしかけのつまみ・帯・返事待ち・PC のクリップボードの文を消し、曲の時計を止める。 */
    private fun settled(st: UiState, now: Long): UiState = st.copy(
        overlays = emptyMap(), waiting = emptySet(), holding = null, later = emptyList(), dials = emptyMap(), dialing = false, ringing = emptyList(), blockedBanner = false, mediaRefused = null, presetPending = null, presetRefused = null, clip = null,
        scanHistory = ScanLog.dropped(st.scanHistory),
        photo = st.photo?.let { if (it.state == ScanState.SENDING) it.copy(state = ScanState.FAILED, reason = ScanLog.SEND_FAILED) else it },
        textSend = st.textSend?.let { if (it.state == ScanState.SENDING) it.copy(state = ScanState.FAILED, reason = ScanLog.SEND_FAILED) else it },
        nowPlaying = st.nowPlaying?.let { it.copy(playing = false, positionMs = NowPlayingClock.position(it, st.nowPlayingAt, now)) },
        nowPlayingAt = now,
    )
}
