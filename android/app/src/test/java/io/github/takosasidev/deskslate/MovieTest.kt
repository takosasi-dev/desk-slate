// 端末の画面の動きを、PC の上で 32 ミリ秒ずつのコマにする(窓も端末も使わない)。`gradlew :app:testDebugUnitTest --tests '*MovieTest*' -Pshots` の時だけ
// app/build/outputs/roborazzi/movie/ に PNG を書く(動画にするのは ffmpeg)。付けない時は何もしない。動きの良し悪しは人が見る。
package io.github.takosasidev.deskslate

import androidx.activity.ComponentActivity
import androidx.compose.foundation.layout.Box
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.unit.dp
import androidx.test.core.app.ApplicationProvider
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Assume.assumeTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "ja-w1024dp-h640dp-land-200dpi")
class MovieTest {
    @get:Rule(order = 0)
    val activity = EmptyActivityRule()

    @get:Rule(order = 1)
    val compose = createAndroidComposeRule<ComponentActivity>()

    private var ui by mutableStateOf(Samples.on(Tab.PANEL))
    private var finger by mutableStateOf<Offset?>(null)
    private var frame = 0

    private fun roll(ms: Int) = repeat(ms / 32) {
        compose.runOnUiThread { Snapshot.sendApplyNotifications() }
        compose.mainClock.advanceTimeBy(32)
        compose.onRoot().captureRoboImage("build/outputs/roborazzi/movie/%04d.png".format(frame++))
    }

    private fun show(next: UiState) = compose.runOnUiThread { ui = next }

    /** 指を置いて [by] ずつ [steps] コマ動かし、[hold] ミリ秒置いてから離す。 */
    private fun touch(at: Offset, by: Offset = Offset.Zero, steps: Int = 0, hold: Int = 96) {
        val root = compose.onRoot()
        finger = at
        root.performTouchInput { down(at) }
        repeat(steps) {
            root.performTouchInput { moveBy(by) }
            finger = finger!! + by
            roll(32)
        }
        roll(hold)
        root.performTouchInput { up() }
        finger = null
    }

    private fun key(label: String): Offset = compose.onNodeWithText(label).fetchSemanticsNode().boundsInRoot.center

    @Test
    fun 動きのコマ() {
        assumeTrue(System.getProperty("roborazzi.test.record") == "true")
        val panel = Samples.on(Tab.PANEL)
        compose.mainClock.autoAdvance = false
        compose.setContent {
            DeskSlateTheme {
                Box(Modifier.drawWithContent {
                    drawContent()
                    finger?.let { drawCircle(Color.White.copy(alpha = 0.35f), 22.dp.toPx(), it) }
                }) { TabsScreen(ui, Connector.get(ApplicationProvider.getApplicationContext())) }
            }
        }
        roll(1_000) // つながって、鍵が順に現れる
        touch(key("ブラウザ"))
        show(panel.copy(overlays = mapOf("web" to Overlay(true, null, null, Long.MAX_VALUE))))
        roll(800)
        show(panel)
        roll(300)
        touch(key("エディター"))
        show(panel.copy(overlays = mapOf("editor" to Overlay(false, "exit_code", "3", Long.MAX_VALUE))))
        roll(900)
        show(panel)
        roll(300)
        touch(key("録画"), hold = 640) // 長押しの線
        roll(400)
        touch(key("画面を切り取る"), Offset(-40f, 0f), 12, hold = 0) // ページをめくる
        roll(900)
        show(panel.copy(pageId = "p4"))
        roll(900)
        val dial = Offset(200f, 180f)
        repeat(6) { // つまみをなぞる(値は PC の代わりに、ここで動かす)
            if (it == 0) finger = dial
            finger = finger!! + Offset(0f, -10f)
            show(panel.copy(pageId = "p4", dials = mapOf("vol" to 45 + it * 8)))
            roll(64)
        }
        finger = null
        roll(300)
        show(panel.copy(pageId = "p4").onPage("f1")) // フォルダを開く
        roll(700)
        show(panel.copy(pageId = "p4").onPage("f1").onPage("p4"))
        roll(600)
        show(panel.copy(pageId = "p4", nowPlaying = Samples.SONG.copy(title = "次の曲", artist = "別の歌手")))
        roll(600)
        show(Samples.on(Tab.MIXER))
        roll(800)
        val dash = Samples.on(Tab.DASHBOARD)
        show(dash)
        roll(800)
        show(dash.copy(dashData = Samples.DASH_DATA.copy(tiles = Samples.DASH_DATA.tiles + ("t-cpu" to DashTileValue("bad", 97.0, null, null)))))
        roll(900)
        show(Samples.on(Tab.PAD))
        roll(600)
        touch(Offset(700f, 300f), hold = 32)
        roll(500)
        show(panel)
        roll(800)
    }
}
