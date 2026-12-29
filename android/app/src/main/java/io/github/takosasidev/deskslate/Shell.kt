// つながった後の枠: 左のレール(縦向きは下のバー)、上の 1 行(つながり・そのタブの道具・時計と電池。非常停止と入力を送らないアプリの帯に替わる)、
// タブの中身(PanelScreen・MixerScreen・DashScreen・ScanScreen・PadScreen)、切れている間の覆い、ミキサーの小窓。上の行の部品(鍵・切り替え・ページの札)もここに置く。
// 状態は Connector が持つ。ここが覚えるのは、開いている小窓と、パッドと読み取りの見方だけ。時計と電池は DeviceClock.kt。
package io.github.takosasidev.deskslate

import android.app.Activity
import android.content.res.Configuration
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.AnimatedVisibilityScope
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyListItemInfo
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.BasicText
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.lerp
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.boundsInParent
import androidx.compose.ui.layout.onPlaced
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.util.lerp
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor

/** レールの幅、上の 1 行と下のバーの高さ。 */
private val RAIL = 92.dp
private val TOP_BAR = 56.dp
private val BOTTOM_BAR = 76.dp

/** これより狭い縦向き(スマホ。dp)では、上を 2 段にして道具に幅いっぱいを渡す(1 段だと、パッドの切り替えが切れて押せない)。増える段の高さ。 */
private const val ONE_LINE = 560
private val STATUS_LINE = 40.dp

/** 上の行に PC の名前まで出す最小の画面の幅(dp。横向きのスマホでは、道具に幅を渡す)。 */
private const val WITH_NAME = 720

/** 切れてから覆いを出すまでと、灯の明滅を止めるまで。 */
private const val LOST_COVER_MS = 1_000L
private const val LOST_CALM_MS = 60_000L

/** 上に重ねる小窓: ミキサーの 3 つと、再生中の曲・ダッシュボードのタイル。 */
enum class Sheet { OUTPUT, PRESET, SAVE, SONG, TILE }

/**
 * その小窓を出していてよいか。保存の小窓は、切れている間も(打った名前を残して)待つ。曲とタイルの小窓は、非常停止の間も見るだけならよい。
 * [seen] は開いた時の alertAt: ダッシュボードに重ねている間に知らせ(地震・監視)が来たら閉じる(帯とその読み上げを隠さない)。
 */
fun sheetAllowed(sheet: Sheet, ui: UiState, seen: Long = ui.alertAt): Boolean {
    if (ui.tab == Tab.DASHBOARD && ui.alertAt != seen) return false
    if (sheet == Sheet.SONG) return ui.link == Link.ON && (ui.tab == Tab.PANEL || ui.tab == Tab.DASHBOARD)
    if (sheet == Sheet.TILE) return ui.link == Link.ON && ui.tab == Tab.DASHBOARD
    val m = ui.mixer
    if (ui.tab != Tab.MIXER || m == null) return false
    return if (sheet == Sheet.SAVE) ui.link != Link.ON || (!ui.panic && m.canSave) else ui.usable
}

@Composable
fun TabsScreen(ui: UiState, connector: Connector) = CompositionLocalProvider(LocalDeck provides remember { Deck() }) { TabsFrame(ui, connector) }

