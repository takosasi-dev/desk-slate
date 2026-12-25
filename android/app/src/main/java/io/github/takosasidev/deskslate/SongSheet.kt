// 再生中の曲の小窓(台やダッシュボードの曲を押すと開く): 大きなジャケット・題・歌手・再生の鍵と、位置の棒(触った所へ移り、なぞると付いてくる)。
// 棒と 10 秒の鍵は、位置を移せるアプリの時だけ効く(NowPlaying の canSeek)。ジャケットの絵と再生の鍵は、台とタイルでも使う。
// 状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.Crossfade
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.drag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** 絵の横に鍵を並べる最小の幅(狭ければ鍵を下の段に)。 */
private val WIDE = 440.dp

/** 位置の棒のつまみの大きさと、早送り・巻き戻しの幅。 */
private val KNOB = 22.dp
private const val STEP_MS = 10_000L

/** 今の曲のジャケット(番号が合う物だけ)。 */
fun songArt(ui: UiState): ImageBitmap? = NowPlayingClock.song(ui.nowPlaying)?.artId?.let { id -> ui.nowPlayingArt?.takeIf { it.id == id }?.image }

/** ジャケットの絵。無ければ音符。曲が変わると、次の絵がにじむように入れ替わる。 */
@Composable
fun Cover(art: ImageBitmap?, side: Dp) {
    Crossfade(art, Modifier.size(side).clip(MaterialTheme.shapes.small).background(Palette.SurfaceAlt), tween(200), label = "cover") {
        Box(Modifier.size(side), contentAlignment = Alignment.Center) {
            if (it != null) {
                Image(it, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.size(side))
            } else {
                Icon(Glyphs.Music, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(side / 2))
            }
        }
    }
}

/** 曲の題と歌手: 変わると、前の文はすぐ消え、次の文が少し下から現れる。高さはその場で変わる(周りを滑らせない)。 */
@Composable
fun SongText(text: String, modifier: Modifier = Modifier, content: @Composable (String) -> Unit) {
    val rise = with(LocalDensity.current) { 8.dp.roundToPx() }
    AnimatedContent(
        text, modifier, label = "song",
        transitionSpec = {
            fadeIn(tween(200, 60, OUT)) + slideInVertically(tween(200, 60, OUT)) { rise } togetherWith fadeOut(tween(90)) using SizeTransform(clip = false) { _, _ -> snap() }
        },
    ) { content(it) }
}

/** 前([prev] が偽なら出さない)・再生と一時停止・次。 */
@Composable
fun MediaKeys(playing: Boolean, enabled: Boolean, onCommand: (String) -> Unit, prev: Boolean = true) {
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (prev) GlyphKey(Glyphs.icon("prev")!!, stringResource(R.string.now_playing_prev), enabled) { onCommand(MediaCommand.PREV) }
        GlyphKey(Glyphs.icon(if (playing) "pause" else "play")!!, stringResource(if (playing) R.string.now_playing_pause else R.string.now_playing_play), enabled) {
            onCommand(MediaCommand.PLAY_PAUSE)
        }
        GlyphKey(Glyphs.icon("next")!!, stringResource(R.string.now_playing_next), enabled) { onCommand(MediaCommand.NEXT) }
    }
}

/** PC が再生の操作を断った理由の文(3 秒)。 */
@Composable
fun mediaNote(refused: String?): String? = when (refused) {
    null -> null
    "not_found" -> stringResource(R.string.song_refused) // 位置を移すのを、アプリが受けなかった
    else -> overlayText(Overlay(false, refused, null, 0))?.let { text(it) }
}

