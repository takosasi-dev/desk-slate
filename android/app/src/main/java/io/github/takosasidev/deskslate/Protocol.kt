// DeskSlate が足すメッセージ(仕様書 §9.3)の読み書き: Features・Reject、パネルの 6 つ(ButtonLive・ShowTab を含む)、ミキサー・ダッシュボード・読み取り・写真・パッドの分(JSON の項目の並びは
// PC の Messages.cs の record と同じ。PhotoChunk と PadInput はビッグエンディアンのバイナリ)。タブの並びと選ぶタブを決める純粋な関数(FR-2・D-3)。
// Compose と R を参照しない(JVM の単体テストで確かめる)。機能の型なので link ではなくここに置く(INV-14)。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.Hex
import io.github.takosasidev.deskslate.link.Messages
import io.github.takosasidev.deskslate.link.sha256
import org.json.JSONArray
import org.json.JSONObject
import java.nio.ByteBuffer
import java.util.Locale

/** DeskSlate の機能のメッセージの番号(使う分だけ)。 */
object DsType {
    const val REJECT = 0x41
    const val FEATURES = 0x50
    const val PANEL_LAYOUT = 0x51
    const val BUTTON_PRESS = 0x52
    const val BUTTON_RESULT = 0x53
    const val SHOW_PAGE = 0x54
    const val BUTTON_LIVE = 0x55
    const val SHOW_TAB = 0x56
    /** 端末 → PC。押している間だけ押すキーのボタン。 */
    const val BUTTON_HOLD = 0x57
    /** PC → 端末。再生中の曲(JSON)と、そのジャケットの絵(バイナリ)。 */
    const val NOW_PLAYING = 0x58
    const val NOW_PLAYING_ART = 0x59
    /** 端末 → PC。再生の操作。断られたら Reject(forType 0x5A)。 */
    const val MEDIA_COMMAND = 0x5A
    /** PC → 端末。ボタンの絵(バイナリ)。 */
    const val BUTTON_ART = 0x5B
    /** PC → 端末。タイマーのボタンが時間になった(1 回)。 */
    const val TIMER_DONE = 0x5C
    /** 端末 → PC。音量のつまみのボタンを動かした。断られたら Reject(forType 0x5D)。 */
    const val DIAL_SET = 0x5D
    /** 端末 → PC。キーのつまみのボタンをなぞった段の数。断られたら Reject(forType 0x5E)。 */
    const val DIAL_TURN = 0x5E
    /** PC → 端末。前面のアプリに合わせて、ダッシュボードのページへ替わる・前の画面へ戻す。 */
    const val AUTO_SCREEN = 0x5F
    const val MIXER_STATE = 0x60
    const val MIXER_SET = 0x61
    /** 端末 → PC。保存したミキサーのプリセットを選ぶ。断られたら Reject(forType 0x62)。 */
    const val MIXER_PRESET = 0x62
    /** 端末 → PC。直前に当てたプリセットの前へ戻す(中身は {})。断られたら Reject(forType 0x63)。 */
    const val MIXER_UNDO = 0x63
    /** 端末 → PC。今の音量に名前を付けてプリセットにする。断られたら Reject(forType 0x64)。 */
    const val MIXER_PRESET_SAVE = 0x64
    /** PC → 端末。ミキサーの音の高さ(バイナリ)。[MIXER_WATCH] で見ていると伝えた間だけ届く。 */
    const val MIXER_LEVELS = 0x65
    /** 端末 → PC。音の出力先を切り替える。断られたら Reject(forType 0x66)。 */
    const val MIXER_OUTPUT = 0x66
    /** 端末 → PC。音の高さを見ているか。 */
    const val MIXER_WATCH = 0x67
    const val DASH_LAYOUT = 0x70
    const val DASH_DATA = 0x71
    const val DASH_ALERT = 0x72
    const val SCAN_TEXT = 0x80
    const val SCAN_RESULT = 0x81
    const val PHOTO_BEGIN = 0x82
    const val PHOTO_CHUNK = 0x83
    const val PHOTO_END = 0x84
    const val PHOTO_RESULT = 0x85
    /** 端末で打った文(端末 → PC)と結果。 */
    const val TEXT_SEND = 0x86
    const val TEXT_RESULT = 0x87
    /** PC のクリップボードの文を求める(端末 → PC)と、その文。 */
    const val CLIPBOARD_GET = 0x88
    const val CLIPBOARD_TEXT = 0x89
    const val PAD_INPUT = 0x90
    const val PAD_RESULT = 0x91
}

// ---- ミキサー(0x60〜0x67) ----

/** 全体の音量とミュート(音量は 0〜100)。 */
data class MixerChannel(val volume: Int, val muted: Boolean)

/** 1 行(exe でまとめた物)。[key] は exe 名の小文字か "system"、[active] は音を出しているか、[art] はアプリの絵の印(ButtonArt と同じ。無ければ null)。 */
data class MixerRow(val key: String, val name: String, val volume: Int, val muted: Boolean, val active: Boolean, val art: String? = null)

