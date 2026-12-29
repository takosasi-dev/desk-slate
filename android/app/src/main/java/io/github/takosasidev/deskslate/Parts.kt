// 画面どうしで使い回す部品: 状態の灯(小さな丸のランプ)、見出しの行、入れ物のカード、スイッチ、厚みのあるボタン(操作卓の鍵)、フェーダーの入力、指に付いてくるページ。
// 押せる物は高さ 48dp 以上(行は 64dp)、間は 8dp の倍数でそろえる。動くのは押した手応えと状態の切り替わり(120〜220 ms)と、
// 「途中」の灯の明滅だけ(明滅の値は描く時に読み、描き直しだけにして組み直しを起こさない)。
package io.github.takosasidev.deskslate

import android.os.SystemClock
import androidx.annotation.StringRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.PagerDefaults
import androidx.compose.foundation.pager.PagerState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalViewConfiguration
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.lerp
import kotlin.math.abs
import kotlin.math.roundToInt
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** 端末の単調な時計(uptime の ms)。[running] の間だけ [periodMs] ごとに読み直し、[keys] が変わった時はすぐ読み直す。 */
@Composable
fun rememberUptime(periodMs: Long, running: Boolean, vararg keys: Any?): Long {
    var now by remember { mutableLongStateOf(SystemClock.uptimeMillis()) }
    LaunchedEffect(periodMs, running, *keys) {
        now = SystemClock.uptimeMillis()
        while (running) {
            delay(periodMs)
            now = SystemClock.uptimeMillis()
        }
    }
    return now
}

/** dp で決めた字の大きさ。升の大きさから決めた字だけに使う(端末の文字の大きさの設定で、升からはみ出さないように)。 */
@Composable
fun dpSp(dp: Float): TextUnit = with(LocalDensity.current) { dp.dp.toSp() }

/** キーボードが出ているか。 */
@Composable
fun rememberTyping(): Boolean {
    val ime = WindowInsets.ime
    val density = LocalDensity.current
    val open by remember(ime, density) { derivedStateOf { ime.getBottom(density) > 0 } }
    return open
}

/**
 * 端末の帯と切り欠きを避ける余白。帯を隠している([full])間は切り欠きだけにする(Android 10 までは、隠していても帯の高さが返ってくる)。
 * その Android でも、キーボードが出ている間は帯も出るので、よける。
 */
@Composable
fun Modifier.screenPadding(full: Boolean): Modifier =
    windowInsetsPadding(if (full && !rememberTyping()) WindowInsets.displayCutout else WindowInsets.systemBars.union(WindowInsets.displayCutout))

/** 押せる物の高さ(主のボタン。厚みの分を含む)。 */
val BUTTON_HEIGHT = 56.dp

/** ボタンの厚み(押すと沈む深さ)。 */
private val KEY_DEPTH = 4.dp

/** 状態の見せ方。色だけに頼らず、灯の形(消えた輪か点いた玉か、中の印)と文でも分ける(画面設計書 P1)。 */
enum class Tone { IDLE, BUSY, OK, PROBLEM }

/** 「途中」の文(これ以外の文はすべて、問題か断りの理由)。 */
private val BUSY_TEXTS = setOf(
    R.string.status_connecting, R.string.status_route_usb, R.string.status_route_last,
    R.string.status_route_manual, R.string.status_route_search, R.string.pair_searching,
)

/** 状態は Connector の UiState をそのまま読む(busy でも断りの文を出したままつなぎ直すことがあるので、文で決める)。 */
fun toneOf(ui: UiState): Tone {
    val id = ui.message?.id ?: return if (ui.busy) Tone.BUSY else Tone.IDLE
    return when (id) {
        in BUSY_TEXTS -> Tone.BUSY
        R.string.pair_done -> Tone.OK
        else -> Tone.PROBLEM
    }
}

fun toneColor(tone: Tone): Color = when (tone) {
    Tone.IDLE -> Palette.TextMuted
    Tone.BUSY -> Palette.Connecting
    Tone.OK -> Palette.Accent
    Tone.PROBLEM -> Palette.Warning
}

/** 灯の中の印(大きい灯だけに描く)。 */
enum class LampMark { NONE, CHECK, ALERT }

