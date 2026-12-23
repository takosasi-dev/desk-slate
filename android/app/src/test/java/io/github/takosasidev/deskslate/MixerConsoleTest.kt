// ミキサーの卓(2026-12-22): 出力先の一覧・マイク・行の絵(MixerState の足した項目)、MixerLevels 0x65・MixerOutput 0x66・MixerWatch 0x67 の読み書きと、
// 音の高さの見せ方(MeterBoard)、指が触れている間の並びの固定。例は docs/test-vectors/frames.json。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.Hex
import org.json.JSONArray
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.File

class MixerConsoleTest {
    private val cases = JSONArray(File("../../docs/test-vectors/frames.json").readText())

    private fun frame(name: String, type: Int): ByteArray {
        val c = (0 until cases.length()).map { cases.getJSONObject(it) }.first { it.getString("name") == name }
        val f = FrameCodec.read(ByteArrayInputStream(Hex.parse(c.getString("encodedHex"))))!!
        assertEquals(name, type, f.type)
        return f.payload
    }

    private fun row(key: String, volume: Int = 100, muted: Boolean = false) = MixerRow(key, key, volume, muted, true)

    private fun state(vararg rows: MixerRow, master: MixerChannel = MixerChannel(100, false)) = MixerState(master, rows.toList())

    // ---- 読み書き ----

    @Test
    fun mixerStateWithOutputsMicAndArt() {
        val m = MixerState.parse(frame("mixer_state_console", DsType.MIXER_STATE))
        assertEquals(listOf(MixerOutputInfo("a1b2c3d4e5f6", "Speakers"), MixerOutputInfo("0f1e2d3c4b5a", "ヘッドホン")), m.outputs)
        assertEquals("a1b2c3d4e5f6", m.output)
        assertEquals(true, m.micMuted)
        assertEquals(listOf("0123456789abcdef", null), m.rows.map { it.art })
    }

    @Test
    fun oldPcSendsNoneOfThem() {
        val m = MixerState.parse(frame("mixer_state", DsType.MIXER_STATE))
        assertTrue(m.outputs.isEmpty())
        assertNull(m.output)
        assertNull(m.micMuted)
        assertTrue(m.rows.all { it.art == null })
    }

    @Test
    fun brokenOptionalFieldsAreSkippedWithoutDroppingTheConnection() {
        val m = MixerState.parse(
            (
                """{"master":{"volume":1,"muted":false},"rows":[{"key":"a","name":"A","volume":5,"muted":false,"active":true,"art":"../x"},""" +
                    """{"key":"b","name":"B","volume":5,"muted":false,"active":true,"art":7}],"outputs":[{"id":"x","name":"X"},{"id":"y"},{"name":"Z"},3],"output":5,"mic":{"muted":"yes"}}"""
                ).toByteArray(),
        )
        assertEquals(listOf(null, null), m.rows.map { it.art })
        assertEquals(listOf(MixerOutputInfo("x", "X")), m.outputs)
        assertNull(m.output)
        assertNull(m.micMuted)
        val n = MixerState.parse("""{"master":{"volume":1,"muted":false},"rows":[],"outputs":{},"output":null,"mic":null}""".toByteArray())
        assertTrue(n.outputs.isEmpty())
        assertNull(n.output)
        assertNull(n.micMuted)
    }

    @Test
    fun levelsAreReadAsUnsignedBytes() {
        val l = MixerLevels.parse(frame("mixer_levels", DsType.MIXER_LEVELS))!!
        assertEquals(255, l.whole)
        assertArrayEquals(intArrayOf(128, 0), l.rows)
        // 長さの合わない物は読み飛ばす(飾りなので接続は切らない)
        assertNull(MixerLevels.parse(byteArrayOf(1)))
        assertNull(MixerLevels.parse(byteArrayOf(1, 2, 3)))
        assertNull(MixerLevels.parse(byteArrayOf(1, 1, 3, 4)))
    }

    @Test
    fun outputAndWatchMatchThePcVectors() {
        assertArrayEquals(frame("mixer_output", DsType.MIXER_OUTPUT), MixerOutput("0f1e2d3c4b5a").toJson())
        assertArrayEquals(frame("mixer_watch_on", DsType.MIXER_WATCH), MixerWatch(true).toJson())
        assertEquals("""{"on":false}""", String(MixerWatch(false).toJson()))
        assertEquals(RejectMsg(DsType.MIXER_OUTPUT, "not_found"), RejectMsg.parse(frame("reject_mixer_output_not_found", DsType.REJECT)))
    }

    @Test
    fun outputRefusalsSayWhatHappenedToTheDevice() {
        fun text(reason: String) = MixerPresets.refusalText(MixerPresets.refusalOf(DsType.MIXER_OUTPUT, reason)).id
        assertEquals(R.string.mixer_preset_not_found, text("not_found"))
        assertEquals(R.string.mixer_preset_write_failed, text("write_failed"))
        assertEquals(R.string.result_stopped, text("panic"))
    }

    @Test
    fun micIsMutedLikeARowAndHasNoVolume() {
        val pc = state(row("a")).copy(micMuted = false)
        assertEquals(false, MixerView.muted(pc, MixerState.MIC))
        assertEquals(true, MixerView.withMuted(pc, MixerState.MIC, true).micMuted)
        assertEquals(pc, MixerView.withVolume(pc, MixerState.MIC, 10))
        // マイクの無い PC では何も起きない
        assertNull(MixerView.muted(state(row("a")), MixerState.MIC))
        assertNull(MixerView.withMuted(state(row("a")), MixerState.MIC, true).micMuted)
    }