/** 選べる音の出力先。[id] は PC が付けた印(デバイスの名前や本当の ID ではない)。 */
data class MixerOutputInfo(val id: String, val name: String)

/** PC から届いたミキサー。[noDevice] は既定の再生デバイスが無い(このとき rows は空)。 */
data class MixerState(
    val master: MixerChannel,
    val rows: List<MixerRow>,
    val noDevice: Boolean = false,
    /** PC の今の既定の再生デバイスの名前(古い PC は送らない = null)。 */
    val device: String? = null,
    /** PC に保存された音量プリセット(古い PC は送らない = 空)。 */
    val presets: List<MixerPresetInfo> = emptyList(),
    /** 今のプリセットの id(PC が最後に当てた・保存した物。無い・古い PC は null)。音量を変えると PC がこのプリセットに自動で保存する。 */
    val currentPreset: String? = null,
    /** 直前に当てたプリセットの前へ戻せる(当ててから 60 秒の間。古い PC は送らない = 偽)。 */
    val canUndo: Boolean = false,
    /** 今の音量をプリセットに保存できる(古い PC は送らない = 偽。この時は保存の鍵を出さない)。 */
    val canSave: Boolean = false,
    /** 切り替えられる出力先と、今の物の id(古い PC は送らない = 空・null。この時は選ぶ欄を出さない)。 */
    val outputs: List<MixerOutputInfo> = emptyList(),
    val output: String? = null,
    /** 既定のマイクの消音(マイクが無い・古い PC は null。この時はマイクの列を出さない)。 */
    val micMuted: Boolean? = null,
) {
    companion object {
        const val MASTER = "master"
        /** 既定のマイクの key(MixerSet の muted だけ)。 */
        const val MIC = "mic"

        /**
         * master・rows と行の 5 つは必須。noDevice は無ければ偽(Core が足す項目)。音量は 0〜100 に丸める。
         * 残りは任意(無い・形の違う物は null・空・偽)。プリセットと出力先は id と name が読めない物だけ捨てる(任意の項目なので接続は切らない)。
         */
        fun parse(p: ByteArray): MixerState = Messages.json(p) { o ->
            val m = o.getJSONObject("master")
            val rs = o.getJSONArray("rows")
            val ps = o.optJSONArray("presets")
            MixerState(
                MixerChannel(m.getInt("volume").coerceIn(0, 100), m.getBoolean("muted")),
                (0 until rs.length()).map { i ->
                    val r = rs.getJSONObject(i)
                    MixerRow(
                        r.getString("key"), r.getString("name"), r.getInt("volume").coerceIn(0, 100), r.getBoolean("muted"), r.getBoolean("active"),
                        artMark(r.opt("art")),
                    )
                },
                o.optBoolean("noDevice", false),
                if (o.isNull("device")) null else o.optString("device"),
                if (ps == null) emptyList() else (0 until ps.length()).mapNotNull { i ->
                    val r = ps.optJSONObject(i) ?: return@mapNotNull null
                    val id = r.optString("id")
                    val name = r.optString("name")
                    if (id.isEmpty() || name.isEmpty()) null else MixerPresetInfo(id, name, r.optString("device"))
                },
                if (o.isNull("currentPreset")) null else o.optString("currentPreset").ifEmpty { null },
                o.opt("canUndo") == true,
                o.opt("canSave") == true,
                o.optJSONArray("outputs")?.let { os ->
                    (0 until os.length()).mapNotNull { i ->
                        val r = os.optJSONObject(i)
                        val id = r?.optString("id").orEmpty()
                        val name = r?.optString("name").orEmpty()
                        if (id.isEmpty() || name.isEmpty()) null else MixerOutputInfo(id, name)
                    }
                }.orEmpty(),
                o.opt("output") as? String,
                o.optJSONObject("mic")?.opt("muted") as? Boolean,
            )
        }
    }
}

/** 音の高さ(0x65、バイナリ): `[全体][行の数][行ごと]`(音量を掛ける前のピーク、0〜255)。行の並びは最後の MixerState と同じ。 */
class MixerLevels(val whole: Int, val rows: IntArray) {
    companion object {
        /** 長さの合わない物は null(毎秒 10 回ほど届く飾りなので、接続は切らずに読み飛ばす)。 */
        fun parse(p: ByteArray): MixerLevels? {
            if (p.size < 2 || p.size != 2 + (p[1].toInt() and 0xFF)) return null
            return MixerLevels(p[0].toInt() and 0xFF, IntArray(p.size - 2) { p[2 + it].toInt() and 0xFF })
        }
    }
}

/** 端末が送る出力先の切り替え(0x66)。[id] は MixerState の outputs の物。結果は返らず、MixerState が変わるか Reject が来る。 */
data class MixerOutput(val id: String) {
    fun toJson(): ByteArray = jsonOf("id" to id)
}