/**
 * 操作卓の小さな丸いランプ。[lit] が偽なら消えた灯(暗い玉に色の輪)、真なら点いた玉(光の滲みと上の照り)。
 * [pulse] はゆっくり明滅する(画面に 1 つまで)。[mark] は直径 18dp 以上のときだけ描く。
 */
@Composable
fun Lamp(color: Color, lit: Boolean, modifier: Modifier = Modifier, diameter: Dp = 14.dp, pulse: Boolean = false, mark: LampMark = LampMark.NONE) {
    val blink = if (pulse) {
        rememberInfiniteTransition(label = "lamp").animateFloat(1f, 0.35f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "lampAlpha")
    } else {
        null
    }
    // 明滅は描く時に読む(層を作らない: 層だと Canvas の外の滲みが四角く切れる。組み直しも起きない)
    Canvas(modifier.size(diameter)) {
        val r = size.minDimension / 2
        val glow = blink?.value ?: 1f
        if (lit) {
            drawCircle(color.copy(alpha = 0.22f * glow), radius = r * 1.55f)
            drawCircle(Palette.KeyShade, radius = r)
            drawCircle(color.copy(alpha = glow), radius = r * 0.86f)
            drawCircle(Palette.Text.copy(alpha = 0.38f), radius = r * 0.26f, center = center + Offset(-r * 0.32f, -r * 0.34f))
        } else {
            drawCircle(Palette.KeyShade, radius = r)
            drawCircle(color, radius = r * 0.86f - 1.dp.toPx(), style = Stroke(2.dp.toPx()))
        }
        if (diameter >= 18.dp) {
            val s = Stroke(r * 0.2f, cap = StrokeCap.Round)
            val ink = Palette.KeyShade
            when (mark) {
                LampMark.CHECK -> {
                    drawLine(ink, center + Offset(-r * 0.38f, 0f), center + Offset(-r * 0.08f, r * 0.3f), s.width, StrokeCap.Round)
                    drawLine(ink, center + Offset(-r * 0.08f, r * 0.3f), center + Offset(r * 0.42f, -r * 0.3f), s.width, StrokeCap.Round)
                }
                LampMark.ALERT -> {
                    drawLine(ink, center + Offset(0f, -r * 0.45f), center + Offset(0f, r * 0.1f), s.width, StrokeCap.Round)
                    drawCircle(ink, radius = s.width * 0.6f, center = center + Offset(0f, r * 0.42f))
                }
                LampMark.NONE -> Unit
            }
        }
    }
}

/** 状態の灯。待機は消えた灯、途中は点いて明滅、成立と問題は点いて印つき。色の変わり目は 200ms で移す。 */
@Composable
fun StateDot(tone: Tone, size: Dp = 14.dp) {
    val color by animateColorAsState(toneColor(tone), tween(200), label = "toneColor")
    Lamp(
        color, lit = tone != Tone.IDLE, diameter = size, pulse = tone == Tone.BUSY,
        mark = when (tone) {
            Tone.OK -> LampMark.CHECK
            Tone.PROBLEM -> LampMark.ALERT
            else -> LampMark.NONE
        },
    )
}

/** 灯を埋め込む台(計器の穴のような暗い角の升)。 */
@Composable
fun LampWell(tone: Tone) {
    Box(
        Modifier.size(56.dp).background(Palette.Bg, MaterialTheme.shapes.medium).border(1.dp, Palette.Border, MaterialTheme.shapes.medium),
        contentAlignment = Alignment.Center,
    ) { StateDot(tone, size = 24.dp) }
}

/** 記号を入れた角の升(行の頭の印)。 */
@Composable
fun GlyphTile(glyph: ImageVector, tint: Color = Palette.Accent, size: Dp = 48.dp) {
    Box(
        Modifier.size(size).background(Palette.SurfaceAlt, MaterialTheme.shapes.medium).border(1.dp, Palette.Border, MaterialTheme.shapes.medium),
        contentAlignment = Alignment.Center,
    ) { Icon(glyph, contentDescription = null, tint = tint, modifier = Modifier.size(size / 2)) }
}

