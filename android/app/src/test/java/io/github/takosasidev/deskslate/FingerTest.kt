// 画面に指が触れている間の決まりを、本物の MainActivity と Connector の上で触って確かめる(窓も端末も使わない。線の代わりに、送った枠を溜める物を差す):
// どこに触れていても、離すまで画面を替えない(最後の値と、押した 1 回を送ってから替わる)。真ん中のあるつまみは、軽く押したら手元の値を忘れる。
package io.github.takosasidev.deskslate

import android.os.Looper
import android.view.MotionEvent
import androidx.compose.foundation.pager.PagerState
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.semantics.SemanticsNode
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.semantics.getOrNull
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.hasContentDescription
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.test.performTextReplacement
import androidx.lifecycle.Lifecycle
import io.github.takosasidev.deskslate.link.Frame
import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.LinkSocket
import io.github.takosasidev.deskslate.link.MessageType
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowSystemClock
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.io.OutputStream
import java.io.PipedInputStream
import java.io.PipedOutputStream
import java.net.Socket
import java.time.Duration
import java.util.concurrent.ExecutorService
import javax.net.ssl.HandshakeCompletedListener
import javax.net.ssl.SSLSession
import javax.net.ssl.SSLSocket
import kotlin.concurrent.thread

/** 線の代わり: 送った物は [out] に溜まり、届く物は [from] から出る。 */
private class FakeTls(private val out: OutputStream, private val from: InputStream) : SSLSocket() {
    override fun getInputStream(): InputStream = from
    override fun getOutputStream(): OutputStream = out
    override fun close() = Unit
    override fun getSupportedCipherSuites(): Array<String> = arrayOf()
    override fun getEnabledCipherSuites(): Array<String> = arrayOf()
    override fun setEnabledCipherSuites(suites: Array<String>) = Unit
    override fun getSupportedProtocols(): Array<String> = arrayOf()
    override fun getEnabledProtocols(): Array<String> = arrayOf()
    override fun setEnabledProtocols(protocols: Array<String>) = Unit
    override fun getSession(): SSLSession = throw UnsupportedOperationException()
    override fun addHandshakeCompletedListener(listener: HandshakeCompletedListener) = Unit
    override fun removeHandshakeCompletedListener(listener: HandshakeCompletedListener) = Unit
    override fun startHandshake() = Unit
    override fun setUseClientMode(mode: Boolean) = Unit
    override fun getUseClientMode(): Boolean = true
    override fun setNeedClientAuth(need: Boolean) = Unit
    override fun getNeedClientAuth(): Boolean = false
    override fun setWantClientAuth(want: Boolean) = Unit
    override fun getWantClientAuth(): Boolean = false
    override fun setEnableSessionCreation(flag: Boolean) = Unit
    override fun getEnableSessionCreation(): Boolean = false
}

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = TABLET)
class FingerTest {
    @get:Rule
    val compose = createAndroidComposeRule<MainActivity>()

    private val connector: Connector get() = Connector.get(compose.activity)
    private val out = ByteArrayOutputStream()
    private var line: LinkSocket? = null

    private fun slot(name: String) = Connector::class.java.getDeclaredField(name).apply { isAccessible = true }

    @Suppress("UNCHECKED_CAST")
    private val state: MutableState<UiState> get() = slot("ui\$delegate").get(connector) as MutableState<UiState>

    /** [ui] を出し、つながっている事にする: 送った枠は [out] に溜まる。 */
    private fun show(ui: UiState) {
        compose.mainClock.autoAdvance = false
        set { ui }
        step(500)
        compose.runOnUiThread {
            line = socket(ByteArrayInputStream(ByteArray(0)))
            slot("socket").set(connector, line)
            slot("authed").setBoolean(connector, true)
            slot("mixerPc").set(connector, Samples.MIXER)
        }
    }

    private fun socket(from: InputStream): LinkSocket =
        LinkSocket::class.java.getDeclaredConstructor(Socket::class.java, SSLSocket::class.java, ByteArray::class.java, Int::class.javaPrimitiveType)
            .apply { isAccessible = true }.newInstance(Socket(), FakeTls(out, from), ByteArray(1), 10_000_000)

    private var feed: PipedOutputStream? = null
    private var session: Thread? = null

    /** [ui] の画面のまま切れた所から、本物の受信の流れ(runSession)でつなぎ直す。返す物で枠を流す(画面に届くまで待つ)。 */
    private fun wire(ui: UiState): (Int, String) -> Unit {
        val to = PipedOutputStream().also { feed = it }
        val sock = socket(PipedInputStream(to, 64 * 1024))
        val pc = Samples.PC.copy(fingerprint = sock.fingerprint)
        show(ui.copy(link = Link.LOST, shownPc = pc))
        val opened = Class.forName(Connector::class.java.name + "\$Opened").declaredConstructors.single { it.parameterCount == 3 }.apply { isAccessible = true }.newInstance(sock, null, 0)
        val run = Connector::class.java.declaredMethods.single { it.name == "runSession" }.apply { isAccessible = true }
        val owner = connector // 画面のスレッドでしか引けない
        val gen = slot("gen").getInt(owner)
        session = thread { run.invoke(owner, gen, opened, listOf(pc)) }
        FrameCodec.write(to, MessageType.HELLO_ACK, """{"ok":true,"pcInstanceId":"${pc.pcInstanceId}","pcName":"${pc.pcName}","appVersion":"0","touchEnabled":false}""".toByteArray())
        var n = 0
        fun send(type: Int, json: String) {
            FrameCodec.write(to, type, json.toByteArray())
            FrameCodec.write(to, DsType.BUTTON_LIVE, """{"values":{"mark":"${++n}"}}""".toByteArray()) // 届いた順に読むので、これが見えれば前の物も済んでいる
            to.flush()
            val end = System.nanoTime() + 10_000_000_000
            while (connector.ui.live["mark"] != "$n" && System.nanoTime() < end) {
                Thread.sleep(5)
                shadowOf(Looper.getMainLooper()).idle()
            }
            assertEquals("届いた", "$n", connector.ui.live["mark"])
        }
        send(DsType.FEATURES, """{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false}""")
        return ::send
    }