    // ---- 並び ----

    @Test
    fun orderIsKeptWhileAFingerIsOnAStrip() {
        val shown = listOf(row("a", 1), row("b", 2), row("c", 3))
        val next = listOf(row("d", 9), row("c", 8), row("a", 7))
        // 今の並びを守り、値は新しい物。消えた行は抜き、増えた行は後ろへ
        assertEquals(listOf(row("a", 7), row("c", 8), row("d", 9)), MixerView.keepOrder(shown, next))
        assertEquals(next, MixerView.keepOrder(emptyList(), next))
    }

    @Test
    fun throttleTellsWhetherAFingerIsOnIt() {
        val f = FaderThrottle()
        assertFalse(f.dragging)
        f.move(10, 0)
        assertTrue(f.dragging)
        f.release(10)
        assertFalse(f.dragging)
    }

    // ---- 音の高さ ----

    @Test
    fun heightFollowsPeakTimesVolumeOnADecibelScale() {
        assertEquals(1f, Meter.height(255, 100), 0.001f)
        assertEquals(0f, Meter.height(0, 100), 0f)
        assertEquals(0f, Meter.height(255, 0), 0f)
        // 半分の音量 = 約 -6 dB。48 dB の幅なら 1/8 下がる
        assertEquals(1f - 6.02f / 48f, Meter.height(255, 50), 0.002f)
        assertEquals(Meter.height(255, 50), Meter.height(128, 100), 0.005f)
        // -48 dB より小さい音は底
        assertEquals(0f, Meter.height(1, 50), 0f)
    }

    @Test
    fun metersRiseAtOnceAndFallSlowly() {
        val b = MeterBoard()
        val pc = state(row("a"), row("b"), master = MixerChannel(100, false))
        b.push(MixerLevels(255, intArrayOf(255, 0)), pc)
        b.advance(1_000)
        assertEquals(1f, b.shown("a"), 0.001f)
        assertEquals(1f, b.shown(MixerState.MASTER), 0.001f)
        assertEquals(0f, b.shown("b"), 0f)
        assertTrue(b.still) // 同じ高さが続く間は描き直さない
        // 音が止まる: すぐには落ちず、決まった速さで下がって 0 で止まる
        b.push(MixerLevels(0, intArrayOf(0, 0)), pc)
        assertFalse(b.still)
        b.advance(1_100)
        assertEquals(1f - 100 * Meter.FALL_PER_MS, b.shown("a"), 0.001f)
        var t = 1_100L
        while (!b.still && t < 10_000) b.advance(t.also { t += 16 })
        assertEquals(0f, b.shown("a"), 0f)
        assertTrue("falls to the floor in about a second", t in 1_600..2_400)
    }

    @Test
    fun aLongGapBetweenFramesDoesNotDropTheMeterToTheFloor() {
        val b = MeterBoard()
        val pc = state(row("a"))
        b.push(MixerLevels(255, intArrayOf(255)), pc)
        b.advance(1_000)
        b.push(MixerLevels(0, intArrayOf(0)), pc)
        b.advance(60_000) // 止まっていた描き手が戻った
        assertTrue(b.shown("a") > 0.7f)
    }

    @Test
    fun mutedRowsStayFlatAndAMutedMasterFlattensOnlyTheWhole() {
        val b = MeterBoard()
        b.push(MixerLevels(255, intArrayOf(255, 255)), state(row("a", muted = true), row("b"), master = MixerChannel(100, true)))
        b.advance(1_000)
        assertEquals(0f, b.shown("a"), 0f)
        assertEquals(1f, b.shown("b"), 0.001f)
        assertEquals(0f, b.shown(MixerState.MASTER), 0f)
    }

    @Test
    fun levelsOfAnotherSetOfRowsAreDropped() {
        val b = MeterBoard()
        b.push(MixerLevels(255, intArrayOf(255, 255)), state(row("a")))
        b.advance(1_000)
        assertEquals(0f, b.shown("a"), 0f)
        assertTrue(b.still)
        // 知らない行は 0
        assertEquals(0f, b.shown("nobody"), 0f)
    }

    @Test
    fun rowsThatAreGoneAreForgotten() {
        val b = MeterBoard()
        b.push(MixerLevels(0, intArrayOf(255, 0)), state(row("a"), row("b")))
        b.advance(1_000)
        b.push(MixerLevels(0, intArrayOf(0)), state(row("b")))
        assertEquals(0f, b.shown("a"), 0f)
        assertTrue(b.still) // 消えた行のために描き続けない
    }

    @Test
    fun clearDropsEverythingAtOnce() {
        val b = MeterBoard()
        b.push(MixerLevels(255, intArrayOf(255)), state(row("a")))
        b.advance(1_000)
        b.clear()
        assertEquals(0f, b.shown("a"), 0f)
        assertEquals(0f, b.shown(MixerState.MASTER), 0f)
        assertTrue(b.still)
    }

    @Test
    fun artMemoHoldsTheMixerIconsToo() {
        assertEquals(128, ArtMemo.MAX)
    }

    @Test
    fun anySoundLightsAtLeastOneOfTwentyFourSegments() {
        assertEquals(0, Meter.lit(0f))
        assertEquals(1, Meter.lit(0.001f))
        assertEquals(12, Meter.lit(0.5f))
        assertEquals(Meter.SEGMENTS, Meter.lit(1f))
        assertEquals(Meter.SEGMENTS, Meter.lit(1.5f))
    }
}
