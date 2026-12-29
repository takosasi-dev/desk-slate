// 接続の流れ(Activity の外に 1 つだけ持つ。TabSpan の Connector から映像とタッチを除いて写した): ペアリング、Hello から
// Features を受けてタブを出すまで、Ping への Pong、Notice(panic)、5 秒の無通信で切って USB → 前回 → 手入力 → 探索の順でつなぎ直す
// (前に出ている間はあきらめない。画面に何を残すかは LinkFlow)。機能のメッセージの送受信(パネル・ミキサー・ダッシュボード・読み取りと写真・パッド、状態とボタンの絵・再生中の曲・端末で打った文)と、送る関所(つながり・機能・非常停止)、
// blocked_app の帯・振動も受け持つ。画面の状態は [ui]。
package io.github.takosasidev.deskslate

import android.content.Context
import android.graphics.BitmapFactory
import android.hardware.display.DisplayManager
import android.net.ConnectivityManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.os.VibrationEffect
import android.os.Vibrator
import android.util.DisplayMetrics
import android.view.Display
import androidx.annotation.StringRes
import androidx.compose.foundation.pager.PagerState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import io.github.takosasidev.deskslate.link.Attempt
import io.github.takosasidev.deskslate.link.Base64Codec
import io.github.takosasidev.deskslate.link.ConnectOrder
import io.github.takosasidev.deskslate.link.Discovery
import io.github.takosasidev.deskslate.link.FingerprintMismatchException
import io.github.takosasidev.deskslate.link.HelloMsg
import io.github.takosasidev.deskslate.link.Ipv4
import io.github.takosasidev.deskslate.link.LinkSocket
import io.github.takosasidev.deskslate.link.MessageType
import io.github.takosasidev.deskslate.link.Messages
import io.github.takosasidev.deskslate.link.PROTOCOL_VERSION
import io.github.takosasidev.deskslate.link.PairChallengeMsg
import io.github.takosasidev.deskslate.link.PairRequestMsg
import io.github.takosasidev.deskslate.link.PairStore
import io.github.takosasidev.deskslate.link.PairingCode
import io.github.takosasidev.deskslate.link.PcEntry
import io.github.takosasidev.deskslate.link.ReasonMsg
import io.github.takosasidev.deskslate.link.Route
import io.github.takosasidev.deskslate.link.ScreenInfo
import java.io.EOFException
import java.net.InetAddress
import java.net.ProtocolException
import java.net.SocketTimeoutException
import java.security.SecureRandom
import java.util.Locale
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

enum class Screen { HOME, PAIRING, TABS }

/** 文言はリソースの番号と引数で持ち、画面で文字にする。 */
class UiText(@StringRes val id: Int, vararg val args: Any)

data class UiState(
    val screen: Screen = Screen.HOME,
    /** 設定(A5)は画面の上に重ねる(ホームからもタブからも開き、接続を止めない)。 */
    val settingsOpen: Boolean = false,
    val pcs: List<PcEntry> = emptyList(),
    /** つないでいる途中(ホームのボタンを「やめる」にする)。 */
    val busy: Boolean = false,
    val message: UiText? = null,
    val pairCode: String? = null,
    /** 起動した時と表に戻った時に自動でつなぐ(A5。保存する)。 */
    val autoConnect: Boolean = true,
    /** A5「PC に起こされたら画面も点ける」(保存する。窓の設定は MainActivity)。 */
    val wakeScreen: Boolean = false,
    /** つながりの段階と、切れた時刻(uptime の ms。LOST の間だけ意味がある)。 */
    val link: Link = Link.OFF,
    val lostAt: Long = 0,
    /** 画面に出している物の持ち主の PC(切れて画面を残している間も)。 */
    val shownPc: PcEntry? = null,
    /** LAN でつながっている(偽なら USB)。 */
    val lan: Boolean = false,
    /** PC から受けた機能の一覧(届くまでタブを出さない)。 */
    val features: Features? = null,
    val tab: Tab? = null,
    /** 非常停止(Features.panic と Notice の kind "panic" の両方で変わる)。 */
    val panic: Boolean = false,
    /** PC から届いたパネル(セッションごとに null から)。 */
    val layout: PanelLayout? = null,
    /** 出しているページの ID(つなぎ直しても残し、新しい並びにあればそこへ戻る)。 */
    val pageId: String? = null,
    /** フォルダを開いている間の、来た道(Pages.trail)。ふつうのページでは空。 */
    val trail: List<String> = emptyList(),
    /** 指が画面のどこかに触れている(最初の指が触れてから、最後の指が離れるまで)か、打っている。触れるたびには変えず、待たせる物が届いた時に写す(arrived・hands)。 */
    val finger: Boolean = false,
    /** 触れている間・打っている間に届いた切り替えと知らせ。手が離れたら行う(AutoLogic.kt)。 */
    val later: List<AutoMove> = emptyList(),
    /** その切り替えで替わる前にいた所(離れたら戻す)。パネルのページと、ダッシュボードで別々に覚える。 */
    val pageFrom: PageFrom? = null,
    val tabFrom: TabFrom? = null,
    /** ボタンの ID → 重ねている結果(PressTracker の写し)。 */
    val overlays: Map<String, Overlay> = emptyMap(),
    /** 結果を待っているボタンの ID(PressTracker の写し。長引く時だけ途中の灯を出す)。 */
    val waiting: Set<String> = emptySet(),
    /** 押したままの(hold の)ボタンの ID。沈んだ見た目はこれで決める(断られた・止めた時に指が触れたままでも戻す)。 */
    val holding: String? = null,
    /** 音量のつまみをなぞっている(指が離れるまで)。 */
    val dialing: Boolean = false,
    /** ボタンの ID → ボタンに出す値(ButtonLive を足し込んだ物。セッションごとに空から)。 */
    val live: Map<String, String> = emptyMap(),
    /** 音量のつまみのボタンの ID → 今の音量(PC の値。今は動かせない物は負)と、手元で動かしている値。 */
    val levels: Map<String, Int> = emptyMap(),
    val dials: Map<String, Int> = emptyMap(),
    /** 時間になって鳴っているタイマー(古い順。触って止めるまで、どのタブでも上の帯に出す)。 */
    val ringing: List<Ring> = emptyList(),
    /** 「このアプリにはキーとマウスを送りません」の帯(blocked_app を受けてから 3 秒)。 */
    val blockedBanner: Boolean = false,
    /** A5「前面のアプリに合わせて画面を切り替える」(保存する)。 */
    val autoPage: Boolean = true,
    /** A5「ボタンを押したときに震える」(保存する)。 */
    val vibrate: Boolean = true,
    /** 見せるミキサー(PC の値に、手元で動かしている行の音量を重ねた物)。セッションごとに null から。 */
    val mixer: MixerState? = null,
    /** 読み取りの履歴(新しい順に 20 件。セッションをまたいで残す)。 */
    val scanHistory: List<ScanHistoryItem> = emptyList(),
    /** 最後に撮った写真の送信の状態。 */
    val photo: PhotoUiState? = null,
    /** PC から届いたダッシュボードの並びと値(セッションごとに null から)。 */
    val dashLayout: DashLayout? = null,
    val dashData: DashData? = null,
    /** 最後に値か並びを受けた時刻(uptime の ms。0 = まだ)。5 秒届かなければ薄くする。 */
    val dashAt: Long = 0,
    /** 流れる値の直近 3 分と 30 分(折れ線の元)と、最後に足した時刻(elapsedRealtime の ms)。別の PC とつながったら空から。 */
    val trends: Map<String, Trend> = emptyMap(),
    val trendAt: Long = 0,
    /** 出しているダッシュボードのページ(つなぎ直しても残す)。 */
    val dashPageId: String? = null,
    /** ダッシュボードのタブの見出しの印(FR-21。タブを開いたら消す)。 */
    val dashMark: Boolean = false,
    /** 「閉じる」を押した地震の帯の鍵(文が変われば、また出す)。 */
    val bannerDismissed: String? = null,
    /** A5「知らせでダッシュボードに切り替える」(保存する)。 */
    val autoDash: Boolean = true,
    /** 点いている(ButtonLive の states が真の)ボタンの ID。セッションごとに空から。 */
    val lit: Set<String> = emptySet(),
    /** 絵の印 → 絵(ButtonArt。ボタンとミキサーの行。セッションごとに空から)。 */
    val buttonArt: Map<String, ImageBitmap> = emptyMap(),
    /** 再生中の曲と、それを受けた時刻(uptime の ms。位置を進める元)。セッションごとに null から。 */
    val nowPlaying: NowPlaying? = null,
    val nowPlayingAt: Long = 0,
    /** 最後に届いたジャケットの絵(NowPlaying の artId が同じ時だけ出す)。 */
    val nowPlayingArt: ArtImage? = null,
    /** 設定「パネルの下に再生中の曲と全体の音量を出す」(保存する)。 */
    val nowPlayingBand: Boolean = true,
    /** 設定「ミキサーで音の高さを動かして見せる」(保存する)。 */
    val mixerMeters: Boolean = true,
    /** 設定「画面いっぱいに使う」(端末の上下の帯を隠す。保存する)。 */
    val fullScreen: Boolean = true,
    /** 設定「触らない間は画面を暗くする」までの分(0 はしない。保存する。窓の明るさは MainActivity)。 */
    val dimAfterMin: Int = 0,
    /** 設定「触らない間は時計を出す」までの分(0 は出さない。保存する。決まりは Standby)。 */
    val clockAfterMin: Int = 0,
    /** 最後に知らせ(DashAlert)が来た時刻(uptime の ms)。暗くしていた画面を戻す合図。 */
    val alertAt: Long = 0,
    /** 再生の操作を PC が断った理由(3 秒だけ帯に出す)。 */
    val mediaRefused: String? = null,
    /** 最後に送った文の状態(パッドの「文字」)。 */
    val textSend: TextSendState? = null,
    /** 求めた PC のクリップボードの文(セッションごとに null から。ログに出さない)。 */
    val clip: ClipState? = null,
    /** 返事を待っているミキサーの操作(プリセットの id か MixerPresets の印。新しい MixerState・断り・3 秒で消える)。 */
    val presetPending: String? = null,
    /** その操作を PC が断った理由(3 秒だけ出す)。 */
    val presetRefused: String? = null,
) {
    /** パネルのページを替える([id] が null なら、出す物が無い)。フォルダの来た道も合わせる。 */
    internal fun toPage(id: String?): UiState = copy(pageId = id, trail = Pages.trail(layout, pageId, id, trail))

    /** 手でページを移った(ボタンの「ページへ移る」も)。 */
    fun onPage(id: String?): UiState = toPage(id).let { if (id == pageId) it else it.handed(page = true) }

    /** 手でタブを選んだ。ダッシュボードの印は、開いたら消す。知らせで移っていたページへ戻ってきたなら、そこは手で選んだ所(前面のアプリから離れても奪わない)。 */
    fun onTab(to: Tab): UiState = if (to == tab) copy(dashMark = dashMark && to != Tab.DASHBOARD) else copy(
        tab = to, dashMark = dashMark && to != Tab.DASHBOARD,
        tabFrom = if (to == Tab.DASHBOARD && tabFrom?.now != tabFrom?.shown) tabFrom?.copy(now = "") else tabFrom,
    ).handed()

    /** 手でフォルダから戻る。待たせていた切り替えを先に済ませる(戻り道にある、離れたアプリのページは、その前にいた所に替わる)。 */
    fun onFolderBack(): UiState = handed(page = true).let { st -> st.layout?.let { Pages.back(it, st.trail) }?.let(st::onPage) } ?: this

    /** 手でダッシュボードのページを選んだ。知らせで離れた後でも、前面のアプリに合わせて出したページへ戻れば、離れた時に戻す覚えは続く。 */
    fun onDashPage(id: String): UiState =
        copy(dashPageId = id, tabFrom = if (tabFrom?.shown == id) tabFrom.copy(now = id) else tabFrom).let { if (id == dashPageId) it else it.handed(dash = true) }

    /** 押したままをやめた。待たせていた切り替えがあれば、ここで移る。 */
    fun released(): UiState = copy(holding = null).turnLater()

    /** つまみをなぞり始めた・離した。離したら、待たせていた切り替えへ移る(なぞっている間に替えると、つまみが画面から消えて、途中の音量で止まる)。 */
    fun dialTouch(on: Boolean): UiState = if (dialing && !on) copy(dialing = false).turnLater() else copy(dialing = on)

    /** DashAlert(FR-21)。知らせでの切り替えは前回のタブ(lastTab)として覚えない(利用者が選んだ物ではないため)。触れている間は印だけ付けて、離したら開く。 */
    fun onDashAlert(a: DashAlert): UiState {
        val o = DashAlerts.decide(dashLayout, a, autoDash && !touching, Tabs.visible(features), tab, dashPageId, dashMark)
        // 前面のアプリに合わせて出したダッシュボードの中で移っただけなら、離れた時に戻す覚えは続ける。手で動いた後に知らせで開いた画面は、奪わない(now を空に)
        val from = when {
            tabFrom == null || (o.tab == tab && o.pageId == dashPageId) -> tabFrom
            tab == Tab.DASHBOARD && tabFrom.now == dashPageId -> tabFrom.copy(now = o.pageId ?: tabFrom.now)
            else -> tabFrom.copy(now = "")
        }
        // 開くなら、端末の設定の画面も閉じる(下のタブだけが替わって、閉じるまで気づけない)
        return copy(
            tab = o.tab, dashPageId = o.pageId, dashMark = o.mark, tabFrom = from,
            settingsOpen = settingsOpen && (touching || !alertOpens), later = if (touching && alertOpens) later + a else later,
        )
    }

    /** つまみに見せる音量: 動かしている間は手元の値、ほかは PC の値(まだ届いていなければ、動かせない物と同じ)。 */
    fun dialLevel(buttonId: String): Int = dials[buttonId] ?: levels[buttonId] ?: ButtonLive.NO_LEVEL

    /** 今見えている所(タブと、そのタブのページ)。 */
    val place: Pair<Tab?, String?> get() = tab to when (tab) {
        Tab.PANEL -> pageId
        Tab.DASHBOARD -> dashPageId
        else -> null
    }

    /** 今つながっている PC(操作できる間だけ)。 */
    val connectedPc: PcEntry? get() = shownPc.takeIf { link == Link.ON }

    /** 端末からの操作を受け付けるか。 */
    val usable: Boolean get() = link == Link.ON && !panic
}

