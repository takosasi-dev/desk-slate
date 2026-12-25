// パネルの下の台: 再生中の曲(ジャケットの絵か音符・題と歌手・進みの棒と時間・前と再生と次)と、PC 全体の音量(消音の鍵と横のフェーダー)。
// 曲が無くても高さは変えない(上のボタンの位置を動かさない)。位置は PC から届いた時点の値を、再生中の間だけ端末の時計で進める(NowPlayingClock)。
// PC が再生の操作を断った時は、歌手の行に理由を 3 秒出す。曲を押すと小窓(SongSheet)。状態と送信は Connector が持つ(ここは描くだけ)。
package io.github.takosasidev.deskslate

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** 1 段の高さと、曲と音量を 1 段に並べる最小の幅(狭ければ 2 段)。 */
private val HEIGHT = 76.dp
private val ONE_ROW = 720.dp

/** 曲の時間と「前の曲」まで出す最小の幅(狭ければ、題と歌手を先に。前の曲は小窓で押せる)。 */
private val WITH_TIME = 440.dp

/** [low] = 高さが足りない画面。2 段にせず、曲があれば曲、無ければ音量の 1 段だけにする(音量はミキサーのタブでも動かせる)。 */
@Composable
fun DockBar(ui: UiState, connector: Connector, onSong: () -> Unit, low: Boolean, modifier: Modifier = Modifier) {
    val np = NowPlayingClock.song(ui.nowPlaying)
    // 音量がまだ届いていない間も場所は取る(届いた時に高さが変わらないように)
    val master = ui.features?.mixer == true && ui.mixer?.noDevice != true
    val shape = MaterialTheme.shapes.large
    BoxWithConstraints(modifier.background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(horizontal = 12.dp)) {
        val time = maxWidth >= WITH_TIME
        val song: @Composable (Modifier) -> Unit = { Song(np, ui.nowPlayingAt, songArt(ui), ui.mediaRefused, time, ui.usable && ui.features?.panel == true, onSong, connector::mediaCommand, it) }
        val volume: @Composable (Modifier) -> Unit = { MasterVolume(ui.mixer?.master, ui.usable, connector, it) }
        if (low && maxWidth < ONE_ROW && master) {
            val row = Modifier.fillMaxWidth().height(HEIGHT)
            if (np == null) volume(row) else song(row)
        } else if (maxWidth >= ONE_ROW || !master) {
            Row(Modifier.fillMaxWidth().height(HEIGHT), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                song(Modifier.weight(1f))
                if (master) {
                    Box(Modifier.width(1.dp).height(44.dp).background(Palette.Border))
                    volume(Modifier.width(330.dp))
                }
            }
        } else {
            Column(Modifier.fillMaxWidth()) {
                song(Modifier.fillMaxWidth().height(HEIGHT))
                Box(Modifier.fillMaxWidth().height(1.dp).background(Palette.Border))
                volume(Modifier.fillMaxWidth().height(HEIGHT))
            }
        }
    }
}