/** 中身はいつも同じ場所に置く(回転しても、撮った写真や打ちかけの欄を作り直さない)。 */
@Composable
private fun TabsFrame(ui: UiState, connector: Connector) {
    if (Standby.staysLit(ui, typing = rememberTyping())) KeepScreenOn()
    val visible = remember(ui.features) { Tabs.visible(ui.features) }
    // 向きは端末(画面を分けている時は窓)の向きで決める。キーボードが出て高さが縮んでも、置き方を変えない
    val portrait = LocalConfiguration.current.orientation == Configuration.ORIENTATION_PORTRAIT
    var padMode by rememberSaveable { mutableIntStateOf(PAD_TOUCH) }
    var photo by rememberSaveable { mutableStateOf(false) }
    var sheet by rememberSaveable { mutableStateOf<Sheet?>(null) }
    var seen by rememberSaveable { mutableLongStateOf(0L) }
    val open = { s: Sheet ->
        connector.opened()
        seen = ui.alertAt
        sheet = s
    }
    var tileId by rememberSaveable { mutableStateOf<String?>(null) }
    val tile = tileId?.let { ui.dashLayout?.tile(it) }
    val shown = sheet?.takeIf { sheetAllowed(it, ui, seen) && (it != Sheet.TILE || tile != null) }
    // 出せない時に押した物(切れた瞬間など)も忘れる(つなぎ直してから急に出さない)
    LaunchedEffect(sheet, shown) { if (shown == null) sheet = null }
    // 戻る操作: 小窓が出ていれば小窓、無ければ開いているフォルダを閉じる(後に置いた方が先に受ける)
    val inFolder = ui.link == Link.ON && ui.tab == Tab.PANEL && ui.layout?.let { Pages.folder(it, ui.pageId) } != null
    BackHandler(enabled = shown == null && inFolder) { connector.closeFolder() }
    BackHandler(enabled = shown != null) { sheet = null }

    Box(Modifier.fillMaxSize().background(Palette.Bg).screenPadding(ui.fullScreen)) {
        // 小窓が出ている間は、下の画面を読み上げの相手にしない(触れるのは覆いが止める)
        Box(if (shown == null) Modifier.fillMaxSize() else Modifier.fillMaxSize().clearAndSetSemantics {}) {
            Column(
                Modifier.fillMaxSize().then(
                    // 下のバーの分は、キーボードを避ける余白に数えない(二重に空けない)
                    if (portrait) Modifier.padding(bottom = BOTTOM_BAR).consumeWindowInsets(PaddingValues(bottom = BOTTOM_BAR)) else Modifier.padding(start = RAIL),
                ),
            ) {
                TopBar(ui, portrait, connector::stopRinging) {
                    when (ui.tab) {
                        Tab.PANEL -> ui.layout?.takeIf { it.pages.isNotEmpty() }?.let { PanelTools(it, ui.pageId, ui.trail, ui.autoPage, connector) }
                        Tab.MIXER -> ui.mixer?.let { MixerTools(ui, it, portrait, connector, open) }
                        Tab.DASHBOARD -> ui.dashLayout?.pages?.takeIf { it.isNotEmpty() }?.let { pages ->
                            PageChips(pages.map { it.name }, maxOf(0, pages.indexOfFirst { it.id == ui.dashPageId }), Modifier.weight(1f)) { connector.openDashPage(pages[it].id) }
                        }
                        Tab.SCAN -> Segments(
                            listOf(Glyphs.Scan to stringResource(R.string.scan_mode_barcode), Glyphs.icon("camera") to stringResource(R.string.scan_mode_photo)),
                            if (photo) 1 else 0,
                        ) { photo = it == 1 }
                        Tab.PAD -> Segments(
                            listOf(null to stringResource(R.string.pad_touchpad), null to stringResource(R.string.pad_numpad), null to stringResource(R.string.pad_text)),
                            padMode,
                        ) { padMode = it }
                        null -> Unit
                    }
                }
                Box(Modifier.fillMaxWidth().weight(1f)) {
                    TabContent(
                        ui, connector, padMode, photo, portrait, onSong = { open(Sheet.SONG) },
                        onTile = {
                            tileId = it.id
                            open(if (it.kind == DashKind.MEDIA) Sheet.SONG else Sheet.TILE)
                        },
                        Modifier.fillMaxSize().padding(horizontal = if (portrait) 16.dp else 12.dp, vertical = 12.dp))
                    if (ui.link == Link.LOST) LostCover(ui, connector)
                }
            }
            if (portrait) TabBottomBar(visible, ui.tab, ui.dashMark, connector) else TabRail(visible, ui.tab, ui.dashMark, connector)
        }
        // 開いた鍵のある側から出てくる(ミキサーは上の行、曲は下の台)。消える時は薄くなるだけ
        val near = with(LocalDensity.current) { 20.dp.roundToPx() }
        val move = tween<IntOffset>(220, easing = OUT)
        AnimatedContent(
            shown, Modifier.fillMaxSize(), transitionSpec = { ContentTransform(fadeIn(tween(160)), fadeOut(tween(120)), sizeTransform = null) }, label = "sheet",
        ) { s ->
            val m = ui.mixer
            if (s == Sheet.SONG) {
                SheetFrame(stringResource(R.string.song_title), slideInVertically(move) { near }, wide = true, onClose = { sheet = null }) { SongSheet(ui, connector) }
            } else if (s == Sheet.TILE) {
                tile?.let { t -> SheetFrame(t.title.ifBlank { t.kind }, scaleIn(tween(220, easing = OUT), 0.96f), wide = true, onClose = { sheet = null }) { TileSheet(ui, t) } }
            } else if (s != null && m != null) {
                SheetFrame(stringResource(sheetTitle(s)), slideInVertically(move) { -near }, onClose = { sheet = null }) {
                    when (s) {
                        Sheet.OUTPUT -> OutputPicker(m) { id ->
                            sheet = null
                            connector.mixerOutput(id)
                        }
                        Sheet.PRESET -> PresetPicker(m) { id ->
                            sheet = null
                            connector.mixerPreset(id)
                        }
                        else -> PresetSaver(m, enabled = ui.usable && ui.presetPending == null) { name ->
                            sheet = null
                            connector.mixerSave(name)
                        }
                    }
                }
            }
        }
    }
}

/** 置いてある間だけ、画面を点けたままにする(FR-22)。 */
@Composable
private fun KeepScreenOn() {
    val window = (LocalContext.current as? Activity)?.window
    DisposableEffect(window) {
        window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose { window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) }
    }
}

/** ミキサーの小窓の題。 */
private fun sheetTitle(sheet: Sheet): Int = when (sheet) {
    Sheet.OUTPUT -> R.string.mixer_output_choose
    Sheet.PRESET -> R.string.mixer_presets_title
    else -> R.string.mixer_save_title
}

