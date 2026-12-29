// 端末の画面を PC の上で絵にする(窓も端末も使わない)。`gradlew :app:testDebugUnitTest -Pshots` の時だけ
// app/build/outputs/roborazzi/ に PNG を書く。付けない時は、どの画面もどの大きさでも落ちずに描けることを確かめる。絵の良し悪しは人が見る。
package io.github.takosasidev.deskslate

import android.app.Application
import android.content.ComponentName
import androidx.activity.ComponentActivity
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.unit.dp
import androidx.test.core.app.ApplicationProvider
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TestWatcher
import org.junit.runner.Description
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

/** 10 インチの横(dtab と同じ 2560×1600、400dpi)と、電話の縦。 */
internal const val TABLET = "ja-w1024dp-h640dp-land-400dpi"
private const val TABLET_EN = "en-w1024dp-h640dp-land-400dpi"
internal const val PHONE = "ja-w393dp-h800dp-port-420dpi"

/** 試験用の空の Activity を、マニフェストに書かずに登録する(debug の APK に物を足さないため)。 */
class EmptyActivityRule : TestWatcher() {
    override fun starting(description: Description?) {
        val app = ApplicationProvider.getApplicationContext<Application>()
        shadowOf(app.packageManager).addActivityIfNotPresent(ComponentName(app.packageName, ComponentActivity::class.java.name))
    }
}

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34])
class ShotsTest {
    @get:Rule(order = 0)
    val activity = EmptyActivityRule()

    @get:Rule(order = 1)
    val compose = createAndroidComposeRule<ComponentActivity>()

    private fun shoot(size: String, screens: Map<String, @Composable (Connector) -> Unit>) {
        val connector = Connector.get(ApplicationProvider.getApplicationContext())
        var at by mutableStateOf(screens.keys.first())
        // 灯の明滅のように終わらない動きがあるので、時計は自分で進める
        compose.mainClock.autoAdvance = false
        compose.setContent { DeskSlateTheme { key(at) { screens.getValue(at)(connector) } } }
        for (name in screens.keys) {
            compose.runOnUiThread {
                at = name
                Snapshot.sendApplyNotifications() // 時計を止めているので、書き換えを自分で流す
            }
            compose.mainClock.advanceTimeBy(1_500)
            compose.onRoot().captureRoboImage("build/outputs/roborazzi/$size-$name.png")
        }
    }

    private fun screens(): Map<String, @Composable (Connector) -> Unit> {
        val panel = Samples.on(Tab.PANEL)
        fun tabs(ui: UiState): @Composable (Connector) -> Unit = { TabsScreen(ui, it) }
        return linkedMapOf(
            "panel" to tabs(panel),
            "panel-results" to tabs(
                panel.copy(
                    overlays = mapOf("web" to Overlay(true, null, null, Long.MAX_VALUE), "editor" to Overlay(false, "exit_code", "3", Long.MAX_VALUE)),
                    waiting = setOf("shot"), holding = "talk",
                ),
            ),
            "panel-game" to tabs(panel.copy(pageId = "p3")),
            "panel-desk" to tabs(panel.copy(pageId = "p4")),
            "panel-desk-drag" to tabs(panel.copy(pageId = "p4", dials = mapOf("vol" to 100, "volAll" to 0))),
            "panel-small" to tabs(panel.copy(pageId = "p5")),
            "panel-turn" to tabs(panel.copy(pageId = "p6")),
            "panel-folder" to tabs(panel.copy(pageId = "p4").onPage("f1")),
            "panel-timer" to tabs(panel.copy(pageId = "p4", ringing = listOf(Ring("tea", Long.MAX_VALUE), Ring("bath", Long.MAX_VALUE)), live = panel.live + ("tea" to "0:00"), levels = panel.levels - "tea")),
            "panel-panic" to tabs(panel.copy(panic = true)),
            "panel-blocked" to tabs(panel.copy(blockedBanner = true)),
            "panel-lost" to tabs(panel.copy(link = Link.LOST, busy = true)),
            "panel-empty" to tabs(panel.copy(layout = PanelLayout(emptyList()))),
            "mixer" to tabs(Samples.on(Tab.MIXER)),
            "dash" to tabs(Samples.on(Tab.DASHBOARD)),
            "dash-weather" to tabs(Samples.on(Tab.DASHBOARD).copy(dashPageId = "d3")),
            "dash-weather-sheet" to { androidx.compose.foundation.layout.Box(androidx.compose.ui.Modifier.padding(24.dp)) { TileSheet(Samples.on(Tab.DASHBOARD), Samples.DASH.pages[2].tiles[0]) } },
            "scan" to tabs(Samples.on(Tab.SCAN)),
            "pad" to tabs(Samples.on(Tab.PAD)),
            "settings" to { SettingsScreen(panel, it) },
            "home" to { HomeScreen(Samples.home(Samples.PC), it) },
            "home-empty" to { HomeScreen(Samples.home(), it) },
            "pairing" to { PairingScreen(UiState(screen = Screen.PAIRING, busy = true, pairCode = "482913"), it) },
            "standby" to { StandbyClock(panel.copy(link = Link.LOST)) {} },
            "standby-on" to { StandbyClock(panel.copy(lit = panel.lit + "bath" + "noodle", levels = panel.levels + ("noodle" to 100))) {} },
            "standby-song" to { StandbyClock(panel.copy(lit = emptySet())) {} },
            "standby-timer" to { StandbyClock(panel.copy(nowPlaying = null)) {} },
            "standby-plain" to { StandbyClock(panel.copy(nowPlaying = null, lit = emptySet())) {} },
        )
    }

    @Test
    @Config(qualifiers = TABLET)
    fun 横の端末() = shoot("tablet", screens())

    @Test
    @Config(qualifiers = TABLET_EN)
    fun 横の端末_英語() = shoot("tablet-en", screens())

    @Test
    @Config(qualifiers = PHONE)
    fun 縦の電話() = shoot("phone", screens())
}
