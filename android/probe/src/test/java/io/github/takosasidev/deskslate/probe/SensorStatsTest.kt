// SensorStats の単体テスト(届いた回数と、最初・最後・最小・中央・最大の書き方)。
package io.github.takosasidev.deskslate.probe

import org.junit.Assert.assertEquals
import org.junit.Test

class SensorStatsTest {
    @Test
    fun `届いた値をまとめる`() {
        assertEquals("明るさ: 1 回も届かない", SensorStats.line("明るさ", "lx", emptyList()))
        assertEquals(
            "明るさ: 3 回届いた。最初 120.0、最後 90.5、最小 90.5、中央 120.0、最大 300.0 lx",
            SensorStats.line("明るさ", "lx", listOf(120f, 300f, 90.5f)),
        )
    }
}
