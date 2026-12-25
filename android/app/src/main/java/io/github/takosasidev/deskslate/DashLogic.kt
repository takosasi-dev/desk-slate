// T3 ダッシュボードの決まり(時刻は引数でもらう純粋な部分): 列の数と升目への詰め方、60 秒ごとのずらしの順(D-19)、DashAlert での
// 切り替えと印(FR-21)、地震の帯とその「閉じる」、5 秒届かない判定、ISO 8601 の読みと経過時間、タイルの種類ごとの見せる値と直近の値(折れ線の元)。
// Compose と android.* を参照しない(JVM の単体テストで確かめる)。java.time は API 26 からなので使わない。
package io.github.takosasidev.deskslate

import java.util.Calendar
import java.util.Locale
import java.util.TimeZone
import kotlin.math.abs
import kotlin.math.roundToInt
import kotlin.math.roundToLong

/** §9.8 の kind と state の名前。 */
object DashKind {
    const val CLOCK = "clock"
    const val CPU = "cpu"
    const val GPU = "gpu"
    const val MEMORY = "memory"
    const val BATTERY = "battery"
    const val DISK = "disk"
    const val NET = "net"
    const val CPU_TEMP = "cpuTemp"
    const val GPU_TEMP = "gpuTemp"
    const val FAN = "fan"
    const val MONITOR = "monitor"
    const val QUAKE_LIST = "quakeList"
    const val QUAKE_BANNER = "quakeBanner"
    /** 再生中の曲(文字だけ。text は「題 — 歌手」)。 */
    const val MEDIA = "media"
    /** 外部タイル(PC に置いたファイルの値)。見せ方は知らない種類と同じ: 値を大きく、文を下に。 */
    const val EXT = "ext"
    /** 天気。中身は DashTileValue.weather。 */
    const val WEATHER = "weather"
}

enum class DashState {
    OK, WARN, BAD, UNKNOWN, UNAVAILABLE;

    companion object {
        /** 知らない state は null(描く側は ok と同じ地味な見た目で、値と文はそのまま出す)。 */
        fun of(s: String?): DashState? = when (s) {
            "ok" -> OK
            "warn" -> WARN
            "bad" -> BAD
            "unknown" -> UNKNOWN
            "unavailable" -> UNAVAILABLE
            else -> null
        }
    }
}

/** タイルの置き場所(升目の数)。 */
data class DashCell(val x: Int, val y: Int, val w: Int, val h: Int)

/**
 * 升目の置き方(2026-12-22): 列の数の決め方と、穴を残さない詰め方。PC の DashPacking.cs と同じ決めで、共通の例は
 * docs/test-vectors/dash-packing.json(変える時は両方と例を一緒に直す)。
 */
object DashGrid {
    /** 升目の間と、1 升の最小の幅・高さ(dp)。 */
    const val GAP_DP = 12
    const val MIN_WIDTH_DP = 200
    const val MIN_HEIGHT_DP = 148

    /** [cells] はタイルの並びの順(帯は null)。 */
    class Placed(val cells: List<DashCell?>, val rows: Int)

    /** 何升使うか(幅 to 高さ)。size が無い・知らない物なら種類で決める(1 行が長い地震の一覧と再生中の曲は横長)。 */
    fun span(kind: String, size: String?): Pair<Int, Int> = when (size) {
        "small" -> 1 to 1
        "wide" -> 2 to 1
        "large" -> 2 to 2
        else -> if (kind == DashKind.QUAKE_LIST || kind == DashKind.MEDIA) 2 to 1 else 1 to 1
    }

    /**
     * 並びの順に、上の行の左から空いている所へ置き、余った空きは左の物を右へ、次に上の物を下へ伸ばして埋める(4 列までなら穴は残らない)。
     * 帯(quakeBanner)は升目に置かない。
     */
    fun place(tiles: List<DashTileDef>, cols: Int): Placed {
        val used = HashSet<Int>()
        fun free(x: Int, y: Int, w: Int, h: Int): Boolean {
            if (x + w > cols) return false
            for (j in y until y + h) for (i in x until x + w) if (j * cols + i in used) return false
            return true
        }
        fun take(x: Int, y: Int, w: Int, h: Int) {
            for (j in y until y + h) for (i in x until x + w) used += j * cols + i
        }
        val cells = tiles.mapTo(ArrayList<DashCell?>()) { t ->
            if (t.kind == DashKind.QUAKE_BANNER) return@mapTo null
            val (sw, h) = span(t.kind, t.size)
            val w = minOf(sw, cols)
            var at = 0
            while (!free(at % cols, at / cols, w, h)) at++
            take(at % cols, at / cols, w, h)
            DashCell(at % cols, at / cols, w, h)
        }
        val rows = cells.maxOfOrNull { c -> if (c == null) 0 else c.y + c.h } ?: 0
        for (k in cells.indices) {
            var c = cells[k] ?: continue
            while (free(c.x + c.w, c.y, 1, c.h)) {
                take(c.x + c.w, c.y, 1, c.h)
                c = c.copy(w = c.w + 1)
            }
            cells[k] = c
        }
        for (k in cells.indices) {
            var c = cells[k] ?: continue
            while (c.y + c.h < rows && free(c.x, c.y + c.h, c.w, 1)) {
                take(c.x, c.y + c.h, c.w, 1)
                c = c.copy(h = c.h + 1)
            }
            cells[k] = c
        }
        return Placed(cells, rows)
    }