/** 画面の上の行: (ロゴ)題名と右端の文字のボタン([action] が null なら出さない。[icon] は文字の前の記号)。 */
@Composable
fun ScreenHeader(
    title: String,
    @StringRes action: Int? = null,
    logo: Boolean = false,
    icon: ImageVector? = null,
    onAction: () -> Unit = {},
) {
    Row(Modifier.fillMaxWidth().heightIn(min = 72.dp), verticalAlignment = Alignment.CenterVertically) {
        if (logo) {
            Image(painterResource(R.drawable.splash_logo), contentDescription = null, modifier = Modifier.size(44.dp))
            Spacer(Modifier.width(16.dp))
        }
        Text(
            title, style = MaterialTheme.typography.headlineMedium,
            color = MaterialTheme.colorScheme.onBackground, modifier = Modifier.weight(1f),
        )
        action?.let {
            TextButton(onClick = onAction, modifier = Modifier.heightIn(min = 48.dp)) {
                icon?.let { g ->
                    Icon(g, contentDescription = null, modifier = Modifier.size(22.dp))
                    Spacer(Modifier.width(8.dp))
                }
                Text(stringResource(it), style = MaterialTheme.typography.labelLarge)
            }
        }
    }
}

/** 節の見出し: Accent の小さな字と、右へ伸びる細い線(カードの区切り)。 */
@Composable
fun SectionTitle(title: String, modifier: Modifier = Modifier) {
    Row(modifier.fillMaxWidth().padding(start = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(title, style = MaterialTheme.typography.titleSmall, color = Palette.Accent)
        Spacer(Modifier.width(12.dp))
        Box(Modifier.weight(1f).height(1.dp).background(Palette.Border))
    }
}

/** 見出しつきの入れ物(設定の節など)。 */
@Composable
fun Section(title: String?, content: @Composable ColumnScope.() -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        title?.let { SectionTitle(it) }
        Panel(content = content)
    }
}

/** 入れ物: Surface の地に細い枠。 */
@Composable
fun Panel(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = MaterialTheme.shapes.large,
        color = Palette.Surface,
        border = BorderStroke(1.dp, Palette.Border),
    ) {
        Column(content = content)
    }
}

/** 文言とスイッチの 1 行(A5 設定)。行のどこを押しても切り替わる。押せないときは行ごと薄くする。 */
@Composable
fun SettingSwitch(
    @StringRes label: Int,
    checked: Boolean,
    enabled: Boolean = true,
    supporting: String? = null,
    onChange: (Boolean) -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .heightIn(min = 64.dp)
            .toggleable(value = checked, enabled = enabled, role = Role.Switch, onValueChange = onChange)
            .padding(horizontal = 24.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            // 薄くするのは項目名だけ(押せない理由の添え書きは読めるまま)
            Text(
                stringResource(label), style = MaterialTheme.typography.bodyLarge,
                color = MaterialTheme.colorScheme.onSurface, modifier = Modifier.alpha(if (enabled) 1f else 0.5f),
            )
            supporting?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted) }
        }
        Spacer(Modifier.width(16.dp))
        DeskSwitch(checked, enabled)
    }
}

/** スイッチの見た目だけ(押すのは行の toggleable が受ける)。 */
@Composable
fun DeskSwitch(checked: Boolean, enabled: Boolean = true) {
    Switch(
        checked = checked, onCheckedChange = null, enabled = enabled,
        colors = SwitchDefaults.colors(
            checkedThumbColor = Palette.OnAccent, checkedTrackColor = Palette.Accent,
            uncheckedThumbColor = Palette.TextMuted, uncheckedTrackColor = Palette.SurfaceAlt, uncheckedBorderColor = Palette.Border,
        ),
    )
}

/** 中身が無い時の文。[busy] は待っている間の灯、[glyph] は記号の印(どちらか)。 */
@Composable
fun EmptyState(text: String, modifier: Modifier = Modifier, glyph: ImageVector? = null, busy: Boolean = false) {
    Column(modifier, horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically)) {
        if (busy) StateDot(Tone.BUSY, size = 20.dp)
        glyph?.let { GlyphBadge(it, Palette.TextMuted) }
        Text(
            text, style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center,
            modifier = Modifier.widthIn(max = 560.dp).padding(horizontal = 24.dp),
        )
    }
}

/** 勝手にめくり始めてから着くまでの間に、指が動かした長さ([by]。画素。途中で指が止めても、ページが付いてこない端でも数える)。めくっていない時は null。[hand] は、指が横に動かすたびに呼ぶ。 */
private class Turn(private val hand: () -> Unit) : NestedScrollConnection {
    var by: Float? = null

