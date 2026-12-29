// 触らない間だけ暗くする決まり(IdleDim)の試験: 暗い間に触った指を渡さない事と、暗くしてはいけない時。
package io.github.takosasidev.deskslate

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class IdleDimTest {
    private val dim = IdleDim()

    private fun down() = dim.touch(down = true, up = false)
    private fun move() = dim.touch(down = false, up = false)
    private fun up() = dim.touch(down = false, up = true)

    @Test
    fun theTouchThatBrightensIsNotPassedOnUntilItLeaves() {
        dim.expire(typing = false)
        assertTrue(dim.on)
        assertFalse(down())
        assertFalse("触れた時に明るくなる", dim.on)
        assertFalse(move())
        assertFalse("離す動きも渡さない(渡すと、押していないボタンが離れた事になる)", up())
        assertTrue("次からは普通に押せる", down())
        assertTrue(up())
    }

    @Test
    fun touchesOnABrightScreenAreAlwaysPassedOn() {
        assertTrue(down())
        assertTrue(move())
        assertTrue(up())
    }

    @Test
    fun aHeldButtonKeepsTheScreenBright() {
        down()
        dim.expire(typing = false)
        assertFalse(dim.on)
        assertTrue("押している間のボタンは、離した事が届く", up())
        dim.expire(typing = false)
        assertTrue(dim.on)
    }

    /** 触れたままの間は、画面いっぱいの時計も数え始めない(MainActivity が見る)。 */
    @Test
    fun itKnowsThatAFingerIsStillDown() {
        assertFalse(dim.touching)
        down()
        assertTrue(dim.touching)
        move()
        dim.wake()
        assertTrue(dim.touching)
        up()
        assertFalse(dim.touching)
    }

    @Test
    fun typingKeepsTheScreenBright() {
        dim.expire(typing = true)
        assertFalse(dim.on)
    }

    @Test
    fun theBackKeyOnADarkOrCoveredScreenOnlyBringsItBack() {
        fun press(covered: Boolean) = dim.back(down = true, up = false, covered)
        fun release() = dim.back(down = false, up = true, covered = false) // 離した時には、もう明るい・時計も消えている
        dim.expire(typing = false)
        assertFalse(press(covered = false))
        assertFalse(dim.on)
        assertFalse(release())
        assertFalse(press(covered = true))
        assertFalse("押し続けている間", dim.back(down = false, up = false, covered = false))
        assertFalse(release())
        assertTrue("次からは普段どおり", press(covered = false))
        assertTrue(release())
    }

    @Test
    fun anAlertBrightensAndTheNextTouchIsPassedOn() {
        dim.expire(typing = false)
        dim.wake()
        assertFalse(dim.on)
        assertTrue(down())
    }
}
