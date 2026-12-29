// 音量のつまみの鍵(1 マスで音量を回す): 上下になぞって動かし、軽く押すと消音。目盛りの輪と、今の所を指すつまみ、その上に数字と記号、下にラベル。
// 輪の入らない低い升と細い升では、値の鍵(PanelScreen.kt の ValueFace)と同じ形にし、下の縁の線で見せる。その線(LevelLine)は、走っているタイマーの残りにも使う。
// キーのつまみ(TurnKey)は終わりの無い輪: なぞった分だけ輪が回り、1 目盛りごとに 1 段。
// 状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animate
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlin.math.cos
import kotlin.math.roundToInt
import kotlin.math.sin

/** 0 から 100 まで動かすのになぞる長さ(升の高さによらない。升の外まで出てよい)。 */
private val TRAVEL = 240.dp

/** 目盛りの数(下の 90 度を開けて、左下から右下まで)。 */
private const val TICKS = 25

/**
 * [name] は読み上げの名前、[level] は 0〜100(負なら、今は動かせない)。[muted] の間は灰色にし、記号を消音の物に替える(色だけに頼らない)。
 * なぞっている間は鍵が沈んだまま。押した事にはしない。[mid] は真ん中のあるつまみ([MidDial]): 真ん中から動かした側へ点き、軽く押すと真ん中へ戻る。
 */
