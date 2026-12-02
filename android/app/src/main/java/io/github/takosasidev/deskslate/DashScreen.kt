// T3 ダッシュボード(画面設計書 §4.4): 地震の帯(出ている間だけ高さを持つ・閉じる)、ページの切り替え(なぞると「<」「>」)、幅に合わせた
// 升目のタイル(種類ごとの見せ方と state の枠・札)、5 秒届かないときの薄め、画面を点けたまま(FR-22)、60 秒ごとの 2dp のずらし(D-19)。
// 置きっぱなしで遠くから読むので値は等幅の大きな字、地は暗いまま光る面を広く取らない。状態と決まりは Connector と DashLogic が持つ。
package io.github.takosasidev.deskslate

import android.app.Activity
import android.os.SystemClock
import android.view.WindowManager
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** タイルの間と最低の高さ、ページを変えるなぞりの長さ。 */
private val GAP = DashGrid.GAP_DP.dp
private val TILE_MIN_H = 176.dp
private val SWIPE = 64.dp

/**
 * 大きな値の字(等幅)。最小幅の升(220dp − 左右の余白 32dp = 188dp)に収まる大きさ: 等幅は 1 字およそ 0.6em なので、
 * 56sp で 5 字(時計の HH:mm、ファンの 4 桁と rpm)、26sp で 11 字(「↑ 12.3 MB/s」)まで。
 */
private val BIG = 56.sp
private val MID = 26.sp
private val TILE_PAD_H = 16.dp

@Composable
fun DashboardTab(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    KeepScreenOn()
    // 1 秒ごとの時計(時計のタイルと「届いていない」の判定)。常に動くのはこれだけ
    var wall by remember { mutableLongStateOf(System.currentTimeMillis()) }
    var up by remember { mutableLongStateOf(SystemClock.uptimeMillis()) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(1_000L - System.currentTimeMillis() % 1_000L)
            wall = System.currentTimeMillis()
            up = SystemClock.uptimeMillis()
        }
    }
    // 焼き付きを避けるずらし: 値を変えるだけ(動かさない)。読むのは配置の時だけで、組み直しを起こさない
    var drift by remember { mutableLongStateOf(0L) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(Drift.PERIOD_MS)
            drift++
        }
    }
    val stale = DashStale.stale(ui.dashAt, up)
    val banner = QuakeBannerView.shown(QuakeBannerView.current(ui.dashLayout, ui.dashData), ui.bannerDismissed)
    val held = remember { arrayOfNulls<QuakeBannerView>(1) }
    if (banner != null) held[0] = banner

    // ずらしの分だけ周りを空けて、端が切れないようにする
    Box(modifier.padding(Drift.STEP_DP.dp)) {
        Column(
            Modifier.fillMaxSize()
                .offset { Drift.offset(drift).let { (x, y) -> IntOffset(x.dp.roundToPx(), y.dp.roundToPx()) } }
                .graphicsLayer { alpha = if (stale) 0.35f else 1f },
            verticalArrangement = Arrangement.spacedBy(GAP),
        ) {
            AnimatedVisibility(
                visible = banner != null,
                enter = expandVertically(tween(180)) + fadeIn(tween(180)),
                exit = shrinkVertically(tween(160)) + fadeOut(tween(160)),
            ) {
                // 消える間も前の文を描く(覚えておくだけの入れ物。状態にしない)
                held[0]?.let { b -> QuakeBannerBar(b.text) { connector.dismissBanner(b.key) } }
            }
            DashBody(ui, connector, wall, Modifier.fillMaxWidth().weight(1f))
        }
        if (stale) {
            StaleCard(Modifier.align(Alignment.Center))
        }
    }
}

/** タブを出している間だけ画面を点けたままにする(FR-22)。 */
@Composable
private fun KeepScreenOn() {
    val window = (LocalContext.current as? Activity)?.window
    DisposableEffect(window) {
        window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }
}