/** ジャケットの絵と、その番号(NowPlayingArt の artId)。 */
class ArtImage(val id: Long, val image: ImageBitmap)

class Connector private constructor(context: Context) {
    private val store = PairStore(context)
    private val prefs = context.getSharedPreferences("deskslate_app", Context.MODE_PRIVATE)
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val screenInfo = landscapeScreen(context)
    private val main = Handler(Looper.getMainLooper())
    private val vibrator: Vibrator? = context.getSystemService(Vibrator::class.java)
    /** 押下の番号と結果の待ち(メインスレッドだけで触る)。 */
    private val presses = PressTracker()
    private val tick = Runnable { onTick() }
    /** 押したままのボタンと送り直しの時刻(メインスレッドだけで触る)。 */
    private val holds = HoldTracker()
    private val holdTick = Runnable { onHoldTick() }
    private val hideBlocked = Runnable { ui = ui.copy(blockedBanner = false) }

    // ミキサー・パッド・読み取り(どれもメインスレッドだけで触る。写真の送りの流れだけは photoSending を読む)
    /** PC から届いた最後のミキサー(手元で送った値を先に書く)。 */
    private var mixerPc: MixerState? = null
    /** 音の高さ(毎秒 10 回ほど変わるので UiState に入れず、ミキサーが描く段でだけ読む)と、それを見ているか。 */
    val meters = MeterBoard()
    private var metersWanted = false
    /** フェーダーの間引き(key は行の key)。 */
    private val faders = FaderBoard()
    private val mixerTick = Runnable { onMixerTick() }
    /** パネルの音量のつまみの間引き(key はボタンの ID)。PC の値は 1 秒ごとに届くので、離してからもそれより長く手元の値を見せる。 */
    private val dials = FaderBoard(DIAL_GRACE_MS)
    private val dialTick = Runnable { onDialTick() }
    /** パネルのキーのつまみの間引き。 */
    private val turns = TurnSender()
    private val turnTick = Runnable { onTurnTick() }
    private val ringTick = Runnable { ui = ui.copy(ringing = Ringing.tick(ui.ringing, SystemClock.uptimeMillis())) }
    /** 押したままのパッドのボタン(1 = 左、2 = 右)。 */
    private val padHeld = HashSet<Int>()
    private val padKeepAlive = Runnable { onPadKeepAlive() }
    private var scanSeq = 0L
    private var photoSeq = 0L
    /** 送っている写真の photoId(0 = 無し)。変わったら送りの流れが止まる。 */
    @Volatile private var photoSending = 0L
    private val hideMediaRefused = Runnable { ui = ui.copy(mediaRefused = null) }
    /** プリセットの「切り替え中」と断りの文を消す(どちらも 3 秒。同時には出ない)。 */
    private val clearPresetNote = Runnable { ui = ui.copy(presetPending = null, presetRefused = null) }
    // 端末で打った文(メインスレッドだけで触る。中身はログに書かない)
    private var textSeq = 0L
    private var clipSeq = 0L
    /** 結果を待っている文(届いた時に入力欄がまだこの文なら空にする)。 */
    private var sentText: String? = null

    var ui by mutableStateOf(
        UiState(
            pcs = store.list(), autoConnect = prefs.getBoolean(KEY_AUTO_CONNECT, true), wakeScreen = prefs.getBoolean(KEY_WAKE_SCREEN, false),
            autoPage = prefs.getBoolean(KEY_AUTO_PAGE, true), vibrate = prefs.getBoolean(KEY_VIBRATE, true),
            autoDash = prefs.getBoolean(KEY_AUTO_DASH, true), nowPlayingBand = prefs.getBoolean(KEY_NOW_PLAYING, true),
            mixerMeters = prefs.getBoolean(KEY_METERS, true), fullScreen = prefs.getBoolean(KEY_FULL_SCREEN, true),
            dimAfterMin = prefs.getInt(KEY_DIM, 0), clockAfterMin = prefs.getInt(KEY_CLOCK, 0),
        ),
    )
        private set

    /** パッドの「文字」の入力欄(UiState の外に置き、打つたびにタブ全体を描き直さない。つなぎ直しても残す)。 */
    var draft by mutableStateOf("")
        private set

    /** 撮って確かめている写真(メモリの中だけ)。送り終わるか撮り直すまで持つ: 途中で切れても、撮り直さずに送り直せる。 */
    var shot by mutableStateOf<Shot?>(null)
        private set

    /** 増やすと、走っている接続・ペアリングの流れは画面を触らずに抜ける。 */
    @Volatile private var gen = 0
    /** つなぎ直しの待ち(流れごとに 1 つ)。release で待ちを切り上げる。 */
    @Volatile private var wake = Semaphore(0)
    @Volatile private var socket: LinkSocket? = null
    /** HelloAck(ok) を受けた後だけ真(切るときに Bye を送るか)。 */
    @Volatile private var authed = false

    // ---- 画面から呼ぶ(メインスレッド) ----

    /** 起動した時・表に戻った時・PC に起こされた時・「今すぐ試す」: 探している途中なら次の 1 巡をすぐ始め、そうでなければ(登録済みの PC があれば)つなぎ始める。 */
    fun onForeground() {
        val st = ui
        when {
            st.screen == Screen.PAIRING || st.link == Link.ON -> Unit
            st.busy -> wake.release()
            st.autoConnect && store.list().isNotEmpty() -> connect()
        }
    }

    /** 裏に回った: Bye(user) を送って閉じる。自動でつなぐ設定なら画面は残し、表に戻った時に続きから見せる。 */
    fun onBackground() {
        val st = ui
        if (st.screen == Screen.TABS && st.autoConnect) {
            stopCurrent(keep = true)
            ui = ui.copy(busy = false, message = null)
        } else if (st.screen != Screen.HOME || st.busy) {
            cancel()
        }
    }

    fun connect() {
        val my = stopCurrent(keep = true)
        val message = if (ui.link == Link.LOST) null else UiText(R.string.status_connecting)
        ui = ui.copy(busy = true, message = message, lostAt = SystemClock.uptimeMillis(), pcs = store.list())
        val w = Semaphore(0).also { wake = it }
        thread(name = "DeskSlateLink") { sessionLoop(my, w) }
    }

