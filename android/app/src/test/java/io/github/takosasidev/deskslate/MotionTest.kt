package io.github.takosasidev.deskslate

import androidx.compose.runtime.BroadcastFrameClock
import androidx.compose.ui.MotionDurationScale
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import org.junit.Assert.assertEquals
import org.junit.Test

class MotionTest {
    /** 長押しの判定は端末の「アニメーションの速さ」で変わらない。線も同じ時間で伸び切らないと、「伸び切ると動く」が嘘になる。 */
    @Test
    fun 長押しの線は_アニメーションの速さの設定によらず_決まった時間で伸びる() {
        for (speed in listOf(0.5f, 1f, 2f)) {
            val clock = BroadcastFrameClock()
            val scope = CoroutineScope(Dispatchers.Unconfined + clock + object : MotionDurationScale { override val scaleFactor = speed })
            val press = Press(scope)
            press.down(longMs = 500)
            for (ms in 0L..250L step 10) clock.sendFrame(ms * 1_000_000)
            assertEquals("$speed 倍", 0.5f, press.hold.value, 0.03f)
            scope.cancel()
        }
    }
}