@Composable
private fun DashBody(ui: UiState, connector: Connector, wall: Long, modifier: Modifier) {
    val layout = ui.dashLayout
    when {
        layout == null -> Centered(modifier) {
            StateDot(Tone.BUSY, size = 20.dp)
            Note(stringResource(R.string.dash_waiting))
        }
        layout.pages.isEmpty() -> Centered(modifier) {
            GlyphBadge(Glyphs.Dashboard, Palette.TextMuted)
            Note(stringResource(R.string.dash_no_pages))
        }
        else -> {
            val page = layout.page(ui.dashPageId) ?: layout.pages.first()
            val index = layout.pages.indexOf(page)
            Column(
                modifier.pointerInput(Unit) {
                    // 左右になぞる: 指を離した時に SWIPE を超えていれば 1 ページ動く
                    var total = 0f
                    detectHorizontalDragGestures(
                        onDragStart = { total = 0f },
                        onDragEnd = {
                            if (total <= -SWIPE.toPx()) connector.stepDashPage(1) else if (total >= SWIPE.toPx()) connector.stepDashPage(-1)
                        },
                        onHorizontalDrag = { change, dx ->
                            change.consume()
                            total += dx
                        },
                    )
                },
                verticalArrangement = Arrangement.spacedBy(GAP),
            ) {
                // ページが 1 つなら見出しを出さず、タイルに場所を譲る
                if (layout.pages.size > 1) PageHeader(page.name, index, layout.pages.size, connector)
                val tiles = page.tiles.filter { it.kind != DashKind.QUAKE_BANNER }
                if (tiles.isEmpty()) {
                    Centered(Modifier.fillMaxWidth().weight(1f)) {
                        GlyphBadge(Glyphs.Plus, Palette.TextMuted)
                        Note(stringResource(R.string.dash_no_tiles))
                    }
                } else {
                    TileGrid(tiles, ui.dashData, wall, Modifier.fillMaxWidth().weight(1f))
                }
            }
        }
    }
}

@Composable
private fun Centered(modifier: Modifier, content: @Composable () -> Unit) {
    Box(modifier, contentAlignment = Alignment.Center) {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) { content() }
    }
}

@Composable
private fun Note(text: String) {
    Text(
        text, style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center,
        modifier = Modifier.widthIn(max = 560.dp).padding(horizontal = 24.dp),
    )
}

/** 見出しの行: 「<」ページの名前と「2 / 5」(等幅)「>」。 */
@Composable
private fun PageHeader(name: String, index: Int, count: Int, connector: Connector) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        GlyphKey(Glyphs.Back, stringResource(R.string.panel_prev), enabled = index > 0) { connector.stepDashPage(-1) }
        Column(Modifier.weight(1f).padding(horizontal = 20.dp)) {
            Text(name, style = MaterialTheme.typography.headlineSmall, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(
                stringResource(R.string.panel_page_count, index + 1, count),
                style = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace), color = Palette.TextMuted,
            )
        }
        GlyphKey(Glyphs.Forward, stringResource(R.string.panel_next), enabled = index < count - 1) { connector.stepDashPage(1) }
    }
}

/** 升目: 幅から列の数を決め、横に何列使うかに合わせて幅を割る(行どうしの縦の線がそろう)。入りきらなければ縦にスクロール。 */
@Composable
private fun TileGrid(tiles: List<DashTileDef>, data: DashData?, wall: Long, modifier: Modifier) {
    BoxWithConstraints(modifier) {
        val cols = DashGrid.columns(maxWidth.value)
        val cell = (maxWidth - GAP * (cols - 1)) / cols
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(GAP)) {
            DashGrid.rows(tiles, cols).forEach { row ->
                Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(GAP)) {
                    row.forEach { t ->
                        val span = DashGrid.span(t.kind, cols)
                        val m = Modifier.width(cell * span + GAP * (span - 1)).fillMaxHeight()
                        // 毎秒変わる物(時計・PC の時刻)は、それを読むタイルにだけ渡す(ほかのタイルは値が同じなら描き直さない)
                        when (t.kind) {
                            DashKind.CLOCK -> ClockTile(t.title, wall, m)
                            DashKind.MONITOR -> DashTile(t, data?.tiles?.get(t.id), data?.at, m)
                            else -> DashTile(t, data?.tiles?.get(t.id), null, m)
                        }
                    }
                }
            }
        }
    }
}