@Composable
private fun Song(np: NowPlaying?, at: Long, art: ImageBitmap?, refused: String?, time: Boolean, enabled: Boolean, onOpen: () -> Unit, onCommand: (String) -> Unit, modifier: Modifier) {
    Row(modifier, verticalAlignment = Alignment.CenterVertically) {
        Row(
            Modifier.weight(1f).fillMaxHeight()
                .then(if (np == null) Modifier else Modifier.clickable(remember { MutableInteractionSource() }, indication = null, onClickLabel = stringResource(R.string.song_open), onClick = onOpen)),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Cover(art, 52.dp)
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                if (np == null) {
                    Text(stringResource(R.string.dock_no_song), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
                } else {
                    SongText(np.title) { Text(it, fontSize = 16.sp, lineHeight = 21.sp, fontWeight = FontWeight.SemiBold, color = Palette.Text, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    SongFoot(np, at, refused, time)
                }
            }
        }
        Spacer(Modifier.width(14.dp))
        MediaKeys(np?.playing == true, enabled && np != null, onCommand, prev = time)
    }
}

/** 歌手(断られた間は理由)と時間、その下に進みの棒。再生中だけ 0.5 秒ごとに描き直す。 */
@Composable
private fun SongFoot(np: NowPlaying, at: Long, refused: String?, time: Boolean) {
    val pos = NowPlayingClock.position(np, at, rememberUptime(500, np.playing, np, at))
    val fraction = NowPlayingClock.fraction(pos, np.durationMs)
    Row(verticalAlignment = Alignment.CenterVertically) {
        val note = mediaNote(refused)
        val sub = note ?: listOfNotNull(np.artist.ifEmpty { null }, if (np.playing) null else stringResource(R.string.now_playing_paused)).joinToString(" · ")
        SongText(sub, Modifier.weight(1f)) {
            Text(it, fontSize = 14.sp, lineHeight = 18.sp, color = if (note != null) Palette.Warning else Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (time && fraction != null && pos != null) {
            Spacer(Modifier.width(12.dp))
            Text(
                NowPlayingClock.clock(pos) + " / " + NowPlayingClock.clock(np.durationMs ?: 0),
                fontSize = 12.sp, fontFamily = FontFamily.Monospace, color = Palette.TextMuted, maxLines = 1,
            )
        }
    }
    if (fraction != null) SongLine(fraction, Modifier.fillMaxWidth().padding(top = 3.dp))
}

/** 進みの棒: 暗い溝に Accent の進んだ分(ダッシュボードの「再生中の曲」でも使う)。 */
@Composable
fun SongLine(fraction: Float, modifier: Modifier) {
    Box(modifier.height(4.dp).clip(MaterialTheme.shapes.small).background(Palette.SurfaceAlt)) {
        Box(Modifier.fillMaxHeight().fillMaxWidth(fraction).background(Palette.Accent))
    }
}

/** 全体の音量: 消音の鍵・横のフェーダー・数字。[master] が届くまでは押せない。 */
@Composable
private fun MasterVolume(master: MixerChannel?, usable: Boolean, connector: Connector, modifier: Modifier) {
    val muted = master?.muted == true
    val enabled = usable && master != null
    val pos = rememberFaderPos(master?.volume ?: 0)
    val name = stringResource(R.string.mixer_master)
    Row(modifier, verticalAlignment = Alignment.CenterVertically) {
        GlyphKey(
            if (muted) Glyphs.icon("mute")!! else Glyphs.Sound, stringResource(if (muted) R.string.mixer_unmute_desc else R.string.mixer_mute_desc, name),
            enabled, color = if (muted) Palette.Warning else null,
        ) { connector.mixerToggleMute(MixerState.MASTER) }
        Spacer(Modifier.width(14.dp))
        FaderArea(
            stringResource(R.string.mixer_volume_desc, name), master?.volume ?: 0, pos, enabled, vertical = false, knob = KNOB,
            onMove = { connector.mixerMove(MixerState.MASTER, it) }, onRelease = { connector.mixerRelease(MixerState.MASTER) },
            modifier = Modifier.weight(1f).height(56.dp),
        ) { v ->
            val k = KNOB.toPx()
            val h = 34.dp.toPx()
            val slot = 10.dp.toPx()
            val cy = size.height / 2
            val x = k / 2 + v / 100f * (size.width - k)
            val r = CornerRadius(slot / 2)
            drawRoundRect(Palette.Bg, Offset(k / 2, cy - slot / 2), Size(size.width - k, slot), r)
            drawRoundRect(Palette.Border, Offset(k / 2, cy - slot / 2), Size(size.width - k, slot), r, Stroke(1.dp.toPx()))
            val inner = 4.dp.toPx()
            if (v > 0.5f) drawRoundRect(if (muted) Palette.TextMuted.copy(alpha = 0.35f) else Palette.Accent, Offset(k / 2, cy - inner / 2), Size(x - k / 2, inner), CornerRadius(inner / 2))
            knob(Offset(x - k / 2, cy - h / 2), Size(k, h))
            drawLine(if (muted) Palette.TextMuted else Palette.Accent, Offset(x, cy - h / 2 + 7.dp.toPx()), Offset(x, cy + h / 2 - 7.dp.toPx()), 2.dp.toPx())
        }
        Text(
            if (master == null) DashFormat.NONE else pos.number.toString(), fontSize = 20.sp, fontFamily = FontFamily.Monospace,
            color = if (muted) Palette.TextMuted else Palette.Text, textAlign = TextAlign.End, maxLines = 1, modifier = Modifier.width(46.dp),
        )
    }
}

/** 横のフェーダーのつまみの長さ。 */
private val KNOB = 26.dp