/**
 * 小窓の枠: 暗い覆い(押すと閉じる)の上のカード。別の窓(Dialog や Popup)にしない: 画面いっぱいに使っている間に端末の帯が戻るのを避け、
 * キーボードが出ても隠れない所に置き直せるように。[enter] はカードの出てくる動き(覆いは薄く現れるだけ)。
 */
@Composable
private fun AnimatedVisibilityScope.SheetFrame(title: String, enter: EnterTransition, wide: Boolean = false, onClose: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val close = stringResource(R.string.btn_close)
    val shape = MaterialTheme.shapes.large
    Box(
        Modifier.fillMaxSize().background(Palette.Bg.copy(alpha = 0.76f))
            .clickable(remember { MutableInteractionSource() }, indication = null, onClickLabel = close, onClick = onClose)
            .imePadding().padding(16.dp),
        contentAlignment = Alignment.Center,
    ) {
        Column(
            Modifier.animateEnterExit(enter, ExitTransition.None).widthIn(max = if (wide) 640.dp else 480.dp).fillMaxWidth().background(Palette.Surface, shape).border(1.dp, Palette.KeyEdge, shape)
                .pointerInput(Unit) { detectTapGestures {} } // カードの空いた所を押しても閉じない
                .padding(start = 20.dp, top = 12.dp, end = 12.dp, bottom = 16.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(title, style = MaterialTheme.typography.titleMedium, color = Palette.Text, modifier = Modifier.weight(1f).semantics { heading() })
                GlyphKey(Glyphs.Close, close, enabled = true, onClick = onClose)
            }
            // 上の余白は流れる中に置く(灯の光が縁で切れないように)
            Column(Modifier.padding(end = 8.dp).verticalScroll(rememberScrollState()).padding(top = 8.dp), content = content)
        }
    }
}

// ---- 上の 1 行 ----

/** 上の行に出す物。後ろの物ほど急ぐ(上から滑り降りて、手前の物を隠す)。 */
private enum class Band { NONE, TIMER, BLOCKED, PANIC }

/** 上の 1 行: つながっている PC・そのタブの道具・時計。非常停止・「入力を送らないアプリ」(3 秒)・鳴っているタイマーは、同じ高さの帯に替わる(下のボタンの位置を動かさない)。 */
@Composable
internal fun TopBar(ui: UiState, portrait: Boolean, onStopTimer: (String) -> Unit, tools: @Composable RowScope.() -> Unit) {
    val rung = ui.ringing.firstOrNull()?.let { ui.layout?.button(it.buttonId) }
    val band = when {
        ui.link != Link.ON -> Band.NONE
        ui.panic -> Band.PANIC
        ui.blockedBanner -> Band.BLOCKED
        rung != null -> Band.TIMER
        else -> Band.NONE
    }
    // 消えていく間も、止めたタイマーの名前のまま
    val held = remember { arrayOfNulls<PanelButton>(1) }
    if (rung != null) held[0] = rung
    val two = portrait && LocalConfiguration.current.screenWidthDp < ONE_LINE
    AnimatedContent(
        band, Modifier.fillMaxWidth().height(if (two) STATUS_LINE + TOP_BAR else TOP_BAR).clipToBounds(),
        transitionSpec = {
            val urgent = targetState > initialState
            ContentTransform(
                if (urgent) slideInVertically(tween(220, easing = OUT)) { -it } else fadeIn(tween(160)),
                if (urgent) fadeOut(tween(160)) else slideOutVertically(tween(160, easing = OUT)) { -it },
                targetContentZIndex = targetState.ordinal.toFloat(), sizeTransform = null,
            )
        },
        label = "band",
    ) { b ->
        when (b) {
            Band.PANIC -> PanicBanner()
            Band.BLOCKED -> BlockedBanner()
            Band.TIMER -> held[0]?.let { b -> TimerBanner(b.label, ui.ringing.size - 1, if (two) 2 else 1) { rung?.let { onStopTimer(it.id) } } }
            Band.NONE -> if (two) {
                Column(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
                    Row(Modifier.fillMaxWidth().height(STATUS_LINE), verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)) { LinkTag(ui.link == Link.ON, ui.shownPc?.pcName.orEmpty(), ui.lan, narrow = false) }
                        if (ui.fullScreen) ClockTag()
                    }
                    Row(Modifier.fillMaxWidth().height(TOP_BAR), Arrangement.spacedBy(8.dp), Alignment.CenterVertically, tools)
                }
            } else Row(
                Modifier.fillMaxSize().padding(horizontal = if (portrait) 16.dp else 12.dp),
                verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                LinkTag(ui.link == Link.ON, ui.shownPc?.pcName.orEmpty(), ui.lan, portrait || LocalConfiguration.current.screenWidthDp < WITH_NAME)
                Row(Modifier.weight(1f).fillMaxHeight(), Arrangement.spacedBy(8.dp), Alignment.CenterVertically, tools)
                if (ui.fullScreen) ClockTag()
            }
        }
    }
}

