// T5 パッド(画面設計書 §4.6): タッチパッド・テンキー・文字(端末で打って PC に入れる。契約 §4)。どれを出すかは上の行の切り替え(Shell)が決める。なぞる面(点の地紋、触れている指の輪)と、
// 押している間だけ効く「左」「右」。テンキーは 4 列 × 5 行(7 8 9 / … 0 . Enter + と Backspace)。指の判定は PadGesture、送信は Connector。
// タブを離れる・テンキーへ切り替える・非常停止で押せなくなる時は、押したままのボタンを離す。
package io.github.takosasidev.deskslate

import android.content.res.Configuration
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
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
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch

private val GAP = 12.dp

/** パッドの 3 つの出し方(上の行の切り替えの順)。 */
const val PAD_TOUCH = 0
const val PAD_NUM = 1
const val PAD_TEXT = 2

@Composable
fun PadTab(ui: UiState, connector: Connector, mode: Int, modifier: Modifier = Modifier) {
    val enabled = ui.usable
    // タブを離れた(機能が切られた・切れた)ら、押したままを離す(§10)
    DisposableEffect(Unit) { onDispose { connector.releasePadButtons() } }
    when (mode) {
        PAD_TEXT -> TextPane(ui, connector, enabled, modifier)
        PAD_NUM -> NumpadGrid(enabled, connector, modifier)
        else -> Column(modifier, verticalArrangement = Arrangement.spacedBy(GAP)) {
            Touchpad(enabled, connector, Modifier.fillMaxWidth().weight(1f))
            Row(Modifier.fillMaxWidth().height(88.dp), horizontalArrangement = Arrangement.spacedBy(GAP)) {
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

/**
 * 「文字」(契約 §4): 入力欄(端末のキーボード・音声入力)、「PC に打つ」と Enter のスイッチ(打てる時だけ。打てなければ理由を 1 行)、
 * 「PC のクリップボードに入れる」、「PC のクリップボードを見る」(見られる時だけ)。届いた文は下に出し、この端末のクリップボードに写せる。
 * 送れない文(長すぎる・改行を打てない)は先に理由を出して送らない。広い画面では左が欄、右が操作。キーボードが出ている間は、残りの高さに縮む。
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
    val field: @Composable (Modifier) -> Unit = { m ->
        OutlinedTextField(
            value = text,
            onValueChange = connector::editDraft,
            label = { Text(stringResource(R.string.text_label)) },
            textStyle = MaterialTheme.typography.bodyLarge,
            colors = OutlinedTextFieldDefaults.colors(focusedContainerColor = Palette.Bg, unfocusedContainerColor = Palette.Bg, unfocusedBorderColor = Palette.TextMuted),
            modifier = m,
        )
    }
    val controls: @Composable (Modifier) -> Unit = { m ->
        Column(m.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            // 送る前の確かめ(打つ方を先に見る。打てない時はクリップボードの上限だけ)
            val shown = if (typeText) typeProblem else clipProblem
            when (shown) {
                TextRules.TOO_LONG -> Line(stringResource(R.string.text_too_long, if (typeText) TextRules.MAX_TYPE else TextRules.MAX_CLIPBOARD), Palette.Warning)
                TextRules.NEEDS_ENTER -> Line(stringResource(R.string.text_needs_enter), Palette.Warning)
                TextRules.TOO_MANY_BREAKS -> Line(stringResource(R.string.text_too_many_breaks, TextRules.MAX_BREAKS), Palette.Warning)
            }
            if (typeText) {
                PrimaryButton(
                    stringResource(R.string.text_type), Modifier.fillMaxWidth(), icon = Glyphs.Keyboard, enabled = enabled && !sending && typeProblem == null,
                ) { connector.sendText(clipboard = false, enter = enter) }
                if (typeEnter) {
                    Row(
                        Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(value = enter, role = Role.Switch, onValueChange = { enter = it }).padding(horizontal = 4.dp),
                        Arrangement.spacedBy(12.dp), Alignment.CenterVertically,
                    ) {
                        Text(stringResource(R.string.text_enter), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted, modifier = Modifier.weight(1f))
                        DeskSwitch(enter)
                    }
                }
            } else {
                Line(stringResource(R.string.text_type_off), Palette.TextMuted)
            }
            SecondaryButton(stringResource(R.string.text_clipboard_set), Modifier.fillMaxWidth(), enabled = enabled && !sending && clipProblem == null) {
                connector.sendText(clipboard = true, enter = false)
            }
            if (clipRead) {
                SecondaryButton(stringResource(R.string.text_clipboard_get), Modifier.fillMaxWidth(), enabled = enabled && ui.clip?.state != ScanState.SENDING) {
                    connector.requestClipboard()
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
                                SecondaryButton(stringResource(R.string.text_copy_here), Modifier.fillMaxWidth()) {
                                    clipboard.setText(AnnotatedString(body))
                                    copiedFor = c.requestId
                                }
                                if (copiedFor == c.requestId) Line(stringResource(R.string.text_copied_here), Palette.Accent)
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
    if (LocalConfiguration.current.orientation == Configuration.ORIENTATION_PORTRAIT) {
        Column(modifier.imePadding(), verticalArrangement = Arrangement.spacedBy(GAP)) {
            field(Modifier.fillMaxWidth().weight(1f))
            controls(Modifier.fillMaxWidth().weight(1.2f, fill = false))
        }
    } else {
        Row(modifier.imePadding(), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            field(Modifier.weight(1f).fillMaxHeight())
            controls(Modifier.width(320.dp).fillMaxHeight())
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

/** なぞる面: 暗い地に点の地紋。触れている指の所に輪を描き、クリックになった時は、その輪が広がって消える。触れていない間は使い方の文。 */
@Composable
private fun Touchpad(enabled: Boolean, connector: Connector, modifier: Modifier) {
    val slop = with(LocalDensity.current) { PadGesture.SLOP_DP.dp.toPx() }
    var touches by remember { mutableStateOf(emptyList<Offset>()) }
    val idle by remember { derivedStateOf { touches.isEmpty() } }
    val scope = rememberCoroutineScope()
    val ripple = remember { Animatable(1f) } // 1 = 消えている
    var tapped by remember { mutableStateOf(Offset.Zero) }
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
                            if (out.any { it is PadOut.Click }) {
                                tapped = e.changes.first().position
                                scope.launch {
                                    ripple.snapTo(0f)
                                    ripple.animateTo(1f, tween(280, easing = OUT))
                                }
                            }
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
                val out = ripple.value
                if (out < 1f) drawCircle(Palette.Accent.copy(alpha = 0.6f * (1f - out)), (36 + 28 * out).dp.toPx(), tapped, style = Stroke(2.dp.toPx()))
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
                textAlign = TextAlign.Center, modifier = Modifier.widthIn(max = 560.dp).padding(horizontal = 32.dp, vertical = 8.dp),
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
