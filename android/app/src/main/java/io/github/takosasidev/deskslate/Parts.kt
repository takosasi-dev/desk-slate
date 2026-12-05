// 画面どうしで使い回す部品: 状態の灯(小さな丸のランプ)、見出しの行、入れ物のカード、スイッチの行、厚みのあるボタン(操作卓の鍵)。
// 押せる物は高さ 48dp 以上(行は 64dp)、間は 8dp の倍数でそろえる。動くのは押した手応えと状態の切り替わり(120〜220 ms)と、
// 「途中」の灯の明滅だけ(明滅の値は描く時に読み、描き直しだけにして組み直しを起こさない)。
package io.github.takosasidev.deskslate

import androidx.annotation.StringRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** 押せる物の高さ(主のボタン。厚みの分を含む)。 */
val BUTTON_HEIGHT = 56.dp

/** ボタンの厚み(押すと沈む深さ)。 */
private val KEY_DEPTH = 4.dp

/** 状態の見せ方。色だけに頼らず、灯の形(消えた輪か点いた玉か、中の印)と文でも分ける(画面設計書 P1)。 */
enum class Tone { IDLE, BUSY, OK, PROBLEM }

/** 「途中」の文(これ以外の文はすべて、問題か断りの理由)。 */
private val BUSY_TEXTS = setOf(
    R.string.status_connecting, R.string.status_route_usb, R.string.status_route_last,
    R.string.status_route_manual, R.string.status_route_search, R.string.status_reconnecting,
    R.string.pair_searching,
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
        Switch(
            checked = checked,
            onCheckedChange = null, // 行の toggleable が受ける
            enabled = enabled,
            colors = SwitchDefaults.colors(
                checkedThumbColor = Palette.OnAccent,
                checkedTrackColor = Palette.Accent,
                uncheckedThumbColor = Palette.TextMuted,
                uncheckedTrackColor = Palette.SurfaceAlt,
                uncheckedBorderColor = Palette.Border,
            ),
        )
    }
}

/** 鍵の色: 面・上の縁・側面・文字・枠(無ければ null)。 */
private class KeyColors(val face: Color, val edge: Color, val side: Color, val ink: Color, val rim: Color?)

/**
 * 操作卓の鍵のようなボタン。面の下に側面(厚み [KEY_DEPTH])が見え、上の縁が明るい。押している間は面が沈んで側面が隠れる(90ms)。
 * 外の [modifier] の幅に従う(fillMaxWidth なら幅いっぱい、無ければ中身の幅)。
 */
