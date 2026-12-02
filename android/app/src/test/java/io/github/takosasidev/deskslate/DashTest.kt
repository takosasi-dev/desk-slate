// ダッシュボード(T3)の単体テスト: DashLayout・DashData・DashAlert の読み(PC の Messages.cs の camelCase の形)、ずらしの順、
// 知らせでの切り替えと印、升目への詰め方、地震の帯と「閉じる」、5 秒届かない判定、ISO 8601 の読み、種類ごとの見せる値。
package io.github.takosasidev.deskslate

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.net.ProtocolException

class DashTest {
    private fun b(s: String) = s.toByteArray(Charsets.UTF_8)

    private val layoutJson = """
        {"pages":[
          {"id":"p1","name":"いつもの","tiles":[
            {"id":"c","kind":"clock","title":"時計"},
            {"id":"cpu","kind":"cpu","title":"CPU"},
            {"id":"d","kind":"disk","title":"ディスク C:","unit":"%"},
            {"id":"w","kind":"weather","title":"知らない種類"}]},
          {"id":"p2","name":"監視","tiles":[
            {"id":"m1","kind":"monitor","title":"借りたサーバ SSH"},
            {"id":"qb","kind":"quakeBanner","title":""},
            {"id":"ql","kind":"quakeList","title":"直近の地震"}]}]}
    """.trimIndent()

    private val layout = DashLayout.parse(b(layoutJson))

    private fun shouldThrow(json: String, parse: (ByteArray) -> Any) {
        try {
            parse(b(json))
            fail(json)
        } catch (_: ProtocolException) {
        }
    }

    // ---- 読み ----

    @Test
    fun typeNumbersMatchSpec() {
        assertEquals(0x70, DsType.DASH_LAYOUT)
        assertEquals(0x71, DsType.DASH_DATA)
        assertEquals(0x72, DsType.DASH_ALERT)
    }

    @Test
    fun layoutKeepsOrderUnknownKindsAndOptionalUnit() {
        assertEquals(listOf("p1", "p2"), layout.pages.map { it.id })
        assertEquals(DashTileDef("d", "disk", "ディスク C:", "%"), layout.pages[0].tiles[2])
        assertEquals(DashTileDef("cpu", "cpu", "CPU", null), layout.pages[0].tiles[1])
        // 知らない kind も捨てない
        assertEquals("weather", layout.pages[0].tiles[3].kind)
        assertEquals("p2", layout.pageOf("ql")?.id)
        assertNull(layout.pageOf("nothing"))
        // title が無ければ空
        assertEquals("", DashLayout.parse(b("""{"pages":[{"id":"p","name":"n","tiles":[{"id":"t","kind":"cpu"}]}]}""")).pages[0].tiles[0].title)
    }

    @Test
    fun brokenLayoutIsProtocolException() {
        listOf(
            """{}""",
            """{"pages":[{"id":"p","name":"n"}]}""",
            """{"pages":[{"id":"p","name":"n","tiles":[{"kind":"cpu","title":"x"}]}]}""",
            "not json",
        ).forEach { shouldThrow(it, DashLayout::parse) }
    }

    @Test
    fun dataReadsLenientlyPerTile() {
        val d = DashData.parse(
            b(
                """{"at":"2026-11-25T21:04:05+09:00","tiles":{
                  "cpu":{"state":"ok","value":23.4},
                  "m":{"state":"bad","text":"異常\nrefused","since":"2026-11-25T20:00:00+09:00"},
                  "odd":{"state":"glowing","value":"12","text":null},
                  "nostate":{"value":1},
                  "junk":5}}""",
            ),
        )
        assertEquals("2026-11-25T21:04:05+09:00", d.at)
        assertEquals(DashTileValue("ok", 23.4, null, null), d.tiles["cpu"])
        assertEquals(DashTileValue("bad", null, "異常\nrefused", "2026-11-25T20:00:00+09:00"), d.tiles["m"])
        // 知らない state は文字のまま、形の違う値は無いものとする
        assertEquals(DashTileValue("glowing", null, null, null), d.tiles["odd"])
        assertNull(DashState.of(d.tiles["odd"]!!.state))
        assertEquals("unknown", d.tiles["nostate"]!!.state)
        assertFalse(d.tiles.containsKey("junk"))
    }

    @Test
    fun dataWithoutTilesIsProtocolException() {
        shouldThrow("""{"at":"x"}""", DashData::parse)
        shouldThrow("""{"tiles":[]}""", DashData::parse)
    }

    @Test
    fun alertReads() {
        assertEquals(DashAlert("m1", "monitor", "異常"), DashAlert.parse(b("""{"tileId":"m1","kind":"monitor","text":"異常"}""")))
        assertEquals(DashAlert("qb", "quake", ""), DashAlert.parse(b("""{"tileId":"qb","kind":"quake"}""")))
        shouldThrow("""{"kind":"quake","text":"x"}""", DashAlert::parse)
    }

