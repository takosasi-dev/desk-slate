// 端末側の画面: ホーム(状態の灯のカード・PC の一覧・空の絵)、ペアリング(6 桁の升)、つながった後のタブ(横はレール、縦は下のバー。中身は
// PanelScreen・MixerScreen・DashScreen・ScanScreen・PadScreen。ダッシュボードの知らせの印)と非常停止の帯・入力を送らないアプリの帯。設定は上に重ねる。状態は Connector が持つ。
// 起動画面は起動用のテーマの窓の地で出し、onCreate で普段のテーマに戻す(Android 7 には SplashScreen の API が無い)。
package io.github.takosasidev.deskslate

import android.content.Intent
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.MutableTransitionState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.NavigationRailItemDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.takosasidev.deskslate.link.PcEntry
import java.text.DateFormat
import java.util.Date

class MainActivity : ComponentActivity() {
    private lateinit var connector: Connector

    override fun onCreate(savedInstanceState: Bundle?) {
        // 起動画面のテーマ(Theme.DeskSlate.Launch)から普段のテーマへ。窓の地を無地に戻す
        setTheme(R.style.Theme_DeskSlate)
        super.onCreate(savedInstanceState)
        AppLog.i("app ${BuildConfig.VERSION_NAME} on ${Build.MODEL} API ${Build.VERSION.SDK_INT}")
        connector = Connector.get(this)
        setContent {
            DeskSlateTheme {
                val ui = connector.ui
                // タブの画面での戻る操作は既定のまま(アプリを閉じる → onStop で Bye を送って切る)
                BackHandler(enabled = ui.settingsOpen || ui.screen == Screen.PAIRING) {
                    if (ui.settingsOpen) connector.closeSettings() else connector.cancel()
                }
                if (ui.settingsOpen) {
                    SettingsScreen(ui, connector)
                } else {
                    when (ui.screen) {
                        Screen.HOME -> HomeScreen(ui, connector)
                        Screen.PAIRING -> PairingScreen(ui, connector)
                        Screen.TABS -> TabsScreen(ui, connector)
                    }
                }
            }
        }
    }

    override fun onStart() {
        super.onStart()
        connector.onForeground()
    }

    // PC の DeskSlate は起動した時に、このアプリを起動し直す。もう前に出ていると onStart は来ないので、ここでつなぎ直す
    // (5 分つながらずにあきらめた後に PC を起動した時、押し直さなくてもつながるように)
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        AppLog.i("launch request while in front")
        connector.onForeground()
    }

    override fun onStop() {
        super.onStop()
        connector.onBackground()
    }
}

@Composable
private fun text(t: UiText): String = stringResource(t.id, *t.args)

