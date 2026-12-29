// T2 ミキサー(画面設計書 §4.3): 幅いっぱいの卓。左に全体、右にマイクの消音、間にアプリの列(入りきらなければ横に流す)。1 列は上から絵・名前・
// 縦のフェーダーと音の高さの柱・数字・消音の鍵。上の行の道具(出力先・プリセット・元に戻す・保存)と、その小窓の中身もここに置く(枠は Shell)。
// フェーダーはなぞった分だけ動く。状態と送信(間引き)は Connector が持つ。音の高さは描く段でだけ読む(毎秒 60 回の組み直しにしない)。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableIntState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** つまみの大きさ(狭い列では幅を縮める)と、音の高さの柱の幅。 */
private val KNOB_W = 48.dp
private val KNOB_H = 28.dp
private val METER_W = 12.dp

/** 柱の点いている段の数(行の key ごと)。描く段で読むので、変わった柱だけが描き直しになる。 */
private class MeterLights {
    private val lit = HashMap<String, MutableIntState>()

    fun of(key: String): MutableIntState = lit.getOrPut(key) { mutableIntStateOf(0) }

    fun show(board: MeterBoard) {
        for ((k, s) in lit) s.intValue = Meter.lit(board.shown(k))
    }
}

@Composable
fun MixerTab(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    val m = ui.mixer
    val lights = remember { MeterLights() }
    val watching = ui.mixerMeters && ui.link == Link.ON && !LocalCovered.current
    // 見ている間だけ PC に高さを送ってもらう(タブを離れた・設定を開いた・時計が覆ったらやめる)
    DisposableEffect(watching) {
        if (watching) connector.watchMeters(true)
        onDispose { if (watching) connector.watchMeters(false) }
    }
    LaunchedEffect(watching) {
        val board = connector.meters
        lights.show(board)
        while (watching) {
            withFrameMillis {
                board.advance(it)
                lights.show(board)
            }
            if (board.still) board.next() // 音が鳴っていない間は、コマを数えない
        }
    }
    when {
        m == null -> EmptyState(stringResource(R.string.mixer_waiting), modifier, busy = true)
        m.noDevice -> EmptyState(stringResource(R.string.mixer_no_device), modifier, Glyphs.icon("mute"))
        else -> Console(m, ui.buttonArt, if (ui.mixerMeters) lights else null, ui.usable, connector, modifier)
    }
}

/** 列を並べる。幅は Strips が決める(全部入れば幅いっぱい、入らなければアプリの列だけ横に流れる)。 */
@Composable
private fun Console(m: MixerState, arts: Map<String, ImageBitmap>, lights: MeterLights?, enabled: Boolean, connector: Connector, modifier: Modifier) {
    BoxWithConstraints(modifier) {
        val (strip, mic) = Strips.widths(maxWidth.value, m.micMuted != null, m.rows.size)
        val width = strip.dp
        Row(Modifier.fillMaxSize(), Arrangement.spacedBy(Strips.GAP.dp, Alignment.CenterHorizontally)) {
            Strip(
                stringResource(R.string.mixer_master), MixerState.MASTER, m.master.volume, m.master.muted, active = true,
                glyph = Glyphs.Sound, art = null, lights?.of(MixerState.MASTER), enabled, connector, width,
            )
            if (m.rows.isEmpty()) {
                EmptyState(stringResource(R.string.mixer_no_rows), Modifier.weight(1f).fillMaxHeight(), Glyphs.Sound)
            } else {
                Row(Modifier.weight(1f, fill = false).fillMaxHeight().horizontalScroll(rememberScrollState()), Arrangement.spacedBy(Strips.GAP.dp)) {
                    m.rows.forEach { r ->
                        key(r.key) {
                            Strip(
                                r.name, r.key, r.volume, r.muted, r.active,
                                glyph = if (r.key == SYSTEM) Glyphs.Monitor else null, art = r.art?.let { arts[it] }, lights?.of(r.key), enabled, connector, width,
                            )
                        }
                    }
                }
            }
            m.micMuted?.let { MicStrip(it, enabled, mic.dp) { connector.mixerToggleMute(MixerState.MIC) } }
        }
    }
}