    /**
     * 列の数: 1 画面に収まる中で、1 升が 4:3 に近く、伸ばして埋める升の少ない物(1 升余るごとに 300 と数える。同じなら列の多い方)。
     * どう並べても収まらなければ、入るだけの列(縦に流れる)。
     */
    fun columns(tiles: List<DashTileDef>, widthDp: Int, heightDp: Int): Int {
        val most = maxOf(1, (widthDp + GAP_DP) / (MIN_WIDTH_DP + GAP_DP))
        val fit = maxOf(1, (heightDp + GAP_DP) / (MIN_HEIGHT_DP + GAP_DP))
        val spans = tiles.filter { it.kind != DashKind.QUAKE_BANNER }.map { span(it.kind, it.size) }
        var best = most
        var bestScore = Int.MAX_VALUE
        for (cols in 1..most) {
            val rows = place(tiles, cols).rows
            if (rows > fit) continue
            val w = (widthDp - GAP_DP * (cols - 1)) / cols
            val h = (heightDp - GAP_DP * (rows - 1)) / maxOf(1, rows)
            val spare = cols * rows - spans.sumOf { (sw, sh) -> minOf(sw, cols) * sh }
            val score = abs(3 * w - 4 * h) + 300 * spare
            if (score <= bestScore) {
                best = cols
                bestScore = score
            }
        }
        return best
    }
}

/** 焼き付きを避けるずらし(D-19): 60 秒ごとに 2dp、上・下・左・右の順をくり返す。 */
object Drift {
    const val PERIOD_MS = 60_000L
    const val STEP_DP = 2

    /** [n] 回目のずらしの位置(dp)。0 は出した時のまま。 */
    fun offset(n: Long): Pair<Int, Int> = if (n <= 0) 0 to 0 else when ((n - 1) % 4) {
        0L -> 0 to -STEP_DP
        1L -> 0 to STEP_DP
        2L -> -STEP_DP to 0
        else -> STEP_DP to 0
    }
}

/** 知らせを受けた後のタブ・ページ・印。 */
data class AlertOutcome(val tab: Tab?, val pageId: String?, val mark: Boolean)

/** DashAlert(FR-21)。 */
object DashAlerts {
    /**
     * 「知らせでダッシュボードに切り替える」がオン: ダッシュボードのタブへ、そのタイルのあるページ(並びに無ければ今のページのまま)。
     * オフ: 切り替えず、ダッシュボードを見ていない時だけ印を付ける。ダッシュボードのタブが出ていなければ何も変えない。
     * [mark] は今の印(付いていれば付けたまま)。
     */
    fun decide(
        layout: DashLayout?, alert: DashAlert, auto: Boolean, visible: List<Tab>,
        tab: Tab?, pageId: String?, mark: Boolean,
    ): AlertOutcome {
        if (Tab.DASHBOARD !in visible) return AlertOutcome(tab, pageId, mark)
        if (auto) return AlertOutcome(Tab.DASHBOARD, layout?.pageOf(alert.tileId)?.id ?: pageId, false)
        return AlertOutcome(tab, pageId, mark || tab != Tab.DASHBOARD)
    }
}

/** ダッシュボードのページ(パネルの Pages と同じ決め方)。 */
object DashPages {
    fun afterLayout(layout: DashLayout, current: String?): String? = layout.page(current)?.id ?: layout.pages.firstOrNull()?.id
}

/** 緊急地震速報(警報)の帯。[key] は閉じた物を覚える鍵(文が変われば、取消などでまた出す)。 */
data class QuakeBannerView(val tileId: String, val text: String) {
    val key: String get() = "$tileId\n$text"

