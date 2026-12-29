// 端末側の入口: 窓(端末の帯を隠す・PC に起こされたら画面を点ける・触らない間は暗くする・時計を重ねる)、ホーム(状態の灯のカード・PC の一覧・空の絵)、ペアリング(6 桁の升)。
// つながった後の画面は Shell.kt、設定(SettingsScreen.kt)は上に重ねる。状態は Connector が持つ。
// 起動画面は起動用のテーマの窓の地で出し、onCreate で普段のテーマに戻す(Android 7 には SplashScreen の API が無い)。
package io.github.takosasidev.deskslate

import android.annotation.SuppressLint
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.MutableTransitionState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import io.github.takosasidev.deskslate.link.PcEntry
import kotlinx.coroutines.delay
import java.text.DateFormat
import java.util.Date

/** キーボードが消えてから、閉じたと見るまで。別のキーボードに持ち替える間は、高さが一瞬だけ 0 になる(その隙に画面を替えると、打ちかけの物が消える)。 */
private const val KEYS_GONE_MS = 500L

class MainActivity : ComponentActivity() {
    private lateinit var connector: Connector
    /** 前に出てから、つなぎ始めの合図を出したか。 */
    private var fronted = false
    /** 最後に触った・画面に戻った時刻(画面いっぱいの時計を出すまでを数える)。指が触れている間は Standby.FINGER。 */
    private var touchedAt by mutableLongStateOf(0L)
    /** 画面いっぱいの時計が出ている。 */
    private var covered = false
    private val dim = IdleDim()
    private val clock = Handler(Looper.getMainLooper())
    private val idle = Runnable {
        dim.expire(typing = ViewCompat.getRootWindowInsets(window.decorView)?.isVisible(WindowInsetsCompat.Type.ime()) == true)
        if (dim.on) applyDim() else stayBright()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        // 起動画面のテーマ(Theme.DeskSlate.Launch)から普段のテーマへ。窓の地を無地に戻す
        setTheme(R.style.Theme_DeskSlate)
        super.onCreate(savedInstanceState)
        AppLog.i("app ${BuildConfig.VERSION_NAME} on ${Build.MODEL} API ${Build.VERSION.SDK_INT}")
        connector = Connector.get(this)
        applyWakeScreen(connector.ui.wakeScreen)
        // 帯の分の余白は Compose が空ける(窓の側で縮めると、帯を出し入れするたびに中身が伸び縮みする)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        keepBarsHidden()
        setContent {
            DeskSlateTheme {
                val ui = connector.ui
                LaunchedEffect(ui.wakeScreen) { applyWakeScreen(ui.wakeScreen) }
                LaunchedEffect(ui.fullScreen) { applyBars(ui.fullScreen) }
                LaunchedEffect(ui.dimAfterMin, ui.alertAt) { stayBright() }
                val typing = rememberTyping()
                LaunchedEffect(typing) {
                    if (!typing) delay(KEYS_GONE_MS)
                    connector.typing(typing)
                }
                // 設定を開いて戻る・タブを替える間も、打ちかけの物や選んだ見方(rememberSaveable)を残す
                val saved = rememberSaveableStateHolder()
                // タブの画面での戻る操作は既定のまま(アプリを閉じる → onStop で Bye を送って切る)
                BackHandler(enabled = ui.settingsOpen || ui.screen == Screen.PAIRING) {
                    if (ui.settingsOpen) connector.closeSettings() else connector.cancel()
                }
                val standby = rememberStandby(ui) { touchedAt }
                SideEffect { covered = standby }
                CompositionLocalProvider(LocalCovered provides standby) {
                    Box(if (standby) Modifier.clearAndSetSemantics {} else Modifier) {
                        when {
                            ui.settingsOpen -> SettingsScreen(ui, connector)
                            ui.screen == Screen.PAIRING -> PairingScreen(ui, connector)
                            ui.screen == Screen.TABS -> saved.SaveableStateProvider(Screen.TABS) { TabsScreen(ui, connector) }
                            // 覚えておく物が無いので、時計の下では消す(灯の明滅を続けない)
                            !standby -> HomeScreen(ui, connector)
                        }
                    }
                }
                // 時計の間の「戻る」は、時計を消すだけ。時計が出てから加えて、下に残した小窓より先に受ける
                if (standby) BackHandler { stayBright() }
                AnimatedVisibility(standby, enter = fadeIn(tween(600)), exit = fadeOut(tween(160))) { StandbyClock(ui, onTouch = ::stayBright) }
            }
        }
        // Android 8.1 までは、画面が戻るたびに端末が最初の入力欄へ焦点を当て、触っていないのにキーボードを出す。窓の地に受けさせる
        if (Build.VERSION.SDK_INT < 28) findViewById<View>(android.R.id.content).run {
            isFocusableInTouchMode = true
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO // 読み上げの対象にはしない(中身は読まれる)
        }
    }