/** つながっている PC と道(USB か LAN)。切れている間は消えた灯と「つなぎ直しています」。狭い画面([narrow])では灯と道だけ。 */
@Composable
private fun LinkTag(on: Boolean, name: String, lan: Boolean, narrow: Boolean) {
    val desc = stringResource(if (on) R.string.settings_connected_to else R.string.lost_title, name)
    Row(
        Modifier.clearAndSetSemantics {
            contentDescription = desc
            liveRegion = LiveRegionMode.Polite
        },
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Lamp(if (on) Palette.Connecting else Palette.Warning, lit = on, diameter = 12.dp)
        if (!narrow) {
            Text(
                if (on) name else desc, style = MaterialTheme.typography.bodyMedium, color = if (on) Palette.TextMuted else Palette.Warning,
                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.widthIn(max = if (on) 160.dp else 280.dp),
            )
        }
        if (on) {
            Text(
                stringResource(if (lan) R.string.link_lan else R.string.link_usb), fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = Palette.TextMuted,
                modifier = Modifier.border(1.dp, Palette.Border, MaterialTheme.shapes.extraSmall).padding(horizontal = 7.dp, vertical = 2.dp),
            )
        }
    }
}

/**
 * 上の行の鍵: 触れる所は行の高さいっぱい、見た目は 44dp。[toggled] があれば入り切りの鍵。[fill] は幅いっぱいに広げる(幅を [modifier] で決めた時)。
 */
@Composable
fun BarKey(
    modifier: Modifier = Modifier, enabled: Boolean = true, toggled: Boolean? = null, fill: Boolean = false, onClick: () -> Unit,
    content: @Composable RowScope.() -> Unit,
) {
    val press = rememberPress()
    val input = if (toggled == null) {
        Modifier.clickable(null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick)
    } else {
        Modifier.toggleable(toggled, null, indication = null, enabled = enabled, role = Role.Switch) { onClick() }
    }
    val shape = MaterialTheme.shapes.medium
    Box(modifier.fillMaxHeight().press(press, enabled).then(input).alpha(if (enabled) 1f else 0.4f), contentAlignment = Alignment.Center) {
        Row(
            (if (fill) Modifier.fillMaxWidth() else Modifier).height(44.dp)
                .drawBehind { drawRoundRect(lerp(Palette.SurfaceAlt, Palette.KeyEdge, press.sink.value), cornerRadius = CornerRadius(12.dp.toPx())) }.border(1.dp, Palette.KeyEdge.copy(alpha = 0.7f), shape).padding(horizontal = 14.dp),
            Arrangement.spacedBy(8.dp), Alignment.CenterVertically, content,
        )
    }
}

/** 上の行の鍵の字(1 行)。 */
@Composable
fun BarText(text: String, modifier: Modifier = Modifier, color: Color = Palette.Text) {
    Text(text, modifier, style = MaterialTheme.typography.labelLarge, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)
}

