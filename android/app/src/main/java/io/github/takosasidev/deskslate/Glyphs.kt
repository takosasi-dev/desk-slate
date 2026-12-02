// 画面の記号(タブ・ボタン・行の頭)を線で描いた ImageVector。依存を足さないため material-icons は使わず、24 の升に自分で描く。
// どれも線だけ(塗りなし)で、Icon の tint で色を付ける。絵文字は使わない。
package io.github.takosasidev.deskslate

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathBuilder
import androidx.compose.ui.graphics.vector.path
import androidx.compose.ui.unit.dp

object Glyphs {
    /** パネル: 2x2 のボタン。 */
    val Panel by lazy {
        glyph("panel") {
            rrect(3f, 3f, 10.5f, 10.5f, 2f); rrect(13.5f, 3f, 21f, 10.5f, 2f)
            rrect(3f, 13.5f, 10.5f, 21f, 2f); rrect(13.5f, 13.5f, 21f, 21f, 2f)
        }
    }

    /** ミキサー: 縦のフェーダー 3 本(つまみの高さを変える)。 */
    val Mixer by lazy {
        glyph("mixer") {
            fader(6f, 14f); fader(12f, 8f); fader(18f, 12f)
        }
    }

    /** ダッシュボード: 高さの違うタイル 3 枚。 */
    val Dashboard by lazy {
        glyph("dashboard") {
            rrect(3f, 3f, 11f, 21f, 2f); rrect(13f, 3f, 21f, 10f, 2f); rrect(13f, 12f, 21f, 21f, 2f)
        }
    }

    /** 読み取り: ファインダーの四隅と、読み取りの線。 */
    val Scan by lazy {
        glyph("scan") {
            moveTo(3f, 8f); lineTo(3f, 5f); quadTo(3f, 3f, 5f, 3f); lineTo(8f, 3f)
            moveTo(16f, 3f); lineTo(19f, 3f); quadTo(21f, 3f, 21f, 5f); lineTo(21f, 8f)
            moveTo(21f, 16f); lineTo(21f, 19f); quadTo(21f, 21f, 19f, 21f); lineTo(16f, 21f)
            moveTo(8f, 21f); lineTo(5f, 21f); quadTo(3f, 21f, 3f, 19f); lineTo(3f, 16f)
            moveTo(6f, 12f); lineTo(18f, 12f)
        }
    }

    /** パッド: なぞる面と左右のボタン、指の点。 */
    val Pad by lazy {
        glyph("pad") {
            rrect(3f, 4f, 21f, 20f, 3f)
            moveTo(3f, 15f); lineTo(21f, 15f); moveTo(12f, 15f); lineTo(12f, 20f)
            circle(12f, 9.5f, 1.5f)
        }
    }

    /** 設定: 横のつまみ 2 本(ミキサーの縦と見分ける)。 */
    val Tune by lazy {
        glyph("tune") {
            moveTo(4f, 7f); lineTo(11f, 7f); moveTo(15f, 7f); lineTo(20f, 7f); circle(13f, 7f, 2f)
            moveTo(4f, 17f); lineTo(7f, 17f); moveTo(11f, 17f); lineTo(20f, 17f); circle(9f, 17f, 2f)
        }
    }

    /** PC: 画面と台。 */
    val Monitor by lazy {
        glyph("monitor") {
            rrect(3f, 4f, 21f, 16f, 2f)
            moveTo(9f, 20f); lineTo(15f, 20f); moveTo(12f, 16f); lineTo(12f, 20f)
        }
    }

    val Plus by lazy { glyph("plus") { moveTo(12f, 5f); lineTo(12f, 19f); moveTo(5f, 12f); lineTo(19f, 12f) } }
    val Back by lazy { glyph("back") { moveTo(15f, 5f); lineTo(8f, 12f); lineTo(15f, 19f) } }
    val Down by lazy { glyph("down") { moveTo(5f, 9f); lineTo(12f, 16f); lineTo(19f, 9f) } }
    val Close by lazy { glyph("close") { moveTo(6f, 6f); lineTo(18f, 18f); moveTo(18f, 6f); lineTo(6f, 18f) } }

    /** つなぐ: 右向きの矢印。 */
    val Arrow by lazy { glyph("arrow") { moveTo(5f, 12f); lineTo(19f, 12f); moveTo(13f, 6f); lineTo(19f, 12f); lineTo(13f, 18f) } }

