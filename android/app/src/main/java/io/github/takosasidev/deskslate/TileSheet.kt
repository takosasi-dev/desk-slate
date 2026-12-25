// タイルの小窓(ダッシュボードのタイルを押すと開く): 切らない値と文、流れる値は 3 分と 30 分の折れ線(指を置くと、その時の値)と最小・平均・最大、
// 監視は理由の全文、地震は届いている全件。値は PC から毎秒届く物をそのまま出す(履歴は端末が覚えている分だけ。Trends)。
// 曲のタイルは SongSheet が受け持つ。状態と決まりは Connector と DashLogic が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.drag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** 折れ線の高さと、左の目盛りの字の幅。 */
private val CHART = 180.dp
private val SCALE = 76.dp

@Composable
fun TileSheet(ui: UiState, t: DashTileDef) {
    val v = ui.dashData?.tiles?.get(t.id)
    Column(Modifier.fillMaxWidth(), Arrangement.spacedBy(16.dp)) {
        if (DashStale.stale(ui.dashAt, rememberUptime(1_000, running = true, ui.dashAt))) {
            Text(stringResource(R.string.dash_stale), style = MaterialTheme.typography.bodyMedium, color = Palette.Warning)
        }
        when (t.kind) {
            DashKind.MONITOR -> MonitorDetail(v, ui.dashData?.at)
            DashKind.QUAKE_LIST -> QuakeDetail(v)
            DashKind.WEATHER -> WeatherDetail(v)
            else -> {
                ValueDetail(t, v)
                ui.trends[t.id]?.let { ChartDetail(t.kind, DashFormat.face(t, v).unit, it, stateColor(DashState.of(v?.state)) ?: Palette.Accent) }
            }
        }
    }
}

/** 大きな値と単位、状態の札、棒、文の全部。 */
@Composable
private fun ValueDetail(t: DashTileDef, v: DashTileValue?) {
    val why = reason(v)
    if (why != null) {
        Text(why, style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted)
        return
    }
    val state = DashState.of(v?.state)
    val accent = stateColor(state)
    val face = DashFormat.face(t, v)
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        val big = face.big
        if (big == null) {
            // 通信の 2 行と、値の無い文
            val net = t.kind == DashKind.NET
            Column(Modifier.weight(1f), Arrangement.spacedBy(4.dp)) {
                face.lines.forEach { Text(it, fontSize = 26.sp, lineHeight = 35.sp, fontFamily = if (net) FontFamily.Monospace else null, fontWeight = FontWeight.SemiBold, color = accent ?: Palette.Text) }
            }
        } else {
            Row(Modifier.weight(1f)) {
                Text(big, Modifier.alignByBaseline(), fontSize = 56.sp, lineHeight = 64.sp, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold, color = accent ?: Palette.Text)
                face.unit?.let { Text(" $it", Modifier.alignByBaseline(), fontSize = 28.sp, color = Palette.TextMuted) }
            }
        }
        accent?.let { StateChip(it, state) }
    }
    face.meter?.let { Bar(it, accent ?: Palette.Accent) }
    if (face.big != null && face.lines.isNotEmpty()) Lines(face.lines)
}