/** 見方の切り替え: 暗い升の中に並べ、選んだ物を青緑の地と字に。狭い所では余白と字を詰めて、全部の札を見せる。 */
@Composable
fun RowScope.Segments(items: List<Pair<ImageVector?, String>>, selected: Int, onSelect: (Int) -> Unit) {
    val shape = MaterialTheme.shapes.medium
    val slide = animateFloatAsState(selected.toFloat(), tween(220, easing = MOVE), label = "segment")
    val spots = remember(items.size) { mutableStateListOf(*Array(items.size) { Rect.Zero }) }
    BoxWithConstraints(Modifier.weight(1f, fill = false)) {
        val (pad, size) = SegmentFit.of(maxWidth.value, items.map { it.second }, items.count { it.first != null }, 16f * LocalDensity.current.fontScale)
        Row(
            Modifier.height(52.dp).background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(SegmentFit.FRAME.dp)
                .drawBehind {
                    // 選んだ物の地は、前の物の所から滑ってくる
                    val at = slide.value.coerceIn(0f, spots.lastIndex.toFloat())
                    val spot = lerp(spots[floor(at).toInt()], spots[ceil(at).toInt()], at - floor(at))
                    drawRoundRect(Palette.Accent.copy(alpha = 0.18f), spot.topLeft, spot.size, CornerRadius(8.dp.toPx()))
                }
                .selectableGroup(),
            horizontalArrangement = Arrangement.spacedBy(SegmentFit.FRAME.dp),
        ) {
            items.forEachIndexed { i, (glyph, label) ->
                val on = i == selected
                val ink = if (on) Palette.Accent else Palette.TextMuted
                Row(
                    Modifier.onPlaced { spots[i] = it.boundsInParent() }.fillMaxHeight().clip(MaterialTheme.shapes.small)
                        .selectable(selected = on, role = Role.Tab, onClick = { onSelect(i) }).padding(horizontal = pad.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically,
                ) {
                    glyph?.let { Icon(it, contentDescription = null, tint = ink, modifier = Modifier.size(SegmentFit.ICON.dp - 8.dp)) }
                    Text(label, style = MaterialTheme.typography.labelLarge, fontSize = dpSp(size), color = ink, maxLines = 1, softWrap = false)
                }
            }
        }
    }
}

/** 横に流す列の端を、続きのある側だけ薄くする(字が途中で切れて見えないように)。 */
private fun Modifier.fadeEnds(list: LazyListState): Modifier = graphicsLayer(compositingStrategy = CompositingStrategy.Offscreen).drawWithContent {
    drawContent()
    val w = 32.dp.toPx()
    val end = size.width - w
    if (list.canScrollForward) drawRect(Brush.horizontalGradient(listOf(Color.Black, Color.Transparent), end, size.width), Offset(end, 0f), Size(w, size.height), blendMode = BlendMode.DstIn)
    if (list.canScrollBackward) drawRect(Brush.horizontalGradient(listOf(Color.Transparent, Color.Black), 0f, w), size = Size(w, size.height), blendMode = BlendMode.DstIn)
}

/** ページの札: 選んだ物は枠と青緑の字(めくっている間は、枠も字の色も指に付いて移る)。入りきらなければ横に流し、選んだ札が隠れていればそこまで流す。1 ページなら名前だけ。 */
@Composable
fun PageChips(names: List<String>, selected: Int, modifier: Modifier, onSelect: (Int) -> Unit) {
    if (names.size == 1) {
        BarText(names[0], modifier, Palette.TextMuted)
        return
    }
    val list = rememberLazyListState()
    val peek = with(LocalDensity.current) { 48.dp.roundToPx() } // 前の札が少し見える所で止める
    LaunchedEffect(selected, names.size) {
        val view = list.layoutInfo
        val at = view.visibleItemsInfo.firstOrNull { it.index == selected }
        if (at == null || at.offset < view.viewportStartOffset || at.offset + at.size > view.viewportEndOffset) list.animateScrollToItem(maxOf(0, selected), -peek)
    }
    val pager = LocalDeck.current?.pager
    val slide = animateFloatAsState(selected.toFloat(), tween(220, easing = MOVE), label = "chip")
    val at = { pager?.run { currentPage + currentPageOffsetFraction } ?: slide.value } // 今の場所(2.5 = 札 2 と 3 の間)
    LazyRow(
        modifier.fillMaxHeight().fadeEnds(list).drawBehind { chipMark(list.layoutInfo.visibleItemsInfo, at()) }.selectableGroup(),
        list, horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically,
    ) {
        itemsIndexed(names) { i, name ->
            Box(
                Modifier.fillMaxHeight().widthIn(min = 56.dp)
                    .selectable(selected = i == selected, interactionSource = null, indication = null, role = Role.Tab, onClick = { onSelect(i) }).padding(horizontal = 16.dp),
                contentAlignment = Alignment.Center,
            ) {
                BasicText(
                    name, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    color = { lerp(Palette.TextMuted, Palette.Accent, (1f - abs(at() - i)).coerceIn(0f, 1f)) },
                )
            }
        }
    }
}

/** 選んだ札の枠と地を、[at] の所に描く(隣の札へ移る途中は、場所も幅もその間)。見えている札の分だけ。 */
private fun DrawScope.chipMark(chips: List<LazyListItemInfo>, at: Float) {
    val a = chips.firstOrNull { it.index == floor(at).toInt() }
    val b = chips.firstOrNull { it.index == ceil(at).toInt() }
    val from = a ?: b ?: return
    val to = b ?: from
    val t = at - floor(at)
    val w = 1.5.dp.toPx()
    val h = 44.dp.toPx()
    val spot = Offset(lerp(from.offset.toFloat(), to.offset.toFloat(), t), (size.height - h) / 2)
    val wide = lerp(from.size.toFloat(), to.size.toFloat(), t)
    val r = 12.dp.toPx()
    drawRoundRect(Palette.Accent.copy(alpha = 0.18f), spot, Size(wide, h), CornerRadius(r))
    drawRoundRect(Palette.Accent, spot + Offset(w / 2, w / 2), Size(wide - w, h - w), CornerRadius(r - w / 2), Stroke(w))
}

/** 非常停止の帯: 両端に斜線(危険の縞)、上下に Danger の線、真ん中に止めるの記号と文。PC 側で解くまで出し続ける。 */
@Composable
private fun PanicBanner() {
    Row(
        Modifier.fillMaxSize().semantics { liveRegion = LiveRegionMode.Polite }
            .background(Palette.Danger.copy(alpha = 0.14f).compositeOver(Palette.Bg))
            .drawBehind {
                val w = 2.dp.toPx()
                drawLine(Palette.Danger, Offset(0f, w / 2), Offset(size.width, w / 2), w)
                drawLine(Palette.Danger, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w)
            },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        HazardStripes(Modifier.width(64.dp).fillMaxHeight())
        Icon(Glyphs.Stop, contentDescription = null, tint = Palette.Danger, modifier = Modifier.padding(start = 20.dp).size(28.dp))
        Text(
            stringResource(R.string.banner_panic), style = MaterialTheme.typography.titleMedium, color = Palette.Danger,
            maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f).padding(horizontal = 16.dp),
        )
        HazardStripes(Modifier.width(64.dp).fillMaxHeight())
    }
}