    /** 指で選んで知らせたページ。行き先がほかへ替わるか、断られたら -1。 */
    var told = -1

    override fun onPreScroll(available: Offset, source: NestedScrollSource): Offset {
        if (source == NestedScrollSource.UserInput && available.x != 0f) {
            hand()
            by = by?.plus(available.x)
        }
        return Offset.Zero
    }
}

/** ページの止まり方(約 0.25 秒)。指でめくった時も、勝手に替わる時も同じ。動いている間に触れた指は列を止めるだけで、鍵を押せないので、長引かせない。 */
private val TURN = spring(stiffness = Spring.StiffnessMedium, visibilityThreshold = 1f)

/**
 * 指に付いて動くページの列。[index] は出すべきページ(PC からの切り替えと札で変わる)、[ids] はページの ID の並び。
 * 指で動かして止まった所が [index] と違えば [onSettled] に知らせる(指の途中で PC が替えても、止まった所にそろう)。
 * めくれている途中に触れて止めただけなら、選んだ事にせず、離した後に続きをめくる。
 * [onHand] は、指でめくり始めた時と、止まって行き先が決まった時に呼ぶ(その間に行き先を替えると、めくって選んだページを奪う)。
 */
@Composable
fun PageRow(
    ids: List<String>, index: Int, onSettled: (String) -> Unit, modifier: Modifier, beyond: Int = 0, enabled: Boolean = true,
    onHand: (PagerState, Boolean) -> Unit = { _, _ -> }, page: @Composable (Int) -> Unit,
) {
    val latest by rememberUpdatedState(ids)
    val want by rememberUpdatedState(index)
    val settled by rememberUpdatedState(onSettled)
    val hand by rememberUpdatedState(onHand)
    // 覚えておかない(rememberPagerState は前の位置に戻る): いつも今のページから始める
    val pager = remember { PagerState(index) { latest.size } }
    val slop = LocalViewConfiguration.current.touchSlop
    val turn = remember { Turn { hand(pager, true) } }
    suspend fun turnTo(i: Int) {
        turn.by = 0f
        pager.animateScrollToPage(i, animationSpec = TURN)
    }
    LaunchedEffect(pager) {
        snapshotFlow { pager.isScrollInProgress }.collect { moving ->
            if (moving) return@collect
            val away = pager.currentPage != want
            val by = turn.by
            if (away && by != null && abs(by) <= slop) {
                launch { turnTo(want) }
            } else {
                turn.by = null
                if (away) latest.getOrNull(pager.currentPage)?.let {
                    turn.told = pager.currentPage
                    settled(it)
                }
            }
            // 知らせた所が [index] に入る次のコマで、止まったままずれていたら、そろえる(途中で幅が替わった・最後のページの先の間まで引いた・同じコマで元のページへ戻された)
            withFrameNanos {}
            if (want != turn.told) turn.told = -1
            if (pager.isScrollInProgress) return@collect
            if (pager.currentPage != want || pager.currentPageOffsetFraction != 0f) launch { turnTo(want) }
            hand(pager, false)
        }
    }
    // めくれ始めてすぐ前のページに戻った時は、いちばん近いページが同じでも、間で止まらないように動かす。
    // 指で選んだページが戻って来ただけの時は動かさない(そのコマまでの間に、もう次へはじいていることがある。ずれは上でそろえる)
    LaunchedEffect(index, ids.size) {
        if (turn.told != index && (pager.currentPage != index || pager.currentPageOffsetFraction != 0f)) turnTo(index)
    }
    val deck = LocalDeck.current
    DisposableEffect(pager, deck) {
        deck?.pager = pager
        onDispose {
            if (deck?.pager === pager) deck.pager = null
            hand(pager, false)
        }
    }
    HorizontalPager(
        pager, modifier.nestedScroll(turn), pageSpacing = DashGrid.GAP_DP.dp, beyondViewportPageCount = beyond, userScrollEnabled = enabled,
        flingBehavior = PagerDefaults.flingBehavior(pager, snapAnimationSpec = TURN),
    ) { page(it) }
}

/** PC から値が変わった時に、フェーダーの塗りとつまみが滑る時間(ミリ秒)。 */
private const val SLIDE_MS = 450

/** フェーダーの描く位置。PC からの変更はなめらかに動かし、指で動かしている間はそのまま追う。[number] は見せる数字。 */
class FaderPos(value: Int) {
    val shown = Animatable(value.toFloat())
    var dragging by mutableStateOf(false)
    val number by derivedStateOf { shown.value.roundToInt() }
}

