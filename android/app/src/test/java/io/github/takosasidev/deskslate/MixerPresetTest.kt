// ミキサーの音量プリセット(MixerState の device・presets、MixerPreset 0x62、Reject forType 0x62)の読み書き。
// docs/test-vectors/frames.json の例はファイルがあれば読み、無ければ飛ばす(テストの作業フォルダは android/app)。
package io.github.takosasidev.deskslate

import io.github.takosasidev.deskslate.link.FrameCodec
import io.github.takosasidev.deskslate.link.Hex
import org.json.JSONArray
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.File

class MixerPresetTest {
    private val cases: JSONArray by lazy {
        val file = File("../../docs/test-vectors/frames.json")
        assumeTrue("frames.json はまだ無い", file.isFile)
        JSONArray(file.readText())
    }

    /** その名前の例の type と中身(枠の書き方も同じバイトになることを確かめる)。 */
    private fun frame(name: String, type: Int): ByteArray {
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            if (c.getString("name") != name) continue
            val encoded = Hex.parse(c.getString("encodedHex"))
            val f = FrameCodec.read(ByteArrayInputStream(encoded))!!
            assertEquals(name, type, f.type)
            assertArrayEquals(name, Hex.parse(c.getString("payloadHex")), f.payload)
            assertArrayEquals(name, encoded, FrameCodec.encode(f.type, f.payload))
            return f.payload
        }
        throw AssertionError("no vector $name")
    }

    @Test
    fun typeNumber() {
        assertEquals(0x62, DsType.MIXER_PRESET)
    }

    @Test
    fun mixerStateWithPresetsVector() {
        val m = MixerState.parse(frame("mixer_state_presets", DsType.MIXER_STATE))
        assertEquals(MixerChannel(40, false), m.master)
        assertEquals(listOf(MixerRow("discord.exe", "discord", 80, false, true)), m.rows)
        assertFalse(m.noDevice)
        assertEquals("ヘッドホン", m.device)
        assertEquals(
            listOf(MixerPresetInfo("p1", "イヤホン", "ヘッドホン"), MixerPresetInfo("p2", "スピーカー", "Speakers")),
            m.presets,
        )
        assertEquals("p1", m.currentPreset)
    }

    @Test
    fun oldMixerStateHasNoDeviceAndNoPresets() {
        val m = MixerState.parse("""{"master":{"volume":10,"muted":false},"rows":[],"noDevice":false}""".toByteArray())
        assertNull(m.device)
        assertTrue(m.presets.isEmpty())
        assertNull(m.currentPreset)
        // 古い例(frames.json の mixer_state)も同じ
        val v = MixerState.parse(frame("mixer_state", DsType.MIXER_STATE))
        assertNull(v.device)
        assertTrue(v.presets.isEmpty())
    }

    @Test
    fun badOptionalFieldsDoNotBreakParsing() {
        // 空の presets・device が null・id か name の無い要素は、接続を切らずに読み飛ばす
        val m = MixerState.parse(
            """{"master":{"volume":1,"muted":false},"rows":[],"noDevice":true,"device":null,"presets":[{"id":"a","name":"A","device":"X"},{"name":"no id"},{"id":"b"},7]}""".toByteArray(),
        )
        assertNull(m.device)
        assertTrue(m.noDevice)
        assertEquals(listOf(MixerPresetInfo("a", "A", "X")), m.presets)
        // currentPreset が null・空・無い時は null(今のプリセットなし)
        val base = """{"master":{"volume":1,"muted":false},"rows":[]"""
        assertNull(MixerState.parse("""$base,"currentPreset":null}""".toByteArray()).currentPreset)
        assertNull(MixerState.parse("""$base,"currentPreset":""}""".toByteArray()).currentPreset)
        assertEquals("a", MixerState.parse("""$base,"currentPreset":"a"}""".toByteArray()).currentPreset)
        assertTrue(MixerState.parse("""{"master":{"volume":1,"muted":false},"rows":[],"presets":[]}""".toByteArray()).presets.isEmpty())
    }

    @Test
    fun requiredFieldsStillRequired() {
        val r = runCatching { MixerState.parse("""{"rows":[],"device":"x","presets":[]}""".toByteArray()) }
        assertTrue(r.isFailure)
    }

    @Test
    fun mixerPresetJsonMatchesVector() {
        assertArrayEquals(frame("mixer_preset", DsType.MIXER_PRESET), MixerPreset("p1").toJson())
        assertEquals("""{"id":"p1"}""", String(MixerPreset("p1").toJson(), Charsets.UTF_8))
    }

    @Test
    fun rejectForPresetVectorRoutesToNotFoundText() {
        val r = RejectMsg.parse(frame("reject_mixer_preset_not_found", DsType.REJECT))
        assertEquals(DsType.MIXER_PRESET, r.forType)
        assertEquals("not_found", r.reason)
        assertEquals(R.string.mixer_preset_not_found, MixerPresets.refusalText(r.reason).id)
    }

    @Test
    fun refusalTexts() {
        assertEquals(R.string.mixer_preset_not_found, MixerPresets.refusalText("not_found").id)
        assertEquals(R.string.mixer_preset_write_failed, MixerPresets.refusalText("write_failed").id)
        assertEquals(R.string.result_stopped, MixerPresets.refusalText("disabled").id)
        assertEquals(R.string.result_stopped, MixerPresets.refusalText("panic").id)
        assertEquals(R.string.result_failed, MixerPresets.refusalText("something_new").id)
    }

    @Test
    fun appliedOnlyWhenStateChanges() {
        val a = MixerState(MixerChannel(40, false), emptyList(), device = "A")
        assertFalse(MixerPresets.applied(null, a))
        assertFalse(MixerPresets.applied(a, a.copy())) // 周期で届く同じ中身は数えない
        assertTrue(MixerPresets.applied(a, a.copy(device = "B")))
        assertTrue(MixerPresets.applied(a, a.copy(master = MixerChannel(55, false))))
    }

    @Test
    fun viewKeepsDeviceAndPresets() {
        val pc = MixerState(
            MixerChannel(40, false), listOf(MixerRow("a.exe", "a", 10, false, true)), device = "A", presets = listOf(MixerPresetInfo("p", "P", "A")), currentPreset = "p",
        )
        val shown = MixerView.merge(pc, mapOf("a.exe" to 90))
        assertEquals("A", shown.device)
        assertEquals(pc.presets, shown.presets)
        assertEquals("p", shown.currentPreset)
        assertEquals("A", MixerView.withVolume(pc, MixerState.MASTER, 5).device)
    }
}