    companion object {
        /** 並びのどこかにある quakeBanner のうち、state が bad で文のある最初の物。帯はどのページでも上に出す。 */
        fun current(layout: DashLayout?, data: DashData?): QuakeBannerView? {
            val tiles = data?.tiles ?: return null
            for (p in layout?.pages.orEmpty()) for (t in p.tiles) {
                if (t.kind != DashKind.QUAKE_BANNER) continue
                val v = tiles[t.id] ?: continue
                if (v.state == "bad" && !v.text.isNullOrBlank()) return QuakeBannerView(t.id, v.text)
            }
            return null
        }

        fun shown(banner: QuakeBannerView?, dismissed: String?): QuakeBannerView? = banner?.takeIf { it.key != dismissed }
    }
}

/** PC から値が届いていないか(画面設計書 §4.4: 5 秒)。Ping が届く間はソケットが切れないので、受けた時刻で見る。 */
object DashStale {
    const val AFTER_MS = 5_000L

    fun stale(lastAt: Long, now: Long): Boolean = lastAt > 0 && now - lastAt >= AFTER_MS
}

/** ISO 8601(「2026-11-24T10:00:00+09:00」、小数秒と Z も可)を自前で読む。 */
object IsoTime {
    private val RE = Regex("""^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})(?::(\d{2})(?:[.,]\d+)?)?(Z|[+-]\d{2}:?\d{2})?$""")

    /** UNIX 時刻(ミリ秒)。読めなければ null。時差が無い物は UTC と見る(at と since が同じ形なら差は合う)。 */
    fun epochMs(s: String?): Long? {
        val m = RE.matchEntire(s?.trim() ?: return null) ?: return null
        val g = m.groupValues
        val c = Calendar.getInstance(TimeZone.getTimeZone("UTC"), Locale.ROOT)
        c.clear()
        c.set(g[1].toInt(), g[2].toInt() - 1, g[3].toInt(), g[4].toInt(), g[5].toInt(), g[6].ifEmpty { "0" }.toInt())
        val tz = g[7]
        val offMin = if (tz.isEmpty() || tz == "Z") 0 else {
            val d = tz.substring(1).replace(":", "")
            (d.substring(0, 2).toInt() * 60 + d.substring(2, 4).toInt()) * if (tz[0] == '-') -1 else 1
        }
        return c.timeInMillis - offMin * 60_000L
    }

    /** 「11/24 09:15」(PC の時計の、その時差のままの日時)。読めなければ null。 */
    fun monthDayTime(s: String?): String? {
        val g = RE.matchEntire(s?.trim() ?: return null)?.groupValues ?: return null
        return "${g[2].toInt()}/${g[3].toInt()} ${g[4]}:${g[5]}"
    }
}

/** 経過時間を日・時間・分に分ける(負の値は 0)。 */
data class Elapsed(val days: Long, val hours: Long, val minutes: Long) {
    companion object {
        fun of(ms: Long): Elapsed {
            val m = maxOf(0L, ms) / 60_000L
            return Elapsed(m / (24 * 60), m / 60 % 24, m % 60)
        }
    }
}

/**
 * タイル 1 枚の移り変わり(古い順に [Trends.KEEP] 個まで。取れなかった所と途切れた所は NaN): [recent] は 1 秒ごと(3 分)、
 * [mean]・[low]・[high] は [STEP] 秒ごとの平均・最小・最大(30 分)。[part] は、まだ [STEP] 秒たまっていない分。
 */
class Trend private constructor(val recent: FloatArray, val mean: FloatArray, val low: FloatArray, val high: FloatArray, private val part: FloatArray) {
    /** [values] は 1 秒ごとの値。 */
    fun add(values: FloatArray): Trend {
        val all = part + values
        val full = all.size / STEP
        if (full == 0) return Trend(last(recent + values), mean, low, high, all)
        val steps = List(full) { i -> all.slice(i * STEP until (i + 1) * STEP).filter { !it.isNaN() } }
        fun put(old: FloatArray, of: (List<Float>) -> Float) = last(old + FloatArray(full) { i -> if (steps[i].isEmpty()) Float.NaN else of(steps[i]) })
        return Trend(last(recent + values), put(mean) { it.average().toFloat() }, put(low) { it.min() }, put(high) { it.max() }, all.copyOfRange(full * STEP, all.size))
    }

    /** 折れ線に出す分: [long] なら 30 分、でなければ 3 分。 */
    fun view(long: Boolean): TrendView = if (long) TrendView(mean, low, high, STEP) else TrendView(recent, recent, recent, 1)

    companion object {
        /** まとめる秒の数。 */
        const val STEP = 10
        val EMPTY = FloatArray(0).let { Trend(it, it, it, it, it) }

        private fun last(a: FloatArray) = if (a.size > Trends.KEEP) a.copyOfRange(a.size - Trends.KEEP, a.size) else a
    }
}