@Composable
fun rememberFaderPos(value: Int): FaderPos {
    val pos = remember { FaderPos(value) }
    LaunchedEffect(value, pos.dragging) {
        if (pos.dragging) pos.shown.snapTo(value.toFloat()) else pos.shown.animateTo(value.toFloat(), tween(SLIDE_MS, easing = FastOutSlowInEasing))
    }
    return pos
}

/**
 * フェーダーの面。なぞった分だけ値が動き(溝の長さ = 100。触れただけでは跳ばない)、離したら [onRelease]。[vertical] でない時は左右になぞる。
 * [knob] はつまみの長さ、[travel] は 0〜100 をなぞる長さ(無ければ溝の長さ)。描くのは [draw](今の位置 0〜100 をもらう。動いている間は描き直しだけ)。読み上げでは 0〜100 の進み具合として扱える。
 */
@Composable
fun FaderArea(
    name: String, value: Int, pos: FaderPos, enabled: Boolean, vertical: Boolean, knob: Dp,
    onMove: (Int) -> Unit, onRelease: () -> Unit, modifier: Modifier, travel: Dp? = null, draw: DrawScope.(Float) -> Unit,
) {
    val current by rememberUpdatedState(value)
    val move by rememberUpdatedState(onMove)
    val release by rememberUpdatedState(onRelease)
    Canvas(
        modifier
            .semantics {
                contentDescription = name
                progressBarRangeInfo = ProgressBarRangeInfo(value.toFloat(), 0f..100f)
                if (enabled) {
                    setProgress { v ->
                        move(v.roundToInt().coerceIn(0, 100))
                        release()
                        true
                    }
                }
            }
            .pointerInput(enabled, vertical) {
                if (!enabled) return@pointerInput
                var start = 0
                var last = 0
                var total = 0f
                fun begin() {
                    start = current
                    last = current
                    total = 0f
                    pos.dragging = true
                }
                fun end() {
                    pos.dragging = false
                    release()
                }
                fun drag(change: PointerInputChange, up: Float) {
                    change.consume()
                    total += up
                    val track = travel?.toPx() ?: maxOf(1f, (if (vertical) size.height else size.width) - knob.toPx())
                    val v = (start + total / track * 100f).roundToInt().coerceIn(0, 100)
                    if (v != last) {
                        last = v
                        move(v)
                    }
                }
                // 作り直される時(非常停止・行が消える・タブが替わる)は終わりの知らせが来ないので、finally でも離す(二重でも何もしない)
                try {
                    if (vertical) {
                        detectVerticalDragGestures({ begin() }, ::end, ::end) { c, dy -> drag(c, -dy) }
                    } else {
                        detectHorizontalDragGestures({ begin() }, ::end, ::end) { c, dx -> drag(c, dx) }
                    }
                } finally {
                    end()
                }
            },
    ) { draw(pos.shown.value) }
}

/** フェーダーのつまみ(鍵と同じ作り: 下に影、上の縁が明るい面)。 */
fun DrawScope.knob(topLeft: Offset, size: Size) {
    val k = CornerRadius(6.dp.toPx())
    drawRoundRect(Palette.KeyShade, topLeft + Offset(0f, 3.dp.toPx()), size, k)
    drawRoundRect(Palette.KeyEdge, topLeft, size, k)
    val e = 1.5.dp.toPx()
    drawRoundRect(Palette.SurfaceAlt, topLeft + Offset(0f, e), Size(size.width, size.height - e), k)
}

/** 鍵の色: 面・上の縁・側面・文字・枠(無ければ null)と、枠の太さ。[light] は押した所に広がる光。 */
internal class KeyColors(val face: Color, val edge: Color, val side: Color, val ink: Color, val rim: Color?, val rimWidth: Dp = 1.dp, val light: Color = ink)

/** [off] から [on] へ点いていく途中の色([t] は 0〜1)。 */
internal fun lerp(off: KeyColors, on: KeyColors, t: Float): KeyColors = when {
    t <= 0f -> off
    t >= 1f -> on
    else -> KeyColors(
        lerp(off.face, on.face, t), lerp(off.edge, on.edge, t), lerp(off.side, on.side, t), lerp(off.ink, on.ink, t),
        lerp(off.rim ?: off.edge, on.rim ?: on.edge, t), lerp(off.rimWidth, on.rimWidth, t), lerp(off.light, on.light, t),
    )
}

