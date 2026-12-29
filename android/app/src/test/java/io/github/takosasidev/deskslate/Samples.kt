// 画面の絵(ShotsTest)と画面の試験で使う見本の状態。名前と値はどれも作り物。
package io.github.takosasidev.deskslate

import android.app.Activity
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Canvas
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Paint
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.core.graphics.Insets
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import io.github.takosasidev.deskslate.link.PcEntry
import kotlin.math.sin

/** 高さ [px] のキーボードが出た事にする(0 は閉じた)。画面のスレッドで呼ぶ。 */
internal fun keyboard(activity: Activity, px: Int) {
    val ime = WindowInsetsCompat.Type.ime()
    val insets = WindowInsetsCompat.Builder().setInsets(ime, Insets.of(0, 0, 0, px)).setVisible(ime, px > 0).build()
    ViewCompat.dispatchApplyWindowInsets(activity.window.decorView, insets)
}

internal object Samples {
    val PC = PcEntry("pc-0001", "作業机の PC", "00", "AA==", pairedAt = 1_766_500_000_000, lastHost = "192.0.2.10")

    private fun key(
        id: String, row: Int, col: Int, label: String, color: String, icon: String?, hold: Boolean = false, long: Boolean = false,
        onLabel: String? = null, onColor: String? = null, onIcon: String? = null, dial: Boolean = false, turn: Boolean = false, mid: Boolean = false,
    ) = PanelButton(id, row, col, label, color, icon, hold, onLabel, onColor, onIcon, long = long, dial = dial, turn = turn, mid = mid)

    val WORK = PanelPage(
        "p1", "作業", 3, 5,
        listOf(
            key("play", 0, 0, "再生/停止", "teal", "play", onLabel = "再生中", onIcon = "pause"),
            key("next", 0, 1, "次の曲", "teal", "next"),
            key("mute", 0, 2, "消音", "orange", "mute", onColor = "red"),
            key("mic", 0, 3, "マイク", "red", "mic", onLabel = "マイク切", onIcon = "micOff"),
            key("clock", 0, 4, "時計", "gray", null),
            key("web", 1, 0, "ブラウザ", "blue", "web"),
            key("files", 1, 1, "ファイル", "blue", "folder"),
            key("editor", 1, 2, "エディター", "purple", "code"),
            key("shot", 1, 3, "画面を切り取る", "gray", "camera"),
            key("rec", 1, 4, "録画", "red", "record", long = true),
            key("copy", 2, 0, "コピー", "gray", "copy"),
            key("paste", 2, 1, "貼り付け", "gray", "paste"),
            key("undo", 2, 2, "元に戻す", "yellow", "undo"),
            key("talk", 2, 3, "押して話す", "green", "headphones", hold = true),
            key("cpu", 2, 4, "CPU", "gray", null),
        ),
    )

    private val CHAT = PanelPage(
        "p2", "通話", 2, 4,
        listOf(
            key("c1", 0, 0, "ミュート", "red", "micOff"), key("c2", 0, 1, "スピーカー", "teal", "headphones"),
            key("c3", 0, 2, "共有", "blue", "monitor"), key("c4", 1, 0, "抜ける", "red", "power"),
        ),
    )

    private val GAME = PanelPage("p3", "ゲーム", 4, 6, (0 until 24).map { key("g$it", it / 6, it % 6, "キー ${it + 1}", listOf("gray", "teal", "blue", "purple")[it / 6], if (it % 2 == 0) "game" else null) })

    /** 新しい動作: つまみ・タイマー・ストップウォッチ・カウンター・音・フォルダを開くボタン。 */
    private val DESK = PanelPage(
        "p4", "机", 3, 5,
        listOf(
            key("vol", 0, 0, "ゲーム", "teal", "game", dial = true), key("volMuted", 0, 1, "音楽", "purple", "music", dial = true),
            key("volGone", 0, 2, "通話", "blue", "headphones", dial = true), key("volAll", 0, 3, "全体", "gray", "sound", dial = true),
            key("cough", 0, 4, "せき払い", "red", "micOff", hold = true),
            key("tea", 1, 0, "お茶", "green", "timer", long = true), key("noodle", 1, 1, "カップ麺", "orange", "timer", long = true),
            key("bath", 1, 2, "お風呂", "blue", "timer", long = true), key("run", 1, 3, "作業時間", "teal", "stopwatch", long = true),
            key("count", 1, 4, "倒した数", "yellow", "plus", long = true),
            key("clap", 2, 0, "拍手", "orange", "sound"), key("bgm", 2, 1, "待機の曲", "purple", "music"),
            key("dice", 2, 2, "ランダム", "gray", "shuffle"), key("sounds", 2, 3, "効果音", "orange", "folder"), key("quit", 2, 4, "ゲームを閉じる", "red", "close"),
        ),
    )

