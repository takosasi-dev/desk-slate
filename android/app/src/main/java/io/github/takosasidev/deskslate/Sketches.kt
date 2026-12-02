// Canvas で描く薄い線画: PC がまだ無いときの「端末と PC を USB でつなぐ」絵(止まった絵。押しても何も起きない)。
// タブの下絵(パネル・ミキサー・ダッシュボード・読み取り・パッド)は、5 つのタブの中身がそろったので消した。
// 形の数字は 1 か所の単位(u)の倍数で決め、画面の大きさに合わせて伸び縮みさせる。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.dp

private fun DrawScope.bar(x: Float, y: Float, w: Float, color: Color, thick: Float) =
    drawLine(color, Offset(x, y), Offset(x + w, y), thick, StrokeCap.Round)

/**
 * 「この端末を USB で PC につなぐ」絵: 左にボタンの並んだ端末、右に PC の画面、間を点線のケーブル。
 * [active] が真ならケーブルを Accent で描く(探している間)。
 */
@Composable
fun ConnectIllustration(modifier: Modifier = Modifier, active: Boolean = false) {
    Canvas(modifier) {
        val u = size.height / 20f
        val stroke = Stroke(2.dp.toPx(), cap = StrokeCap.Round)
        val line = Palette.TextMuted.copy(alpha = 0.7f)
        val cx = size.width / 2
        // 端末(横向き)と、その中の 3x2 のボタン
        val tw = 16 * u
        val th = 11 * u
        val tx = cx - 19 * u
        val ty = 5 * u
        drawRoundRect(line, Offset(tx, ty), Size(tw, th), CornerRadius(1.5f * u), style = stroke)
        val bw = (tw - 4 * u) / 3
        val bh = (th - 3.5f * u) / 2
        for (r in 0 until 2) for (c in 0 until 3) {
            drawRoundRect(
                if ((r + c) % 2 == 0) Palette.Accent.copy(alpha = 0.6f) else Palette.Accent.copy(alpha = 0.25f),
                Offset(tx + u + c * (bw + u), ty + 1.2f * u + r * (bh + 1.1f * u)), Size(bw, bh), CornerRadius(0.5f * u),
            )
        }
        // PC の画面と台
        val mw = 16 * u
        val mh = 11 * u
        val mx = cx + 3 * u
        val my = 3 * u
        drawRoundRect(line, Offset(mx, my), Size(mw, mh), CornerRadius(1.2f * u), style = stroke)
        drawLine(line, Offset(mx + mw / 2, my + mh), Offset(mx + mw / 2, my + mh + 3 * u), stroke.width)
        drawLine(line, Offset(mx + mw / 2 - 4 * u, my + mh + 3 * u), Offset(mx + mw / 2 + 4 * u, my + mh + 3 * u), stroke.width, StrokeCap.Round)
        bar(mx + 2 * u, my + 3 * u, mw * 0.5f, line.copy(alpha = 0.3f), u)
        bar(mx + 2 * u, my + 6 * u, mw * 0.3f, line.copy(alpha = 0.3f), u)
        // ケーブル: 端末の下から垂れて、PC の台の横へ。先に USB の差し込み
        val start = Offset(tx + tw / 2, ty + th)
        val plug = Offset(mx - 1.5f * u, my + mh + 2 * u)
        val cable = Path().apply {
            moveTo(start.x, start.y)
            cubicTo(start.x, start.y + 4 * u, plug.x - 8 * u, plug.y + 2 * u, plug.x - 1.5f * u, plug.y)
        }
        val cableColor = if (active) Palette.Accent else line
        drawPath(cable, cableColor, style = Stroke(2.dp.toPx(), cap = StrokeCap.Round, pathEffect = PathEffect.dashPathEffect(floatArrayOf(u, 0.8f * u))))
        drawRoundRect(cableColor, Offset(plug.x - 1.5f * u, plug.y - 0.8f * u), Size(3 * u, 1.6f * u), CornerRadius(0.3f * u))
    }
}
