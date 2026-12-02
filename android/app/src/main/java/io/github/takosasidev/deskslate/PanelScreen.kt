// T1 パネル(画面設計書 §4.2): ページの名前と「<」「>」、左右になぞってページを切り替え、行と列の升に厚みのあるボタン
// (8 色・記号 25 個・ラベルの下に PC から届いた値。hold のボタンは押している間だけ効き、右上に印)、押した結果を 1 秒ボタンの上に重ねる。ページもボタンも無いときの文。非常停止の間は押せない(薄くするのは TabContent)。
// 状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.key
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

/** 升の間と、ページを変えるなぞりの長さ。 */
private val GAP = 12.dp
private val SWIPE = 64.dp

/** パネルのタブ: 上に再生中の曲の帯(題がある時と、設定でオンの時だけ。NowPlayingBand.kt)、その下にページ。 */
@Composable
fun PanelTab(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    Column(modifier) {
        if (NowPlayingClock.showBand(ui.nowPlaying, ui.nowPlayingBand)) {
            NowPlayingBand(ui, connector, Modifier.fillMaxWidth().padding(bottom = 16.dp))
        }
        PanelPages(ui, connector, Modifier.fillMaxWidth().weight(1f))
    }
}

@Composable
private fun PanelPages(ui: UiState, connector: Connector, modifier: Modifier) {
    val layout = ui.layout
    when {
        layout == null -> Box(modifier, contentAlignment = Alignment.Center) {
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) {
                StateDot(Tone.BUSY, size = 20.dp)
                Note(stringResource(R.string.panel_waiting))
            }
        }
        layout.pages.isEmpty() -> Box(modifier, contentAlignment = Alignment.Center) {
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) {
                GlyphBadge(Glyphs.Panel, Palette.TextMuted)
                Note(stringResource(R.string.panel_no_pages))
            }
        }
        else -> {
            val page = layout.page(ui.pageId) ?: layout.pages.first()
            val index = layout.pages.indexOf(page)
            Column(
                modifier.pointerInput(Unit) {
                    // 左右になぞる: 指を離した時に SWIPE を超えていれば 1 ページ動く(ボタンの押下は取り消される)
                    var total = 0f
                    detectHorizontalDragGestures(
                        onDragStart = { total = 0f },
                        onDragEnd = {
                            if (total <= -SWIPE.toPx()) connector.stepPage(1) else if (total >= SWIPE.toPx()) connector.stepPage(-1)
                        },
                        onHorizontalDrag = { change, dx ->
                            change.consume()
                            total += dx
                        },
                    )
                },
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                PageHeader(page, index, layout.pages.size, ui.autoPage, connector)
                AnimatedContent(
                    targetState = page,
                    contentKey = { it.id },
                    transitionSpec = {
                        // 次のページは右から、前のページは左から少し滑り込む
                        val dir = if (layout.pages.indexOf(targetState) >= layout.pages.indexOf(initialState)) 1 else -1
                        (slideInHorizontally(tween(180)) { dir * it / 8 } + fadeIn(tween(180))) togetherWith fadeOut(tween(120))
                    },
                    label = "page",
                    modifier = Modifier.fillMaxWidth().weight(1f),
                ) { p ->
                    if (p.buttons.isEmpty()) {
                        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp)) {
                                GlyphBadge(Glyphs.Plus, Palette.TextMuted)
                                Note(stringResource(R.string.panel_no_buttons))
                            }
                        }
                    } else {
                        ButtonGrid(
                            p, ui.overlays, ui.live, ui.lit, ui.buttonArt, ui.holding, enabled = !ui.panic,
                            onPress = connector::press, onHoldDown = connector::holdDown, onHoldUp = connector::holdUp,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun Note(text: String) {
    Text(
        text, style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted, textAlign = TextAlign.Center,
        modifier = Modifier.widthIn(max = 560.dp).padding(horizontal = 24.dp),
    )
}

/** 見出しの行: 「<」ページの名前と「2 / 5」(等幅)「>」、右端に「自動で切り替える」のスイッチ(A5 と同じ設定)。 */
@Composable
private fun PageHeader(page: PanelPage, index: Int, count: Int, auto: Boolean, connector: Connector) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        GlyphKey(Glyphs.Back, stringResource(R.string.panel_prev), enabled = index > 0) { connector.stepPage(-1) }
        Column(Modifier.weight(1f).padding(horizontal = 20.dp)) {
            Text(page.name, style = MaterialTheme.typography.headlineSmall, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(
                stringResource(R.string.panel_page_count, index + 1, count),
                style = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace), color = Palette.TextMuted,
            )
        }
        GlyphKey(Glyphs.Forward, stringResource(R.string.panel_next), enabled = index < count - 1) { connector.stepPage(1) }
        Spacer(Modifier.width(24.dp))
        Row(
            Modifier.heightIn(min = 48.dp)
                .toggleable(value = auto, role = Role.Switch, onValueChange = connector::setAutoPage)
                .padding(horizontal = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(stringResource(R.string.panel_auto), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted)
            Spacer(Modifier.width(12.dp))
            Switch(
                checked = auto,
                onCheckedChange = null, // 行の toggleable が受ける
                colors = SwitchDefaults.colors(
                    checkedThumbColor = Palette.OnAccent, checkedTrackColor = Palette.Accent,
                    uncheckedThumbColor = Palette.TextMuted, uncheckedTrackColor = Palette.SurfaceAlt, uncheckedBorderColor = Palette.Border,
                ),
            )
        }
    }
}

/** 行と列の升。空の升は薄い枠だけ(押しても何も起きない)。hold のボタンは触れた時と離れた時を、ほかは離した時の 1 回を送る。 */
@Composable
private fun ButtonGrid(
    page: PanelPage,
    overlays: Map<String, Overlay>,
    live: Map<String, String>,
    lit: Set<String>,
    arts: Map<String, ImageBitmap>,
    holding: String?,
    enabled: Boolean,
    onPress: (String) -> Unit,
    onHoldDown: (String) -> Unit,
    onHoldUp: (String) -> Unit,
) {
    val at = page.buttons.associateBy { it.row to it.col }
    Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(GAP)) {
        for (r in 0 until page.rows) {
            Row(Modifier.fillMaxWidth().weight(1f), horizontalArrangement = Arrangement.spacedBy(GAP)) {
                for (c in 0 until page.cols) {
                    val cell = Modifier.weight(1f).fillMaxSize()
                    val b = at[r to c]
                    if (b == null) {
                        Box(cell.border(1.dp, Palette.Border.copy(alpha = 0.5f), MaterialTheme.shapes.medium))
                    } else {
                        // ID で分ける: 並びが変わって同じ升に別のボタンが来たら、前のボタンの押したままを離す(鍵を作り直す)
                        key(b.id) {
                            PanelButtonCell(
                                b, buttonFace(b, b.id in lit), b.art?.let { arts[it] }, overlays[b.id], Live.text(live, b.id), enabled, holding == b.id, cell,
                                onClick = { onPress(b.id) }, onHoldDown = { onHoldDown(b.id) }, onHoldUp = { onHoldUp(b.id) },
                            )
                        }
                    }
                }
            }
        }
    }
}

