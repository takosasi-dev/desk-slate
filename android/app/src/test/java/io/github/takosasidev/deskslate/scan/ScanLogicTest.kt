// 読み取りのタブの Android に依らない部分のテスト: 同じ内容の 2 秒の無視、写真の縮める大きさ(長辺 2560)、
// 履歴の 20 件と並び、ZXing で作った EAN-13・QR を そのまま / 90 度回して 読めること、rowStride の詰め直し。
package io.github.takosasidev.deskslate.scan

import com.google.zxing.BarcodeFormat
import com.google.zxing.MultiFormatWriter
import io.github.takosasidev.deskslate.ScanHistoryItem
import io.github.takosasidev.deskslate.ScanState
import java.nio.ByteBuffer
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ScanLogicTest {
    // ---- 2 秒の無視 ----

    @Test
    fun sameTextIsIgnoredWithinTwoSeconds() {
        val d = ScanDedup()
        assertTrue(d.accept("4901234567894", 0))
        assertFalse(d.accept("4901234567894", 1_999))
    }

    @Test
    fun differentTextPassesAtOnce() {
        val d = ScanDedup()
        assertTrue(d.accept("A", 0))
        assertTrue(d.accept("B", 10))
        assertFalse(d.accept("A", 20))
    }

    @Test
    fun heldInFrontCountsOnceUntilTakenAwayForTwoSeconds() {
        // 起点は「最後に見えた時」(仮決め): かざしたままなら何度読めても 1 回だけ
        val d = ScanDedup()
        assertTrue(d.accept("X", 0))
        for (t in 500L..6_000L step 500) assertFalse("t=$t", d.accept("X", t))
        // 2 秒外してから、もう一度かざす
        assertTrue(d.accept("X", 8_000))
    }

    @Test
    fun passesExactlyAtTwoSeconds() {
        val d = ScanDedup()
        assertTrue(d.accept("X", 1_000))
        assertTrue(d.accept("X", 3_000))
    }

    // ---- 写真の大きさ ----

    @Test
    fun landscapeIsShrunkToLongSide2560() {
        assertEquals(2560 to 1920, PhotoSize.target(3264, 2448))
    }

    @Test
    fun portraitIsShrunkToLongSide2560() {
        assertEquals(1920 to 2560, PhotoSize.target(2448, 3264))
    }

    @Test
    fun smallOrExactIsKept() {
        assertEquals(1280 to 720, PhotoSize.target(1280, 720))
        assertEquals(2560 to 1440, PhotoSize.target(2560, 1440))
        assertEquals(2560 to 2560, PhotoSize.target(2560, 2560))
    }

    @Test
    fun oddRatioRoundsAndKeepsAtLeastOnePixel() {
        assertEquals(2560 to 1, PhotoSize.target(5000, 1))
        assertEquals(2560 to 1441, PhotoSize.target(4000, 2251)) // 2251 * 0.64 = 1440.64
    }

    @Test
    fun sampleSizeKeepsLongSideAtLeastTarget() {
        assertEquals(1, PhotoSize.sampleSize(3264, 2448))
        assertEquals(2, PhotoSize.sampleSize(6000, 4000))
        assertEquals(4, PhotoSize.sampleSize(10240, 7680))
        assertEquals(1, PhotoSize.sampleSize(800, 600))
    }

    // ---- 履歴 ----

    private fun item(id: Long) = ScanHistoryItem(id, "EAN_13", "t$id", ScanState.OK)

    @Test
    fun historyShowsNewest20() {
        val rows = recentHistory((1L..25L).map(::item))
        assertEquals(20, rows.size)
        assertEquals(25L, rows.first().scanId)
        assertEquals(6L, rows.last().scanId)
    }

    @Test
    fun historyOrderDoesNotDependOnListOrder() {
        val rows = recentHistory(listOf(item(3), item(1), item(2)))
        assertEquals(listOf(3L, 2L, 1L), rows.map { it.scanId })
    }

    @Test
    fun formatLabels() {
        assertEquals("EAN-13", formatLabel("EAN_13"))
        assertEquals("QR", formatLabel("QR_CODE"))
        assertEquals("CODE-128", formatLabel("CODE_128"))
        assertEquals("ITF", formatLabel("ITF"))
    }

    // ---- 読む ----

    /** ZXing で絵を作り、白黒の Y 面にする(余白つき)。 */
    private fun render(format: BarcodeFormat, text: String, w: Int, h: Int): ByteArray {
        val m = MultiFormatWriter().encode(text, format, w, h)
        val out = ByteArray(m.width * m.height)
        for (y in 0 until m.height) for (x in 0 until m.width) out[y * m.width + x] = if (m.get(x, y)) 0 else 255.toByte()
        assertEquals(w, m.width)
        assertEquals(h, m.height)
        return out
    }

    @Test
    fun readsEan13UprightAndSideways() {
        val y = render(BarcodeFormat.EAN_13, "4901234567894", 400, 200)
        assertEquals(Decoded("EAN_13", "4901234567894"), BarcodeReader().decode(y, 400, 200))
        // 端末を縦に持ったときの向き(画像の中でバーが横に寝ている)
        val turned = Luma.rotate90(y, 400, 200)
        assertEquals(Decoded("EAN_13", "4901234567894"), BarcodeReader().decode(turned, 200, 400))
    }

    @Test
    fun readsQrAndCode128() {
        val qr = render(BarcodeFormat.QR_CODE, "https://example.com/a?b=1", 300, 300)
        assertEquals(Decoded("QR_CODE", "https://example.com/a?b=1"), BarcodeReader().decode(qr, 300, 300))
        val c128 = render(BarcodeFormat.CODE_128, "ABC-123", 400, 160)
        assertEquals(Decoded("CODE_128", "ABC-123"), BarcodeReader().decode(c128, 400, 160))
    }

    @Test
    fun blankImageReadsNothing() {
        val blank = ByteArray(320 * 240) { 255.toByte() }
        assertNull(BarcodeReader().decode(blank, 320, 240))
    }

    @Test
    fun packYDropsRowPadding() {
        // 幅 3、rowStride 5、最後の行は幅の分しか無い
        val buf = ByteBuffer.wrap(byteArrayOf(1, 2, 3, 0, 0, 4, 5, 6, 0, 0, 7, 8, 9))
        assertArrayEquals(byteArrayOf(1, 2, 3, 4, 5, 6, 7, 8, 9), Luma.packY(buf, 3, 3, 5))
    }
}