/** Windows の音の行の key(PC の MixerService と同じ)。 */
private const val SYSTEM = "system"

/** 1 本の列。「全体」は枠と名前を Accent にして区別する。音を出していない行は名前を薄く。 */
@Composable
private fun Strip(
    name: String, key: String, volume: Int, muted: Boolean, active: Boolean, glyph: ImageVector?, art: ImageBitmap?, light: MutableIntState?,
    enabled: Boolean, connector: Connector, width: Dp,
) {
    val master = key == MixerState.MASTER
    val shape = MaterialTheme.shapes.large
    val pos = rememberFaderPos(volume)
    val silent = stringResource(R.string.mixer_silent)
    Column(
        Modifier.width(width).fillMaxHeight().background(Palette.Surface, shape)
            .border(if (master) 1.5.dp else 1.dp, if (master) Palette.Accent.copy(alpha = 0.6f) else Palette.Border, shape)
            .padding(horizontal = 8.dp, vertical = 12.dp),
        Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally,
    ) {
        ChannelMark(name, glyph, art, if (master) Palette.Accent else Palette.TextMuted)
        Text(
            name, fontSize = 16.sp, lineHeight = 21.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center,
            color = if (master) Palette.Accent else if (active) Palette.Text else Palette.TextMuted.copy(alpha = 0.75f),
            modifier = Modifier.fillMaxWidth().semantics { if (!active) stateDescription = silent },
        )
        Row(Modifier.weight(1f).fillMaxWidth(), Arrangement.spacedBy(6.dp)) {
            FaderArea(
                stringResource(R.string.mixer_volume_desc, name), volume, pos, enabled, vertical = true, knob = KNOB_H,
                onMove = { connector.mixerMove(key, it) }, onRelease = { connector.mixerRelease(key) }, modifier = Modifier.weight(1f).fillMaxHeight(),
            ) { fader(it, muted) }
            light?.let { MeterColumn(it) }
        }
        Text(pos.number.toString(), fontSize = 26.sp, lineHeight = 32.sp, fontFamily = FontFamily.Monospace, color = if (muted) Palette.TextMuted else Palette.Text)
        MuteKey(muted, stringResource(if (muted) R.string.mixer_unmute_desc else R.string.mixer_mute_desc, name), wide = width >= 124.dp, enabled) { connector.mixerToggleMute(key) }
    }
}

/** 列の頭の印: 届いた絵、記号、無ければ名前の 1 文字目。 */
@Composable
private fun ChannelMark(name: String, glyph: ImageVector?, art: ImageBitmap?, tint: Color) {
    Box(Modifier.size(44.dp), contentAlignment = Alignment.Center) {
        when {
            art != null -> Image(art, contentDescription = null, modifier = Modifier.size(40.dp))
            glyph != null -> Icon(glyph, contentDescription = null, tint = tint, modifier = Modifier.size(32.dp))
            else -> Box(Modifier.size(40.dp).background(Palette.SurfaceAlt, MaterialTheme.shapes.small), contentAlignment = Alignment.Center) {
                Text(name.take(1).uppercase(), fontSize = 20.sp, fontWeight = FontWeight.SemiBold, color = Palette.TextMuted)
            }
        }
    }
}

/** 消音の鍵。消音中は Warning の色と「消音中」の字(広い列では記号も)。 */
@Composable
private fun MuteKey(muted: Boolean, desc: String, wide: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val ink = if (muted) Palette.Warning else Palette.Text
    ContentKey(Modifier.fillMaxWidth().height(BUTTON_HEIGHT).semantics { contentDescription = desc }, if (muted) Palette.Warning else null, enabled, onClick) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (wide) Icon(if (muted) Glyphs.icon("mute")!! else Glyphs.Sound, contentDescription = null, tint = ink, modifier = Modifier.size(20.dp))
            BarText(stringResource(if (muted) R.string.mixer_muted else R.string.mixer_mute), color = ink)
        }
    }
}

