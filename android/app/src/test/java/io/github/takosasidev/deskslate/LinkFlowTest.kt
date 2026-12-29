// 切れてからまた使えるまでの決まり(LinkFlow)の単体テスト: 同じ PC なら画面を残して続きから、別の PC なら捨てる、
// 操作できるのは機能の一覧が届いてから、待っていた物は「送れなかった」にする、あきらめずに間合いだけ延ばす。
package io.github.takosasidev.deskslate

import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.ImageBitmapConfig
import androidx.compose.ui.graphics.colorspace.ColorSpace
import androidx.compose.ui.graphics.colorspace.ColorSpaces
import io.github.takosasidev.deskslate.link.PcEntry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class LinkFlowTest {
    private val home = PcEntry("pc-a", "机の PC", "FP", "TOKEN")
    private val other = PcEntry("pc-b", "別の PC", "FP2", "TOKEN2")
    private val all = Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false)

    private object Art : ImageBitmap {
        override val colorSpace: ColorSpace = ColorSpaces.Srgb
        override val config = ImageBitmapConfig.Argb8888
        override val hasAlpha = true
        override val height = 1
        override val width = 1
        override fun prepareToDraw() = Unit
        override fun readPixels(buffer: IntArray, startX: Int, startY: Int, width: Int, height: Int, bufferOffset: Int, stride: Int) = Unit
    }

    /** 使っている途中の画面(どの欄にも何か入っている)。 */
    private fun inUse() = UiState(
        screen = Screen.TABS, link = Link.ON, shownPc = home, features = all, tab = Tab.MIXER,
        layout = PanelLayout(listOf(PanelPage("p1", "作業", 2, 3, emptyList()))), pageId = "p1",
        overlays = mapOf("b1" to Overlay(false, "busy", null, 0)), waiting = setOf("b4"), holding = "b2", live = mapOf("b1" to "42 %"), lit = setOf("b3"),
        blockedBanner = true, mixer = MixerState(MixerChannel(50, false), emptyList()),
        scanHistory = listOf(ScanHistoryItem(1, "EAN_13", "4900000000000", ScanState.SENDING), ScanHistoryItem(0, "EAN_13", "1", ScanState.OK)),
        photo = PhotoUiState(3, ScanState.SENDING, progress = 0.4f), dashLayout = DashLayout(emptyList()), dashData = DashData("", emptyMap()),
        dashAt = 900, trends = mapOf("t1" to Trend.EMPTY.add(floatArrayOf(1f))), dashPageId = "d1", dashMark = true, buttonArt = mapOf("m" to Art), nowPlayingArt = ArtImage(5, Art),
        nowPlaying = NowPlaying("曲", "歌手", playing = true, positionMs = 10_000, durationMs = 200_000), nowPlayingAt = 1_000,
        mediaRefused = "not_found", textSend = TextSendState(2, TextSend.TYPE, ScanState.SENDING), clip = ClipState(1, ScanState.OK, "文"),
        presetPending = "x", presetRefused = "busy",
        trail = listOf("p0"), later = listOf(ShowPage("p2")), levels = mapOf("b5" to 45), dials = mapOf("b5" to 60), dialing = true, ringing = listOf(Ring("b6", 99)),
    )

    @Test
    fun keepsTryingForeverButLessOftenAfterFiveMinutes() {
        assertEquals(2_000L, LinkFlow.retryDelay(0))
        assertEquals(2_000L, LinkFlow.retryDelay(299_999))
        assertEquals(10_000L, LinkFlow.retryDelay(300_000))
        assertEquals(10_000L, LinkFlow.retryDelay(12 * 3_600_000L))
    }

    @Test
    fun waitsForThePcWhileLostOrSearchingAtHome() {
        assertTrue(LinkFlow.waiting(LinkFlow.lost(inUse(), 4_000)))
        assertFalse(LinkFlow.waiting(inUse()))
        val searching = UiState(screen = Screen.HOME, busy = true, pcs = listOf(home))
        assertTrue(LinkFlow.waiting(searching))
        assertFalse(LinkFlow.waiting(searching.copy(busy = false))) // 「やめる」を押した後
        assertFalse(LinkFlow.waiting(searching.copy(pcs = emptyList())))
        assertFalse(LinkFlow.waiting(searching.copy(screen = Screen.PAIRING)))
    }

    @Test
    fun whenLostTheScreenStaysButNothingIsPending() {
        val before = inUse()
        val st = LinkFlow.lost(before, 4_000)
        // 残る物: 出していたタブ・ページ・並び・値・絵(見るだけ)
        assertEquals(Screen.TABS, st.screen)
        assertEquals(Link.LOST, st.link)
        assertEquals(4_000L, st.lostAt)
        assertTrue(st.busy)
        assertNull(st.message)
        assertEquals(home, st.shownPc)
        assertEquals(Tab.MIXER, st.tab)
        assertEquals("p1", st.pageId)
        assertEquals("d1", st.dashPageId)
        assertSame(before.features, st.features)
        assertSame(before.layout, st.layout)
        assertSame(before.mixer, st.mixer)
        assertSame(before.dashLayout, st.dashLayout)
        assertSame(before.dashData, st.dashData)
        assertSame(before.trends, st.trends)
        assertEquals(before.buttonArt, st.buttonArt)
        assertEquals(before.live, st.live)
        assertEquals(before.lit, st.lit)
        assertEquals(before.levels, st.levels)
        assertEquals("開いているフォルダの戻り道", before.trail, st.trail)
        // 「つながっている PC」には数えない
        assertNull(st.connectedPc)
        assertFalse(st.usable)
        // 片付く物: 押した結果・押したまま・帯・返事待ち・PC のクリップボードの文
        assertTrue(st.overlays.isEmpty())
        assertTrue(st.waiting.isEmpty())
        assertNull(st.holding)
        assertTrue("離すのを待っていた切り替え", st.later.isEmpty())
        assertTrue("動かしかけのつまみ", st.dials.isEmpty() && !st.dialing)
        assertTrue("鳴っているタイマーの帯", st.ringing.isEmpty())
        assertFalse(st.blockedBanner)
        assertNull(st.mediaRefused)
        assertNull(st.presetPending)
        assertNull(st.presetRefused)
        assertNull(st.clip)
        // 送っている途中だった物は「送れなかった」
        assertEquals(listOf(ScanState.FAILED, ScanState.OK), st.scanHistory.map { it.state })
        assertEquals(ScanState.FAILED, st.photo?.state)
        assertEquals(ScanLog.SEND_FAILED, st.photo?.reason)
        assertEquals(ScanState.FAILED, st.textSend?.state)
        // 曲の時計は切れた所で止まる(3 秒進んだ所)
        assertEquals(false, st.nowPlaying?.playing)
        assertEquals(13_000L, st.nowPlaying?.positionMs)
        assertEquals(13_000L, NowPlayingClock.position(st.nowPlaying!!, st.nowPlayingAt, 99_000))
    }

    @Test
    fun losingAgainKeepsTheFirstMoment() {
        val once = LinkFlow.lost(inUse(), 4_000).copy(message = UiText(R.string.reason_busy))
        val twice = LinkFlow.lost(LinkFlow.joined(once, home), 9_000)
        assertEquals(Link.LOST, twice.link)
        assertEquals(4_000L, twice.lostAt)
        assertTrue(twice.busy)
        assertSame(once.layout, twice.layout)
    }

    @Test
    fun losingBeforeTheFeaturesArrivedStaysOnHome() {
        val joined = LinkFlow.joined(UiState(busy = true, message = UiText(R.string.status_route_usb)), home)
        assertEquals("一覧が届くまではホームのまま", Screen.HOME, joined.screen)
        assertEquals(Link.OFF, joined.link)
        val st = LinkFlow.lost(joined, 5_000)
        assertEquals(Screen.HOME, st.screen)
        assertEquals(Link.OFF, st.link)
        assertNull(st.shownPc)
        assertTrue(st.busy)
    }

    @Test
    fun theSamePcContinuesWhereItWas() {
        val lost = LinkFlow.lost(inUse(), 4_000)
        val st = LinkFlow.joined(lost, home.copy(pcName = "新しい名前"))
        assertEquals("操作できるのは機能の一覧が届いてから", Link.LOST, st.link)
        assertEquals("新しい名前", st.shownPc?.pcName)
        assertSame(lost.layout, st.layout)
        assertSame(lost.mixer, st.mixer)
        assertSame(lost.dashData, st.dashData)
        assertEquals(lost.buttonArt, st.buttonArt)
        // PC が変わった分だけ送ってくる値は、つながるたびに空から
        assertTrue(st.live.isEmpty())
        assertTrue(st.lit.isEmpty())
        assertTrue(st.levels.isEmpty())
        assertEquals(lost.trail, st.trail)
        assertNull(st.nowPlaying)
        assertNull(st.nowPlayingArt)
        assertFalse(st.dashMark)
    }

    @Test
    fun anotherPcStartsFromNothing() {
        val st = LinkFlow.joined(LinkFlow.lost(inUse(), 4_000), other)
        assertEquals(other, st.shownPc)
        assertEquals(Link.OFF, st.link)
        assertNull(st.features)
        assertNull(st.layout)
        assertNull(st.mixer)
        assertNull(st.dashLayout)
        assertNull(st.dashData)
        assertTrue("別の PC の折れ線を混ぜない", st.trends.isEmpty())
        assertTrue(st.levels.isEmpty())
        assertTrue(st.trail.isEmpty())
        assertTrue(st.buttonArt.isEmpty())
        assertTrue("つなぐ途中", st.busy)
    }

    @Test
    fun theFeaturesListOpensTheControls() {
        val lost = LinkFlow.joined(LinkFlow.lost(inUse(), 4_000), home).copy(message = UiText(R.string.reason_busy))
        val st = LinkFlow.ready(lost, all.copy(panic = true), Tab.PAD)
        assertEquals(Link.ON, st.link)
        assertEquals(Screen.TABS, st.screen)
        assertFalse(st.busy)
        assertNull(st.message)
        assertEquals("出していたタブのまま", Tab.MIXER, st.tab)
        assertEquals(home, st.connectedPc)
        assertTrue(st.panic)
        assertFalse("非常停止の間は操作できない", st.usable)
        assertTrue(LinkFlow.ready(lost, all, null).usable)
        // 出していたタブが切られていたら、覚えている物・ダッシュボードの順
        assertEquals(Tab.DASHBOARD, LinkFlow.ready(lost, all.copy(mixer = false), Tab.PAD).tab)
        // 初めてつないだ時は、覚えているタブから
        val first = LinkFlow.ready(LinkFlow.joined(UiState(busy = true), home), all, Tab.PAD)
        assertEquals(Tab.PAD, first.tab)
        assertEquals(Screen.TABS, first.screen)
    }

    /** PC はパネルを切っている間ボタンの値を送らず、入れ直した時は、今ある値だけを送る。前の値を残すと、消えた物が残り続ける。 */
    @Test
    fun turningThePanelOffForgetsTheValuesOfButtons() {
        val on = inUse()
        val off = LinkFlow.ready(on, all.copy(panel = false), null)
        assertEquals(Triple(emptyMap<String, String>(), emptySet<String>(), emptyMap<String, Int>()), Triple(off.live, off.lit, off.levels))
        val still = LinkFlow.ready(on, all.copy(mixer = false), null)
        assertEquals(Triple(on.live, on.lit, on.levels), Triple(still.live, still.lit, still.levels))
    }

    /** 鳴っている間に PC がパネルを切ると、止まったことを知らせる値も来なくなるので、帯もここで消す。 */
    @Test
    fun turningThePanelOffEndsTheTimerBand() {
        val on = inUse()
        assertEquals(on.ringing, LinkFlow.ready(on, all.copy(mixer = false), null).ringing)
        assertTrue(LinkFlow.ready(on, all.copy(panel = false), null).ringing.isEmpty())
    }

    @Test
    fun leavingClearsEverythingOfThePc() {
        val st = LinkFlow.cleared(inUse())
        assertEquals(Screen.HOME, st.screen)
        assertEquals(Link.OFF, st.link)
        assertNull(st.shownPc)
        assertNull(st.features)
        assertNull(st.tab)
        assertNull(st.layout)
        assertNull(st.mixer)
        assertNull(st.dashLayout)
        assertNull(st.nowPlaying)
        assertTrue(st.live.isEmpty())
        assertTrue(st.buttonArt.isEmpty())
        // 端末の物は残す: 読み取りの履歴、次に開くページ
        assertEquals(2, st.scanHistory.size)
        assertEquals("p1", st.pageId)
        assertEquals("d1", st.dashPageId)
    }

    // 曲の小窓: つながっている間のパネルとダッシュボードだけ(非常停止の間も見られる)。ミキサーの小窓はミキサーのタブだけ
    @Test
    fun songSheetStaysOnlyWhereTheSongIsShown() {
        val mixer = MixerState(MixerChannel(50, false), emptyList())
        for (tab in listOf(Tab.PANEL, Tab.DASHBOARD)) {
            assertTrue(sheetAllowed(Sheet.SONG, UiState(link = Link.ON, tab = tab)))
            assertTrue(sheetAllowed(Sheet.SONG, UiState(link = Link.ON, tab = tab, panic = true)))
            assertFalse(sheetAllowed(Sheet.SONG, UiState(link = Link.LOST, tab = tab)))
            assertFalse(sheetAllowed(Sheet.OUTPUT, UiState(link = Link.ON, tab = tab, mixer = mixer)))
        }
        assertFalse(sheetAllowed(Sheet.SONG, UiState(link = Link.ON, tab = Tab.MIXER, mixer = mixer)))
        assertTrue(sheetAllowed(Sheet.TILE, UiState(link = Link.ON, tab = Tab.DASHBOARD)))
        assertFalse(sheetAllowed(Sheet.TILE, UiState(link = Link.ON, tab = Tab.PANEL)))
        assertFalse(sheetAllowed(Sheet.TILE, UiState(link = Link.LOST, tab = Tab.DASHBOARD)))
    }

    // 開いた後に知らせが来たら、ダッシュボードの上の小窓は閉じる(地震の帯と読み上げを隠さない)。知らせで切り替わらないタブの物はそのまま
    @Test
    fun anAlertClosesTheSheetsOverTheDashboard() {
        val st = UiState(link = Link.ON, tab = Tab.DASHBOARD, alertAt = 5)
        for (sheet in listOf(Sheet.SONG, Sheet.TILE)) {
            assertTrue(sheetAllowed(sheet, st, seen = 5))
            assertFalse(sheetAllowed(sheet, st.copy(alertAt = 9), seen = 5))
        }
        assertTrue(sheetAllowed(Sheet.SONG, st.copy(tab = Tab.PANEL, alertAt = 9), seen = 5))
    }
}
