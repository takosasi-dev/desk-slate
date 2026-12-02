// Features・Reject・Notice(panic) の読み取りと、Features からタブの並びと選ぶタブを決める関数の単体テスト。
// ベクタは docs/test-vectors/frames.json と同じ形(name・type・payloadHex・encodedHex)で、ここに写して持つ
// (PC 担当が frames.json に足す物と同じ形。合流の後に共有のファイルへ移す)。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.Hex
import io.github.takosasidev.deskslate.link.MessageType
import io.github.takosasidev.deskslate.link.Messages
import org.json.JSONArray
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.fail
import org.junit.Test
import java.io.ByteArrayInputStream
import java.net.ProtocolException

class ProtocolTest {
    private val vectors = JSONArray(
        """
        [
          {"name": "features_all_on", "type": 80, "payloadHex": "7B2270616E656C223A747275652C226D69786572223A747275652C2264617368626F617264223A747275652C227363616E223A747275652C22706164223A747275652C2270616E6963223A66616C73657D", "encodedHex": "50000000517B2270616E656C223A747275652C226D69786572223A747275652C2264617368626F617264223A747275652C227363616E223A747275652C22706164223A747275652C2270616E6963223A66616C73657D"},
          {"name": "features_mixer_off_panic", "type": 80, "payloadHex": "7B2270616E656C223A747275652C226D69786572223A66616C73652C2264617368626F617264223A747275652C227363616E223A747275652C22706164223A747275652C2270616E6963223A747275657D", "encodedHex": "50000000517B2270616E656C223A747275652C226D69786572223A66616C73652C2264617368626F617264223A747275652C227363616E223A747275652C22706164223A747275652C2270616E6963223A747275657D"},
          {"name": "reject_mixer_set_disabled", "type": 65, "payloadHex": "7B22666F7254797065223A39372C22726561736F6E223A2264697361626C6564227D", "encodedHex": "41000000227B22666F7254797065223A39372C22726561736F6E223A2264697361626C6564227D"},
          {"name": "notice_panic_off", "type": 64, "payloadHex": "7B226B696E64223A2270616E6963222C2276616C7565223A66616C73657D", "encodedHex": "400000001E7B226B696E64223A2270616E6963222C2276616C7565223A66616C73657D"}
        ]
        """,
    )

    /** ベクタの枠を読み、type と中身を返す(枠の書き方も同じバイトになることを確かめる)。 */
    private fun frame(name: String): ByteArray {
        for (i in 0 until vectors.length()) {
            val c = vectors.getJSONObject(i)
            if (c.getString("name") != name) continue
            val encoded = Hex.parse(c.getString("encodedHex"))
            val f = FrameCodec.read(ByteArrayInputStream(encoded))!!
            assertEquals(name, c.getInt("type"), f.type)
            assertArrayEquals(name, Hex.parse(c.getString("payloadHex")), f.payload)
            assertArrayEquals(name, encoded, FrameCodec.encode(f.type, f.payload))
            return f.payload
        }
        throw AssertionError("no vector $name")
    }

    // ---- 読み取り ----

    @Test
    fun typeNumbersMatchSpec() {
        assertEquals(0x41, DsType.REJECT)
        assertEquals(0x50, DsType.FEATURES)
        assertEquals(DsType.FEATURES, vectors.getJSONObject(0).getInt("type"))
    }

    @Test
    fun featuresAllOn() {
        assertEquals(Features(panel = true, mixer = true, dashboard = true, scan = true, pad = true, panic = false), Features.parse(frame("features_all_on")))
    }

    @Test
    fun featuresMixerOffWithPanic() {
        val f = Features.parse(frame("features_mixer_off_panic"))
        assertEquals(Features(panel = true, mixer = false, dashboard = true, scan = true, pad = true, panic = true), f)
        assertEquals(listOf(Tab.PANEL, Tab.DASHBOARD, Tab.SCAN, Tab.PAD), Tabs.visible(f))
    }

    @Test
    fun rejectFromPc() {
        assertEquals(RejectMsg(0x61, "disabled"), RejectMsg.parse(frame("reject_mixer_set_disabled")))
    }