/** 端末が送る「音の高さを見ている・やめた」(0x67)。 */
data class MixerWatch(val on: Boolean) {
    fun toJson(): ByteArray = jsonOf("on" to on)
}

/** PC に保存された音量プリセット 1 件。[device] は選ぶと切り替わる再生デバイスの名前。 */
data class MixerPresetInfo(val id: String, val name: String, val device: String)

/** 端末が送るプリセットの選択(0x62)。結果は返らず、MixerState が変わるか Reject(forType 0x62)が来る。 */
data class MixerPreset(val id: String) {
    fun toJson(): ByteArray = jsonOf("id" to id)
}

/** 端末が送る「元に戻す」(0x63)と「今の音量を保存」(0x64)の中身。結果は返らず、MixerState が変わるか Reject が来る。 */
object MixerPresetOps {
    fun undoJson(): ByteArray = jsonOf()

    /** 名前は PC でも確かめる(20 文字まで、空は断る)。 */
    fun saveJson(name: String): ByteArray = jsonOf("name" to name)
}

/** 端末が送る音量かミュート(どちらか片方。無い方は書かない)。key は行の key か "master" か "mic"(ミュートだけ)。 */
data class MixerSet(val key: String, val volume: Int? = null, val muted: Boolean? = null) {
    fun toJson(): ByteArray = jsonOf("key" to key, "volume" to volume?.coerceIn(0, 100), "muted" to muted)
}

// ---- ダッシュボード(0x70〜0x72) ----

/** タイルの定義(見た目だけ)。[kind] は §9.8 の名前。知らない kind も捨てずに持つ(描く側が汎用の形で出す)。[size] は small・wide・large(無ければ種類で決まる)。 */
data class DashTileDef(val id: String, val kind: String, val title: String, val unit: String?, val size: String? = null)

data class DashPageDef(val id: String, val name: String, val tiles: List<DashTileDef>)

/** PC から届いたダッシュボードの並び(0x70)。 */
data class DashLayout(val pages: List<DashPageDef>) {
    fun page(id: String?): DashPageDef? = pages.firstOrNull { it.id == id }

    /** そのタイルのあるページ(無ければ null)。 */
    fun pageOf(tileId: String): DashPageDef? = pages.firstOrNull { p -> p.tiles.any { it.id == tileId } }

    fun tile(id: String): DashTileDef? = pages.firstNotNullOfOrNull { p -> p.tiles.firstOrNull { it.id == id } }

    companion object {
        /** pages・ページの id・name・tiles、タイルの id・kind は必須(無ければ ProtocolException)。title が無ければ空、unit は任意。 */
        fun parse(p: ByteArray): DashLayout = Messages.json(p) { o ->
            val pages = o.getJSONArray("pages")
            DashLayout(
                (0 until pages.length()).map { i ->
                    val pg = pages.getJSONObject(i)
                    val ts = pg.getJSONArray("tiles")
                    DashPageDef(
                        pg.getString("id"), pg.getString("name"),
                        (0 until ts.length()).map { j ->
                            val t = ts.getJSONObject(j)
                            DashTileDef(t.getString("id"), t.getString("kind"), t.optString("title", ""), t.optText("unit"), t.opt("size") as? String)
                        },
                    )
                },
            )
        }
    }
}

/** 1 つのタイルの値。[state] は届いた文字のまま(知らない値も残す)。[since] は PC の時計の ISO 8601。 */
data class DashTileValue(val state: String, val value: Double?, val text: String?, val since: String?, val weather: DashWeather? = null)

/** 3 時間おきの予報の 1 つ。[at] は、その場所の時刻「HH:mm」。[pop] は降水確率(%)。 */
data class WeatherHour(val at: String, val sky: String, val temp: Int, val pop: Int?)

/** 明日からの 1 日。[date] は、その場所の日付「yyyy-MM-dd」。 */
data class WeatherDay(val date: String, val sky: String, val hi: Int, val lo: Int, val pop: Int?)

/** 天気のタイルの中身(気温は [DashTileValue.value])。[now] は空のようすの名前(絵を選ぶ。知らない名前は絵なし)、[day] は今が昼か。 */
data class DashWeather(
    val now: String, val day: Boolean, val hi: Int? = null, val lo: Int? = null, val pop: Int? = null, val place: String? = null,
    val hours: List<WeatherHour> = emptyList(), val days: List<WeatherDay> = emptyList(),
) {
    companion object {
        /** 甘く読む(毎秒届く物なので): 今の空が無ければ全体を無い物に、項目の欠けた時間と日は飛ばす。 */
        fun of(o: JSONObject?): DashWeather? {
            val now = o?.opt("now") as? String ?: return null
            fun JSONObject.int(name: String) = (opt(name) as? Number)?.toInt()
            fun <T : Any> list(name: String, read: (JSONObject) -> T?): List<T> =
                (o.opt(name) as? JSONArray)?.let { a -> (0 until minOf(a.length(), MAX)).mapNotNull { i -> (a.opt(i) as? JSONObject)?.let(read) } }.orEmpty()
            return DashWeather(
                now, o.opt("day") != false, o.int("hi"), o.int("lo"), o.int("pop"), (o.opt("place") as? String)?.ifBlank { null },
                list("hours") { h -> WeatherHour(h.opt("at") as? String ?: return@list null, h.opt("sky") as? String ?: "", h.int("temp") ?: return@list null, h.int("pop")) },
                list("days") { d -> WeatherDay(d.opt("date") as? String ?: return@list null, d.opt("sky") as? String ?: "", d.int("hi") ?: return@list null, d.int("lo") ?: return@list null, d.int("pop")) },
            )
        }

        private const val MAX = 8
    }
}