    /** もう一度: 回る矢印(右から時計回りに 315 度、先に矢じり)。 */
    val Retry by lazy {
        glyph("retry") {
            moveTo(20f, 12f); arcTo(8f, 8f, 0f, true, true, 17.66f, 6.34f)
            moveTo(13.8f, 5.3f); lineTo(17.66f, 6.34f); lineTo(16.6f, 2.5f)
        }
    }

    /** 止める: 八角形と横の棒(非常停止の帯)。 */
    val Stop by lazy {
        glyph("stop") {
            moveTo(8f, 3f); lineTo(16f, 3f); lineTo(21f, 8f); lineTo(21f, 16f)
            lineTo(16f, 21f); lineTo(8f, 21f); lineTo(3f, 16f); lineTo(3f, 8f); close()
            moveTo(8f, 12f); lineTo(16f, 12f)
        }
    }

    /** 曲(再生中の曲の帯でジャケットの絵が無い時): 2 つの玉を梁でつないだ音符。 */
    val Music by lazy {
        glyph("music") {
            circle(7f, 18f, 2.5f); circle(17f, 16f, 2.5f)
            moveTo(9.5f, 18f); lineTo(9.5f, 6f); lineTo(19.5f, 4f); lineTo(19.5f, 16f)
            moveTo(9.5f, 9.5f); lineTo(19.5f, 7.5f)
        }
    }

    /** 次のページ(Back の向きを返した物)。 */
    val Forward by lazy { glyph("forward") { moveTo(9f, 5f); lineTo(16f, 12f); lineTo(9f, 19f) } }

    // ---- パネルのボタンの記号 25 個(名前は PC の PanelLimits.Icons と同じ) ----

    /** PC の PanelLimits.Icons と同じ並び。 */
    val ICON_NAMES = listOf(
        "play", "pause", "next", "prev", "volumeUp", "volumeDown", "mute", "mic", "folder",
        "file", "web", "terminal", "code", "keyboard", "camera", "star", "home", "power",
        "micOff", "lock", "sleep", "pages", "text", "toggle", "layers",
    )

    /** 記号の名前 → 絵。知らない名前と null は null(記号なしで出す)。 */
    fun icon(name: String?): ImageVector? = when (name) {
        "play" -> Play
        "pause" -> Pause
        "next" -> Next
        "prev" -> Prev
        "volumeUp" -> VolumeUp
        "volumeDown" -> VolumeDown
        "mute" -> Mute
        "mic" -> Mic
        "folder" -> Folder
        "file" -> File
        "web" -> Web
        "terminal" -> Terminal
        "code" -> Code
        "keyboard" -> Keyboard
        "camera" -> Camera
        "star" -> Star
        "home" -> Home
        "power" -> Power
        "micOff" -> MicOff
        "lock" -> Lock
        "sleep" -> Sleep
        "pages" -> PagesIcon
        "text" -> TextIcon
        "toggle" -> Toggle
        "layers" -> Layers
        else -> null
    }

    private val Play by lazy { glyph("play") { moveTo(8f, 5f); lineTo(19f, 12f); lineTo(8f, 19f); close() } }
    private val Pause by lazy { glyph("pause") { rrect(6f, 5f, 10f, 19f, 1f); rrect(14f, 5f, 18f, 19f, 1f) } }
    private val Next by lazy { glyph("next") { moveTo(5f, 6f); lineTo(14f, 12f); lineTo(5f, 18f); close(); moveTo(18f, 6f); lineTo(18f, 18f) } }
    private val Prev by lazy { glyph("prev") { moveTo(19f, 6f); lineTo(10f, 12f); lineTo(19f, 18f); close(); moveTo(6f, 6f); lineTo(6f, 18f) } }
    private val VolumeUp by lazy { glyph("volumeUp") { speaker(); moveTo(15.5f, 12f); lineTo(21f, 12f); moveTo(18.25f, 9.25f); lineTo(18.25f, 14.75f) } }
    private val VolumeDown by lazy { glyph("volumeDown") { speaker(); moveTo(15.5f, 12f); lineTo(21f, 12f) } }
    private val Mute by lazy { glyph("mute") { speaker(); moveTo(16f, 9.5f); lineTo(21f, 14.5f); moveTo(21f, 9.5f); lineTo(16f, 14.5f) } }

    /** マイク: 丸い筒と、受ける弧と台。 */
    private val Mic by lazy { glyph("mic") { mic() } }

    /** マイクの消音: マイクに斜めの線。 */
    private val MicOff by lazy { glyph("micOff") { mic(); moveTo(4f, 3f); lineTo(20f, 21f) } }