/** 縦のフェーダー: 溝の左に目盛り(10 ごと。0・50・100 は長く)、下から値までの塗り、つまみ。消音中は塗りを灰色に。 */
private fun DrawScope.fader(value: Float, muted: Boolean) {
    val kh = KNOB_H.toPx()
    val kw = minOf(KNOB_W.toPx(), size.width - 22.dp.toPx())
    val top = kh / 2
    val track = size.height - kh
    val cx = size.width / 2
    val y = top + (1f - value / 100f) * track
    val slot = 10.dp.toPx()
    val x1 = cx - kw / 2 - 3.dp.toPx()
    val long = minOf(14.dp.toPx(), x1)
    for (i in 0..10) {
        val ty = top + i / 10f * track
        drawLine(Palette.Border, Offset(x1 - if (i % 5 == 0) long else long / 2, ty), Offset(x1, ty), 1.5.dp.toPx())
    }
    drawRoundRect(Palette.Bg, Offset(cx - slot / 2, top), Size(slot, track), CornerRadius(slot / 2))
    drawRoundRect(Palette.Border, Offset(cx - slot / 2, top), Size(slot, track), CornerRadius(slot / 2), style = Stroke(1.dp.toPx()))
    val inner = 4.dp.toPx()
    if (value > 0.5f) drawRoundRect(if (muted) Palette.TextMuted.copy(alpha = 0.35f) else Palette.Accent, Offset(cx - inner / 2, y), Size(inner, top + track - y), CornerRadius(inner / 2))
    knob(Offset(cx - kw / 2, y - kh / 2), Size(kw, kh))
    drawLine(if (muted) Palette.TextMuted else Palette.Accent, Offset(cx - kw / 2 + 8.dp.toPx(), y), Offset(cx + kw / 2 - 8.dp.toPx(), y), 2.dp.toPx())
}

/** 音の高さの柱: 下から点く 24 段(下の 18 段は Accent、その上 4 段は Warning、上の 2 段は Danger)。溝の長さにそろえる。 */
@Composable
private fun MeterColumn(light: MutableIntState) {
    Canvas(Modifier.width(METER_W).fillMaxHeight()) {
        val lit = light.intValue
        val pad = KNOB_H.toPx() / 2
        val step = (size.height - pad * 2) / Meter.SEGMENTS
        val h = step * 0.68f
        val k = CornerRadius(minOf(h / 2, 2.dp.toPx()))
        for (i in 0 until Meter.SEGMENTS) {
            val color = when {
                i >= lit -> Palette.Border.copy(alpha = 0.55f)
                i >= 22 -> Palette.Danger
                i >= 18 -> Palette.Warning
                else -> Palette.Accent
            }
            drawRoundRect(color, Offset(0f, size.height - pad - (i + 1) * step + (step - h) / 2), Size(size.width, h), k)
        }
    }
}