/** PC から 1 秒ごとに届く全量(0x71)。 */
data class DashData(val at: String?, val tiles: Map<String, DashTileValue>) {
    companion object {
        /**
         * 壊れていると見るのは tiles が無い・オブジェクトでない時だけ(ProtocolException)。タイルの中は甘く読む: 形の違う項目は無いものとし、
         * state が無ければ unknown(毎秒届く物なので、1 つの項目のずれで接続を切り直す輪にしない)。
         */
        fun parse(p: ByteArray): DashData = Messages.json(p) { o ->
            val ts = o.getJSONObject("tiles")
            val tiles = LinkedHashMap<String, DashTileValue>()
            for (id in ts.keys()) {
                val t = ts.opt(id) as? JSONObject ?: continue
                tiles[id] = DashTileValue(
                    t.opt("state") as? String ?: "unknown",
                    (t.opt("value") as? Number)?.toDouble()?.takeIf { !it.isNaN() && !it.isInfinite() },
                    t.opt("text") as? String,
                    t.opt("since") as? String,
                    DashWeather.of(t.opt("weather") as? JSONObject),
                )
            }
            DashData(o.opt("at") as? String, tiles)
        }
    }
}

/** 知らせ(0x72)。[kind] は monitor か quake(知らない物もそのまま)。 */
data class DashAlert(val tileId: String, val kind: String, val text: String) : AutoMove {
    companion object {
        fun parse(p: ByteArray): DashAlert = Messages.json(p) { DashAlert(it.getString("tileId"), it.getString("kind"), it.optString("text", "")) }
    }
}

// ---- 読み取り(0x80・0x81) ----

/** 読めた文字。[format] は ZXing の BarcodeFormat の名前。 */
data class ScanText(val scanId: Long, val format: String, val text: String) {
    fun toJson(): ByteArray = jsonOf("scanId" to scanId, "format" to format, "text" to text)
}

data class ScanResult(val scanId: Long, val ok: Boolean, val reason: String?) {
    companion object {
        fun parse(p: ByteArray): ScanResult = Messages.json(p) { ScanResult(it.getLong("scanId"), it.getBoolean("ok"), it.optText("reason")) }
    }
}

// ---- 写真(0x82〜0x85) ----

/** [sha256] は小文字の 16 進 64 文字。 */
data class PhotoBegin(val photoId: Long, val bytes: Long, val sha256: String) {
    fun toJson(): ByteArray = jsonOf("photoId" to photoId, "bytes" to bytes, "sha256" to sha256)
}

data class PhotoEnd(val photoId: Long) {
    fun toJson(): ByteArray = jsonOf("photoId" to photoId)
}

data class PhotoResult(val photoId: Long, val ok: Boolean, val reason: String?, val fileName: String?) {
    companion object {
        fun parse(p: ByteArray): PhotoResult = Messages.json(p) {
            PhotoResult(it.getLong("photoId"), it.getBoolean("ok"), it.optText("reason"), it.optText("fileName"))
        }
    }
}

/** 写真の分け方と PhotoChunk の形(D-15)。 */
object PhotoChunks {
    /** 1 つのかたまりの上限(256 KiB)。 */
    const val CHUNK = 256 * 1024
    /** 1 枚の上限(20 MiB。INV-16)。 */
    const val MAX_BYTES = 20 * 1024 * 1024

    /** かたまりの先頭の位置(空なら 0 個)。 */
    fun offsets(size: Int, chunk: Int = CHUNK): List<Int> = (0 until size step chunk).toList()

    /** `[photoId u32][offset u32][data]`。data は bytes の [offset] から最大 [chunk] バイト。 */
    fun frame(photoId: Long, bytes: ByteArray, offset: Int, chunk: Int = CHUNK): ByteArray {
        val n = minOf(chunk, bytes.size - offset)
        return ByteBuffer.allocate(8 + n).putInt(photoId.toInt()).putInt(offset).put(bytes, offset, n).array()
    }

    fun sha256Hex(bytes: ByteArray): String = Hex.of(sha256(bytes)).lowercase(Locale.ROOT)

    /** 次の photoId(1 から増やす u32。上限を超えたら 1 に戻る)。 */
    fun nextId(last: Long): Long = if (last >= 0xFFFF_FFFFL || last < 1) 1 else last + 1
}

