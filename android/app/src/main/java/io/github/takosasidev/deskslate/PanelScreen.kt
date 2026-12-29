// T1 パネル(画面設計書 §4.2): 指に付いてくるページ、行と列の升に厚みのあるボタン(8 色・記号 57 個。PC から届いた値があれば、それを主役に大きく、ラベルはその下に小さく。hold のボタンは
// 押している間だけ効き、右上に印。音量のつまみは DialKey.kt)、押した結果(成功は隅の印と縁の光、失敗と応答なしは理由を重ねる)。フォルダは列に出さず、押した鍵の所から開いて、
// 上の行の「戻る」か端末の戻る操作で閉じる。下に曲と全体の音量の台(DockBar.kt)。非常停止の間は押せない(薄くするのは Shell)。
// 中身の大きさは升の大きさから決める(KeyFit)。状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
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
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlin.math.PI
import kotlin.math.sin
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

/** 上の 1 行の道具: ページの札(フォルダの中では「戻る」とフォルダの名前)と、「自動」(前面のアプリに合わせて切り替える。A5 と同じ設定)。 */
@Composable
internal fun RowScope.PanelTools(layout: PanelLayout, pageId: String?, trail: List<String>, auto: Boolean, connector: Connector) {
    val folder = Pages.folder(layout, pageId)
    if (folder != null) {
        BarKey(onClick = connector::closeFolder) {
            Icon(Glyphs.Back, contentDescription = null, tint = Palette.Text, modifier = Modifier.size(20.dp))
            BarText(stringResource(R.string.btn_back))
        }
        BarText(folder.name, Modifier.weight(1f).padding(horizontal = 8.dp).semantics { heading() })
    } else {
        val row = Pages.row(layout)
        val base = Pages.base(layout, pageId, trail)
        PageChips(row.map { it.name }, row.indexOfFirst { it.id == base }, Modifier.weight(1f)) { connector.openPage(row[it].id) }
    }
    val desc = stringResource(R.string.settings_auto_page)
    BarKey(Modifier.semantics { contentDescription = desc }, toggled = auto, onClick = { connector.setAutoPage(!auto) }) {
        Lamp(if (auto) Palette.Accent else Palette.TextMuted, lit = auto, diameter = 12.dp)
        BarText(stringResource(R.string.panel_auto), color = if (auto) Palette.Text else Palette.TextMuted)
    }
}

/** 鍵を触った時に呼ぶ物(どれも最初はボタンの ID)。 */
internal class KeyActions(
    val press: (String) -> Unit, val long: (String) -> Unit, val holdDown: (String) -> Unit, val holdUp: (String) -> Unit,
    val dialMove: (String, Int) -> Unit, val dialEnd: (String) -> Unit,
    val turnBegin: (String) -> Unit, val turnMove: (String, Int) -> Unit, val turnEnd: (String) -> Unit,
)

/** 出しているのは列か([folder] が null)、どのフォルダか。[depth] は開いた深さ(深い方が手前)。 */
private data class Spot(val folder: String?, val depth: Int)

/**
 * 鍵の場所(ページの広さに対する割合)。フォルダはここから開いて、ここへ閉じる。固定のボタンは何ページにもあり、
 * 升の数はページごとに違うので、押した時にいたページ([from])の物から探す。
 */
internal fun PanelLayout.spotOf(from: String?, buttonId: String?): TransformOrigin {
    for (p in pages.sortedByDescending { it.id == from }) for (b in p.buttons) if (b.id == buttonId) return TransformOrigin((b.col + 0.5f) / p.cols, (b.row + 0.5f) / p.rows)
    return TransformOrigin.Center
}

