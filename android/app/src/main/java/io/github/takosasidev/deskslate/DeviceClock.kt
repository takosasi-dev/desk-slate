// 端末の時計と電池: 上の行の右端(ClockTag)と、触られない間に出す、画面いっぱいの時計(StandbyClock)。
// どちらもシステムの知らせ(毎分・電池の変化)で書き換え、自分では数えない。時計を出すまで待つのは rememberStandby(決まりは StandbyLogic.kt)、触った時刻は MainActivity が渡す。
package io.github.takosasidev.deskslate

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.text.format.DateFormat
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** 電池を気を付ける色にする残り(%)。 */
private const val LOW_BATTERY = 15

/** 端末の時計と電池。[percent] は知らせが届くまで -1。 */
private class DeviceClock {
    var now by mutableLongStateOf(System.currentTimeMillis())
    var percent by mutableIntStateOf(-1)
    var charging by mutableStateOf(false)
}

@Composable
private fun rememberDeviceClock(): DeviceClock {
    val context = LocalContext.current
    val clock = remember { DeviceClock() }
    DisposableEffect(context) {
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context, i: Intent) {
                clock.now = System.currentTimeMillis()
                if (i.action != Intent.ACTION_BATTERY_CHANGED) return
                clock.percent = i.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) * 100 / maxOf(1, i.getIntExtra(BatteryManager.EXTRA_SCALE, 100))
                clock.charging = i.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0
            }
        }
        val filter = IntentFilter(Intent.ACTION_BATTERY_CHANGED) // 今の値は、登録した時にすぐ届く
        filter.addAction(Intent.ACTION_TIME_TICK)
        filter.addAction(Intent.ACTION_TIME_CHANGED)
        filter.addAction(Intent.ACTION_TIMEZONE_CHANGED)
        context.registerReceiver(receiver, filter)
        onDispose { context.unregisterReceiver(receiver) }
    }
    return clock
}

/** 電池の残り(充電中は稲妻を付ける)。 */
@Composable
private fun BatteryTag(clock: DeviceClock, size: Float) {
    if (clock.percent < 0) return
    val ink = if (clock.percent <= LOW_BATTERY && !clock.charging) Palette.Warning else Palette.TextMuted
    val desc = stringResource(if (clock.charging) R.string.battery_charging_desc else R.string.battery_desc, clock.percent)
    Row(Modifier.clearAndSetSemantics { contentDescription = desc }, verticalAlignment = Alignment.CenterVertically) {
        if (clock.charging) Icon(Glyphs.Bolt, contentDescription = null, tint = ink, modifier = Modifier.size((size + 2).dp))
        Text("${clock.percent}%", fontSize = size.sp, fontFamily = FontFamily.Monospace, color = ink, maxLines = 1)
    }
}

/** 上の行の右端の時計と電池(画面いっぱいに使っている間は端末の帯が見えないので)。 */
@Composable
fun ClockTag() {
    val clock = rememberDeviceClock()
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        BatteryTag(clock, 14f)
        Text(
            DateFormat.getTimeFormat(LocalContext.current).format(Date(clock.now)),
            fontSize = 20.sp, fontFamily = FontFamily.Monospace, color = Palette.Text, maxLines = 1,
        )
    }
}

/** 画面いっぱいの時計が覆っているか。下に残した画面は、見えない間の動きと、PC に送ってもらう物を止める。 */
internal val LocalCovered = compositionLocalOf { false }

/**
 * 画面いっぱいの時計を出す時か: 決めた間(Standby.waitMs)触られず([touchedAt] が変わるたびに数え直す)、文字も打っていない。
 * つながっている間に画面が別の所へ替わったら(前面のアプリに合わせた切り替えなど)、その画面を見せて数え直す。
 */
@Composable
fun rememberStandby(ui: UiState, touchedAt: () -> Long): Boolean {
    val typing = rememberTyping()
    val wait = if (typing) null else Standby.waitMs(ui)
    val connected = ui.link == Link.ON
    var on by remember { mutableStateOf(false) }
    LaunchedEffect(wait, connected, ui.place.takeIf { connected }) {
        // つながったまま出していた時計は、PC が眠って切れても出しておく(暗い部屋で、急に元の画面を光らせない)
        val keep = on && !connected && wait != null
        if (!keep) on = false
        if (wait != null) snapshotFlow(touchedAt).drop(if (keep) 1 else 0).collectLatest {
            on = false
            if (it == Standby.FINGER) return@collectLatest
            delay(wait)
            on = true
        }
    }
    return on && wait != null
}

/**
 * 画面いっぱいの時計: 時刻・日付・電池。つながっている間は再生中の曲と動いているタイマーも、PC を待つ間は何を待っているかも出す。
 * 出したままにしておける物(動き続ける物を置かず、光らせない)。触るとすぐ消える(触った時刻は窓が受ける。[onTouch] は読み上げソフトから押した時)。
 */