/** 折れ線に出す分: 線と、その点の間の最小・最大の帯。右の端が今で、1 点は [step] 秒。 */
class TrendView(val line: FloatArray, val low: FloatArray, val high: FloatArray, val step: Int) {
    /** 横の位置(0 = 左の端、1 = 右の端)に近い点。値の無い左の空きなら null。 */
    fun at(part: Float): Int? = (line.lastIndex - ((1 - part.coerceIn(0f, 1f)) * (Trends.KEEP - 1)).roundToInt()).takeIf { it in line.indices }

    /** その点は何秒前か。 */
    fun ago(i: Int): Int = (line.lastIndex - i) * step

    /** 最小・平均・最大(値が 1 つも無ければ null)。 */
    fun stats(): Triple<Float, Float, Float>? {
        val m = line.filter { !it.isNaN() }
        return if (m.isEmpty()) null else Triple(low.filter { !it.isNaN() }.min(), m.average().toFloat(), high.filter { !it.isNaN() }.max())
    }
}

/**
 * 折れ線の元: タイルの ID → 移り変わり。毎秒 1 つずつ足す。
 * 流れる値の種類([RANGES])だけ持つ(メモリやディスクはほとんど動かないので、棒で見せる)。
 */
object Trends {
    const val KEEP = 180

    /** 縦の幅の決め: 種類 → 下の端と、少なくともここまでは見せる上の端(値がそれを超えたら広げる)。 */
    val RANGES: Map<String, Pair<Float, Float>> = mapOf(
        DashKind.CPU to (0f to 100f), DashKind.GPU to (0f to 100f),
        DashKind.CPU_TEMP to (20f to 100f), DashKind.GPU_TEMP to (20f to 100f),
        DashKind.FAN to (0f to 1_500f), DashKind.NET to (0f to 1_000_000f),
    )

    /** [missed] は前の値との間に抜けた秒の数(切れていた間。その分を空ける)。並びから消えたタイルの分は捨てる。 */
    fun push(old: Map<String, Trend>, data: DashData, layout: DashLayout?, missed: Int): Map<String, Trend> {
        val out = HashMap<String, Trend>()
        for (p in layout?.pages.orEmpty()) for (t in p.tiles) {
            if (t.kind !in RANGES) continue
            val before = old[t.id]
            val gap = if (before == null) 0 else missed.coerceIn(0, KEEP * Trend.STEP)
            out[t.id] = (before ?: Trend.EMPTY).add(FloatArray(gap) { Float.NaN } + flow(t.kind, data.tiles[t.id]))
        }
        return out
    }

    /** 前に受けた時刻 [last](0 = まだ)から [now] までに抜けた秒の数。[DashStale.AFTER_MS] までの揺れは数えない。 */
    fun missed(last: Long, now: Long): Int = if (DashStale.stale(last, now)) ((now - last) / 1_000L - 1).coerceAtMost(KEEP * Trend.STEP.toLong()).toInt() else 0

    /**
     * 毎秒の値を受けた後の画面。[up] は止まったかを見張る時計(uptime)、[real] は端末が深く眠っている間も進む時計(elapsedRealtime)。
     * 折れ線の空きは [real] で数える(uptime だと、ゆうべの値が「数分前」に出る)。
     */
    fun arrived(st: UiState, data: DashData, up: Long, real: Long): UiState =
        st.copy(dashData = data, dashAt = up, trends = push(st.trends, data, st.dashLayout, missed(st.trendAt, real)), trendAt = real)

    /** 折れ線に足す値(通信は上りと下りの合計の B/s)。取れない値は NaN。 */
    fun flow(kind: String, v: DashTileValue?): Float {
        val n = if (kind == DashKind.NET) RATE.findAll(v?.text.orEmpty()).map { rate(it) }.toList().takeIf { it.isNotEmpty() }?.sum() else v?.value
        return n?.toFloat() ?: Float.NaN
    }

    private val RATE = Regex("([0-9.]+) ([KM])B/s")

    private fun rate(m: MatchResult): Double = (m.groupValues[1].toDoubleOrNull() ?: 0.0) * if (m.groupValues[2] == "M") 1e6 else 1e3

    /** 見せる上の端。 */
    fun top(kind: String, values: FloatArray): Float {
        var top = RANGES[kind]?.second ?: 1f
        for (v in values) if (v > top) top = v // NaN との比べは偽
        return top
    }
}

