// T1 パネル(画面設計書 §4.2): 指に付いてくるページ、行と列の升に厚みのあるボタン(8 色・記号 48 個・ラベルの下に PC から届いた値。hold のボタンは
// 押している間だけ効き、右上に印)、押した結果(成功は隅の印と縁の光、失敗と応答なしは理由を重ねる)。下に曲と全体の音量の台(DockBar.kt)。非常停止の間は押せない(薄くするのは Shell)。
// 中身の大きさは升の大きさから決める(KeyFit)。状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay

/** 升の間。 */
private val GAP = 12.dp

/** 返事がこれより長引いたら、右上に途中の灯を出す(ふつうは数十 ms で返る)。 */
private const val SLOW_MS = 250L

/** これより低い時(横向きのスマートフォンなど)は、台を 1 段にして、ボタンに高さを譲る。 */
private val LOW = 340.dp

@Composable
fun PanelTab(ui: UiState, connector: Connector, onSong: () -> Unit, modifier: Modifier = Modifier) {
    BoxWithConstraints(modifier) {
        val low = maxHeight < LOW
        Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(GAP)) {
            PanelPages(ui, connector, Modifier.fillMaxWidth().weight(1f))
            // 曲が止まっても高さを変えない(ボタンの位置が動いて押し間違えないように)
            if (ui.nowPlayingBand) DockBar(ui, connector, onSong, low, Modifier.fillMaxWidth())
        }
    }
}

/** 上の 1 行の道具: ページの札と、「自動」(前面のアプリに合わせて切り替える。A5 と同じ設定)。 */
@Composable
fun RowScope.PanelTools(layout: PanelLayout, pageId: String?, auto: Boolean, connector: Connector) {
    PageChips(layout.pages.map { it.name }, layout.pages.indexOfFirst { it.id == pageId }, Modifier.weight(1f)) { connector.openPage(layout.pages[it].id) }
    val desc = stringResource(R.string.settings_auto_page)
    BarKey(Modifier.semantics { contentDescription = desc }, toggled = auto, onClick = { connector.setAutoPage(!auto) }) {
        Lamp(if (auto) Palette.Accent else Palette.TextMuted, lit = auto, diameter = 12.dp)
        BarText(stringResource(R.string.panel_auto), color = if (auto) Palette.Text else Palette.TextMuted)
    }
}

@Composable
private fun PanelPages(ui: UiState, connector: Connector, modifier: Modifier) {
    val layout = ui.layout
    when {
        layout == null -> EmptyState(stringResource(R.string.panel_waiting), modifier, busy = true)
        layout.pages.isEmpty() -> EmptyState(stringResource(R.string.panel_no_pages), modifier, Glyphs.Panel)
        else -> {
            val ids = remember(layout) { layout.pages.map { it.id } }
            val pager = rememberPages(ids, maxOf(0, ids.indexOf(ui.pageId)), connector::openPage)
            BoxWithConstraints(modifier) {
                val w = maxWidth
                val h = maxHeight
                HorizontalPager(pager, Modifier.fillMaxSize(), pageSpacing = GAP, beyondViewportPageCount = 1) { i ->
                    val p = layout.pages.getOrNull(i) ?: return@HorizontalPager
                    if (p.buttons.isEmpty()) {
                        EmptyState(stringResource(R.string.panel_no_buttons), Modifier.fillMaxSize(), Glyphs.Plus)
                    } else {
                        val fit = remember(p.rows, p.cols, w, h) {
                            KeyFit.of(((w - GAP * (p.cols - 1)) / p.cols).value, ((h - GAP * (p.rows - 1)) / p.rows).value)
                        }
                        ButtonGrid(
                            p, fit, ui.overlays, ui.waiting, ui.live, ui.lit, ui.buttonArt, ui.holding, enabled = ui.usable,
                            onPress = { connector.press(it) }, onLong = { connector.press(it, long = true) }, onHoldDown = connector::holdDown, onHoldUp = connector::holdUp,
                        )
                    }
                }
            }
        }
    }
}

