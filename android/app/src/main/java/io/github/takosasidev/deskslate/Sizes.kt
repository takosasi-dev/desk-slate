// 画面の寸法の決まり(dp の数で計算する純粋な部分): 字を幅に合わせる見積もり、パネルの鍵の中身、ミキサーの列の幅、タイルの大きな数字。
// どの升の大きさでも中身がはみ出さない値を返す(SizesTest が、選べる行と列の全部で確かめる)。
// Compose を参照しない。
package io.github.takosasidev.deskslate

import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor

/** 測らずに見積もる字の幅。 */
object Fit {
    /** 字の大きさを 1 とした幅: 全角は 1、ほかは 0.6(等幅の 1 字。ふつうの英字には少し余る)。 */
    fun units(text: String): Float = text.sumOf { if (it.code >= 0x2E80 && it.code !in 0xFF61..0xFFDC) 1.0 else 0.6 }.toFloat()

    /** [width] に収まる字の大きさ([max] まで)。字の幅は 1 字ごとに画素へ丸められて広がるので、2% 余らせる。 */
    fun size(units: Float, width: Float, max: Float): Float = if (units <= 0f) max else minOf(max, width * 0.98f / units)
}

/**
 * パネルの鍵 1 つの中身。[icon]・[label]・[value]・[gap] は dp、[lines] は値の無い時のラベルの行の数(値のある時は 1 行)。
 * 低い升で値も出す時は、記号を出さない([iconWithValue] が偽)。[inner] は面の中の幅、[room] は高さ。
 */
data class KeyFit(val inner: Float, val room: Float, val icon: Float, val label: Float, val value: Float, val gap: Float, val lines: Int, val iconWithValue: Boolean) {
    /** [text] の字の大きさ([MIN_LABEL] まで)。1 行に少しだけ入らない時は縮めて 1 行にする(終わりの 1 字だけが次の行に落ちないように)。 */
    fun labelFor(text: String, lines: Int): Float {
        val units = Fit.units(text)
        val one = Fit.size(units, inner, label)
        if (lines == 1 || one >= maxOf(MIN_LABEL, label * 0.75f)) return maxOf(MIN_LABEL, one)
        return maxOf(MIN_LABEL, Fit.size(units + 1, inner * lines, label)) // 折り返しで 1 字ぶん余る
    }

    /** ラベルも値も無い鍵の、記号の大きさ。絵(幅 [px] 画素)は面いっぱいの近くまで、ただし粗く見えないよう 1 画素 0.8 dp まで。 */
    fun alone(px: Int? = null): Float {
        val side = minOf(inner, room)
        return if (px == null) minOf(side * 0.6f, 120f) else maxOf(icon, minOf(side * 0.94f, px * 0.8f))
    }

    /** 押した結果の文(改行で行を分けてよい)。残りの高さに灯を置き、低い升では灯を小さくし、入らなければ出さない(枠の色と文は残る)。 */
    fun result(text: String): ResultFit {
        val parts = text.lines()
        val size = copy(label = 15f).labelFor(parts.maxBy(Fit::units), 2)
        val lines = parts.sumOf { ceil(Fit.units(it) * size / inner).toInt() }
        val lamp = minOf(20f, room - lines * size * LINE - ResultFit.GAP)
        val top = if (lamp >= 10f) lamp + ResultFit.GAP else 0f
        return ResultFit(size, maxOf(lines, ((room - top) / (size * LINE)).toInt()), if (top > 0f) lamp else 0f)
    }

    companion object {
        const val MIN_LABEL = 11f
        /** 字の大きさに対する行の高さ。 */
        const val LINE = 1.3f
        /** 鍵の厚みと、面の上下の余白。左右の余白。 */
        const val FRAME = 16f
        const val PAD = 8f

        fun of(w: Float, h: Float): KeyFit {
            val s = minOf(w / 150f, h / 140f).coerceIn(0.6f, 1.25f)
            val icon = 44f * s
            val label = maxOf(12f, 17f * s)
            val value = maxOf(11f, 14f * s)
            val gap = 7f * s
            val rest = h - FRAME - icon - gap
            return KeyFit(
                w - 2 * PAD, h - FRAME, icon, label, value, gap,
                lines = (rest / (label * LINE)).toInt().coerceIn(1, 2),
                iconWithValue = (label + value) * LINE + gap <= rest,
            )
        }
    }
}