// ---- パッド(0x90・0x91) ----

/** PadInput のバイナリ(§9.3 の表。PC の PadEvent.Parse と同じ並び)。 */
object PadInput {
    const val LEFT = 1
    const val RIGHT = 2

    fun move(dx: Int, dy: Int): ByteArray = xy(1, dx, dy)

    fun scroll(dx: Int, dy: Int): ByteArray = xy(2, dx, dy)

    fun button(which: Int, down: Boolean): ByteArray = byteArrayOf(3, which.toByte(), if (down) 1 else 0)

    fun click(which: Int): ByteArray = byteArrayOf(4, which.toByte())

    /** テンキーの名前(ASCII、255 バイトまで)。 */
    fun key(name: String): ByteArray {
        val b = name.toByteArray(Charsets.US_ASCII)
        require(b.size <= 255) { "key name too long" }
        return byteArrayOf(5, b.size.toByte()) + b
    }

    /** i16 に収める。 */
    fun clamp16(v: Int): Short = v.coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()

    private fun xy(kind: Int, dx: Int, dy: Int): ByteArray =
        ByteBuffer.allocate(5).put(kind.toByte()).putShort(clamp16(dx)).putShort(clamp16(dy)).array()
}

/** PC が断ったパッドの入力(断ったときだけ届く)。 */
data class PadResult(val ok: Boolean, val reason: String?) {
    companion object {
        fun parse(p: ByteArray): PadResult = Messages.json(p) { PadResult(it.getBoolean("ok"), it.optText("reason")) }
    }
}

/**
 * パネルのボタンの見た目だけ(D-12。動作の種類と中身は届かない)。[icon] は記号の名前で、無ければ null。
 * [hold] は押している間だけキーを押すボタン(ButtonHold で送る)。[onLabel]・[onColor]・[onIcon] は状態(ButtonLive の states)が真の間の見た目
 * (無ければ普段のまま)。[art] はボタンの絵(ButtonArt)の印で、16 進の小文字 16 桁(形の違う物は null)。[long] は長く押した時に動く物があるボタン。
 * [onArt] は状態が真の間の絵の印。[dial] は音量のつまみ(上下になぞると DialSet、軽く押すと ButtonPress = 消音)。
 * [turn] はキーのつまみ(上下になぞると DialTurn、軽く押すと ButtonPress。どのキーかは届かない)。
 * [mid] は真ん中(50)から上下へ振れる音量のつまみ(いつも [dial] と一緒。軽く押すと真ん中へ戻る)。
 */
data class PanelButton(
    val id: String, val row: Int, val col: Int, val label: String, val color: String, val icon: String?, val hold: Boolean = false,
    val onLabel: String? = null, val onColor: String? = null, val onIcon: String? = null, val art: String? = null, val long: Boolean = false,
    val onArt: String? = null, val dial: Boolean = false, val turn: Boolean = false, val mid: Boolean = false,
)

/** [folder] はフォルダのページ: ページの並びには出さず、ボタン(ShowPage の force)で開いた時だけ出す。 */
data class PanelPage(val id: String, val name: String, val rows: Int, val cols: Int, val buttons: List<PanelButton>, val folder: Boolean = false)

/** PC から届いたパネル(0x51)。行と列は PC の範囲(行 2〜6・列 2〜8)に丸め、升の外のボタンは捨てる(割り算や描画で落ちないように)。 */
data class PanelLayout(val pages: List<PanelPage>) {
    fun page(id: String?): PanelPage? = pages.firstOrNull { it.id == id }

    /** どのページかを問わず、その ID のボタン(無ければ null)。 */
    fun button(id: String): PanelButton? = pages.firstNotNullOfOrNull { p -> p.buttons.firstOrNull { it.id == id } }

    companion object {
        const val MIN_ROWS = 2
        const val MAX_ROWS = 6
        const val MIN_COLS = 2
        const val MAX_COLS = 8

        /**
         * 必須の項目(ページの id・name・rows・cols・buttons、ボタンの id・row・col・label・color)が無ければ ProtocolException。知らない項目は無視。
         * hold・long・dial・turn・mid とページの folder は真の時だけ真(無い・null・真偽でない値は偽。PC は偽なら書かない)。onLabel・onColor・onIcon・art・onArt は無くてよい
         * (文字でない値は無いものとする。古い PC は書かない)。
         */
        fun parse(p: ByteArray): PanelLayout = Messages.json(p) { o ->
            val pages = o.getJSONArray("pages")
            PanelLayout(
                (0 until pages.length()).map { i ->
                    val pg = pages.getJSONObject(i)
                    val rows = pg.getInt("rows").coerceIn(MIN_ROWS, MAX_ROWS)
                    val cols = pg.getInt("cols").coerceIn(MIN_COLS, MAX_COLS)
                    val bs = pg.getJSONArray("buttons")
                    val buttons = (0 until bs.length()).map { j ->
                        val b = bs.getJSONObject(j)
                        PanelButton(
                            b.getString("id"), b.getInt("row"), b.getInt("col"), b.getString("label"), b.getString("color"), b.optText("icon"), b.opt("hold") == true,
                            b.opt("onLabel") as? String, b.opt("onColor") as? String, b.opt("onIcon") as? String,
                            artMark(b.opt("art")), b.opt("long") == true, artMark(b.opt("onArt")), b.opt("dial") == true, b.opt("turn") == true, b.opt("mid") == true,
                        )
                    }.filter { it.row in 0 until rows && it.col in 0 until cols }
                    PanelPage(pg.getString("id"), pg.getString("name"), rows, cols, buttons, pg.opt("folder") == true)
                },
            )
        }
    }
}