    @Test
    fun statesMapToTheFive() {
        assertEquals(
            listOf(DashState.OK, DashState.WARN, DashState.BAD, DashState.UNKNOWN, DashState.UNAVAILABLE, null, null),
            listOf("ok", "warn", "bad", "unknown", "unavailable", "OK", null).map { DashState.of(it) },
        )
    }

    // ---- ずらし(D-19) ----

    @Test
    fun driftGoesUpDownLeftRightAndRepeats() {
        assertEquals(0 to 0, Drift.offset(0))
        assertEquals(
            listOf(0 to -2, 0 to 2, -2 to 0, 2 to 0, 0 to -2, 0 to 2, -2 to 0, 2 to 0),
            (1L..8L).map { Drift.offset(it) },
        )
        assertEquals(60_000L, Drift.PERIOD_MS)
    }

    // ---- 知らせ(FR-21) ----

    private val all = Tab.entries.toList()
    private val alert = DashAlert("ql", "quake", "緊急地震速報(警報)")

    @Test
    fun autoSwitchGoesToThePageOfTheTile() {
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p2", false), DashAlerts.decide(layout, alert, true, all, Tab.PANEL, "p1", false))
        // 印が付いていても、切り替えたら消える
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p2", false), DashAlerts.decide(layout, alert, true, all, Tab.MIXER, "p1", true))
    }

    @Test
    fun autoSwitchWithUnknownTileKeepsThePage() {
        val o = DashAlerts.decide(layout, DashAlert("gone", "monitor", ""), true, all, Tab.PANEL, "p1", false)
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p1", false), o)
        assertEquals(AlertOutcome(Tab.DASHBOARD, null, false), DashAlerts.decide(null, alert, true, all, Tab.PANEL, null, false))
    }

    @Test
    fun offOnlyMarksWhenNotLookingAtTheDashboard() {
        assertEquals(AlertOutcome(Tab.PANEL, "p1", true), DashAlerts.decide(layout, alert, false, all, Tab.PANEL, "p1", false))
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p1", false), DashAlerts.decide(layout, alert, false, all, Tab.DASHBOARD, "p1", false))
        // 付いた印は残す
        assertEquals(AlertOutcome(Tab.SCAN, "p1", true), DashAlerts.decide(layout, alert, false, all, Tab.SCAN, "p1", true))
    }

    @Test
    fun noDashboardTabChangesNothing() {
        val visible = listOf(Tab.PANEL, Tab.MIXER)
        assertEquals(AlertOutcome(Tab.PANEL, "p1", false), DashAlerts.decide(layout, alert, true, visible, Tab.PANEL, "p1", false))
        assertEquals(AlertOutcome(Tab.PANEL, "p1", false), DashAlerts.decide(layout, alert, false, visible, Tab.PANEL, "p1", false))
    }

    // ---- ページと升目 ----

    @Test
    fun pagesStepAndSurviveNewLayout() {
        assertEquals("p2", DashPages.step(layout, "p1", 1))
        assertEquals("p2", DashPages.step(layout, "p2", 1))
        assertEquals("p1", DashPages.step(layout, null, -1))
        assertNull(DashPages.step(null, "p1", 1))
        assertEquals("p2", DashPages.afterLayout(layout, "p2"))
        assertEquals("p1", DashPages.afterLayout(layout, "gone"))
        assertNull(DashPages.afterLayout(DashLayout(emptyList()), "p1"))
    }

    @Test
    fun columnsKeepTilesAtLeastTheMinimumWidth() {
        assertEquals(1, DashGrid.columns(100f))
        assertEquals(1, DashGrid.columns(455f))
        assertEquals(2, DashGrid.columns(456f)) // 220 * 2 + 16
        assertEquals(4, DashGrid.columns(1100f))
        assertTrue(DashGrid.MIN_TILE_DP >= 160f) // 画面設計書 §4.4 の下限
    }

    private fun t(id: String, kind: String) = DashTileDef(id, kind, id, null)

    @Test
    fun rowsPackInOrderAndSkipTheBanner() {
        val tiles = listOf(t("a", "cpu"), t("m", "monitor"), t("q", "quakeList"), t("b", "memory"), t("qb", "quakeBanner"), t("c", "disk"))
        assertEquals(listOf(listOf("a", "m"), listOf("q", "b"), listOf("c")), DashGrid.rows(tiles, 4).map { r -> r.map { it.id } })
        // 1 列なら全部 1 つずつ(広いタイルも列の数に縮める)
        assertEquals(listOf(listOf("a"), listOf("m"), listOf("q"), listOf("b"), listOf("c")), DashGrid.rows(tiles, 1).map { r -> r.map { it.id } })
        assertEquals(2, DashGrid.span("quakeList", 2))
        assertTrue(DashGrid.rows(listOf(t("qb", "quakeBanner")), 3).isEmpty())
    }

