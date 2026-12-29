// ミキサー・パッド・読み取りの決まり(時刻と座標は引数でもらう純粋な部分): フェーダーの間引き(50 ms に 1 回、離したら最後の値)と
// 動かしている行の手元の値、パッドの指の動きの判定(FR-26 の時間と距離)、テンキーの並び(FR-27)、読み取りの履歴(直近 20 件)。
// Compose を参照しない(JVM の単体テストで確かめる)。Connector がメインスレッドだけで触る。
package io.github.takosasidev.deskslate

import kotlin.math.ceil
import kotlin.math.hypot
import kotlin.math.log10
import kotlinx.coroutines.channels.Channel

/**
 * 1 本のフェーダーの送りの間引き(FR-14)。動かしている間は [intervalMs] に 1 回まで送り、間に来た値は [flushAt] に送る。
 * 指を離したら最後の値を必ず送る。離した後 [graceMs] の間は、PC から来た古い値で戻らないよう手元の値を見せ続ける。
 */
class FaderThrottle(private val intervalMs: Long = INTERVAL_MS, private val graceMs: Long = GRACE_MS) {
    private var lastSentAt: Long? = null
    private var pending: Int? = null
    private var holdUntil = 0L

    /** 手元で見せている値(動かしたことが無ければ null)。 */
    var value: Int? = null
        private set

    /** 指が触れて動かしている。 */
    var dragging = false
        private set

    /** 指が動いた: 今送る値を返す(間引きの間なら null で、[flushAt] に送る)。 */
    fun move(v: Int, now: Long): Int? {
        dragging = true
        value = v
        val last = lastSentAt
        return if (last == null || now - last >= intervalMs) {
            lastSentAt = now
            pending = null
            v
        } else {
            pending = v
            null
        }
    }

    /** 間引いた値を送る時刻(無ければ null)。 */
    fun flushAt(): Long? = if (pending != null) (lastSentAt ?: 0L) + intervalMs else null

    /** 時が進んだ: 間引いた値を送る時なら返す。 */
    fun flush(now: Long): Int? {
        val v = pending ?: return null
        if (now - (lastSentAt ?: 0L) < intervalMs) return null
        pending = null
        lastSentAt = now
        return v
    }

    /** 指を離した: 最後の値を返す(動かしていなければ null)。 */
    fun release(now: Long): Int? {
        if (!dragging) return null
        dragging = false
        pending = null
        lastSentAt = now
        holdUntil = now + graceMs
        return value
    }

    /** 手元の値を見せる間(動かしている間と、離してから [graceMs])。 */
    fun holding(now: Long): Boolean = value != null && (dragging || now < holdUntil)

    /** 手元の値を見せ終える時刻(動かしている間・見せていない間は null)。 */
    fun holdEndsAt(): Long? = if (!dragging && value != null) holdUntil else null

    companion object {
        const val INTERVAL_MS = 50L
        /** PC の mixerPollMs(既定 500、上限 2000)の 1 回分より長く。 */
        const val GRACE_MS = 1_000L
    }
}

/** 何本かのつまみの間引き(ミキサーのフェーダーと、パネルの音量のつまみ)。覚えるのは、動かしている物と、離してから [graceMs] の間の物だけ。 */
class FaderBoard(private val graceMs: Long = FaderThrottle.GRACE_MS) {
    private val all = HashMap<String, FaderThrottle>()

    /** 指が触れて動かしている物がある。 */
    val touched: Boolean get() = all.values.any { it.dragging }

    fun move(key: String, v: Int, now: Long): Int? = all.getOrPut(key) { FaderThrottle(graceMs = graceMs) }.move(v, now)

    fun release(key: String, now: Long): Int? = all[key]?.release(now)

    /** 時が進んだ: 今送る物(key → 値)。 */
    fun flush(now: Long): Map<String, Int> = all.mapNotNull { (k, f) -> f.flush(now)?.let { k to it } }.toMap()

    /** PC の値の代わりに見せる物(key → 値)。役目を終えた物はここで忘れる。 */
    fun held(now: Long): Map<String, Int> {
        all.values.removeAll { !it.holding(now) && it.flushAt() == null }
        return all.filterValues { it.holding(now) }.mapNotNull { (k, f) -> f.value?.let { k to it } }.toMap()
    }

    /** 次に [flush] と [held] を呼ぶ時刻(無ければ null)。 */
    fun nextDue(): Long? = all.values.mapNotNull { f -> listOfNotNull(f.flushAt(), f.holdEndsAt()).minOrNull() }.minOrNull()