/** 端末が送る押下(0x52)。[pressId] は押すたびに増やす番号。[long] は長く押した(並びに long の付いたボタンだけ)。 */
data class ButtonPress(val buttonId: String, val pressId: Long, val long: Boolean = false) {
    /** 項目の並びは PC の ButtonPressMsg と同じ(buttonId → pressId → long。long は真の時だけ書く)。 */
    fun toJson(): ByteArray = jsonOf("buttonId" to buttonId, "pressId" to pressId, "long" to if (long) true else null)
}

/** 端末が送る押したまま(0x57、hold のボタン)。触れた時と押している間は [down] が真、離す時に偽を 1 回。[pressId] は押下ごとに 1 つ。 */
data class ButtonHold(val buttonId: String, val pressId: Long, val down: Boolean) {
    /** 項目の並びは buttonId → pressId → down(docs/protocol.md)。 */
    fun toJson(): ByteArray = jsonOf("buttonId" to buttonId, "pressId" to pressId, "down" to down)
}

/**
 * 端末が送る JSON を、渡した順の項目で書く(PC の record の引数の順。JSONObject の並びは実装次第で、JVM のテストの org.json では
 * 入れた順にならない)。値が null の項目は書かない。文字は JSONObject.quote で書く(「/」は「\/」になるが、PC は同じ文字として読む)。
 */
private fun jsonOf(vararg fields: Pair<String, Any?>): ByteArray = fields.filter { it.second != null }
    .joinToString(",", "{", "}") { (k, v) -> JSONObject.quote(k) + ":" + if (v is String) JSONObject.quote(v) else v.toString() }
    .toByteArray(Charsets.UTF_8)

/** PC が返す結果(0x53)。[detail] は exit_code の番号など(文字)。 */
data class ButtonResult(val pressId: Long, val ok: Boolean, val reason: String?, val detail: String?) {
    companion object {
        fun parse(p: ByteArray): ButtonResult = Messages.json(p) {
            ButtonResult(it.getLong("pressId"), it.getBoolean("ok"), it.optText("reason"), it.optText("detail"))
        }
    }
}

/** 利用者が触らなくても画面が替わる知らせ(前面のアプリに合わせた切り替えと、DashAlert。受けた後の決まりは AutoLogic.kt)。 */
sealed interface AutoMove

/** ページの切り替え(0x54)。前面のアプリに合わせた物([back] が真なら、離れた時に戻す)と、[force] が真のボタン(ページへ移る)からの物。 */
data class ShowPage(val pageId: String, val force: Boolean = false, val back: Boolean = false) : AutoMove {
    companion object {
        /** force と back は無い・null・真偽でない値ならどれも偽(PC は null を書かない)。 */
        fun parse(p: ByteArray): ShowPage = Messages.json(p) { ShowPage(it.getString("pageId"), it.opt("force") == true, it.opt("back") == true) }
    }
}

/** ダッシュボードの [dashPageId] へ替わる([back] が真なら、離れた時に戻す)・覚えた画面へ戻す([restore])(0x5F)。両方あれば、戻してから替わる。 */
data class AutoScreen(val dashPageId: String? = null, val back: Boolean = false, val restore: Boolean = false) : AutoMove {
    companion object {
        /** どれも無くてよい。形の違う値は無い物とする。 */
        fun parse(p: ByteArray): AutoScreen = Messages.json(p) { AutoScreen(it.opt("dashPageId") as? String, it.opt("back") == true, it.opt("restore") == true) }
    }
}

/**
 * ボタンに出す値(0x55。ボタンの ID → 短い文字)。PC は変わった物だけ送る。毎秒届くので甘く読む:
 * 壊れていると見るのは values が無い・オブジェクトでない時だけ(ProtocolException)。文字でない値はその項目だけ飛ばす。
 * [states] はボタンの ID → 状態(真 = 点いている。変わった物だけ)、[levels] は音量のつまみの ID → 今の音量 0〜100(今は動かせない物は [NO_LEVEL]。変わった物だけ)。
 * どちらも、無い・オブジェクトでなければ空(古い PC)、形の違う値はその項目だけ飛ばす。
 */
