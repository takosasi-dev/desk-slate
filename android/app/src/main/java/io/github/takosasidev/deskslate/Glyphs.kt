// 画面の記号(タブ・ボタン・行の頭)を線で描いた ImageVector。依存を足さないため material-icons は使わず、24 の升に自分で描く。
// どれも線だけ(塗りなし)で、Icon の tint で色を付ける。絵文字は使わない。
package io.github.takosasidev.deskslate

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathBuilder
import androidx.compose.ui.graphics.vector.addPathNodes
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
    val Rise by lazy { glyph("rise") { moveTo(5f, 16f); lineTo(12f, 9f); lineTo(19f, 16f) } }
    val Down by lazy { glyph("down") { moveTo(5f, 9f); lineTo(12f, 16f); lineTo(19f, 9f) } }
    /** 長く押すと別の動作をする印: 横に並んだ点。 */
    val Dots by lazy { glyph("dots") { for (x in listOf(5f, 12f, 19f)) { moveTo(x - 0.6f, 12f); lineTo(x + 0.6f, 12f) } } }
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

    /** 元に戻す: 左へ返る矢印。 */
    val Undo by lazy {
        glyph("undo") {
            moveTo(8.5f, 4.5f); lineTo(4f, 9f); lineTo(8.5f, 13.5f)
            moveTo(4f, 9f); lineTo(14f, 9f); arcTo(5.5f, 5.5f, 0f, false, true, 14f, 20f); lineTo(8f, 20f)
        }
    }

    /** 保存: 受け皿へ下りる矢印。 */
    val Save by lazy {
        glyph("save") {
            moveTo(12f, 3f); lineTo(12f, 14.5f); moveTo(7.5f, 10.5f); lineTo(12f, 15f); lineTo(16.5f, 10.5f)
            moveTo(4f, 15f); lineTo(4f, 20f); lineTo(20f, 20f); lineTo(20f, 15f)
        }
    }

    /** 充電中。 */
    val Bolt by lazy { glyph("bolt") { moveTo(13f, 3f); lineTo(6f, 13.5f); lineTo(11.5f, 13.5f); lineTo(11f, 21f); lineTo(18f, 10.5f); lineTo(12.5f, 10.5f); close() } }

    // ---- ダッシュボードのタイルの見出しの記号 ----

    /** タイルの種類の記号(知らない種類は null)。 */
    fun tile(kind: String): ImageVector? = when (kind) {
        DashKind.CLOCK -> Clock
        DashKind.CPU -> Cpu
        DashKind.GPU -> Gpu
        DashKind.MEMORY -> Memory
        DashKind.BATTERY -> Battery
        DashKind.DISK -> Disk
        DashKind.NET -> Net
        DashKind.CPU_TEMP, DashKind.GPU_TEMP -> Thermo
        DashKind.FAN -> Fan
        DashKind.MONITOR -> Pulse
        DashKind.QUAKE_LIST, DashKind.QUAKE_BANNER -> Quake
        DashKind.MEDIA -> Music
        DashKind.EXT -> Piece
        DashKind.WEATHER -> Weather
        else -> null
    }

    /** 天気: 雲の後ろの太陽。 */
    private val Weather by lazy {
        ImageVector.Builder("weather", 24.dp, 24.dp, 24f, 24f).addPath(
            addPathNodes(WeatherLook.SUN + WeatherLook.FRONT), stroke = SolidColor(Color.Black), strokeLineWidth = 1.8f, strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round,
        ).build()
    }

    private val Clock by lazy { glyph("clock") { circle(12f, 12f, 9f); moveTo(12f, 7f); lineTo(12f, 12f); lineTo(15.5f, 14f) } }

    /** CPU: 四角い石と四方の足。 */
    private val Cpu by lazy {
        glyph("cpu") {
            rrect(6f, 6f, 18f, 18f, 2f); rrect(10f, 10f, 14f, 14f, 0.5f)
            for (k in floatArrayOf(9f, 15f)) {
                moveTo(k, 2.5f); lineTo(k, 6f); moveTo(k, 18f); lineTo(k, 21.5f)
                moveTo(2.5f, k); lineTo(6f, k); moveTo(18f, k); lineTo(21.5f, k)
            }
        }
    }

    /** GPU: 2 つの羽根のある板と、左の金具。 */
    private val Gpu by lazy { glyph("gpu") { rrect(4f, 7f, 22f, 17f, 1.5f); circle(9.5f, 12f, 2.4f); circle(16.5f, 12f, 2.4f); moveTo(2f, 5f); lineTo(2f, 20f) } }

    /** メモリ: 板に並んだ石と、下の端子。 */
    private val Memory by lazy {
        glyph("memory") {
            rrect(2f, 7f, 22f, 16f, 1.5f)
            for (x in floatArrayOf(7f, 12f, 17f)) { moveTo(x, 10f); lineTo(x, 13f) }
            for (x in floatArrayOf(6f, 10f, 14f, 18f)) { moveTo(x, 16f); lineTo(x, 19f) }
        }
    }

    private val Battery by lazy { glyph("battery") { rrect(2f, 7.5f, 19f, 16.5f, 2f); moveTo(22f, 10.5f); lineTo(22f, 13.5f); moveTo(6f, 11f); lineTo(6f, 13f); moveTo(10f, 11f); lineTo(10f, 13f) } }

    /** ディスク: 重なった円柱。 */
    private val Disk by lazy {
        glyph("disk") {
            moveTo(4f, 6f); arcTo(8f, 3f, 0f, true, true, 20f, 6f); arcTo(8f, 3f, 0f, true, true, 4f, 6f)
            lineTo(4f, 18f); arcTo(8f, 3f, 0f, false, false, 20f, 18f); lineTo(20f, 6f)
            moveTo(4f, 12f); arcTo(8f, 3f, 0f, false, false, 20f, 12f)
        }
    }

    /** 通信: 上りと下りの矢印。 */
    private val Net by lazy {
        glyph("net") {
            moveTo(8f, 20f); lineTo(8f, 4f); moveTo(4f, 8f); lineTo(8f, 4f); lineTo(12f, 8f)
            moveTo(16f, 4f); lineTo(16f, 20f); moveTo(12f, 16f); lineTo(16f, 20f); lineTo(20f, 16f)
        }
    }

    /** 温度計。 */
    private val Thermo by lazy {
        glyph("thermo") {
            moveTo(9f, 13.6f); lineTo(9f, 5.5f); arcTo(3f, 3f, 0f, false, true, 15f, 5.5f); lineTo(15f, 13.6f)
            arcTo(4.5f, 4.5f, 0f, true, true, 9f, 13.6f)
            moveTo(12f, 9f); lineTo(12f, 17f)
        }
    }

    /** ファン: 軸と 3 枚の羽根。 */
    private val Fan by lazy {
        glyph("fan") {
            circle(12f, 12f, 1.8f)
            for (k in 0 until 3) {
                fun at(r: Double, deg: Double) = Math.toRadians(deg + k * 120.0).let { (12 + r * Math.cos(it)).toFloat() to (12 + r * Math.sin(it)).toFloat() }
                val (x0, y0) = at(1.8, -90.0)
                val (x1, y1) = at(9.0, -110.0)
                val (x2, y2) = at(9.0, -55.0)
                val (x3, y3) = at(1.8, -30.0)
                moveTo(x0, y0); lineTo(x1, y1); quadTo((x1 + x2) / 2 + (x1 + x2 - 24) / 12, (y1 + y2) / 2 + (y1 + y2 - 24) / 12, x2, y2); lineTo(x3, y3)
            }
        }
    }

    /** 監視: 脈の線。 */
    private val Pulse by lazy { glyph("pulse") { moveTo(2f, 12f); lineTo(7f, 12f); lineTo(10f, 5f); lineTo(14f, 19f); lineTo(17f, 12f); lineTo(22f, 12f) } }

    /** 地震: 地震計の針の揺れ。 */
    private val Quake by lazy {
        glyph("quake") {
            moveTo(2f, 12f); lineTo(5f, 12f); lineTo(6.5f, 9f); lineTo(8.5f, 16f); lineTo(11f, 4f); lineTo(13.5f, 20f); lineTo(15.5f, 9f); lineTo(17f, 13f); lineTo(18.5f, 12f); lineTo(22f, 12f)
        }
    }

    /** 外部: はめ込む部品(上と右に出っ張り)。 */
    private val Piece by lazy {
        glyph("piece") {
            moveTo(4f, 8f); lineTo(8.6f, 8f)
            curveTo(8f, 7.2f, 7.7f, 6.5f, 7.7f, 5.8f); curveTo(7.7f, 4.3f, 8.8f, 3.2f, 10.2f, 3.2f)
            curveTo(11.6f, 3.2f, 12.7f, 4.3f, 12.7f, 5.8f); curveTo(12.7f, 6.5f, 12.4f, 7.2f, 11.8f, 8f)
            lineTo(16.4f, 8f); lineTo(16.4f, 12.3f)
            curveTo(17.2f, 11.7f, 17.9f, 11.4f, 18.6f, 11.4f); curveTo(20f, 11.4f, 21.1f, 12.5f, 21.1f, 14f)
            curveTo(21.1f, 15.4f, 20f, 16.5f, 18.6f, 16.5f); curveTo(17.9f, 16.5f, 17.2f, 16.2f, 16.4f, 15.6f)
            lineTo(16.4f, 20.8f); lineTo(4f, 20.8f); close()
        }
    }

    // ---- パネルのボタンの記号 57 個(名前は PC の PanelLimits.Icons と同じ) ----

    /** PC の PanelLimits.Icons と同じ並び。 */
    val ICON_NAMES = listOf(
        "play", "pause", "next", "prev", "volumeUp", "volumeDown", "mute", "mic", "folder",
        "file", "web", "terminal", "code", "keyboard", "camera", "star", "home", "power",
        "micOff", "lock", "sleep", "pages", "text", "toggle", "layers",
        "monitor", "headphones", "chat", "mail", "calendar", "clock", "search", "copy", "paste",
        "save", "undo", "refresh", "trash", "settings", "game", "record", "image", "music",
        "bell", "bulb", "sun", "heart", "bolt",
        "sound", "stop", "timer", "stopwatch", "plus", "minus", "shuffle", "back", "close",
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
        "monitor" -> Monitor
        "headphones" -> Headphones
        "chat" -> Chat
        "mail" -> Mail
        "calendar" -> Calendar
        "clock" -> Clock
        "search" -> Search
        "copy" -> Copy
        "paste" -> Paste
        "save" -> Floppy
        "undo" -> Undo
        "refresh" -> Retry
        "trash" -> Trash
        "settings" -> Gear
        "game" -> Game
        "record" -> Record
        "image" -> Image
        "music" -> Music
        "bell" -> Bell
        "bulb" -> Bulb
        "sun" -> Sun
        "heart" -> Heart
        "bolt" -> Bolt
        "sound" -> Sound
        "stop" -> Square
        "timer" -> Timer
        "stopwatch" -> Stopwatch
        "plus" -> Plus
        "minus" -> Minus
        "shuffle" -> Shuffle
        "back" -> Back
        "close" -> Close
        else -> null
    }

    private val Play by lazy { glyph("play") { moveTo(8f, 5f); lineTo(19f, 12f); lineTo(8f, 19f); close() } }
    private val Pause by lazy { glyph("pause") { rrect(6f, 5f, 10f, 19f, 1f); rrect(14f, 5f, 18f, 19f, 1f) } }
    private val Next by lazy { glyph("next") { moveTo(5f, 6f); lineTo(14f, 12f); lineTo(5f, 18f); close(); moveTo(18f, 6f); lineTo(18f, 18f) } }
    private val Prev by lazy { glyph("prev") { moveTo(19f, 6f); lineTo(10f, 12f); lineTo(19f, 18f); close(); moveTo(6f, 6f); lineTo(6f, 18f) } }
    /** 音: スピーカーと 2 つの波(音量を上げるボタンの「+」と見分ける)。 */
    val Sound by lazy { glyph("sound") { speaker(); moveTo(15.5f, 9.3f); quadTo(17.6f, 12f, 15.5f, 14.7f); moveTo(18.2f, 6.8f); quadTo(22.2f, 12f, 18.2f, 17.2f) } }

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

    /** ヘッドホン: 頭の弧と、左右の耳当て。 */
    private val Headphones by lazy {
        glyph("headphones") {
            moveTo(4f, 16f); lineTo(4f, 12f); arcTo(8f, 8f, 0f, false, true, 20f, 12f); lineTo(20f, 16f)
            rrect(4f, 14f, 8f, 20.5f, 1.5f); rrect(16f, 14f, 20f, 20.5f, 1.5f)
        }
    }

    /** チャット: 尻尾のある吹き出しと、2 行の文。 */
    private val Chat by lazy {
        glyph("chat") {
            moveTo(5f, 4f); lineTo(19f, 4f); quadTo(21f, 4f, 21f, 6f); lineTo(21f, 14.5f); quadTo(21f, 16.5f, 19f, 16.5f); lineTo(12f, 16.5f)
            lineTo(7.5f, 21f); lineTo(7.5f, 16.5f); lineTo(5f, 16.5f); quadTo(3f, 16.5f, 3f, 14.5f); lineTo(3f, 6f); quadTo(3f, 4f, 5f, 4f); close()
            moveTo(7.5f, 8.5f); lineTo(16.5f, 8.5f); moveTo(7.5f, 12f); lineTo(13f, 12f)
        }
    }

    private val Mail by lazy { glyph("mail") { rrect(3f, 5f, 21f, 19f, 2f); moveTo(3.8f, 6.8f); lineTo(12f, 13f); lineTo(20.2f, 6.8f) } }

    /** カレンダー: 上の 2 つの金具と、日付の印。 */
    private val Calendar by lazy {
        glyph("calendar") {
            rrect(3f, 5f, 21f, 21f, 2f)
            moveTo(3f, 10f); lineTo(21f, 10f); moveTo(8f, 3f); lineTo(8f, 6.5f); moveTo(16f, 3f); lineTo(16f, 6.5f)
            for (x in floatArrayOf(8f, 12f, 16f)) dot(x, 13.8f)
            for (x in floatArrayOf(8f, 12f)) dot(x, 17.4f)
        }
    }

    private val Search by lazy { glyph("search") { circle(10.5f, 10.5f, 6.5f); moveTo(15.4f, 15.4f); lineTo(21f, 21f) } }

    /** コピー: 文の書いてある紙が手前(「ページ」の無地の 2 枚と見分ける)。 */
    private val Copy by lazy {
        glyph("copy") {
            rrect(8f, 8f, 20.5f, 21f, 2f)
            moveTo(5f, 16f); quadTo(3.5f, 16f, 3.5f, 14f); lineTo(3.5f, 5f); quadTo(3.5f, 3f, 5.5f, 3f); lineTo(14f, 3f); quadTo(16f, 3f, 16f, 4.8f)
            moveTo(11.7f, 12.5f); lineTo(16.8f, 12.5f); moveTo(11.7f, 16.5f); lineTo(15f, 16.5f)
        }
    }

    /** 貼り付け: 上に金具のある板と、文。 */
    private val Paste by lazy {
        glyph("paste") {
            moveTo(9f, 4.8f); lineTo(7f, 4.8f); quadTo(5f, 4.8f, 5f, 6.8f); lineTo(5f, 19f); quadTo(5f, 21f, 7f, 21f); lineTo(17f, 21f); quadTo(19f, 21f, 19f, 19f)
            lineTo(19f, 6.8f); quadTo(19f, 4.8f, 17f, 4.8f); lineTo(15f, 4.8f)
            rrect(9f, 3f, 15f, 6.8f, 1f)
            moveTo(8.7f, 11.5f); lineTo(15.3f, 11.5f); moveTo(8.7f, 15.5f); lineTo(13f, 15.5f)
        }
    }

    /** 保存(ボタンの記号): 角を落とした円盤と、上の蓋と下の紙。 */
    private val Floppy by lazy {
        glyph("floppy") {
            moveTo(5f, 3f); lineTo(16f, 3f); lineTo(21f, 8f); lineTo(21f, 19f); quadTo(21f, 21f, 19f, 21f); lineTo(5f, 21f); quadTo(3f, 21f, 3f, 19f)
            lineTo(3f, 5f); quadTo(3f, 3f, 5f, 3f); close()
            moveTo(7.5f, 3f); lineTo(7.5f, 8f); lineTo(14.5f, 8f); lineTo(14.5f, 3f)
            moveTo(7f, 21f); lineTo(7f, 13.5f); lineTo(17f, 13.5f); lineTo(17f, 21f)
        }
    }

    /** ごみ箱: 取っ手のある蓋と、縦の筋 2 本。 */
    private val Trash by lazy {
        glyph("trash") {
            moveTo(4f, 6f); lineTo(20f, 6f); moveTo(9f, 6f); lineTo(9f, 3.5f); lineTo(15f, 3.5f); lineTo(15f, 6f)
            moveTo(6f, 6f); lineTo(6.9f, 19.2f); quadTo(7f, 21f, 8.8f, 21f); lineTo(15.2f, 21f); quadTo(17f, 21f, 17.1f, 19.2f); lineTo(18f, 6f)
            moveTo(10f, 10.5f); lineTo(10f, 16.5f); moveTo(14f, 10.5f); lineTo(14f, 16.5f)
        }
    }

    /** 設定(ボタンの記号): 歯車(歯 8 つ)と軸の穴。 */
    private val Gear by lazy {
        glyph("gear") {
            for (k in 0 until 8) for ((i, o) in listOf(-14.0, -8.5, 8.5, 14.0).withIndex()) {
                val r = if (i == 0 || i == 3) 7.0 else 9.6
                val a = Math.toRadians(-90.0 + k * 45.0 + o)
                val x = (12.0 + r * Math.cos(a)).toFloat()
                val y = (12.0 + r * Math.sin(a)).toFloat()
                if (k == 0 && i == 0) moveTo(x, y) else lineTo(x, y)
            }
            close(); circle(12f, 12f, 3f)
        }
    }

    /** ゲーム: コントローラー(左に十字、右に 2 つのボタン)。 */
    private val Game by lazy {
        glyph("game") {
            moveTo(7.3f, 6.5f); lineTo(16.7f, 6.5f); curveTo(20f, 6.5f, 21.4f, 10f, 22f, 14.6f); curveTo(22.5f, 18.4f, 19.2f, 19.6f, 17.4f, 17.2f)
            lineTo(15.8f, 15f); lineTo(8.2f, 15f); lineTo(6.6f, 17.2f); curveTo(4.8f, 19.6f, 1.5f, 18.4f, 2f, 14.6f); curveTo(2.6f, 10f, 4f, 6.5f, 7.3f, 6.5f); close()
            moveTo(8.3f, 9f); lineTo(8.3f, 12.4f); moveTo(6.6f, 10.7f); lineTo(10f, 10.7f)
            dot(15f, 11.7f); dot(17f, 9.7f)
        }
    }

    /** 録画: 円と、中の塗った点(線を重ねて塗る)。 */
    private val Record by lazy { glyph("record") { circle(12f, 12f, 9f); circle(12f, 12f, 3.4f); circle(12f, 12f, 1.8f); dot(12f, 12f) } }

    /** 画像: 額と、日と山。 */
    private val Image by lazy {
        glyph("image") {
            rrect(3f, 4f, 21f, 20f, 2f); circle(8.3f, 9.3f, 1.6f)
            moveTo(3.8f, 18.6f); lineTo(10.5f, 13f); lineTo(14f, 16f); lineTo(16.8f, 13.6f); lineTo(20.6f, 17f)
        }
    }

    /** 通知: 鈴と、下の舌。 */
    private val Bell by lazy {
        glyph("bell") {
            moveTo(4.5f, 17.5f); lineTo(6f, 15f); lineTo(6f, 10.5f); arcTo(6f, 6f, 0f, false, true, 18f, 10.5f); lineTo(18f, 15f); lineTo(19.5f, 17.5f); close()
            moveTo(10f, 20.3f); quadTo(12f, 21.8f, 14f, 20.3f); moveTo(12f, 4.5f); lineTo(12f, 3f)
        }
    }

    /** 電球: 丸い玉と口金。 */
    private val Bulb by lazy {
        glyph("bulb") {
            moveTo(9f, 17.5f); lineTo(9f, 15.3f); arcTo(6.5f, 6.5f, 0f, true, true, 15f, 15.3f); lineTo(15f, 17.5f); close()
            moveTo(10f, 21f); lineTo(14f, 21f)
        }
    }

    /** 明るさ: 日と 8 本の光。 */
    private val Sun by lazy {
        glyph("sun") {
            circle(12f, 12f, 4f)
            for (k in 0 until 8) {
                val a = Math.toRadians(k * 45.0)
                moveTo((12 + 7.2 * Math.cos(a)).toFloat(), (12 + 7.2 * Math.sin(a)).toFloat()); lineTo((12 + 9.4 * Math.cos(a)).toFloat(), (12 + 9.4 * Math.sin(a)).toFloat())
            }
        }
    }

    /** 止める(音など): 角の丸い四角。非常停止の八角形とは別。 */
    private val Square by lazy { glyph("square") { rrect(6f, 6f, 18f, 18f, 2f) } }

    /** タイマー: 砂時計(上下の板と、真ん中で交わる 2 つの砂の入れ物)。 */
    private val Timer by lazy {
        glyph("timer") {
            moveTo(5.5f, 3f); lineTo(18.5f, 3f); moveTo(5.5f, 21f); lineTo(18.5f, 21f)
            moveTo(7.5f, 3f); lineTo(7.5f, 7f); quadTo(7.5f, 9f, 12f, 12f); quadTo(16.5f, 9f, 16.5f, 7f); lineTo(16.5f, 3f)
            moveTo(7.5f, 21f); lineTo(7.5f, 17f); quadTo(7.5f, 15f, 12f, 12f); quadTo(16.5f, 15f, 16.5f, 17f); lineTo(16.5f, 21f)
        }
    }

    /** ストップウォッチ: 上の押しボタンのある円と、斜めの針(時計の 2 本の針と見分ける)。 */
    private val Stopwatch by lazy {
        glyph("stopwatch") {
            circle(12f, 13.5f, 7.5f)
            moveTo(12f, 6f); lineTo(12f, 2.8f); moveTo(9.5f, 2.8f); lineTo(14.5f, 2.8f)
            moveTo(18.2f, 6.6f); lineTo(19.8f, 5f); moveTo(12f, 13.5f); lineTo(15f, 10.5f)
        }
    }

    private val Minus by lazy { glyph("minus") { moveTo(5f, 12f); lineTo(19f, 12f) } }

    /** どれか 1 つ: 途中で交わる 2 本の矢印。 */
    private val Shuffle by lazy {
        glyph("shuffle") {
            moveTo(3f, 7f); lineTo(6.5f, 7f); curveTo(11f, 7f, 12.5f, 17f, 17f, 17f); lineTo(21f, 17f)
            moveTo(3f, 17f); lineTo(6.5f, 17f); curveTo(8.3f, 17f, 9.5f, 15.6f, 10.4f, 14f)
            moveTo(13.4f, 10f); curveTo(14.3f, 8.4f, 15.3f, 7f, 17f, 7f); lineTo(21f, 7f)
            moveTo(18f, 4f); lineTo(21f, 7f); lineTo(18f, 10f); moveTo(18f, 14f); lineTo(21f, 17f); lineTo(18f, 20f)
        }
    }

    private val Heart by lazy {
        glyph("heart") {
            moveTo(12f, 20.5f); curveTo(5f, 15.5f, 2.5f, 12.3f, 2.5f, 8.8f); curveTo(2.5f, 6f, 4.6f, 4f, 7.2f, 4f); curveTo(9.2f, 4f, 11f, 5.2f, 12f, 7f)
            curveTo(13f, 5.2f, 14.8f, 4f, 16.8f, 4f); curveTo(19.4f, 4f, 21.5f, 6f, 21.5f, 8.8f); curveTo(21.5f, 12.3f, 19f, 15.5f, 12f, 20.5f); close()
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

    val Camera by lazy {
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