    /** 1 本だけ忘れる(もう手元の値ではなくなった)。 */
    fun forget(key: String) {
        all.remove(key)
    }

    fun clear() = all.clear()
}

object MixerView {
    /** PC の値に、手元で動かしている行の音量を重ねる(ミュート・名前・active は PC の値のまま)。 */
    fun merge(pc: MixerState, held: Map<String, Int>): MixerState = pc.copy(
        master = held[MixerState.MASTER]?.let { pc.master.copy(volume = it) } ?: pc.master,
        rows = pc.rows.map { r -> held[r.key]?.let { r.copy(volume = it) } ?: r },
    )

    /** 指が触れている間の並び: 見せている順([shown])のまま値だけ新しくし、増えた行は後ろへ(指の下で列が入れ替わらないように)。 */
    fun keepOrder(shown: List<MixerRow>, next: List<MixerRow>): List<MixerRow> {
        val at = shown.withIndex().associate { (i, r) -> r.key to i }
        return next.sortedBy { at[it.key] ?: Int.MAX_VALUE }
    }

    /** 送った値を先に書く(次の MixerState まで元の位置に戻らないように)。 */
    fun withVolume(pc: MixerState, key: String, volume: Int): MixerState =
        if (key == MixerState.MASTER) pc.copy(master = pc.master.copy(volume = volume)) else pc.copy(rows = pc.rows.map { if (it.key == key) it.copy(volume = volume) else it })

    fun withMuted(pc: MixerState, key: String, muted: Boolean): MixerState = when (key) {
        MixerState.MASTER -> pc.copy(master = pc.master.copy(muted = muted))
        MixerState.MIC -> if (pc.micMuted == null) pc else pc.copy(micMuted = muted)
        else -> pc.copy(rows = pc.rows.map { if (it.key == key) it.copy(muted = muted) else it })
    }

    /** 今のミュート(行・マイクが無ければ null)。 */
    fun muted(pc: MixerState, key: String): Boolean? = when (key) {
        MixerState.MASTER -> pc.master.muted
        MixerState.MIC -> pc.micMuted
        else -> pc.rows.firstOrNull { it.key == key }?.muted
    }
}

/** 音の高さの目盛り: ピーク(音量を掛ける前)× 音量を dB に直す。 */
object Meter {
    /** 見せる幅(dB)。これより小さい音は底。 */
    const val RANGE_DB = 48f
    /** 1 ms に下がる量(いっぱいの高さを 1 として。約 0.8 秒で底まで)。 */
    const val FALL_PER_MS = 0.0012f
    /** 1 回に進める時間の上限(描き手が止まっていた後に、一気に落とさない)。 */
    const val MAX_STEP_MS = 100L

    /** 0〜1 の高さ。[peak] は 0〜255、[volume] は 0〜100。 */
    fun height(peak: Int, volume: Int): Float {
        val v = peak.coerceIn(0, 255) / 255f * volume.coerceIn(0, 100) / 100f
        return if (v <= 0f) 0f else (1f + 20f * log10(v) / RANGE_DB).coerceIn(0f, 1f)
    }

    /** 柱の段の数(1 段 2 dB)と、点ける数(音があれば 1 段は点く)。 */
    const val SEGMENTS = 24

    fun lit(height: Float): Int = ceil(height * SEGMENTS).toInt().coerceIn(0, SEGMENTS)
}

/**
 * 見せている音の高さ(行の key か "master" → 0〜1)。上がる時はすぐ、下がる時は [Meter.FALL_PER_MS] の速さ。
 * 毎秒 10 回ほど変わるので UiState に入れない: 届いたら [push]、描く側が 1 コマごとに [advance] して描く段で [shown] を読む。
 */
class MeterBoard {
    private val target = HashMap<String, Float>()
    private val now = HashMap<String, Float>()
    private var at = 0L
    private val pushed = Channel<Unit>(Channel.CONFLATED)

    /** 動いている高さが無い(次に届くまで描き直さなくてよい)。 */
    val still: Boolean get() = target.all { (k, v) -> now[k] == v } && now.keys.all { it in target }

    fun shown(key: String): Float = now[key] ?: 0f

    /** 届いた高さ([pc] は最後に届いた MixerState。行の数が違えば捨てる)。消音の行は 0。 */
    fun push(l: MixerLevels, pc: MixerState) {
        if (l.rows.size != pc.rows.size) return
        target.clear()
        target[MixerState.MASTER] = if (pc.master.muted) 0f else Meter.height(l.whole, pc.master.volume)
        pc.rows.forEachIndexed { i, r -> target[r.key] = if (r.muted) 0f else Meter.height(l.rows[i], r.volume) }
        now.keys.retainAll(target.keys)
        pushed.trySend(Unit)
    }

