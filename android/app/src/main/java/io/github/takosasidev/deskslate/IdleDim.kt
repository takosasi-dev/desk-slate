// 設定「触らない間は画面を暗くする」の決まり(android.* を参照しない。JVM の単体テストで確かめる)。
// 暗い間に触った指と「戻る」は、明るくするだけで画面へ渡さない(見えていないボタンを押させない)。窓の明るさと時計は MainActivity が持つ。
package io.github.takosasidev.deskslate

class IdleDim {
    /** 暗くしている。 */
    var on = false
        private set
    /** 指が触れている。 */
    var touching = false
        private set
    /** 暗い間に触れた指が、まだ離れていない。 */
    private var waking = false
    /** 暗い間か、時計が覆っている間に押した「戻る」が、まだ離れていない。 */
    private var backWaking = false

    /** 決めた時間が過ぎた。触れたまま(押している間のボタン)と、文字を打っている間([typing]。キーボードの指はここへ来ない)は暗くしない。 */
    fun expire(typing: Boolean) {
        on = !touching && !typing
    }

    /** 指の動き([down] = 1 本目が触れた、[up] = 最後の指が離れた・取り消された)。真なら画面へ渡す。 */
    fun touch(down: Boolean, up: Boolean): Boolean {
        if (down) {
            touching = true
            waking = on
        }
        on = false
        val pass = !waking
        if (up) {
            touching = false
            waking = false
        }
        return pass
    }

    /** 「戻る」のキー([down] = 押した、[up] = 離した)。画面いっぱいの時計が覆っている間([covered])も同じ。真なら画面へ渡す。 */
    fun back(down: Boolean, up: Boolean, covered: Boolean): Boolean {
        if (down) backWaking = on || covered
        on = false
        val pass = !backWaking
        if (up) backWaking = false
        return pass
    }

    /** 裏へ回った: 離れた知らせが来ないことがあるので、触れていない事にする。明るくしただけの指の続きは、この後に届いても渡さない(waking はそのまま)。 */
    fun left() {
        touching = false
    }

    /** 知らせが来た・キーを押した・画面に戻った。 */
    fun wake() {
        on = false
    }
}