/** ホームとペアリングの地: 上に見出しの行、その下を中央寄せの幅 640dp の列にする(10 インチの横でも行が長くなりすぎない)。 */
@Composable
private fun Page(header: @Composable () -> Unit, body: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).safeDrawingPadding()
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
private fun HomeScreen(ui: UiState, connector: Connector) {
    val tone = toneOf(ui)
    Page(header = {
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
private fun PairingScreen(ui: UiState, connector: Connector) {
    Page(header = { ScreenHeader(stringResource(R.string.pair_title)) }) {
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

/** 6 桁の升: 3 桁ずつに分け、出た時に左から順に浮かび上がる(1 桁 35ms ずらし、各 180ms)。升の場所は先に取っておく。 */
@Composable
private fun CodeDigits(code: String) {
    val shown = remember(code) { MutableTransitionState(false).apply { targetState = true } }
    Row(verticalAlignment = Alignment.CenterVertically) {
        code.forEachIndexed { i, digit ->
            if (i > 0) {
                if (i == code.length / 2) {
                    Box(Modifier.padding(horizontal = 12.dp).size(width = 14.dp, height = 4.dp).background(Palette.Border, RoundedCornerShape(2.dp)))
                } else {
                    Spacer(Modifier.width(8.dp))
                }
            }
            DigitSlot(digit, shown, delay = i * 35)
        }
    }
}

/** 升の場所(72x96dp)を先に取り、中の升を [delay] ms 遅れて浮かび上がらせる。 */
@Composable
private fun DigitSlot(digit: Char, shown: MutableTransitionState<Boolean>, delay: Int) {
    Box(Modifier.size(width = 72.dp, height = 96.dp)) {
        AnimatedVisibility(
            visibleState = shown,
            enter = fadeIn(tween(180, delayMillis = delay)) + slideInVertically(tween(180, delayMillis = delay)) { it / 5 },
        ) { DigitCell(digit) }
    }
}

/** 1 桁の升: 暗い窓に Accent の等幅の数字(機材の表示窓のように、上の縁を暗く、下の縁を明るく)。 */
@Composable
private fun DigitCell(digit: Char) {
    val shape = MaterialTheme.shapes.medium
    Box(
        Modifier.fillMaxSize()
            .background(Palette.Bg, shape)
            .border(1.dp, Palette.Accent.copy(alpha = 0.45f), shape)
            .drawBehind {
                // 窓のくぼみ: 上に影、下に照り返し
                val k = 12.dp.toPx()
                drawLine(Palette.KeyShade, Offset(k, 3.dp.toPx()), Offset(size.width - k, 3.dp.toPx()), 3.dp.toPx())
                drawLine(Palette.KeyEdge.copy(alpha = 0.6f), Offset(k, size.height - 2.dp.toPx()), Offset(size.width - k, size.height - 2.dp.toPx()), 1.dp.toPx())
            },
        contentAlignment = Alignment.Center,
    ) {
        Text(digit.toString(), fontSize = 52.sp, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold, color = Palette.Accent)
    }
}

private fun tabLabel(tab: Tab) = when (tab) {
    Tab.PANEL -> R.string.tab_panel
    Tab.MIXER -> R.string.tab_mixer
    Tab.DASHBOARD -> R.string.tab_dashboard
    Tab.SCAN -> R.string.tab_scan
    Tab.PAD -> R.string.tab_pad
}

private fun tabGlyph(tab: Tab): ImageVector = when (tab) {
    Tab.PANEL -> Glyphs.Panel
    Tab.MIXER -> Glyphs.Mixer
    Tab.DASHBOARD -> Glyphs.Dashboard
    Tab.SCAN -> Glyphs.Scan
    Tab.PAD -> Glyphs.Pad
}

/** つながった後: 横向きは左のレール、縦向きは下のバー(記号つき。設定は端)。中身の上に、つながっている PC の行と非常停止の帯。 */
@Composable
private fun TabsScreen(ui: UiState, connector: Connector) {
    val visible = Tabs.visible(ui.features)
    BoxWithConstraints(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).safeDrawingPadding()) {
        val portrait = maxWidth < maxHeight
        if (portrait) {
            Column(Modifier.fillMaxSize()) {
                TabBody(ui, connector, Modifier.fillMaxWidth().weight(1f))
                TabBottomBar(visible, ui.tab, ui.dashMark, connector)
            }
        } else {
            Row(Modifier.fillMaxSize()) {
                TabRail(visible, ui.tab, ui.dashMark, connector)
                TabBody(ui, connector, Modifier.fillMaxHeight().weight(1f))
            }
        }
    }
}

/** タブの中身の側: つながっている PC の行、非常停止の帯(出る・消えるは 180ms)、中身。 */
@Composable
private fun TabBody(ui: UiState, connector: Connector, modifier: Modifier) {
    Column(modifier) {
        ui.connectedPc?.let { pc ->
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).padding(horizontal = 24.dp), verticalAlignment = Alignment.CenterVertically) {
                Lamp(Palette.Connecting, lit = true, diameter = 12.dp)
                Spacer(Modifier.width(12.dp))
                Text(
                    stringResource(R.string.settings_connected_to, pc.pcName), style = MaterialTheme.typography.bodyMedium,
                    color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
        }
        AnimatedVisibility(
            visible = ui.panic,
            enter = expandVertically(tween(180)) + fadeIn(tween(180)),
            exit = shrinkVertically(tween(160)) + fadeOut(tween(160)),
        ) { PanicBanner() }
        AnimatedVisibility(
            visible = ui.blockedBanner && !ui.panic,
            enter = expandVertically(tween(180)) + fadeIn(tween(180)),
            exit = shrinkVertically(tween(160)) + fadeOut(tween(160)),
        ) { BlockedBanner() }
        TabContent(ui, connector, Modifier.fillMaxWidth().weight(1f).padding(24.dp))
    }
}

@Composable
private fun TabContent(ui: UiState, connector: Connector, modifier: Modifier) {
    val tab = ui.tab
    // 非常停止の間は、ダッシュボードのほかの中身を薄くする(画面設計書 §4.1)
    val dim by animateFloatAsState(if (ui.panic && tab != null && tab != Tab.DASHBOARD) 0.4f else 1f, tween(200), label = "panicDim")
    Box(modifier.graphicsLayer { alpha = dim }, contentAlignment = Alignment.Center) {
        when {
            ui.features == null -> Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) {
                StateDot(Tone.BUSY, size = 20.dp)
                Text(stringResource(R.string.tabs_waiting), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center)
            }
            tab == null -> Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) {
                GlyphBadge(Glyphs.Tune, Palette.TextMuted)
                Text(stringResource(R.string.tabs_none), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center)
            }
            else -> Crossfade(tab, animationSpec = tween(180), label = "tab") { t ->
                when (t) {
                    Tab.PANEL -> PanelTab(ui, connector, Modifier.fillMaxSize())
                    Tab.MIXER -> MixerTab(ui, connector, Modifier.fillMaxSize())
                    Tab.PAD -> PadTab(ui, connector, Modifier.fillMaxSize())
                    // 中身は ScanScreen.kt。非常停止の間は読んでも送らない
                    Tab.SCAN -> ScanTab(
                        ui.scanHistory, ui.photo, enabled = !ui.panic && ui.features?.scan == true,
                        onScanned = connector::scanned, onPhoto = connector::photo, modifier = Modifier.fillMaxSize(),
                    )
                    Tab.DASHBOARD -> DashboardTab(ui, connector, Modifier.fillMaxSize())
                }
            }
        }
    }
}

/** タブの記号。ダッシュボードに知らせの印があれば、右上に点いた灯を重ねる(FR-21)。 */
@Composable
private fun TabIcon(tab: Tab, mark: Boolean) {
    Box {
        Icon(tabGlyph(tab), contentDescription = null, modifier = Modifier.size(26.dp))
        if (mark && tab == Tab.DASHBOARD) {
            val desc = stringResource(R.string.dash_mark)
            Lamp(
                Palette.Warning, lit = true, diameter = 12.dp,
                modifier = Modifier.align(Alignment.TopEnd).offset(x = 6.dp, y = (-4).dp).semantics { contentDescription = desc },
            )
        }
    }
}

/** 横向きのレール: 上にロゴ、記号つきのタブ、下の端に「設定」。右の縁に細い線。 */
@Composable
private fun TabRail(visible: List<Tab>, selected: Tab?, mark: Boolean, connector: Connector) {
    val colors = NavigationRailItemDefaults.colors(
        selectedIconColor = Palette.Accent, selectedTextColor = Palette.Accent, indicatorColor = Palette.Accent.copy(alpha = 0.18f),
        unselectedIconColor = Palette.TextMuted, unselectedTextColor = Palette.TextMuted,
    )
    NavigationRail(
        modifier = Modifier.fillMaxHeight().drawBehind {
            drawLine(Palette.Border, Offset(size.width - 0.5f, 0f), Offset(size.width - 0.5f, size.height), 1.dp.toPx())
        },
        containerColor = Palette.Surface,
        header = {
            Image(painterResource(R.drawable.splash_logo), contentDescription = null, modifier = Modifier.padding(top = 12.dp, bottom = 8.dp).size(40.dp))
        },
        windowInsets = WindowInsets(0, 0, 0, 0),
    ) {
        visible.forEach { tab ->
            NavigationRailItem(
                selected = tab == selected,
                onClick = { connector.selectTab(tab) },
                icon = { TabIcon(tab, mark) },
                label = { RailLabel(stringResource(tabLabel(tab))) },
                colors = colors,
                modifier = Modifier.width(RAIL_ITEM_WIDTH).padding(vertical = 4.dp),
            )
        }
        Spacer(Modifier.weight(1f))
        NavigationRailItem(
            selected = false,
            onClick = { connector.openSettings() },
            icon = { Icon(Glyphs.Tune, contentDescription = null, modifier = Modifier.size(26.dp)) },
            label = { RailLabel(stringResource(R.string.btn_settings)) },
            colors = colors,
            modifier = Modifier.width(RAIL_ITEM_WIDTH).padding(bottom = 12.dp),
        )
    }
}

/** レールの項目の幅。M3 の既定 80dp では「ダッシュボード」が収まらず左の端で切れた(dtab で確認)ので広げる。 */
private val RAIL_ITEM_WIDTH = 120.dp

/** レールの字: 1 行。万一幅を超えても切れずに「…」で終える。 */
@Composable
private fun RailLabel(label: String) {
    Text(label, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center, style = MaterialTheme.typography.labelMedium)
}

/** 縦向きの下のバー: 記号つきのタブと、右端に「設定」。上の縁に細い線。 */
@Composable
private fun TabBottomBar(visible: List<Tab>, selected: Tab?, mark: Boolean, connector: Connector) {
    val colors = NavigationBarItemDefaults.colors(
        selectedIconColor = Palette.Accent, selectedTextColor = Palette.Accent, indicatorColor = Palette.Accent.copy(alpha = 0.18f),
        unselectedIconColor = Palette.TextMuted, unselectedTextColor = Palette.TextMuted,
    )
    NavigationBar(
        modifier = Modifier.drawBehind { drawLine(Palette.Border, Offset(0f, 0.5f), Offset(size.width, 0.5f), 1.dp.toPx()) },
        containerColor = Palette.Surface,
        windowInsets = WindowInsets(0, 0, 0, 0),
    ) {
        visible.forEach { tab ->
            NavigationBarItem(
                selected = tab == selected,
                onClick = { connector.selectTab(tab) },
                icon = { TabIcon(tab, mark) },
                label = { Text(stringResource(tabLabel(tab)), maxLines = 1, style = MaterialTheme.typography.labelMedium) },
                colors = colors,
            )
        }
        NavigationBarItem(
            selected = false,
            onClick = { connector.openSettings() },
            icon = { Icon(Glyphs.Tune, contentDescription = null, modifier = Modifier.size(26.dp)) },
            label = { Text(stringResource(R.string.btn_settings), maxLines = 1, style = MaterialTheme.typography.labelMedium) },
            colors = colors,
        )
    }
}

/** 非常停止の帯: 両端に斜線(危険の縞)、上下に Danger の線、真ん中に止めるの記号と文。PC 側で解くまで出し続ける。 */
@Composable
private fun PanicBanner() {
    Row(
        Modifier.fillMaxWidth().height(IntrinsicSize.Min)
            .background(Palette.Danger.copy(alpha = 0.14f))
            .drawBehind {
                val w = 2.dp.toPx()
                drawLine(Palette.Danger, Offset(0f, w / 2), Offset(size.width, w / 2), w)
                drawLine(Palette.Danger, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w)
            },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        HazardStripes(Modifier.width(64.dp).fillMaxHeight())
        Icon(Glyphs.Stop, contentDescription = null, tint = Palette.Danger, modifier = Modifier.padding(start = 20.dp).size(28.dp))
        Text(
            stringResource(R.string.banner_panic), style = MaterialTheme.typography.titleMedium, color = Palette.Danger,
            modifier = Modifier.weight(1f).padding(horizontal = 16.dp, vertical = 16.dp),
        )
        HazardStripes(Modifier.width(64.dp).fillMaxHeight())
    }
}

/** 入力を送らないアプリの帯(blocked_app を受けて 3 秒): Warning の地と上下の線、キーボードの記号と文。exe 名は届かないので名前なし。 */
@Composable
private fun BlockedBanner() {
    Row(
        Modifier.fillMaxWidth()
            .background(Palette.Warning.copy(alpha = 0.12f))
            .drawBehind {
                val w = 1.dp.toPx()
                drawLine(Palette.Warning, Offset(0f, w / 2), Offset(size.width, w / 2), w)
                drawLine(Palette.Warning, Offset(0f, size.height - w / 2), Offset(size.width, size.height - w / 2), w)
            }
            .padding(horizontal = 24.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Glyphs.Keyboard, contentDescription = null, tint = Palette.Warning, modifier = Modifier.size(26.dp))
        Spacer(Modifier.width(16.dp))
        Text(stringResource(R.string.banner_blocked_app), style = MaterialTheme.typography.titleMedium, color = Palette.Warning)
    }
}

/** 危険の縞: 暗い赤の地に Danger の 45 度の斜線。 */
@Composable
private fun HazardStripes(modifier: Modifier) {
    Canvas(modifier.clipToBounds()) {
        drawRect(Palette.DangerShade)
        val step = 20.dp.toPx()
        val w = 8.dp.toPx()
        var x = -size.height
        while (x < size.width + size.height) {
            drawLine(Palette.Danger, Offset(x, size.height), Offset(x + size.height, 0f), w)
            x += step
        }
    }
}