    /** ロック: 錠の胴と、上の掛け金と鍵穴。 */
    private val Lock by lazy {
        glyph("lock") {
            rrect(5f, 11f, 19f, 21f, 2f)
            moveTo(8f, 11f); lineTo(8f, 7.5f); arcTo(4f, 4f, 0f, false, true, 16f, 7.5f); lineTo(16f, 11f)
            moveTo(12f, 15f); lineTo(12f, 17f)
        }
    }

    /** スリープ: 三日月(外の円と内の円の弧)。 */
    private val Sleep by lazy {
        glyph("sleep") {
            moveTo(21f, 12.8f); arcTo(9f, 9f, 0f, true, true, 11.2f, 3f); arcTo(7f, 7f, 0f, false, false, 21f, 12.8f); close()
        }
    }

    /** ページへ移る: 重なった 2 枚の紙(後ろの紙は見えている縁だけ)。 */
    private val PagesIcon by lazy {
        glyph("pages") {
            rrect(4f, 7f, 16f, 21f, 2f)
            moveTo(8f, 7f); lineTo(8f, 5f); quadTo(8f, 3f, 10f, 3f); lineTo(18f, 3f); quadTo(20f, 3f, 20f, 5f)
            lineTo(20f, 15f); quadTo(20f, 17f, 18f, 17f); lineTo(16f, 17f)
        }
    }

    /** 文字を打つ: 「T」の字形(上の棒の両端を少し下ろす)。 */
    private val TextIcon by lazy {
        glyph("text") {
            moveTo(5f, 7f); lineTo(5f, 4.5f); lineTo(19f, 4.5f); lineTo(19f, 7f)
            moveTo(12f, 4.5f); lineTo(12f, 19.5f); moveTo(9f, 19.5f); lineTo(15f, 19.5f)
        }
    }

    /** トグル: 横長のスイッチと右に寄った丸。 */
    private val Toggle by lazy { glyph("toggle") { rrect(2f, 7f, 22f, 17f, 5f); circle(17f, 12f, 3f) } }

    /** マルチアクション: 重なった 3 枚の板(ひし形と、その下の 2 本の折れ線)。 */
    private val Layers by lazy {
        glyph("layers") {
            moveTo(12f, 3f); lineTo(22f, 8f); lineTo(12f, 13f); lineTo(2f, 8f); close()
            moveTo(2f, 12.5f); lineTo(12f, 17.5f); lineTo(22f, 12.5f)
            moveTo(2f, 16.5f); lineTo(12f, 21.5f); lineTo(22f, 16.5f)
        }
    }

    private val Folder by lazy {
        glyph("folder") {
            moveTo(3f, 7f); quadTo(3f, 5f, 5f, 5f); lineTo(9.5f, 5f); lineTo(11.5f, 7.5f); lineTo(19f, 7.5f)
            quadTo(21f, 7.5f, 21f, 9.5f); lineTo(21f, 17f); quadTo(21f, 19f, 19f, 19f); lineTo(5f, 19f); quadTo(3f, 19f, 3f, 17f); close()
        }
    }

    /** ファイル: 右上を折った紙。 */
    private val File by lazy {
        glyph("file") {
            moveTo(5f, 3f); lineTo(14f, 3f); lineTo(19f, 8f); lineTo(19f, 21f); lineTo(5f, 21f); close()
            moveTo(14f, 3f); lineTo(14f, 8f); lineTo(19f, 8f)
        }
    }

    /** ウェブ: 地球(円と赤道と経線の楕円)。 */
    private val Web by lazy {
        glyph("web") {
            circle(12f, 12f, 9f)
            moveTo(3f, 12f); lineTo(21f, 12f)
            moveTo(12f, 3f); arcTo(4.5f, 9f, 0f, false, false, 12f, 21f)
            moveTo(12f, 3f); arcTo(4.5f, 9f, 0f, false, true, 12f, 21f)
        }
    }

    /** 端末: 窓とプロンプト。 */
    private val Terminal by lazy {
        glyph("terminal") {
            rrect(3f, 4f, 21f, 20f, 2f)
            moveTo(7f, 9f); lineTo(10f, 12f); lineTo(7f, 15f); moveTo(12f, 15f); lineTo(16f, 15f)
        }
    }

    private val Code by lazy {
        glyph("code") {
            moveTo(8f, 7f); lineTo(3f, 12f); lineTo(8f, 17f)
            moveTo(16f, 7f); lineTo(21f, 12f); lineTo(16f, 17f)
            moveTo(14f, 5f); lineTo(10f, 19f)
        }
    }

