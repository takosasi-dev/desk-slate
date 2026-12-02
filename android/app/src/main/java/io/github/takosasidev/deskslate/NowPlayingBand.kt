// パネルのタブの上の、再生中の曲の帯: ジャケットの絵(無ければ音符の記号)、題と歌手、進みの棒と時間(等幅)、前・再生と一時停止・次。
// 位置は PC から届いた時点の値を、再生中の間だけ端末の時計で進める(NowPlayingClock)。PC が操作を断った時は、歌手の行に理由を 3 秒出す。
// 状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import android.os.SystemClock
import androidx.compose.foundation.Image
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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay

/** 帯の高さの中の絵の大きさ。 */
private val ART = 64.dp

@Composable
fun NowPlayingBand(ui: UiState, connector: Connector, modifier: Modifier = Modifier) {
    val np = ui.nowPlaying ?: return
    // 再生中だけ 0.5 秒ごとに時計を読み直す(止まっている間は描き直さない)
    val now by produceState(SystemClock.uptimeMillis(), np, ui.nowPlayingAt) {
        value = SystemClock.uptimeMillis()
        while (np.playing) {
            delay(500)
            value = SystemClock.uptimeMillis()
        }
    }
    val pos = NowPlayingClock.position(np, ui.nowPlayingAt, now)
    val fraction = NowPlayingClock.fraction(pos, np.durationMs)
    val art = ui.nowPlayingArt?.takeIf { np.artId != null && it.id == np.artId }?.image
    val enabled = !ui.panic && ui.features?.panel == true
    val shape = MaterialTheme.shapes.large
    Row(
        modifier.background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(ART).clip(MaterialTheme.shapes.medium).background(Palette.SurfaceAlt), contentAlignment = Alignment.Center) {
            if (art != null) {
                Image(art, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.size(ART))
            } else {
                Icon(Glyphs.Music, contentDescription = null, tint = Palette.TextMuted, modifier = Modifier.size(32.dp))
            }
        }
        Spacer(Modifier.width(16.dp))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(np.title, style = MaterialTheme.typography.titleMedium, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis)
            val refused = ui.mediaRefused
            when {
                refused != null -> {
                    val t = overlayText(Overlay(false, refused, null, 0))
                    Text(stringResource(t.id, *t.args), style = MaterialTheme.typography.bodyMedium, color = Palette.Warning, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                else -> {
                    val sub = listOfNotNull(np.artist.ifEmpty { null }, if (np.playing) null else stringResource(R.string.now_playing_paused)).joinToString(" · ")
                    if (sub.isNotEmpty()) {
                        Text(sub, style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
            if (fraction != null && pos != null) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    ProgressLine(fraction, Modifier.weight(1f))
                    Spacer(Modifier.width(12.dp))
                    Text(
                        NowPlayingClock.clock(pos) + " / " + NowPlayingClock.clock(np.durationMs ?: 0),
                        style = MaterialTheme.typography.labelMedium.copy(fontFamily = FontFamily.Monospace), color = Palette.TextMuted, maxLines = 1,
                    )
                }
            }
        }
        Spacer(Modifier.width(16.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            GlyphKey(Glyphs.icon("prev")!!, stringResource(R.string.now_playing_prev), enabled) { connector.mediaCommand(MediaCommand.PREV) }
            GlyphKey(
                Glyphs.icon(if (np.playing) "pause" else "play")!!,
                stringResource(if (np.playing) R.string.now_playing_pause else R.string.now_playing_play), enabled,
            ) { connector.mediaCommand(MediaCommand.PLAY_PAUSE) }
            GlyphKey(Glyphs.icon("next")!!, stringResource(R.string.now_playing_next), enabled) { connector.mediaCommand(MediaCommand.NEXT) }
        }
    }
}

/** 進みの棒: 暗い溝に Accent の進んだ分。 */
@Composable
private fun ProgressLine(fraction: Float, modifier: Modifier) {
    val shape = MaterialTheme.shapes.small
    Box(modifier.height(4.dp).clip(shape).background(Palette.SurfaceAlt)) {
        Box(Modifier.fillMaxHeight().fillMaxWidth(fraction).background(Palette.Accent))
    }
}
