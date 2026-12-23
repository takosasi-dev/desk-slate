// 端末の時計と電池: 上の行の右端(ClockTag)と、PC を待ったまま触られない間に出す、画面いっぱいの時計(StandbyClock)。
// どちらもシステムの知らせ(毎分・電池の変化)で書き換え、自分では数えない。時計を出す時は rememberStandby が決め、触った時刻は MainActivity が渡す。
package io.github.takosasidev.deskslate

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.text.format.DateFormat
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
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** 電池を気を付ける色にする残り(%)。 */
private const val LOW_BATTERY = 15

/** PC を待ったまま触られずに、画面いっぱいの時計にするまで。 */
private const val STANDBY_MS = 60_000L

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

/** 画面いっぱいの時計を出す時か: PC を待っていて、1 分のあいだ触られず([touchedAt] が変わるたびに数え直す)、文字も打っていない。 */
@Composable
fun rememberStandby(ui: UiState, touchedAt: () -> Long): Boolean {
    val waits = LinkFlow.waiting(ui) && !rememberTyping()
    var on by remember { mutableStateOf(false) }
    LaunchedEffect(waits) {
        on = false
        if (waits) snapshotFlow(touchedAt).collectLatest {
            on = false
            delay(STANDBY_MS)
            on = true
        }
    }
    return on && waits
}

/**
 * 画面いっぱいの時計: 時刻・日付・電池と、何を待っているか。PC が眠っている間、出したままにしておける物(動き続ける物を置かず、光らせない)。
 * 触るとすぐ消える(触った時刻は窓が受ける。[onTouch] は読み上げソフトから押した時)。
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
        val size = Fit.size(Fit.units(time), maxWidth.value * 0.88f, minOf(280f, maxHeight.value * 0.44f))
        // 焼き付きを避けて、1 分ごとに場所をずらす(字が大きいので、ダッシュボードの 2dp の 6 倍)
        val (dx, dy) = Drift.offset(clock.now / Drift.PERIOD_MS)
        Column(Modifier.padding(horizontal = 24.dp).offset((dx * 6).dp, (dy * 6).dp), Arrangement.spacedBy(16.dp), Alignment.CenterHorizontally) {
            Text(time, fontSize = dpSp(size), lineHeight = dpSp(size * 1.1f), fontWeight = FontWeight.Light, color = Palette.TextMuted, maxLines = 1, softWrap = false)
            Row(horizontalArrangement = Arrangement.spacedBy(24.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(day.format(now), style = MaterialTheme.typography.headlineSmall, color = Palette.TextMuted, maxLines = 1)
                BatteryTag(clock, 20f)
            }
            val problem = ui.message.takeIf { toneOf(ui) == Tone.PROBLEM }
            Text(
                problem?.let { text(it) } ?: stringResource(R.string.standby_waiting, (ui.shownPc ?: ui.pcs.singleOrNull())?.pcName ?: "PC"),
                Modifier.padding(top = 16.dp), style = MaterialTheme.typography.bodyLarge, color = if (problem != null) Palette.Warning else Palette.TextMuted, textAlign = TextAlign.Center,
            )
        }
    }
}
