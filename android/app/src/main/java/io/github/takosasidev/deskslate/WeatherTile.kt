// 天気のタイルと小窓: 空の絵と気温、最高と最低・降水確率、広ければ数時間先、高さもあれば明日からの日。量はタイルの広さで決める。
// 空の絵は PC の WeatherTile.cs と同じ線(24×24 の中)。値はどれも PC から届く物で、端末は外へつながない。出どころ(Open-Meteo)は必ず出す(CC BY 4.0)。
package io.github.takosasidev.deskslate

import android.content.ActivityNotFoundException
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Matrix
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import java.text.ParsePosition
import java.text.SimpleDateFormat
import java.util.Locale

/** 空の絵と、時刻・日付の見せ方。 */
internal object WeatherLook {
    private const val HIGH = "M7,14.5H17A3.75,3.75 0 0 0 17.4,7.02A5.5,5.5 0 0 0 6.8,6.1A4.2,4.2 0 0 0 7,14.5Z" // 下に雨などを描く雲
    private const val LOW = "M7,19H17A3.75,3.75 0 0 0 17.4,11.52A5.5,5.5 0 0 0 6.8,10.6A4.2,4.2 0 0 0 7,19Z"
    const val FRONT = "M6,20.5H15A3.3,3.3 0 0 0 15.4,13.92A4.8,4.8 0 0 0 6.1,13.1A3.72,3.72 0 0 0 6,20.5Z" // 後ろに太陽か月が見える雲
    const val SUN = "M11.6,8A4,4 0 1 1 18.6,11.4M15.4,2V3.6M9.5,3.6L10.7,4.8M21.3,3.6L20.1,4.8M21.4,8.9H23"
    private val CLOUD = Palette.TextMuted
    private val LIGHT = Palette.KeyYellow
    private val WATER = Palette.Connecting

    private val ALL: Map<String, List<Pair<Path, Color>>> by lazy {
        fun p(d: String, c: Color) = PathParser().parsePathString(d).toPath() to c
        mapOf(
            "clear" to listOf(p("M16.2,12A4.2,4.2 0 1 1 7.8,12A4.2,4.2 0 1 1 16.2,12ZM12,2.5V4.7M12,19.3V21.5M2.5,12H4.7M19.3,12H21.5M5.3,5.3L6.8,6.8M17.2,17.2L18.7,18.7M18.7,5.3L17.2,6.8M6.8,17.2L5.3,18.7", LIGHT)),
            "clear-night" to listOf(p("M20,14.3A8.4,8.4 0 1 1 9.7,4A6.7,6.7 0 0 0 20,14.3Z", LIGHT)),
            "partly" to listOf(p(SUN, LIGHT), p(FRONT, CLOUD)),
            "partly-night" to listOf(p("M12.2,8.2A5.6,5.6 0 0 1 15.6,2.6A4.7,4.7 0 0 0 21.6,9.4A5.6,5.6 0 0 1 18.6,12", LIGHT), p(FRONT, CLOUD)),
            "cloudy" to listOf(p(LOW, CLOUD)),
            "fog" to listOf(p(HIGH + "M4.5,18H16.5M8,21.3H19.5", CLOUD)),
            "drizzle" to listOf(p(HIGH, CLOUD), p("M8.5,18V19.2M12,20V21.2M15.5,18V19.2", WATER)),
            "rain" to listOf(p(HIGH, CLOUD), p("M9,17.6L7.6,21.6M13,17.6L11.6,21.6M17,17.6L15.6,21.6", WATER)),
            "showers" to listOf(p(HIGH, CLOUD), p("M9.4,17.4L8.6,19.6M13.6,17.4L11.8,22.4M17.4,17.4L16.6,19.6", WATER)),
            "snow" to listOf(p(HIGH, CLOUD), p("M8,18.2V20.6M7,18.8L9,20M9,18.8L7,20M15.9,18.2V20.6M14.9,18.8L16.9,20M16.9,18.8L14.9,20M12,20.3V22.7M11,20.9L13,22.1M13,20.9L11,22.1", Palette.Text)),
            "thunder" to listOf(p(HIGH, CLOUD), p("M12.8,16.6L10.2,19.6H13.6L11.2,22.8", LIGHT)),
        )
    }

    /** 知らない名前は null(絵なし)。晴れと一部くもりは、夜は月。 */
    fun of(sky: String, day: Boolean): List<Pair<Path, Color>>? = (if (day) null else ALL["$sky-night"]) ?: ALL[sky]

    /** 空のようすの文。知らない名前は null(PC の文があれば、それを出す)。 */
    fun name(sky: String): Int? = when (sky) {
        "clear" -> R.string.weather_clear
        "partly" -> R.string.weather_partly
        "cloudy" -> R.string.weather_cloudy
        "fog" -> R.string.weather_fog
        "drizzle" -> R.string.weather_drizzle
        "rain" -> R.string.weather_rain
        "snow" -> R.string.weather_snow
        "showers" -> R.string.weather_showers
        "thunder" -> R.string.weather_thunder
        else -> null
    }

