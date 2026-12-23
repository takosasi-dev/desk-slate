// 顔の見張りのまとめ・動きの値(追補3)と、DNS の問い合わせのバイト列・答えの見分け(追補5 AC-4)の単体テスト。
package io.github.takosasidev.deskslate.probe

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class FaceNetTest {
    @Test
    fun `顔の無かった時間は_始まりと終わりの分も数える`() {
        val s = FaceStats(1000)
        assertEquals(listOf("絵が 1 枚も来なかった"), s.lines())
        s.add(1500, face = false, motion = null, brightness = 100, ms = 4)
        s.add(21_000, face = true, motion = 2f, brightness = 100, ms = 6) // 20 秒
        s.add(22_000, face = true, motion = 1f, brightness = 50, ms = 8)
        s.add(61_000, face = false, motion = 9f, brightness = 50, ms = 30) // 終わりまで 39 秒
        assertEquals(
            listOf(
                "見た時間 60 秒、絵 4 枚、顔あり 2 枚(50 %)",
                "顔の見つからない時間: 最長 39 秒、15 秒を超えた 2 回、30 秒を超えた 1 回",
                "動きの値: 最小 1.0、中央 2.0、上から 1 割 9.0、最大 9.0",
                "1 枚の検出: 中央 8 ms、最長 30 ms。絵の明るさの平均 75(0〜255)",
            ),
            s.lines(),
        )
    }

    @Test
    fun `動きの値は_升の明るさの差の平均`() {
        val dark = FaceEye.shrink(ByteArray(320 * 240), 320, 240)
        val half = FaceEye.shrink(ByteArray(320 * 240) { if (it % 320 < 160) -56 else 0 }, 320, 240) // 左の半分が 200
        assertEquals(FaceEye.COLS * FaceEye.ROWS, half.size)
        assertEquals(200, half[0])
        assertEquals(0, half[FaceEye.COLS - 1])
        assertEquals(100f, FaceEye.motion(dark, half), 0f)
        assertEquals(0f, FaceEye.motion(half, half), 0f)
        // 縦に回した絵でも升の数は同じ
        assertEquals(FaceEye.COLS * FaceEye.ROWS, FaceEye.shrink(ByteArray(240 * 320), 240, 320).size)
    }

    @Test
    fun `DNS の問い合わせは A の 1 問だけ`() {
        val want = byteArrayOf(
            0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0,
            7, 'e'.code.toByte(), 'x'.code.toByte(), 'a'.code.toByte(), 'm'.code.toByte(), 'p'.code.toByte(), 'l'.code.toByte(), 'e'.code.toByte(),
            3, 'c'.code.toByte(), 'o'.code.toByte(), 'm'.code.toByte(), 0, 0, 1, 0, 1,
        )
        assertArrayEquals(want, Dns.query(0x1234, "example.com."))
        val reply = want.copyOf().also { it[2] = 0x81.toByte() }
        assertTrue(Dns.answers(0x1234, reply, reply.size))
        assertFalse(Dns.answers(0x1235, reply, reply.size)) // 違う ID
        assertFalse(Dns.answers(0x1234, want, want.size)) // 問い合わせそのもの
        assertFalse(Dns.answers(0x1234, reply, 11))
    }
}