/** 地震の一覧の 1 行(PC の文「11/25 21:04 宮古島近海 M4.0 最大震度 1」を分けた物)。[level] は震度の強さの段(0〜4。札の色)。 */
data class QuakeRow(val time: String, val place: String, val magnitude: String, val scale: String) {
    val level: Int get() = when (scale.firstOrNull()) {
        '3' -> 1
        '4' -> 2
        '5' -> 3
        '6', '7' -> 4
        else -> 0
    }

    companion object {
        private val RE = Regex("^(\\d{2}/\\d{2} \\d{2}:\\d{2}|—) (.+) M(\\S+) 最大震度 (\\S+)$")

        /** 形の違う行は null(文のまま出す)。 */
        fun parse(line: String): QuakeRow? = RE.matchEntire(line.trim())?.destructured?.let { (t, p, m, s) -> QuakeRow(t, p, m, s) }
    }
}

/** タイルの中に出す物: 大きい値と単位、その下の行、メーター(0〜1。無ければ null)。 */
data class TileFace(val big: String?, val unit: String?, val lines: List<String>, val meter: Float?)

object DashFormat {
    /** 取れない値(FR-17)。 */
    const val NONE = "—"

    private val PERCENT = setOf(DashKind.CPU, DashKind.GPU, DashKind.MEMORY, DashKind.BATTERY, DashKind.DISK)

    /** 整数に丸めた値(無ければ「—」)。 */
    fun whole(v: Double?): String = v?.roundToLong()?.toString() ?: NONE

    /** 知らない kind の値: 整数ならそのまま、ほかは小数 1 桁。 */
    fun number(v: Double?): String = when {
        v == null -> NONE
        v == Math.rint(v) -> v.roundToLong().toString()
        else -> String.format(Locale.ROOT, "%.1f", v)
    }

    /** まだ何も分かっていない(「確認中」と出す)。外部タイルは unknown でも値や文を持てるので、あればそれを出す。 */
    fun waiting(v: DashTileValue?): Boolean = DashState.of(v?.state) == DashState.UNKNOWN && v?.value == null && v?.text.isNullOrBlank()

    /** 折れ線の値の文: 「34 %」「1200 rpm」、通信は「1.2 MB/s」(PC の文と同じ決め)。 */
    fun amount(kind: String, unit: String?, v: Float): String = when {
        kind != DashKind.NET -> listOfNotNull(v.roundToLong().toString(), unit).joinToString(" ")
        v >= 1e6f -> String.format(Locale.ROOT, "%.1f MB/s", v / 1e6f)
        else -> String.format(Locale.ROOT, "%.1f KB/s", v / 1e3f)
    }

    /** 文を行に分ける(空の行は捨てる)。 */
    fun lines(text: String?): List<String> = text?.split('\n')?.map { it.trim() }?.filter { it.isNotEmpty() }.orEmpty()

    /**
     * 種類ごとの見せる値(state が ok・warn・bad・知らない物のとき。unknown と unavailable は描く側が文で出す)。
     * %(cpu・gpu・memory・battery・disk の空き)は値とメーター、温度は ℃、ファンは rpm、net は「↑」と「↓」の 2 行。
     */
    fun face(tile: DashTileDef, v: DashTileValue?): TileFace {
        val text = lines(v?.text)
        return when (tile.kind) {
            in PERCENT -> TileFace(whole(v?.value), tile.unit ?: "%", text, v?.value?.let { (it / 100.0).coerceIn(0.0, 1.0).toFloat() })
            DashKind.CPU_TEMP, DashKind.GPU_TEMP -> TileFace(whole(v?.value), tile.unit ?: "℃", text, null)
            DashKind.FAN -> TileFace(whole(v?.value), tile.unit ?: "rpm", text, null)
            DashKind.NET -> {
                // 「↑ 1.2 MB/s ↓ 3.4 MB/s」を 2 行に(矢印が無い形なら文のまま)
                val t = v?.text?.trim().orEmpty()
                val i = t.indexOf('↓')
                val l = if (i > 0) listOf(t.substring(0, i).trim(), t.substring(i).trim()) else text
                TileFace(if (l.isEmpty()) NONE else null, null, l, null)
            }
            DashKind.MONITOR, DashKind.QUAKE_LIST, DashKind.QUAKE_BANNER, DashKind.MEDIA ->
                TileFace(if (text.isEmpty()) NONE else null, null, text, null)
            else -> {
                // 知らない kind: 値があれば大きく、文は下に
                val big = v?.value?.let { number(it) } ?: if (text.isEmpty()) NONE else null
                TileFace(big, if (v?.value != null) tile.unit else null, text, null)
            }
        }
    }
}