/** タイルの入れ物: 見出しと(warn・bad なら)札。warn・bad は枠を太く色つきに(色だけでなく札の文字でも分ける)。 */
@Composable
private fun TileFrame(title: String, state: DashState?, chip: Boolean, modifier: Modifier, content: @Composable ColumnScope.() -> Unit) {
    val accent = stateColor(state)
    val shape = MaterialTheme.shapes.large
    Column(
        modifier.heightIn(min = TILE_MIN_H)
            .background(Palette.Surface, shape)
            .border(if (accent != null) 3.dp else 1.dp, accent ?: Palette.Border, shape)
            .padding(horizontal = TILE_PAD_H, vertical = 16.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Row(Modifier.fillMaxWidth().heightIn(min = 28.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(
                title, style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted,
                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
            )
            if (chip && accent != null) StateChip(accent, if (state == DashState.BAD) R.string.dash_bad else R.string.dash_warn)
        }
        content()
    }
}

private fun stateColor(state: DashState?): Color? = when (state) {
    DashState.WARN -> Palette.Warning
    DashState.BAD -> Palette.Danger
    else -> null
}

/** 「注意」「異常」の札: 点いた灯と文字。 */
@Composable
private fun StateChip(color: Color, label: Int) {
    Row(
        Modifier.background(color.copy(alpha = 0.14f), MaterialTheme.shapes.small).padding(horizontal = 10.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Lamp(color, lit = true, diameter = 12.dp)
        Spacer(Modifier.width(8.dp))
        Text(stringResource(label), style = MaterialTheme.typography.labelLarge, color = color)
    }
}

/** 時計: 端末の時計で 1 秒ごと(PC の値を使わない。§10)。 */
@Composable
private fun ClockTile(title: String, wall: Long, modifier: Modifier) {
    val hm = remember { SimpleDateFormat("HH:mm", Locale.ROOT) }
    val ss = remember { SimpleDateFormat("ss", Locale.ROOT) }
    val day = remember { SimpleDateFormat("M/d E", Locale.getDefault()) }
    val d = Date(wall)
    TileFrame(title, null, chip = false, modifier) {
        Spacer(Modifier.weight(1f))
        Text(hm.format(d), fontSize = BIG, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold, color = Palette.Text, maxLines = 1)
        // 秒は時刻の横に置くと最小幅の升からはみ出すので、日付の行の右端に
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text(day.format(d), fontSize = 22.sp, color = Palette.TextMuted, maxLines = 1, modifier = Modifier.weight(1f))
            Text(ss.format(d), fontSize = 22.sp, fontFamily = FontFamily.Monospace, color = Palette.TextMuted.copy(alpha = 0.7f), maxLines = 1)
        }
    }
}

/** 値のタイル。[at] は監視だけに渡す DashData の時刻(経過時間を PC の時計どうしで出す)。 */
@Composable
private fun DashTile(tile: DashTileDef, v: DashTileValue?, at: String?, modifier: Modifier) {
    val state = DashState.of(v?.state)
    val title = tile.title.ifBlank { tile.kind }
    // 監視は文の 1 行目が「正常」「異常」なので札を重ねない
    TileFrame(title, state, chip = tile.kind != DashKind.MONITOR, modifier) {
        when {
            // 再生中の曲は止めている間も unknown なので、文(題)をそのまま出す(「確認中」にしない)
            v != null && state == DashState.UNKNOWN && tile.kind != DashKind.MEDIA -> Muted(stringResource(R.string.dash_checking), MID)
            v != null && state == DashState.UNAVAILABLE -> {
                // 値の所に理由(「センサーの取得が無効です」「受信できていません」など)
                Spacer(Modifier.weight(1f))
                Text(v.text ?: stringResource(R.string.dash_unavailable), style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted)
                Spacer(Modifier.weight(1f))
            }
            tile.kind == DashKind.MONITOR -> MonitorBody(v, state, at)
            tile.kind == DashKind.QUAKE_LIST -> QuakeLines(DashFormat.lines(v?.text))
            else -> FaceBody(tile.kind, DashFormat.face(tile, v), stateColor(state))
        }
        if (tile.kind == DashKind.QUAKE_LIST) SourceNote()
    }
}

@Composable
private fun ColumnScope.Muted(text: String, size: TextUnit) {
    Spacer(Modifier.weight(1f))
    Text(text, fontSize = size, color = Palette.TextMuted, maxLines = 1)
    Spacer(Modifier.weight(1f))
}

/** 大きな値と単位、下の行、メーター。 */
@Composable
private fun ColumnScope.FaceBody(kind: String, f: TileFace, accent: Color?) {
    Spacer(Modifier.weight(1f))
    f.big?.let { big ->
        Row(verticalAlignment = Alignment.Bottom) {
            Text(big, fontSize = BIG, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold, color = accent ?: Palette.Text, maxLines = 1)
            f.unit?.let {
                Spacer(Modifier.width(6.dp))
                Text(it, fontSize = 24.sp, color = Palette.TextMuted, maxLines = 1, modifier = Modifier.padding(bottom = 8.dp))
            }
        }
    }
    // 値の無い種類(net・再生中の曲)は行が主役(数の net だけ等幅)
    val primary = f.big == null && (kind == DashKind.NET || kind == DashKind.MEDIA)
    f.lines.forEach {
        Text(
            it, fontSize = if (primary) MID else 20.sp, fontFamily = if (primary && kind == DashKind.NET) FontFamily.Monospace else null,
            color = if (primary) Palette.Text else Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis,
        )
    }
    f.meter?.let { Meter(it, accent ?: Palette.Accent) }
}

/** 細いメーター(暗い溝に値の分だけ色)。 */
@Composable
private fun Meter(fraction: Float, color: Color) {
    Canvas(Modifier.fillMaxWidth().padding(top = 4.dp).height(8.dp)) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(Palette.Bg, cornerRadius = r)
        drawRoundRect(Palette.Border, cornerRadius = r, style = Stroke(1.dp.toPx()))
        if (fraction > 0f) drawRoundRect(color.copy(alpha = 0.85f), Offset.Zero, Size(size.width * fraction, size.height), r)
    }
}

/** 監視: 「正常」「異常」「不明」と、正常ならその長さ、異常なら変わった時刻、2 行目に理由。 */
@Composable
private fun ColumnScope.MonitorBody(v: DashTileValue?, state: DashState?, at: String?) {
    val lines = DashFormat.lines(v?.text)
    Spacer(Modifier.weight(1f))
    Row(verticalAlignment = Alignment.Bottom) {
        Text(
            lines.firstOrNull() ?: DashFormat.NONE, fontSize = 40.sp, fontWeight = FontWeight.SemiBold, maxLines = 1,
            color = when (state) {
                DashState.OK -> Palette.Accent
                DashState.BAD -> Palette.Danger
                DashState.WARN -> Palette.Warning
                else -> Palette.TextMuted
            },
        )
        sinceText(v?.since, state, at)?.let {
            Spacer(Modifier.width(16.dp))
            Text(it, fontSize = 22.sp, fontFamily = FontFamily.Monospace, color = Palette.TextMuted, maxLines = 1, modifier = Modifier.padding(bottom = 6.dp))
        }
    }
    lines.drop(1).forEach {
        Text(it, fontSize = 20.sp, fontFamily = FontFamily.Monospace, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
    Spacer(Modifier.weight(1f))
}

/** 正常は経過時間(PC の時計どうしの差。§10)、異常は変わった時刻。 */
@Composable
private fun sinceText(since: String?, state: DashState?, at: String?): String? = when (state) {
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

/** 直近の地震(新しい順の 5 行。1 行目を明るく)。 */
@Composable
private fun ColumnScope.QuakeLines(lines: List<String>) {
    if (lines.isEmpty()) {
        Muted(DashFormat.NONE, MID)
        return
    }
    lines.forEachIndexed { i, l ->
        Text(
            l, fontSize = if (i == 0) 22.sp else 19.sp, color = if (i == 0) Palette.Text else Palette.TextMuted,
            maxLines = 1, overflow = TextOverflow.Ellipsis,
        )
    }
    Spacer(Modifier.weight(1f))
}

/** 地震の情報の出どころ(§9.7・§8.5)。 */
@Composable
private fun SourceNote() {
    Text(stringResource(R.string.dash_quake_source), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted.copy(alpha = 0.8f), maxLines = 2)
}

/** 緊急地震速報(警報)の帯: Danger の地と上下の線、点いた灯、PC の文(取消の文もそのまま)と出どころ、右に「閉じる」。 */
@Composable
private fun QuakeBannerBar(text: String, onClose: () -> Unit) {
    Row(
        Modifier.fillMaxWidth()
            .background(Palette.Danger.copy(alpha = 0.16f), MaterialTheme.shapes.medium)
            .border(2.dp, Palette.Danger, MaterialTheme.shapes.medium)
            .padding(horizontal = 20.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Lamp(Palette.Danger, lit = true, diameter = 24.dp, mark = LampMark.ALERT)
        Spacer(Modifier.width(20.dp))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(text, fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = Palette.Text)
            SourceNote()
        }
        Spacer(Modifier.width(16.dp))
        SecondaryButton(stringResource(R.string.btn_close), color = Palette.Danger, icon = Glyphs.Close, onClick = onClose)
    }
}

/** 5 秒届かないときの札(薄めた中身の上に、薄めずに出す)。 */
@Composable
private fun StaleCard(modifier: Modifier) {
    val shape = MaterialTheme.shapes.large
    Row(
        modifier.background(Palette.Surface, shape).border(1.dp, Palette.Warning.copy(alpha = 0.6f), shape).padding(horizontal = 24.dp, vertical = 18.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        StateDot(Tone.PROBLEM, size = 20.dp)
        Spacer(Modifier.width(16.dp))
        Text(stringResource(R.string.dash_stale), style = MaterialTheme.typography.titleMedium, color = Palette.Warning)
    }
}