@Composable
internal fun PanelPages(ui: UiState, connector: Connector, modifier: Modifier) {
    val layout = ui.layout
    when {
        layout == null -> EmptyState(stringResource(R.string.panel_waiting), modifier, busy = true)
        layout.pages.isEmpty() -> EmptyState(stringResource(R.string.panel_no_pages), modifier, Glyphs.Panel)
        else -> {
            val row = remember(layout) { Pages.row(layout) }
            val folder = Pages.folder(layout, ui.pageId)?.id
            val pressed = remember { arrayOfNulls<String>(1) }
            val opened = remember { HashMap<String?, TransformOrigin>() }
            val actions = remember(connector) {
                KeyActions(
                    press = {
                        pressed[0] = it
                        connector.press(it)
                    },
                    long = {
                        pressed[0] = it
                        connector.press(it, long = true)
                    },
                    holdDown = connector::holdDown, holdUp = connector::holdUp, dialMove = connector::dialMove, dialEnd = connector::dialRelease,
                    turnBegin = connector::turnBegin, turnMove = connector::turnMove, turnEnd = connector::turnEnd,
                )
            }
            val deck = LocalDeck.current
            LaunchedEffect(deck) { deck?.wake?.animateTo(1f, tween(420, easing = LinearEasing)) }
            BoxWithConstraints(modifier) {
                val w = maxWidth
                val h = maxHeight
                AnimatedContent(
                    Spot(folder, if (folder == null) 0 else maxOf(1, ui.trail.size)), Modifier.fillMaxSize(),
                    transitionSpec = {
                        val deeper = targetState.depth > initialState.depth
                        if (deeper) opened[targetState.folder] = layout.spotOf(ui.trail.lastOrNull(), pressed[0])
                        val key = opened[if (deeper) targetState.folder else initialState.folder] ?: TransformOrigin.Center
                        ContentTransform(
                            if (deeper) scaleIn(tween(220, easing = OUT), 0.92f, key) + fadeIn(tween(140)) else fadeIn(tween(140)),
                            if (deeper) fadeOut(tween(100)) else scaleOut(tween(160, easing = OUT), 0.92f, key) + fadeOut(tween(120)),
                            targetContentZIndex = targetState.depth.toFloat(), sizeTransform = null,
                        )
                    },
                    contentKey = { it.folder }, label = "folder",
                ) { spot ->
                    // 消えていく側は、もう触れない(指が下の列や鍵に抜けず、下の列が勝手にページを替えない)
                    val here = spot.folder == folder
                    if (spot.folder == null) {
                        val base = Pages.base(layout, ui.pageId, ui.trail)
                        PageRow(
                            row.map { it.id }, maxOf(0, row.indexOfFirst { it.id == base }), { if (here) connector.openPage(it) }, Modifier.fillMaxSize(),
                            beyond = 1, enabled = here, onHand = connector::turning,
                        ) { i ->
                            row.getOrNull(i)?.let { PageKeys(it, w, h, ui, here && ui.usable, actions) }
                        }
                    } else {
                        layout.page(spot.folder)?.let { PageKeys(it, w, h, ui, here && ui.usable, actions) }
                    }
                }
            }
        }
    }
}

/** 1 ページの鍵(ボタンが無ければ、その案内)。[w]・[h] は升を割る広さ。 */
@Composable
private fun PageKeys(p: PanelPage, w: Dp, h: Dp, ui: UiState, enabled: Boolean, on: KeyActions) {
    if (p.buttons.isEmpty()) {
        EmptyState(stringResource(R.string.panel_no_buttons), Modifier.fillMaxSize(), Glyphs.Plus)
        return
    }
    val fit = remember(p.rows, p.cols, w, h) { KeyFit.of(((w - GAP * (p.cols - 1)) / p.cols).value, ((h - GAP * (p.rows - 1)) / p.rows).value) }
    ButtonGrid(p, fit, ui.overlays, ui.waiting, ui.live, ui.lit, ui.levels, ui.dials, ui.buttonArt, ui.holding, enabled, on)
}

/** 行と列の升。空の升はうっすら(押しても何も起きない)。hold のボタンは触れた時と離れた時を、ほかは離した時の 1 回を(long のボタンは長く押した時も 1 回)、つまみはなぞった音量も送る。 */
@Composable
internal fun ButtonGrid(
    page: PanelPage,
    fit: KeyFit,
    overlays: Map<String, Overlay>,
    waiting: Set<String>,
    live: Map<String, String>,
    lit: Set<String>,
    levels: Map<String, Int>,
    dials: Map<String, Int>,
    arts: Map<String, ImageBitmap>,
    holding: String?,
    enabled: Boolean,
    on: KeyActions,
) {
    val at = remember(page) { page.buttons.associateBy { it.row to it.col } }
    Column(Modifier.fillMaxSize().waking(page.rows, page.cols, LocalDeck.current), verticalArrangement = Arrangement.spacedBy(GAP)) {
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
                                dials[b.id] ?: levels[b.id] ?: ButtonLive.NO_LEVEL, enabled, holding == b.id, cell, on,
                            )
                        }
                    }
                }
            }
        }
    }
}