    /** 利用者が切った(つなぎ直さない)。ペアリングをやめるときも同じ。 */
    fun cancel() {
        stopCurrent()
        shot = null
        ui = ui.copy(busy = false, message = null, pairCode = null, pcs = store.list())
    }

    fun startPairing() {
        val my = stopCurrent()
        ui = ui.copy(screen = Screen.PAIRING, busy = true, pairCode = null, message = UiText(R.string.pair_searching))
        thread(name = "DeskSlatePair") { pairLoop(my) }
    }

    fun selectTab(tab: Tab) {
        prefs.edit().putString(KEY_LAST_TAB, tab.name).apply()
        ui = ui.onTab(tab)
        checkHold()
    }

    // ---- 設定の画面(A5) ----

    fun openSettings() {
        ui = ui.copy(settingsOpen = true, pcs = store.list())
    }

    fun closeSettings() {
        ui = ui.copy(settingsOpen = false, pcs = store.list())
    }

    fun setAutoConnect(on: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO_CONNECT, on).apply()
        ui = ui.copy(autoConnect = on)
    }

    fun setWakeScreen(on: Boolean) {
        prefs.edit().putBoolean(KEY_WAKE_SCREEN, on).apply()
        ui = ui.copy(wakeScreen = on)
    }

    fun setAutoPage(on: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO_PAGE, on).apply()
        ui = ui.onAutoSetting(on)
    }

    fun setVibrate(on: Boolean) {
        prefs.edit().putBoolean(KEY_VIBRATE, on).apply()
        ui = ui.copy(vibrate = on)
    }

    fun setAutoDash(on: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO_DASH, on).apply()
        ui = ui.copy(autoDash = on)
    }

    fun setNowPlayingBand(on: Boolean) {
        prefs.edit().putBoolean(KEY_NOW_PLAYING, on).apply()
        ui = ui.copy(nowPlayingBand = on)
    }

    fun setMixerMeters(on: Boolean) {
        prefs.edit().putBoolean(KEY_METERS, on).apply()
        ui = ui.copy(mixerMeters = on)
    }

    fun setFullScreen(on: Boolean) {
        prefs.edit().putBoolean(KEY_FULL_SCREEN, on).apply()
        ui = ui.copy(fullScreen = on)
    }

    fun setDimAfter(minutes: Int) {
        prefs.edit().putInt(KEY_DIM, minutes).apply()
        ui = ui.copy(dimAfterMin = minutes)
    }

    fun setClockAfter(minutes: Int) {
        prefs.edit().putInt(KEY_CLOCK, minutes).apply()
        ui = ui.copy(clockAfterMin = minutes)
    }

    // ---- 再生中の曲 ----

    /** 帯の「前」「再生と一時停止」「次」。関所はパネルのボタンと同じ機能「パネル」(帯はパネルのタブに出す)。結果は返らない(NowPlaying が変わる)。 */
    fun mediaCommand(command: String) {
        val s = gate { it.panel } ?: return
        if (ui.vibrate) buzz()
        AppLog.i("media $command")
        sendLater(s, DsType.MEDIA_COMMAND, MediaCommand(command).toJson())
    }

    /** 曲の位置を移す(曲の小窓)。PC が実物の位置を送り直すまで(2〜3 秒)、移した位置を先に出す。 */
    fun mediaSeek(positionMs: Long) {
        val s = gate { it.panel } ?: return
        val np = ui.nowPlaying?.takeIf { it.canSeek } ?: return
        val to = positionMs.coerceIn(0L, np.durationMs ?: Long.MAX_VALUE)
        if (ui.vibrate) buzz()
        AppLog.i("media seek")
        ui = ui.copy(nowPlaying = np.copy(positionMs = to), nowPlayingAt = SystemClock.uptimeMillis())
        sendLater(s, DsType.MEDIA_COMMAND, MediaCommand(MediaCommand.SEEK, to).toJson())
    }

    /** 再生の操作を PC が断った(Reject forType 0x5A): 帯に理由を 3 秒出す。blocked_app はボタンと同じく帯も出す。 */
    private fun onMediaRefused(reason: String) {
        main.removeCallbacks(hideMediaRefused)
        main.postDelayed(hideMediaRefused, BLOCKED_BANNER_MS)
        ui = ui.copy(mediaRefused = reason)
        if (reason == REASON_BLOCKED) showBlocked()
    }

    // ---- 端末で打った文(パッドの「文字」) ----

    fun editDraft(text: String) {
        draft = text
    }

    /**
     * 入力欄の文を送る([clipboard] が真なら PC のクリップボードへ、偽なら前面の入力欄に打つ)。送る前に PC の上限を確かめ(送れない物は送らない)、
     * 打つのは Features.typeText、Enter は typeEnter の時だけ。結果を待っている間は次を送らない。文と長さはログに書かない。
     */
    fun sendText(clipboard: Boolean, enter: Boolean) {
        val st = ui
        val f = st.features ?: return
        if (st.textSend?.state == ScanState.SENDING) return
        val mode = if (clipboard) TextSend.CLIPBOARD else TextSend.TYPE
        val text = draft
        if (TextRules.problem(text, mode, f.typeEnter) != null) return
        val s = gate { it.pad && (clipboard || it.typeText) } ?: return
        val id = ++textSeq
        sentText = text
        AppLog.i("text send #$id $mode")
        ui = st.copy(textSend = TextSendState(id, mode, ScanState.SENDING))
        sendLater(s, DsType.TEXT_SEND, TextSend(id, text, mode, enter && !clipboard && f.typeEnter).toJson()) { textFailed(id, ScanLog.SEND_FAILED) }
    }

    private fun textFailed(sendId: Long, reason: String) {
        val t = ui.textSend ?: return
        if (t.sendId != sendId || t.state != ScanState.SENDING) return
        sentText = null
        ui = ui.copy(textSend = t.copy(state = ScanState.FAILED, reason = reason))
    }

    /** 結果: ok なら、入力欄がまだ送った文のままなら空にする(送った後に打ち足した物は消さない)。 */
    private fun onTextResult(r: TextResult) {
        val t = ui.textSend ?: return
        if (t.sendId != r.sendId) return
        if (r.ok && draft == sentText) draft = ""
        sentText = null
        ui = ui.copy(textSend = t.copy(state = if (r.ok) ScanState.OK else ScanState.FAILED, reason = if (r.ok) null else r.reason))
        if (!r.ok && r.reason == REASON_BLOCKED) showBlocked()
    }

    /** 「PC のクリップボードを見る」(押した時だけ求める。Features.clipRead の時だけ)。 */
    fun requestClipboard() {
        if (ui.clip?.state == ScanState.SENDING) return
        val s = gate { it.pad && it.clipRead } ?: return
        val id = ++clipSeq
        AppLog.i("clipboard get #$id")
        ui = ui.copy(clip = ClipState(id, ScanState.SENDING))
        sendLater(s, DsType.CLIPBOARD_GET, ClipboardGet(id).toJson()) {
            ui.clip?.takeIf { it.requestId == id && it.state == ScanState.SENDING }?.let { ui = ui.copy(clip = it.copy(state = ScanState.FAILED, reason = ScanLog.SEND_FAILED)) }
        }
    }

    private fun onClipboardText(c: ClipboardText) {
        val cur = ui.clip ?: return
        if (cur.requestId != c.requestId) return
        ui = ui.copy(clip = ClipState.of(c))
    }

    /** 届いた PC のクリップボードの文を閉じる。 */
    fun closeClipboard() {
        ui = ui.copy(clip = null)
    }

    /** Reject(forType 0x86・0x88): 待っている物を断られた扱いにする(Reject は番号を持たないので、待っている物に当てる)。 */
    private fun onTextRejected(forType: Int, reason: String) {
        if (forType == DsType.TEXT_SEND) ui.textSend?.let { textFailed(it.sendId, reason) }
        if (forType == DsType.CLIPBOARD_GET) {
            ui.clip?.takeIf { it.state == ScanState.SENDING }?.let { ui = ui.copy(clip = it.copy(state = ScanState.FAILED, reason = reason)) }
        }
        if (reason == REASON_BLOCKED) showBlocked()
    }

    // ---- ダッシュボード(T3) ----

    fun openDashPage(id: String) {
        ui = ui.onDashPage(id)
    }

    /** 地震の帯の「閉じる」。 */
    fun dismissBanner(key: String) {
        ui = ui.copy(bannerDismissed = key)
    }

    // ---- パネル(T1) ----

    /**
     * ShowTab(ボタンの「タブを開く」): 出ているタブなら移る(出ていない・知らない名前なら何もしない)。ダッシュボードの印は selectTab と同じく消す。
     * 前回のタブ(lastTab)には覚えない(PC からの切り替えなので。DashAlert と同じ扱い。仮決め)。
     */
    private fun onShowTab(st: UiState, t: ShowTab): UiState {
        val tab = Tabs.fromShowTab(t.tab, st.features) ?: return st
        return st.onTab(tab)
    }

    /**
     * 前面のアプリに合わせた切り替え。戻す決まりとダッシュボードで画面が替わったら、暗くしていた画面も戻す(alertAt。替わった事が見えるように)。
     * 戻す時は明るくしない(夜中にゲームが落ちただけでも届く)。
     */
    internal fun onAutoMove(st: UiState, m: AutoMove): UiState {
        val moved = st.arrived(m, held, typing)
        val opens = (m is ShowPage && m.back) || (m is AutoScreen && m.dashPageId != null)
        return if (opens && moved.place != st.place) moved.noticed() else moved
    }

    /** 地震と監視の知らせ。暗くしていた画面も戻す(alertAt)。 */
    internal fun onAlert(st: UiState, a: DashAlert): UiState = st.arrived(a, held, typing).noticed()

    /** alertAt を進める物が、触れている間に来た(もう明るいので、急がない)。離すまで待つ: 進めると、触れている小窓が消えて、なぞっていた所が送られない。 */
    private var noticeLater = false

    private fun UiState.noticed(): UiState {
        noticeLater = held
        return if (held) this else copy(alertAt = SystemClock.uptimeMillis())
    }

    /** 小窓を開いた。待たせている知らせは開く前に来た物なので、この小窓を閉じさせない(別のページへ移る知らせなら [hands] で閉じる)。 */
    fun opened() {
        noticeLater = false
    }

    /** 今、指が画面に触れているか・打っているか(メインスレッドだけで触る)。 */
    private var fingerDown = false
    private var typing = false

    /** 指でめくっているページの列。離した後も、止まって行き先が決まるまでは、触れているのと同じに待つ(先に替えると、めくって選んだページを奪う)。 */
    private var turned: PagerState? = null
    private val held: Boolean get() = fingerDown || turned != null

    /** [row] を指でめくり始めた・止まって行き先が決まった。待たせていた切り替えがあれば、決まった時に移る。 */
    fun turning(row: PagerState, on: Boolean) {
        if (on) {
            turned = row
        } else if (turned === row) {
            turned = null
            hands()
        }
    }

    /** 最初の指が画面に触れた・最後の指が離れた。待たせていた切り替えがあれば、離れた時に移る。 */
    fun finger(on: Boolean) {
        if (on && turned?.isScrollInProgress == false) turned = null // 止まった知らせを取りこぼしていても、次に触れたら忘れる
        fingerDown = on
        hands()
    }

    /** 画面が裏に回った。離れた知らせも、ページが止まった知らせも、来ないことがある。 */
    fun left() {
        turned = null
        finger(false)
    }

    /** キーボードが出た・閉じた(別の窓なので、打つ指は [finger] に届かない)。待たせていた切り替えがあれば、閉じた時に移る。 */
    fun typing(on: Boolean) {
        typing = on
        hands()
    }

    /** ui が変わると出ている画面を組み直すので、待たせる物が無い間は ui に触れない。移ったら、上に重ねた小窓も閉じるように alertAt を進める。 */
    private fun hands() {
        val next = ui.hands(held, typing)
        if (next.place != ui.place || (noticeLater && !held)) ui = next.noticed() else if (next !== ui) ui = next
    }

    /** ページの札と、なぞってめくった時。 */
    fun openPage(id: String) {
        ui = ui.onPage(id)
        checkHold()
    }

    /** フォルダから、開いた時にいたページへ戻る。 */
    fun closeFolder() {
        ui = ui.onFolderBack()
        checkHold()
    }

    /** 音量のつまみを動かした(間引いて送る)。送る関所はボタンと同じ。真ん中のあるつまみは、真ん中に来た時に短く震える。 */
    fun dialMove(buttonId: String, volume: Int) {
        val s = dialGate(buttonId) ?: return
        val now = SystemClock.uptimeMillis()
        if (volume == MidDial.CENTER && ui.dialLevel(buttonId) != volume && ui.vibrate && ui.layout?.button(buttonId)?.mid == true) buzz(TURN_BUZZ_MS)
        dials.move(buttonId, volume, now)?.let { sendLater(s, DsType.DIAL_SET, DialSet(buttonId, it).toJson()) }
        refreshDials(now)
    }

    /** つまみから指を離した: 最後の値を必ず送る。 */
    fun dialRelease(buttonId: String) {
        val now = SystemClock.uptimeMillis()
        val v = dials.release(buttonId, now) ?: return
        dialGate(buttonId)?.let { sendLater(it, DsType.DIAL_SET, DialSet(buttonId, v).toJson()) }
        refreshDials(now)
    }

    private fun dialGate(buttonId: String): LinkSocket? = ui.let { st -> socket?.takeIf { panelOpen(st.link == Link.ON, st.features, st.panic, st.layout, buttonId) } }

    private fun onDialTick() {
        val now = SystemClock.uptimeMillis()
        for ((id, v) in dials.flush(now)) dialGate(id)?.let { sendLater(it, DsType.DIAL_SET, DialSet(id, v).toJson()) }
        refreshDials(now)
    }

    private fun refreshDials(now: Long) {
        ui = ui.copy(dials = dials.held(now)).dialTouch(dials.touched || turns.active != null)
        main.removeCallbacks(dialTick)
        dials.nextDue()?.let { main.postAtTime(dialTick, it) }
    }

    /** Reject(forType 0x5D): 動かせなかった(アプリが鳴っていない・非常停止など)。手元の値をやめて、PC の値に戻す。 */
    private fun onDialRefused() {
        dials.clear()
        refreshDials(SystemClock.uptimeMillis())
    }

    /** キーのつまみに触れてなぞり始めた。離すまで、ページは勝手に切り替えない(音量のつまみと同じ)。 */
    fun turnBegin(buttonId: String) {
        if (dialGate(buttonId) == null) return
        turns.begin(buttonId)
        refreshDials(SystemClock.uptimeMillis())
    }

    /** キーのつまみを [steps] 段回した(上が正。間引いて送る)。 */
    fun turnMove(buttonId: String, steps: Int) {
        sendTurn(buttonId, turns.move(buttonId, steps, SystemClock.uptimeMillis()))
    }

    /** キーのつまみから指を離した: 残りの段を送る。 */
    fun turnEnd(buttonId: String) {
        if (turns.active != buttonId) return
        val now = SystemClock.uptimeMillis()
        sendTurn(buttonId, turns.end(buttonId, now))
        refreshDials(now)
    }

    private fun onTurnTick() {
        turns.active?.let { sendTurn(it, turns.flush(SystemClock.uptimeMillis())) }
    }

    /** 送る関所はボタンと同じ。送るたびに、つまみの引っかかりとして短く震える。 */
    private fun sendTurn(buttonId: String, steps: Int?) {
        if (steps != null) dialGate(buttonId)?.let {
            if (ui.vibrate) buzz(TURN_BUZZ_MS)
            sendLater(it, DsType.DIAL_TURN, DialTurn(buttonId, steps).toJson())
        }
        main.removeCallbacks(turnTick)
        turns.flushAt()?.let { main.postAtTime(turnTick, it) }
    }

    /** Reject(forType 0x5E): 送れなかった。押した時と同じように、その鍵に理由を重ねる。 */
    private fun onTurnRefused(reason: String) {
        val id = turns.refuse() ?: return
        presses.refused(id, reason, SystemClock.uptimeMillis())
        ui = ui.copy(overlays = presses.overlays)
        schedule()
        if (reason == REASON_BLOCKED) showBlocked()
    }

    /** TimerDone: 上の帯に出して震える。暗くしていた画面も戻す(alertAt)。 */
    internal fun onTimerDone(t: TimerDone) {
        if (ui.layout?.button(t.buttonId) == null) return
        val now = SystemClock.uptimeMillis()
        ui = ui.copy(ringing = Ringing.start(ui.ringing, t.buttonId, now)).noticed()
        main.postAtTime(ringTick, now + Ringing.MAX_MS)
        if (ui.vibrate) buzz(RING_BUZZ_MS)
    }

    /** 帯に触れて止める: 初めの長さに戻す方(長押しと同じ)を送る。短い押下だと、PC の 1 分がちょうど過ぎていた時に、新しく始まってしまう。 */
    fun stopRinging(buttonId: String) {
        press(buttonId, long = true)
        ui = ui.copy(ringing = Ringing.stop(ui.ringing, buttonId))
    }

    /**
     * ボタンを押した(離した時に 1 回。[long] は長く押した時で、押している間に 1 回)。送る関所は [panelOpen](hold のボタンと同じ)に、そのボタンの結果待ちでないことを足した物。
     * 通れば震えて ButtonPress を送り、2 秒の待ちを始める。切れていて送れなければ、2 秒後に「応答なし」になる。
     */
    fun press(buttonId: String, long: Boolean = false) {
        val s = socket
        val st = ui
        if (s == null || !panelOpen(st.link == Link.ON, st.features, st.panic, st.layout, buttonId)) return
        if (presses.pending(buttonId)) {
            // 結果待ちの間の同じボタンは送らない(重なった押下への歯止め)。間隔は logcat の時刻で追える(ラベルや ID は書かない)
            AppLog.i("button press dropped (waiting for a result)")
            return
        }
        if (st.vibrate) buzz()
        val pressId = presses.press(buttonId, SystemClock.uptimeMillis())
        AppLog.i("button press #$pressId${if (long) " long" else ""}")
        ui = st.copy(overlays = presses.overlays, waiting = presses.waiting, ringing = Ringing.stop(st.ringing, buttonId))
        // 押すと真ん中へ戻るつまみ: 離した後の少しの間だけ見せている手元の値(寄せた所)を忘れて、PC の値を見せる
        if (st.layout?.button(buttonId)?.mid == true) {
            dials.forget(buttonId)
            refreshDials(SystemClock.uptimeMillis())
        }
        schedule()
        sendLater(s, DsType.BUTTON_PRESS, ButtonPress(buttonId, pressId, long).toJson())
    }

    /**
     * hold のボタンに指が触れた。関所は press と同じ(結果待ちの歯止めは見ない)。通れば震えて ButtonHold(down=true) を送り、
     * 2 秒の待ち(最初の down=true の分)と 400 ms ごとの送り直しを始める。別の hold のボタンを押している間は何もしない。
     */
    fun holdDown(buttonId: String) {
        val s = socket
        val st = ui
        if (s == null || !panelOpen(st.link == Link.ON, st.features, st.panic, st.layout, buttonId) || holds.held != null) return
        if (st.vibrate) buzz()
        val now = SystemClock.uptimeMillis()
        val pressId = presses.press(buttonId, now, hold = true)
        holds.down(buttonId, pressId, now)
        AppLog.i("button hold #$pressId down")
        sendLater(s, DsType.BUTTON_HOLD, ButtonHold(buttonId, pressId, true).toJson())
        ui = st.copy(overlays = presses.overlays, holding = buttonId)
        schedule()
        scheduleHold()
    }

    /** hold のボタンから指が離れた・外へ出た・取り消された(押していなければ何もしない)。 */
    fun holdUp(buttonId: String) {
        releaseHold(buttonId)
    }

    /**
     * 押すのをやめる(どの終わり方もここを通る): 送り直しを止め、送れるなら ButtonHold(down=false) を 1 回送り、沈んだ見た目を戻す。
     * 非常停止の間も離すは送る(関所は通さない。パッドの離すと同じ)。[buttonId] が null なら押している物を何でも。押していれば真。
     */
    private fun releaseHold(buttonId: String? = null): Boolean {
        val h = holds.up(buttonId) ?: return false
        main.removeCallbacks(holdTick)
        AppLog.i("button hold #${h.pressId} up")
        socket?.takeIf { authed }?.let { sendLater(it, DsType.BUTTON_HOLD, ButtonHold(h.buttonId, h.pressId, false).toJson()) }
        if (ui.holding != null) ui = ui.released()
        return true
    }

    /** 押したままを続けてよいか: 関所・パネルのタブ・今のページにある hold のボタン。 */
    private fun holdOpen(buttonId: String): Boolean {
        val st = ui
        val layout = st.layout ?: return false
        val page = layout.page(st.pageId) ?: layout.pages.firstOrNull()
        return socket != null && panelOpen(st.link == Link.ON, st.features, st.panic, layout, buttonId) && st.tab == Tab.PANEL &&
            page?.buttons?.any { it.id == buttonId && it.hold } == true
    }

    /** 状態が変わった(非常停止・機能・並び・タブ・ページ): 押したままを続けられなければ離す。 */
    private fun checkHold() {
        val h = holds.held ?: return
        if (!holdOpen(h.buttonId)) releaseHold()
    }

    /** 送り直しの時刻: 続けられるなら同じ pressId で down=true を送り、続けられなければ離す。 */
    private fun onHoldTick() {
        val h = holds.held ?: return
        val s = socket
        if (s == null || !holdOpen(h.buttonId)) {
            releaseHold()
            return
        }
        holds.resend(SystemClock.uptimeMillis())?.let { sendLater(s, DsType.BUTTON_HOLD, ButtonHold(it.buttonId, it.pressId, true).toJson()) }
        scheduleHold()
    }

    private fun scheduleHold() {
        main.removeCallbacks(holdTick)
        holds.nextDue()?.let { main.postAtTime(holdTick, it) }
    }

    /** 結果を受けた(メインスレッド)。blocked_app なら帯を 3 秒出す。押したままの押下が断られたら、送り直しを止めて見た目を戻す。 */
    private fun onResult(st: UiState, r: ButtonResult): UiState {
        presses.result(r, SystemClock.uptimeMillis())
        schedule()
        val blocked = !r.ok && r.reason == REASON_BLOCKED
        if (blocked) armBlocked()
        // 断られた押下はキーを押していないが、down=false も 1 回送る(どの終わり方でも 1 回にそろえる。PC は何も返さない)
        val refused = !r.ok && holds.held?.pressId == r.pressId && releaseHold()
        return (if (refused) st.released() else st).copy(overlays = presses.overlays, waiting = presses.waiting, blockedBanner = st.blockedBanner || blocked)
    }

    /** 入力を送らないアプリの帯を(出し直して)3 秒後に消す。ButtonResult・PadResult・ScanResult の blocked_app で呼ぶ。 */
    private fun armBlocked() {
        main.removeCallbacks(hideBlocked)
        main.postDelayed(hideBlocked, BLOCKED_BANNER_MS)
    }

    private fun showBlocked() {
        armBlocked()
        ui = ui.copy(blockedBanner = true)
    }

    // ---- 送る関所 ----

    /** つながっている(機能の一覧まで届いた)・その機能がオン・非常停止でないときだけ、今のソケットを返す(送らないときは null)。 */
    private fun gate(on: (Features) -> Boolean): LinkSocket? {
        val st = ui
        return if (st.usable && st.features?.let(on) == true) socket else null
    }

    /** 送りはメインスレッドの外で、受け付けた順に。送れない時は切れているので、接続の流れがつなぎ直す([onFail] はメインスレッドで呼ぶ)。 */
    private fun sendLater(s: LinkSocket, type: Int, payload: ByteArray, onFail: (() -> Unit)? = null) =
        s.post(type, payload, onFail?.let { f -> { main.post(f) } })

    // ---- ミキサー(T2) ----

    /** フェーダーを動かした(50 ms に 1 回までに間引いて送る)。 */
    fun mixerMove(key: String, volume: Int) {
        val s = gate { it.mixer } ?: return
        val now = SystemClock.uptimeMillis()
        faders.move(key, volume, now)?.let { sendLater(s, DsType.MIXER_SET, MixerSet(key, volume = it).toJson()) }
        refreshMixer(now)
    }

    /** フェーダーから指を離した: 最後の値を必ず送り、手元の値を先に書く。 */
    fun mixerRelease(key: String) {
        val now = SystemClock.uptimeMillis()
        val v = faders.release(key, now) ?: return
        mixerPc = mixerPc?.let { MixerView.withVolume(it, key, v) }
        gate { it.mixer }?.let { sendLater(it, DsType.MIXER_SET, MixerSet(key, volume = v).toJson()) }
        refreshMixer(now)
    }

    /** 消音を切り替える(見た目は先に変える)。 */
    fun mixerToggleMute(key: String) {
        val s = gate { it.mixer } ?: return
        val pc = mixerPc ?: return
        val muted = MixerView.muted(pc, key) ?: return
        mixerPc = MixerView.withMuted(pc, key, !muted)
        sendLater(s, DsType.MIXER_SET, MixerSet(key, muted = !muted).toJson())
        refreshMixer(SystemClock.uptimeMillis())
    }

    /** 保存したプリセットを選ぶ。 */
    fun mixerPreset(id: String) = askMixer(id, DsType.MIXER_PRESET, MixerPreset(id).toJson())

    /** 直前に当てたプリセットの前へ戻す(MixerState の canUndo の間だけ鍵を出す)。 */
    fun mixerUndo() = askMixer(MixerPresets.UNDO, DsType.MIXER_UNDO, MixerPresetOps.undoJson())

    /** 今の音量に名前を付けて PC に保存する(MixerState の canSave の間だけ鍵を出す)。 */
    fun mixerSave(name: String) {
        askMixer(MixerPresets.SAVE, DsType.MIXER_PRESET_SAVE, MixerPresetOps.saveJson(MixerPresets.cleanName(name) ?: return))
    }

    /** 音の出力先を切り替える([id] は MixerState の outputs の物)。 */
    fun mixerOutput(id: String) = askMixer(MixerPresets.OUTPUT, DsType.MIXER_OUTPUT, MixerOutput(id).toJson())

    /** 音の並びを変える操作(関所はフェーダーと同じ)。結果は返らない: 新しい MixerState か Reject。どちらか 3 秒まで [mark] を出し、次を送らない。 */
    private fun askMixer(mark: String, type: Int, payload: ByteArray) {
        val s = gate { it.mixer } ?: return
        if (ui.presetPending != null) return
        if (ui.vibrate) buzz()
        AppLog.i(String.format(Locale.US, "mixer request 0x%02X", type))
        main.removeCallbacks(clearPresetNote)
        main.postDelayed(clearPresetNote, PRESET_NOTE_MS)
        ui = ui.copy(presetPending = mark, presetRefused = null)
        sendLater(s, type, payload) { clearPresetNote.run() }
    }

    /** 音の高さを見ている・やめた(ミキサーのタブが前に出ている間だけ真)。つなぎ直した時は、機能の一覧が届いてから伝え直す。 */
    fun watchMeters(on: Boolean) {
        metersWanted = on
        if (!on) meters.clear()
        tellWatch()
    }

    private fun tellWatch() {
        if (metersWanted && ui.features?.mixer != true) return
        socket?.takeIf { authed }?.let { sendLater(it, DsType.MIXER_WATCH, MixerWatch(metersWanted).toJson()) }
    }

    /** Reject(forType 0x62・0x63・0x64・0x66): 「切り替え中」をやめ、理由を 3 秒出す。 */
    private fun onPresetRefused(reason: String) {
        main.removeCallbacks(clearPresetNote)
        main.postDelayed(clearPresetNote, PRESET_NOTE_MS)
        ui = ui.copy(presetPending = null, presetRefused = reason)
    }

    private fun onMixerState(m: MixerState) {
        if (ui.presetPending != null && MixerPresets.applied(mixerPc, m)) {
            main.removeCallbacks(clearPresetNote)
            ui = ui.copy(presetPending = null)
        }
        mixerPc = m
        refreshMixer(SystemClock.uptimeMillis())
    }

    private fun onMixerTick() {
        val now = SystemClock.uptimeMillis()
        val s = gate { it.mixer }
        for ((key, v) in faders.flush(now)) s?.let { sendLater(it, DsType.MIXER_SET, MixerSet(key, volume = v).toJson()) }
        refreshMixer(now)
    }

    /** 見せるミキサーを作り直し、次の間引きの送りか手元の値の終わりに tick を置く。 */
    private fun refreshMixer(now: Long) {
        val held = faders.held(now)
        val shown = ui.mixer?.rows.orEmpty()
        ui = ui.copy(mixer = mixerPc?.let { MixerView.merge(if (faders.touched) it.copy(rows = MixerView.keepOrder(shown, it.rows)) else it, held) })
        main.removeCallbacks(mixerTick)
        faders.nextDue()?.let { main.postAtTime(mixerTick, it) }
    }

    // ---- パッド(T5) ----

    /** なぞる面から(移動・スクロール・クリック)。 */
    fun padOut(o: PadOut) {
        val s = gate { it.pad } ?: return
        val payload = when (o) {
            is PadOut.Move -> PadInput.move(o.dx, o.dy)
            is PadOut.Scroll -> PadInput.scroll(o.dx, o.dy)
            is PadOut.Click -> PadInput.click(o.button)
        }
        sendLater(s, DsType.PAD_INPUT, payload)
    }

    /**
     * 「左」「右」を押した・離した。押している間は [PAD_KEEP_ALIVE_MS] ごとに移動 (0, 0) を送る(PC は 1 秒 PadInput が来ないと離すため。
     * 押すの再送だと二重に押される恐れがある)。離すは、押すを送った物なら関所を通さずに送る。
     */
    fun padButton(which: Int, down: Boolean) {
        if (down) {
            val s = gate { it.pad } ?: return
            if (!padHeld.add(which)) return
            sendLater(s, DsType.PAD_INPUT, PadInput.button(which, true))
            main.removeCallbacks(padKeepAlive)
            main.postDelayed(padKeepAlive, PAD_KEEP_ALIVE_MS)
        } else {
            if (!padHeld.remove(which)) return
            socket?.takeIf { authed }?.let { sendLater(it, DsType.PAD_INPUT, PadInput.button(which, false)) }
            if (padHeld.isEmpty()) main.removeCallbacks(padKeepAlive)
        }
    }

    /** 押したままの物を全部離す(タブを離れた時など)。 */
    fun releasePadButtons() {
        padHeld.toList().forEach { padButton(it, false) }
    }

    private fun onPadKeepAlive() {
        val s = gate { it.pad } ?: return
        if (padHeld.isEmpty()) return
        sendLater(s, DsType.PAD_INPUT, PadInput.move(0, 0))
        main.postDelayed(padKeepAlive, PAD_KEEP_ALIVE_MS)
    }

    /** テンキー(押すと短く震える)。 */
    fun padKey(name: String) {
        val s = gate { it.pad } ?: return
        if (ui.vibrate) buzz()
        sendLater(s, DsType.PAD_INPUT, PadInput.key(name))
    }

    private fun onPadResult(r: PadResult) {
        if (!r.ok && r.reason == REASON_BLOCKED) showBlocked()
    }

    // ---- 読み取り(T4) ----

    /** 読めた: 履歴に足し、送れるなら送る。つながっていない・送れない時は未送信のまま(つなぎ直しても送らない。§10)。 */
    fun scanned(format: String, text: String) {
        val id = ++scanSeq
        val s = gate { it.scan }
        ui = ui.copy(scanHistory = ScanLog.add(ui.scanHistory, ScanHistoryItem(id, format, text, if (s == null) ScanState.UNSENT else ScanState.SENDING)))
        if (s == null) return
        sendLater(s, DsType.SCAN_TEXT, ScanText(id, format, text).toJson()) { ui = ui.copy(scanHistory = ScanLog.failed(ui.scanHistory, id)) }
    }

    private fun onScanResult(r: ScanResult) {
        ui = ui.copy(scanHistory = ScanLog.result(ui.scanHistory, r))
        if (!r.ok && r.reason == REASON_BLOCKED) showBlocked()
    }

    /** 撮った写真を確かめに置く。null は「撮り直す」。送っている間は替えない。 */
    fun keepShot(s: Shot?) {
        if (ui.photo?.state == ScanState.SENDING) return
        shot = s
        ui = ui.copy(photo = null)
    }

    /** 確かめている写真を送る(1 枚ずつ)。PC が保存した時にだけ手放す。送りは別のスレッドで、パッドやフェーダーの送りを待たせない。 */
    fun sendShot() {
        val jpeg = shot?.jpeg ?: return
        if (ui.photo?.state == ScanState.SENDING) return
        val id = PhotoChunks.nextId(photoSeq).also { photoSeq = it }
        val s = gate { it.scan }
        if (s == null) {
            ui = ui.copy(photo = PhotoUiState(id, ScanState.UNSENT))
            return
        }
        if (jpeg.size > PhotoChunks.MAX_BYTES) {
            ui = ui.copy(photo = PhotoUiState(id, ScanState.FAILED, reason = "too_large"))
            return
        }
        ui = ui.copy(photo = PhotoUiState(id, ScanState.SENDING))
        photoSending = id
        thread(name = "DeskSlatePhoto") { sendPhoto(s, id, jpeg) }
    }

    /** PhotoBegin → 256 KiB ごとの PhotoChunk → PhotoEnd。かたまりごとに、止められていないか・接続が変わっていないかを見る。 */
    private fun sendPhoto(s: LinkSocket, id: Long, jpeg: ByteArray) {
        fun stopped() = photoSending != id || socket !== s
        try {
            s.send(DsType.PHOTO_BEGIN, PhotoBegin(id, jpeg.size.toLong(), PhotoChunks.sha256Hex(jpeg)).toJson())
            for (off in PhotoChunks.offsets(jpeg.size)) {
                if (stopped()) return
                s.send(DsType.PHOTO_CHUNK, PhotoChunks.frame(id, jpeg, off))
                val p = minOf(off + PhotoChunks.CHUNK, jpeg.size).toFloat() / jpeg.size
                main.post { ui.photo?.takeIf { it.photoId == id && it.state == ScanState.SENDING }?.let { ui = ui.copy(photo = it.copy(progress = p)) } }
            }
            if (stopped()) return
            s.send(DsType.PHOTO_END, PhotoEnd(id).toJson())
            AppLog.i("photo sent bytes=${jpeg.size}")
        } catch (e: Exception) {
            AppLog.i("photo send failed: ${e.javaClass.simpleName}")
            main.post {
                if (photoSending == id) photoSending = 0
                ui.photo?.takeIf { it.photoId == id && it.state == ScanState.SENDING }?.let { ui = ui.copy(photo = it.copy(state = ScanState.FAILED, reason = ScanLog.SEND_FAILED)) }
            }
        }
    }

    private fun onPhotoResult(r: PhotoResult) {
        val p = ui.photo ?: return
        if (p.photoId != r.photoId) return
        if (photoSending == r.photoId) photoSending = 0 // 断られたら残りを送らない
        if (r.ok) shot = null
        ui = ui.copy(
            photo = p.copy(
                state = if (r.ok) ScanState.OK else ScanState.FAILED, reason = if (r.ok) null else r.reason,
                fileName = r.fileName, progress = if (r.ok) 1f else p.progress,
            ),
        )
    }

    private fun onTick() {
        if (presses.tick(SystemClock.uptimeMillis())) ui = ui.copy(overlays = presses.overlays, waiting = presses.waiting)
        schedule()
    }

    /** 次の「応答なし」か重ねの消える時刻に tick を呼ぶ。 */
    private fun schedule() {
        main.removeCallbacks(tick)
        presses.nextDue()?.let { main.postAtTime(tick, it) }
    }

    /** セッションの切れ目(メインスレッド): 結果の待ち・押したまま・間引き・帯の時計を止め、画面の状態を [next](LinkFlow が作った物)に替える。 */
    private fun settle(next: UiState) {
        presses.clear()
        main.removeCallbacks(tick)
        // 押したままは忘れる(離すを送れるのは stopCurrent だけ。切れた時は PC がすぐ離す)
        holds.up()?.let { AppLog.i("button hold #${it.pressId} up") }
        main.removeCallbacks(holdTick)
        main.removeCallbacks(hideBlocked)
        faders.clear()
        main.removeCallbacks(mixerTick)
        dials.clear()
        main.removeCallbacks(dialTick)
        turns.clear()
        main.removeCallbacks(turnTick)
        padHeld.clear()
        main.removeCallbacks(padKeepAlive)
        photoSending = 0
        main.removeCallbacks(hideMediaRefused)
        main.removeCallbacks(clearPresetNote)
        sentText = null
        meters.clear()
        if (next.mixer == null) mixerPc = null
        ui = next
    }

    /**
     * 小さな絵(ボタンの PNG・ジャケットの JPEG)を [off] バイト目から読む。64 KiB・一辺 256 を超える物と読めない物は null(使わない)。
     * 受けの流れのスレッドで呼ぶ(小さいので待たせない)。
     */
    private fun decodeSmall(p: ByteArray, off: Int): ImageBitmap? {
        val len = p.size - off
        if (len <= 0 || len > ArtMemo.MAX_BYTES) return null
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(p, off, len, bounds)
        if (!ArtMemo.usable(len, bounds.outWidth, bounds.outHeight)) return null
        return BitmapFactory.decodeByteArray(p, off, len)?.asImageBitmap()
    }

    private fun buzz(ms: Long = BUZZ_MS) {
        val v = vibrator ?: return
        if (!v.hasVibrator()) return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            v.vibrate(VibrationEffect.createOneShot(ms, VibrationEffect.DEFAULT_AMPLITUDE))
        } else {
            @Suppress("DEPRECATION")
            v.vibrate(ms)
        }
    }

    /** 手で入れたアドレス。空なら消す。IPv4 の形でなければ偽を返し、保存しない。 */
    fun setManualHost(pcInstanceId: String, text: String): Boolean {
        val host = if (text.isBlank()) null else Ipv4.normalize(text) ?: return false
        store.update(pcInstanceId) { it.copy(manualHost = host) }
        ui = ui.copy(pcs = store.list())
        return true
    }

    /** 端末側の行(指紋とトークン)を消す。今つながっている・つなぐ途中なら先に切る(古い一覧と token でつながらないように)。 */
    fun unpair(pcInstanceId: String) {
        if (ui.busy || ui.shownPc?.pcInstanceId == pcInstanceId) cancel()
        store.remove(pcInstanceId)
        AppLog.i("unpaired a PC")
        ui = ui.copy(pcs = store.list())
    }

    // ---- 接続 ----

    /** 前に出ている間はつなぎ直し続ける(止めるのは、断られた時・PC を消した時・利用者が切った時だけ)。[wake] で待ちを切り上げる。 */
    private fun sessionLoop(my: Int, wake: Semaphore) {
        var since = SystemClock.elapsedRealtime()
        while (alive(my)) {
            val pcs = store.list()
            if (pcs.isEmpty()) {
                toHome(my, null)
                return
            }
            val result = runRound(my, pcs, quiet = SystemClock.elapsedRealtime() - since >= LinkFlow.SLOW_AFTER_MS)
            if (result.stop) {
                toHome(my, result.message)
                return
            }
            if (result.authed) since = SystemClock.elapsedRealtime()
            val waited = SystemClock.elapsedRealtime() - since
            val late = waited >= LinkFlow.SLOW_AFTER_MS
            // 一時的な断りはその理由を出す。画面を残している間は、待っている長さを覆いが数えるので文は要らない
            update(my) { st ->
                st.copy(message = result.message ?: if (st.link == Link.LOST) null else if (late) UiText(R.string.status_not_found) else st.message)
            }
            if (wake.tryAcquire(LinkFlow.retryDelay(waited), TimeUnit.MILLISECONDS)) wake.drainPermits()
        }
    }

    private class Outcome(val stop: Boolean, val message: UiText?, val authed: Boolean)

    /** つなぎ方の順に 1 巡試す。どれかでつながったら、そのセッションの終わりまで戻らない。[quiet] の間は、試している道の名前を出さない。 */
    private fun runRound(my: Int, pcs: List<PcEntry>, quiet: Boolean): Outcome {
        var mismatch = false
        for (a in ConnectOrder.plan(pcs, lanAvailable())) {
            if (!alive(my)) break
            if (!quiet) update(my) { if (it.link == Link.OFF) it.copy(message = UiText(routeText(a.route))) else it }
            val opened = try {
                open(my, a, pcs)
            } catch (e: FingerprintMismatchException) {
                // 鍵が変わったか、別の PC の口・古いアドレス・認証の無い UDP の返事の先に当たった。文だけ出して、ほかの道とつなぎ直しは続ける
                AppLog.w("server certificate does not match the paired PC (${a.route})")
                mismatch = true
                null
            } ?: continue
            return runSession(my, opened, pcs)
        }
        return Outcome(false, if (mismatch) UiText(R.string.reason_key_changed) else null, false)
    }

    /** [lanHost] は LAN でつないだ時の相手の IPv4(USB は null)。 */
    private class Opened(val sock: LinkSocket, val lanHost: String?, val port: Int)

    private fun open(my: Int, a: Attempt, pcs: List<PcEntry>): Opened? = try {
        when (a.route) {
            Route.USB -> Opened(LinkSocket.connect(a.port, pcs.map { it.fingerprint }.toSet(), SILENCE_MS), null, a.port)
            Route.LAST, Route.MANUAL -> {
                val keys = pcs.filter { it.pcInstanceId in a.owners }.map { it.fingerprint }.toSet()
                val host = InetAddress.getByAddress(Ipv4.parse(a.host!!))
                Opened(LinkSocket.connect(a.port, keys, SILENCE_MS, host), a.host, a.port)
            }
            Route.DISCOVER -> Discovery.search(a.port, store.deviceId, pcs.map { it.pcInstanceId }.toSet()) { alive(my) }?.let { f ->
                val pc = pcs.first { it.pcInstanceId == f.pcInstanceId }
                AppLog.i("found PC at ${f.host.hostAddress}:${f.tcpPort}")
                Opened(LinkSocket.connect(f.tcpPort, setOf(pc.fingerprint), SILENCE_MS, f.host), f.host.hostAddress, f.tcpPort)
            }
        }
    } catch (e: FingerprintMismatchException) {
        throw e
    } catch (e: Exception) {
        AppLog.i("connect failed (${a.route}): ${e.javaClass.simpleName}")
        null
    }

    private fun runSession(my: Int, opened: Opened, pcs: List<PcEntry>): Outcome {
        val sock = opened.sock
        if (!alive(my)) {
            sock.close()
            return Outcome(false, null, false)
        }
        socket = sock
        val pc = pcs.first { it.fingerprint == sock.fingerprint }
        var ok = false
        try {
            sock.send(MessageType.HELLO, Messages.toJson(hello(pc.token)))
            while (true) {
                val frame = sock.read() ?: return Outcome(false, null, ok)
                when (frame.type) {
                    MessageType.HELLO_ACK -> {
                        val ack = Messages.parseHelloAck(frame.payload)
                        if (!ack.ok) return refused(ack.reason, ack.appVersion, pc, ok)
                        ok = true
                        authed = true
                        val known = pc.after(ack, opened.lanHost, opened.port)
                        if (known != pc) store.update(pc.pcInstanceId) { it.after(ack, opened.lanHost, opened.port) }
                        AppLog.i("session started (${if (opened.lanHost == null) "USB" else "LAN ${opened.lanHost}"})")
                        onMain(my) { settle(LinkFlow.joined(ui, known).copy(lan = opened.lanHost != null)) }
                    }
                    // 機能のメッセージは認証の後だけ読む(前に来たら読み飛ばす)
                    DsType.FEATURES -> if (ok) {
                        val f = Features.parse(frame.payload)
                        AppLog.i("features $f")
                        val last = lastTab()
                        update(my) { LinkFlow.ready(it, f, last) }
                        onMain(my) {
                            checkHold()
                            if (metersWanted) tellWatch()
                        }
                    }
                    DsType.PANEL_LAYOUT -> if (ok) {
                        val l = PanelLayout.parse(frame.payload)
                        AppLog.i("panel layout pages=${l.pages.size} buttons=${l.pages.sumOf { it.buttons.size }}")
                        update(my) { it.copy(layout = l, ringing = Ringing.afterLayout(it.ringing, l)).toPage(Pages.afterLayout(l, it.pageId, it.trail)) }
                        onMain(my) { checkHold() }
                    }
                    DsType.BUTTON_RESULT -> if (ok) {
                        val r = ButtonResult.parse(frame.payload)
                        AppLog.i("button result ${if (r.ok) "ok" else r.reason}")
                        update(my) { onResult(it, r) }
                    }
                    DsType.SHOW_PAGE -> if (ok) {
                        val s = ShowPage.parse(frame.payload)
                        update(my) { onAutoMove(it, s) }
                        onMain(my) { checkHold() }
                    }
                    DsType.AUTO_SCREEN -> if (ok) {
                        val a = AutoScreen.parse(frame.payload)
                        AppLog.i("auto screen${if (a.restore) " restore" else ""}${if (a.dashPageId != null) " dashboard" else ""}")
                        update(my) { onAutoMove(it, a) }
                        onMain(my) { checkHold() }
                    }
                    // 毎秒届くのでログに書かない
                    DsType.BUTTON_LIVE -> if (ok) {
                        val l = ButtonLive.parse(frame.payload)
                        update(my) {
                            it.copy(
                                live = Live.merge(it.live, l.values), lit = LiveStates.merge(it.lit, l.states), levels = it.levels + l.levels,
                                ringing = Ringing.afterLive(it.ringing, it.live, l.values),
                            )
                        }
                    }
                    DsType.TIMER_DONE -> if (ok) {
                        val t = TimerDone.parse(frame.payload)
                        AppLog.i("timer done")
                        onMain(my) { onTimerDone(t) }
                    }
                    // 曲の題・歌手と絵はログに書かない(§0)
                    DsType.NOW_PLAYING -> if (ok) {
                        val np = NowPlaying.parse(frame.payload)
                        val now = SystemClock.uptimeMillis()
                        update(my) { it.copy(nowPlaying = np, nowPlayingAt = now) }
                    }
                    DsType.NOW_PLAYING_ART -> if (ok) {
                        val id = NowPlayingArt.parse(frame.payload)
                        if (id != null) {
                            val img = decodeSmall(frame.payload, NowPlayingArt.HEADER)
                            update(my) { it.copy(nowPlayingArt = img?.let { b -> ArtImage(id, b) }) }
                        }
                    }
                    DsType.BUTTON_ART -> if (ok) {
                        val mark = ButtonArt.parse(frame.payload)
                        val img = mark?.let { decodeSmall(frame.payload, ButtonArt.HEADER) }
                        if (mark != null && img != null) {
                            update(my) { it.copy(buttonArt = ArtMemo.put(it.buttonArt, mark, img)) }
                        } else {
                            AppLog.i("button art dropped (${frame.payload.size} bytes)")
                        }
                    }
                    // 打った文とクリップボードの文はログに書かない。結果の種類だけ
                    DsType.TEXT_RESULT -> if (ok) {
                        val r = TextResult.parse(frame.payload)
                        AppLog.i("text result #${r.sendId} ${if (r.ok) "ok" else r.reason}")
                        onMain(my) { onTextResult(r) }
                    }
                    DsType.CLIPBOARD_TEXT -> if (ok) {
                        val c = ClipboardText.parse(frame.payload)
                        AppLog.i("clipboard text #${c.requestId} ${if (c.ok) "ok" else c.reason}")
                        onMain(my) { onClipboardText(c) }
                    }
                    DsType.SHOW_TAB -> if (ok) {
                        val t = ShowTab.parse(frame.payload)
                        AppLog.i("show tab ${t.tab}")
                        update(my) { onShowTab(it, t) }
                        onMain(my) { checkHold() }
                    }
                    DsType.REJECT -> if (ok) {
                        val r = RejectMsg.parse(frame.payload)
                        AppLog.i(String.format(Locale.US, "rejected type 0x%02X: %s", r.forType, r.reason))
                        when (r.forType) {
                            DsType.MEDIA_COMMAND -> onMain(my) { onMediaRefused(r.reason) }
                            DsType.DIAL_SET -> onMain(my) { onDialRefused() }
                            DsType.DIAL_TURN -> onMain(my) { onTurnRefused(r.reason) }
                            DsType.MIXER_PRESET, DsType.MIXER_UNDO, DsType.MIXER_PRESET_SAVE, DsType.MIXER_OUTPUT ->
                                onMain(my) { onPresetRefused(MixerPresets.refusalOf(r.forType, r.reason)) }
                            DsType.TEXT_SEND, DsType.CLIPBOARD_GET -> onMain(my) { onTextRejected(r.forType, r.reason) }
                        }
                    }
                    DsType.MIXER_STATE -> if (ok) {
                        val m = MixerState.parse(frame.payload)
                        onMain(my) { onMixerState(m) }
                    }
                    // 見ている間は毎秒 10 回ほど届くのでログに書かない
                    DsType.MIXER_LEVELS -> if (ok) {
                        val l = MixerLevels.parse(frame.payload)
                        if (l != null) onMain(my) { mixerPc?.let { meters.push(l, it) } }
                    }
                    DsType.DASH_LAYOUT -> if (ok) {
                        val l = DashLayout.parse(frame.payload)
                        AppLog.i("dash layout pages=${l.pages.size} tiles=${l.pages.sumOf { it.tiles.size }}")
                        val now = SystemClock.uptimeMillis()
                        update(my) { it.copy(dashLayout = l, dashPageId = DashPages.afterLayout(l, it.dashPageId), dashAt = if (it.dashAt == 0L) now else it.dashAt) }
                    }
                    // 毎秒届くのでログに書かない
                    DsType.DASH_DATA -> if (ok) {
                        val d = DashData.parse(frame.payload)
                        val up = SystemClock.uptimeMillis()
                        val real = SystemClock.elapsedRealtime()
                        update(my) { Trends.arrived(it, d, up, real) }
                    }
                    DsType.DASH_ALERT -> if (ok) {
                        val a = DashAlert.parse(frame.payload)
                        AppLog.i("dash alert ${a.kind}")
                        update(my) { onAlert(it, a) }
                    }
                    // 読んだ文字と写真の中身はログに書かない(INV-11)。結果の種類だけ
                    DsType.SCAN_RESULT -> if (ok) {
                        val r = ScanResult.parse(frame.payload)
                        AppLog.i("scan result ${if (r.ok) "ok" else r.reason}")
                        onMain(my) { onScanResult(r) }
                    }
                    DsType.PHOTO_RESULT -> if (ok) {
                        val r = PhotoResult.parse(frame.payload)
                        AppLog.i("photo result ${if (r.ok) "ok" else r.reason}")
                        onMain(my) { onPhotoResult(r) }
                    }
                    DsType.PAD_RESULT -> if (ok) {
                        val r = PadResult.parse(frame.payload)
                        AppLog.i("pad result ${if (r.ok) "ok" else r.reason}")
                        onMain(my) { onPadResult(r) }
                    }
                    // 読むスレッドからは送らない(相手が読まずに詰まった時も、5 秒の無通信に気づけるように)
                    MessageType.PING -> sock.post(MessageType.PONG, Messages.pong(Messages.parsePing(frame.payload), nowUs()))
                    MessageType.BYE -> return refused(Messages.parseReason(frame.payload).reason, null, pc, ok)
                    MessageType.NOTICE -> {
                        val n = Messages.parseNotice(frame.payload)
                        if (n.kind == "panic" && ok) {
                            val on = n.value == true
                            AppLog.i("panic $on")
                            update(my) { it.copy(panic = on) }
                            onMain(my) { checkHold() }
                        }
                    }
                    else -> AppLog.i("skipped frame type ${frame.type}")
                }
            }
        } catch (e: SocketTimeoutException) {
            AppLog.i("no frame for ${SILENCE_MS / 1000} s")
            return Outcome(false, null, ok)
        } catch (e: Exception) {
            // 枠が大きすぎる・JSON が壊れている・切れた: どれも閉じてつなぎ直す
            if (alive(my)) AppLog.i("session ended: ${e.javaClass.simpleName}")
            return Outcome(false, null, ok)
        } finally {
            sock.close()
            if (socket === sock) socket = null
            // 止められた古い流れは、次の流れの物に触らない
            if (alive(my)) {
                authed = false
                onMain(my) { settle(LinkFlow.lost(ui, SystemClock.uptimeMillis())) }
            }
        }
    }

    private fun refused(reason: String?, pcVersion: String?, pc: PcEntry, authed: Boolean): Outcome {
        AppLog.i("refused: $reason")
        val text = when (reason) {
            // 一時的な断り: 理由を出したまま、つなぎ直しを続ける
            "busy" -> return Outcome(false, UiText(R.string.reason_busy), authed)
            "shutdown" -> return Outcome(false, null, authed)
            "unpaired" -> {
                store.remove(pc.pcInstanceId)
                UiText(R.string.reason_auth)
            }
            "auth" -> UiText(R.string.reason_auth)
            "version" -> UiText(R.string.reason_version, pcVersion ?: "?", BuildConfig.VERSION_NAME)
            "blocked" -> UiText(R.string.reason_blocked)
            "user" -> null
            else -> UiText(R.string.reason_other, reason ?: "?")
        }
        return Outcome(true, text, authed)
    }

    private fun hello(token: String) = HelloMsg(PROTOCOL_VERSION, store.deviceId, token, Build.MODEL, BuildConfig.VERSION_NAME, screenInfo)

    private fun lastTab(): Tab? = prefs.getString(KEY_LAST_TAB, null)?.let { name -> Tab.entries.firstOrNull { it.name == name } }

    // ---- ペアリング ----

    private fun pairLoop(my: Int) {
        val start = SystemClock.elapsedRealtime()
        var sock: LinkSocket? = null
        while (alive(my) && sock == null) {
            try {
                sock = LinkSocket.connect(LinkSocket.PORT, null, PAIR_TIMEOUT_MS)
            } catch (e: Exception) {
                if (SystemClock.elapsedRealtime() - start > PAIR_CONNECT_MS) {
                    update(my) { it.copy(busy = false, message = UiText(R.string.pair_no_connection)) }
                    return
                }
                sleep(1000)
            }
        }
        if (sock == null) return
        if (!alive(my)) {
            sock.close()
            return
        }
        socket = sock
        try {
            val deviceId = store.deviceId
            val nonce = ByteArray(16).also { SecureRandom().nextBytes(it) }
            sock.send(MessageType.PAIR_REQUEST, Messages.toJson(PairRequestMsg(PROTOCOL_VERSION, deviceId, Build.MODEL, Base64Codec.encode(nonce))))
            var challenge: PairChallengeMsg? = null
            while (alive(my)) {
                val frame = sock.read() ?: throw EOFException()
                when (frame.type) {
                    MessageType.PAIR_CHALLENGE -> {
                        val ch = Messages.parsePairChallenge(frame.payload)
                        challenge = ch
                        val code = PairingCode.compute(sock.certDer, deviceId, nonce, Base64Codec.decode(ch.serverNonce))
                        update(my) { it.copy(pairCode = code, message = null) }
                    }
                    MessageType.PAIR_ACCEPT -> {
                        val ch = challenge ?: throw ProtocolException("PairAccept before PairChallenge")
                        val token = Messages.parsePairAccept(frame.payload).token
                        store.save(PcEntry(ch.pcInstanceId, ch.pcName, sock.fingerprint, token, pairedAt = System.currentTimeMillis()))
                        AppLog.i("paired")
                        val pcs = store.list()
                        update(my) { it.copy(busy = false, pairCode = null, message = UiText(R.string.pair_done, ch.pcName), pcs = pcs) }
                        sock.close()
                        sleep(1000)
                        main.post { if (alive(my)) connect() }
                        return
                    }
                    MessageType.PAIR_REJECT, MessageType.BYE -> {
                        val reason = Messages.parseReason(frame.payload).reason
                        AppLog.i("pairing refused: $reason")
                        update(my) { it.copy(busy = false, pairCode = null, message = pairReasonText(reason)) }
                        return
                    }
                    else -> AppLog.i("skipped frame type ${frame.type}")
                }
            }
        } catch (e: Exception) {
            if (alive(my)) {
                AppLog.i("pairing failed: ${e.javaClass.simpleName}")
                update(my) { it.copy(busy = false, pairCode = null, message = UiText(R.string.pair_failed)) }
            }
        } finally {
            sock.close()
            if (socket === sock) socket = null
        }
    }

    private fun pairReasonText(reason: String) = UiText(
        when (reason) {
            "usb_only" -> R.string.pair_usb_only
            "not_accepting" -> R.string.pair_not_accepting
            "full" -> R.string.pair_full
            "busy" -> R.string.pair_busy
            else -> R.string.pair_denied
        },
    )

    // ---- 下回り ----

    /**
     * 今の流れを止め、新しい世代の番号を返す。認証の後なら、押したままのパッドのボタンとパネルの hold のボタンを離す送りと
     * Bye(user) を送ってから閉じる(§10)。[keep] なら、使えていた画面を見るだけで残す(つなぎ直す時と裏に回る時)。
     */
    private fun stopCurrent(keep: Boolean = false): Int {
        val my = ++gen
        wake.release() // 待っている古い流れをすぐ終わらせる
        val last = ArrayList<Pair<Int, ByteArray>>()
        if (authed) {
            padHeld.forEach { last += DsType.PAD_INPUT to PadInput.button(it, false) }
            holds.held?.let { last += DsType.BUTTON_HOLD to ButtonHold(it.buttonId, it.pressId, false).toJson() }
            last += MessageType.BYE to Messages.toJson(ReasonMsg("user"))
        }
        socket?.finish(last)
        socket = null
        authed = false
        settle(if (keep) LinkFlow.lost(ui, SystemClock.uptimeMillis()) else LinkFlow.cleared(ui))
        return my
    }

    private fun alive(my: Int) = my == gen

    private fun update(my: Int, change: (UiState) -> UiState) {
        main.post { if (alive(my)) ui = change(ui) }
    }

    private fun onMain(my: Int, block: () -> Unit) {
        main.post { if (alive(my)) block() }
    }

    private fun toHome(my: Int, message: UiText?) {
        val pcs = store.list()
        onMain(my) {
            settle(LinkFlow.cleared(ui))
            ui = ui.copy(busy = false, message = message, pcs = pcs)
        }
    }

    private fun routeText(route: Route) = when (route) {
        Route.USB -> R.string.status_route_usb
        Route.LAST -> R.string.status_route_last
        Route.MANUAL -> R.string.status_route_manual
        Route.DISCOVER -> R.string.status_route_search
    }

    /** つながっているネットワークがあるか(無ければ LAN の候補を飛ばす。USB だけのときに 3 秒の待ちを重ねない)。 */
    @Suppress("DEPRECATION")
    private fun lanAvailable(): Boolean = connectivity?.activeNetworkInfo?.isConnected == true

    private fun sleep(ms: Long) {
        try {
            Thread.sleep(ms)
        } catch (_: InterruptedException) {
        }
    }

    companion object {
        private const val KEY_AUTO_CONNECT = "autoConnect"
        private const val KEY_WAKE_SCREEN = "wakeScreen"
        private const val KEY_DIM = "dimAfterMin"
        private const val KEY_CLOCK = "clockAfterMin"
        private const val KEY_LAST_TAB = "lastTab"
        private const val KEY_AUTO_PAGE = "autoPage"
        private const val KEY_VIBRATE = "vibrateOnPress"
        private const val KEY_AUTO_DASH = "autoDashboard"
        private const val KEY_NOW_PLAYING = "nowPlayingBand"
        private const val KEY_METERS = "mixerMeters"
        private const val KEY_FULL_SCREEN = "fullScreen"
        private const val BLOCKED_BANNER_MS = 3_000L
        private const val PRESET_NOTE_MS = 3_000L
        private const val REASON_BLOCKED = "blocked_app"
        /** PC が押したままを離す 1 秒(FR-26)より短く。 */
        private const val PAD_KEEP_ALIVE_MS = 400L
        private const val BUZZ_MS = 20L
        private const val RING_BUZZ_MS = 400L
        private const val TURN_BUZZ_MS = 8L
        /** PC がボタンの値を送る 1 秒ごとより長く。 */
        private const val DIAL_GRACE_MS = 2_000L
        private const val SILENCE_MS = 5_000
        private const val PAIR_TIMEOUT_MS = 130_000 // PC の受け付け 120 秒より少し長く待つ
        private const val PAIR_CONNECT_MS = 10_000L

        @Volatile private var instance: Connector? = null

        fun get(context: Context): Connector = instance ?: synchronized(this) {
            instance ?: Connector(context.applicationContext).also { instance = it }
        }

        /** PC へ返す Pong の t2(端末の単調な時計)。 */
        fun nowUs() = System.nanoTime() / 1000

        /** Hello の screen: 長い辺を幅にする(横向きが基本)。 */
        @Suppress("DEPRECATION")
        private fun landscapeScreen(context: Context): ScreenInfo {
            val metrics = DisplayMetrics()
            context.getSystemService(DisplayManager::class.java).getDisplay(Display.DEFAULT_DISPLAY).getRealMetrics(metrics)
            return ScreenInfo(
                maxOf(metrics.widthPixels, metrics.heightPixels), minOf(metrics.widthPixels, metrics.heightPixels), metrics.densityDpi,
            )
        }
    }
}
