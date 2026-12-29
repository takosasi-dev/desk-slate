// 指に付いて動くページの列(PageRow)だけを出し、1 コマ 16 ミリ秒で進めながら触って確かめる(窓も端末も使わない):
// どこで止まっても、ページの間やとなりを出したままにならない。指でめくっている印は、止まって行き先を知らせた後に必ず消える。
package io.github.takosasidev.deskslate

import android.os.Looper
import android.os.SystemClock
import android.provider.Settings
import android.view.MotionEvent
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.pager.PagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowChoreographer
import java.time.Duration
import kotlin.random.Random

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = TABLET)
class PageRowTest {
    @get:Rule
    val registered = EmptyActivityRule()

    private val all = listOf("a", "b", "c", "d", "e")
    private var run by mutableIntStateOf(0)
    private var want by mutableStateOf("a")
    private var enabled by mutableStateOf(true)
    private var shown by mutableStateOf(true)
    private var wide by mutableIntStateOf(800)
    private val deck = Deck()
    private var refuse = false
    private var turned: PagerState? = null
    private val told = ArrayList<String>()
    private lateinit var host: ComponentActivity

    @Before
    fun start() {
        ShadowChoreographer.setPaused(true)
        ShadowChoreographer.setFrameDelay(Duration.ofMillis(16))
    }

    private fun open() {
        host = Robolectric.buildActivity(ComponentActivity::class.java).setup().get()
        host.setContent {
            CompositionLocalProvider(LocalDeck provides deck) {
                key(run) {
                    if (shown) Box(Modifier.size(wide.dp, 300.dp)) {
                        PageRow(all, all.indexOf(want), ::settled, Modifier.fillMaxSize(), 1, enabled, ::hand) {
                            Box(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) { Box(Modifier.fillMaxWidth().height(900.dp).clickable {}) }
                        }
                    }
                }
            }
        }
        step(200)
    }

    private fun settled(id: String) {
        told += "$id を選んだ"
        if (!refuse) want = id
    }

    private fun hand(row: PagerState, on: Boolean) {
        if (on && turned == null) told += "めくり始めた"
        if (!on && turned === row) told += "めくり終えた"
        if (on) turned = row else if (turned === row) turned = null
    }

    /** 新しい列を [first] のページから始める。 */
    private fun fresh(first: String = "a") {
        if (!::host.isInitialized) open()
        run++
        refuse = false
        want = first
        enabled = true
        shown = true
        wide = 800
        step(64)
        turned = null
        told.clear()
    }