/** 押した結果の文の字の大きさ、出してよい行の数、上の灯の大きさ(0 なら出さない)。 */
data class ResultFit(val text: Float, val lines: Int, val lamp: Float) {
    companion object {
        const val GAP = 5f
    }
}

/** 横に並べた切り替えの札(Segments)。幅に全部入るよう、まず左右の余白を詰め、それでも入らなければ字を縮める(最後の札が消えないように)。 */
object SegmentFit {
    /** 札の記号と、字との間。枠の内側と、札の間。 */
    const val ICON = 28f
    const val FRAME = 2f
    private const val PAD = 18f
    private const val MIN_PAD = 6f

    /** 札の左右の余白と、字の大きさ([max] まで)。[icons] は記号のある札の数。 */
    fun of(width: Float, labels: List<String>, icons: Int, max: Float): Pair<Float, Float> {
        val units = labels.map(Fit::units).sum()
        val room = width - FRAME * (labels.size + 1) - ICON * icons
        val pad = ((room - units * max / 0.98f) / (2 * labels.size)).coerceIn(MIN_PAD, PAD)
        return pad to Fit.size(units, room - 2 * pad * labels.size, max)
    }
}

/** ミキサーの列の幅。 */
object Strips {
    const val GAP = 12f
    const val MIN = 92f
    const val MAX = 176f
    /** 横に流す時の幅の上限。 */
    private const val FLOW_MAX = 132

    /**
     * [avail] を、左右に固定の列 [fixed] 本とアプリの列 [rows] 本で分ける幅。全部が [MIN] 以上で入れば幅いっぱい([MAX] まで)、
     * 入らなければ、流す所の右端に列が半分だけ見える幅(続きがあると分かるように)。
     */
    fun width(avail: Float, fixed: Int, rows: Int): Float {
        val n = fixed + rows
        val even = (avail - GAP * (n - 1)) / n
        if (even >= MIN) return minOf(MAX, even)
        return (MIN.toInt()..FLOW_MAX).minByOrNull { w ->
            val seen = (avail - fixed * (w + GAP)) / (w + GAP)
            abs(seen - seen.toInt() - 0.5f)
        }!!.toFloat()
    }
}

/** ダッシュボードのタイル。 */
object TileFit {
    /** 中身の周りの余白と、見出しの行の高さ。 */
    const val PAD_H = 14f
    const val PAD_V = 12f
    const val TITLE = 24f
    const val LINE = 1.15f
    private const val MAX = 132f

    /** 大きな数字の大きさ。[w]・[h] はタイルの外の広さ、[units] は字の幅の見積もり(単位の分も含める)。残りの高さは折れ線か棒と文が使う。 */
    fun big(w: Float, h: Float, units: Float): Float = Fit.size(units, w - 2 * PAD_H, minOf((h - 2 * PAD_V - TITLE) * 0.5f, MAX))

    /** 値の代わりの文の字の大きさ。1 行に少しだけ入らない時は縮めて 1 行にする(終わりの 1 字だけが次の行に落ちないように)。 */
    fun instead(w: Float, text: String): Float = Fit.size(Fit.units(text), w - 2 * PAD_H, 17f).let { if (it >= 13.5f) it else 17f }

    /** 値の無い文だけの時の字の大きさと行の数: 1 行で読める大きさなら 1 行、長い文は折り返して、入る中でいちばん大きく。 */
    fun words(w: Float, h: Float, text: String): Pair<Float, Int> {
        val inner = w - 2 * PAD_H
        val room = h - 2 * PAD_V - TITLE - WORDS_TOP
        val units = Fit.units(text)
        val one = Fit.size(units, inner, 34f)
        if (one >= 22f) return one to 1
        var size = 26f
        while (size > 15f && ceil(units / floor(inner / size)) * size * WORDS_LINE > room) size -= 1f // 1 行に入るのは、全角で割り切れる字数まで
        return size to (room / (size * WORDS_LINE)).toInt()
    }

    /** 文だけの時の、見出しとの間と行の高さ。 */
    const val WORDS_TOP = 8f
    const val WORDS_LINE = 1.35f

    /** 再生中の曲の絵の一辺。狭いタイルでは 0(文だけ)。残りの幅に題が入るよう、幅の 4 割まで。 */
    fun art(w: Float, h: Float): Float = if (w < 300f) 0f else minOf(h - 2 * PAD_V - TITLE - 8f, w * 0.4f, 220f)
}