    /** キーボード: 枠と、点のキー 2 段と空白のキー。 */
    val Keyboard by lazy {
        glyph("keyboard") {
            rrect(2f, 6f, 22f, 18f, 2f)
            for (y in floatArrayOf(9.5f, 12.5f)) for (x in floatArrayOf(6f, 10f, 14f, 18f)) dot(x, y)
            moveTo(8f, 15.5f); lineTo(16f, 15.5f)
        }
    }

    private val Camera by lazy {
        glyph("camera") {
            rrect(2f, 7f, 22f, 20f, 2.5f)
            moveTo(8f, 7f); lineTo(9.5f, 4f); lineTo(14.5f, 4f); lineTo(16f, 7f)
            circle(12f, 13.5f, 3.8f)
        }
    }

    /** 星: 5 つの角(外 9.5・内 4)。 */
    private val Star by lazy {
        glyph("star") {
            for (k in 0 until 10) {
                val r = if (k % 2 == 0) 9.5 else 4.0
                val a = Math.toRadians(-90.0 + k * 36.0)
                val x = (12.0 + r * Math.cos(a)).toFloat()
                val y = (12.5 + r * Math.sin(a)).toFloat()
                if (k == 0) moveTo(x, y) else lineTo(x, y)
            }
            close()
        }
    }

    private val Home by lazy {
        glyph("home") {
            moveTo(3f, 11f); lineTo(12f, 3.5f); lineTo(21f, 11f)
            moveTo(5.5f, 9f); lineTo(5.5f, 20f); lineTo(18.5f, 20f); lineTo(18.5f, 9f)
            moveTo(10f, 20f); lineTo(10f, 14f); lineTo(14f, 14f); lineTo(14f, 20f)
        }
    }

    /** 電源: 上の開いた円と縦の棒。 */
    private val Power by lazy {
        glyph("power") {
            moveTo(6.34f, 7.34f); arcTo(8f, 8f, 0f, true, false, 17.66f, 7.34f)
            moveTo(12f, 3f); lineTo(12f, 12f)
        }
    }
}

private fun glyph(name: String, block: PathBuilder.() -> Unit): ImageVector =
    ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f).path(
        fill = null,
        stroke = SolidColor(Color.Black),
        strokeLineWidth = 1.8f,
        strokeLineCap = StrokeCap.Round,
        strokeLineJoin = StrokeJoin.Round,
        pathBuilder = block,
    ).build()

private fun PathBuilder.rrect(l: Float, t: Float, r: Float, b: Float, k: Float) {
    moveTo(l + k, t); lineTo(r - k, t); arcTo(k, k, 0f, false, true, r, t + k)
    lineTo(r, b - k); arcTo(k, k, 0f, false, true, r - k, b)
    lineTo(l + k, b); arcTo(k, k, 0f, false, true, l, b - k)
    lineTo(l, t + k); arcTo(k, k, 0f, false, true, l + k, t); close()
}

private fun PathBuilder.circle(cx: Float, cy: Float, r: Float) {
    moveTo(cx - r, cy); arcTo(r, r, 0f, true, true, cx + r, cy); arcTo(r, r, 0f, true, true, cx - r, cy); close()
}

/** 点(丸い端の長さ 0 に近い線)。 */
private fun PathBuilder.dot(x: Float, y: Float) {
    moveTo(x, y); lineTo(x + 0.01f, y)
}

/** スピーカー(音量の記号の左側)。 */
private fun PathBuilder.speaker() {
    moveTo(3.5f, 9.5f); lineTo(7f, 9.5f); lineTo(11.5f, 5.5f); lineTo(11.5f, 18.5f); lineTo(7f, 14.5f); lineTo(3.5f, 14.5f); close()
}

/** マイク(マイクと消音の記号で同じ形)。 */
private fun PathBuilder.mic() {
    rrect(9f, 3f, 15f, 14f, 3f)
    moveTo(6f, 11f); arcTo(6f, 6f, 0f, false, false, 18f, 11f)
    moveTo(12f, 17f); lineTo(12f, 21f); moveTo(9f, 21f); lineTo(15f, 21f)
}

/** 縦のフェーダー 1 本: 溝の線を、[knob] の高さのつまみ(横長の角丸)で切る。 */
private fun PathBuilder.fader(x: Float, knob: Float) {
    moveTo(x, 3f); lineTo(x, knob - 2f)
    moveTo(x, knob + 2f); lineTo(x, 21f)
    rrect(x - 2.5f, knob - 2f, x + 2.5f, knob + 2f, 1f)
}