    /** [t] ms まで進める。 */
    fun advance(t: Long) {
        val fall = (t - at).coerceIn(0, Meter.MAX_STEP_MS) * Meter.FALL_PER_MS
        at = t
        for ((k, v) in target) now[k] = maxOf(v, shown(k) - fall)
    }

    /** 次に届くまで待つ。 */
    suspend fun next() = pushed.receive()

    fun clear() {
        target.clear()
        now.clear()
        pushed.trySend(Unit)
    }
}

/** 出力先の切り替え(0x66)と、プリセットの選択(0x62)・元に戻す(0x63)・保存(0x64)まわりの決まり。 */
object MixerPresets {
    /** 返事待ちの印(presetPending)のうち、選んだプリセットの id でない物。 */
    const val UNDO = "#undo"
    const val SAVE = "#save"
    const val OUTPUT = "#output"

    /** 名前の上限(PC と同じ 20 文字。UTF-16 の数)。 */
    const val MAX_NAME = 20

    /** 断りの理由のうち、端末で言い分ける物(元に戻す・保存の not_found)。 */
    const val UNDO_GONE = "undo_gone"
    const val SAVE_NO_DEVICE = "save_no_device"

    /** 元に戻す・保存の Reject の理由を、文を選ぶための理由にする(not_found の意味がそれぞれ違う)。 */
    fun refusalOf(forType: Int, reason: String): String = when {
        reason != "not_found" -> reason
        forType == DsType.MIXER_UNDO -> UNDO_GONE
        forType == DsType.MIXER_PRESET_SAVE -> SAVE_NO_DEVICE
        else -> reason
    }

    /** 送る名前: 前後の空白と制御文字を除き、20 文字で切る(サロゲートの片方で切らない)。空なら null(送らない)。 */
    fun cleanName(name: String): String? {
        val t = name.filterNot { it.isISOControl() }.trim()
        if (t.isEmpty()) return null
        if (t.length <= MAX_NAME) return t
        val n = if (Character.isHighSurrogate(t[MAX_NAME - 1])) MAX_NAME - 1 else MAX_NAME
        return t.substring(0, n).trim().ifEmpty { null }
    }

    /** Reject の理由の文。not_found は知らない id と、プリセットの再生デバイスが挿さっていない時の両方。 */
    fun refusalText(reason: String): UiText = when (reason) {
        "not_found" -> UiText(R.string.mixer_preset_not_found)
        "write_failed" -> UiText(R.string.mixer_preset_write_failed)
        "full" -> UiText(R.string.mixer_preset_full, MAX_PRESETS)
        UNDO_GONE -> UiText(R.string.mixer_undo_gone)
        SAVE_NO_DEVICE -> UiText(R.string.mixer_save_no_device)
        "panic" -> UiText(R.string.result_stopped)
        "disabled" -> UiText(R.string.result_disabled)
        else -> UiText(R.string.result_failed)
    }

    /** PC が持てるプリセットの数(PC の MixerPresetLimits.MaxPresets と同じ)。 */
    const val MAX_PRESETS = 8

    /**
     * 選んだ後の「切り替え中」をやめる時か: 前と違う MixerState が来た(PC は変わらない時も周期で送るので、同じ中身は数えない。
     * 何も変わらないプリセットは時間切れか Reject まで出し続ける)。
     */
    fun applied(before: MixerState?, after: MixerState): Boolean = before != null && before != after
}

/** パッドの面から送る物。 */
sealed interface PadOut {
    data class Move(val dx: Int, val dy: Int) : PadOut
    data class Scroll(val dx: Int, val dy: Int) : PadOut
    data class Click(val button: Int) : PadOut
}

/** 1 つの指の今の位置([down] が偽なら、この知らせで離れた)。座標は端末の画素。 */
data class PadPointer(val id: Long, val x: Float, val y: Float, val down: Boolean)

/**
 * なぞる面の指の判定(FR-26)。1 本の指の移動 = 移動、2 本の指の移動 = スクロール(一度スクロールになったら、指が全部離れるまでスクロール)、
 * 動きが [slopPx] 以内で [tapMs] 以内に全部離れたら、指の数の最大が 1 なら左クリック、2 以上なら右クリック。
 * 小数の余りは次に持ち越す(ゆっくりの動きを捨てない)。動き始めるまでの分も、動き出した時にまとめて送る。
 */