/** 既定のマイクの消音: 名前の下を 1 つの大きな鍵にする(会議中に探さずに押せるように)。 */
@Composable
private fun MicStrip(muted: Boolean, enabled: Boolean, width: Dp, onClick: () -> Unit) {
    val shape = MaterialTheme.shapes.large
    val name = stringResource(R.string.mixer_mic)
    val desc = stringResource(if (muted) R.string.mixer_unmute_desc else R.string.mixer_mute_desc, name)
    val ink = if (muted) Palette.Warning else Palette.Text
    Column(
        Modifier.width(width).fillMaxHeight().background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(horizontal = 8.dp, vertical = 12.dp),
        Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally,
    ) {
        Text(name, fontSize = dpSp(Fit.size(Fit.units(name), width.value - 18, 16f)), lineHeight = 21.sp, fontWeight = FontWeight.SemiBold, color = Palette.Text, maxLines = 1, softWrap = false)
        ContentKey(Modifier.weight(1f).fillMaxWidth().semantics { contentDescription = desc }, if (muted) Palette.Warning else null, enabled, onClick) {
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Icon(Glyphs.icon(if (muted) "micOff" else "mic")!!, contentDescription = null, tint = ink, modifier = Modifier.size(48.dp))
                val state = stringResource(if (muted) R.string.mixer_muted else R.string.mixer_mic_on)
                Text(state, fontSize = dpSp(Fit.size(Fit.units(state), width.value - 42, 16f)), style = MaterialTheme.typography.labelLarge, color = ink, maxLines = 1, softWrap = false) // 42 = 列と鍵の余白と枠
            }
        }
    }
}

// ---- 上の行の道具と小窓 ----

/**
 * 出力先を選ぶ鍵(断られた時は 3 秒その理由)・プリセットを選ぶ鍵(今のプリセットがあれば灯とその名前)・元に戻す(当ててから 60 秒の間)・保存(PC が受ける時)。
 * 非常停止中と返事待ちの間は押せない。[narrow] では元に戻すと保存を記号だけにする。
 */
@Composable
fun RowScope.MixerTools(ui: UiState, m: MixerState, narrow: Boolean, connector: Connector, onOpen: (Sheet) -> Unit) {
    val pending = ui.presetPending
    val enabled = ui.usable && pending == null
    val note = ui.presetRefused?.let { MixerPresets.refusalText(it) }
    val applying = stringResource(R.string.mixer_preset_applying)
    val device = m.outputs.firstOrNull { it.id == m.output }?.name ?: m.device.orEmpty()
    val picker = Modifier.weight(1f, fill = false).widthIn(max = 260.dp)
    when {
        note != null -> BarText(text(note), Modifier.weight(1f, fill = false), Palette.Warning)
        m.outputs.isNotEmpty() -> {
            val title = stringResource(R.string.mixer_output_choose)
            BarKey(picker.semantics { contentDescription = "$title: $device" }, enabled, fill = true, onClick = { onOpen(Sheet.OUTPUT) }) {
                Icon(Glyphs.Sound, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(20.dp))
                BarText(if (pending == MixerPresets.OUTPUT) applying else device.ifEmpty { title }, Modifier.weight(1f))
                Icon(Glyphs.Down, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(18.dp))
            }
        }
        device.isNotEmpty() -> BarText(stringResource(R.string.mixer_output, device), Modifier.weight(1f, fill = false), Palette.TextMuted)
    }
    if (m.presets.isNotEmpty()) {
        val choose = stringResource(R.string.mixer_preset_choose)
        // 今のプリセット(PC が最後に当てた・保存した物。音量を変えると PC が自動で保存する)
        val current = m.presets.firstOrNull { it.id == m.currentPreset }
        val waiting = pending != null && pending != MixerPresets.OUTPUT
        BarKey(picker.semantics { contentDescription = if (current == null) choose else "$choose: ${current.name}" }, enabled, fill = true, onClick = { onOpen(Sheet.PRESET) }) {
            if (current != null && !waiting) Lamp(Palette.Accent, lit = true, diameter = 12.dp)
            BarText(if (waiting) if (pending == MixerPresets.SAVE) stringResource(R.string.mixer_saving) else applying else current?.name ?: choose, Modifier.weight(1f))
            Icon(Glyphs.Down, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(18.dp))
        }
    }
    if (m.canUndo) ToolKey(Glyphs.Undo, stringResource(R.string.mixer_undo), stringResource(R.string.mixer_undo_desc), narrow, enabled, connector::mixerUndo)
    if (m.canSave) ToolKey(Glyphs.Save, stringResource(R.string.mixer_save), stringResource(R.string.mixer_save_desc), narrow, enabled) { onOpen(Sheet.SAVE) }
}