    private fun step(ms: Long) {
        var left = ms
        do {
            val now = minOf(16L, left)
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(now))
            left -= now
        } while (left > 0)
    }

    private var x = 0f
    private var y = 0f
    private var downAt = 0L
    private var isDown = false

    private fun send(action: Int) {
        val e = MotionEvent.obtain(downAt, SystemClock.uptimeMillis(), action, x, y, 0)
        host.dispatchTouchEvent(e)
        e.recycle()
    }

    private fun down() {
        x = 1000f
        y = 300f
        downAt = SystemClock.uptimeMillis()
        isDown = true
        send(MotionEvent.ACTION_DOWN)
    }

    private fun move(dx: Float, dy: Float = 0f, every: Long = 8) {
        if (every > 0) step(every)
        x += dx
        y += dy
        send(MotionEvent.ACTION_MOVE)
    }

    private fun up() {
        isDown = false
        send(MotionEvent.ACTION_UP)
    }

    /** 止まった後の決まりのうち、破っている物。 */
    private fun broken(): String? {
        val row = deck.pager!!
        return when {
            row.isScrollInProgress -> "まだ動いている"
            row.currentPageOffsetFraction != 0f -> "ページの間で止まった ${row.currentPage + row.currentPageOffsetFraction}"
            all[row.currentPage] != want -> "行き先は $want なのに ${all[row.currentPage]} が出ている"
            turned != null -> "めくっている印が残った"
            else -> null
        }
    }

    /** 行き先を知らせる前に印が消えると、待っていた切り替えが、めくったページを奪う。 */
    @Test
    fun 指でめくっている印は_止まって行き先を知らせた後に消える() {
        fresh()
        down()
        repeat(8) { move(-30f) }
        up()
        assertEquals(listOf("めくり始めた"), told)
        step(1_500)
        assertEquals(listOf("めくり始めた", "b を選んだ", "めくり終えた"), told)
        assertEquals(null, broken())
    }

    @Test
    fun 縦に流しただけなら_めくっている印は立たない() {
        fresh()
        down()
        repeat(8) { move(0f, -40f) }
        up()
        step(1_500)
        assertEquals(listOf<String>(), told)
    }

    /** となりへめくり、行き先を知らせたばかりの所まで進める(選んだページは、まだ行き先として戻って来ていない)。 */
    private fun justSettled(no: Boolean = false) {
        fresh()
        refuse = no
        down()
        repeat(8) { move(-30f) }
        up()
        while (told.none { it.endsWith("を選んだ") }) step(16)
    }

    /** 非力な端末でコマが落ちると、次のコマまでの間に、もう次へはじいていることがある。 */
    @Test
    fun 止まったとたんにもう一度はじいても_めくったページにいる() {
        justSettled()
        down()
        repeat(4) { move(-300f, every = 0) }
        up()
        step(16)
        assertEquals("めくっている印", deck.pager, turned)
        step(1_500)
        assertEquals("c", want)
        assertEquals(null, broken())
    }

    @Test
    fun 止まったとたんにもう一度なぞり始めて_次のコマの後は少しだけ動かして離しても_めくったページにいる() {
        justSettled()
        down()
        repeat(4) { move(-300f, every = 0) }
        step(16)
        move(-5f)
        up()
        step(1_500)
        assertEquals("c", want)
        assertEquals(null, broken())
    }

    @Test
    fun めくって選んだページを断られた後でも_外からそこへ替えられる() {
        justSettled(no = true)
        step(1_500)
        assertEquals("a", want)
        assertEquals(null, broken())
        want = "b"
        step(1_500)
        assertEquals(null, broken())
    }

    /** 非力な端末でコマが落ちると、触れてから離すまでが 1 コマにまとまって届く。動けない端で引くと、動いた事も止まった事も知らされない。 */
    @Test
    fun 触れてから離すまでが_1_コマに収まっても_めくっている印が残らない() {
        val bad = ArrayList<String>()
        for (first in listOf("a", "c", "e")) for (dx in listOf(-300f, -60f, 60f, 300f)) for (n in 1..4) {
            fresh(first)
            down()
            repeat(n) { move(dx, every = 0) }
            up()
            step(2_000)
            broken()?.let { bad += "$first で $n 回 $dx: $it" }
        }
        assertEquals("", bad.joinToString("\n"))
    }

    /** 端末の向きが替わった・画面を分けた。 */
    @Test
    fun めくれている途中に幅が替わっても_ページの間で止まらない() {
        val bad = ArrayList<String>()
        for (ms in 16L..240L step 32) for (to in listOf(500, 1000)) {
            fresh()
            want = "b"
            step(ms)
            wide = to
            step(2_000)
            broken()?.let { bad += "$ms ミリ秒後に $to: $it" }
        }
        assertEquals("", bad.joinToString("\n"))
    }

    /** 半分より先まで引いてから、逆へはじいて離す。離した一瞬に近かったページではなく、はじいた向きのページになる。 */
    @Test
    fun 引いてから逆へはじいたら_元のページにいる() {
        fresh()
        down()
        repeat(10) { move(-130f, every = 16) }
        repeat(4) { move(40f) }
        up()
        step(1_500)
        assertEquals("a", want)
        assertEquals(null, broken())
    }

    /** 端末の設定で動きを切ると、勝手に替わる時は 1 コマで着く。 */
    private fun noMotion() {
        check(!::host.isInitialized)
        Settings.Global.putFloat(RuntimeEnvironment.getApplication().contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 0f)
    }

    @Test
    fun 動きを切った端末でも_めくって選んだページから_外へ替わってまた戻れる() {
        noMotion()
        justSettled()
        step(200)
        for (to in listOf("c", "b", "a", "b")) {
            want = to
            step(48)
            assertEquals(to, null, broken())
        }
    }

    @Test
    fun でたらめに触っても_止まった後は列と行き先が合い_めくっている印が残らない() = random()

    @Test
    fun 動きを切った端末ででたらめに触っても_止まった後は列と行き先が合い_めくっている印が残らない() {
        noMotion()
        random()
    }

    private fun random() {
        val bad = ArrayList<String>()
        for (seed in 0 until SEEDS) {
            val r = Random(seed)
            fresh(all[r.nextInt(5)])
            val log = ArrayList<String>()
            repeat(r.nextInt(3, 14)) {
                when (r.nextInt(10)) {
                    0, 1 -> all[r.nextInt(5)].let { log += "切り替え $it"; want = it }
                    2, 3 -> if (isDown) { log += "離す"; up() } else { log += "触れる"; down() }
                    4, 5 -> if (isDown) {
                        val dx = listOf(-150f, -30f, -4f, 0f, 4f, 30f, 150f)[r.nextInt(7)]
                        val dy = listOf(0f, 0f, 40f)[r.nextInt(3)]
                        val every = listOf(0L, 4L, 16L)[r.nextInt(3)]
                        val n = r.nextInt(1, 6)
                        log += "$n 回 $dx,$dy/$every"
                        repeat(n) { move(dx, dy, every) }
                    }
                    6 -> when (r.nextInt(6)) {
                        0, 1 -> { log += "触れるか"; enabled = !enabled }
                        2 -> { log += "出し入れ"; shown = !shown }
                        else -> listOf(500, 800, 1000)[r.nextInt(3)].let { log += "幅 $it"; wide = it }
                    }
                    else -> listOf(0L, 8L, 16L, 48L, 160L, 400L)[r.nextInt(6)].let { log += "$it ミリ秒"; step(it) }
                }
            }
            if (isDown) up()
            shown = true
            step(2_000)
            broken()?.let { bad += "$seed $it: ${log.joinToString(" → ")}" }
        }
        assertEquals("", bad.sortedBy { it.length }.take(5).joinToString("\n"))
    }

    private companion object {
        /** 何通り触るか。直した後に広く見る時は、環境変数で増やす。 */
        val SEEDS = System.getenv("PAGEROW_SEEDS")?.toInt() ?: 150
    }
}
