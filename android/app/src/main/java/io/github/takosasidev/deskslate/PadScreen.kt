// T5 パッド(画面設計書 §4.6): 上で「タッチパッド」と「テンキー」と「文字」(端末で打って PC に入れる。契約 §4)を切り替える。なぞる面(点の地紋、触れている指の輪)と、
// 押している間だけ効く「左」「右」。テンキーは 4 列 × 5 行(7 8 9 / … 0 . Enter + と Backspace)。指の判定は PadGesture、送信は Connector。
// タブを離れる・テンキーへ切り替える・非常停止で押せなくなる時は、押したままのボタンを離す。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp

private val GAP = 12.dp

/** パッドの 3 つの出し方(上の切り替え)。 */
private const val MODE_TOUCHPAD = 0
private const val MODE_NUMPAD = 1
private const val MODE_TEXT = 2

@Composable
fun PadTab(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    var mode by rememberSaveable { mutableStateOf(MODE_TOUCHPAD) }
    val enabled = !ui.panic
    // タブを離れた(機能が切られた・切れた)ら、押したままを離す(§10)
    DisposableEffect(Unit) { onDispose { connector.releasePadButtons() } }
    Column(modifier, verticalArrangement = Arrangement.spacedBy(16.dp)) {
        ModeSwitch(mode) { mode = it }
        if (mode == MODE_TEXT) {
            TextPane(ui, connector, enabled, Modifier.fillMaxWidth().weight(1f))
        } else if (mode == MODE_NUMPAD) {
            NumpadGrid(enabled, connector, Modifier.fillMaxWidth().weight(1f))
        } else {
            Touchpad(enabled, connector, Modifier.fillMaxWidth().weight(1f))
            Row(Modifier.fillMaxWidth().height(88.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                HoldKey(
                    stringResource(R.string.pad_left), Modifier.weight(1f).fillMaxHeight(), enabled,
                    onDown = { connector.padButton(PadInput.LEFT, true) }, onUp = { connector.padButton(PadInput.LEFT, false) },
                )
                HoldKey(
                    stringResource(R.string.pad_right), Modifier.weight(1f).fillMaxHeight(), enabled,
                    onDown = { connector.padButton(PadInput.RIGHT, true) }, onUp = { connector.padButton(PadInput.RIGHT, false) },
                )
            }
        }
    }
}

/** 「タッチパッド」「テンキー」「文字」の切り替え(選んだ物を Accent の地と字に)。 */
@Composable
private fun ModeSwitch(mode: Int, onChange: (Int) -> Unit) {
    val shape = MaterialTheme.shapes.medium
    Row(Modifier.background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(4.dp).selectableGroup()) {
        Segment(stringResource(R.string.pad_touchpad), mode == MODE_TOUCHPAD) { onChange(MODE_TOUCHPAD) }
        Segment(stringResource(R.string.pad_numpad), mode == MODE_NUMPAD) { onChange(MODE_NUMPAD) }
        Segment(stringResource(R.string.pad_text), mode == MODE_TEXT) { onChange(MODE_TEXT) }
    }
}

/**
 * 「文字」(契約 §4): 入力欄(端末のキーボード・音声入力)、「PC に打つ」と Enter のスイッチ(打てる時だけ。打てなければ理由を 1 行)、
 * 「PC のクリップボードに入れる」、「PC のクリップボードを見る」(見られる時だけ)。届いた文は下に出し、この端末のクリップボードに写せる。
 * 送れない文(長すぎる・改行を打てない)は先に理由を出して送らない。幅は 720dp まで、入りきらなければ縦にスクロール。
 */
@Composable
private fun TextPane(ui: UiState, connector: Connector, enabled: Boolean, modifier: Modifier) {
    val f = ui.features
    val typeText = f?.typeText == true
    val typeEnter = f?.typeEnter == true
    val clipRead = f?.clipRead == true
    var enter by rememberSaveable { mutableStateOf(false) }
    val text = connector.draft
    val sending = ui.textSend?.state == ScanState.SENDING
    val typeProblem = TextRules.problem(text, TextSend.TYPE, typeEnter)
    val clipProblem = TextRules.problem(text, TextSend.CLIPBOARD, typeEnter)
    val clipboard = LocalClipboardManager.current
    var copiedFor by remember { mutableStateOf<Long?>(null) }
    Box(modifier, contentAlignment = Alignment.TopCenter) {
        Column(
            Modifier.widthIn(max = 720.dp).fillMaxWidth().verticalScroll(rememberScrollState()),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            OutlinedTextField(
                value = text,
                onValueChange = connector::editDraft,
                label = { Text(stringResource(R.string.text_label)) },
                minLines = 3,
                maxLines = 8,
                textStyle = MaterialTheme.typography.bodyLarge,
                colors = OutlinedTextFieldDefaults.colors(focusedContainerColor = Palette.Bg, unfocusedContainerColor = Palette.Bg, unfocusedBorderColor = Palette.TextMuted),
                modifier = Modifier.fillMaxWidth(),
            )
            // 送る前の確かめ(打つ方を先に見る。打てない時はクリップボードの上限だけ)
            val shown = if (typeText) typeProblem else clipProblem
            when (shown) {
                TextRules.TOO_LONG -> Line(stringResource(R.string.text_too_long, if (typeText) TextRules.MAX_TYPE else TextRules.MAX_CLIPBOARD), Palette.Warning)
                TextRules.NEEDS_ENTER -> Line(stringResource(R.string.text_needs_enter), Palette.Warning)
                TextRules.TOO_MANY_BREAKS -> Line(stringResource(R.string.text_too_many_breaks, TextRules.MAX_BREAKS), Palette.Warning)
            }
            if (typeText) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    PrimaryButton(
                        stringResource(R.string.text_type), icon = Glyphs.Keyboard, enabled = enabled && !sending && typeProblem == null,
                    ) { connector.sendText(clipboard = false, enter = enter) }
                    if (typeEnter) {
                        Row(
                            Modifier.heightIn(min = 48.dp).toggleable(value = enter, role = Role.Switch, onValueChange = { enter = it }).padding(horizontal = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(stringResource(R.string.text_enter), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted)
                            Spacer(Modifier.width(12.dp))
                            Switch(
                                checked = enter, onCheckedChange = null,
                                colors = SwitchDefaults.colors(
                                    checkedThumbColor = Palette.OnAccent, checkedTrackColor = Palette.Accent,
                                    uncheckedThumbColor = Palette.TextMuted, uncheckedTrackColor = Palette.SurfaceAlt, uncheckedBorderColor = Palette.Border,
                                ),
                            )
                        }
                    }
                }
            } else {
                Line(stringResource(R.string.text_type_off), Palette.TextMuted)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                SecondaryButton(stringResource(R.string.text_clipboard_set), enabled = enabled && !sending && clipProblem == null) {
                    connector.sendText(clipboard = true, enter = false)
                }
                if (clipRead) {
                    SecondaryButton(stringResource(R.string.text_clipboard_get), enabled = enabled && ui.clip?.state != ScanState.SENDING) {
                        connector.requestClipboard()
                    }
                }
            }
            ui.textSend?.let { t ->
                val s = textStatusText(t.mode, t.state, t.reason)
                Line(stringResource(s.id, *s.args), statusColor(t.state))
            }
            ui.clip?.let { c ->
                if (c.state == ScanState.OK) {
                    Panel {
                        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(stringResource(R.string.text_clip_title), style = MaterialTheme.typography.titleMedium, color = Palette.TextMuted, modifier = Modifier.weight(1f))
                                GlyphKey(Glyphs.Close, stringResource(R.string.btn_close), enabled = true) { connector.closeClipboard() }
                            }
                            val body = c.text.orEmpty()
                            Text(
                                body.ifEmpty { stringResource(R.string.text_clip_empty) }, style = MaterialTheme.typography.bodyLarge,
                                color = if (body.isEmpty()) Palette.TextMuted else Palette.Text,
                            )
                            if (body.isNotEmpty()) {
                                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                                    SecondaryButton(stringResource(R.string.text_copy_here)) {
                                        clipboard.setText(AnnotatedString(body))
                                        copiedFor = c.requestId
                                    }
                                    if (copiedFor == c.requestId) Line(stringResource(R.string.text_copied_here), Palette.Accent)
                                }
                            }
                        }
                    }
                } else {
                    val s = textStatusText(null, c.state, c.reason)
                    Line(stringResource(s.id, *s.args), statusColor(c.state))
                }
            }
        }
    }
}