data class ButtonLive(val values: Map<String, String>, val states: Map<String, Boolean> = emptyMap(), val levels: Map<String, Int> = emptyMap()) {
    companion object {
        fun parse(p: ByteArray): ButtonLive = Messages.json(p) { o ->
            ButtonLive(
                o.getJSONObject("values").only { it as? String },
                (o.opt("states") as? JSONObject)?.only { it as? Boolean }.orEmpty(),
                (o.opt("levels") as? JSONObject)?.only { (it as? Number)?.toInt() }.orEmpty(),
            )
        }

        /** 型の合う値だけを読む。 */
        private fun <T : Any> JSONObject.only(read: (Any?) -> T?): Map<String, T> {
            val out = LinkedHashMap<String, T>()
            for (id in keys()) read(opt(id))?.let { out[id] = it }
            return out
        }

        const val NO_LEVEL = -1
    }
}

/** タイマーのボタンが時間になった(0x5C)。止まるのは、そのボタンを押した時か、PC の 1 分後。 */
data class TimerDone(val buttonId: String) {
    companion object {
        fun parse(p: ByteArray): TimerDone = Messages.json(p) { TimerDone(it.getString("buttonId")) }
    }
}

/** 端末が送る音量のつまみ(0x5D、0〜100)。どのアプリの音かは PC の設定が決める。結果は返らず、断られた時だけ Reject が来る。 */
data class DialSet(val buttonId: String, val volume: Int) {
    fun toJson(): ByteArray = jsonOf("buttonId" to buttonId, "volume" to volume.coerceIn(0, 100))
}

/** 端末が送るキーのつまみ(0x5E)。[steps] は前の知らせから回した段の数(上が正)。どのキーかは PC の設定が決める。断られた時だけ Reject が来る。 */
data class DialTurn(val buttonId: String, val steps: Int) {
    fun toJson(): ByteArray = jsonOf("buttonId" to buttonId, "steps" to steps)
}

// ---- 再生中の曲(0x58〜0x5A) ----

/**
 * 再生中の曲(0x58)。[title] が空なら再生の情報が無い(帯を出さない)。[positionMs] は送った時点の位置(端末が playing の間進める)。
 * [artId] は先に届いた NowPlayingArt の番号(u32)、[canSeek] は位置を移せる曲か。変わった時だけ届くので甘く読む: 形の違う項目は無いもの、title・artist は空、playing は偽。
 */
data class NowPlaying(
    val title: String, val artist: String, val playing: Boolean,
    val positionMs: Long? = null, val durationMs: Long? = null, val artId: Long? = null, val canSeek: Boolean = false,
) {
    companion object {
        fun parse(p: ByteArray): NowPlaying = Messages.json(p) { o ->
            NowPlaying(
                o.opt("title") as? String ?: "", o.opt("artist") as? String ?: "", o.opt("playing") == true,
                (o.opt("positionMs") as? Number)?.toLong(), (o.opt("durationMs") as? Number)?.toLong(), (o.opt("artId") as? Number)?.toLong(),
                canSeek = o.opt("canSeek") == true,
            )
        }
    }
}

/** ジャケットの絵(0x59、バイナリ): `[artId u32 BE][JPEG]`。 */
object NowPlayingArt {
    const val HEADER = 4

    /** artId。絵の無い短すぎる物は null(読み飛ばす)。絵は [HEADER] バイト目から。 */
    fun parse(p: ByteArray): Long? = if (p.size <= HEADER) null else ByteBuffer.wrap(p).int.toLong() and 0xFFFF_FFFFL
}

/** 再生の操作(0x5A)。[command] は [PLAY_PAUSE]・[NEXT]・[PREV] と、[SEEK]([positionMs] へ移る)。 */
data class MediaCommand(val command: String, val positionMs: Long? = null) {
    fun toJson(): ByteArray = jsonOf("command" to command, "positionMs" to positionMs)

    companion object {
        const val PLAY_PAUSE = "playPause"
        const val NEXT = "next"
        const val PREV = "prev"
        const val SEEK = "seek"
    }
}

// ---- ボタンの絵(0x5B) ----

private val ART_MARK = Regex("^[0-9a-f]{16}$")

/** 絵の印(16 進 16 桁、小文字にそろえる)。形の違う物は null。 */
private fun artMark(v: Any?): String? = (v as? String)?.lowercase(Locale.ROOT)?.takeIf { ART_MARK.matches(it) }

/** ボタンの絵(バイナリ): `[印 8 バイト][PNG]`。 */
object ButtonArt {
    const val HEADER = 8

    /** 印(16 進の小文字 16 桁。PanelButton.art と同じ形)。絵の無い短すぎる物は null。絵は [HEADER] バイト目から。 */
    fun parse(p: ByteArray): String? = if (p.size <= HEADER) null else Hex.of(p.copyOfRange(0, HEADER)).lowercase(Locale.ROOT)
}

// ---- 端末で打った文(0x86〜0x89) ----