    // ---- 地震の帯 ----

    private fun data(vararg tiles: Pair<String, DashTileValue>) = DashData("2026-11-25T21:04:05+09:00", mapOf(*tiles))

    @Test
    fun bannerShowsWhileBadAndCanBeClosedUntilTheTextChanges() {
        val warn = "緊急地震速報(警報) 21:04 宗谷地方北部 参考の情報です"
        val b = QuakeBannerView.current(layout, data("qb" to DashTileValue("bad", null, warn, null)))
        assertEquals(QuakeBannerView("qb", warn), b)
        assertNull(QuakeBannerView.current(layout, data("qb" to DashTileValue("ok", null, null, null))))
        assertNull(QuakeBannerView.current(layout, null))
        // 閉じたら同じ文の間は出さない。取消で文が変われば、また出す
        assertNull(QuakeBannerView.shown(b, b!!.key))
        val cancel = QuakeBannerView.current(layout, data("qb" to DashTileValue("bad", null, "緊急地震速報(警報)は取り消されました", null)))
        assertEquals(cancel, QuakeBannerView.shown(cancel, b.key))
    }

    // ---- 5 秒届かない ----

    @Test
    fun staleAfterFiveSecondsOfSilence() {
        assertFalse(DashStale.stale(0, 99_999))
        assertFalse(DashStale.stale(10_000, 14_999))
        assertTrue(DashStale.stale(10_000, 15_000))
    }

    // ---- 時刻 ----

    @Test
    fun isoTimeReadsOffsetsFractionsAndZ() {
        val utc = 1_795_482_000_000L // 2026-11-24T01:00:00Z
        assertEquals(utc, IsoTime.epochMs("2026-11-24T10:00:00+09:00"))
        assertEquals(utc, IsoTime.epochMs("2026-11-24T10:00:00.1234567+09:00"))
        assertEquals(utc, IsoTime.epochMs("2026-11-24T01:00:00Z"))
        assertEquals(utc, IsoTime.epochMs("2026-11-23T20:00:00-0500"))
        assertNull(IsoTime.epochMs("yesterday"))
        assertNull(IsoTime.epochMs(null))
        assertEquals("11/24 09:15", IsoTime.monthDayTime("2026-11-24T09:15:42.5+09:00"))
    }

    @Test
    fun elapsedSplitsIntoDaysHoursMinutes() {
        val a = IsoTime.epochMs("2026-11-25T21:04:05+09:00")!!
        val s = IsoTime.epochMs("2026-11-25T18:24:00+09:00")!!
        assertEquals(Elapsed(0, 2, 40), Elapsed.of(a - s))
        assertEquals(Elapsed(1, 3, 0), Elapsed.of(27 * 3_600_000L))
        assertEquals(Elapsed(0, 0, 0), Elapsed.of(-5_000))
    }

    // ---- 見せる値 ----

    private fun face(kind: String, v: DashTileValue?, unit: String? = null) = DashFormat.face(DashTileDef("x", kind, "x", unit), v)

    @Test
    fun percentTilesShowWholeNumberAndMeter() {
        assertEquals(TileFace("23", "%", emptyList(), 0.234f), face("cpu", DashTileValue("ok", 23.4, null, null)))
        assertEquals(TileFace("41", "%", listOf("120 GB 空き"), 0.41f), face("disk", DashTileValue("warn", 41.0, "120 GB 空き", null)))
        assertEquals(TileFace("62", "%", listOf("12.3 / 32.0 GB"), 0.62f), face("memory", DashTileValue("ok", 62.0, "12.3 / 32.0 GB", null)))
        // 値の無いタイルを消さずに「—」(FR-17)
        assertEquals(TileFace("—", "%", emptyList(), null), face("gpu", null))
    }

    @Test
    fun sensorsNetMonitorAndUnknownKinds() {
        assertEquals(TileFace("52", "℃", emptyList(), null), face("cpuTemp", DashTileValue("ok", 52.0, null, null)))
        assertEquals(TileFace("820", "rpm", emptyList(), null), face("fan", DashTileValue("ok", 820.0, null, null)))
        assertEquals(TileFace(null, null, listOf("↑ 1.2 MB/s", "↓ 3.4 MB/s"), null), face("net", DashTileValue("ok", null, "↑ 1.2 MB/s ↓ 3.4 MB/s", null)))
        assertEquals(TileFace(null, null, listOf("異常", "refused"), null), face("monitor", DashTileValue("bad", null, "異常\nrefused", null)))
        assertEquals(TileFace("1.5", "lx", listOf("窓際"), null), face("lux", DashTileValue("ok", 1.5, "窓際", null), unit = "lx"))
        assertEquals(TileFace("—", null, emptyList(), null), face("lux", DashTileValue("ok", null, null, null)))
    }
}
