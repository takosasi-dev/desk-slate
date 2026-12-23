// 端末側の見た目: 「夜の青緑」の固定の暗い配色(仕様書 D-19。端末の壁紙の色は使わない)と文字・角の丸み。
// 色の値は TabSpan の Theme.kt(v0.4.0)から写した(PC 側と同じ)。M3 の部品が読む役(surfaceContainer* など)は全部この表から埋める
// (埋め忘れた役は M3 の紫の既定に落ちるため)。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ProvideTextStyle
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.compose.ui.unit.sp

/** 配色の表(PC 側と同じ値)。 */
object Palette {
    val Bg = Color(0xFF0F1720)
    val Surface = Color(0xFF18222E)
    val SurfaceAlt = Color(0xFF1F2B38)
    val Border = Color(0xFF2A3746)
    val Accent = Color(0xFF2EC4B6)
    val AccentHover = Color(0xFF3ED6C8)
    val OnAccent = Color(0xFF06201D)
    val Text = Color(0xFFE6EDF3)
    val TextMuted = Color(0xFF8FA3B5)
    val Warning = Color(0xFFF5A524)
    val Danger = Color(0xFFF0616D)
    /** 状態の「接続中」と、つながっている間の灯。 */
    val Connecting = Color(0xFF5B9BF0)

    // ---- 操作卓の手触り(DeskSlate だけ): 押せる物の厚みと縁 ----
    /** 塗りのボタン(Accent)の側面。 */
    val AccentShade = Color(0xFF178077)
    /** 暗いボタンの側面と、灯の台。 */
    val KeyShade = Color(0xFF080D13)
    /** 暗いボタンの上の縁(光が当たる側)。 */
    val KeyEdge = Color(0xFF3A4D62)
    /** 非常停止の斜線の暗い側。 */
    val DangerShade = Color(0xFF5A1C24)

    // ---- パネルのボタンの 8 色(名前は PC の PanelLimits.Colors と同じ)。暗い地の上で文字と並べて読める明るさ ----
    val KeyOrange = Color(0xFFF08A4B)
    val KeyYellow = Color(0xFFE9C64A)
    val KeyGreen = Color(0xFF5CC97B)
    val KeyPurple = Color(0xFFA58BF2)

    /** ボタンの色の名前 → 色。知らない名前は gray(PC の Normalize と同じ倒し方)。 */
    fun key(name: String): Color = when (name) {
        "red" -> Danger
        "orange" -> KeyOrange
        "yellow" -> KeyYellow
        "green" -> KeyGreen
        "teal" -> Accent
        "blue" -> Connecting
        "purple" -> KeyPurple
        else -> TextMuted
    }
}

private val COLORS = darkColorScheme(
    primary = Palette.Accent,
    onPrimary = Palette.OnAccent,
    primaryContainer = Palette.SurfaceAlt,
    onPrimaryContainer = Palette.AccentHover,
    inversePrimary = Palette.Accent,
    secondary = Palette.Accent,
    onSecondary = Palette.OnAccent,
    secondaryContainer = Palette.SurfaceAlt,
    onSecondaryContainer = Palette.Text,
    tertiary = Palette.Connecting,
    onTertiary = Palette.Bg,
    tertiaryContainer = Palette.SurfaceAlt,
    onTertiaryContainer = Palette.Text,
    background = Palette.Bg,
    onBackground = Palette.Text,
    surface = Palette.Surface,
    onSurface = Palette.Text,
    surfaceVariant = Palette.SurfaceAlt,
    onSurfaceVariant = Palette.TextMuted,
    surfaceTint = Palette.Accent,
    inverseSurface = Palette.Text,
    inverseOnSurface = Palette.Bg,
    error = Palette.Danger,
    onError = Palette.Bg,
    errorContainer = Palette.SurfaceAlt,
    onErrorContainer = Palette.Danger,
    outline = Palette.Border,
    outlineVariant = Palette.Border,
    scrim = Color.Black,
    surfaceBright = Palette.SurfaceAlt,
    surfaceDim = Palette.Bg,
    surfaceContainerLowest = Palette.Bg,
    surfaceContainerLow = Palette.Surface,
    surfaceContainer = Palette.Surface,
    surfaceContainerHigh = Palette.Surface,
    surfaceContainerHighest = Palette.SurfaceAlt,
)

/** 10 インチを横に持って腕の長さで読める大きさ(M3 の既定より本文を 1 段大きく)。 */
internal val TYPE = Typography().run {
    copy(
        headlineMedium = headlineMedium.copy(fontWeight = FontWeight.SemiBold),
        titleLarge = titleLarge.copy(fontWeight = FontWeight.SemiBold),
        titleMedium = titleMedium.copy(fontSize = 18.sp, lineHeight = 26.sp, fontWeight = FontWeight.SemiBold),
        titleSmall = titleSmall.copy(fontSize = 14.sp, letterSpacing = 1.sp, fontWeight = FontWeight.SemiBold),
        // 字間は 0(既定は 0.5)。Text の既定の書式なので、幅から字の大きさを決める所(Sizes の Fit)がこの前提で計算している
        bodyLarge = bodyLarge.copy(fontSize = 18.sp, lineHeight = 28.sp, letterSpacing = 0.sp),
        bodyMedium = bodyMedium.copy(fontSize = 16.sp, lineHeight = 24.sp),
        labelLarge = labelLarge.copy(fontSize = 16.sp, fontWeight = FontWeight.SemiBold),
    )
}

private val SHAPES = Shapes(
    extraSmall = RoundedCornerShape(6.dp),
    small = RoundedCornerShape(8.dp),
    medium = RoundedCornerShape(12.dp),
    large = RoundedCornerShape(16.dp),
    extraLarge = RoundedCornerShape(24.dp),
)

@Composable
fun DeskSlateTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = COLORS, typography = TYPE, shapes = SHAPES) {
        // 書式を選ばない Text(字の大きさだけ変えた物)の行の高さは、字の大きさの倍率にする(sp のままだと、端末の文字を大きくした時に、小さい字の行だけが
        // 高くなって下へずれる)。TYPE の側は sp のまま: 入力欄の見出しは bodyLarge と bodySmall の間を動くので、単位が違うと落ちる
        ProvideTextStyle(LocalTextStyle.current.copy(lineHeight = 1.5.em), content)
    }
}