@Composable
private fun Line(text: String, color: Color) {
    Text(text, style = MaterialTheme.typography.bodyMedium, color = color)
}

private fun statusColor(state: ScanState): Color = when (state) {
    ScanState.OK -> Palette.Accent
    ScanState.SENDING -> Palette.TextMuted
    else -> Palette.Warning
}

@Composable
private fun Segment(label: String, selected: Boolean, onClick: () -> Unit) {
    Box(
        Modifier.heightIn(min = 48.dp).clip(MaterialTheme.shapes.small)
            .background(if (selected) Palette.Accent.copy(alpha = 0.18f) else Color.Transparent)
            .selectable(selected = selected, role = Role.Tab, onClick = onClick)
            .padding(horizontal = 24.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(label, style = MaterialTheme.typography.labelLarge, color = if (selected) Palette.Accent else Palette.TextMuted)
    }
}

/** なぞる面: 暗い地に点の地紋。触れている指の所に輪を描く。触れていない間は使い方の文。 */
@Composable
private fun Touchpad(enabled: Boolean, connector: Connector, modifier: Modifier) {
    val slop = with(LocalDensity.current) { PadGesture.SLOP_DP.dp.toPx() }
    var touches by remember { mutableStateOf(emptyList<Offset>()) }
    val idle by remember { derivedStateOf { touches.isEmpty() } }
    val shape = MaterialTheme.shapes.large
    Box(
        modifier.clip(shape).background(Palette.Bg).border(1.dp, Palette.Border, shape)
            .pointerInput(enabled, slop) {
                if (!enabled) return@pointerInput
                val gesture = PadGesture(slop)
                try {
                    awaitPointerEventScope {
                        while (true) {
                            val e = awaitPointerEvent()
                            val t = e.changes.firstOrNull()?.uptimeMillis ?: continue
                            val out = gesture.event(t, e.changes.map { PadPointer(it.id.value, it.position.x, it.position.y, it.pressed) })
                            e.changes.forEach { it.consume() }
                            touches = e.changes.filter { it.pressed }.map { it.position }
                            out.forEach(connector::padOut)
                        }
                    }
                } finally {
                    touches = emptyList()
                }
            }
            .drawBehind {
                val step = 28.dp.toPx()
                val r = 1.5.dp.toPx()
                var y = step / 2
                while (y < size.height) {
                    var x = step / 2
                    while (x < size.width) {
                        drawCircle(Palette.Border, r, Offset(x, y))
                        x += step
                    }
                    y += step
                }
                touches.forEach {
                    drawCircle(Palette.Accent.copy(alpha = 0.14f), 36.dp.toPx(), it)
                    drawCircle(Palette.Accent.copy(alpha = 0.6f), 36.dp.toPx(), it, style = Stroke(2.dp.toPx()))
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        if (idle) {
            Text(
                stringResource(R.string.pad_hint), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted,
                textAlign = TextAlign.Center, modifier = Modifier.widthIn(max = 560.dp).padding(32.dp),
            )
        }
    }
}

/** テンキーの 17 個。数字は暗い鍵、演算は青、Enter は Accent、Backspace は Warning の色。幅は 640dp まで。 */
@Composable
private fun NumpadGrid(enabled: Boolean, connector: Connector, modifier: Modifier) {
    val digit = MaterialTheme.typography.headlineMedium.copy(fontFamily = FontFamily.Monospace)
    val word = MaterialTheme.typography.titleMedium
    val enter = stringResource(R.string.pad_enter)
    val backspace = stringResource(R.string.pad_backspace)
    Box(modifier, contentAlignment = Alignment.Center) {
        Column(Modifier.widthIn(max = 640.dp).fillMaxWidth().fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(GAP)) {
            Numpad.ROWS.forEach { row ->
                Row(Modifier.fillMaxWidth().weight(1f), horizontalArrangement = Arrangement.spacedBy(GAP)) {
                    row.forEach { name ->
                        val (label, style, color) = when (name) {
                            "NumEnter" -> Triple(enter, word, Palette.Accent)
                            "Backspace" -> Triple(backspace, word, Palette.Warning)
                            "NumDivide", "NumMultiply", "NumSubtract", "NumAdd" -> Triple(Numpad.label(name), digit, Palette.Connecting)
                            else -> Triple(Numpad.label(name), digit, null)
                        }
                        TextKey(label, Modifier.weight(1f).fillMaxHeight(), style, color, enabled) { connector.padKey(name) }
                    }
                }
            }
        }
    }
}