/** 入力を送らないアプリの帯(blocked_app を受けて 3 秒): Warning の地と上下の線、キーボードの記号と文。exe 名は届かないので名前なし。 */
@Composable
private fun BlockedBanner() {
    Row(
        Modifier.fillMaxSize().semantics { liveRegion = LiveRegionMode.Polite }
            .background(Palette.Warning.copy(alpha = 0.12f).compositeOver(Palette.Bg))
            .drawBehind {
                val w = 1.dp.toPx()
                drawLine(Palette.Warning, Offset(0f, w / 2), Offset(size.width, w / 2), w)
                drawLine(Palette.Warning, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w)
            }
            .padding(horizontal = 24.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Glyphs.Keyboard, contentDescription = null, tint = Palette.Warning, modifier = Modifier.size(26.dp))
        Spacer(Modifier.width(16.dp))
        Text(
            stringResource(R.string.banner_blocked_app), style = MaterialTheme.typography.titleMedium, color = Palette.Warning,
            maxLines = 1, overflow = TextOverflow.Ellipsis,
        )
    }
}

/** 時間になったタイマーの帯: 名前と、鳴っているほかの数、「止める」。帯のどこを押しても、そのタイマーを止める。 */
@Composable
private fun TimerBanner(label: String, more: Int, lines: Int, onStop: () -> Unit) {
    val name = label.ifBlank { stringResource(R.string.timer_unnamed) }
    val stop = stringResource(R.string.timer_stop)
    Row(
        Modifier.fillMaxSize().semantics { liveRegion = LiveRegionMode.Polite }
            .background(Palette.Accent.copy(alpha = 0.16f).compositeOver(Palette.Bg))
            .drawBehind {
                val w = 1.dp.toPx()
                drawLine(Palette.Accent, Offset(0f, w / 2), Offset(size.width, w / 2), w)
                drawLine(Palette.Accent, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w)
            }
            .clickable(onClickLabel = stop, role = Role.Button, onClick = onStop)
            .padding(start = 24.dp, end = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Glyphs.icon("timer")!!, contentDescription = null, tint = Palette.Accent, modifier = Modifier.size(26.dp))
        Spacer(Modifier.width(16.dp))
        Text(
            if (more > 0) stringResource(R.string.timer_done_more, name, more) else stringResource(R.string.timer_done, name),
            style = MaterialTheme.typography.titleMedium, color = Palette.Text, maxLines = lines, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
        )
        Spacer(Modifier.width(16.dp))
        Box(Modifier.height(40.dp).background(Palette.Accent, MaterialTheme.shapes.medium).padding(horizontal = 20.dp), contentAlignment = Alignment.Center) {
            BarText(stop, color = Palette.OnAccent)
        }
    }
}

/** 危険の縞: 暗い赤の地に Danger の 45 度の斜線。 */
@Composable
private fun HazardStripes(modifier: Modifier) {
    Canvas(modifier.clipToBounds()) {
        drawRect(Palette.DangerShade)
        val step = 20.dp.toPx()
        val w = 8.dp.toPx()
        var x = -size.height
        while (x < size.width + size.height) {
            drawLine(Palette.Danger, Offset(x, size.height), Offset(x + size.height, 0f), w)
            x += step
        }
    }
}

// ---- 中身 ----

@Composable
private fun TabContent(ui: UiState, connector: Connector, padMode: Int, photo: Boolean, portrait: Boolean, onSong: () -> Unit, onTile: (DashTileDef) -> Unit, modifier: Modifier) {
    val tab = ui.tab
    // 非常停止の間は、ダッシュボードのほかの中身を薄くする(画面設計書 §4.1)
    val dim by animateFloatAsState(if (ui.panic && tab != null && tab != Tab.DASHBOARD) 0.4f else 1f, tween(200), label = "panicDim")
    // 知らせや ShowTab で勝手に替わったタブから戻っても、打ちかけの物が残るように
    val saved = rememberSaveableStateHolder()
    Box(modifier.graphicsLayer { alpha = dim }) {
        if (tab == null) {
            EmptyState(stringResource(R.string.tabs_none), Modifier.fillMaxSize(), Glyphs.Tune)
        } else {
            // 札の並びの向きから入ってくる(レールなら上か下、下のバーなら左か右)
            val step = with(LocalDensity.current) { 20.dp.roundToPx() }
            AnimatedContent(
                tab, Modifier.fillMaxSize(),
                transitionSpec = {
                    val from = if (targetState > initialState) step else -step
                    val move = tween<IntOffset>(220, easing = OUT)
                    ContentTransform(
                        fadeIn(tween(160)) + if (portrait) slideInHorizontally(move) { from } else slideInVertically(move) { from },
                        fadeOut(tween(80)), sizeTransform = null,
                    )
                },
                label = "tab",
            ) { t ->
                saved.SaveableStateProvider(t) {
                    when (t) {
                        Tab.PANEL -> PanelTab(ui, connector, onSong, Modifier.fillMaxSize())
                        Tab.MIXER -> MixerTab(ui, connector, Modifier.fillMaxSize())
                        Tab.PAD -> PadTab(ui, connector, padMode, Modifier.fillMaxSize())
                        // 切れている間はカメラを閉じる。非常停止の間は読んでも送らない
                        Tab.SCAN -> ScanTab(
                            photo, ui.scanHistory, ui.photo, connector.shot, live = ui.link == Link.ON, enabled = ui.usable && ui.features?.scan == true,
                            onScanned = connector::scanned, onShot = connector::keepShot, onSend = connector::sendShot, modifier = Modifier.fillMaxSize(),
                        )
                        Tab.DASHBOARD -> DashboardTab(ui, connector, onTile, Modifier.fillMaxSize())
                    }
                }
            }
        }
    }
}

