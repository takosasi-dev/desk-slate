// センサーの調べ(追補2 Phase 0 の §8.1): 端末の全センサーの一覧、明るさと気圧を 10 秒見た値と届いた回数、電池の温度とその読み方。
// 登録するのは明るさと気圧の 2 種だけ(追補2 INV-4)。10 秒で、または画面を離れた時に、必ず外す。
package io.github.takosasidev.deskslate.probe

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.BatteryManager
import android.os.Handler
import android.os.Looper
import java.util.Locale

/** 10 秒の間に届いた値のまとめ(単体テストから同じ物を呼ぶ)。 */
object SensorStats {
    fun line(name: String, unit: String, values: List<Float>): String {
        if (values.isEmpty()) return "$name: 1 回も届かない"
        val s = values.sorted()
        fun f(v: Float) = String.format(Locale.ROOT, "%.1f", v)
        return "$name: ${values.size} 回届いた。最初 ${f(values.first())}、最後 ${f(values.last())}、最小 ${f(s.first())}、中央 ${f(s[s.size / 2])}、最大 ${f(s.last())} $unit"
    }
}

class SensorProbe(private val context: Context, private val log: (String) -> Unit) : SensorEventListener {
    companion object {
        const val WATCH_MS = 10_000L
        /** 見る 2 種: 種類 to (名前 to 単位)。 */
        private val WATCHED = mapOf(Sensor.TYPE_LIGHT to ("明るさ" to "lx"), Sensor.TYPE_PRESSURE to ("気圧" to "hPa"))
    }

    private val manager = context.getSystemService(Context.SENSOR_SERVICE) as SensorManager
    private val main = Handler(Looper.getMainLooper())
    private val seen = HashMap<Int, MutableList<Float>>()
    private var done: (() -> Unit)? = null
    private val finish = Runnable { end() }

    fun list() {
        val all = manager.getSensorList(Sensor.TYPE_ALL)
        log("センサーの数: ${all.size}")
        for (s in all) log("センサー: ${s.name} / 種類 ${s.type} ${s.stringType} / 製造元 ${s.vendor} / 最大 ${s.maximumRange} / 刻み ${s.resolution} / 最短 ${s.minDelay} us")
        val b = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val t = b?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Int.MIN_VALUE)?.takeIf { it != Int.MIN_VALUE }
        log("電池の温度: ${t?.let { "${it / 10.0} ℃(ACTION_BATTERY_CHANGED の temperature = $it。0.1 ℃ 単位)" } ?: "取れない"}")
    }

    /** 明るさと気圧を 10 秒見る。終わりに [done]。 */
    fun watch(done: () -> Unit) {
        stop()
        this.done = done
        seen.clear()
        for ((type, name) in WATCHED) {
            val s = manager.getDefaultSensor(type)
            if (s == null) log("${name.first}: この端末には無い")
            else log("${name.first}: 見始めた(${s.name}、登録 ${manager.registerListener(this, s, SensorManager.SENSOR_DELAY_NORMAL)})")
        }
        main.postDelayed(finish, WATCH_MS)
    }

    /** 外す(途中で画面を離れた時も)。 */
    fun stop(): Boolean {
        val was = done != null
        main.removeCallbacks(finish)
        manager.unregisterListener(this)
        done = null
        return was
    }

    private fun end() {
        val d = done
        stop()
        for ((type, name) in WATCHED) if (manager.getDefaultSensor(type) != null) log(SensorStats.line(name.first, name.second, seen[type].orEmpty()))
        d?.invoke()
    }

    override fun onSensorChanged(e: SensorEvent) {
        seen.getOrPut(e.sensor.type) { ArrayList() } += e.values[0]
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
}