class PadGesture(private val slopPx: Float, private val tapMs: Long = TAP_MS) {
    private val start = HashMap<Long, Pair<Float, Float>>()
    private val last = HashMap<Long, Pair<Float, Float>>()
    private var t0 = 0L
    private var maxFingers = 0
    private var moved = false
    private var scrolling = false
    private var restX = 0f
    private var restY = 0f

    /** ポインタの知らせ 1 回分(Compose の PointerEvent の changes)。 */
    fun event(t: Long, pointers: List<PadPointer>): List<PadOut> {
        val down = pointers.filter { it.down }
        if (last.isEmpty()) {
            if (down.isEmpty()) return emptyList()
            t0 = t
            maxFingers = 0
            moved = false
            scrolling = false
            restX = 0f
            restY = 0f
            start.clear()
        }
        val out = ArrayList<PadOut>(1)
        var sx = 0f
        var sy = 0f
        var n = 0
        for (p in down) {
            last[p.id]?.let { (lx, ly) ->
                sx += p.x - lx
                sy += p.y - ly
                n++
            }
            val (x0, y0) = start.getOrPut(p.id) { p.x to p.y }
            if (hypot(p.x - x0, p.y - y0) > slopPx) moved = true
        }
        maxFingers = maxOf(maxFingers, down.size)
        if (n > 0) {
            restX += sx / n
            restY += sy / n
            if (moved) {
                if (down.size >= 2) scrolling = true
                val dx = restX.toInt()
                val dy = restY.toInt()
                if (dx != 0 || dy != 0) {
                    restX -= dx
                    restY -= dy
                    out += if (scrolling) PadOut.Scroll(dx, dy) else PadOut.Move(dx, dy)
                }
            }
        }
        last.clear()
        down.forEach { last[it.id] = it.x to it.y }
        if (down.isEmpty()) {
            // 全部離れた
            if (!moved && t - t0 <= tapMs) out += PadOut.Click(if (maxFingers >= 2) PadInput.RIGHT else PadInput.LEFT)
            start.clear()
        }
        return out
    }

    companion object {
        /** 短いタップの時間(FR-26)。動きの上限は 10 dp(画素への直しは呼ぶ側)。 */
        const val TAP_MS = 200L
        const val SLOP_DP = 10f
    }
}

/** テンキーの 17 個(画面設計書 §4.6 の並び)。名前は PC の KeyTable の名前(§9.4)。 */
object Numpad {
    val ROWS: List<List<String>> = listOf(
        listOf("Num7", "Num8", "Num9", "NumDivide"),
        listOf("Num4", "Num5", "Num6", "NumMultiply"),
        listOf("Num1", "Num2", "Num3", "NumSubtract"),
        listOf("Num0", "NumDecimal", "NumEnter", "NumAdd"),
        listOf("Backspace"),
    )

    /** 鍵に書く字(Enter と Backspace は画面の文言で書く)。 */
    fun label(name: String): String = when (name) {
        "NumDivide" -> "/"
        "NumMultiply" -> "*"
        "NumSubtract" -> "-"
        "NumAdd" -> "+"
        "NumDecimal" -> "."
        else -> name.removePrefix("Num")
    }
}

/** 読み取りの履歴(端末のメモリの中。新しい順に直近 20 件。FR-23)。 */
object ScanLog {
    const val MAX = 20

    /** 届かないまま切れた・送れなかった(画面の文は「送信に失敗しました」の扱い)。 */
    const val SEND_FAILED = "send_failed"

    fun add(list: List<ScanHistoryItem>, item: ScanHistoryItem): List<ScanHistoryItem> = (listOf(item) + list).take(MAX)

    /** ScanResult が届いた: 送っている途中の行に結果を書く。 */
    fun result(list: List<ScanHistoryItem>, r: ScanResult): List<ScanHistoryItem> = list.map {
        if (it.scanId == r.scanId && it.state == ScanState.SENDING) {
            it.copy(state = if (r.ok) ScanState.OK else ScanState.FAILED, reason = if (r.ok) null else r.reason)
        } else {
            it
        }
    }

    /** 1 行を送れなかったにする。 */
    fun failed(list: List<ScanHistoryItem>, scanId: Long): List<ScanHistoryItem> =
        list.map { if (it.scanId == scanId && it.state == ScanState.SENDING) it.copy(state = ScanState.FAILED, reason = SEND_FAILED) else it }

    /** 切れた: 結果が届いていない行を「送れなかった」にする(届いたかが分からないので、未送信とは分ける)。 */
    fun dropped(list: List<ScanHistoryItem>): List<ScanHistoryItem> =
        list.map { if (it.state == ScanState.SENDING) it.copy(state = ScanState.FAILED, reason = SEND_FAILED) else it }
}
