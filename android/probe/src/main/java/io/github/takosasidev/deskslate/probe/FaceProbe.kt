// 顔の検出の調べ(追補3 Phase 0 の §8.1): 前のカメラの絵を 1 秒に 2 回、端末の FaceDetector にかけ、見つかった割合・見つからない時間・動きの値・かかった時間をまとめる。
// 絵は端末の画面に出すだけで、残さない・送らない(追補3 INV-1)。
package io.github.takosasidev.deskslate.probe

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.PointF
import android.media.FaceDetector
import java.util.Locale
import kotlin.math.abs

/** 1 回の見張りのまとめ(時刻はミリ秒。単体テストから同じ物を呼ぶ)。 */
class FaceStats(private val start: Long) {
    val isEmpty get() = frames == 0
    private var frames = 0
    private var found = 0
    private var lastFace = start
    private var now = start
    private val gaps = ArrayList<Long>() // 顔の無かった時間
    private val spent = ArrayList<Long>()
    private val motions = ArrayList<Float>()
    private var light = 0L

    fun add(at: Long, face: Boolean, motion: Float?, brightness: Int, ms: Long) {
        frames++
        now = at
        light += brightness
        spent += ms
        motion?.let { motions += it }
        if (!face) return
        found++
        gaps += at - lastFace
        lastFace = at
    }

    fun lines(): List<String> {
        if (frames == 0) return listOf("絵が 1 枚も来なかった")
        val all = gaps + (now - lastFace)
        fun f(v: Float) = String.format(Locale.ROOT, "%.1f", v)
        val m = motions.sorted()
        return listOf(
            "見た時間 ${(now - start) / 1000} 秒、絵 $frames 枚、顔あり $found 枚(${found * 100 / frames} %)",
            "顔の見つからない時間: 最長 ${all.max() / 1000} 秒、15 秒を超えた ${all.count { it > 15_000 }} 回、30 秒を超えた ${all.count { it > 30_000 }} 回",
            if (m.isEmpty()) "動きの値: なし" else "動きの値: 最小 ${f(m.first())}、中央 ${f(m[m.size / 2])}、上から 1 割 ${f(m[m.size * 9 / 10])}、最大 ${f(m.last())}",
            "1 枚の検出: 中央 ${spent.sorted()[spent.size / 2]} ms、最長 ${spent.max()} ms。絵の明るさの平均 ${light / frames}(0〜255)",
        )
    }
}

/** 灰色の絵(立てた向き)1 枚を見る。前の絵を覚えて、動きの値も出す。 */
class FaceEye {
    companion object {
        const val COLS = 32
        const val ROWS = 24

        /** [COLS]×[ROWS] の升の明るさの平均。 */
        fun shrink(y: ByteArray, width: Int, height: Int): IntArray {
            val sum = IntArray(COLS * ROWS)
            val n = IntArray(COLS * ROWS)
            for (r in 0 until height) for (c in 0 until width) {
                val i = r * ROWS / height * COLS + c * COLS / width
                sum[i] += y[r * width + c].toInt() and 0xFF
                n[i]++
            }
            return IntArray(sum.size) { sum[it] / maxOf(1, n[it]) }
        }

        /** 2 枚の升の差の平均。 */
        fun motion(a: IntArray, b: IntArray): Float = a.indices.sumOf { abs(a[it] - b[it]) }.toFloat() / a.size
    }

    class Seen(val face: Boolean, val motion: Float?, val brightness: Int, val ms: Long, val picture: Bitmap, val note: String)

    private var before: IntArray? = null

    fun look(gray: ByteArray, width: Int, height: Int): Seen {
        val w = width and 1.inv() // FaceDetector は偶数の幅だけ
        val pixels = IntArray(w * height) { val v = gray[it / w * width + it % w].toInt() and 0xFF; Color.rgb(v, v, v) }
        val picture = Bitmap.createBitmap(pixels, w, height, Bitmap.Config.RGB_565)
        val faces = arrayOfNulls<FaceDetector.Face>(1)
        val t = System.nanoTime()
        val count = FaceDetector(w, height, 1).findFaces(picture, faces)
        val ms = (System.nanoTime() - t) / 1_000_000
        val small = shrink(gray, width, height)
        val motion = before?.let { motion(it, small) }
        before = small
        val face = faces[0]?.takeIf { count > 0 }
        val shown = if (face == null) picture else framed(picture, face)
        val note = face?.let { String.format(Locale.ROOT, "顔あり(確かさ %.2f、目の間 %.0f 画素)", it.confidence(), it.eyesDistance()) } ?: "顔なし"
        return Seen(face != null, motion, small.average().toInt(), ms, shown, note)
    }

    private fun framed(picture: Bitmap, face: FaceDetector.Face): Bitmap {
        val out = picture.copy(Bitmap.Config.ARGB_8888, true)
        val mid = PointF().also(face::getMidPoint)
        val r = face.eyesDistance() * 1.3f
        Canvas(out).drawRect(mid.x - r, mid.y - r, mid.x + r, mid.y + r * 1.4f, Paint().apply { color = Color.GREEN; style = Paint.Style.STROKE; strokeWidth = 2f })
        return out
    }
}