    @After
    fun forget() {
        feed?.close()
        session?.join(10_000)
        shadowOf(Looper.getMainLooper()).idle()
        compose.runOnUiThread { // Connector は試験をまたいで 1 つ
            slot("socket").set(connector, null)
            slot("authed").setBoolean(connector, false)
            slot("mixerPc").set(connector, null)
            Connector::class.java.getDeclaredMethod("settle", UiState::class.java).apply { isAccessible = true }.invoke(connector, UiState()) // 結果待ちも片付ける
        }
    }

    private fun frames(type: Int): List<Frame> {
        val box = LinkSocket::class.java.getDeclaredField("outbox").apply { isAccessible = true }.get(line) as ExecutorService
        box.submit {}.get()
        val input = ByteArrayInputStream(out.toByteArray())
        return generateSequence { FrameCodec.read(input) }.filter { it.type == type }.toList()
    }

    private fun volumes(type: Int) = frames(type).map { JSONObject(String(it.payload)).getInt("volume") }

    private fun padButtons() = frames(DsType.PAD_INPUT).filter { it.payload[0].toInt() == 3 }.map { "${it.payload[1]}${if (it.payload[2].toInt() == 1) "を押す" else "を離す"}" }

    private fun set(change: (UiState) -> UiState) = compose.runOnUiThread { state.value = change(state.value) }

    private fun step(ms: Long) {
        compose.runOnUiThread { Snapshot.sendApplyNotifications() }
        compose.mainClock.advanceTimeBy(ms)
    }

    private var at = Offset.Zero
    private var time = 1_000L

    private fun send(action: Int, after: Long = 16, to: MainActivity = compose.activity) {
        time += after
        MotionEvent.obtain(1_000, time, action, at.x, at.y, 0).let {
            to.dispatchTouchEvent(it)
            it.recycle()
        }
    }

    private fun touch(action: Int, after: Long = 16) {
        compose.runOnUiThread { send(action, after) }
        shadowOf(Looper.getMainLooper()).idle() // 離れた事は、次の番で伝わる
    }

    private fun down(on: SemanticsNode) {
        at = on.boundsInWindow.center
        touch(MotionEvent.ACTION_DOWN)
        step(32)
    }

    private fun drag(times: Int, by: Offset, every: Long = 16) = repeat(times) {
        at += by
        touch(MotionEvent.ACTION_MOVE, every)
        step(every)
    }

    private fun up() {
        touch(MotionEvent.ACTION_UP)
        step(400)
    }

    private fun slider(name: String) = compose.onNode(hasContentDescription(name)).fetchSemanticsNode()

    /** その字の、いちばん大きく出ている物(同じ字が、下の帯や隣のページにもある)。 */
    private fun largest(text: String) = compose.onAllNodesWithText(text).fetchSemanticsNodes().maxBy { it.boundsInWindow.width * it.boundsInWindow.height }

    private val game = AutoScreen("d2", back = true)
    private val alert = DashAlert(Samples.DASH.pages[0].tiles[0].id, "monitor", "見本")
    private val quake = DashAlert(Samples.DASH.pages[2].tiles[0].id, "quake", "見本")
    private val restore = AutoScreen(restore = true)

    // ---- どこに触れていても、離すまで替えない ----

    /** [name] のつまみを [by] ずつなぞっている途中に、ダッシュボードへ替わる知らせが来る。離すまで替わらず、離した所の値まで届いてから替わる。 */
    private fun switchWhileSliding(tab: Tab, name: String, by: Offset, type: Int, page: String = "p1") {
        show(Samples.on(tab).copy(pageId = page))
        down(slider(name))
        drag(5, by)
        set { connector.onAutoMove(it, game) }
        step(400)
        assertEquals("なぞっている間は替えない", tab, connector.ui.tab)
        val half = volumes(type).last()
        drag(6, by)
        up()
        val end = volumes(type).last()
        assertTrue("続きも届く: $half → $end", kotlin.math.abs(end - half) > 5)
        assertEquals("離したら替わる", Tab.DASHBOARD to "d2", connector.ui.tab to connector.ui.dashPageId)
    }

    @Test
    fun パネルのつまみをなぞっている間() = switchWhileSliding(Tab.PANEL, "ゲーム の音量", Offset(0f, -30f), DsType.DIAL_SET, page = "p4")

    @Test
    fun パネルの下の全体の音量をなぞっている間() = switchWhileSliding(Tab.PANEL, "全体 の音量", Offset(-30f, 0f), DsType.MIXER_SET)