    @Test
    fun noticePanicOff() {
        val n = Messages.parseNotice(frame("notice_panic_off"))
        assertEquals("panic", n.kind)
        assertEquals(false, n.value)
        assertEquals(MessageType.NOTICE, vectors.getJSONObject(3).getInt("type"))
    }

    @Test
    fun brokenOrMissingFieldsAreProtocolExceptions() {
        listOf(
            """{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true}""", // panic が無い
            """{"panel":1,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false}""", // 型が違う
            "not json",
        ).forEach {
            try {
                Features.parse(it.toByteArray())
                fail(it)
            } catch (_: ProtocolException) {
            }
        }
        try {
            RejectMsg.parse("""{"reason":"disabled"}""".toByteArray())
            fail()
        } catch (_: ProtocolException) {
        }
    }

    // ---- タブ ----

    private fun features(panel: Boolean = true, mixer: Boolean = true, dashboard: Boolean = true, scan: Boolean = true, pad: Boolean = true) =
        Features(panel, mixer, dashboard, scan, pad, panic = false)

    @Test
    fun noTabsBeforeFeatures() {
        assertEquals(emptyList<Tab>(), Tabs.visible(null))
        assertNull(Tabs.pick(Tabs.visible(null), Tab.PANEL))
    }

    @Test
    fun allOnKeepsFixedOrder() {
        assertEquals(listOf(Tab.PANEL, Tab.MIXER, Tab.DASHBOARD, Tab.SCAN, Tab.PAD), Tabs.visible(features()))
    }

    @Test
    fun offFeaturesHaveNoTab() {
        assertEquals(listOf(Tab.MIXER, Tab.PAD), Tabs.visible(features(panel = false, dashboard = false, scan = false)))
        assertEquals(emptyList<Tab>(), Tabs.visible(features(false, false, false, false, false)))
    }

    @Test
    fun firstTimeShowsDashboardThenPanel() {
        assertEquals(Tab.DASHBOARD, Tabs.pick(Tabs.visible(features()), null))
        assertEquals(Tab.PANEL, Tabs.pick(Tabs.visible(features(dashboard = false)), null))
        // パネルも無ければ並びの先頭
        assertEquals(Tab.MIXER, Tabs.pick(Tabs.visible(features(panel = false, dashboard = false)), null))
    }

    @Test
    fun lastTabWinsWhileItIsOn() {
        assertEquals(Tab.SCAN, Tabs.pick(Tabs.visible(features()), Tab.SCAN))
        // 前回のタブが切られたら、初回と同じ決め方
        assertEquals(Tab.DASHBOARD, Tabs.pick(Tabs.visible(features(scan = false)), Tab.SCAN))
    }

    @Test
    fun allOffPicksNothing() {
        assertNull(Tabs.pick(Tabs.visible(features(false, false, false, false, false)), Tab.PAD))
    }

    // ---- ShowTab(0x56。ボタンの「タブを開く」) ----

    @Test
    fun showTabReadsTheName() {
        assertEquals(0x56, DsType.SHOW_TAB)
        // PC の ShowTabMsg("mixer") を MessageJson で書いた形
        assertEquals(ShowTab("mixer"), ShowTab.parse("""{"tab":"mixer"}""".toByteArray()))
        assertEquals(ShowTab("x"), ShowTab.parse("""{"tab":"x","more":1}""".toByteArray()))
        listOf("""{}""", "not json").forEach {
            try {
                ShowTab.parse(it.toByteArray())
                fail(it)
            } catch (_: ProtocolException) {
            }
        }
    }

    @Test
    fun showTabMovesOnlyToVisibleTabs() {
        mapOf("panel" to Tab.PANEL, "mixer" to Tab.MIXER, "dashboard" to Tab.DASHBOARD, "scan" to Tab.SCAN, "pad" to Tab.PAD)
            .forEach { (name, tab) -> assertEquals(name, tab, Tabs.fromShowTab(name, features())) }
        // 機能オフで出ていないタブ・知らない名前・大文字・Features の前は何もしない
        assertNull(Tabs.fromShowTab("mixer", features(mixer = false)))
        assertNull(Tabs.fromShowTab("settings", features()))
        assertNull(Tabs.fromShowTab("MIXER", features()))
        assertNull(Tabs.fromShowTab("panel", null))
    }
}
