// 動きの決まり: 2 つの曲線(出てくる物・場所を移す物)、鍵の押し込み(Press)、タブの画面の間だけ覚える動き(Deck)。
// どれも状態から決まり、途中で押し直しても今の所から続く。値は描く時に読む(動いている間は描き直しだけで、組み直さない)。
// 端末の設定でアニメーションを切ってあれば、動かずに終わりの形になる(Compose が時間の倍率を見る)。
package io.github.takosasidev.deskslate

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.pager.PagerState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.MotionDurationScale
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/** 出てくる物と、指に応える物(出足が速く、終わりがゆっくり)。 */
internal val OUT = CubicBezierEasing(0.23f, 1f, 0.32f, 1f)

/** 画面の中で場所を移す物(動き出しも止まり際もなめらか)。 */
internal val MOVE = CubicBezierEasing(0.77f, 0f, 0.175f, 1f)

/** 鍵が底まで沈む時間と、上まで戻る時間(ミリ秒)。押す側は速く、戻りはゆっくり。 */
private const val SINK_MS = 50
private const val RISE_MS = 180

/** 鍵の押し込み。[sink] は沈み具合(0 = 上、1 = 底)、[hold] は長押しの動作が働くまでの進み具合、[at] は触れた所(光の真ん中)。 */
internal class Press(private val scope: CoroutineScope) {
    val sink = Animatable(0f)
    val hold = Animatable(0f)
    var at by mutableStateOf(Offset.Unspecified)
    private var isDown = false
    private var job: Job? = null

    /** 沈める。[longMs] は長押しの動作が働くまでの時間(無ければ 0)。 */
    fun down(longMs: Long = 0) {
        isDown = true
        run {
            launch { sink.animateTo(1f, tween(SINK_MS, easing = LinearEasing)) }
            hold.snapTo(0f)
            // 長押しの判定の時間は、端末の「アニメーションの速さ」で変わらない。線の時間からも、その倍率を抜く(0 = 動きなし、はそのまま)
            val speed = coroutineContext[MotionDurationScale]?.scaleFactor?.takeIf { it > 0f } ?: 1f
            if (longMs > 0) hold.animateTo(1f, tween((longMs / speed).toInt(), easing = LinearEasing))
        }
    }

    /** 戻す。[tap] なら、沈み切る前に離しても底まで沈んでから戻る(すばやく押しても手応えが見える)。[fired] は長押しの動作が働いた時。 */
    fun up(tap: Boolean = true, fired: Boolean = false) {
        if (!isDown) return
        isDown = false
        run {
            if (fired) hold.snapTo(0f) else launch { hold.animateTo(0f, tween(120, easing = OUT)) }
            if (tap) sink.animateTo(1f, tween(((1f - sink.value) * SINK_MS).toInt(), easing = LinearEasing))
            sink.animateTo(0f, tween(RISE_MS, easing = OUT))
        }
    }

    private fun run(block: suspend CoroutineScope.() -> Unit) {
        job?.cancel()
        job = scope.launch(block = block)
    }
}

@Composable
internal fun rememberPress(): Press {
    val scope = rememberCoroutineScope()
    return remember { Press(scope) }
}

/**
 * 触れたらすぐ沈み、離したら戻る。押した事にするのは、この後ろに置く clickable の役(ここは指を見るだけで、横取りしない)。
 * clickable が出す「押した」の知らせは使わない: めくれる入れ物の中では 0.1 秒遅れ、すばやい 1 回では沈んで見えない。[keep] の間は、指が外れても戻さない。
 */
internal fun Modifier.press(press: Press, enabled: Boolean, longMs: Long = 0, keep: () -> Boolean = { false }): Modifier = pointerInput(press, enabled, longMs) {
    if (!enabled) return@pointerInput
    awaitEachGesture {
        // 後ろの clickable が使い切る前(Initial)に見る。めくれている途中の列を止めるための触れ方は、列がもう使っているので来ない
        press.at = awaitFirstDown(pass = PointerEventPass.Initial).position
        press.down(longMs)
        var tap = false
        try {
            tap = waitForUpOrCancellation(PointerEventPass.Initial) != null
        } finally {
            if (!keep()) press.up(tap)
        }
    }
}

/** タブの画面が出ている間だけ覚える動き。[pager] は今めくれるページの列(上の行の札の印が、指に付いて動くため)、[wake] はつながった時に 1 度だけ、鍵が順に現れる進み具合。 */
internal class Deck {
    var pager by mutableStateOf<PagerState?>(null)
    val wake = Animatable(0f)
}

internal val LocalDeck = staticCompositionLocalOf<Deck?> { null }
