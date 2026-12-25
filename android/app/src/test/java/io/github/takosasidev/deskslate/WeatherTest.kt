// 天気のタイルの読みと、絵・昼夜・曜日の決まり。
package io.github.takosasidev.deskslate

import java.util.Locale
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class WeatherTest {
    /** PC の WeatherSky.Names と同じ 9 つ。 */
    private val names = listOf("clear", "partly", "cloudy", "fog", "drizzle", "rain", "snow", "showers", "thunder")

    @Test
    fun どの空にも絵と文があり_知らない空には無い() {
        for (n in names) {
            assertNotNull(n, WeatherLook.of(n, true))
            assertNotNull(n, WeatherLook.of(n, false))
            assertNotNull(n, WeatherLook.name(n))
        }
        assertEquals(names.size, names.map { WeatherLook.name(it) }.toSet().size)
        assertTrue(WeatherLook.of("clear", true) != WeatherLook.of("clear", false) && WeatherLook.of("rain", true) == WeatherLook.of("rain", false))
        assertNull(WeatherLook.of("sandstorm", true))
        assertNull(WeatherLook.name("sandstorm"))
    }

    @Test
    fun 形の違う項目は無い物とし_ほかは読む() {
        assertNull(DashWeather.of(null))
        assertNull(DashWeather.of(JSONObject("""{"day":true}""")))
        val w = DashWeather.of(
            JSONObject("""{"now":"mist","hi":"x","lo":3,"place":" ","hours":[{"at":"15:00","sky":"rain"},{"at":"18:00","temp":6.0},7],"days":{"a":1}}"""),
        )
        assertEquals(DashWeather("mist", true, null, 3, null, null, listOf(WeatherHour("18:00", "", 6, null)), emptyList()), w)
    }

    @Test
    fun 昼は_6_時から_17_時台まで() {
        assertEquals(listOf(false, true, true, false), listOf("05:00", "06:00", "17:00", "18:00").map { WeatherLook.daytime(it) })
    }

    @Test
    fun 曜日は端末の言葉で_読めない日付はそのまま() {
        assertEquals("土", WeatherLook.dayName("2026-12-26", Locale.JAPANESE))
        assertEquals("Sat", WeatherLook.dayName("2026-12-26", Locale.ENGLISH))
        assertEquals("2026-13-40", WeatherLook.dayName("2026-13-40", Locale.JAPANESE))
        assertEquals("26日", WeatherLook.dayName("26日", Locale.JAPANESE))
    }

    @Test
    fun wholeLinesOnly() {
        assertEquals(0, WeatherLook.lines(60f, 20f))
        assertEquals(1, WeatherLook.lines(83.9f, 20f))
        assertEquals(2, WeatherLook.lines(84f, 20f))
        assertEquals(3, WeatherLook.lines(400f, 20f))
        assertEquals(0, WeatherLook.lines(10f, 20f))
    }

    @Test
    fun forecastGrowsWithTheTile() {
        assertEquals(1f, WeatherLook.grow(40f, 60f), 0f)
        assertEquals(1.5f, WeatherLook.grow(93f, 400f), 0.001f)
        assertEquals(1.7f, WeatherLook.grow(400f, 400f), 0f)
    }
}