    override fun onStart() {
        super.onStart()
        front()
    }

    override fun onResume() {
        super.onResume()
        front()
        stayBright()
    }

    override fun onPause() {
        super.onPause()
        clock.removeCallbacks(idle)
        // 触れたまま別の窓が前に来ると、離れた知らせが来ないことがある
        dim.left()
        connector.left()
    }

    override fun dispatchTouchEvent(e: MotionEvent): Boolean {
        val pass = dim.touch(down = e.actionMasked == MotionEvent.ACTION_DOWN, up = e.actionMasked == MotionEvent.ACTION_UP || e.actionMasked == MotionEvent.ACTION_CANCEL)
        if (e.actionMasked != MotionEvent.ACTION_MOVE) stayBright()
        if (dim.touching) connector.finger(true)
        val used = !pass || super.dispatchTouchEvent(e)
        // 離れた事は、画面に渡した後の、次の番で知らせる(押した事と、つまみの最後の値を送ってから、待たせていた切り替えを行う)。
        // その場で知らせると、動きが重くて「なぞる」と「離す」がまとめて届いた時に、めくり始めた知らせ(Connector.turning)より先になり、めくって選んだページを奪う
        if (!dim.touching) window.decorView.post { if (!dim.touching) connector.finger(false) }
        return used
    }

    /** 暗い画面と時計の間の「戻る」は、元の画面を出すだけ。押した時点で出るので、離した分も渡さない(渡すとアプリが閉じる)。 */
    @SuppressLint("RestrictedApi") // Activity の公開のメソッド。間に入る androidx の型の印に lint が誤って反応する
    override fun dispatchKeyEvent(e: KeyEvent): Boolean {
        if (e.keyCode == KeyEvent.KEYCODE_BACK && !dim.back(down = e.action == KeyEvent.ACTION_DOWN && e.repeatCount == 0, up = e.action == KeyEvent.ACTION_UP, covered)) {
            stayBright()
            return true
        }
        return super.dispatchKeyEvent(e)
    }

    /** キーと、読み上げソフトでなぞる指(触る動きは dispatchTouchEvent で受ける)。 */
    override fun onUserInteraction() {
        super.onUserInteraction()
        stayBright()
    }

    /** 触った・画面に戻った: 明るさを普段に戻し、暗くするまでと時計にするまでの時間を数え直す。 */
    private fun stayBright() {
        touchedAt = if (dim.touching) Standby.FINGER else SystemClock.uptimeMillis()
        clock.removeCallbacks(idle)
        dim.wake()
        applyDim()
        val minutes = connector.ui.dimAfterMin
        if (minutes > 0) clock.postDelayed(idle, minutes * 60_000L)
    }

    /** この窓が前にある間の明るさ。0 は画面が消える端末があるので、少しだけ残す。 */
    private fun applyDim() {
        val want = if (dim.on) 0.01f else WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
        if (window.attributes.screenBrightness != want) window.attributes = window.attributes.apply { screenBrightness = want }
    }