/**
 * 1 つのボタン: 色の鍵に記号とラベル、値(ButtonLive)が届いていればその下に小さく等幅で。値のあるボタンはラベルを 1 行にする
 * (6 行の升でも、記号と 2 行のラベルの今の高さを超えないように)。結果があれば上に重ねる(出る・消えるは 120ms)。
 * hold のボタンは押している間([holding])沈んだままで、右上に小さな下向きの印を付ける(升の大きさに関わらず 14dp で、中身の並びを押しのけない)。
 * 点いている([ButtonFace.lit])ボタンは On* の見た目で、太い枠と左上の灯を付ける(色だけに頼らない)。[art] のあるボタン(絵の印がある)は
 * 記号の場所に絵を出す。印があって絵が届いていなければ記号なし。
 */
@Composable
private fun PanelButtonCell(
    b: PanelButton,
    look: ButtonFace,
    art: ImageBitmap?,
    overlay: Overlay?,
    value: String?,
    enabled: Boolean,
    holding: Boolean,
    modifier: Modifier,
    onClick: () -> Unit,
    onHoldDown: () -> Unit,
    onHoldUp: () -> Unit,
) {
    val color = Palette.key(look.color)
    val glyph = if (b.art != null) null else Glyphs.icon(look.icon)
    val hasMark = glyph != null || art != null
    val face: @Composable () -> Unit = {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp, Alignment.CenterVertically)) {
            if (art != null) {
                Image(art, contentDescription = null, modifier = Modifier.size(40.dp))
            } else {
                glyph?.let { Icon(it, contentDescription = null, tint = color, modifier = Modifier.size(32.dp)) }
            }
            Text(
                look.label, style = if (!hasMark) MaterialTheme.typography.titleMedium else MaterialTheme.typography.labelLarge,
                color = Palette.Text, textAlign = TextAlign.Center, maxLines = if (value == null) 2 else 1, overflow = TextOverflow.Ellipsis,
            )
            value?.let {
                Text(
                    it, style = MaterialTheme.typography.labelMedium.copy(fontFamily = FontFamily.Monospace),
                    color = color, textAlign = TextAlign.Center, maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
    val litDesc = stringResource(R.string.panel_lit_state)
    Box(if (look.lit) modifier.semantics { stateDescription = litDesc } else modifier) {
        if (b.hold) {
            TintedHoldKey(
                color, sunk = holding, stateDescription = stringResource(R.string.panel_hold_state), modifier = Modifier.fillMaxSize(),
                enabled = enabled, onDown = onHoldDown, onUp = onHoldUp,
            ) {
                Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    face()
                    Icon(Glyphs.Down, contentDescription = null, tint = color, modifier = Modifier.align(Alignment.TopEnd).padding(top = 6.dp).size(14.dp))
                }
            }
        } else {
            TintedKey(color, Modifier.fillMaxSize(), enabled = enabled, onClick = onClick, content = face)
        }
        if (look.lit) {
            // 点いている: 鍵の面(厚みの分を除く)を色の太い枠で囲み、左上に灯
            Box(Modifier.fillMaxSize().padding(bottom = 4.dp).border(3.dp, color, MaterialTheme.shapes.medium)) {
                Lamp(color, lit = true, diameter = 10.dp, modifier = Modifier.align(Alignment.TopStart).padding(8.dp))
            }
        }
        // 消える間も前の結果を描く(AnimatedContent は出ていく側を前の値のまま描く)
        AnimatedContent(
            targetState = overlay,
            transitionSpec = { fadeIn(tween(120)) togetherWith fadeOut(tween(120)) },
            label = "result",
            modifier = Modifier.fillMaxSize(),
        ) { o -> if (o != null) ResultCover(o) }
    }
}

/** 重ねる結果: 鍵の面を暗い窓で覆い、灯(色と形)と文。 */
@Composable
private fun ResultCover(o: Overlay) {
    val tone = overlayTone(o)
    val t = overlayText(o)
    Box(
        Modifier.fillMaxSize().padding(bottom = 4.dp) // 鍵の厚みの分を避ける
            .background(Palette.Bg, MaterialTheme.shapes.medium) // 透けると下のラベルが結果の文と重なって読みにくい
            .border(1.dp, toneColor(tone).copy(alpha = 0.6f), MaterialTheme.shapes.medium)
            .padding(8.dp),
        contentAlignment = Alignment.Center,
    ) {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
            StateDot(tone, size = 20.dp)
            Text(
                stringResource(t.id, *t.args), style = MaterialTheme.typography.titleMedium, color = if (tone == Tone.IDLE) Palette.Text else toneColor(tone),
                textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis,
            )
        }
    }
}
