// キーのつまみの送りの間引き(TurnSender)。
package io.github.takosasidev.deskslate

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TurnTest {
    private val t = TurnSender()

    @Test
    fun 続けて回すと_50_ミリ秒ごとにまとめて送る() {
        t.begin("a")
        assertEquals(1, t.move("a", 1, 100))
        assertNull(t.move("a", 1, 120))
        assertNull(t.move("a", 1, 149))
        assertEquals(150L, t.flushAt())
        assertNull(t.flush(149))
        assertEquals(2, t.flush(150))
        assertNull(t.flushAt())
        assertNull("動かさなければ、時が進んでも送らない", t.flush(10_000))
    }

    @Test
    fun 行って戻った分は打ち消し合い_一度に送るのは_6_段まで() {
        t.begin("a")
        t.move("a", 1, 100)
        t.move("a", 3, 110)
        t.move("a", -3, 120)
        assertNull(t.flushAt())
        assertNull(t.flush(200))
        assertEquals(TurnSender.MAX, t.move("a", 20, 300))
        assertEquals("超えた分はためない", null, t.flush(400))
        assertEquals(-TurnSender.MAX, t.move("a", -20, 500))
    }

    @Test
    fun 離すと残りを送り_もう一度は何もしない() {
        t.begin("a")
        t.move("a", 1, 100)
        t.move("a", 2, 110)
        assertEquals(2, t.end("a", 111))
        assertNull(t.active)
        assertNull(t.end("a", 112))
        assertNull(t.move("a", 1, 500))
    }

    @Test
    fun 断られたら_そのなぞりの残りは送らず_次のなぞりからまた送る() {
        t.begin("a")
        t.move("a", 1, 100)
        t.move("a", 1, 110)
        assertEquals("a", t.refuse())
        assertNull(t.flushAt())
        assertNull(t.move("a", 5, 500))
        assertNull(t.end("a", 501))
        assertEquals("離した後に届いた断りも、その鍵の物", "a", t.refuse())
        t.begin("a")
        assertEquals(1, t.move("a", 1, 600))
    }

    @Test
    fun 一度に回せるのは_1_つ() {
        t.begin("a")
        t.begin("b")
        assertEquals("a", t.active)
        assertNull(t.move("b", 1, 100))
        assertNull(t.end("b", 100))
        assertEquals("a", t.active)
        t.clear()
        assertNull(t.active)
        assertNull(t.refuse())
    }

    /** 押した時と同じ重ねで理由を出し、時が来たら消える。待っている押下には触らない。 */
    @Test
    fun 断りの理由は鍵に重なり_消える() {
        val p = PressTracker()
        p.press("x", 0)
        p.refused("a", "blocked_app", 100)
        assertEquals(Overlay(false, "blocked_app", null, 100 + PressTracker.FAIL_SHOW_MS), p.overlays["a"])
        assertEquals(setOf("x"), p.waiting)
        p.tick(100 + PressTracker.FAIL_SHOW_MS)
        assertNull(p.overlays["a"])
    }
}