    /** 升の低いページのつまみと値(輪を出せない)。 */
    private val SMALL = PanelPage(
        "p5", "細かい升", 6, 8,
        (0 until 48).map { i ->
            when (i % 6) {
                0 -> key("d$i", i / 8, i % 8, "音量 ${i + 1}", "teal", "sound", dial = true)
                2 -> key("j$i", i / 8, i % 8, "つまみ ${i + 1}", "orange", "search", turn = true)
                1 -> key("t$i", i / 8, i % 8, "タイマー", "green", "timer", long = true)
                3 -> key("m$i", i / 8, i % 8, "声とゲーム", "purple", "headphones", dial = true, mid = true)
                else -> key("k$i", i / 8, i % 8, "キー ${i + 1}", "gray", if (i % 2 == 0) "star" else null)
            }
        },
    )

    /** キーのつまみと、真ん中のあるつまみ。 */
    private val EDIT = PanelPage(
        "p6", "編集", 3, 5,
        listOf(
            key("zoom", 0, 0, "拡大・縮小", "orange", "search", turn = true), key("jog", 0, 1, "タイムライン", "purple", "next", turn = true),
            key("back", 0, 2, "戻す・やり直す", "yellow", "undo", turn = true), key("noicon", 1, 0, "送り", "teal", null, turn = true),
            key("nolabel", 1, 1, "", "blue", "pages", turn = true), key("vol2", 1, 2, "全体", "gray", "sound", dial = true),
            key("lean", 1, 3, "声とゲーム", "green", "headphones", dial = true, mid = true), key("leanMid", 1, 4, "声とゲーム", "green", "headphones", dial = true, mid = true),
            key("leanLow", 2, 0, "声とゲーム", "blue", "game", dial = true, mid = true), key("leanHigh", 2, 1, "", "blue", null, dial = true, mid = true),
            key("leanGone", 2, 2, "声とゲーム", "blue", "game", dial = true, mid = true),
        ),
    )

    /** フォルダ(列に出ない)。 */
    private val SOUNDS = PanelPage(
        "f1", "効果音", 3, 4,
        listOf("拍手", "歓声", "ドラムロール", "正解", "不正解", "笑い", "太鼓", "鐘", "雷", "足音").mapIndexed { i, s -> key("s$i", i / 4, i % 4, s, listOf("orange", "yellow", "purple")[i % 3], "sound") },
        folder = true,
    )

    val PANEL = PanelLayout(listOf(WORK, CHAT, GAME, DESK, SMALL, EDIT, SOUNDS))

    val MIXER = MixerState(
        MixerChannel(62, false),
        listOf(
            MixerRow("music.exe", "音楽", 74, false, true), MixerRow("voice.exe", "ボイスチャット", 88, false, true),
            MixerRow("web.exe", "ブラウザ", 40, false, false), MixerRow("game.exe", "ゲーム", 55, true, true),
            MixerRow("system", "システム音", 20, false, false),
        ),
        device = "スピーカー (USB オーディオ)",
        presets = listOf(MixerPresetInfo("a", "ヘッドホン", "ヘッドホン"), MixerPresetInfo("b", "夜", "スピーカー (USB オーディオ)")),
        currentPreset = "b", canUndo = true, canSave = true,
        outputs = listOf(MixerOutputInfo("o1", "スピーカー (USB オーディオ)"), MixerOutputInfo("o2", "ヘッドホン")), output = "o1", micMuted = false,
    )

    private val TILES = listOf(
        DashTileDef("t-clock", DashKind.CLOCK, "時計", null), DashTileDef("t-cpu", DashKind.CPU, "CPU", "%"),
        DashTileDef("t-gpu", DashKind.GPU, "GPU", "%"), DashTileDef("t-mem", DashKind.MEMORY, "メモリ", "%"),
        DashTileDef("t-ct", DashKind.CPU_TEMP, "CPU 温度", "℃"), DashTileDef("t-net", DashKind.NET, "通信", null),
        DashTileDef("t-mon", DashKind.MONITOR, "自宅のサーバー", null), DashTileDef("t-disk", DashKind.DISK, "C: の空き", "%"),
        DashTileDef("t-q", DashKind.QUAKE_LIST, "地震", null),
    )

    /** 天気の 3 つの大きさと、取れていない物。 */
    private val SKY = listOf(
        DashTileDef("w-large", DashKind.WEATHER, "天気", "°C", "large"), DashTileDef("w-wide", DashKind.WEATHER, "旅先", "°C", "wide"),
        DashTileDef("w-small", DashKind.WEATHER, "", "°C", "small"), DashTileDef("w-none", DashKind.WEATHER, "天気", "°C", "small"),
    )

    private fun weather(now: String, day: Boolean, value: Double) = DashTileValue(
        "ok", value, null, null,
        DashWeather(
            now, day, 11, -4, 40, "見本の町",
            listOf(WeatherHour("15:00", "rain", 8, 60), WeatherHour("18:00", "clear", 6, 30), WeatherHour("21:00", "partly", 4, null), WeatherHour("00:00", "snow", -2, 80)),
            listOf(WeatherDay("2026-12-26", "clear", 12, 1, 0), WeatherDay("2026-12-27", "thunder", 10, 3, 90), WeatherDay("2026-12-28", "fog", 9, -3, 10)),
        ),
    )