/** つながった時に 1 度だけ、鍵を左上から斜めに現す(地の色で覆っておいて、順に外す。升ごとに透かすより軽い)。 */
private fun Modifier.waking(rows: Int, cols: Int, deck: Deck?): Modifier = if (deck == null) this else drawWithContent {
    drawContent()
    val now = deck.wake.value
    if (now >= 1f) return@drawWithContent
    val gap = GAP.toPx()
    val cell = Size((size.width - gap * (cols - 1)) / cols, (size.height - gap * (rows - 1)) / rows)
    for (r in 0 until rows) for (c in 0 until cols) {
        val from = 0.55f * (r + c) / maxOf(1, rows + cols - 2)
        val cover = 1f - OUT.transform(((now - from) / 0.45f).coerceIn(0f, 1f))
        // 升は並べる時に画素へ丸められるので、1 点ずつ広く覆う(縁が線になって残らない)
        if (cover > 0f) drawRect(Palette.Bg.copy(alpha = cover), Offset(c * (cell.width + gap) - 1f, r * (cell.height + gap) - 1f), Size(cell.width + 2f, cell.height + 2f))
    }
}

/**
 * 1 つのボタン: 色の鍵に記号とラベル、値(ButtonLive)が届いていれば値を大きく([KeyFace])。
 * hold のボタンは押している間([holding])沈んだままで、右上に小さな下向きの印を付ける。long のボタンは右上に点の並びの印。
 * 点いている([ButtonFace.lit])ボタンは On* の見た目で、面を濃く・枠を太くし、左上に灯を付ける(色だけに頼らない)。絵の印([ButtonFace.art])があるボタンは
 * 記号の場所に絵を出す。印があって絵が届いていなければ記号なし。[level] はつまみの音量か、走っているタイマーの残りの割合(下の縁の線)。無ければ負。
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
    level: Int,
    enabled: Boolean,
    holding: Boolean,
    modifier: Modifier,
    on: KeyActions,
) {
    val color = Palette.key(look.color)
    val ink = if (look.lit) Palette.Text else color
    val glyph = if (look.art != null) null else Glyphs.icon(look.icon)
    val cell = modifier.shaken(overlay)
    if (b.turn) {
        Box(cell) {
            TurnKey(
                look.label.ifBlank { stringResource(R.string.panel_button_at, b.row + 1, b.col + 1) }, look.label, color, glyph, art, fit, enabled,
                Modifier.fillMaxSize(), onPress = { on.press(b.id) }, onBegin = { on.turnBegin(b.id) }, onTurn = { on.turnMove(b.id, it) }, onEnd = { on.turnEnd(b.id) },
            )
            if (waiting) SlowLamp()
            ResultLayer(overlay, fit)
        }
        return
    }
    if (b.dial) {
        // つまみの「点いている」は消音の印(真ん中のあるつまみに消音は無い)
        Box(cell) {
            DialKey(
                look.label.ifBlank { stringResource(R.string.panel_button_at, b.row + 1, b.col + 1) }, look.label, color, glyph, art, level, muted = look.lit && !b.mid, b.mid, fit, enabled,
                Modifier.fillMaxSize(), onPress = { on.press(b.id) }, onMove = { on.dialMove(b.id, it) }, onEnd = { on.dialEnd(b.id) },
            )
            if (waiting) SlowLamp()
            ResultLayer(overlay, fit)
        }
        return
    }
    // 点く・消える: 面と枠の色が移り、灯がふくらみ、記号が別の物なら入れ替わった記号が開く。字と記号そのものは、すぐに替える
    val glow = animateFloatAsState(if (look.lit) 1f else 0f, tween(180, easing = OUT), label = "glow")
    val bright = remember(b) { Palette.key(buttonFace(b, true).color) }
    val colors = remember(b) {
        val off = tinted(Palette.key(buttonFace(b, false).color))
        val on = tinted(bright, lit = true);
        { lerp(off, on, glow.value) }
    }
    val turn = if (b.onIcon == null && b.onArt == null) Modifier else Modifier.graphicsLayer {
        val t = if (look.lit) glow.value else 1f - glow.value
        alpha = 0.3f + 0.7f * t
        scaleX = 0.8f + 0.2f * t
        scaleY = scaleX
    }
    val left = animateFloatAsState(maxOf(0, level) / 100f, tween(300, easing = OUT), label = "left")
    val face: @Composable () -> Unit = {
        KeyFace(look.label, value, glyph, art, fit, ink, turn)
        if (level > 0) Box(Modifier.fillMaxSize(), contentAlignment = Alignment.BottomCenter) {
            LevelLine({ left.value }, { color.copy(alpha = if (look.lit) 1f else 0.5f) }, Modifier.padding(horizontal = 4.dp))
        }
    }
    val litDesc = stringResource(R.string.panel_lit_state)
    // 名前の無いボタンも、読み上げで見分けられるように
    val nameless = if (look.label.isBlank()) stringResource(R.string.panel_button_at, b.row + 1, b.col + 1) else null
    val key = Modifier.fillMaxSize().semantics {
        if (look.lit) stateDescription = litDesc
        nameless?.let { contentDescription = it }
    }
    Box(cell) {
        if (b.hold) {
            PanelHoldKey(colors, holding, stringResource(R.string.panel_hold_state), key, enabled, onDown = { on.holdDown(b.id) }, onUp = { on.holdUp(b.id) }) {
                Marked(Glyphs.Down, 14.dp, ink, face)
            }
        } else if (b.long) {
            KeyCap(colors, key, enabled, 8.dp, onClick = { on.press(b.id) }, longLabel = stringResource(R.string.panel_long_label), onLongClick = { on.long(b.id) }) {
                Marked(Glyphs.Dots, 22.dp, ink, face)
            }
        } else {
            KeyCap(colors, key, enabled, 8.dp, onClick = { on.press(b.id) }, content = face)
        }
        val fading by remember { derivedStateOf { glow.value > 0f } }
        if (look.lit || fading) Lamp(
            bright, lit = true, diameter = 10.dp,
            modifier = Modifier.align(Alignment.TopStart).padding(11.dp).graphicsLayer {
                compositingStrategy = CompositingStrategy.ModulateAlpha // 別の層に描くと、外にはみ出す光が四角く切れる
                alpha = glow.value
                scaleX = 0.5f + 0.5f * glow.value
                scaleY = scaleX
            },
        )
        if (waiting) SlowLamp()
        ResultLayer(overlay, fit)
    }
}

/** 失敗の結果が重なった時に、鍵を小さく左右に振る(理由を読む前に、効かなかったと分かる)。鍵が出た時から重なっている結果では振らない。 */
@Composable
private fun Modifier.shaken(overlay: Overlay?): Modifier {
    val old = remember { overlay }
    val t = remember { Animatable(1f) }
    LaunchedEffect(overlay) {
        if (overlay == null || overlay == old || overlayTone(overlay) != Tone.PROBLEM) {
            t.snapTo(1f)
        } else {
            t.snapTo(0f)
            t.animateTo(1f, tween(260, easing = LinearEasing))
        }
    }
    return graphicsLayer { translationX = sin(t.value * 4 * PI).toFloat() * (1f - t.value) * 5.dp.toPx() }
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
 * 鍵の面の中身。大きさは升から決めた物(端末の文字の大きさの設定では変えない)。値があれば、値を主役にする([ValueFace])。ラベルも値も無ければ、記号か絵を大きく出す。
 * 記号の下に字が入らない低い升では、記号の右に字を置く。[turn] は記号に掛ける動き。
 */
@Composable
internal fun KeyFace(label: String, value: String?, glyph: ImageVector?, art: ImageBitmap?, fit: KeyFit, ink: Color, turn: Modifier) {
    val mark = art != null || glyph != null
    val icon: @Composable (Dp) -> Unit = { side ->
        if (art != null) Image(art, contentDescription = null, modifier = turn.size(side))
        else if (glyph != null) Icon(glyph, contentDescription = null, tint = ink, modifier = turn.size(side))
    }
    if (value != null) {
        ValueFace(label, fit, Fit.units(value), Palette.Text.copy(alpha = 0.82f), if (mark) icon else null) { size ->
            // 数字は等幅(1 秒ごとに変わっても揺れない)、言葉は普通の字
            Text(
                value, fontSize = dpSp(size), lineHeight = dpSp(size * ValueFit.LINE), fontFamily = if (value.any(Char::isLetter)) null else FontFamily.Monospace,
                fontWeight = FontWeight.SemiBold, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis,
            )
        }
        return
    }
    if (label.isNotBlank() && mark && fit.icon + fit.gap + fit.label * KeyFit.LINE > fit.room) {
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
        icon((if (label.isNotBlank()) fit.icon else if (art != null) fit.alone(art.width) else fit.alone()).dp)
        if (label.isNotBlank()) {
            val size = remember(label, fit) { fit.labelFor(label, fit.lines) }
            Text(
                label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold,
                color = Palette.Text, textAlign = TextAlign.Center, maxLines = fit.lines, overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/** 値を主役にした鍵の面: 小さい記号([icon]。無ければ null)、大きい [value](字の大きさをもらう)、小さいラベル。[units] は値の幅。 */
@Composable
internal fun ValueFace(label: String, fit: KeyFit, units: Float, ink: Color, icon: (@Composable (Dp) -> Unit)?, value: @Composable (Float) -> Unit) {
    val v = remember(label, fit, units, icon == null) { ValueFit.of(fit, units, label.isNotBlank(), icon != null) }
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        if (icon != null && v.icon > 0f && !v.beside) Box(Modifier.padding(bottom = (fit.gap / 2).dp)) { icon(v.icon.dp) }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy((v.value * 0.3f).dp)) {
            if (icon != null && v.beside) icon(v.icon.dp)
            value(v.value)
        }
        if (label.isNotBlank()) {
            val size = remember(label, fit) { maxOf(KeyFit.MIN_LABEL, Fit.size(Fit.units(label), fit.inner, v.label)) }
            Text(label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis)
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

/** 押した結果。成功はすぐ出して光を走らせ、失敗の覆いは 120ms で出す。消えるのはどちらも 120ms(消える間も前の結果を描く)。 */
@Composable
private fun BoxScope.ResultLayer(overlay: Overlay?, fit: KeyFit) {
    val alpha = animateFloatAsState(if (overlay != null) 1f else 0f, if (overlay?.ok == true) snap() else tween(120), label = "result")
    val held = remember { arrayOfNulls<Overlay>(1) }
    if (overlay != null) held[0] = overlay
    val visible by remember { derivedStateOf { alpha.value > 0f } }
    val o = held[0]
    if (o == null || (overlay == null && !visible)) return
    Box(Modifier.matchParentSize().graphicsLayer { this.alpha = alpha.value }) { if (o.ok) key(o) { SuccessMark() } else ResultCover(o, fit) }
}

/** 成功: ラベルを隠さずに、縁の光(上から下へ走る)と右上の印だけ。 */
@Composable
private fun BoxScope.SuccessMark() {
    val desc = stringResource(R.string.result_ok)
    val run = remember { Animatable(0f) }
    LaunchedEffect(Unit) { run.animateTo(1f, tween(240, easing = OUT)) }
    Box(
        Modifier.matchParentSize().padding(bottom = 4.dp).drawBehind {
            val w = 2.dp.toPx()
            clipRect(bottom = size.height * run.value) {
                drawRoundRect(Palette.Accent, Offset(w / 2, w / 2), Size(size.width - w, size.height - w), CornerRadius(12.dp.toPx() - w / 2), Stroke(w))
            }
        },
    )
    Lamp(
        Palette.Accent, lit = true, diameter = 20.dp, mark = LampMark.CHECK,
        modifier = Modifier.align(Alignment.TopEnd).padding(8.dp).graphicsLayer {
            scaleX = 0.6f + 0.4f * run.value
            scaleY = scaleX
        }.semantics {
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