/**
 * 切れている間の覆い。下の画面は見えるまま、触れても何も起きない。1 秒までの短い途切れでは何も出さず、長くなったら薄くして、様子と
 * 「今すぐ試す」「ホームへ」を出す。触らないまま 1 分たつと、この上に画面いっぱいの時計が出る(StandbyClock)。
 */
@Composable
private fun BoxScope.LostCover(ui: UiState, connector: Connector) {
    val waited = rememberUptime(1_000, running = true, ui.lostAt) - ui.lostAt
    Box(
        Modifier.matchParentSize().pointerInput(Unit) {
            awaitPointerEventScope { while (true) awaitPointerEvent().changes.forEach { it.consume() } }
        },
    ) {
        AnimatedVisibility(waited >= LOST_COVER_MS, enter = fadeIn(tween(180)), exit = fadeOut(tween(160))) {
            Column(
                Modifier.fillMaxSize().background(Palette.Bg.copy(alpha = 0.78f)).padding(24.dp).verticalScroll(rememberScrollState()),
                horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
            ) {
                Panel(Modifier.widthIn(max = 560.dp)) {
                    Row(Modifier.padding(start = 20.dp, top = 20.dp, end = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                        LampWell(if (ui.message != null) Tone.PROBLEM else if (waited >= LOST_CALM_MS) Tone.IDLE else Tone.BUSY)
                        Spacer(Modifier.width(20.dp))
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(stringResource(R.string.lost_title, ui.shownPc?.pcName.orEmpty()), style = MaterialTheme.typography.titleMedium, color = Palette.Text)
                            val minutes = (waited / 60_000).toInt()
                            val detail = ui.message?.let { text(it) } ?: when {
                                minutes < 1 -> stringResource(R.string.lost_seconds, (waited / 1000).toInt())
                                minutes < 60 -> stringResource(R.string.lost_minutes, minutes)
                                else -> stringResource(R.string.lost_hours, minutes / 60, minutes % 60)
                            }
                            Text(detail, style = MaterialTheme.typography.bodyMedium, color = if (ui.message != null) Palette.Warning else Palette.TextMuted)
                        }
                    }
                    Row(Modifier.fillMaxWidth().padding(20.dp), horizontalArrangement = Arrangement.spacedBy(16.dp, Alignment.End)) {
                        SecondaryButton(stringResource(R.string.lost_home), icon = Glyphs.Back) { connector.cancel() }
                        PrimaryButton(stringResource(R.string.lost_retry), icon = Glyphs.Retry) { connector.onForeground() }
                    }
                }
            }
        }
    }
}

// ---- タブの札 ----

private fun tabLabel(tab: Tab) = when (tab) {
    Tab.PANEL -> R.string.tab_panel
    Tab.MIXER -> R.string.tab_mixer
    Tab.DASHBOARD -> R.string.tab_dashboard
    Tab.SCAN -> R.string.tab_scan
    Tab.PAD -> R.string.tab_pad
}

private fun tabGlyph(tab: Tab): ImageVector = when (tab) {
    Tab.PANEL -> Glyphs.Panel
    Tab.MIXER -> Glyphs.Mixer
    Tab.DASHBOARD -> Glyphs.Dashboard
    Tab.SCAN -> Glyphs.Scan
    Tab.PAD -> Glyphs.Pad
}

/** レールの札 1 つに要る高さ(丸い地 34・間 4・字の行 17)と、「設定」の上に空ける分(札の高さの割合)。 */
private const val NAV_ITEM = 55f
private const val NAV_REST = 0.4f

/** 横向きのレール: 上にロゴ、記号つきのタブ、下の端に「設定」。右の縁に細い線。低い画面(横向きのスマートフォン)ではロゴを、それでも入らなければ字を出さない。 */
@Composable
private fun BoxScope.TabRail(visible: List<Tab>, selected: Tab?, mark: Boolean, connector: Connector) {
    val settings = stringResource(R.string.btn_settings)
    val labels = visible.map { stringResource(tabLabel(it)) }
    BoxWithConstraints(Modifier.align(Alignment.CenterStart).fillMaxHeight().width(RAIL)) {
        fun fits(h: Dp) = h.value / (visible.size + 1 + NAV_REST) >= NAV_ITEM
        val logo = fits(maxHeight - TOP_BAR)
        val size = if (logo || fits(maxHeight)) labelSize(labels + settings, RAIL.value - 14) else 0f
        val at = animateFloatAsState(visible.indexOf(selected).toFloat(), tween(220, easing = MOVE), label = "tabMark")
        Column(
            Modifier.fillMaxSize().background(Palette.Surface)
                .drawBehind { drawLine(Palette.Border, Offset(this.size.width - 0.5f, 0f), Offset(this.size.width - 0.5f, this.size.height), 1.dp.toPx()) }
                .selectableGroup(),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            if (logo) Box(Modifier.height(TOP_BAR), contentAlignment = Alignment.Center) {
                Image(painterResource(R.drawable.splash_logo), contentDescription = null, modifier = Modifier.size(34.dp))
            }
            val cell = Modifier.weight(1f, fill = false).fillMaxWidth().heightIn(max = 88.dp).fillMaxHeight()
            visible.forEachIndexed { i, tab -> NavItem(tabGlyph(tab), labels[i], size, tab == selected, mark && tab == Tab.DASHBOARD, rail = true, cell, { at.value - i }) { connector.selectTab(tab) } }
            Spacer(Modifier.weight(NAV_REST))
            NavItem(Glyphs.Tune, settings, size, selected = null, mark = false, rail = true, cell) { connector.openSettings() }
        }
    }
}

