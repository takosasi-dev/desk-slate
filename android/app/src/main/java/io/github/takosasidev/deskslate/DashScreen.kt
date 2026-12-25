// T3 ダッシュボード(画面設計書 §4.4): 地震の帯(出ている間だけ高さを持つ・閉じる)、指に付いてくるページ、幅に合わせた升目(タイルの中身は DashTiles.kt)、
// 5 秒届かないときの薄め、画面を点けたまま(FR-22)、60 秒ごとの 2dp のずらし(D-19)。
// 置きっぱなしで遠くから読む画面。状態と決まりは Connector と DashLogic が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import android.app.Activity
import android.os.SystemClock
import android.view.WindowManager
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.LongState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay

/** タイルの間。 */
private val GAP = DashGrid.GAP_DP.dp

@Composable
fun DashboardTab(ui: UiState, connector: Connector, onOpen: (DashTileDef) -> Unit, modifier: Modifier = Modifier) {
    // PC から値が来ている間だけ(切れたまま一晩点け続けない)
    if (ui.link == Link.ON) KeepScreenOn()
    // 1 秒ごとの時計(時計のタイルと「届いていない」の判定)。読む所だけが描き直しになる
    val wall = remember { mutableLongStateOf(System.currentTimeMillis()) }
    val up = remember { mutableLongStateOf(SystemClock.uptimeMillis()) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(1_000L - System.currentTimeMillis() % 1_000L)
            wall.longValue = System.currentTimeMillis()
            up.longValue = SystemClock.uptimeMillis()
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
    val at by rememberUpdatedState(ui.dashAt)
    val stale by remember { derivedStateOf { DashStale.stale(at, up.longValue) } }
    val banner = QuakeBannerView.shown(QuakeBannerView.current(ui.dashLayout, ui.dashData), ui.bannerDismissed)
    val held = remember { arrayOfNulls<QuakeBannerView>(1) }
    if (banner != null) held[0] = banner

    BoxWithConstraints(modifier) {
        // 列の数は帯の無い広さで決める(帯が出てもタイルの並びを変えず、高さだけ縮める)
        val w = maxWidth.value.toInt()
        val h = maxHeight.value.toInt()
        Column(
            Modifier.fillMaxSize()
                .offset { Drift.offset(drift).let { (x, y) -> IntOffset(x.dp.roundToPx(), y.dp.roundToPx()) } }
                .graphicsLayer { alpha = if (stale) 0.35f else 1f },
            verticalArrangement = Arrangement.spacedBy(GAP),
        ) {
            AnimatedVisibility(banner != null, enter = fadeIn(tween(180)), exit = fadeOut(tween(160))) {
                // 消える間も前の文を描く(覚えておくだけの入れ物。状態にしない)
                held[0]?.let { b -> QuakeBannerBar(b.text) { connector.dismissBanner(b.key) } }
            }
            DashPages(ui, connector, wall, w, h, onOpen, Modifier.fillMaxWidth().weight(1f))
        }
        if (stale) StaleCard(Modifier.align(Alignment.Center))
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
private fun DashPages(ui: UiState, connector: Connector, wall: LongState, w: Int, h: Int, onOpen: (DashTileDef) -> Unit, modifier: Modifier) {
    val layout = ui.dashLayout
    when {
        layout == null -> EmptyState(stringResource(R.string.dash_waiting), modifier, busy = true)
        layout.pages.isEmpty() -> EmptyState(stringResource(R.string.dash_no_pages), modifier, Glyphs.Dashboard)
        else -> {
            val ids = remember(layout) { layout.pages.map { it.id } }
            val pager = rememberPages(ids, maxOf(0, ids.indexOf(ui.dashPageId)), connector::openDashPage)
            HorizontalPager(pager, modifier, pageSpacing = GAP) { i ->
                val page = layout.pages.getOrNull(i) ?: return@HorizontalPager
                val tiles = remember(page) { page.tiles.filter { it.kind != DashKind.QUAKE_BANNER } }
                if (tiles.isEmpty()) {
                    EmptyState(stringResource(R.string.dash_no_tiles), Modifier.fillMaxSize(), Glyphs.Plus)
                } else {
                    TileGrid(tiles, ui, wall, w, h, onOpen)
                }
            }
        }
    }
}

/** 升目: 置き方は DashGrid(穴を残さず、1 画面に収まる時は高さいっぱいに広げる)。収まらなければ縦に流れる。 */
@Composable
private fun TileGrid(tiles: List<DashTileDef>, ui: UiState, wall: LongState, w: Int, h: Int, onOpen: (DashTileDef) -> Unit) {
    val cols = remember(tiles, w, h) { DashGrid.columns(tiles, w, h) }
    val placed = remember(tiles, cols) { DashGrid.place(tiles, cols) }
    val rows = maxOf(1, placed.rows)
    val data = ui.dashData
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val cw = (maxWidth - GAP * (cols - 1)) / cols
        val ch = maxOf(DashGrid.MIN_HEIGHT_DP.dp, (maxHeight - GAP * (rows - 1)) / rows)
        Box(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
            Box(Modifier.fillMaxWidth().height(ch * rows + GAP * (rows - 1))) {
                tiles.forEachIndexed { i, t ->
                    val c = placed.cells[i] ?: return@forEachIndexed
                    val tw = cw * c.w + GAP * (c.w - 1)
                    val th = ch * c.h + GAP * (c.h - 1)
                    val m = Modifier.offset((cw + GAP) * c.x, (ch + GAP) * c.y).size(tw, th)
                    // 毎秒変わる物は、それを読むタイルにだけ渡す(ほかのタイルは値が同じなら描き直さない)
                    key(t.id) {
                        val v = data?.tiles?.get(t.id)
                        val open = { onOpen(t) }
                        when (t.kind) {
                            DashKind.CLOCK -> ClockTile(t.title, wall, tw.value, th.value, m)
                            DashKind.MONITOR -> MonitorTile(t, v, data?.at, tw.value, th.value, open, m)
                            DashKind.WEATHER -> WeatherTile(t, v, tw.value, th.value, open, m)
                            DashKind.QUAKE_LIST -> QuakeTile(t, v, tw.value, th.value, open, m)
                            DashKind.MEDIA -> MediaTile(t, v, NowPlayingClock.song(ui.nowPlaying), ui.nowPlayingAt, songArt(ui), tw.value, th.value, open, m)
                            else -> ValueTile(t, v, ui.trends[t.id], tw.value, th.value, open, m)
                        }
                    }
                }
            }
        }
    }
}

/** 緊急地震速報(警報)の帯: Danger の地と上下の線、点いた灯、PC の文(取消の文もそのまま)と出どころ、右に「閉じる」。 */
@Composable
private fun QuakeBannerBar(text: String, onClose: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().semantics { liveRegion = LiveRegionMode.Assertive }
            .background(Palette.Danger.copy(alpha = 0.16f), MaterialTheme.shapes.medium)
            .border(2.dp, Palette.Danger, MaterialTheme.shapes.medium)
            .padding(horizontal = 20.dp, vertical = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(18.dp), verticalAlignment = Alignment.CenterVertically,
    ) {
        Lamp(Palette.Danger, lit = true, diameter = 24.dp, mark = LampMark.ALERT)
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(text, fontSize = 25.sp, lineHeight = 32.sp, fontWeight = FontWeight.SemiBold, color = Palette.Text)
            QuakeSource()
        }
        SecondaryButton(stringResource(R.string.btn_close), color = Palette.Danger, icon = Glyphs.Close, onClick = onClose)
    }
}

/** 5 秒届かないときの札(薄めた中身の上に、薄めずに出す)。 */
@Composable
private fun StaleCard(modifier: Modifier) {
    val shape = MaterialTheme.shapes.large
    Row(
        modifier.background(Palette.Surface, shape).border(1.dp, Palette.Warning.copy(alpha = 0.6f), shape).padding(horizontal = 24.dp, vertical = 18.dp),
        horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically,
    ) {
        StateDot(Tone.PROBLEM, size = 20.dp)
        Text(stringResource(R.string.dash_stale), style = MaterialTheme.typography.titleMedium, color = Palette.Warning)
    }
}