    // PC の DeskSlate はこの端末を見つけるたびに、このアプリを起動し直す。もう前に出ていると onStart は来ないので、ここですぐ探し直す。
    // 画面を点ける印(applyWakeScreen)は窓が新しく出る時にしか効かないので、消えている間に起こされたら窓を作り直す
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        AppLog.i("launch request while in front")
        fronted = false
        front()
        if (connector.ui.wakeScreen && !screenOn()) recreate()
    }

    /**
     * Android 10 までは、キーボードや別の窓(解除の確かめ、許可を求める窓)が出ると、帯を隠す印を端末が消し、閉じても帯が出たままになる。
     * 消されたその場で付け直す: 出ている間は端末が帯を見せ続け、閉じた時に自分で隠す(閉じたのを見て隠す形だと、一瞬だけ出たキーボードを見落とす)。
     */
    @Suppress("DEPRECATION")
    private fun keepBarsHidden() = window.decorView.setOnSystemUiVisibilityChangeListener { flags ->
        if (flags and View.SYSTEM_UI_FLAG_HIDE_NAVIGATION == 0) window.decorView.post { applyBars(connector.ui.fullScreen) }
    }

    /** 設定「画面いっぱいに使う」: 端末の上下の帯を隠す(端からなぞると、しばらくだけ出る)。 */
    private fun applyBars(full: Boolean) {
        val bars = WindowCompat.getInsetsController(window, window.decorView)
        bars.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        if (full) bars.hide(WindowInsetsCompat.Type.systemBars()) else bars.show(WindowInsetsCompat.Type.systemBars())
    }

    override fun onStop() {
        super.onStop()
        fronted = false
        if (!isChangingConfigurations) connector.onBackground()
    }

    /** つなぎ始める(1 回の表示で 1 度)。画面が消えたまま PC に起動された時は、つないでもすぐ裏に回るので、点くまで待つ。 */
    private fun front() {
        if (fronted) return
        if (!connector.ui.wakeScreen && !screenOn()) return
        fronted = true
        connector.onForeground()
    }

    private fun screenOn(): Boolean = getSystemService(PowerManager::class.java).isInteractive

    /** 設定「PC に起こされたら画面も点ける」。鍵の掛かっていない画面ロックは退かし、掛かっている物(PIN など)はそのまま。 */
    @Suppress("DEPRECATION")
    private fun applyWakeScreen(on: Boolean) {
        var flags = WindowManager.LayoutParams.FLAG_DISMISS_KEYGUARD
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) setTurnScreenOn(on) else flags = flags or WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON
        if (on) window.addFlags(flags) else window.clearFlags(flags)
    }
}

/** 状態の文(Connector が選んだ文言と引数)。 */
@Composable
fun text(t: UiText): String = stringResource(t.id, *t.args)

/** ホームとペアリングの地: 上に見出しの行、その下を中央寄せの幅 640dp の列にする(10 インチの横でも行が長くなりすぎない)。 */
@Composable
private fun Page(full: Boolean, header: @Composable () -> Unit, body: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).screenPadding(full)
            .padding(horizontal = 32.dp, vertical = 8.dp),
    ) {
        header()
        Column(
            Modifier.fillMaxWidth().weight(1f).verticalScroll(rememberScrollState()),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Column(
                Modifier.widthIn(max = 640.dp).fillMaxWidth().padding(vertical = 24.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) { body() }
        }
    }
}