@Composable
fun StandbyClock(ui: UiState, onTouch: () -> Unit) {
    val context = LocalContext.current
    val clock = rememberDeviceClock()
    val now = Date(clock.now)
    val time = DateFormat.getTimeFormat(context).format(now)
    val locale = Locale.getDefault()
    val day = remember(locale) { SimpleDateFormat(DateFormat.getBestDateTimePattern(locale, "MMMMdEEEE"), locale) }
    BoxWithConstraints(
        Modifier.fillMaxSize().background(Palette.Bg)
            .clickable(remember { MutableInteractionSource() }, indication = null, onClickLabel = stringResource(R.string.standby_leave), onClick = onTouch),
        contentAlignment = Alignment.Center,
    ) {
        val width = maxWidth.value * 0.88f
        val size = Fit.size(Fit.units(time), width, minOf(320f, maxHeight.value * 0.4f))
        val k = minOf(maxHeight.value / 640f, maxWidth.value / 600f).coerceIn(0.6f, 1.25f)
        // 焼き付きを避けて、1 分ごとに場所をずらす(字が大きいので、ダッシュボードの 2dp の 6 倍)
        val (dx, dy) = Drift.offset(clock.now / Drift.PERIOD_MS)
        Column(Modifier.width(width.dp).offset((dx * 6).dp, (dy * 6).dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Text(time, fontSize = dpSp(size), lineHeight = dpSp(size * 1.1f), fontWeight = FontWeight.Light, color = Palette.TextMuted, maxLines = 1, softWrap = false)
            Row(Modifier.padding(top = (12 * k).dp), Arrangement.spacedBy(24.dp), Alignment.CenterVertically) {
                Text(day.format(now), fontSize = dpSp(26 * k), color = Palette.TextMuted, maxLines = 1)
                BatteryTag(clock, 20f)
            }
            Appearing(Standby.timers(ui).ifEmpty { null }) { TimerRow(it, width, k) }
            Appearing(NowPlayingClock.song(ui.nowPlaying)?.takeIf { it.playing }) { SongRow(it, songArt(ui), k) }
            if (ui.link != Link.ON) {
                val problem = ui.message.takeIf { toneOf(ui) == Tone.PROBLEM }
                Text(
                    problem?.let { text(it) } ?: stringResource(R.string.standby_waiting, (ui.shownPc ?: ui.pcs.singleOrNull())?.pcName ?: "PC"),
                    Modifier.padding(top = 32.dp), style = MaterialTheme.typography.bodyLarge, color = if (problem != null) Palette.Warning else Palette.TextMuted, textAlign = TextAlign.Center,
                )
            }
        }
    }
}

/** 時計の下に足す物: 出る時はにじんで現れ、消える間は前の中身のまま薄くなる。高さも滑らかに変わる(時刻が急に跳ばない)。 */
@Composable
private fun <T : Any> Appearing(value: T?, content: @Composable (T) -> Unit) = AnimatedContent(
    value, label = "standby", contentKey = { it != null }, contentAlignment = Alignment.Center,
    transitionSpec = { fadeIn(tween(300, 120)) togetherWith fadeOut(tween(200)) using SizeTransform(clip = false) { _, _ -> tween(420, easing = MOVE) } },
) { if (it != null) content(it) }

/** 動いているタイマー: 残りを大きく(時計と同じ字で)、名前を下に小さく。どれも同じ大きさの字にする。 */
@Composable
private fun TimerRow(timers: List<RunningTimer>, width: Float, k: Float) {
    val gap = 40 * k
    val each = (width - gap * (timers.size - 1)) / timers.size
    val size = Fit.size(timers.maxOf { Fit.units(it.left) }, each, 58 * k)
    Row(Modifier.padding(top = (28 * k).dp), Arrangement.spacedBy(gap.dp)) {
        for (t in timers) Column(horizontalAlignment = Alignment.CenterHorizontally) {
            Text(t.left, fontSize = dpSp(size), lineHeight = dpSp(size * 1.1f), fontWeight = FontWeight.Light, color = Palette.Text, maxLines = 1, softWrap = false)
            Text(t.label, Modifier.widthIn(max = each.dp), fontSize = dpSp(maxOf(13f, 17 * k)), color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

/** 再生中の曲: 絵と題と歌手(進み具合は出さない。動き続ける物になる)。 */
@Composable
private fun SongRow(np: NowPlaying, art: ImageBitmap?, k: Float) {
    Row(Modifier.padding(top = (28 * k).dp), Arrangement.spacedBy((20 * k).dp), Alignment.CenterVertically) {
        Cover(art, (92 * k).dp)
        Column(Modifier.weight(1f, fill = false), Arrangement.spacedBy(4.dp)) {
            SongText(np.title) { Text(it, fontSize = dpSp(24 * k), lineHeight = dpSp(24 * k * KeyFit.LINE), color = Palette.Text, maxLines = 2, overflow = TextOverflow.Ellipsis) }
            if (np.artist.isNotEmpty()) SongText(np.artist) { Text(it, fontSize = dpSp(maxOf(13f, 17 * k)), color = Palette.TextMuted, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        }
    }
}