    val DASH = DashLayout(listOf(DashPageDef("d1", "PC", TILES), DashPageDef("d2", "見張り", TILES.takeLast(3)), DashPageDef("d3", "空", SKY)))

    private fun wave(base: Double, amp: Double, slow: Double) =
        Trend.EMPTY.add(FloatArray(Trends.KEEP) { (base + amp * sin(it / slow) + amp * 0.4 * sin(it / (slow / 5))).toFloat() })

    val DASH_DATA = DashData(
        "2026-12-24T17:00:00+09:00",
        mapOf(
            "t-clock" to DashTileValue("ok", null, "17:00", null), "t-cpu" to DashTileValue("ok", 34.0, null, null),
            "t-gpu" to DashTileValue("warn", 91.0, null, null), "t-mem" to DashTileValue("ok", 58.0, "18.6 / 32.0 GB", null),
            "t-ct" to DashTileValue("ok", 61.0, null, null), "t-net" to DashTileValue("ok", null, "↑ 1.2 MB/s ↓ 3.4 MB/s", null),
            "t-mon" to DashTileValue("bad", null, "応答なし", "2026-12-24T16:20:00+09:00"), "t-disk" to DashTileValue("ok", 42.0, "390 GB", null),
            "w-large" to weather("showers", true, 7.6), "w-wide" to weather("partly", false, -12.4), "w-small" to weather("clear", true, 18.0),
            "w-none" to DashTileValue("unavailable", null, "まだ取れていません", null),
            "t-q" to DashTileValue("ok", null, "12/24 16:02 見本沖 M4.0 最大震度 3\n12/24 11:40 見本地方 M5.2 最大震度 4\n12/23 22:15 見本湾 M3.1 最大震度 1", null),
        ),
    )

    private val TRENDS = mapOf("t-cpu" to wave(34.0, 14.0, 22.0), "t-gpu" to wave(78.0, 15.0, 30.0), "t-ct" to wave(58.0, 5.0, 40.0), "t-net" to wave(3.2e6, 1.4e6, 14.0))

    val SONG = NowPlaying("見本の曲(とても長い題名が入ることもある)", "見本の歌手", playing = true, positionMs = 83_000, durationMs = 214_000, artId = 1, canSeek = true)

    /** ジャケットの代わりの絵(斜めの二色)。 */
    fun cover(): ImageBitmap = ImageBitmap(96, 96).also { b ->
        val c = Canvas(b)
        c.drawRect(Rect(0f, 0f, 96f, 96f), Paint().apply { color = Color(0xFF3B2A6B) })
        c.drawCircle(Offset(64f, 34f), 40f, Paint().apply { color = Color(0xFFE07A5F) })
    }

    private val FEATURES = Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false, typeText = true, typeEnter = true, clipRead = true)

    /** つながって 5 つのタブが使える状態。 */
    fun on(tab: Tab) = UiState(
        screen = Screen.TABS, pcs = listOf(PC), link = Link.ON, shownPc = PC, features = FEATURES, tab = tab,
        layout = PANEL, pageId = "p1", live = LIVE, lit = setOf("play", "mic", "volMuted", "tea", "run", "bgm", "d6"), levels = LEVELS,
        mixer = MIXER, dashLayout = DASH, dashPageId = "d1", dashData = DASH_DATA, dashAt = 1, trends = TRENDS,
        nowPlaying = SONG, nowPlayingAt = 1, nowPlayingArt = ArtImage(1, cover()),
    )

    private val LIVE = mapOf(
        "clock" to "17:00", "cpu" to "34%", "vol" to "45%", "volMuted" to "80%", "volGone" to "—", "volAll" to "62%",
        "tea" to "2:31", "noodle" to "3:00", "bath" to "12:05", "run" to "1:04:32", "count" to "17", "bgm" to "0:48",
    ) + (0 until 48).filter { it % 6 == 1 }.associate { "t$it" to "${it % 5}:0${it % 9}" }

    private val LEVELS = mapOf("vol" to 45, "volMuted" to 80, "volGone" to ButtonLive.NO_LEVEL, "volAll" to 62, "tea" to 84, "bath" to 60) +
        (0 until 48).filter { it % 6 == 0 }.associate { "d$it" to it * 2 } + (0 until 48).filter { it % 6 == 1 }.associate { "t$it" to 90 - it } +
        (0 until 48).filter { it % 6 == 3 }.associate { "m$it" to listOf(50, 80, 0, 100)[it / 6 % 4] } + mapOf("lean" to 72, "leanMid" to 50, "leanLow" to 0, "leanHigh" to 100)

    fun home(vararg pcs: PcEntry) = UiState(pcs = pcs.toList())
}