    @Test
    fun ミキサーのフェーダーをなぞっている間() = switchWhileSliding(Tab.MIXER, "音楽 の音量", Offset(0f, 30f), DsType.MIXER_SET)

    @Test
    fun パッドの左を押している間は_押したままにして_離したら替わる() {
        show(Samples.on(Tab.PAD))
        down(compose.onAllNodesWithText("左").fetchSemanticsNodes().first())
        step(300)
        set { connector.onAutoMove(it, game) }
        step(400)
        assertEquals("指はまだ左を押している", listOf("1を押す"), padButtons())
        up()
        assertEquals(listOf("1を押す", "1を離す"), padButtons())
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    @Test
    fun ふつうのボタンを押している途中に来ても_その_1_回は送ってから替わる() {
        show(Samples.on(Tab.PANEL))
        down(largest("次の曲"))
        set { connector.onAutoMove(it, game) }
        step(200)
        assertEquals(Tab.PANEL, connector.ui.tab)
        up()
        assertEquals("押した事", 1, frames(DsType.BUTTON_PRESS).size)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    /** 地震や監視の知らせも同じ。印はすぐ付け、離したら開く。 */
    @Test
    fun 知らせのダッシュボードも_離してから開く() {
        show(Samples.on(Tab.PAD))
        down(compose.onAllNodesWithText("左").fetchSemanticsNodes().first())
        set { connector.onAlert(it, alert) }
        step(200)
        assertEquals("見ていたタブのまま、印だけ", Tab.PAD to true, connector.ui.tab to connector.ui.dashMark)
        up()
        assertEquals(Tab.DASHBOARD to false, connector.ui.tab to connector.ui.dashMark)
    }

    /** 本物の受信の流れから届いても同じ。 */
    @Test
    fun 線から届いた切り替えと知らせも_離すまで待つ() {
        val send = wire(Samples.on(Tab.PANEL))
        fun held(type: Int, json: String): List<Pair<Tab?, String?>> {
            at = Offset(2f, 2f)
            touch(MotionEvent.ACTION_DOWN)
            send(type, json)
            val during = connector.ui.place
            touch(MotionEvent.ACTION_UP)
            return listOf(during, connector.ui.place)
        }
        assertEquals("パネルのページ", listOf(Tab.PANEL to "p1", Tab.PANEL to "p2"), held(DsType.SHOW_PAGE, """{"pageId":"p2"}"""))
        assertEquals("ダッシュボード", listOf(Tab.PANEL to "p2", Tab.DASHBOARD to "d2"), held(DsType.AUTO_SCREEN, """{"dashPageId":"d2","back":true}"""))
        assertEquals("知らせ", listOf(Tab.DASHBOARD to "d2", Tab.DASHBOARD to "d1"), held(DsType.DASH_ALERT, """{"tileId":"${alert.tileId}","kind":"monitor","text":"見本"}"""))
        assertEquals("戻す", listOf(Tab.DASHBOARD to "d1", Tab.PANEL to "p2"), held(DsType.AUTO_SCREEN, """{"restore":true}"""))

        // 待つ間に、PC の設定で今のページが消えた: 手で動いた訳ではないので、待ち続ける
        touch(MotionEvent.ACTION_DOWN)
        send(DsType.AUTO_SCREEN, """{"dashPageId":"d2","back":true}""")
        send(DsType.PANEL_LAYOUT, """{"pages":[{"id":"p9","name":"残り","rows":2,"cols":2,"buttons":[]}]}""")
        assertEquals(Tab.PANEL to "p9", connector.ui.place)
        touch(MotionEvent.ACTION_UP)
        assertEquals(Tab.DASHBOARD to "d2", connector.ui.place)
    }

    /** 札を押している一瞬に届いた切り替えは、選んだページを奪わない(つなぎ直して、また届いても)。 */
    @Test
    fun ダッシュボードの札を押している間に届いても_選んだページにいる() {
        val other = AutoScreen("d3", back = true)
        show(Samples.on(Tab.DASHBOARD))
        down(largest(Samples.DASH.pages[1].name))
        set { connector.onAutoMove(it, other) }
        up()
        assertEquals(Tab.DASHBOARD to "d2", connector.ui.place)
        set { connector.onAutoMove(it, other) }
        assertEquals(Tab.DASHBOARD to "d2", connector.ui.place)
    }

    /** 押すたびに画面を組み直さない(非力な端末では、押した手応えが遅れる)。 */
    @Test
    fun 待たせる物が無ければ_触れても離しても_画面の状態は替えない() {
        show(Samples.on(Tab.PANEL))
        val before = connector.ui
        at = Offset(2f, 2f) // 何も無い隅
        touch(MotionEvent.ACTION_DOWN)
        assertSame("触れた", before, connector.ui)
        touch(MotionEvent.ACTION_UP)
        assertSame("離した", before, connector.ui)
    }

    /** 待っている間に触れ始めた指も数える(先に触れていた物を離しただけでは、替えない)。 */
    @Test
    fun 待たせている間に触れた指も_離すまで待つ() {
        show(Samples.on(Tab.PANEL))
        set { connector.onAutoMove(it.dialTouch(true), game) }
        at = Offset(2f, 2f)
        touch(MotionEvent.ACTION_DOWN)
        set { it.dialTouch(false) }
        assertEquals(Tab.PANEL, connector.ui.tab)
        touch(MotionEvent.ACTION_UP)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    /** 離してすぐ、知らせる番が来る前にまた触れたら、触れ続けているのと同じ(続けて押している途中で画面を替えない)。 */
    @Test
    fun 離してすぐまた触れたら_離れた事にしない() {
        show(Samples.on(Tab.PANEL))
        at = Offset(2f, 2f)
        touch(MotionEvent.ACTION_DOWN)
        set { connector.onAutoMove(it, game) }
        val screen = compose.activity // 引くたびに次の番まで進むので、続けて触る前に引いておく
        compose.runOnUiThread { for (action in listOf(MotionEvent.ACTION_UP, MotionEvent.ACTION_DOWN)) send(action, to = screen) }
        shadowOf(Looper.getMainLooper()).idle()
        assertEquals("まだ触れている", Tab.PANEL, connector.ui.tab)
        touch(MotionEvent.ACTION_UP)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    private fun sheets() = compose.onAllNodesWithText(compose.activity.getString(R.string.song_title)).fetchSemanticsNodes()

    /** 上に重ねた小窓は、触れていない時の切り替えと同じに閉じる(出したダッシュボードを隠さない)。 */
    @Test
    fun 曲の小窓に触れている間に届いたら_離して替わった時に_小窓も閉じる() {
        show(Samples.on(Tab.PANEL))
        down(compose.onAllNodesWithText("見本の歌手").fetchSemanticsNodes().first())
        up()
        down(sheets().single())
        set { connector.onAutoMove(it, game) }
        step(300)
        assertEquals("触れている間は、そのまま", Tab.PANEL to 1, connector.ui.tab to sheets().size)
        up()
        step(700)
        assertEquals(Tab.DASHBOARD to 0, connector.ui.tab to sheets().size)
    }

    /** ダッシュボードに重ねた曲の小窓で、曲の位置をなぞっている途中に [event] が来る。離すまで小窓はそのまま。離した所を送ってから閉じて、[after] のページにいる。 */
    private fun seekWhile(after: String, event: () -> Unit) {
        val song = DashTileDef("t-media", DashKind.MEDIA, "曲", null)
        val dash = DashLayout(Samples.DASH.pages.map { if (it.id == "d1") it.copy(tiles = listOf(song) + it.tiles) else it })
        show(Samples.on(Tab.DASHBOARD).copy(dashLayout = dash, dashData = Samples.DASH_DATA.copy(tiles = Samples.DASH_DATA.tiles + (song.id to DashTileValue("ok", null, "見本の曲", null)))))
        down(compose.onAllNodesWithText("見本の歌手").fetchSemanticsNodes().first())
        up()
        step(200)
        down(compose.onAllNodes(SemanticsMatcher.keyIsDefined(SemanticsActions.SetProgress), useUnmergedTree = true).fetchSemanticsNodes().maxBy { it.boundsInWindow.width })
        drag(5, Offset(10f, 0f))
        event()
        step(300)
        assertEquals("触れている間は、そのまま", "d1" to 1, connector.ui.dashPageId to sheets().size)
        drag(5, Offset(10f, 0f))
        up()
        step(600)
        assertEquals("離した所を送った", 1, frames(DsType.MEDIA_COMMAND).size)
        assertEquals("離したら閉じる", after to 0, connector.ui.dashPageId to sheets().size)
    }

    @Test
    fun 曲の位置をなぞっている間に知らせが来ても_離すまで小窓を閉じない() = seekWhile("d3") { set { connector.onAlert(it, quake) } }

    @Test
    fun 曲の位置をなぞっている間に_開かない設定の知らせが来ても() = seekWhile("d1") { set { connector.onAlert(it.copy(autoDash = false), quake) } }

    @Test
    fun 曲の位置をなぞっている間に_タイマーが鳴っても() = seekWhile("d1") { compose.runOnUiThread { connector.onTimerDone(TimerDone("tea")) } }

    /** タイルを押している一瞬に [event] が来る。離した後の、いる所と、出ている小窓の数。 */
    private fun tileWhile(event: () -> Unit): Pair<String?, Int> {
        show(Samples.on(Tab.PANEL)) // 前の小窓を閉じる
        show(Samples.on(Tab.DASHBOARD))
        down(compose.onAllNodesWithText("自宅のサーバー", substring = true).fetchSemanticsNodes().first())
        event()
        step(50)
        up()
        step(600)
        return connector.ui.dashPageId to compose.onAllNodes(hasContentDescription(compose.activity.getString(R.string.btn_close))).fetchSemanticsNodes().size
    }

    /** 小窓を開く前に来た物なので、閉じさせない。別のページへ移る知らせなら、出したページを隠さない。 */
    @Test
    fun タイルを押している一瞬に知らせが来ても_同じページなら小窓が開く() {
        assertEquals("何も来ない", "d1" to 1, tileWhile {})
        assertEquals("タイマー", "d1" to 1, tileWhile { compose.runOnUiThread { connector.onTimerDone(TimerDone("tea")) } })
        assertEquals("同じページの知らせ", "d1" to 1, tileWhile { set { connector.onAlert(it, alert) } })
        assertEquals("別のページの知らせ", "d3" to 0, tileWhile { set { connector.onAlert(it, quake) } })
    }

    /** フォルダの「戻る」を押している一瞬にゲームを離れた: 離れたゲームのページではなく、その前にいたページへ戻る。 */
    @Test
    fun フォルダの戻るを押している間に離れたら_ゲームの前のページへ戻る() {
        show(Samples.on(Tab.PANEL))
        set { connector.onAutoMove(it, ShowPage("p4", back = true)).onPage("f1") }
        step(1_000)
        down(compose.onAllNodesWithText(compose.activity.getString(R.string.btn_back)).fetchSemanticsNodes().first())
        set { connector.onAutoMove(it, restore) }
        up()
        assertEquals(Tab.PANEL to "p1", connector.ui.place)
    }

    // ---- ページがめくれている途中 ----

    /** [event] でページが替わり、めくれている途中([ms] 後)に画面の真ん中に触れて、[slide] だけ動かして離す。止まった後にいる所。 */
    private fun touchTurning(from: UiState, ms: Long, slide: () -> Unit = {}, event: () -> Unit): Pair<Tab?, String?> {
        show(from)
        event()
        step(ms)
        at = middle()
        touch(MotionEvent.ACTION_DOWN)
        step(60)
        slide()
        up()
        step(1_200)
        return connector.ui.place
    }

    /** ページを選んだのではなく、めくれている所にたまたま触れただけ。知らせも、離れた時に戻す覚えも、失くさない。 */
    @Test
    fun めくれている途中に触れただけなら_続きをめくって_行き先に着く() {
        for (ms in listOf(8L, 40L, 72L, 104L)) {
            assertEquals("知らせ $ms", Tab.DASHBOARD to "d3", touchTurning(Samples.on(Tab.DASHBOARD), ms) { set { connector.onAlert(it, quake) } })
            for (to in listOf("p2", "p4")) {
                assertEquals("$to $ms", Tab.PANEL to to, touchTurning(Samples.on(Tab.PANEL), ms) { set { connector.onAutoMove(it, ShowPage(to, back = true)) } })
                set { connector.onAutoMove(it, restore) }
                assertEquals("離れたら $to $ms", Tab.PANEL to "p1", connector.ui.place)
            }
        }
    }

    @Test
    fun めくれている途中につかんで戻したら_手で選んだ事にする() {
        for (ms in listOf(16L, 40L)) assertEquals("$ms", Tab.PANEL to "p1", touchTurning(Samples.on(Tab.PANEL), ms, { drag(8, Offset(40f, 0f)) }) { set { connector.onAutoMove(it, ShowPage("p2", back = true)) } })
        set { connector.onAutoMove(it, ShowPage("p2", back = true)) } // つなぎ直して、また届いた
        assertEquals("奪わない", Tab.PANEL to "p1", connector.ui.place)
    }

    /** 止まっている所から指ではじいても、読み上げソフトの操作(指は動かない)でめくっても、手で選んだ事になる。その次の切り替えには、また従う。 */
    @Test
    fun 止まっている所からめくったら_手で選んだ事にする() {
        assertEquals(Tab.PANEL to "p2", touchTurning(Samples.on(Tab.PANEL), 0, { drag(8, Offset(-15f, 0f), every = 8) }) {})
        assertEquals(Tab.PANEL to "p4", touchTurning(connector.ui, 40) { set { connector.onAutoMove(it, ShowPage("p4", back = true)) } })
        compose.onNode(SemanticsMatcher.keyIsDefined(SemanticsActions.PageRight)).performSemanticsAction(SemanticsActions.PageRight)
        step(1_200)
        assertEquals(Tab.PANEL to "p5", connector.ui.place)
    }

    /** めくれ始めてすぐ、前のページへ戻す物が来た。ページの間で止まらない。 */
    @Test
    fun めくれ始めてすぐ元のページへ戻っても_ページの間で止まらない() {
        show(Samples.on(Tab.PANEL))
        val before = largest("次の曲").boundsInWindow
        set { it.onPage("p2") }
        step(40)
        set { it.onPage("p1") }
        step(1_000)
        assertEquals(before, largest("次の曲").boundsInWindow)
    }

    // ---- 指でめくっている途中(離した後も、止まって行き先が決まるまで) ----

    private fun middle() = compose.activity.window.decorView.run { Offset(width / 2f, height / 2f) }

    /** 画面の真ん中を [dx] だけ横になぞって離し、止まるまで待つ。[mid] はなぞっている途中に、[late] は離した後のまだめくれている間に起きる事。 */
    private fun flick(dx: Float = -600f, mid: () -> Unit = {}, late: () -> Unit = {}) {
        at = middle()
        touch(MotionEvent.ACTION_DOWN)
        step(16)
        drag(5, Offset(dx / 10, 0f))
        mid()
        drag(5, Offset(dx / 10, 0f))
        touch(MotionEvent.ACTION_UP)
        step(48)
        late()
        step(1_200)
    }

    private fun pages(ui: UiState = connector.ui) = if (ui.tab == Tab.PANEL) Pages.row(ui.layout!!).map { it.id } else ui.dashLayout!!.pages.map { it.id }

    /** 列が、左から何ページ目を出しているか(間なら小数)。 */
    private fun shownPage(): Float {
        val row = SemanticsMatcher.keyIsDefined(SemanticsActions.PageRight) or SemanticsMatcher.keyIsDefined(SemanticsActions.PageLeft)
        val range = compose.onAllNodes(row, useUnmergedTree = true).fetchSemanticsNodes().first().config[SemanticsProperties.HorizontalScrollAxisRange]
        val gap = DashGrid.GAP_DP * compose.activity.resources.displayMetrics.density // いちばん右は、最後のページの先の間まで入っている
        return range.value() / ((range.maxValue() - gap) / (pages().size - 1))
    }

    /** ページの列が、画面の状態のページにぴったり止まっている(間で止まったり、となりを出したままになったりしない)。 */
    private fun aligned(what: String) = assertEquals("$what の列", pages().indexOf(connector.ui.place.second).toFloat(), shownPage())

    /** [event] を、なぞっている途中と、離した後のまだめくれている間の、両方で起こす。止まった後の所と、列の位置を見る。 */
    private fun flickWith(name: String, from: () -> Unit, after: Pair<Tab, String>, event: () -> Unit, then: () -> Unit = {}) {
        for (late in listOf(false, true)) {
            from()
            if (late) flick(late = event) else flick(mid = event)
            assertEquals("$name 離した後=$late", after, connector.ui.place)
            aligned("$name 離した後=$late")
            then()
        }
    }

    /** めくって選んだページは、前面のアプリに合わせた切り替えに奪われない。離れた時に戻す覚えも、手で動いた時と同じに扱う。 */
    @Test
    fun 指でめくっている途中に切り替えが届いても_めくった先にいる() {
        fun start(first: AutoMove?): () -> Unit = {
            show(Samples.on(Tab.PANEL))
            if (first != null) set { connector.onAutoMove(it, first) }
            step(1_000)
        }
        val back = { set { connector.onAutoMove(it, restore) } }
        flickWith("ゲームから戻す", start(ShowPage("p4", back = true)), Tab.PANEL to "p5", back)
        flickWith("ダッシュボードから戻す", start(game), Tab.DASHBOARD to "d3", back)
        flickWith("ゲームのページへ", start(null), Tab.PANEL to "p2", { set { connector.onAutoMove(it, ShowPage("p4", back = true)) } }) {
            back()
            assertEquals("離れても、手で選んだまま", Tab.PANEL to "p2", connector.ui.place)
        }
    }

    /** まだ動いているページに触れると、列はそこで止まり、離すと近い方へ続く。その続きの間も待つ。列の外(上の帯)に触れて離した時は、列は動き続けているので、同じに待つ。 */
    @Test
    fun めくれている途中にもう一度触れて離しても_切り替えに奪われない() {
        for (bar in listOf(false, true)) {
            show(Samples.on(Tab.PANEL))
            set { connector.onAutoMove(it, ShowPage("p4", back = true)) }
            step(1_000)
            flick(late = {
                step(48)
                set { connector.onAutoMove(it, restore) }
                if (bar) at = compose.onNode(hasContentDescription(Samples.PC.pcName, substring = true)).fetchSemanticsNode().boundsInWindow.center
                touch(MotionEvent.ACTION_DOWN)
                step(32)
                touch(MotionEvent.ACTION_UP)
            })
            assertEquals("帯=$bar", Tab.PANEL to "p5", connector.ui.place)
            aligned("帯=$bar")
        }
    }

    /** タブを替えた直後は、消えていく前の列からも「終わった」が来る。 */
    @Test
    fun めくっている途中に別の列が消えても_待つのをやめない() = flickWith("別の列", {
        show(Samples.on(Tab.PANEL))
        set { connector.onAutoMove(it, ShowPage("p4", back = true)) }
        step(1_000)
    }, Tab.PANEL to "p5", {
        compose.runOnUiThread { connector.turning(PagerState { 1 }, false) }
        set { connector.onAutoMove(it, restore) }
    })

    /** 止まった知らせを取りこぼしたままだと、切り替えも知らせも、ずっと届かない。 */
    @Test
    fun 止まった知らせが来なくても_次に触れて離せば_待たせた物を行う() {
        show(Samples.on(Tab.PANEL))
        compose.runOnUiThread { connector.turning(PagerState { 1 }, true) }
        set { connector.onAutoMove(it, game) }
        assertEquals(Tab.PANEL, connector.ui.tab)
        down(largest("次の曲"))
        up()
        assertEquals(Tab.DASHBOARD to "d2", connector.ui.place)
    }

    /** 知らせは、めくり終えてから開く(めくって選んだページも覚えている)。 */
    @Test
    fun 指でめくっている途中に知らせが届いたら_止まってから開く() {
        val come = { set { connector.onAlert(it, alert) } }
        flickWith("ダッシュボード", { show(Samples.on(Tab.DASHBOARD)) }, Tab.DASHBOARD to "d1", come)
        flickWith("パネル", { show(Samples.on(Tab.PANEL)) }, Tab.DASHBOARD to "d1", come) {
            compose.runOnUiThread { connector.selectTab(Tab.PANEL) }
            step(1_200)
            assertEquals(Tab.PANEL to "p2", connector.ui.place)
            aligned("パネルへ戻った後")
        }
    }

    /** 列から見ると行き先が替わっていないので、放っておくと、めくった先を出したままになる。 */
    @Test
    fun めくった先が決まったのと同じコマに元のページへ戻されても_列がずれない() {
        for ((name, back) in listOf<Pair<String, (UiState) -> UiState>>("知らせ" to { connector.onAlert(it, alert) }, "ボタン" to { it.onDashPage("d1") })) {
            show(Samples.on(Tab.DASHBOARD))
            at = middle()
            touch(MotionEvent.ACTION_DOWN)
            step(16)
            drag(10, Offset(-60f, 0f))
            touch(MotionEvent.ACTION_UP)
            var n = 0
            while (connector.ui.dashPageId == "d1" && n++ < 100) step(16)
            set(back)
            step(1_200)
            assertEquals(name, Tab.DASHBOARD to "d1", connector.ui.place)
            aligned(name)
        }
    }

    /** 最後のページの先には間(12dp)があり、ゆっくり引くとその分だけ動く。 */
    @Test
    fun 最後のページでさらに左へ引いて離しても_ずれたままにならない() {
        for (tab in listOf(Tab.PANEL, Tab.DASHBOARD)) for (dx in listOf(-45f, -120f)) {
            show(Samples.on(tab).copy(pageId = "p6", dashPageId = "d3"))
            step(600)
            at = middle()
            touch(MotionEvent.ACTION_DOWN)
            step(16)
            drag(10, Offset(dx / 10, 0f))
            step(100)
            up()
            step(1_200)
            aligned("$tab $dx")
        }
    }

    /** 止まった後の位置合わせが、行き先が替わる前の古いページへ戻してしまうと、行って戻ってまた行く。 */
    @Test
    fun めくったら_戻らずにとなりで止まる() {
        for (tab in listOf(Tab.PANEL, Tab.DASHBOARD)) {
            show(Samples.on(tab))
            step(600)
            at = middle()
            touch(MotionEvent.ACTION_DOWN)
            step(16)
            drag(10, Offset(-60f, 0f))
            touch(MotionEvent.ACTION_UP)
            val seen = List(60) { step(16); shownPage() }
            assertEquals("$tab $seen", listOf<Float>(), seen.zipWithNext().filter { (a, b) -> b < a - 0.01f }.map { it.second })
            assertEquals("$tab $seen", 1f, seen.last())
            assertEquals(pages()[1], connector.ui.place.second)
        }
    }

    /** 動いている間に触れた指は、列を止めるだけで、鍵は押せない。[turn] で次のページに替わり、すぐ止まって、その先の鍵を押せる。 */
    private fun pressAfter(turn: () -> Unit) {
        show(Samples.on(Tab.PANEL))
        step(600)
        turn()
        step(300)
        down(compose.onAllNodesWithText("共有").fetchSemanticsNodes().first())
        up()
        assertEquals(1, frames(DsType.BUTTON_PRESS).size)
        assertEquals(Tab.PANEL to "p2", connector.ui.place)
    }

    @Test
    fun めくって_0_3_秒後に押した鍵は届く() = pressAfter {
        at = middle()
        touch(MotionEvent.ACTION_DOWN)
        step(16)
        drag(10, Offset(-60f, 0f))
        touch(MotionEvent.ACTION_UP)
    }

    @Test
    fun 勝手に替わって_0_3_秒後に押した鍵は届く() = pressAfter { set { connector.onAutoMove(it, ShowPage("p2")) } }

    /** 止まった知らせは、裏に回っている間は来ない。 */
    @Test
    fun めくれている途中に裏に回ったら_待たせたままにしない() {
        show(Samples.on(Tab.PANEL))
        set { connector.onAutoMove(it, ShowPage("p4", back = true)) }
        step(1_000)
        at = middle()
        touch(MotionEvent.ACTION_DOWN)
        step(16)
        drag(10, Offset(-60f, 0f))
        touch(MotionEvent.ACTION_UP)
        step(48)
        compose.activityRule.scenario.moveToState(Lifecycle.State.STARTED)
        set { connector.onAutoMove(it, restore) }
        assertEquals(Tab.PANEL to "p1", connector.ui.place)
        compose.activityRule.scenario.moveToState(Lifecycle.State.RESUMED)
        step(1_200)
        aligned("表に戻った後")
    }

    /** 触れたまま別の窓が前に来ると、離れた知らせが来ないことがある。待たせたままにしない。 */
    @Test
    fun 触れたまま裏に回ったら_触れていない事にする() {
        show(Samples.on(Tab.PANEL))
        down(largest("次の曲"))
        set { connector.onAutoMove(it, game) }
        step(100)
        assertEquals(Tab.PANEL, connector.ui.tab)
        compose.activityRule.scenario.moveToState(Lifecycle.State.STARTED)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
        // その後に指の動きだけが届いても、触れている事には戻さない
        touch(MotionEvent.ACTION_MOVE)
        compose.activityRule.scenario.moveToState(Lifecycle.State.RESUMED)
        set { connector.onAutoMove(it, restore) }
        assertEquals(Tab.PANEL, connector.ui.tab)
    }

    // ---- キーボードで打っている間(キーボードは別の窓なので、打つ指は画面に届かない) ----

    private fun typing(on: Boolean) {
        compose.runOnUiThread { keyboard(compose.activity, if (on) 700 else 0) }
        step(if (on) 400 else 900) // 閉じたと見るまで、少し待つ
    }

    /** 別のキーボードに持ち替える時など、高さが一瞬だけ 0 になる。 */
    @Test
    fun 打っている途中でキーボードが一瞬消えても_替えない() {
        show(Samples.on(Tab.MIXER))
        typing(true)
        set { connector.onAutoMove(it, game) }
        compose.runOnUiThread { keyboard(compose.activity, 0) }
        step(250)
        assertEquals(Tab.MIXER, connector.ui.tab)
        typing(true)
        step(2_000)
        assertEquals("また打っている", Tab.MIXER, connector.ui.tab)
        typing(false)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    @Test
    fun 名前を打っている間に届いたら_キーボードを閉じるまで待ち_打った物を消さない() {
        show(Samples.on(Tab.MIXER))
        down(slider(compose.activity.getString(R.string.mixer_save_desc)))
        up()
        typing(true)
        compose.onNode(hasSetTextAction()).performTextReplacement("夜の配信用")
        set { connector.onAutoMove(it, game) }
        step(400)
        assertEquals(Tab.MIXER, connector.ui.tab)
        compose.onNode(hasSetTextAction()).assertTextContains("夜の配信用")
        typing(false)
        assertEquals(Tab.DASHBOARD to "d2", connector.ui.tab to connector.ui.dashPageId)
    }

    /** 途中で画面に触れて離しても(カーソルを動かした・押し損ねた)、まだ打っている。 */
    @Test
    fun 打っている途中で触れて離しても_キーボードを閉じるまで待つ() {
        show(Samples.on(Tab.MIXER))
        typing(true)
        set { connector.onAutoMove(it, game) }
        at = Offset(2f, 2f)
        touch(MotionEvent.ACTION_DOWN)
        touch(MotionEvent.ACTION_UP)
        assertEquals(Tab.MIXER, connector.ui.tab)
        typing(false)
        assertEquals(Tab.DASHBOARD, connector.ui.tab)
    }

    /** 地震と監視の知らせは待たせない(キーボードを出したまま置いた端末でも見えるように)。 */
    @Test
    fun 打っている間でも_知らせはすぐ開き_待たせていた切り替えに隠されない() {
        show(Samples.on(Tab.MIXER))
        typing(true)
        set { connector.onAutoMove(it, game) }
        set { connector.onAlert(it, alert) }
        assertEquals(Tab.DASHBOARD to "d1", connector.ui.tab to connector.ui.dashPageId)
        typing(false)
        assertEquals(Tab.DASHBOARD to "d1", connector.ui.tab to connector.ui.dashPageId)
        set { connector.onAutoMove(it, AutoScreen(restore = true)) }
        assertEquals("離れたら、打っていた画面へ", Tab.MIXER, connector.ui.tab)
    }

    /** 打ちながら画面にも触れていた時(入力欄を押している一瞬など)は、指が離れたら開く。キーボードを閉じるまでは待たない。 */
    @Test
    fun 打っている間に触れていても_知らせは指を離したら開く() {
        show(Samples.on(Tab.MIXER))
        typing(true)
        at = Offset(2f, 2f)
        touch(MotionEvent.ACTION_DOWN)
        set { connector.onAlert(it, alert) }
        assertEquals(Tab.MIXER to true, connector.ui.tab to connector.ui.dashMark)
        touch(MotionEvent.ACTION_UP)
        assertEquals(Tab.DASHBOARD to false, connector.ui.tab to connector.ui.dashMark)
    }

    /** 設定「知らせでダッシュボードに切り替える」がオフなら、印だけ。待たせている切り替えも、打ちかけの画面には出さない。 */
    @Test
    fun 開かない設定の知らせは_打ちかけの画面を替えない() {
        show(Samples.on(Tab.MIXER).copy(autoDash = false))
        typing(true)
        set { connector.onAutoMove(it, game) }
        set { connector.onAlert(it, alert) }
        assertEquals(Tab.MIXER to true, connector.ui.tab to connector.ui.dashMark)
        typing(false)
        assertEquals("閉じたら、待たせていた切り替え", Tab.DASHBOARD to "d2", connector.ui.place)
    }

    // ---- 真ん中のあるつまみ ----

    /** 見えている「声とゲーム」のうち、上の行の左の物(lean)。隣のページにも同じ名前の物がある。 */
    private fun lean() = compose.onAllNodes(hasContentDescription("声とゲーム")).fetchSemanticsNodes()
        .filter { it.boundsInWindow.width > 100f && it.boundsInWindow.height > 100f }.minBy { it.boundsInWindow.top * 10_000 + it.boundsInWindow.left }

    private fun shownLean() = lean().config.getOrNull(SemanticsProperties.StateDescription)

    /** 離した後の 2 秒は手元の値を見せる。その間に軽く押して真ん中へ戻したら、PC の値(真ん中)を見せ、次になぞるのもそこから。 */
    @Test
    fun 寄せてすぐ軽く押したら_真ん中を見せ_次になぞるのも真ん中から() {
        show(Samples.on(Tab.PANEL).copy(pageId = "p6"))
        assertEquals("+44", shownLean())
        down(lean())
        drag(6, Offset(0f, -30f))
        up()
        assertTrue("寄せた", volumes(DsType.DIAL_SET).last() > 80)
        compose.runOnUiThread { ShadowSystemClock.advanceBy(Duration.ofMillis(700)) }
        shadowOf(Looper.getMainLooper()).idle()
        down(lean())
        up()
        assertEquals("押した事は 1 回届いた", 1, frames(DsType.BUTTON_PRESS).size)
        set { it.copy(levels = it.levels + ("lean" to MidDial.CENTER)) } // PC は真ん中に戻して、すぐ知らせてくる
        step(600)
        assertEquals("0", shownLean())
        down(lean())
        drag(4, Offset(0f, -30f))
        up()
        val next = volumes(DsType.DIAL_SET).last()
        assertTrue("もう一度少し上へなぞって送った値 $next", next in 51..75)
    }
}