@Composable
private fun DeckKey(label: String, colors: KeyColors, modifier: Modifier, icon: ImageVector?, enabled: Boolean = true, onClick: () -> Unit) {
    KeyCap(colors, modifier.alpha(if (enabled) 1f else 0.4f), enabled, onClick = onClick) {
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
 * 鍵の形(面・側面・上の縁と、押すと沈む動き)に [content] を載せる。[enabled] が偽なら押せず、沈まない。
 * [padding] は面の左右の余白。
 */
@Composable
private fun KeyCap(
    colors: KeyColors,
    modifier: Modifier,
    enabled: Boolean = true,
    padding: Dp = 24.dp,
    onClick: () -> Unit,
    content: @Composable () -> Unit,
) {
    val source = remember { MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState()
    KeyBody(
        colors, pressed && enabled, modifier,
        Modifier.clickable(interactionSource = source, indication = null, enabled = enabled, role = Role.Button, onClick = onClick),
        padding, content,
    )
}

/** 鍵の見た目だけ([sunk] の間は面が沈む)。押す仕組みは [input] で渡す。 */
@Composable
private fun KeyBody(colors: KeyColors, sunk: Boolean, modifier: Modifier, input: Modifier, padding: Dp, content: @Composable () -> Unit) {
    val sink by animateFloatAsState(if (sunk) 1f else 0f, tween(90), label = "keySink")
    val radius = 12.dp
    Box(
        modifier
            .heightIn(min = BUTTON_HEIGHT)
            .then(input)
            .drawBehind {
                // 側面: 面より厚みの分だけ下にずらした角丸
                val d = KEY_DEPTH.toPx()
                drawRoundRect(colors.side, Offset(0f, d), Size(size.width, size.height - d), CornerRadius(radius.toPx()))
            }
            .padding(bottom = KEY_DEPTH),
        propagateMinConstraints = true,
    ) {
        Box(
            Modifier
                .graphicsLayer { translationY = sink * KEY_DEPTH.toPx() }
                .drawBehind {
                    val k = CornerRadius(radius.toPx())
                    val e = 1.5.dp.toPx()
                    // 上の縁(光の当たる側)を残して面を塗る
                    drawRoundRect(colors.edge, cornerRadius = k)
                    drawRoundRect(colors.face, Offset(0f, e), Size(size.width, size.height - e), k)
                    colors.rim?.let { drawRoundRect(it, cornerRadius = k, style = Stroke(1.dp.toPx())) }
                    // 押している間は面を少し暗くする
                    if (sink > 0f) drawRoundRect(Palette.KeyShade.copy(alpha = 0.18f * sink), cornerRadius = k)
                }
                .padding(horizontal = padding),
            contentAlignment = Alignment.Center,
        ) { content() }
    }
}

/**
 * パネルのボタンの鍵: 面に [color] をうっすら混ぜ、上の縁と枠をその色にする(色つきの二番目のボタンと同じ作り)。
 * 中身(記号とラベル)は呼ぶ側が置く。
 */
@Composable
fun TintedKey(color: Color, modifier: Modifier = Modifier, enabled: Boolean = true, onClick: () -> Unit, content: @Composable () -> Unit) {
    KeyCap(tinted(color), modifier, enabled, padding = 8.dp, onClick = onClick, content = content)
}

/** 記号だけの四角い鍵(ページの「<」「>」)。押せないときは薄くする。 */
@Composable
fun GlyphKey(glyph: ImageVector, contentDescription: String, enabled: Boolean, onClick: () -> Unit) {
    val colors = KeyColors(Palette.SurfaceAlt, Palette.KeyEdge, Palette.KeyShade, Palette.Text, Palette.TextMuted.copy(alpha = 0.35f))
    KeyCap(colors, Modifier.size(width = 64.dp, height = BUTTON_HEIGHT).alpha(if (enabled) 1f else 0.35f), enabled, padding = 0.dp, onClick = onClick) {
        Icon(glyph, contentDescription = contentDescription, tint = colors.ink, modifier = Modifier.size(24.dp))
    }
}

/** 字だけの鍵(テンキー)。[color] があれば色つき、無ければ暗い鍵。中身の幅に頼らず [modifier] の大きさに従う。 */
@Composable
fun TextKey(text: String, modifier: Modifier, style: TextStyle, color: Color? = null, enabled: Boolean = true, onClick: () -> Unit) {
    val colors = if (color == null) darkKey() else tinted(color)
    KeyCap(colors, modifier, enabled, padding = 0.dp, onClick = onClick) {
        Text(text, style = style, color = colors.ink, maxLines = 1)
    }
}

/** 中身を呼ぶ側が置く鍵(プリセットの名前とデバイス名の 2 行など)。[color] があれば色つき、無ければ暗い鍵。 */
@Composable
fun ContentKey(modifier: Modifier, color: Color? = null, enabled: Boolean = true, onClick: () -> Unit, content: @Composable () -> Unit) {
    KeyCap(if (color == null) darkKey() else tinted(color), modifier, enabled, padding = 12.dp, onClick = onClick, content = content)
}

/**
 * 押している間だけ効く鍵(パッドの「左」「右」)。指が触れたら [onDown]、離れた・外へ出た・取り消された・押せなくなったら [onUp]
 * (どの終わり方でも 1 回)。押したままの見た目で沈む。
 */
@Composable
fun HoldKey(label: String, modifier: Modifier, enabled: Boolean, onDown: () -> Unit, onUp: () -> Unit) {
    var pressed by remember { mutableStateOf(false) }
    val down by rememberUpdatedState(onDown)
    val up by rememberUpdatedState(onUp)
    val input = Modifier.semantics { role = Role.Button }.pointerInput(enabled) {
        if (!enabled) return@pointerInput
        awaitEachGesture {
            awaitFirstDown().consume()
            pressed = true
            down()
            try {
                waitForUpOrCancellation()?.consume()
            } finally {
                pressed = false
                up()
            }
        }
    }
    val colors = darkKey()
    KeyBody(colors, pressed, modifier.alpha(if (enabled) 1f else 0.5f), input, 24.dp) {
        Text(label, style = MaterialTheme.typography.titleMedium, color = colors.ink)
    }
}

/**
 * パネルの押している間だけ効く鍵(色は [TintedKey] と同じ)。触れる・離すは [HoldKey] と同じ決まり(ページをなぞった時は取り消し)。
 * 沈むのは [sunk] の間(押せたか・断られたかは呼ぶ側が決める)。読み上げには [stateDescription] を添える。
 */
@Composable
fun TintedHoldKey(
    color: Color,
    sunk: Boolean,
    stateDescription: String,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    onDown: () -> Unit,
    onUp: () -> Unit,
    content: @Composable () -> Unit,
) {
    val down by rememberUpdatedState(onDown)
    val up by rememberUpdatedState(onUp)
    val input = Modifier.semantics(mergeDescendants = true) {
        role = Role.Button
        this.stateDescription = stateDescription
    }.pointerInput(enabled) {
        if (!enabled) return@pointerInput
        awaitEachGesture {
            awaitFirstDown().consume()
            down()
            try {
                waitForUpOrCancellation()?.consume()
            } finally {
                // 画面から外れた(タブ・ページ・並びが変わった)時も、取り消しとしてここを通る
                up()
            }
        }
    }
    KeyBody(tinted(color), sunk && enabled, modifier, input, 8.dp, content)
}

private fun darkKey() = KeyColors(Palette.SurfaceAlt, Palette.KeyEdge, Palette.KeyShade, Palette.Text, Palette.TextMuted.copy(alpha = 0.35f))

private fun tinted(color: Color) =
    KeyColors(color.copy(alpha = 0.14f).compositeOn(Palette.SurfaceAlt), color.copy(alpha = 0.5f), Palette.KeyShade, color, color.copy(alpha = 0.55f))

/** 主のボタン(Accent の鍵)。押せない([enabled] が偽)ときは薄くする。 */
@Composable
fun PrimaryButton(label: String, modifier: Modifier = Modifier, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit) {
    DeckKey(label, KeyColors(Palette.Accent, Palette.AccentHover, Palette.AccentShade, Palette.OnAccent, null), modifier, icon, enabled, onClick)
}

/** 二番目のボタン(暗い鍵)。[color] は文字と枠の色(切断・解除など。既定は本文の色と、補足の色を薄めた枠)。押せないときは薄くする。 */
@Composable
fun SecondaryButton(
    label: String, modifier: Modifier = Modifier, color: Color? = null, icon: ImageVector? = null, enabled: Boolean = true, onClick: () -> Unit,
) {
    val colors = if (color == null) {
        KeyColors(Palette.SurfaceAlt, Palette.KeyEdge, Palette.KeyShade, Palette.Text, Palette.TextMuted.copy(alpha = 0.35f))
    } else {
        // 色つきは面にうっすら色を混ぜる
        tinted(color)
    }
    DeckKey(label, colors, modifier, icon, enabled, onClick)
}

/** 半透明の色を不透明な地に重ねた色(鍵の面を 1 回で塗るため)。 */
private fun Color.compositeOn(bg: Color): Color = Color(
    red = red * alpha + bg.red * (1 - alpha),
    green = green * alpha + bg.green * (1 - alpha),
    blue = blue * alpha + bg.blue * (1 - alpha),
)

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