    /** 時間ごとの絵の昼と夜(PC と同じ: 6 時から 17 時台が昼)。 */
    fun daytime(at: String): Boolean = at.substringBefore(':').toIntOrNull()?.let { it in 6..17 } ?: true

    /** 曜日。日付として読めなければ、届いた字のまま。 */
    fun dayName(date: String, locale: Locale): String {
        if (!DATE.matches(date)) return date
        val d = SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).apply { isLenient = false }.parse(date, ParsePosition(0)) ?: return date
        return SimpleDateFormat("E", locale).format(d)
    }

    /** 右に数時間先を並べる・下に明日からを並べる広さか(タイルの外の dp)。 */
    fun hoursFit(w: Float): Boolean = w >= 320f

    fun daysFit(h: Float): Boolean = h >= 260f

    /** 予報の 1 列を何倍で描くか。1 列に使える広さ(dp)から。広いタイルで小さいまま浮かせない。 */
    fun grow(w: Float, h: Float): Float = minOf(w / 62f, h / 88f).coerceIn(1f, 1.7f)

    /** 絵と気温の下に、丸ごと入る文の行の数。入りきらない行は出さない(途中で切らない)。 */
    fun lines(h: Float, line: Float): Int = ((h - 44f) / line).toInt().coerceIn(0, 3)

    private val DATE = Regex("""\d{4}-\d{2}-\d{2}""")
}

@Composable
private fun SkyIcon(sky: String, day: Boolean, side: Dp, modifier: Modifier = Modifier) {
    val shapes = WeatherLook.of(sky, day) ?: return
    val name = WeatherLook.name(sky)?.let { stringResource(it) }
    Spacer(modifier.size(side).semantics { name?.let { contentDescription = it } }.drawWithCache {
        // 描く所で拡大せず、線を出す大きさに直しておく(Android 7 は、24 px で描いた絵を引き伸ばすので、ぼやける)
        val k = size.width / 24f
        val big = shapes.map { (path, color) -> Path().apply { addPath(path); transform(Matrix().apply { scale(k, k) }) } to color }
        // 小さい絵でも、線を細くしすぎない
        val line = Stroke((26.4f / side.value).coerceIn(1.6f, 3f) * k, cap = StrokeCap.Round, join = StrokeJoin.Round)
        onDrawBehind { big.forEach { (path, color) -> drawPath(path, color, style = line) } }
    })
}

@Composable
private fun skyText(w: DashWeather, v: DashTileValue): String? = WeatherLook.name(w.now)?.let { stringResource(it) } ?: v.text

/** 「11° / 4°  降水 40%」。無い物は省く。 */
@Composable
private fun rangeText(w: DashWeather): String =
    listOfNotNull(if (w.hi != null && w.lo != null) "${w.hi}° / ${w.lo}°" else null, w.pop?.let { stringResource(R.string.weather_pop, it) }).joinToString("  ")