/** 行と列の升。空の升はうっすら(押しても何も起きない)。hold のボタンは触れた時と離れた時を、ほかは離した時の 1 回を(long のボタンは長く押した時も 1 回)送る。 */
@Composable
private fun ButtonGrid(
    page: PanelPage,
    fit: KeyFit,
    overlays: Map<String, Overlay>,
    waiting: Set<String>,
    live: Map<String, String>,
    lit: Set<String>,
    arts: Map<String, ImageBitmap>,
    holding: String?,
    enabled: Boolean,
    onPress: (String) -> Unit,
    onLong: (String) -> Unit,
    onHoldDown: (String) -> Unit,
    onHoldUp: (String) -> Unit,
) {
    val at = remember(page) { page.buttons.associateBy { it.row to it.col } }
    Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(GAP)) {
        for (r in 0 until page.rows) {
            Row(Modifier.fillMaxWidth().weight(1f), horizontalArrangement = Arrangement.spacedBy(GAP)) {
                for (c in 0 until page.cols) {
                    val cell = Modifier.weight(1f).fillMaxSize()
                    val b = at[r to c]
                    if (b == null) {
                        Box(cell.padding(bottom = 4.dp).border(1.dp, Palette.Border.copy(alpha = 0.28f), MaterialTheme.shapes.medium))
                    } else {
                        // ID で分ける: 並びが変わって同じ升に別のボタンが来たら、前のボタンの押したままを離す(鍵を作り直す)
                        key(b.id) {
                            val look = buttonFace(b, b.id in lit)
                            PanelButtonCell(
                                b, look, fit, look.art?.let { arts[it] }, overlays[b.id], b.id in waiting, Live.text(live, b.id),
                                enabled, holding == b.id, cell,
                                onClick = { onPress(b.id) }, onLong = { onLong(b.id) }, onHoldDown = { onHoldDown(b.id) }, onHoldUp = { onHoldUp(b.id) },
                            )
                        }
                    }
                }
            }
        }
    }
}

/**
 * 1 つのボタン: 色の鍵に記号とラベル、値(ButtonLive)が届いていればその下に小さく等幅で。
 * hold のボタンは押している間([holding])沈んだままで、右上に小さな下向きの印を付ける。long のボタンは右上に点の並びの印。
 * 点いている([ButtonFace.lit])ボタンは On* の見た目で、面を濃く・枠を太くし、左上に灯を付ける(色だけに頼らない)。絵の印([ButtonFace.art])があるボタンは
 * 記号の場所に絵を出す。印があって絵が届いていなければ記号なし。
 */
@Composable
private fun PanelButtonCell(
    b: PanelButton,
    look: ButtonFace,
    fit: KeyFit,
    art: ImageBitmap?,
    overlay: Overlay?,
    waiting: Boolean,
    value: String?,
    enabled: Boolean,
    holding: Boolean,
    modifier: Modifier,
    onClick: () -> Unit,
    onLong: () -> Unit,
    onHoldDown: () -> Unit,
    onHoldUp: () -> Unit,
) {
    val color = Palette.key(look.color)
    val ink = if (look.lit) Palette.Text else color
    val face: @Composable () -> Unit = { KeyFace(look.label, value, if (look.art != null) null else Glyphs.icon(look.icon), art, fit, ink) }
    val litDesc = stringResource(R.string.panel_lit_state)
    // 名前の無いボタンも、読み上げで見分けられるように
    val nameless = if (look.label.isBlank()) stringResource(R.string.panel_button_at, b.row + 1, b.col + 1) else null
    val key = Modifier.fillMaxSize().semantics {
        if (look.lit) stateDescription = litDesc
        nameless?.let { contentDescription = it }
    }
    Box(modifier) {
        if (b.hold) {
            TintedHoldKey(
                color, sunk = holding, stateDescription = stringResource(R.string.panel_hold_state), modifier = key,
                lit = look.lit, enabled = enabled, onDown = onHoldDown, onUp = onHoldUp,
            ) {
                Marked(Glyphs.Down, 14.dp, ink, face)
            }
        } else if (b.long) {
            TintedKey(color, key, lit = look.lit, enabled = enabled, onClick = onClick, longLabel = stringResource(R.string.panel_long_label), onLongClick = onLong) {
                Marked(Glyphs.Dots, 22.dp, ink, face)
            }
        } else {
            TintedKey(color, key, lit = look.lit, enabled = enabled, onClick = onClick, content = face)
        }
        if (look.lit) Lamp(color, lit = true, diameter = 10.dp, modifier = Modifier.align(Alignment.TopStart).padding(11.dp))
        if (waiting) SlowLamp()
        ResultLayer(overlay, fit)
    }
}

/** 鍵の面の右上に、押し方の違いの小さな印を付ける。 */
@Composable
private fun Marked(mark: ImageVector, size: Dp, ink: Color, face: @Composable () -> Unit) {
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        face()
        Icon(mark, contentDescription = null, tint = ink, modifier = Modifier.align(Alignment.TopEnd).padding(top = 13.dp - size / 2).size(size))
    }
}

/**
 * 鍵の面の中身。大きさは升から決めた物(端末の文字の大きさの設定では変えない)。ラベルも値も無ければ、記号か絵を大きく出す。
 * 記号の下に字が入らない低い升では、記号の右に字を置く。
 */