@Composable
fun SongSheet(ui: UiState, connector: Connector) {
    val np = NowPlayingClock.song(ui.nowPlaying)
    val enabled = np != null && ui.usable && ui.features?.panel == true
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val wide = maxWidth >= WIDE
        val oneRow = maxWidth >= WIDE * LocalDensity.current.fontScale
        val keys: @Composable () -> Unit = { MediaKeys(np?.playing == true, enabled, connector::mediaCommand) }
        Column(verticalArrangement = Arrangement.spacedBy(20.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(20.dp), Alignment.CenterVertically) {
                Cover(songArt(ui), if (wide) 176.dp else 96.dp)
                Column(Modifier.weight(1f), Arrangement.spacedBy(6.dp)) {
                    SongText(np?.title ?: stringResource(R.string.dock_no_song), Modifier.fillMaxWidth()) {
                        Text(it, style = MaterialTheme.typography.titleLarge, color = if (np == null) Palette.TextMuted else Palette.Text, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                    val note = mediaNote(ui.mediaRefused)
                    val sub = note ?: np?.let { listOfNotNull(it.artist.ifEmpty { null }, if (it.playing) null else stringResource(R.string.now_playing_paused)).joinToString(" · ") }.orEmpty()
                    SongText(sub, Modifier.fillMaxWidth()) {
                        Text(it, style = MaterialTheme.typography.bodyLarge, color = if (note != null) Palette.Warning else Palette.TextMuted, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                    if (wide) {
                        Spacer(Modifier.height(10.dp))
                        keys()
                    }
                }
            }
            if (!wide) keys()
            if (np != null) SeekBar(np, ui.nowPlayingAt, enabled && np.canSeek, oneRow, connector::mediaSeek)
        }
    }
}

/**
 * 位置の棒と時間。触った所へ移り、離した時に 1 回だけ送る(大きな音を出さないために触れても跳ばない音量のフェーダーとは、決まりが違う)。
 * 位置か長さの分からない曲では出さない。[oneRow] = 時間と 10 秒の鍵が 1 段に入る(でなければ鍵を下の段に)。
 */
@Composable
private fun SeekBar(np: NowPlaying, at: Long, enabled: Boolean, oneRow: Boolean, onSeek: (Long) -> Unit) {
    val length = np.durationMs?.takeIf { it > 0 } ?: return
    val now = NowPlayingClock.position(np, at, rememberUptime(500, np.playing, np, at)) ?: return
    var finger by remember { mutableStateOf<Float?>(null) }
    val seek by rememberUpdatedState(onSeek)
    val pos = finger?.let { (it * length).toLong() } ?: now
    val fraction = pos.toFloat() / length
    val name = stringResource(R.string.song_position, NowPlayingClock.clock(pos), NowPlayingClock.clock(length))
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Canvas(
            Modifier.fillMaxWidth().height(BUTTON_HEIGHT)
                .semantics {
                    contentDescription = name
                    progressBarRangeInfo = ProgressBarRangeInfo(fraction, 0f..1f)
                    if (enabled) {
                        setProgress { v ->
                            seek((v.coerceIn(0f, 1f) * length).toLong())
                            true
                        }
                    }
                }
                .pointerInput(enabled, length) {
                    if (!enabled) return@pointerInput
                    val k = KNOB.toPx()
                    fun part(x: Float) = ((x - k / 2) / maxOf(1f, size.width - k)).coerceIn(0f, 1f)
                    awaitEachGesture {
                        val down = awaitFirstDown()
                        down.consume()
                        var to = part(down.position.x)
                        finger = to
                        try {
                            val lifted = drag(down.id) {
                                it.consume()
                                to = part(it.position.x)
                                finger = to
                            }
                            if (lifted) seek((to * length).toLong())
                        } finally {
                            finger = null
                        }
                    }
                },
        ) {
            val k = KNOB.toPx()
            val slot = 10.dp.toPx()
            val cy = size.height / 2
            val x = k / 2 + fraction * (size.width - k)
            val r = CornerRadius(slot / 2)
            drawRoundRect(Palette.Bg, Offset(k / 2, cy - slot / 2), Size(size.width - k, slot), r)
            drawRoundRect(Palette.Accent, Offset(k / 2, cy - slot / 2), Size(maxOf(slot, x - k / 2), slot), r)
            if (enabled) {
                drawCircle(Palette.KeyShade, k / 2, Offset(x, cy))
                drawCircle(Palette.Text, k / 2 - 2.dp.toPx(), Offset(x, cy))
            }
        }
        // 移せない曲では出さない。非常停止の間は押せないだけで残す(小窓の高さを変えない)
        val steps: @Composable () -> Unit = {
            if (np.canSeek) Row(Modifier.height(52.dp), Arrangement.spacedBy(12.dp)) {
                BarKey(enabled = enabled, onClick = { seek(now - STEP_MS) }) { BarText(stringResource(R.string.song_back)) }
                BarKey(enabled = enabled, onClick = { seek(now + STEP_MS) }) { BarText(stringResource(R.string.song_forward)) }
            }
        }
        Row(Modifier.fillMaxWidth(), Arrangement.SpaceBetween, Alignment.CenterVertically) {
            Time(pos)
            if (oneRow) steps()
            Time(length)
        }
        if (!oneRow) Box(Modifier.fillMaxWidth(), Alignment.Center) { steps() }
    }
}

@Composable
private fun Time(ms: Long) {
    Text(NowPlayingClock.clock(ms), fontSize = 16.sp, fontFamily = FontFamily.Monospace, color = Palette.TextMuted, maxLines = 1)
}
