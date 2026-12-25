// ダッシュボードのタイルの中身(画面設計書 §4.4): 大きな数字と折れ線(直近 3 分)か棒、時計、監視、地震の一覧、再生中の曲、外部タイル(値と文)。
// 折れ線・状態の札・地震の行は、タイルの小窓(TileSheet)でも使う。字の大きさは升の広さから決め(TileFit)、端末の文字の大きさの設定でははみ出さない。状態は枠の色だけでなく札の字か灯の印でも分ける。
// 値の決まりは DashLogic、升への置き方は DashScreen が持つ。
package io.github.takosasidev.deskslate

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.LongState
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** タイルの下の文の大きさ。 */
private const val NOTE = 15f

// ---- 入れ物 ----

/** タイルの入れ物: 記号と見出しと(warn・bad なら)札。warn・bad は枠を太く色つきに。読み上げは 1 つのまとまり。押すと [onOpen](その説明は [label])。 */
@Composable
internal fun TileFrame(kind: String, title: String, state: DashState?, chip: Boolean, modifier: Modifier, onOpen: (() -> Unit)?, label: Int = R.string.dash_detail, content: @Composable ColumnScope.() -> Unit) {
    val accent = stateColor(state)
    val shape = MaterialTheme.shapes.large
    val glow = remember { Animatable(0f) }
    val before = remember { arrayOf(state) }
    LaunchedEffect(state) {
        // 開いた時にもう悪い物は光らせない(前の状態が分からない)。良くなった時も光らせず、前の光の残りだけ消す
        val worse = before[0] != null && trouble(state) > trouble(before[0])
        before[0] = state
        if (worse) glow.snapTo(1f)
        if (glow.value > 0f) glow.animateTo(0f, tween(700, easing = LinearEasing))
    }
    Column(
        modifier.semantics(mergeDescendants = true) {}
            .background(Palette.Surface, shape)
            .drawBehind { if (accent != null && glow.value > 0f) drawRoundRect(accent.copy(alpha = 0.25f * glow.value), cornerRadius = CornerRadius(shape.topStart.toPx(size, this))) }
            .border(if (accent != null) 3.dp else 1.dp, accent ?: Palette.Border, shape)
            .then(if (onOpen == null) Modifier else Modifier.clip(shape).clickable(onClickLabel = stringResource(label), onClick = onOpen))
            .padding(horizontal = TileFit.PAD_H.dp, vertical = TileFit.PAD_V.dp),
    ) {
        Row(Modifier.fillMaxWidth().height(TileFit.TITLE.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
            Glyphs.tile(kind)?.let { Icon(it, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(18.dp)) }
            Text(title, fontSize = dpSp(NOTE), fontWeight = FontWeight.Medium, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            if (chip && accent != null) StateChip(accent, state)
        }
        content()
    }
}

/** 悪さの順(悪くなったかを見るため)。 */
private fun trouble(state: DashState?): Int = when (state) {
    DashState.BAD -> 2
    DashState.WARN -> 1
    else -> 0
}

fun stateColor(state: DashState?): Color? = when (state) {
    DashState.WARN -> Palette.Warning
    DashState.BAD -> Palette.Danger
    else -> null
}

/** 「注意」「異常」の札: 点いた灯と文字。 */
@Composable
fun StateChip(color: Color, state: DashState?) {
    Row(
        Modifier.background(color.copy(alpha = 0.14f), MaterialTheme.shapes.extraSmall).padding(horizontal = 8.dp, vertical = 2.dp),
        Arrangement.spacedBy(6.dp), Alignment.CenterVertically,
    ) {
        Lamp(color, lit = true, diameter = 10.dp)
        Text(stringResource(if (state == DashState.BAD) R.string.dash_bad else R.string.dash_warn), fontSize = dpSp(13f), fontWeight = FontWeight.SemiBold, color = color, maxLines = 1)
    }
}

/** 下の文(1〜[lines] 行)。 */
@Composable
internal fun NoteText(text: String, lines: Int = 1, color: Color = Palette.TextMuted, mono: Boolean = false, size: Float = NOTE) {
    Text(
        text, fontSize = dpSp(size), lineHeight = dpSp(size * 1.35f), fontFamily = if (mono) FontFamily.Monospace else null,
        color = color, maxLines = lines, overflow = TextOverflow.Ellipsis,
    )
}

/** 値の代わりの文(確認中・取れない理由)を、空いた所の真ん中に。 */
@Composable
internal fun ColumnScope.Instead(text: String, w: Float) {
    Spacer(Modifier.weight(1f))
    NoteText(text, lines = 3, size = TileFit.instead(w, text))
    Spacer(Modifier.weight(1f))
}

/** 値を出せない時の文。出せるなら null。 */
@Composable
fun reason(v: DashTileValue?): String? = when {
    DashFormat.waiting(v) -> stringResource(R.string.dash_checking)
    DashState.of(v?.state) == DashState.UNAVAILABLE -> v?.text ?: stringResource(R.string.dash_unavailable)
    else -> null
}

// ---- 数字 ----

/** 数字のタイル: 大きな値と単位、流れる値([trend] がある)は折れ線、割合は文と棒。知らない種類(外部タイル)は値と文。 */
@Composable
fun ValueTile(t: DashTileDef, v: DashTileValue?, trend: Trend?, w: Float, h: Float, onOpen: () -> Unit, modifier: Modifier) {
    val state = DashState.of(v?.state)
    TileFrame(t.kind, t.title.ifBlank { t.kind }, state, chip = true, modifier, onOpen) {
        val why = reason(v)
        if (why != null) {
            Instead(why, w)
            return@TileFrame
        }
        val face = DashFormat.face(t, v)
        val accent = stateColor(state)
        if (t.kind == DashKind.NET && face.big == null) {
            val size = Fit.size(maxOf(7.2f, face.lines.maxOf { Fit.units(it) }), w - 2 * TileFit.PAD_H, minOf(30f, (h - 48f) * 0.24f))
            Column(Modifier.padding(top = 6.dp)) { face.lines.take(2).forEach { BigText(it, size, accent) } }
        } else {
            face.big?.let { big ->
                // 桁が増えても字の大きさが変わらないように、いちばん長い時の幅で決める
                val digits = when (t.kind) {
                    DashKind.FAN -> 4
                    in Trends.RANGES -> 3
                    else -> if (face.meter != null) 3 else 1
                }
                val unit = face.unit.orEmpty()
                val size = TileFit.big(w, h, maxOf(digits * 0.6f, Fit.units(big)) + if (unit.isEmpty()) 0f else 0.15f + Fit.units(unit) * 0.5f)
                Row {
                    BigText(big, size, accent, Modifier.alignByBaseline())
                    if (unit.isNotEmpty()) Text(unit, fontSize = dpSp(size * 0.5f), color = Palette.TextMuted, maxLines = 1, softWrap = false, modifier = Modifier.padding(start = (size * 0.15f).dp).alignByBaseline())
                }
            }
        }
        if (trend != null) {
            Spark(t.kind, trend.view(long = false), accent ?: Palette.Accent, Modifier.fillMaxWidth().weight(1f).padding(top = 8.dp))
        } else {
            if (face.big != null) {
                // 棒と文は下にそろえる。文が 1 つなら、空いている分だけ折り返す
                Spacer(Modifier.weight(1f))
                val room = ((h - 2 * TileFit.PAD_V - TileFit.TITLE) * 0.35f / (NOTE * 1.35f)).toInt().coerceAtLeast(1)
                face.lines.take(room).let { shown -> shown.forEach { NoteText(it, lines = room / shown.size) } }
            } else if (t.kind != DashKind.NET) {
                // 値の無い文だけのタイルは、文が主役
                val words = face.lines.joinToString(" ")
                val (size, lines) = TileFit.words(w, h, words)
                Text(
                    words, Modifier.padding(top = TileFit.WORDS_TOP.dp), fontSize = dpSp(size), lineHeight = dpSp(size * TileFit.WORDS_LINE), fontWeight = FontWeight.SemiBold,
                    color = accent ?: Palette.Text, maxLines = lines, overflow = TextOverflow.Ellipsis,
                )
            }
        }
        face.meter?.takeIf { trend == null }?.let { Bar(it, accent ?: Palette.Accent) }
    }
}

/** 大きな等幅の字(1 行。はみ出しても折り返さない)。 */
@Composable
internal fun BigText(text: String, size: Float, accent: Color?, modifier: Modifier = Modifier) {
    Text(
        text, modifier, fontSize = dpSp(size), lineHeight = dpSp(size * TileFit.LINE), fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold,
        color = accent ?: Palette.Text, maxLines = 1, softWrap = false,
    )
}

/** 割合の棒: 同じ色の薄い溝に、値の分だけ濃く。 */
@Composable
fun Bar(fraction: Float, color: Color) {
    Canvas(Modifier.padding(top = 6.dp).fillMaxWidth().height(10.dp)) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(color.copy(alpha = 0.18f), cornerRadius = r)
        if (fraction > 0f) drawRoundRect(color, size = Size(maxOf(size.height, size.width * fraction), size.height), cornerRadius = r)
    }
}

/** 折れ線: 右の端が今で、左へ 3 分前か 30 分前まで。取れなかった所は線を切る。まとめた値には、間の最小と最大の帯を付ける。[mark] は指を置いた点。 */
@Composable
fun Spark(kind: String, view: TrendView, color: Color, modifier: Modifier, mark: Int? = null) {
    val values = view.line
    Canvas(modifier) {
        val low = Trends.RANGES.getValue(kind).first
        val span = Trends.top(kind, view.high) - low
        val dot = 3.5.dp.toPx()
        val step = (size.width - dot * 2) / (Trends.KEEP - 1)
        fun x(i: Int) = size.width - dot - (values.size - 1 - i) * step
        fun y(v: Float) = dot + (1f - ((v - low) / span).coerceIn(0f, 1f)) * (size.height - dot * 2)
        val hair = 1.dp.toPx()
        for (part in 0..2) (dot + (size.height - dot * 2) * part / 2f).let { drawLine(Palette.Border.copy(alpha = if (part == 2) 1f else 0.5f), Offset(0f, it), Offset(size.width, it), hair) }
        var i = 0
        while (i < values.size) {
            if (values[i].isNaN()) {
                i++
                continue
            }
            val from = i
            val line = Path().apply { moveTo(x(i), y(values[i])) }
            while (i + 1 < values.size && !values[i + 1].isNaN()) {
                i++
                line.lineTo(x(i), y(values[i]))
            }
            val area = Path().apply {
                addPath(line)
                lineTo(x(i), size.height - dot)
                lineTo(x(from), size.height - dot)
                close()
            }
            if (view.step == 1) drawPath(area, color.copy(alpha = 0.14f)) else {
                val to = i
                val band = Path().apply {
                    moveTo(x(from), y(view.high[from]))
                    for (k in from + 1..to) lineTo(x(k), y(view.high[k]))
                    for (k in to downTo from) lineTo(x(k), y(view.low[k]))
                    close()
                }
                drawPath(band, color.copy(alpha = 0.22f))
            }
            drawPath(line, color, style = Stroke(2.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round))
            i++
        }
        val last = values.lastOrNull() ?: return@Canvas
        if (!last.isNaN()) drawCircle(color, dot, Offset(x(values.size - 1), y(last)))
        if (mark != null) {
            drawLine(Palette.Text.copy(alpha = 0.6f), Offset(x(mark), 0f), Offset(x(mark), size.height), hair)
            if (!values[mark].isNaN()) drawCircle(Palette.Text, dot * 1.4f, Offset(x(mark), y(values[mark])))
        }
    }
}

// ---- 種類ごと ----

/** 時計: 端末の時計で 1 秒ごと(PC の値を使わない。§10)。 */
@Composable
fun ClockTile(title: String, wall: LongState, w: Float, h: Float, modifier: Modifier) {
    val hm = remember { SimpleDateFormat("HH:mm", Locale.ROOT) }
    val ss = remember { SimpleDateFormat("ss", Locale.ROOT) }
    val day = remember { SimpleDateFormat("M/d E", Locale.getDefault()) }
    TileFrame(DashKind.CLOCK, title.ifBlank { DashKind.CLOCK }, null, chip = false, modifier, onOpen = null) {
        val d = Date(wall.longValue)
        val size = TileFit.big(w, h * 1.15f, 3.05f)
        Spacer(Modifier.weight(1f))
        BigText(hm.format(d), size, null)
        // 秒は時刻の横に置くと最小幅の升からはみ出すので、日付の行に(時刻の字の右端にそろえる。等幅の 5 字)
        Row(Modifier.width((size * 3f).dp), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            val small = (size * 0.32f).coerceIn(15f, 34f)
            NoteText(day.format(d), size = small)
            NoteText(ss.format(d), size = small, mono = true)
        }
        Spacer(Modifier.weight(1f))
    }
}

/** 監視: 灯と「正常」「異常」「不明」、正常ならその長さ・異常なら変わった時刻、2 行目からは理由。[at] は DashData の時刻(経過を PC の時計どうしで出す)。 */
@Composable
fun MonitorTile(t: DashTileDef, v: DashTileValue?, at: String?, w: Float, h: Float, onOpen: () -> Unit, modifier: Modifier) {
    val state = DashState.of(v?.state)
    val lines = DashFormat.lines(v?.text)
    // 文の 1 行目が「正常」「異常」なので札を重ねない
    TileFrame(t.kind, t.title.ifBlank { t.kind }, state, chip = false, modifier, onOpen) {
        val word = lines.firstOrNull() ?: DashFormat.NONE
        val (tone, ink) = monitorLook(state)
        Spacer(Modifier.weight(1f))
        Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            MonitorLamp(tone, ink, 22.dp)
            val size = Fit.size(maxOf(2f, Fit.units(word)), w - 2 * TileFit.PAD_H - 34f, minOf(40f, (h - 48f) * 0.4f))
            Text(word, fontSize = dpSp(size), lineHeight = dpSp(size * 1.2f), fontWeight = FontWeight.SemiBold, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Spacer(Modifier.height(4.dp))
        sinceText(v?.since, state, at)?.let { NoteText(it) }
        lines.drop(1).take(if (h >= 190f) 3 else 1).forEach { NoteText(it) }
        Spacer(Modifier.weight(1f))
    }
}

/** 監視の灯の様子と色。 */
fun monitorLook(state: DashState?): Pair<Tone, Color> = when (state) {
    DashState.OK -> Tone.OK to Palette.Accent
    DashState.BAD -> Tone.PROBLEM to Palette.Danger
    DashState.WARN -> Tone.PROBLEM to Palette.Warning
    else -> Tone.IDLE to Palette.TextMuted
}

@Composable
fun MonitorLamp(tone: Tone, ink: Color, size: Dp) {
    Lamp(ink, lit = tone != Tone.IDLE, diameter = size, mark = if (tone == Tone.OK) LampMark.CHECK else if (tone == Tone.PROBLEM) LampMark.ALERT else LampMark.NONE)
}

/** 正常は経過時間(PC の時計どうしの差。§10)、異常は変わった時刻。 */
@Composable
fun sinceText(since: String?, state: DashState?, at: String?): String? = when (state) {
    DashState.OK -> {
        val s = IsoTime.epochMs(since)
        val a = IsoTime.epochMs(at)
        if (s == null || a == null) null else {
            val e = Elapsed.of(a - s)
            when {
                e.days > 0 -> stringResource(R.string.dash_elapsed_days, e.days, e.hours)
                e.hours > 0 -> stringResource(R.string.dash_elapsed_hours, e.hours, e.minutes)
                else -> stringResource(R.string.dash_elapsed_minutes, e.minutes)
            }
        }
    }
    DashState.BAD -> IsoTime.monthDayTime(since)?.let { stringResource(R.string.dash_since, it) }
    else -> null
}

/** 直近の地震(新しい順。入るだけ)と出どころ。広いタイルは 1 件 1 行、狭いタイルは 2 段。 */
@Composable
fun QuakeTile(t: DashTileDef, v: DashTileValue?, w: Float, h: Float, onOpen: () -> Unit, modifier: Modifier) {
    TileFrame(t.kind, t.title.ifBlank { t.kind }, DashState.of(v?.state), chip = true, modifier, onOpen) {
        val why = reason(v)
        val lines = DashFormat.lines(v?.text)
        if (why != null || lines.isEmpty()) {
            Instead(why ?: DashFormat.NONE, w)
        } else {
            val wide = w >= 340f
            val row = if (wide) 30f else 44f
            val room = ((h - 2 * TileFit.PAD_V - TileFit.TITLE - 6f - 18f) / row).toInt().coerceAtLeast(1)
            Column(Modifier.weight(1f).padding(top = 6.dp)) {
                lines.take(room).forEachIndexed { i, line ->
                    Box(Modifier.fillMaxWidth().height(row.dp), contentAlignment = Alignment.CenterStart) {
                        val q = QuakeRow.parse(line)
                        if (q == null) NoteText(line, lines = if (wide) 1 else 2, color = if (i == 0) Palette.Text else Palette.TextMuted) else QuakeLine(q, first = i == 0, wide)
                    }
                }
            }
        }
        QuakeSource()
    }
}

@Composable
fun QuakeLine(q: QuakeRow, first: Boolean, wide: Boolean) {
    val ink = if (first) Palette.Text else Palette.Text.copy(alpha = 0.72f)
    val place: @Composable (Modifier) -> Unit = {
        Text(q.place, it, fontSize = dpSp(16f), fontWeight = if (first) FontWeight.SemiBold else FontWeight.Normal, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        if (wide) {
            NoteText(q.time, mono = true, size = 13f)
            place(Modifier.weight(1f))
            NoteText("M${q.magnitude}", mono = true, size = 14f)
        } else {
            Column(Modifier.weight(1f)) {
                place(Modifier)
                NoteText("${q.time}  M${q.magnitude}", mono = true, size = 12f)
            }
        }
        QuakeScale(q)
    }
}

/** 最大震度の札。強いほど目立つ色に(数字も必ず出す)。 */
@Composable
private fun QuakeScale(q: QuakeRow) {
    val color = when (q.level) {
        0 -> Palette.TextMuted
        1 -> Palette.Accent
        2, 3 -> Palette.Warning
        else -> Palette.Danger
    }
    val solid = q.level >= 3
    Box(
        Modifier.width(72.dp).background(if (solid) color else color.copy(alpha = 0.14f), MaterialTheme.shapes.extraSmall).padding(vertical = 2.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            // PC の文は日本語の「5弱」「6強」。英語の表示では 5- / 6+
            stringResource(R.string.dash_quake_scale, q.scale.replace("弱", stringResource(R.string.dash_quake_lower)).replace("強", stringResource(R.string.dash_quake_upper))), fontSize = dpSp(13f), fontWeight = FontWeight.SemiBold,
            color = if (solid) Palette.KeyShade else color, maxLines = 1, softWrap = false,
        )
    }
}

/** 地震の情報の出どころ(§9.7・§8.5。必ず出す)。小窓では全文を読めるように折り返す([lines])。 */
@Composable
fun QuakeSource(lines: Int = 1) {
    Text(stringResource(R.string.dash_quake_source), fontSize = dpSp(12f), lineHeight = dpSp(16f), color = Palette.TextMuted, maxLines = lines, overflow = TextOverflow.Ellipsis)
}

/** 再生中の曲: ジャケット・題・歌手・進みの棒。押すと曲の小窓。曲の知らせ(NowPlaying)が無い時は、PC の文(「題 — 歌手」)をそのまま。 */
@Composable
fun MediaTile(t: DashTileDef, v: DashTileValue?, np: NowPlaying?, songAt: Long, art: ImageBitmap?, w: Float, h: Float, onOpen: () -> Unit, modifier: Modifier) {
    // 止めている間も unknown なので、「確認中」にはしない
    TileFrame(t.kind, t.title.ifBlank { t.kind }, null, chip = false, modifier, if (np == null) null else onOpen, R.string.song_open) {
        if (np == null) {
            Instead(v?.text ?: stringResource(R.string.dock_no_song), w)
            return@TileFrame
        }
        Row(Modifier.fillMaxWidth().weight(1f).padding(top = 8.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
            val side = TileFit.art(w, h)
            if (side > 0f) Cover(art, side.dp)
            Column(Modifier.weight(1f), Arrangement.spacedBy(3.dp)) {
                val size = (side * 0.17f).coerceIn(18f, 28f)
                SongText(np.title) { Text(it, fontSize = dpSp(size), lineHeight = dpSp(size * 1.33f), fontWeight = FontWeight.SemiBold, color = Palette.Text, maxLines = 2, overflow = TextOverflow.Ellipsis) }
                val sub = listOfNotNull(np.artist.ifEmpty { null }, if (np.playing) null else stringResource(R.string.now_playing_paused)).joinToString(" · ")
                if (sub.isNotEmpty()) SongText(sub) { NoteText(it, size = (size * 0.78f).coerceIn(NOTE, 20f)) }
                val pos = NowPlayingClock.position(np, songAt, rememberUptime(1_000, np.playing, np, songAt))
                NowPlayingClock.fraction(pos, np.durationMs)?.let { SongLine(it, Modifier.fillMaxWidth().padding(top = 6.dp)) }
            }
        }
    }
}
