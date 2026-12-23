// 目玉の 4 機能の決まり(時刻は引数でもらう純粋な部分): 状態で点くボタンの見た目(ButtonLive の states と On*)、ボタンの絵の覚え方(128 枚まで)、
// 再生中の曲の位置の進め方、端末で打った文を送る前の確かめと結果の文。
// Compose と android.* を参照しない(JVM の単体テストで確かめる)。
package io.github.takosasidev.deskslate

import java.util.Locale

/** 状態(ButtonLive の states)。点いているボタンの ID だけ持つ。セッションの間だけ(切れたら捨てる。値と同じ扱い)。 */
object LiveStates {
    /** 届いた分を足し込む(PC は変わった物だけ送る)。偽は消す。並びに無い ID も残す(値の [Live.merge] と同じ)。 */
    fun merge(current: Set<String>, incoming: Map<String, Boolean>): Set<String> {
        if (incoming.isEmpty()) return current
        val out = LinkedHashSet(current)
        for ((id, on) in incoming) if (on) out += id else out -= id
        return out
    }
}

/** ボタンに出す見た目(ラベル・色の名前・記号の名前・絵の印)と、点いているか。[art] があれば記号の代わりに絵を出す。 */
data class ButtonFace(val label: String, val color: String, val icon: String?, val lit: Boolean, val art: String? = null)

/** 点いているボタンは On* があればそれに差し替える(無い項目は普段のまま。普段が絵でも、点いている間の記号があれば記号。枠を点けるのは描く側)。 */
fun buttonFace(b: PanelButton, lit: Boolean): ButtonFace =
    if (lit) ButtonFace(b.onLabel ?: b.label, b.onColor ?: b.color, b.onIcon ?: b.icon, true, b.onArt ?: b.art.takeIf { b.onIcon == null }) else ButtonFace(b.label, b.color, b.icon, false, b.art)

/** ボタンの絵とジャケットの絵の覚え方と上限。 */
object ArtMemo {
    /** 覚える絵の数(ボタンとミキサーの行。セッションの間だけ)。 */
    const val MAX = 128
    /** 1 枚の上限(PC の上限と同じ)。超えた物は使わない。 */
    const val MAX_BYTES = 64 * 1024
    /** 一辺の上限。超えた物は使わない。 */
    const val MAX_SIDE = 256

    /** 印 → 絵を足す。同じ印は置き換えて新しい物の扱いにし、[max] を超えたら古い物から捨てる。 */
    fun <T> put(current: Map<String, T>, mark: String, value: T, max: Int = MAX): Map<String, T> {
        val out = LinkedHashMap(current)
        out.remove(mark)
        out[mark] = value
        while (out.size > max) out.remove(out.keys.first())
        return out
    }

    /** 使ってよい大きさか([bytes] は絵のバイト数、[w]・[h] は画素)。 */
    fun usable(bytes: Int, w: Int, h: Int): Boolean = bytes in 1..MAX_BYTES && w in 1..MAX_SIDE && h in 1..MAX_SIDE
}

/** 再生中の曲。 */
object NowPlayingClock {
    /**
     * 今の位置(ms)。[receivedAt] は NowPlaying を受けた時刻、[now] は今(どちらも端末の単調な時計)。再生中だけ時計で進め、
     * 0 と長さ(分かれば)の間に収める。位置が届いていなければ null。
     */
    fun position(np: NowPlaying, receivedAt: Long, now: Long): Long? {
        val p = np.positionMs ?: return null
        val moved = if (np.playing) maxOf(0L, now - receivedAt) else 0L
        val pos = maxOf(0L, p + moved)
        val d = np.durationMs?.takeIf { it > 0 } ?: return pos
        return minOf(pos, d)
    }

    /** 進みの棒の割合(0〜1)。位置か長さが分からなければ null(棒を出さない)。 */
    fun fraction(pos: Long?, duration: Long?): Float? =
        if (pos == null || duration == null || duration <= 0) null else (pos.toDouble() / duration).coerceIn(0.0, 1.0).toFloat()

    /** 「3:07」「1:02:03」。 */
    fun clock(ms: Long): String {
        val s = maxOf(0L, ms) / 1000
        val h = s / 3600
        return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, s / 60 % 60, s % 60) else String.format(Locale.ROOT, "%d:%02d", s / 60, s % 60)
    }

    /** 出せる曲(題が空 = 再生の情報が無い時は null)。 */
    fun song(np: NowPlaying?): NowPlaying? = np?.takeIf { it.title.isNotEmpty() }
}

/** 端末で打った文の、送る前の確かめ(PC の上限と同じ。文字の数は UTF-16 の数で数える: PC の string.Length と同じ)。 */
object TextRules {
    const val MAX_TYPE = 1000
    const val MAX_CLIPBOARD = 4096
    /** 改行とタブを合わせた上限(Enter を許している時)。 */
    const val MAX_BREAKS = 20

    const val EMPTY = "empty"
    const val TOO_LONG = "too_long"
    /** 改行かタブがあるが、PC が Enter を許していない(PC は全体を断る)。 */
    const val NEEDS_ENTER = "needs_enter"
    const val TOO_MANY_BREAKS = "too_many_breaks"

    /** 送れない理由(送れるなら null)。[typeEnter] は Features.typeEnter。 */
    fun problem(text: String, mode: String, typeEnter: Boolean): String? {
        if (text.isEmpty()) return EMPTY
        if (mode == TextSend.CLIPBOARD) return if (text.length > MAX_CLIPBOARD) TOO_LONG else null
        if (text.length > MAX_TYPE) return TOO_LONG
        val breaks = text.count { it == '\n' || it == '\t' }
        return when {
            breaks > 0 && !typeEnter -> NEEDS_ENTER
            breaks > MAX_BREAKS -> TOO_MANY_BREAKS
            else -> null
        }
    }
}

/** 送った文・求めたクリップボードの状態(ScanState の SENDING・OK・FAILED を使う)。 */
data class TextSendState(val sendId: Long, val mode: String, val state: ScanState, val reason: String? = null)

/** PC のクリップボードを求めた結果。[text] は届いた文(4096 文字で切る)。 */
data class ClipState(val requestId: Long, val state: ScanState, val text: String? = null, val reason: String? = null) {
    companion object {
        fun of(c: ClipboardText): ClipState = ClipState(
            c.requestId, if (c.ok) ScanState.OK else ScanState.FAILED, c.text?.take(TextRules.MAX_CLIPBOARD), if (c.ok) null else c.reason,
        )
    }
}

/** 送った文・クリップボードの結果の文。 */
fun textStatusText(mode: String?, state: ScanState, reason: String?): UiText = when (state) {
    ScanState.SENDING -> UiText(R.string.text_sending)
    ScanState.OK -> UiText(if (mode == TextSend.CLIPBOARD) R.string.text_done_clipboard else R.string.text_done_type)
    else -> when (reason) {
        "panic" -> UiText(R.string.result_stopped)
        "disabled" -> UiText(R.string.result_disabled)
        "blocked_app" -> UiText(R.string.result_blocked_app)
        "busy" -> UiText(R.string.text_busy)
        "too_long" -> UiText(R.string.scan_state_too_long)
        // TextSend では空の文と知らない mode も not_typable、改行とタブの 21 個以上は too_long(protocol.md)
        "not_typable" -> UiText(R.string.text_not_typable)
        "write_failed" -> UiText(R.string.text_write_failed)
        "not_found" -> UiText(R.string.text_clip_none)
        ScanLog.SEND_FAILED -> UiText(R.string.scan_photo_send_failed)
        else -> UiText(R.string.result_failed)
    }
}