@Composable
private fun KeyFace(label: String, value: String?, glyph: ImageVector?, art: ImageBitmap?, fit: KeyFit, ink: Color) {
    val alone = label.isBlank() && value == null
    val icon: @Composable (Dp) -> Unit = { side ->
        if (art != null) Image(art, contentDescription = null, modifier = Modifier.size(side))
        else if (glyph != null) Icon(glyph, contentDescription = null, tint = ink, modifier = Modifier.size(side))
    }
    if (value == null && label.isNotBlank() && (art != null || glyph != null) && fit.icon + fit.gap + fit.label * KeyFit.LINE > fit.room) {
        val side = minOf(fit.icon, fit.room)
        val one = Fit.size(Fit.units(label), fit.inner - side - fit.gap, minOf(fit.label, fit.room / KeyFit.LINE))
        val size = maxOf(KeyFit.MIN_LABEL, one)
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(fit.gap.dp)) {
            icon(side.dp)
            Text(
                label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold, color = Palette.Text,
                maxLines = if (one < size && fit.room >= 2 * size * KeyFit.LINE) 2 else 1, overflow = TextOverflow.Ellipsis,
            )
        }
        return
    }
    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(fit.gap.dp, Alignment.CenterVertically)) {
        if (value == null || fit.iconWithValue) icon((if (!alone) fit.icon else if (art != null) fit.alone(art.width) else fit.alone()).dp)
        if (label.isNotBlank()) {
            val lines = if (value == null) fit.lines else 1
            val size = remember(label, fit, lines) { fit.labelFor(label, lines) }
            Text(
                label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold,
                color = Palette.Text, textAlign = TextAlign.Center, maxLines = lines, overflow = TextOverflow.Ellipsis,
            )
        }
        value?.let {
            Text(
                it, fontSize = dpSp(fit.value), lineHeight = dpSp(fit.value * KeyFit.LINE), fontFamily = FontFamily.Monospace,
                color = Palette.Text.copy(alpha = 0.82f), textAlign = TextAlign.Center, maxLines = 1, overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/** 返事が長引いている間の、右上の途中の灯。 */
@Composable
private fun BoxScope.SlowLamp() {
    var slow by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        delay(SLOW_MS)
        slow = true
    }
    if (slow) Lamp(Palette.Connecting, lit = true, diameter = 12.dp, pulse = true, modifier = Modifier.align(Alignment.TopEnd).padding(11.dp))
}

/** 押した結果(出る・消えるは 120ms。消える間も前の結果を描く)。 */
@Composable
private fun BoxScope.ResultLayer(overlay: Overlay?, fit: KeyFit) {
    val alpha = animateFloatAsState(if (overlay != null) 1f else 0f, tween(120), label = "result")
    val held = remember { arrayOfNulls<Overlay>(1) }
    if (overlay != null) held[0] = overlay
    val visible by remember { derivedStateOf { alpha.value > 0f } }
    val o = held[0]
    if (o == null || (overlay == null && !visible)) return
    Box(Modifier.matchParentSize().graphicsLayer { this.alpha = alpha.value }) { if (o.ok) SuccessMark() else ResultCover(o, fit) }
}

/** 成功: ラベルを隠さずに、縁の光と右上の印だけ。 */
@Composable
private fun BoxScope.SuccessMark() {
    val desc = stringResource(R.string.result_ok)
    Box(Modifier.matchParentSize().padding(bottom = 4.dp).border(2.dp, Palette.Accent, MaterialTheme.shapes.medium))
    Lamp(
        Palette.Accent, lit = true, diameter = 20.dp, mark = LampMark.CHECK,
        modifier = Modifier.align(Alignment.TopEnd).padding(8.dp).semantics {
            contentDescription = desc
            liveRegion = LiveRegionMode.Polite
        },
    )
}

/** 失敗と応答なし: 鍵の面を暗い窓で覆い、灯(色と形)と理由。 */
@Composable
private fun ResultCover(o: Overlay, fit: KeyFit) {
    val tone = overlayTone(o)
    val t = overlayText(o)
    val label = stringResource(t.id, *t.args)
    val size = remember(label, fit) { fit.result(label) }
    Column(
        Modifier.fillMaxSize().padding(bottom = 4.dp) // 鍵の厚みの分を避ける
            .background(Palette.Bg, MaterialTheme.shapes.medium) // 透けると下のラベルが結果の文と重なって読みにくい
            .border(1.dp, toneColor(tone).copy(alpha = 0.6f), MaterialTheme.shapes.medium)
            .padding(6.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(ResultFit.GAP.dp, Alignment.CenterVertically),
    ) {
        if (size.lamp > 0f) StateDot(tone, size = size.lamp.dp)
        Text(
            label, fontSize = dpSp(size.text), lineHeight = dpSp(size.text * KeyFit.LINE), fontWeight = FontWeight.SemiBold,
            color = if (tone == Tone.IDLE) Palette.Text else toneColor(tone),
            textAlign = TextAlign.Center, maxLines = size.lines, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite },
        )
    }
}