/**
 * 操作卓の鍵のようなボタン。面の下に側面(厚み [KEY_DEPTH])が見え、上の縁が明るい。押している間は面が沈んで側面が隠れる。
 * 外の [modifier] の幅に従う(fillMaxWidth なら幅いっぱい、無ければ中身の幅)。
 */
@Composable
private fun DeckKey(label: String, colors: KeyColors, modifier: Modifier, icon: ImageVector?, enabled: Boolean = true, onClick: () -> Unit) {
    KeyCap({ colors }, modifier.alpha(if (enabled) 1f else 0.4f), enabled, onClick = onClick) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            icon?.let {
                Icon(it, contentDescription = null, tint = colors.ink, modifier = Modifier.size(22.dp))
                Spacer(Modifier.width(10.dp))
            }
            Text(label, style = MaterialTheme.typography.labelLarge, color = colors.ink)
        }
    }
}

/**
 * 鍵の形(面・側面・上の縁と、押すと沈む動き)に [content] を載せる。[enabled] が偽なら押せず、沈まない。[colors] は描く時に読む(点く・消える途中の色を渡せる)。
 * [padding] は面の左右の余白。[onLongClick] があれば、長く押した時(端末の「長押しと判断する時間」)に、離すのを待たずに 1 回呼ぶ([onClick] は呼ばない)。
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun KeyCap(
    colors: () -> KeyColors,
    modifier: Modifier,
    enabled: Boolean = true,
    padding: Dp = 24.dp,
    onClick: () -> Unit,
    longLabel: String? = null,
    onLongClick: (() -> Unit)? = null,
    content: @Composable () -> Unit,
) {
    val press = rememberPress()
    val input = if (onLongClick == null) {
        Modifier.press(press, enabled).clickable(null, indication = null, enabled = enabled, role = Role.Button, onClick = onClick)
    } else {
        Modifier.press(press, enabled, LocalViewConfiguration.current.longPressTimeoutMillis).combinedClickable(
            null, indication = null, enabled = enabled, role = Role.Button, onLongClickLabel = longLabel,
            onLongClick = {
                press.up(fired = true) // 働いた所で戻す(まだ指が触れていても、もう離してよいと分かるように)
                onLongClick()
            },
            onClick = onClick,
        )
    }
    KeyBody(colors, press, modifier, input, padding, content)
}

/** 長押しの線は、この割合まで進んでから出す(ふつうに押した時には見せない)。 */
private const val HOLD_FROM = 0.25f

/** 鍵の見た目だけ。沈み具合・触れた所の光・長押しの進み具合は [press] から描く時に読む。押す仕組みは [input] で渡す。 */
@Composable
internal fun KeyBody(colors: () -> KeyColors, press: Press, modifier: Modifier, input: Modifier, padding: Dp, content: @Composable () -> Unit) {
    val radius = 12.dp
    Box(
        modifier
            .heightIn(min = BUTTON_HEIGHT)
            .then(input)
            .drawBehind {
                // 側面: 面より厚みの分だけ下にずらした角丸
                val d = KEY_DEPTH.toPx()
                drawRoundRect(colors().side, Offset(0f, d), Size(size.width, size.height - d), CornerRadius(radius.toPx()))
            }
            .padding(bottom = KEY_DEPTH),
        propagateMinConstraints = true,
    ) {
        Box(
            Modifier
                .graphicsLayer { translationY = press.sink.value * KEY_DEPTH.toPx() }
                .drawWithCache {
                    val k = CornerRadius(radius.toPx())
                    val e = 1.5.dp.toPx()
                    val light = if (press.at.isSpecified) Brush.radialGradient(listOf(colors().light, colors().light.copy(alpha = 0f)), press.at, 80.dp.toPx()) else null
                    onDrawWithContent {
                        val c = colors()
                        // 上の縁(光の当たる側)を残して面を塗る
                        drawRoundRect(c.edge, cornerRadius = k)
                        drawRoundRect(c.face, Offset(0f, e), Size(size.width, size.height - e), k)
                        c.rim?.let {
                            val w = c.rimWidth.toPx()
                            drawRoundRect(it, Offset(w / 2, w / 2), Size(size.width - w, size.height - w), CornerRadius(radius.toPx() - w / 2), Stroke(w))
                        }
                        // 押している間は面を少し暗くし、触れた所から光を広げる
                        val sink = press.sink.value
                        if (sink > 0f) {
                            drawRoundRect(Palette.KeyShade.copy(alpha = 0.18f * sink), cornerRadius = k)
                            light?.let { drawRoundRect(it, cornerRadius = k, alpha = 0.34f * sink) }
                        }
                        drawContent()
                        val hold = press.hold.value
                        if (hold > HOLD_FROM && hold < 1f) {
                            val side = 12.dp.toPx()
                            levelLine(Offset(side, size.height - 8.dp.toPx()), size.width - 2 * side, (hold - HOLD_FROM) / (1f - HOLD_FROM), Palette.Text)
                        }
                    }
                }
                .padding(horizontal = padding),
            contentAlignment = Alignment.Center,
        ) { content() }
    }
}