/** 天気のタイル。[w]・[h] はタイルの外の広さ(dp)。 */
@Composable
internal fun WeatherTile(t: DashTileDef, v: DashTileValue?, w: Float, h: Float, onOpen: () -> Unit, modifier: Modifier) {
    TileFrame(t.kind, t.title.ifBlank { stringResource(R.string.weather_title) }, null, chip = false, modifier, onOpen) {
        val sky = v?.weather
        if (v == null || sky == null) {
            Instead(reason(v) ?: v?.text ?: DashFormat.NONE, w)
            return@TileFrame
        }
        val days = if (WeatherLook.daysFit(h)) sky.days else emptyList()
        Row(Modifier.fillMaxWidth().weight(1.2f).padding(top = 4.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            val hours = if (WeatherLook.hoursFit(w)) sky.hours else emptyList()
            BoxWithConstraints(Modifier.weight(0.85f).fillMaxHeight(), Alignment.CenterStart) {
                val room = maxWidth.value to maxHeight.value
                Column(verticalArrangement = Arrangement.spacedBy(GAP.dp)) { NowWeather(v, sky, room.first, room.second) }
            }
            if (hours.isNotEmpty()) {
                Box(Modifier.width(1.dp).fillMaxHeight().padding(vertical = 6.dp).background(Palette.Border))
                BoxWithConstraints(Modifier.weight(1f).fillMaxHeight(), Alignment.Center) {
                    val shown = hours.take(4)
                    val k = WeatherLook.grow(maxWidth.value / shown.size, maxHeight.value)
                    Row { shown.forEach { SkyColumn(it.at, it.sky, WeatherLook.daytime(it.at), "${it.temp}°", it.pop, Modifier.weight(1f), k) } }
                }
            }
        }
        if (days.isNotEmpty()) {
            Box(Modifier.fillMaxWidth().padding(vertical = 4.dp).height(1.dp).background(Palette.Border))
            BoxWithConstraints(Modifier.fillMaxWidth().weight(1f), Alignment.Center) {
                val shown = days.take(4)
                val k = WeatherLook.grow(maxWidth.value / shown.size, maxHeight.value)
                Row { shown.forEach { SkyColumn(WeatherLook.dayName(it.date, Locale.getDefault()), it.sky, true, "${it.hi}° / ${it.lo}°", it.pop, Modifier.weight(1f), k) } }
            }
        }
        Text(WEATHER_SOURCE, fontSize = dpSp(11f), lineHeight = dpSp(SOURCE), color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/** 今: 絵と気温、その下に最高と最低・降水確率、入れば空のようすと場所。[w]・[h] はここに使える広さ。 */
@Composable
private fun NowWeather(v: DashTileValue, sky: DashWeather, w: Float, h: Float) {
    val font = (w * 0.085f).coerceIn(13f, 18f)
    val line = font * NOTE_LINE + GAP
    val lines = WeatherLook.lines(h, line)
    val text = listOf(
        (if (lines >= 2) skyText(sky, v) else null) to Palette.TextMuted, (if (lines >= 1) rangeText(sky) else null) to Palette.Text, (if (lines >= 3) sky.place else null) to Palette.TextMuted,
    ).filter { !it.first.isNullOrEmpty() }
    val top = minOf(h - text.size * line, 112f, w * 0.42f)
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        SkyIcon(sky.now, sky.day, top.dp)
        val big = v.value?.let { DashFormat.number(it) } ?: DashFormat.NONE
        BigText("$big°", Fit.size(Fit.units("$big°"), w - top - 8f, top * 0.8f), null)
    }
    text.forEach { (s, c) -> NoteText(s!!, color = c, size = minOf(font, Fit.size(Fit.units(s), w, font).coerceAtLeast(12f))) }
}

/** 時間ごと・日ごとの 1 列: 見出し・絵・気温・降水確率。 */
@Composable
private fun SkyColumn(head: String, sky: String, day: Boolean, main: String, pop: Int?, modifier: Modifier, k: Float = 1f) {
    Column(modifier.semantics(mergeDescendants = true) {}, Arrangement.spacedBy(1.dp), Alignment.CenterHorizontally) {
        NoteText(head, size = 13f * k)
        SkyIcon(sky, day, (26f * k).dp)
        NoteText(main, color = Palette.Text, size = 14f * k)
        NoteText(pop?.let { "$it%" } ?: " ", color = Palette.Connecting, size = 12f * k)
    }
}

/** 小窓: 今・数時間先・明日からの全部と、出どころへのリンク。 */
@Composable
internal fun WeatherDetail(v: DashTileValue?) {
    val sky = v?.weather
    if (v == null || sky == null) {
        Text(reason(v) ?: v?.text ?: DashFormat.NONE, style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted)
        return
    }
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(20.dp), Alignment.CenterVertically) {
        SkyIcon(sky.now, sky.day, 88.dp)
        BigText("${v.value?.let { DashFormat.number(it) } ?: DashFormat.NONE}°", 56f, null)
        Column(Modifier.weight(1f)) {
            skyText(sky, v)?.let { Text(it, style = MaterialTheme.typography.titleMedium, color = Palette.Text) }
            Text(rangeText(sky), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted)
            sky.place?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        }
    }
    if (sky.hours.isNotEmpty()) Row(Modifier.fillMaxWidth()) {
        sky.hours.forEach { SkyColumn(it.at, it.sky, WeatherLook.daytime(it.at), "${it.temp}°", it.pop, Modifier.weight(1f)) }
    }
    if (sky.days.isNotEmpty()) {
        Spacer(Modifier.fillMaxWidth().height(1.dp).background(Palette.Border))
        Row(Modifier.fillMaxWidth()) {
            sky.days.forEach { SkyColumn(WeatherLook.dayName(it.date, Locale.getDefault()), it.sky, true, "${it.hi}° / ${it.lo}°", it.pop, Modifier.weight(1f)) }
        }
    }
    val uri = LocalUriHandler.current
    Box(
        Modifier.heightIn(min = 44.dp).clickable(role = Role.Button) {
            try {
                uri.openUri("https://open-meteo.com/")
            } catch (_: ActivityNotFoundException) {
                // ブラウザの無い端末: 名前は下に出ている
            } catch (_: IllegalArgumentException) {
            }
        },
        contentAlignment = Alignment.CenterStart,
    ) { Text("$WEATHER_SOURCE (CC BY 4.0)", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium, color = Palette.Accent, textDecoration = TextDecoration.Underline) }
}

/** 出どころの決まりの文(訳さない)と、その行の高さ。 */
private const val WEATHER_SOURCE = "Weather data by Open-Meteo.com"
private const val SOURCE = 15f

/** NoteText の行の高さ(字の何倍か)と、行の間。 */
private const val NOTE_LINE = 1.4f
private const val GAP = 2f