/** 状態のカード: 左に灯を埋めた台、右に「待機中 / 接続中 / 問題あり」と文。[label] が無ければ文だけ。 */
@Composable
private fun StatusPanel(tone: Tone, label: String?, detail: String) {
    Panel {
        Row(Modifier.padding(20.dp), verticalAlignment = Alignment.CenterVertically) {
            LampWell(tone)
            Spacer(Modifier.width(20.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                label?.let { Text(it, style = MaterialTheme.typography.titleMedium, color = toneColor(tone)) }
                Text(
                    detail, style = MaterialTheme.typography.bodyLarge,
                    color = if (label == null && tone == Tone.PROBLEM) Palette.Warning else MaterialTheme.colorScheme.onSurface,
                )
            }
        }
    }
}

/** ホームとペアリングのボタンは列の幅いっぱい。 */
private val Wide = Modifier.fillMaxWidth()

@Composable
internal fun HomeScreen(ui: UiState, connector: Connector) {
    val tone = toneOf(ui)
    Page(ui.fullScreen, header = {
        ScreenHeader(stringResource(R.string.app_name), R.string.btn_settings, logo = true, icon = Glyphs.Tune) { connector.openSettings() }
    }) {
        val label = when (tone) {
            Tone.BUSY -> R.string.state_connecting
            Tone.PROBLEM -> R.string.state_problem
            else -> R.string.state_idle
        }
        val detail = ui.message?.let { text(it) } ?: stringResource(if (ui.pcs.isEmpty()) R.string.home_no_pc else R.string.home_ready)
        if (ui.pcs.isEmpty()) {
            // 何も無いときの絵: 端末を USB で PC につなぐ
            Panel { ConnectIllustration(Modifier.fillMaxWidth().height(176.dp).padding(vertical = 16.dp), active = tone == Tone.BUSY) }
        }
        StatusPanel(tone, stringResource(label), detail)
        if (ui.pcs.isNotEmpty()) {
            SectionTitle(stringResource(R.string.settings_pcs), Modifier.padding(top = 8.dp))
            Panel {
                ui.pcs.forEachIndexed { i, pc ->
                    if (i > 0) HorizontalDivider(color = Palette.Border)
                    PcSummary(pc)
                }
            }
        }
        Spacer(Modifier.height(8.dp))
        if (ui.pcs.isNotEmpty()) {
            when {
                ui.busy -> SecondaryButton(stringResource(R.string.btn_cancel), Wide, icon = Glyphs.Close) { connector.cancel() }
                // 断られた・見つからなかった後は「もう一度」(画面設計書 A1)
                tone == Tone.PROBLEM -> PrimaryButton(stringResource(R.string.btn_retry), Wide, icon = Glyphs.Retry) { connector.connect() }
                else -> PrimaryButton(stringResource(R.string.btn_connect), Wide, icon = Glyphs.Arrow) { connector.connect() }
            }
            SecondaryButton(stringResource(R.string.btn_add_pc), Wide, icon = Glyphs.Plus) { connector.startPairing() }
        } else {
            // PC がまだ無いときは「PC を追加」が主の操作
            PrimaryButton(stringResource(R.string.btn_add_pc), Wide, icon = Glyphs.Plus) { connector.startPairing() }
        }
    }
}

/** ホームの PC の行(見るだけ。つなぐ先は Connector が順に試す)。日付とアドレスは等幅。 */
@Composable
private fun PcSummary(pc: PcEntry) {
    Row(Modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 16.dp), verticalAlignment = Alignment.CenterVertically) {
        GlyphTile(Glyphs.Monitor)
        Spacer(Modifier.width(16.dp))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(pc.pcName, style = MaterialTheme.typography.titleLarge, color = MaterialTheme.colorScheme.onSurface)
            if (pc.pairedAt > 0) {
                val day = DateFormat.getDateInstance(DateFormat.MEDIUM).format(Date(pc.pairedAt))
                Text(monoArgs(R.string.settings_paired_on, day), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted)
            }
            pc.lastHost?.let { Text(monoArgs(R.string.home_last_address, it), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted) }
        }
    }
}

