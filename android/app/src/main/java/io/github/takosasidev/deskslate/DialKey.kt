// 音量のつまみの鍵(1 マスで音量を回す): 上下になぞって動かし、軽く押すと消音。目盛りの輪と、今の所を指すつまみ、その上に数字と記号、下にラベル。
// 輪の入らない低い升と細い升では、値の鍵(PanelScreen.kt の ValueFace)と同じ形にし、下の縁の線で見せる。その線(LevelLine)は、走っているタイマーの残りにも使う。
// 状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlin.math.cos
import kotlin.math.sin

/** 0 から 100 まで動かすのになぞる長さ(升の高さによらない。升の外まで出てよい)。 */
private val TRAVEL = 240.dp

/** 目盛りの数(下の 90 度を開けて、左下から右下まで)。 */
private const val TICKS = 25

/**
 * [name] は読み上げの名前、[level] は 0〜100(負なら、今は動かせない)。[muted] の間は灰色にし、記号を消音の物に替える(色だけに頼らない)。
 * なぞっている間は鍵が沈んだまま。押した事にはしない。
 */
@Composable
internal fun DialKey(
    name: String, label: String, color: Color, glyph: ImageVector?, art: ImageBitmap?, level: Int, muted: Boolean, fit: KeyFit, enabled: Boolean, modifier: Modifier,
    onPress: () -> Unit, onMove: (Int) -> Unit, onEnd: () -> Unit,
) {
    val alive = level >= 0
    val pos = rememberFaderPos(maxOf(0, level))
    val press = rememberPress()
    val colors = remember(color) { tinted(color) }
    val dial = remember(fit, label.isBlank()) { DialFit.of(fit, label.isNotBlank()) }
    val ink = animateColorAsState(if (muted) Palette.TextMuted else color, tween(180), label = "dialInk")
    val tap = stringResource(if (muted) R.string.mixer_unmute_desc else R.string.mixer_mute_desc, name)
    KeyBody(
        { colors }, press, modifier,
        Modifier.press(press, enabled) { pos.dragging }.clickable(null, indication = null, enabled = enabled, onClickLabel = tap, role = Role.Button, onClick = onPress), padding = 0.dp,
    ) {
        FaderArea(
            stringResource(R.string.mixer_volume_desc, name), maxOf(0, level), pos, enabled && alive, vertical = true, knob = 0.dp,
            onMove = onMove,
            onRelease = {
                press.up() // 組み直しを待たない(すばやくはじくと、始まりと終わりが同じコマに収まって、なぞった事に気づけない)
                onEnd()
            },
            modifier = Modifier.fillMaxSize(), travel = TRAVEL,
        ) {}
        Box(Modifier.fillMaxSize().clearAndSetSemantics {}, contentAlignment = Alignment.Center) {
            val soft = Modifier.alpha(if (alive) 1f else 0.55f)
            if (dial == null) {
                Box(soft.padding(horizontal = KeyFit.PAD.dp)) {
                    ValueFace(label, fit, 1.8f, if (muted) Palette.TextMuted else Palette.Text.copy(alpha = 0.82f), if (muted || art != null || glyph != null) { side -> DialMark(glyph, art, muted, side) } else null) {
                        DialNumber(pos, alive, it, muted)
                    }
                }
                if (alive) LevelLine({ pos.shown.value / 100f }, { ink.value }, Modifier.align(Alignment.BottomCenter).padding(horizontal = 12.dp))
            } else Column(soft, horizontalAlignment = Alignment.CenterHorizontally) {
                Box(Modifier.size((dial.radius * 2).dp, (dial.radius * (1 + DialFit.FOOT)).dp), contentAlignment = Alignment.TopCenter) {
                    Canvas(Modifier.fillMaxSize()) { drawDial(if (alive) pos.shown.value else null, dial.radius.dp.toPx(), ink.value) }
                    Column(Modifier.padding(top = (dial.radius - dial.middle / 2).dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        DialNumber(pos, alive, dial.number, muted)
                        DialMark(glyph, art, muted, dial.glyph.dp)
                    }
                }
                if (label.isNotBlank()) {
                    val size = remember(label, fit) { fit.labelFor(label, 1) }
                    Text(
                        label, fontSize = dpSp(size), lineHeight = dpSp(size * KeyFit.LINE), fontWeight = FontWeight.SemiBold,
                        color = if (muted) Palette.TextMuted else Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(horizontal = KeyFit.PAD.dp),
                    )
                }
            }
        }
    }
}

/** 数字だけを組み直すために分ける(なめらかに動く間、毎回変わる)。 */
@Composable
private fun DialNumber(pos: FaderPos, alive: Boolean, size: Float, muted: Boolean) {
    Text(
        if (alive) pos.number.toString() else DashFormat.NONE, fontSize = dpSp(size), lineHeight = dpSp(size * ValueFit.LINE), fontFamily = FontFamily.Monospace,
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

/** 目盛りの輪と、今の所を指す線の付いたつまみ。[value] は 0〜100、動かせない時は null(輪もつまみの線も点けない)。 */
private fun DrawScope.drawDial(value: Float?, r: Float, ink: Color) {
    val c = Offset(size.width / 2, r)
    val w = maxOf(2.dp.toPx(), r * 0.055f)
    val off = Palette.Text.copy(alpha = 0.14f)
    for (i in 0 until TICKS) {
        val lit = if (value == null) 0f else (value / 100f * TICKS - i).coerceIn(0f, 1f)
        val d = towards(i / (TICKS - 1f))
        drawLine(lerp(off, ink, lit), c + d * (r * 0.81f), c + d * (r - w / 2), w, StrokeCap.Round)
    }
    // フェーダーのつまみと同じ作り: 下に影、上の縁が明るい面
    val k = r * DialFit.KNOB
    drawCircle(Palette.KeyShade, k, c + Offset(0f, 3.dp.toPx()))
    drawCircle(Palette.KeyEdge, k, c)
    drawCircle(Palette.SurfaceAlt, k - 0.75.dp.toPx(), c + Offset(0f, 0.75.dp.toPx()))
    if (value != null) towards(value / 100f).let { drawLine(ink, c + it * (k * 0.8f), c + it * (k * 0.95f), w, StrokeCap.Round) }
}

/** 左下(0)から時計回りに右下(1)までの向き。 */
private fun towards(f: Float): Offset = Math.toRadians(135.0 + 270.0 * f).let { Offset(cos(it).toFloat(), sin(it).toFloat()) }

/** 鍵の下の縁の細い線。[fraction](0〜1)と [color] は描く時に読む。 */
@Composable
internal fun LevelLine(fraction: () -> Float, color: () -> Color, modifier: Modifier) {
    Canvas(modifier.fillMaxWidth().padding(bottom = 5.dp).height(3.dp)) { levelLine(Offset.Zero, size.width, fraction(), color()) }
}
