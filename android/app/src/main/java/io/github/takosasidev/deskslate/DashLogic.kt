// T3 ダッシュボードの決まり(時刻は引数でもらう純粋な部分): 列の数と升目への詰め方、60 秒ごとのずらしの順(D-19)、DashAlert での
// 切り替えと印(FR-21)、地震の帯とその「閉じる」、5 秒届かない判定、ISO 8601 の読みと経過時間、タイルの種類ごとの見せる値。
// Compose と android.* を参照しない(JVM の単体テストで確かめる)。java.time は API 26 からなので使わない。
package io.github.takosasidev.deskslate

import java.util.Calendar
import java.util.Locale
import java.util.TimeZone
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

/** 升目(画面設計書 §4.4: 1 個の幅は 160dp 以上。遠くから読むので 220dp を下限にする)。 */
object DashGrid {
    const val MIN_TILE_DP = 220f
    const val GAP_DP = 16f

    /** 幅 [widthDp] に入る列の数(1 以上)。 */
    fun columns(widthDp: Float): Int = maxOf(1, ((widthDp + GAP_DP) / (MIN_TILE_DP + GAP_DP)).toInt())

    /** 横に何列使うか: 監視は名前と経過時間で 2、再生中の曲は題と歌手で 2、地震の一覧は 1 行が長いので 3(列が足りなければ全部)。 */
    fun span(kind: String, cols: Int): Int = minOf(cols, when (kind) {
        DashKind.MONITOR, DashKind.MEDIA -> 2
        DashKind.QUAKE_LIST -> 3
        else -> 1
    })

    /** 升目に並べるタイルを、並びの順のまま行に詰める(入らなければ次の行へ)。帯(quakeBanner)は升目に置かない。 */
    fun rows(tiles: List<DashTileDef>, cols: Int): List<List<DashTileDef>> {
        val rows = ArrayList<List<DashTileDef>>()
        var row = ArrayList<DashTileDef>()
        var used = 0
        for (t in tiles) {
            if (t.kind == DashKind.QUAKE_BANNER) continue
            val s = span(t.kind, cols)
            if (used + s > cols && row.isNotEmpty()) {
                rows += row
                row = ArrayList()
                used = 0
            }
            row += t
            used += s
        }
        if (row.isNotEmpty()) rows += row
        return rows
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

    /** [delta] だけ動く。端で止める。 */
    fun step(layout: DashLayout?, current: String?, delta: Int): String? {
        val pages = layout?.pages.orEmpty()
        if (pages.isEmpty()) return null
        val i = pages.indexOfFirst { it.id == current }.coerceAtLeast(0)
        return pages[(i + delta).coerceIn(0, pages.lastIndex)].id
    }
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