/** 鍵の下の縁の細い線(高さ 3dp)。[fraction] は 0〜1。[from] は塗り始める所(真ん中からなら 0.5。その時は、動かしていなくても点を残す)。 */
internal fun DrawScope.levelLine(at: Offset, width: Float, fraction: Float, color: Color, from: Float = 0f) {
    val h = 3.dp.toPx()
    val r = CornerRadius(h / 2)
    drawRoundRect(Palette.KeyShade, at, Size(width, h), r)
    if (fraction > 0f || from > 0f) drawRoundRect(color, at + Offset(width * minOf(from, fraction), 0f), Size(maxOf(width * abs(fraction - from), h), h), r)
}

/** 記号だけの四角い鍵(再生の操作・閉じる・消音)。[color] があれば色つき。押せないときは薄くする。 */
@Composable
fun GlyphKey(glyph: ImageVector, contentDescription: String, enabled: Boolean, color: Color? = null, onClick: () -> Unit) {
    val colors = if (color == null) DARK_KEY else tinted(color)
    KeyCap({ colors }, Modifier.size(BUTTON_HEIGHT).alpha(if (enabled) 1f else 0.35f), enabled, padding = 0.dp, onClick = onClick) {
        Icon(glyph, contentDescription = contentDescription, tint = colors.ink, modifier = Modifier.size(24.dp))
    }
}

/** 字だけの鍵(テンキー)。[color] があれば色つき、無ければ暗い鍵。中身の幅に頼らず [modifier] の大きさに従う。 */
@Composable
fun TextKey(text: String, modifier: Modifier, style: TextStyle, color: Color? = null, enabled: Boolean = true, onClick: () -> Unit) {
    val colors = if (color == null) DARK_KEY else tinted(color)
    KeyCap({ colors }, modifier, enabled, padding = 0.dp, onClick = onClick) {
        Text(text, style = style, color = colors.ink, maxLines = 1)
    }
}

/** 中身を呼ぶ側が置く鍵(プリセットの名前とデバイス名の 2 行など)。[color] があれば色つき、無ければ暗い鍵。 */
@Composable
fun ContentKey(modifier: Modifier, color: Color? = null, enabled: Boolean = true, onClick: () -> Unit, content: @Composable () -> Unit) {
    val colors = if (color == null) DARK_KEY else tinted(color)
    KeyCap({ colors }, modifier, enabled, padding = 12.dp, onClick = onClick, content = content)
}

/**
 * 押している間だけ効く鍵の、指の見方: 触れたら [onDown]、離れた・外へ出た・取り消された・押せなくなった・画面から外れたら [onUp](どの終わり方でも 1 回)。
 */
@Composable
private fun holdInput(press: Press, enabled: Boolean, onDown: () -> Unit, onUp: () -> Unit): Modifier {
    val down by rememberUpdatedState(onDown)
    val up by rememberUpdatedState(onUp)
    return Modifier.pointerInput(press, enabled) {
        if (!enabled) return@pointerInput
        awaitEachGesture {
            val touch = awaitFirstDown()
            touch.consume()
            press.at = touch.position
            down()
            try {
                waitForUpOrCancellation()?.consume()
            } finally {
                up()
            }
        }
    }
}

