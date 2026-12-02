// 読み取りのタブの Android に依らない部分: カメラの Y 面を ZXing で読む(probe の Barcode.kt を写した物を 8 形式に広げた)、
// 同じ内容の 2 秒の無視、写真の縮める大きさ、履歴の出し方。単体テストから同じ物を呼ぶ。
// 読んだ中身(text)はログに書かない(INV-11)。
package io.github.takosasidev.deskslate.scan

import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.MultiFormatReader
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.ReaderException
import com.google.zxing.common.HybridBinarizer
import io.github.takosasidev.deskslate.ScanHistoryItem
import java.nio.ByteBuffer
import kotlin.math.max
import kotlin.math.roundToInt

/** D-14 の 8 形式。名前(BarcodeFormat.name)がそのまま ScanText の format になる。 */
val SCAN_FORMATS: List<BarcodeFormat> = listOf(
    BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
    BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.ITF, BarcodeFormat.QR_CODE,
)

object Luma {
    /**
     * Y 面を幅 x 高さの詰めた配列にする。rowStride > 幅なら行の後ろの詰め物を飛ばす。
     * 最後の行は幅の分しか無いことがあるので、まとめて読まずに 1 行ずつ読む。
     */
    fun packY(plane: ByteBuffer, width: Int, height: Int, rowStride: Int): ByteArray {
        val out = ByteArray(width * height)
        val buf = plane.duplicate()
        val base = buf.position()
        if (rowStride == width) {
            buf.get(out)
        } else {
            for (row in 0 until height) {
                buf.position(base + row * rowStride)
                buf.get(out, row * width, width)
            }
        }
        return out
    }

    /** 時計回りに 90 度回す。戻り値は 幅 = height、高さ = width。 */
    fun rotate90(src: ByteArray, width: Int, height: Int): ByteArray {
        val out = ByteArray(src.size)
        for (y in 0 until height) {
            for (x in 0 until width) {
                out[x * height + (height - 1 - y)] = src[y * width + x]
            }
        }
        return out
    }
}

/** 読めた 1 件(format は BarcodeFormat の名前)。 */
data class Decoded(val format: String, val text: String)

/** 8 形式をまとめて読む。PlanarYUVLuminanceSource は回転に対応しないので、そのまま → 90 度回して の順に試す(probe と同じ)。 */
class BarcodeReader {
    private val reader = MultiFormatReader().apply {
        setHints(mapOf(DecodeHintType.POSSIBLE_FORMATS to SCAN_FORMATS))
    }

    fun decode(y: ByteArray, width: Int, height: Int): Decoded? =
        tryDecode(y, width, height) ?: tryDecode(Luma.rotate90(y, width, height), height, width)

    private fun tryDecode(y: ByteArray, width: Int, height: Int): Decoded? {
        val source = PlanarYUVLuminanceSource(y, width, height, 0, 0, width, height, false)
        return try {
            val r = reader.decodeWithState(BinaryBitmap(HybridBinarizer(source)))
            if (r.text.isNullOrEmpty()) null else Decoded(r.barcodeFormat.name, r.text)
        } catch (e: ReaderException) {
            null
        } finally {
            reader.reset()
        }
    }
}

/**
 * 同じ内容を [windowMs] の間は無視する(FR-23)。起点は「最後に見えた時」: かざしたままの間は何度読めても 1 回だけ通し、
 * 2 秒以上外してからもう一度かざすと通る。時計は呼ぶ側が渡す(テストのため)。
 */
class ScanDedup(private val windowMs: Long = 2_000) {
    private val lastSeen = HashMap<String, Long>()

    /** 通すなら真。通さなくても「見えた時」は更新する。 */
    fun accept(text: String, nowMs: Long): Boolean {
        lastSeen.entries.removeAll { nowMs - it.value >= windowMs }
        val fresh = text !in lastSeen
        lastSeen[text] = nowMs
        return fresh
    }

    fun clear() = lastSeen.clear()
}

/** 写真の縮め方(D-15: 長辺 2560 以下)。 */
object PhotoSize {
    const val MAX_LONG = 2560
    const val QUALITY = 85

    /** 縮めた後の幅と高さ。長辺が [maxLong] 以下ならそのまま。縦横比を保ち、短い辺は 1 以上。 */
    fun target(width: Int, height: Int, maxLong: Int = MAX_LONG): Pair<Int, Int> {
        val long = max(width, height)
        if (long <= maxLong) return width to height
        val s = maxLong.toDouble() / long
        return max(1, (width * s).roundToInt()).coerceAtMost(maxLong) to max(1, (height * s).roundToInt()).coerceAtMost(maxLong)
    }

    /** 読み込みの間引き(2 の累乗)。間引いた後も長辺が [maxLong] 以上残る一番大きい値(画質を落としすぎない)。 */
    fun sampleSize(width: Int, height: Int, maxLong: Int = MAX_LONG): Int {
        val long = max(width, height)
        var n = 1
        while (long / (n * 2) >= maxLong) n *= 2
        return n
    }
}

/** 履歴に出す行: 新しい順(scanId の大きい順。Connector の並べ方に頼らない)に 20 件まで(FR-23)。 */
fun recentHistory(history: List<ScanHistoryItem>, limit: Int = 20): List<ScanHistoryItem> =
    history.sortedByDescending { it.scanId }.take(limit)

/** 形式の短い名前(EAN_13 → EAN-13、QR_CODE → QR)。 */
fun formatLabel(format: String): String = format.removeSuffix("_CODE").replace('_', '-')