/** 折れ線と、範囲の切り替え、最小・平均・最大。 */
@Composable
private fun ChartDetail(kind: String, unit: String?, trend: Trend, color: Color) {
    // 3 分たまるまでは 3 分の方を先に見せる(30 分の方は、右の端に少しあるだけになる)
    var long by rememberSaveable { mutableIntStateOf(if (trend.mean.size > Trends.KEEP / Trend.STEP) 1 else 0) }
    // 指でなぞる間は毎フレーム描き直すので、値が届くまで数え直さない
    val view = remember(trend, long) { trend.view(long == 1) }
    val stats = remember(view) { view.stats() }
    val top = remember(view) { Trends.top(kind, view.high) }
    val low = Trends.RANGES.getValue(kind).first
    var finger by remember(long) { mutableStateOf<Float?>(null) }
    val mark = finger?.let { view.at(it) }
    Column(Modifier.fillMaxWidth(), Arrangement.spacedBy(10.dp)) {
        Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
            // 切り替えの鍵の幅は、右の字に譲らない
            Row { Segments(listOf(null to stringResource(R.string.dash_range, 3), null to stringResource(R.string.dash_range, 30)), long) { long = it } }
            // 指を置いている間だけ、その時の値(2 段で鍵の高さに収まるので、下の折れ線は動かない)
            if (mark != null) {
                val ago = view.ago(mark)
                Column(Modifier.weight(1f)) {
                    FitLine(if (view.step == 1) stringResource(R.string.dash_ago_seconds, ago) else stringResource(R.string.dash_ago_minutes, ago / 60, ago % 60), 14f, Palette.TextMuted)
                    FitLine(view.line[mark].takeIf { !it.isNaN() }?.let { DashFormat.amount(kind, unit, it) } ?: DashFormat.NONE, 20f, Palette.Text, mono = true)
                }
            } else if (kind == DashKind.NET) {
                Box(Modifier.weight(1f)) { FitLine(stringResource(R.string.dash_net_sum), 14f, Palette.TextMuted) }
            }
        }
        // 目盛りの字は飾り。読み上げには下の最小・平均・最大がある
        Row(Modifier.fillMaxWidth().height(CHART).clearAndSetSemantics {}, Arrangement.spacedBy(10.dp)) {
            Column(Modifier.width(SCALE).fillMaxHeight(), Arrangement.SpaceBetween, Alignment.End) {
                for (y in listOf(top, (top + low) / 2, low)) Mark(DashFormat.amount(kind, unit, y))
            }
            Spark(
                kind, view, color,
                Modifier.weight(1f).fillMaxHeight().pointerInput(long) {
                    awaitEachGesture {
                        val down = awaitFirstDown()
                        down.consume()
                        finger = down.position.x / size.width
                        try {
                            drag(down.id) {
                                it.consume()
                                finger = it.position.x / size.width
                            }
                        } finally {
                            finger = null
                        }
                    }
                },
                mark,
            )
        }
        Row(Modifier.fillMaxWidth().clearAndSetSemantics {}) {
            Spacer(Modifier.width(SCALE + 10.dp))
            Mark(stringResource(R.string.dash_range_from, if (long == 1) 30 else 3), mono = false)
            Spacer(Modifier.weight(1f))
            Mark(stringResource(R.string.dash_now), mono = false)
        }
        if (stats == null) {
            Text(stringResource(R.string.dash_no_history), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted)
        } else {
            val names = listOf(stringResource(R.string.dash_min), stringResource(R.string.dash_mean), stringResource(R.string.dash_max))
            val amounts = stats.toList().map { DashFormat.amount(kind, unit, it) }
            // 3 つを同じ大きさにする(一番長い物が入る大きさ)
            val units = amounts.maxOf { Fit.units(it) }
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(12.dp)) {
                names.forEachIndexed { i, name ->
                    Column(Modifier.weight(1f), Arrangement.spacedBy(2.dp)) {
                        Text(name, style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted, maxLines = 1)
                        FitLine(amounts[i], 20f, Palette.Text, mono = true, units)
                    }
                }
            }
        }
    }
}

/** 1 行の字(普段は [sp] の大きさ)。入らない幅なら、切らずに縮める。[units] は一緒に並ぶ物の中で一番長い字の幅(Fit.units)。 */
@Composable
private fun FitLine(text: String, sp: Float, color: Color, mono: Boolean = false, units: Float = Fit.units(text)) {
    BoxWithConstraints {
        val size = Fit.size(units, maxWidth.value, sp * LocalDensity.current.fontScale)
        Text(
            text, fontSize = dpSp(size), lineHeight = dpSp(size * 1.35f), fontFamily = if (mono) FontFamily.Monospace else null,
            fontWeight = if (mono) FontWeight.SemiBold else null, color = color, maxLines = 1, softWrap = false,
        )
    }
}

@Composable
private fun Mark(text: String, mono: Boolean = true) {
    Text(text, fontSize = dpSp(12f), lineHeight = dpSp(14f), fontFamily = if (mono) FontFamily.Monospace else null, color = Palette.TextMuted, maxLines = 1, softWrap = false)
}

/** 監視: 灯と状態、続いている長さか変わった時刻、理由の全部。 */
@Composable
private fun MonitorDetail(v: DashTileValue?, at: String?) {
    val state = DashState.of(v?.state)
    val lines = DashFormat.lines(v?.text)
    val (tone, ink) = monitorLook(state)
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
        MonitorLamp(tone, ink, 32.dp)
        Text(lines.firstOrNull() ?: DashFormat.NONE, fontSize = 34.sp, lineHeight = 42.sp, fontWeight = FontWeight.SemiBold, color = ink)
    }
    Lines(listOfNotNull(sinceText(v?.since, state, at)) + lines.drop(1))
}

/** 直近の地震: 届いている全件。 */
@Composable
private fun QuakeDetail(v: DashTileValue?) {
    val why = reason(v)
    val lines = DashFormat.lines(v?.text)
    if (why != null || lines.isEmpty()) {
        Text(why ?: DashFormat.NONE, style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted)
    } else {
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val wide = maxWidth >= 420.dp
            Column(verticalArrangement = Arrangement.spacedBy(if (wide) 10.dp else 14.dp)) {
                lines.forEachIndexed { i, line -> QuakeRow.parse(line)?.let { QuakeLine(it, first = i == 0, wide) } ?: Text(line, style = MaterialTheme.typography.bodyMedium, color = Palette.Text) }
            }
        }
    }
    QuakeSource(lines = 3)
}

@Composable
private fun Lines(lines: List<String>) {
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { lines.forEach { Text(it, style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted) } }
}
