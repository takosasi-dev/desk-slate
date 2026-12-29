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

    /** 押して話すの途中の知らせは、印だけ付け(タブを替えると、押しているのが切れる)、離したら開く。離した後の知らせは、すぐ開く。 */
    @Test
    fun anAlertOnlyMarksWhileAButtonIsHeld() {
        val free = UiState(features = Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false), tab = Tab.PANEL, dashLayout = layout, dashPageId = "p1")
        fun UiState.look() = AlertOutcome(tab, dashPageId, dashMark)
        val held = free.copy(holding = "talk").onDashAlert(alert)
        assertEquals(AlertOutcome(Tab.PANEL, "p1", true), held.look())
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p2", false), held.released().look())
        assertEquals(AlertOutcome(Tab.DASHBOARD, "p2", false), free.onDashAlert(alert).look())
    }

    @Test
    fun noDashboardTabChangesNothing() {
        val visible = listOf(Tab.PANEL, Tab.MIXER)
        assertEquals(AlertOutcome(Tab.PANEL, "p1", false), DashAlerts.decide(layout, alert, true, visible, Tab.PANEL, "p1", false))
        assertEquals(AlertOutcome(Tab.PANEL, "p1", false), DashAlerts.decide(layout, alert, false, visible, Tab.PANEL, "p1", false))
    }

    // ---- ページと升目 ----

    @Test
    fun pageSurvivesNewLayout() {
        assertEquals("p2", DashPages.afterLayout(layout, "p2"))
        assertEquals("p1", DashPages.afterLayout(layout, "gone"))
        assertNull(DashPages.afterLayout(DashLayout(emptyList()), "p1"))
    }

    // ---- 升目(PC の下見と同じ例 docs/test-vectors/dash-packing.json) ----

    private val packing = org.json.JSONObject(java.io.File("../../docs/test-vectors/dash-packing.json").readText())

    private fun tilesOf(c: org.json.JSONObject): List<DashTileDef> = c.getJSONArray("tiles").let { a ->
        (0 until a.length()).map { i -> a.getJSONObject(i).let { DashTileDef("t$i", it.getString("kind"), "", null, it.opt("size") as? String) } }
    }

    @Test
    fun placingMatchesTheSharedVectors() {
        val cases = packing.getJSONArray("place")
        assertTrue(cases.length() >= 20)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val name = c.getString("name")
            val want = c.getJSONArray("cells").let { a ->
                (0 until a.length()).map { k -> a.optJSONArray(k)?.let { DashCell(it.getInt(0), it.getInt(1), it.getInt(2), it.getInt(3)) } }
            }
            val got = DashGrid.place(tilesOf(c), c.getInt("cols"))
            assertEquals(name, want, got.cells)
            assertEquals(name, c.getInt("rows"), got.rows)
        }
    }

    @Test
    fun columnsMatchTheSharedVectors() {
        val cases = packing.getJSONArray("choose")
        assertTrue(cases.length() >= 20)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            assertEquals(c.getString("name"), c.getInt("cols"), DashGrid.columns(tilesOf(c), c.getInt("width"), c.getInt("height")))
        }
    }

    @Test
    fun tileSizeIsReadAndUnknownOnesFallBackToTheKind() {
        val l = DashLayout.parse(
            """{"pages":[{"id":"p","name":"P","tiles":[{"id":"a","kind":"cpu","title":"","size":"large"},{"id":"b","kind":"media","title":"","size":"huge"},{"id":"c","kind":"cpu","title":"","size":3}]}]}""".toByteArray(),
        )
        assertEquals(listOf("large", "huge", null), l.pages[0].tiles.map { it.size })
        assertEquals(listOf(2 to 2, 2 to 1, 1 to 1), l.pages[0].tiles.map { DashGrid.span(it.kind, it.size) })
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

    @Test
    fun onlyAnEmptyUnknownTileIsStillChecking() {
        assertTrue(DashFormat.waiting(DashTileValue("unknown", null, null, null)))
        assertTrue(DashFormat.waiting(DashTileValue("unknown", null, " ", null)))
        assertFalse("外部タイルは unknown でも値を持てる", DashFormat.waiting(DashTileValue("unknown", 3.0, null, null)))
        assertFalse(DashFormat.waiting(DashTileValue("unknown", null, "数え直しています", null)))
        assertFalse(DashFormat.waiting(DashTileValue("ok", null, null, null)))
        assertFalse(DashFormat.waiting(null))
    }

    // ---- 折れ線の元(直近 3 分) ----

    private val flowing = DashLayout(
        listOf(
            DashPageDef(
                "p", "n",
                listOf(
                    DashTileDef("c", DashKind.CPU, "CPU", "%"), DashTileDef("n", DashKind.NET, "通信", null),
                    DashTileDef("m", DashKind.MEMORY, "メモリ", "%"),
                ),
            ),
        ),
    )

    private fun sample(cpu: Double?, net: String?) = DashData(
        null,
        mapOf(
            "c" to DashTileValue(if (cpu == null) "unavailable" else "ok", cpu, null, null),
            "n" to DashTileValue("ok", null, net, null),
            "m" to DashTileValue("ok", 40.0, "12.3 / 31.9 GB", null),
        ),
    )

    @Test
    fun trendsKeepOnlyFlowingValuesForThreeMinutes() {
        var t = Trends.push(emptyMap(), sample(10.0, "↑ 1.2 MB/s ↓ 34.5 KB/s"), flowing, 0)
        // メモリのような、ほとんど動かない値は持たない
        assertEquals(setOf("c", "n"), t.keys)
        assertEquals(10f, t["c"]!!.recent.single(), 0f)
        assertEquals(1_234_500f, t["n"]!!.recent.single(), 1f)
        // 取れない値は空ける(前の値を引きのばさない)
        t = Trends.push(t, sample(null, null), flowing, 0)
        assertTrue(t["c"]!!.recent[1].isNaN() && t["n"]!!.recent[1].isNaN())
        repeat(Trends.KEEP + 5) { i -> t = Trends.push(t, sample(i.toDouble(), null), flowing, 0) }
        assertEquals(Trends.KEEP, t["c"]!!.recent.size)
        assertEquals((Trends.KEEP + 4).toFloat(), t["c"]!!.recent.last(), 0f)
        assertEquals(5f, t["c"]!!.recent.first(), 0f)
        // 並びから消えたタイルは捨てる
        assertTrue(Trends.push(t, sample(1.0, null), DashLayout(emptyList()), 0).isEmpty())
    }

    @Test
    fun trendsLeaveTheLostSecondsEmpty() {
        val t = Trends.push(emptyMap(), sample(10.0, null), flowing, 0)
        val later = Trends.push(t, sample(20.0, null), flowing, 3)["c"]!!.recent
        assertEquals(5, later.size)
        assertTrue(later.slice(1..3).all { it.isNaN() })
        assertEquals(20f, later.last(), 0f)
        // 3 分より長く切れていたら、前の値は流れ去っている
        val gone = Trends.push(t, sample(20.0, null), flowing, 100_000)["c"]!!.recent
        assertEquals(Trends.KEEP, gone.size)
        assertEquals(1, gone.count { !it.isNaN() })
        // 初めての値の前は空けない
        assertEquals(1, Trends.push(emptyMap(), sample(1.0, null), flowing, 50)["c"]!!.recent.size)

        assertEquals(0, Trends.missed(0, 99_000))
        assertEquals(0, Trends.missed(1_000, 5_900))
        assertEquals(4, Trends.missed(1_000, 6_000))
        assertEquals(1_800, Trends.missed(1_000, 9_999_000)) // 30 分より前は要らない
    }

    // 端末が深く眠っている間、画面の時計(uptime)は進まない。その間も空きに数える
    @Test
    fun trendsCountTheTimeTheTabletSlept() {
        var st = Trends.arrived(UiState(dashLayout = flowing), sample(10.0, null), up = 1_000, real = 1_000)
        st = Trends.arrived(st, sample(20.0, null), up = 2_000, real = 2_000)
        assertEquals(listOf(10f, 20f), st.trends["c"]!!.recent.toList())
        st = Trends.arrived(st, sample(30.0, null), up = 3_000, real = 8 * 3_600_000L)
        assertEquals(1, st.trends["c"]!!.recent.count { !it.isNaN() })
        assertEquals(3_000, st.dashAt)
        assertEquals(30.0, st.dashData!!.tiles["c"]!!.value!!, 0.0)
        assertEquals(0, LinkFlow.cleared(st).trendAt)
    }

    @Test
    fun trendsAlsoKeepThirtyMinutesInTenSecondSteps() {
        var t = Trend.EMPTY
        // 10 秒そろうまでは足さない。取れなかった秒は平均に入れない
        t = t.add(floatArrayOf(10f, Float.NaN, 20f, 90f, 0f, 10f, 10f, 10f, 10f))
        assertEquals(0, t.mean.size)
        t = t.add(floatArrayOf(20f, 50f))
        assertEquals(listOf(1, 1, 1), listOf(t.mean.size, t.low.size, t.high.size))
        assertEquals(20f, t.mean[0], 0.001f) // 180 / 9
        assertEquals(0f to 90f, t.low[0] to t.high[0])
        // 10 秒ずっと取れなければ空ける。切れていた間も同じ(まとめて足しても、1 つずつと同じ)
        val gap = FloatArray(25) { Float.NaN } + 7f
        val once = t.add(gap)
        val slow = gap.fold(t) { a, v -> a.add(floatArrayOf(v)) }
        assertEquals(once.mean.toList(), slow.mean.toList())
        assertEquals(once.recent.toList(), slow.recent.toList())
        assertEquals(3, once.mean.size)
        assertEquals(50f, once.mean[1], 0f)
        assertTrue(once.mean[2].isNaN() && once.low[2].isNaN() && once.high[2].isNaN())
        // 30 分まで
        val full = t.add(FloatArray(4_000) { 1f })
        assertEquals(listOf(180, 180, 180, 180), listOf(full.recent.size, full.mean.size, full.low.size, full.high.size))
        assertEquals(1f, full.high.max(), 0f)
        assertEquals(1f, full.view(long = true).stats()!!.second, 0f)
    }

    @Test
    fun trendViewFindsThePointUnderTheFinger() {
        val view = TrendView(floatArrayOf(5f, Float.NaN, 25f), floatArrayOf(1f, Float.NaN, 20f), floatArrayOf(9f, Float.NaN, 40f), 10)
        assertEquals(2, view.at(1f))
        assertEquals(2, view.at(9f)) // はみ出した指は端
        assertEquals(0, view.at(1f - 2f / 179f))
        assertNull(view.at(0.5f)) // まだ値の無い左の空き
        assertEquals(20, view.ago(0))
        assertEquals(0, view.ago(2))
        assertEquals(Triple(1f, 15f, 40f), view.stats())
        assertNull(TrendView(floatArrayOf(Float.NaN), floatArrayOf(Float.NaN), floatArrayOf(Float.NaN), 1).stats())
        assertNull(Trend.EMPTY.view(long = true).stats())
    }

    @Test
    fun chartAmountsUseTheSameUnitsAsTheTile() {
        assertEquals("34 %", DashFormat.amount(DashKind.CPU, "%", 34.4f))
        assertEquals("1200 rpm", DashFormat.amount(DashKind.FAN, "rpm", 1_200f))
        assertEquals("1.2 MB/s", DashFormat.amount(DashKind.NET, null, 1_234_500f))
        assertEquals("34.5 KB/s", DashFormat.amount(DashKind.NET, null, 34_500f))
    }

    @Test
    fun trendScaleGrowsOnlyWhenTheValuesDo() {
        assertEquals(100f, Trends.top(DashKind.CPU, floatArrayOf(3f, Float.NaN)), 0f)
        assertEquals(1_000_000f, Trends.top(DashKind.NET, floatArrayOf(Float.NaN)), 0f)
        assertEquals(5_000_000f, Trends.top(DashKind.NET, floatArrayOf(5_000_000f, 1f)), 0f)
    }

    // ---- 地震の一覧の行 ----

    @Test
    fun quakeLineIsSplitOrLeftAsItIs() {
        assertEquals(QuakeRow("11/25 21:04", "宮古島近海", "4.0", "1"), QuakeRow.parse("11/25 21:04 宮古島近海 M4.0 最大震度 1"))
        // 場所に空白や M があっても、後ろから決まる
        assertEquals(QuakeRow("—", "M 7 ビル 近く", "—", "—"), QuakeRow.parse("— M 7 ビル 近く M— 最大震度 —"))
        assertEquals(listOf(0, 0, 1, 2, 3, 3, 4, 4, 4, 0), listOf("1", "2", "3", "4", "5弱", "5強", "6弱", "6強", "7", "—").map { QuakeRow("", "", "", it).level })
        // 文だけの行は分けない
        assertNull(QuakeRow.parse("地震情報はまだありません"))
        assertNull(QuakeRow.parse("11/25 21:04 宮古島近海"))
    }
}