/** 押している間だけ効く鍵(パッドの「左」「右」)。押したままの見た目で沈む。 */
@Composable
fun HoldKey(label: String, modifier: Modifier, enabled: Boolean, onDown: () -> Unit, onUp: () -> Unit) {
    val press = rememberPress()
    val input = holdInput(
        press, enabled,
        onDown = {
            press.down()
            onDown()
        },
        onUp = {
            press.up()
            onUp()
        },
    )
    KeyBody({ DARK_KEY }, press, modifier.alpha(if (enabled) 1f else 0.5f).semantics { role = Role.Button }, input, 24.dp) {
        Text(label, style = MaterialTheme.typography.titleMedium, color = DARK_KEY.ink)
    }
}

/**
 * パネルの押している間だけ効く鍵。触れる・離すは [HoldKey] と同じ決まり(ページをなぞった時は取り消し)。
 * 沈むのは [sunk] の間(押せたか・断られたかは呼ぶ側が決める)。読み上げには [stateDescription] を添える。
 */
@Composable
internal fun PanelHoldKey(
    colors: () -> KeyColors, sunk: Boolean, stateDescription: String, modifier: Modifier, enabled: Boolean, onDown: () -> Unit, onUp: () -> Unit, content: @Composable () -> Unit,
) {
    val press = rememberPress()
    LaunchedEffect(sunk && enabled) { if (sunk && enabled) press.down() else press.up() }
    val spoken = modifier.semantics(mergeDescendants = true) {
        role = Role.Button
        this.stateDescription = stateDescription
    }
    KeyBody(colors, press, spoken, holdInput(press, enabled, onDown, onUp), 8.dp, content)
}

private val DARK_KEY = KeyColors(Palette.SurfaceAlt, Palette.KeyEdge, Palette.KeyShade, Palette.Text, Palette.TextMuted.copy(alpha = 0.35f))

/** 色つきの鍵: 面に [color] をうっすら混ぜ、上の縁と枠をその色にする。[lit] は点いている間: 面の色を濃く、枠を太くする。 */
internal fun tinted(color: Color, lit: Boolean = false) = KeyColors(
    color.copy(alpha = if (lit) 0.36f else 0.14f).compositeOver(Palette.SurfaceAlt), color.copy(alpha = if (lit) 0.9f else 0.5f), Palette.KeyShade, color,
    if (lit) color else color.copy(alpha = 0.55f), if (lit) 3.dp else 1.dp,
)

/** 主のボタン(Accent の鍵)。押せない([enabled] が偽)ときは薄くする。 */
@Composable
fun PrimaryButton(label: String, modifier: Modifier = Modifier, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit) {
    DeckKey(label, KeyColors(Palette.Accent, Palette.AccentHover, Palette.AccentShade, Palette.OnAccent, null, light = Palette.Text), modifier, icon, enabled, onClick)
}

/** 二番目のボタン(暗い鍵)。[color] は文字と枠の色(切断・解除など。既定は本文の色と、補足の色を薄めた枠)。押せないときは薄くする。 */
@Composable
fun SecondaryButton(
    label: String, modifier: Modifier = Modifier, color: Color? = null, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit,
) {
    DeckKey(label, if (color == null) DARK_KEY else tinted(color), modifier, icon, enabled, onClick)
}

/** 文言の中の引数(アドレス・日付・版の数字)だけを等幅にする。 */
@Composable
fun monoArgs(@StringRes id: Int, vararg args: Any): AnnotatedString {
    val s = stringResource(id, *args)
    return buildAnnotatedString {
        append(s)
        // 前の引数の後ろから探す(「0.1.0」の後の「1」が版の中に当たらないように)
        var from = 0
        args.forEach { a ->
            val t = a.toString()
            val i = s.indexOf(t, from)
            if (i >= 0) {
                addStyle(SpanStyle(fontFamily = FontFamily.Monospace), i, i + t.length)
                from = i + t.length
            }
        }
    }
}

/** 丸い記号の印(空の状態などで使う)。 */
@Composable
fun GlyphBadge(glyph: ImageVector, tint: Color, size: Dp = 64.dp) {
    Box(
        Modifier.size(size).background(tint.copy(alpha = 0.12f), CircleShape).border(1.dp, tint.copy(alpha = 0.4f), CircleShape),
        contentAlignment = Alignment.Center,
    ) { Icon(glyph, contentDescription = null, tint = tint, modifier = Modifier.size(size / 2)) }
}