@Composable
private fun ToolKey(glyph: ImageVector, label: String, desc: String, narrow: Boolean, enabled: Boolean, onClick: () -> Unit) {
    BarKey(Modifier.semantics { contentDescription = desc }, enabled, onClick = onClick) {
        Icon(glyph, contentDescription = null, tint = Palette.Text, modifier = Modifier.size(20.dp))
        if (!narrow) BarText(label)
    }
}

/** 音の出力先を選ぶ小窓の中身。 */
@Composable
fun OutputPicker(m: MixerState, onPick: (String) -> Unit) {
    m.outputs.forEach { o -> PickRow(o.name, null, o.id == m.output) { onPick(o.id) } }
}

/** プリセットを選ぶ小窓の中身(名前と、その再生デバイス)。 */
@Composable
fun PresetPicker(m: MixerState, onPick: (String) -> Unit) {
    m.presets.forEach { p -> PickRow(p.name, p.device, p.id == m.currentPreset) { onPick(p.id) } }
}

/** 選ぶ物の 1 行。今の物は点いた灯と青緑の字(ほかは同じ幅の空きで頭をそろえる)。 */
@Composable
private fun PickRow(name: String, detail: String?, current: Boolean, onClick: () -> Unit) {
    val lit = stringResource(R.string.panel_lit_state)
    Row(
        Modifier.fillMaxWidth().heightIn(min = 60.dp).semantics { if (current) stateDescription = lit }.clickable(role = Role.Button, onClick = onClick).padding(horizontal = 8.dp, vertical = 6.dp),
        Arrangement.spacedBy(14.dp), Alignment.CenterVertically,
    ) {
        Box(Modifier.size(14.dp)) { if (current) Lamp(Palette.Accent, lit = true) }
        Column(Modifier.weight(1f)) {
            Text(name, style = MaterialTheme.typography.titleMedium, color = if (current) Palette.Accent else Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (!detail.isNullOrBlank()) Text(detail, fontSize = 14.sp, lineHeight = 19.sp, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

/**
 * 「今の音量を保存」の小窓の中身: 名前(20 文字まで。最初は今の出力の名前)を入れて保存する。名前はログに書かない。
 * 切れている間([enabled] が偽)は、打った名前を残して待つ。
 */
@Composable
fun PresetSaver(m: MixerState, enabled: Boolean, onSave: (String) -> Unit) {
    var name by rememberSaveable { mutableStateOf(MixerPresets.cleanName(m.device.orEmpty()).orEmpty()) }
    val ok = enabled && MixerPresets.cleanName(name) != null
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        // 欄とボタンを 1 行に(横向きでキーボードが出ても、両方見えるように)
        Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(12.dp), Alignment.Bottom) {
            OutlinedTextField(
                value = name,
                // 打っている途中で切ると日本語の変換が崩れるので、ここでは切らない(送る時に cleanName が 20 文字で切る)
                onValueChange = { name = it },
                isError = name.length > MixerPresets.MAX_NAME,
                label = { Text(stringResource(R.string.mixer_save_name, MixerPresets.MAX_NAME)) },
                singleLine = true,
                textStyle = MaterialTheme.typography.bodyLarge,
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
                keyboardActions = KeyboardActions(onDone = { if (ok) onSave(name) }),
                colors = OutlinedTextFieldDefaults.colors(focusedContainerColor = Palette.Bg, unfocusedContainerColor = Palette.Bg, unfocusedBorderColor = Palette.TextMuted),
                modifier = Modifier.weight(1f),
            )
            PrimaryButton(stringResource(R.string.mixer_save_ok), enabled = ok) { onSave(name) }
        }
        Text(stringResource(R.string.mixer_save_note), fontSize = 15.sp, lineHeight = 22.sp, color = Palette.TextMuted)
    }
}