/** 端末で打った文(0x86)。[mode] は [TYPE](前面の入力欄に打つ)か [CLIPBOARD]。[enter] は type の時だけ、真の時だけ書く。 */
data class TextSend(val sendId: Long, val text: String, val mode: String, val enter: Boolean = false) {
    /** 項目の並びは PC の TextSendMsg と同じ(sendId → text → mode → enter)。 */
    fun toJson(): ByteArray = jsonOf("sendId" to sendId, "text" to text, "mode" to mode, "enter" to (true.takeIf { enter && mode == TYPE }))

    companion object {
        const val TYPE = "type"
        const val CLIPBOARD = "clipboard"
    }
}

data class TextResult(val sendId: Long, val ok: Boolean, val reason: String?) {
    companion object {
        fun parse(p: ByteArray): TextResult = Messages.json(p) { TextResult(it.getLong("sendId"), it.getBoolean("ok"), it.optText("reason")) }
    }
}

data class ClipboardGet(val requestId: Long) {
    fun toJson(): ByteArray = jsonOf("requestId" to requestId)
}

/** PC のクリップボードの文(0x89)。文が無い(絵など)時は ok で text が空。 */
data class ClipboardText(val requestId: Long, val ok: Boolean, val text: String?, val reason: String?) {
    companion object {
        fun parse(p: ByteArray): ClipboardText = Messages.json(p) {
            ClipboardText(it.getLong("requestId"), it.getBoolean("ok"), it.optText("text"), it.optText("reason"))
        }
    }
}

/** 端末にタブを開かせる(0x56)。[tab] は panel・mixer・dashboard・scan・pad(知らない名前も読み、移る所で捨てる)。 */
data class ShowTab(val tab: String) {
    companion object {
        fun parse(p: ByteArray): ShowTab = Messages.json(p) { ShowTab(it.getString("tab")) }
    }
}

/** 任意の文字の項目: 無い・null なら null。 */
private fun JSONObject.optText(key: String): String? = if (isNull(key)) null else getString(key)

/**
 * PC 側で今使える機能と、非常停止の状態。[typeText] は端末で打った文を PC に打てる、[typeEnter] はその文に Enter を付けられる、
 * [clipRead] は PC のクリップボードの文を見られる(どれも PC は真の時だけ書く)。
 */
data class Features(
    val panel: Boolean, val mixer: Boolean, val dashboard: Boolean,
    val scan: Boolean, val pad: Boolean, val panic: Boolean,
    val typeText: Boolean = false, val typeEnter: Boolean = false, val clipRead: Boolean = false,
) {
    companion object {
        /**
         * 6 つの真偽はどれも必須。無い・型が違う → ProtocolException(接続を閉じてつなぎ直す)。
         * typeText・typeEnter・clipRead は無くてよく、真の時だけ真(古い PC とつないでも口を出さない)。
         */
        fun parse(p: ByteArray): Features = Messages.json(p) {
            Features(
                it.getBoolean("panel"), it.getBoolean("mixer"), it.getBoolean("dashboard"),
                it.getBoolean("scan"), it.getBoolean("pad"), it.getBoolean("panic"),
                it.opt("typeText") == true, it.opt("typeEnter") == true, it.opt("clipRead") == true,
            )
        }
    }
}

/** PC が断った操作。[forType] は断ったメッセージの type の番号。 */
data class RejectMsg(val forType: Int, val reason: String) {
    companion object {
        fun parse(p: ByteArray): RejectMsg = Messages.json(p) { RejectMsg(it.getInt("forType"), it.getString("reason")) }
    }
}

/** タブ。並びはこの順で固定(画面設計書 §4.1)。 */
enum class Tab { PANEL, MIXER, DASHBOARD, SCAN, PAD }

object Tabs {
    /** 出すタブ。Features がまだ届いていなければ 1 つも出さない(偽の機能のタブを出さない。FR-2)。 */
    fun visible(f: Features?): List<Tab> = if (f == null) emptyList() else Tab.entries.filter {
        when (it) {
            Tab.PANEL -> f.panel
            Tab.MIXER -> f.mixer
            Tab.DASHBOARD -> f.dashboard
            Tab.SCAN -> f.scan
            Tab.PAD -> f.pad
        }
    }

    /** 選ぶタブ: [last](前回出していた物)が出せるならそれ、無ければダッシュボード、それも無ければパネル、の順に先頭から。 */
    fun pick(visible: List<Tab>, last: Tab?): Tab? =
        last?.takeIf { it in visible } ?: Tab.DASHBOARD.takeIf { it in visible } ?: visible.firstOrNull()

    /** ShowTab の名前(panel など、小文字)のタブ。知らない名前と、機能オフで出ていないタブは null(何もしない)。 */
    fun fromShowTab(name: String, f: Features?): Tab? =
        Tab.entries.firstOrNull { it.name.lowercase(Locale.ROOT) == name }?.takeIf { it in visible(f) }
}