/** 縦向きの下のバー: 記号つきのタブと、右端に「設定」。上の縁に細い線。 */
@Composable
private fun BoxScope.TabBottomBar(visible: List<Tab>, selected: Tab?, mark: Boolean, connector: Connector) {
    val settings = stringResource(R.string.btn_settings)
    val labels = visible.map { stringResource(tabLabel(it)) }
    val size = labelSize(labels + settings, (LocalConfiguration.current.screenWidthDp / (visible.size + 1) - 4).toFloat())
    val at = animateFloatAsState(visible.indexOf(selected).toFloat(), tween(220, easing = MOVE), label = "tabMark")
    Row(
        Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(BOTTOM_BAR).background(Palette.Surface)
            .drawBehind { drawLine(Palette.Border, Offset(0f, 0.5f), Offset(this.size.width, 0.5f), 1.dp.toPx()) }
            .selectableGroup(),
    ) {
        val cell = Modifier.weight(1f).fillMaxHeight()
        visible.forEachIndexed { i, tab -> NavItem(tabGlyph(tab), labels[i], size, tab == selected, mark && tab == Tab.DASHBOARD, rail = false, cell, { at.value - i }) { connector.selectTab(tab) } }
        NavItem(Glyphs.Tune, settings, size, selected = null, mark = false, rail = false, cell) { connector.openSettings() }
    }
}

/** 札の字の大きさ: いちばん長い札が切れない大きさにそろえる(「ダッシュボード」)。 */
private fun labelSize(labels: List<String>, width: Float): Float = Fit.size(labels.maxOf { Fit.units(it) }, width, 13f)

/** タブの札 1 つ: 記号と字。選んだ物は青緑で、丸い地と縁の棒を付ける。[mark] は知らせの灯(FR-21)。[selected] が null ならタブではなくボタン(設定)。[textSize] が 0 なら字は出さず、読み上げの名前にする。
 * 選んだ印(丸い地と縁の棒)は、前に選んでいた札の所から滑ってくる。[away] はまだ離れている分(札いくつ分か)。札はどれも同じ大きさ。 */
@Composable
private fun NavItem(
    glyph: ImageVector, label: String, textSize: Float, selected: Boolean?, mark: Boolean, rail: Boolean, modifier: Modifier, away: () -> Float = { 0f }, onClick: () -> Unit,
) {
    val on = selected == true
    val ink = if (on) Palette.Accent else Palette.TextMuted
    val alert = stringResource(R.string.dash_mark)
    Column(
        modifier
            .then(if (selected == null) Modifier.clickable(role = Role.Button, onClick = onClick) else Modifier.selectable(on, role = Role.Tab, onClick = onClick))
            .drawBehind {
                if (!on) return@drawBehind
                val slide = if (rail) Offset(0f, away() * size.height) else Offset(away() * size.width, 0f)
                val t = 3.dp.toPx()
                val l = 36.dp.toPx()
                val at = if (rail) Offset(0f, (size.height - l) / 2) else Offset((size.width - l) / 2, 0f)
                drawRoundRect(Palette.Accent, at + slide, if (rail) Size(t, l) else Size(l, t), CornerRadius(t / 2))
                val pill = Size(56.dp.toPx(), 34.dp.toPx())
                val foot = if (textSize > 0f) (4f + textSize * 1.3f).dp.toPx() else 0f // 記号の下の、間と字の行
                drawRoundRect(
                    Palette.Accent.copy(alpha = 0.18f), Offset((size.width - pill.width) / 2, (size.height - pill.height - foot) / 2) + slide, pill, CornerRadius(pill.height / 2),
                )
            },
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically),
    ) {
        Box(Modifier.size(56.dp, 34.dp), contentAlignment = Alignment.Center) {
            Icon(glyph, contentDescription = label.takeIf { textSize == 0f }, tint = ink, modifier = Modifier.size(26.dp))
            if (mark) Lamp(Palette.Warning, lit = true, diameter = 12.dp, modifier = Modifier.align(Alignment.TopEnd).offset((-8).dp).semantics { contentDescription = alert })
        }
        if (textSize > 0f) Text(label, fontSize = dpSp(textSize), lineHeight = dpSp(textSize * 1.3f), fontWeight = FontWeight.Medium, color = ink, maxLines = 1, softWrap = false)
    }
}
