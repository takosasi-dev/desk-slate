// T2 ミキサー(画面設計書 §4.3): 左に固定の「全体」、右に行ごとの縦のフェーダー(入りきらなければ横にスクロール)と消音の鍵。
// フェーダーは上下になぞった分だけ動く(触れただけでは値が跳ばない)。消音中はフェーダーを薄く、音を出していない行は名前を薄く。
// 行が無い・デバイスが無いときの文。状態と送信(間引き)は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlin.math.roundToInt

/** 1 本の幅と、つまみの大きさ。 */
private val STRIP = 120.dp
private val KNOB_W = 48.dp
private val KNOB_H = 28.dp

/** 上にプリセットの列(PC に保存した物がある時だけ。デバイスが無い時も出す)、下にフェーダー。 */
@Composable
fun MixerTab(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    val m = ui.mixer
    if (m == null || m.presets.isEmpty()) {
        MixerBody(ui, connector, modifier)
        return
    }
    Column(modifier, verticalArrangement = Arrangement.spacedBy(12.dp)) {
        PresetRow(ui, m, connector)
        MixerBody(ui, connector, Modifier.weight(1f).fillMaxWidth())
    }
}

/** 高さ 64dp の 1 行: 左に今の出力(断られた時はその文)、右に横へ流れるプリセットの鍵。非常停止中と返事待ちの間は押せない。 */
@Composable
private fun PresetRow(ui: UiState, m: MixerState, connector: Connector) {
    val enabled = !ui.panic && ui.presetPending == null
    val note = ui.presetRefused?.let { MixerPresets.refusalText(it) }
    Row(Modifier.fillMaxWidth().height(64.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        val label = when {
            note != null -> stringResource(note.id, *note.args)
            !m.device.isNullOrBlank() -> stringResource(R.string.mixer_output, m.device)
            else -> null
        }
        if (label != null) {
            Text(
                label, style = MaterialTheme.typography.titleMedium, color = if (note != null) Palette.Warning else Palette.TextMuted,
                maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.widthIn(max = 220.dp),
            )
        }
        Row(Modifier.weight(1f).fillMaxHeight().horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            m.presets.forEach { p ->
                key(p.id) {
                    ContentKey(
                        Modifier.widthIn(min = 140.dp, max = 240.dp).fillMaxHeight(),
                        color = if (m.device != null && m.device == p.device) Palette.Accent else null,
                        enabled = enabled, onClick = { connector.mixerPreset(p.id) },
                    ) {
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            Text(p.name, style = MaterialTheme.typography.titleMedium, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(
                                if (ui.presetPending == p.id) stringResource(R.string.mixer_preset_applying) else p.device,
                                style = MaterialTheme.typography.labelSmall, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun MixerBody(ui: UiState, connector: Connector, modifier: Modifier) {
    val m = ui.mixer
    val enabled = !ui.panic
    when {
        m == null -> Centered(modifier) {
            StateDot(Tone.BUSY, size = 20.dp)
            Note(stringResource(R.string.mixer_waiting))
        }
        m.noDevice -> Centered(modifier) {
            Glyphs.icon("mute")?.let { GlyphBadge(it, Palette.TextMuted) }
            Note(stringResource(R.string.mixer_no_device))
        }
        else -> Row(modifier, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            ChannelStrip(
                stringResource(R.string.mixer_master), MixerState.MASTER, m.master.volume, m.master.muted,
                active = true, master = true, enabled = enabled, connector = connector,
            )
            Box(Modifier.fillMaxHeight().width(1.dp).background(Palette.Border))
            if (m.rows.isEmpty()) {
                Centered(Modifier.weight(1f).fillMaxHeight()) {
                    Glyphs.icon("volumeDown")?.let { GlyphBadge(it, Palette.TextMuted) }
                    Note(stringResource(R.string.mixer_no_rows))
                }
            } else {
                Row(
                    Modifier.weight(1f).fillMaxHeight().horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    m.rows.forEach { r ->
                        key(r.key) { ChannelStrip(r.name, r.key, r.volume, r.muted, r.active, master = false, enabled = enabled, connector = connector) }
                    }
                }
            }
        }
    }
}

@Composable
private fun Centered(modifier: Modifier, content: @Composable () -> Unit) {
    Box(modifier, contentAlignment = Alignment.Center) {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) { content() }
    }
}

@Composable
private fun Note(text: String) {
    Text(
        text, style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center,
        modifier = Modifier.widthIn(max = 560.dp).padding(horizontal = 24.dp),
    )
}

/** 1 本の卓: 名前、フェーダー、値(等幅)、消音の鍵。「全体」は枠を Accent にして区別する。 */
@Composable
private fun ChannelStrip(
    name: String, key: String, volume: Int, muted: Boolean, active: Boolean, master: Boolean, enabled: Boolean, connector: Connector,
) {
    val shape = MaterialTheme.shapes.large
    Column(
        Modifier.width(STRIP).fillMaxHeight()
            .background(Palette.Surface, shape)
            .border(1.dp, if (master) Palette.Accent.copy(alpha = 0.45f) else Palette.Border, shape)
            .padding(horizontal = 8.dp, vertical = 12.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center,
            color = when {
                master -> Palette.Accent
                active -> Palette.Text
                else -> Palette.TextMuted.copy(alpha = 0.7f) // 音を出していない(固定した)行
            },
            modifier = Modifier.fillMaxWidth(),
        )
        Fader(
            name, volume, muted, enabled,
            onMove = { connector.mixerMove(key, it) }, onRelease = { connector.mixerRelease(key) },
            modifier = Modifier.weight(1f).fillMaxWidth(),
        )
        Text(
            volume.toString(), fontSize = 22.sp, fontFamily = FontFamily.Monospace,
            color = if (muted) Palette.TextMuted else Palette.Text,
        )
        TextKey(
            stringResource(if (muted) R.string.mixer_muted else R.string.mixer_mute),
            Modifier.fillMaxWidth().height(52.dp), MaterialTheme.typography.labelLarge,
            color = if (muted) Palette.Warning else null, enabled = enabled,
        ) { connector.mixerToggleMute(key) }
    }
}

/**
 * 縦のフェーダー: 溝と目盛り(10 ごと、0・50・100 は長く)、下から値までの塗り、つまみ。上下になぞった分だけ値が動き
 * (溝の長さ = 100)、離したら [onRelease]。横になぞるのは外の横スクロールに渡す。読み上げでは 0〜100 の進み具合として扱える。
 */
@Composable
private fun Fader(
    name: String, volume: Int, muted: Boolean, enabled: Boolean,
    onMove: (Int) -> Unit, onRelease: () -> Unit, modifier: Modifier,
) {
    val vol by rememberUpdatedState(volume)
    val move by rememberUpdatedState(onMove)
    val release by rememberUpdatedState(onRelease)
    val fill = if (muted) Palette.TextMuted.copy(alpha = 0.35f) else Palette.Accent
    Canvas(
        modifier
            .semantics {
                contentDescription = name
                progressBarRangeInfo = ProgressBarRangeInfo(volume.toFloat(), 0f..100f)
                if (enabled) {
                    setProgress { v ->
                        move(v.roundToInt().coerceIn(0, 100))
                        release()
                        true
                    }
                }
            }
            .pointerInput(enabled) {
                if (!enabled) return@pointerInput
                var start = 0
                var last = 0
                var total = 0f
                // 作り直される時(非常停止・行が消える・タブが替わる)は終わりの知らせが来ないので、finally でも離す(二重でも何もしない)
                try {
                    detectVerticalDragGestures(
                        onDragStart = {
                            start = vol
                            last = vol
                            total = 0f
                        },
                        onDragEnd = { release() },
                        onDragCancel = { release() },
                        onVerticalDrag = { change, dy ->
                            change.consume()
                            total += dy
                            val track = size.height - KNOB_H.toPx()
                            val v = (start - total / track * 100f).roundToInt().coerceIn(0, 100)
                            if (v != last) {
                                last = v
                                move(v)
                            }
                        },
                    )
                } finally {
                    release()
                }
            },
    ) {
        val kh = KNOB_H.toPx()
        val kw = KNOB_W.toPx()
        val top = kh / 2
        val track = size.height - kh
        val cx = size.width / 2
        val y = top + (1f - volume / 100f) * track
        val slot = 10.dp.toPx()
        // 目盛り(溝の左)
        for (i in 0..10) {
            val ty = top + i / 10f * track
            val len = if (i % 5 == 0) 14.dp.toPx() else 7.dp.toPx()
            val x1 = cx - kw / 2 - 4.dp.toPx()
            drawLine(Palette.Border, Offset(x1 - len, ty), Offset(x1, ty), 1.5.dp.toPx())
        }
        // 溝と、下から値までの塗り
        drawRoundRect(Palette.Bg, Offset(cx - slot / 2, top), Size(slot, track), CornerRadius(slot / 2))
        drawRoundRect(Palette.Border, Offset(cx - slot / 2, top), Size(slot, track), CornerRadius(slot / 2), style = Stroke(1.dp.toPx()))
        val inner = 4.dp.toPx()
        if (volume > 0) drawRoundRect(fill, Offset(cx - inner / 2, y), Size(inner, top + track - y), CornerRadius(inner / 2))
        // つまみ: 下に影、上の縁が明るい面、真ん中に指標の線
        val k = CornerRadius(6.dp.toPx())
        drawRoundRect(Palette.KeyShade, Offset(cx - kw / 2, y - kh / 2 + 3.dp.toPx()), Size(kw, kh), k)
        drawRoundRect(Palette.KeyEdge, Offset(cx - kw / 2, y - kh / 2), Size(kw, kh), k)
        drawRoundRect(Palette.SurfaceAlt, Offset(cx - kw / 2, y - kh / 2 + 1.5.dp.toPx()), Size(kw, kh - 1.5.dp.toPx()), k)
        drawLine(if (muted) Palette.TextMuted else Palette.Accent, Offset(cx - kw / 2 + 8.dp.toPx(), y), Offset(cx + kw / 2 - 8.dp.toPx(), y), 2.dp.toPx())
    }
}