@Composable
internal fun PairingScreen(ui: UiState, connector: Connector) {
    Page(ui.fullScreen, header = { ScreenHeader(stringResource(R.string.pair_title)) }) {
        val code = ui.pairCode
        if (code != null) {
            Panel {
                Column(
                    Modifier.fillMaxWidth().padding(32.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(24.dp),
                ) {
                    Text(stringResource(R.string.pair_compare), style = MaterialTheme.typography.bodyLarge, color = Palette.Text, textAlign = TextAlign.Center)
                    CodeDigits(code)
                    // PC 側の「許可」を待っている間だけ、灯がゆっくり明滅する
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        if (ui.busy) {
                            StateDot(Tone.BUSY)
                            Spacer(Modifier.width(12.dp))
                        }
                        Text(stringResource(R.string.pair_hint), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center)
                    }
                }
            }
        } else if (ui.busy) {
            // PC を探している間: つなぎ方の絵(ケーブルを Accent で)
            Panel { ConnectIllustration(Modifier.fillMaxWidth().height(176.dp).padding(vertical = 16.dp), active = true) }
        }
        ui.message?.let { StatusPanel(toneOf(ui), null, text(it)) }
        Spacer(Modifier.height(8.dp))
        // 待っている間は「やめる」、終わった後は「戻る」(どちらも cancel でホームへ)
        if (ui.busy) {
            SecondaryButton(stringResource(R.string.btn_cancel), Wide, icon = Glyphs.Close) { connector.cancel() }
        } else {
            SecondaryButton(stringResource(R.string.btn_back), Wide, icon = Glyphs.Back) { connector.cancel() }
        }
    }
}

/** 6 桁の升(72x96dp)が、間も入れて並ぶ幅。 */
private const val CODE_WIDTH = 6 * 72 + 4 * 8 + 38f

/** 6 桁の升: 3 桁ずつに分け、出た時に左から順に浮かび上がる(1 桁 35ms ずらし、各 180ms)。升の場所は先に取っておく。狭い画面(電話の縦)では、6 桁とも見えるまで全体を縮める。 */
@Composable
private fun CodeDigits(code: String) {
    val shown = remember(code) { MutableTransitionState(false).apply { targetState = true } }
    BoxWithConstraints(contentAlignment = Alignment.Center) {
        val k = minOf(1f, maxWidth.value / CODE_WIDTH)
        Row(verticalAlignment = Alignment.CenterVertically) {
            code.forEachIndexed { i, digit ->
                if (i > 0) {
                    if (i == code.length / 2) {
                        Box(Modifier.padding(horizontal = 12.dp * k).size(width = 14.dp * k, height = 4.dp * k).background(Palette.Border, RoundedCornerShape(2.dp)))
                    } else {
                        Spacer(Modifier.width(8.dp * k))
                    }
                }
                DigitSlot(digit, shown, delay = i * 35, k)
            }
        }
    }
}

/** 升の場所を先に取り、中の升を [delay] ms 遅れて浮かび上がらせる。 */
@Composable
private fun DigitSlot(digit: Char, shown: MutableTransitionState<Boolean>, delay: Int, k: Float) {
    Box(Modifier.size(width = 72.dp * k, height = 96.dp * k)) {
        AnimatedVisibility(
            visibleState = shown,
            enter = fadeIn(tween(180, delayMillis = delay)) + slideInVertically(tween(180, delayMillis = delay)) { it / 5 },
        ) { DigitCell(digit, k) }
    }
}

/** 1 桁の升: 暗い窓に Accent の等幅の数字(機材の表示窓のように、上の縁を暗く、下の縁を明るく)。 */
@Composable
private fun DigitCell(digit: Char, k: Float) {
    val shape = MaterialTheme.shapes.medium
    Box(
        Modifier.fillMaxSize()
            .background(Palette.Bg, shape)
            .border(1.dp, Palette.Accent.copy(alpha = 0.45f), shape)
            .drawBehind {
                // 窓のくぼみ: 上に影、下に照り返し
                val side = 12.dp.toPx()
                drawLine(Palette.KeyShade, Offset(side, 3.dp.toPx()), Offset(size.width - side, 3.dp.toPx()), 3.dp.toPx())
                drawLine(Palette.KeyEdge.copy(alpha = 0.6f), Offset(side, size.height - 2.dp.toPx()), Offset(size.width - side, size.height - 2.dp.toPx()), 1.dp.toPx())
            },
        contentAlignment = Alignment.Center,
    ) {
        Text(digit.toString(), fontSize = dpSp(52f * k), fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold, color = Palette.Accent)
    }
}