@Composable
internal fun DialKey(
    name: String, label: String, color: Color, glyph: ImageVector?, art: ImageBitmap?, level: Int, muted: Boolean, mid: Boolean, fit: KeyFit, enabled: Boolean, modifier: Modifier,
    onPress: () -> Unit, onMove: (Int) -> Unit, onEnd: () -> Unit,
) {
    val alive = level >= 0
    val pos = rememberFaderPos(maxOf(0, level))
    val press = rememberPress()
    val colors = remember(color) { tinted(color) }
    val dial = remember(fit, label.isBlank()) { DialFit.of(fit, label.isNotBlank()) }
    val ink = animateColorAsState(if (muted) Palette.TextMuted else color, tween(180), label = "dialInk")
    val tap = if (mid) stringResource(R.string.panel_dial_center) else stringResource(if (muted) R.string.mixer_unmute_desc else R.string.mixer_mute_desc, name)
    KeyBody(
        { colors }, press, modifier,
        Modifier.press(press, enabled) { pos.dragging }.clickable(null, indication = null, enabled = enabled, onClickLabel = tap, role = Role.Button, onClick = onPress), padding = 0.dp,
    ) {
        FaderArea(
            if (mid) name else stringResource(R.string.mixer_volume_desc, name), maxOf(0, level), pos, enabled && alive, vertical = true, knob = 0.dp,
            onMove = { onMove(if (mid) MidDial.caught(it) else it) },
            onRelease = {
                press.up() // 組み直しを待たない(すばやくはじくと、始まりと終わりが同じコマに収まって、なぞった事に気づけない)
                onEnd()
            },
            modifier = if (mid && alive) Modifier.fillMaxSize().semantics { stateDescription = MidDial.number(level) } else Modifier.fillMaxSize(), travel = TRAVEL,
        ) {}
        Box(Modifier.fillMaxSize().clearAndSetSemantics {}, contentAlignment = Alignment.Center) {
            val soft = Modifier.alpha(if (alive) 1f else 0.55f)
            if (dial == null) {
                Box(soft.padding(horizontal = KeyFit.PAD.dp)) {
                    ValueFace(label, fit, if (mid) MidDial.UNITS else 1.8f, if (muted) Palette.TextMuted else Palette.Text.copy(alpha = 0.82f), if (muted || art != null || glyph != null) { side -> DialMark(glyph, art, muted, side) } else null) {
                        DialNumber(pos, alive, it, muted, mid)
                    }
                }
                if (alive) LevelLine({ pos.shown.value / 100f }, { ink.value }, Modifier.align(Alignment.BottomCenter).padding(horizontal = 12.dp), from = if (mid) 0.5f else 0f)
            } else Column(soft, horizontalAlignment = Alignment.CenterHorizontally) {
                Box(Modifier.size((dial.radius * 2).dp, (dial.radius * (1 + DialFit.FOOT)).dp), contentAlignment = Alignment.TopCenter) {
                    Canvas(Modifier.fillMaxSize()) { drawDial(if (alive) pos.shown.value else null, dial.radius.dp.toPx(), ink.value, mid) }
                    Column(Modifier.padding(top = (dial.radius - dial.middle / 2).dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        DialNumber(pos, alive, if (mid) dial.number * DialFit.MID else dial.number, muted, mid)
                        DialMark(glyph, art, muted, dial.glyph.dp)
                    }
                }
                if (label.isNotBlank()) DialLabel(label, fit, if (muted) Palette.TextMuted else Palette.Text)
            }
        }
    }
}

/** 輪の下のラベル(1 行)。 */
@Composable
private fun DialLabel(label: String, fit: KeyFit, color: Color) {
    val size = remember(label, fit) { fit.labelFor(label, 1) }
    Text(
        label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold,
        color = color, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(horizontal = KeyFit.PAD.dp),
    )
}

/** 数字だけを組み直すために分ける(なめらかに動く間、毎回変わる)。 */
@Composable
private fun DialNumber(pos: FaderPos, alive: Boolean, size: Float, muted: Boolean, mid: Boolean) {
    Text(
        if (!alive) DashFormat.NONE else if (mid) MidDial.number(pos.number) else pos.number.toString(), fontSize = dpSp(size), lineHeight = dpSp(size * ValueFit.LINE), fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.SemiBold, color = if (muted) Palette.TextMuted else Palette.Text, maxLines = 1, softWrap = false,
    )
}

@Composable
private fun DialMark(glyph: ImageVector?, art: ImageBitmap?, muted: Boolean, side: Dp) {
    val mark = Modifier.size(side)
    if (muted) Icon(Glyphs.icon("mute")!!, contentDescription = null, tint = Palette.Warning, modifier = mark)
    else if (art != null) Image(art, contentDescription = null, modifier = mark)
    else if (glyph != null) Icon(glyph, contentDescription = null, tint = Palette.TextMuted, modifier = mark)
}

/** キーのつまみを 1 段回すのになぞる長さ。 */
private val STEP = 12.dp

/** 1 周の目盛りの数(1 段で 1 つ分回る)。 */
private const val TURN_TICKS = 30

/** キーのつまみの回り具合。[turned] は回した段(上が正。端数はなぞっている途中)、[rests] は離した回数。 */
private class TurnPos {
    var turned by mutableFloatStateOf(0f)
    var dragging by mutableStateOf(false)
    var rests by mutableIntStateOf(0)
}

/**
 * キーのつまみの鍵: 上下になぞると [STEP] ごとに [onTurn](上が正)、軽く押すと [onPress]。指の速さのままで、離した後に滑って回り続けはしない(キーを送り続けないため)。
 * 輪の入らない低い升では、ふつうの鍵と同じ形にし、下の縁の刻みが動く。
 */
@Composable
internal fun TurnKey(
    name: String, label: String, color: Color, glyph: ImageVector?, art: ImageBitmap?, fit: KeyFit, enabled: Boolean, modifier: Modifier,
    onPress: () -> Unit, onBegin: () -> Unit, onTurn: (Int) -> Unit, onEnd: () -> Unit,
) {
    val pos = remember { TurnPos() }
    val press = rememberPress()
    val colors = remember(color) { tinted(color) }
    val dial = remember(fit, label.isBlank()) { DialFit.of(fit, label.isNotBlank()) }
    val begin by rememberUpdatedState(onBegin)
    val turn by rememberUpdatedState(onTurn)
    val end by rememberUpdatedState(onEnd)
    val up = stringResource(R.string.panel_turn_up)
    val down = stringResource(R.string.panel_turn_down)
    // 離したら、いちばん近い目盛りに収まる。途中で触れ直せば、そこから回る
    LaunchedEffect(pos.dragging, pos.rests) {
        if (!pos.dragging) animate(pos.turned, pos.turned.roundToInt().toFloat(), animationSpec = tween(140, easing = OUT)) { v, _ -> pos.turned = v }
    }
    KeyBody(
        { colors }, press, modifier,
        Modifier.press(press, enabled) { pos.dragging }
            .semantics {
                contentDescription = name
                fun step(label: String, steps: Int) = CustomAccessibilityAction(label) {
                    onBegin()
                    onTurn(steps)
                    onEnd()
                    true
                }
                if (enabled) customActions = listOf(step(up, 1), step(down, -1))
            }
            .clickable(null, indication = null, enabled = enabled, role = Role.Button, onClick = onPress)
            .pointerInput(enabled) {
                if (!enabled) return@pointerInput
                var sent = 0
                var moved = 0f
                var from = 0f
                fun stop() {
                    if (pos.dragging) pos.rests++
                    pos.dragging = false
                    press.up()
                    end()
                }
                // 作り直される時(非常停止など)は終わりの知らせが来ないので、finally でも離す(二重でも何もしない)
                try {
                    detectVerticalDragGestures(
                        {
                            sent = 0
                            moved = 0f
                            from = pos.turned
                            pos.dragging = true
                            begin()
                        },
                        ::stop, ::stop,
                    ) { c, dy ->
                        c.consume()
                        moved -= dy
                        val steps = moved / STEP.toPx()
                        pos.turned = from + steps
                        val n = (steps - sent).toInt() // 最後の段から丸 1 段動いた時だけ(境で指が揺れても、行き来しない)
                        if (n != 0) {
                            sent += n
                            turn(n)
                        }
                    }
                } finally {
                    stop()
                }
            },
        padding = 0.dp,
    ) {
        Box(Modifier.fillMaxSize().clearAndSetSemantics {}, contentAlignment = Alignment.Center) {
            if (dial == null) {
                Box(Modifier.fillMaxSize().padding(horizontal = KeyFit.PAD.dp).offset(y = (-4).dp), contentAlignment = Alignment.Center) { KeyFace(label, null, glyph, art, fit, color, Modifier) }
                Canvas(Modifier.fillMaxSize()) { drawTurnTicks(pos.turned) }
            } else Column(horizontalAlignment = Alignment.CenterHorizontally) {
                val r = dial.radius * (1 + DialFit.FOOT) / 2 // 下も閉じた輪なので、音量のつまみと同じ高さに収まる半径にする
                Box(Modifier.size((r * 2).dp), contentAlignment = Alignment.Center) {
                    Canvas(Modifier.fillMaxSize()) { drawTurn(pos.turned, color) }
                    val arrow = Modifier.size((r * 0.24f).dp)
                    Icon(Glyphs.Rise, contentDescription = null, tint = Palette.TextMuted, modifier = arrow.offset(y = (-r * 0.4f).dp))
                    val mark = Modifier.size((r * 0.5f).dp)
                    if (art != null) Image(art, contentDescription = null, modifier = mark)
                    else if (glyph != null) Icon(glyph, contentDescription = null, tint = Palette.Text, modifier = mark)
                    Icon(Glyphs.Down, contentDescription = null, tint = Palette.TextMuted, modifier = arrow.offset(y = (r * 0.4f).dp))
                }
                if (label.isNotBlank()) DialLabel(label, fit, Palette.Text)
            }
        }
    }
}

/** 目盛りの輪と、今の所を指す線の付いたつまみ。[value] は 0〜100、動かせない時は null(輪もつまみの線も点けない)。[mid] なら真ん中から点く。 */
private fun DrawScope.drawDial(value: Float?, r: Float, ink: Color, mid: Boolean) {
    val c = Offset(size.width / 2, r)
    val w = maxOf(2.dp.toPx(), r * 0.055f)
    val off = Palette.Text.copy(alpha = 0.14f)
    for (i in 0 until TICKS) {
        val lit = if (value == null) 0f else if (mid) MidDial.lit(value / 100f * (TICKS - 1), i, TICKS / 2) else (value / 100f * TICKS - i).coerceIn(0f, 1f)
        val d = towards(i / (TICKS - 1f))
        drawLine(lerp(off, ink, lit), c + d * (r * 0.81f), c + d * (r - w / 2), w, StrokeCap.Round)
    }
    drawKnob(c, r, w, ink, value?.let { towards(it / 100f) })
}

/** フェーダーのつまみと同じ作り: 下に影、上の縁が明るい面。[at] は指す向き(無ければ線を引かない)。 */
private fun DrawScope.drawKnob(c: Offset, r: Float, w: Float, ink: Color, at: Offset?) {
    val k = r * DialFit.KNOB
    drawCircle(Palette.KeyShade, k, c + Offset(0f, 3.dp.toPx()))
    drawCircle(Palette.KeyEdge, k, c)
    drawCircle(Palette.SurfaceAlt, k - 0.75.dp.toPx(), c + Offset(0f, 0.75.dp.toPx()))
    if (at != null) drawLine(ink, c + at * (k * 0.8f), c + at * (k * 0.95f), w, StrokeCap.Round)
}

/** 終わりの無い輪とつまみ。[turned] 段だけ時計回りに回っている(段の途中では、目盛りも一緒に動く)。 */
private fun DrawScope.drawTurn(turned: Float, ink: Color) {
    val r = size.minDimension / 2
    val w = maxOf(2.dp.toPx(), r * 0.055f)
    for (i in 0 until TURN_TICKS) {
        val d = around(i + turned)
        drawLine(Palette.Text.copy(alpha = 0.14f), center + d * (r * 0.81f), center + d * (r - w / 2), w, StrokeCap.Round)
    }
    drawKnob(center, r, w, ink, around(turned))
}

/** 真上から時計回りに [ticks] 目盛り分の向き。 */
private fun around(ticks: Float): Offset = Math.toRadians(360.0 / TURN_TICKS * ticks - 90.0).let { Offset(cos(it).toFloat(), sin(it).toFloat()) }

/** 輪の入らない升の、下の縁の刻み。回した分だけ横へ流れる(PC の KeyFace と同じ寸法)。 */
private fun DrawScope.drawTurnTicks(turned: Float) {
    val (gap, w) = 8.dp.toPx() to 2.dp.toPx()
    val room = size.width - 24.dp.toPx()
    var x = (room % gap / 2 + turned * gap).mod(gap)
    while (x <= room) {
        drawRoundRect(Palette.TextMuted.copy(alpha = 0.55f), Offset(12.dp.toPx() + x - w / 2, size.height - 8.dp.toPx()), Size(w, 4.dp.toPx()), CornerRadius(w / 2))
        x += gap
    }
}

/** 左下(0)から時計回りに右下(1)までの向き。 */
private fun towards(f: Float): Offset = Math.toRadians(135.0 + 270.0 * f).let { Offset(cos(it).toFloat(), sin(it).toFloat()) }

/** 鍵の下の縁の細い線。[fraction](0〜1)と [color] は描く時に読む。 */
@Composable
internal fun LevelLine(fraction: () -> Float, color: () -> Color, modifier: Modifier, from: Float = 0f) {
    Canvas(modifier.fillMaxWidth().padding(bottom = 5.dp).height(3.dp)) { levelLine(Offset.Zero, size.width, fraction(), color(), from) }
}
