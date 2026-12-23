// 画面の寸法の決まり(Sizes)の単体テスト: 選べる升の全部で鍵の中身がはみ出さない、ミキサーの列が幅いっぱいか半分見えで流れる、
// タイルの大きな数字が一番小さい升でも収まる、入力欄の見出しの書式が動かせる。
package io.github.takosasidev.deskslate

import androidx.compose.ui.text.lerp
import kotlin.math.abs
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SizesTest {
    /** 下の台を出している時のパネルの広さ(横 1024×640 dp と縦 640×1024 dp)。 */
    private val panels = listOf(916f to 472f, 608f to 780f)

    @Test
    fun keyContentFitsInEveryCell() {
        for ((pw, ph) in panels) for (rows in 2..6) for (cols in 2..8) {
            val w = (pw - 12 * (cols - 1)) / cols
            val h = (ph - 12 * (rows - 1)) / rows
            val f = KeyFit.of(w, h)
            val room = h - KeyFit.FRAME
            val where = "$cols x $rows (${w.toInt()} x ${h.toInt()})"
            assertTrue(where, f.icon + f.gap + f.lines * f.label * KeyFit.LINE <= room + 0.01f)
            val withValue = (if (f.iconWithValue) f.icon + f.gap else 0f) + (f.label + f.value) * KeyFit.LINE + f.gap
            assertTrue(where, withValue <= room + 0.01f)
            // 記号は升の幅にも収まり、字は読める大きさ
            assertTrue(where, f.icon <= w - 16)
            assertTrue(where, f.label >= 12f && f.value >= 11f)
        }
    }

    /** PC の編集画面の下絵と同じ計算になる(docs/test-vectors/key-fit.json。数は小数 4 桁に丸めてある)。 */
    @Test
    fun keySizesMatchTheSharedVectors() {
        val doc = org.json.JSONObject(java.io.File("../../docs/test-vectors/key-fit.json").readText())
        val labels = doc.getJSONArray("labels").let { a -> List(a.length()) { a.getJSONObject(it) } }
        for (l in labels) assertEquals(l.getString("text"), l.getDouble("units"), Fit.units(l.getString("text")).toDouble(), 0.001)
        val cells = doc.getJSONArray("cells")
        assertTrue(cells.length() >= 70)
        for (i in 0 until cells.length()) {
            val c = cells.getJSONObject(i)
            val f = KeyFit.of(c.getDouble("w").toFloat(), c.getDouble("h").toFloat())
            val where = "${c.getInt("cols")} x ${c.getInt("rows")} ${c.getJSONArray("panel")}"
            fun near(name: String, want: Double, got: Float) = assertEquals("$where $name", want, got.toDouble(), 0.001)
            near("icon", c.getDouble("icon"), f.icon)
            near("label", c.getDouble("label"), f.label)
            near("value", c.getDouble("value"), f.value)
            near("gap", c.getDouble("gap"), f.gap)
            near("alone", c.getDouble("alone"), f.alone())
            near("art 192", c.getJSONArray("art").getDouble(0), f.alone(192))
            near("art 48", c.getJSONArray("art").getDouble(1), f.alone(48))
            assertEquals(where, c.getInt("lines"), f.lines)
            assertEquals(where, c.getBoolean("iconWithValue"), f.iconWithValue)
            for ((k, l) in labels.withIndex()) {
                near("one ${l.getString("text")}", c.getJSONArray("one").getDouble(k), f.labelFor(l.getString("text"), 1))
                near("wrap ${l.getString("text")}", c.getJSONArray("wrap").getDouble(k), f.labelFor(l.getString("text"), f.lines))
            }
        }
    }

    @Test
    fun usualPanelHasBigKeysWithTwoLinesAndLowRowsDropTheIconForTheValue() {
        val usual = KeyFit.of((916f - 36) / 4, (472f - 24) / 3)
        assertTrue(usual.icon > 44f && usual.label > 17f)
        assertEquals(2, usual.lines)
        assertTrue(usual.iconWithValue)
        val low = KeyFit.of(220f, (472f - 60) / 6)
        assertEquals(1, low.lines)
        assertTrue(!low.iconWithValue)
    }

    @Test
    fun labelsShrinkALittleInsteadOfDroppingTheLastCharacter() {
        val f = KeyFit.of((608f - 48) / 5, (780f - 24) / 3) // 縦向きの 5 列
        assertEquals(2, f.lines)
        // 8 字は 1 行に入る大きさまで縮める。短い物はそのまま。長い物は 2 行
        val eight = f.labelFor("見本のスクリプト", 2)
        assertTrue("$eight", eight < f.label && eight * 8 <= f.inner + 0.01f && eight >= KeyFit.MIN_LABEL)
        assertEquals(f.label, f.labelFor("メモ帳", 2), 0f)
        assertEquals(f.label, f.labelFor("配信の画面を切り替える", 2), 0f)
        for ((pw, ph) in panels) for (rows in 2..6) for (cols in 2..8) {
            val k = KeyFit.of((pw - 12 * (cols - 1)) / cols, (ph - 12 * (rows - 1)) / rows)
            for (n in 1..20) for (lines in 1..k.lines) {
                val s = k.labelFor("字".repeat(n), lines)
                assertTrue(s in KeyFit.MIN_LABEL..k.label)
                // 一番小さい字でなければ、行の数に収まっている
                if (s > KeyFit.MIN_LABEL) assertTrue("$cols x $rows $n 字 $lines 行", kotlin.math.ceil(n / (k.inner / s + 0.001f).toInt().toDouble()) <= lines)
            }
        }
    }

    @Test
    fun aPictureWithoutTextFillsTheKeyButNotBeyondItsPixels() {
        for ((pw, ph) in panels) for (rows in 2..6) for (cols in 2..8) {
            val k = KeyFit.of((pw - 12 * (cols - 1)) / cols, (ph - 12 * (rows - 1)) / rows)
            val side = minOf(k.inner, k.room)
            for (size in listOf(k.alone(), k.alone(192), k.alone(96), k.alone(8))) assertTrue("$cols x $rows $size", size in k.icon..side)
            assertTrue(k.alone(192) > k.alone())
            assertEquals(k.icon, k.alone(8), 0f) // 小さすぎる絵は、今までの大きさ
        }
        val big = KeyFit.of(452f, 230f)
        assertEquals(192 * 0.8f, big.alone(192), 0f)
    }

    @Test
    fun resultsFitInEveryCell() {
        val texts = listOf("OK", "見つかりません", "並びが変わりました", "失敗(-1073741510)", "承認が要ります\n(PC 側で)", "このアプリには\n送りません", "Not sent to\nthis app", "長く押すと\n動きます", "Press and\nhold to run", "Needs approval (on the PC)")
        for ((pw, ph) in panels) for (rows in 2..6) for (cols in 2..8) {
            val k = KeyFit.of((pw - 12 * (cols - 1)) / cols, (ph - 12 * (rows - 1)) / rows)
            for (t in texts) {
                val r = k.result(t)
                val where = "$cols x $rows $t $r"
                val need = t.lines().sumOf { kotlin.math.ceil(Fit.units(it) * r.text / k.inner).toInt() }
                assertTrue(where, r.lines >= need)
                assertTrue(where, need * r.text * KeyFit.LINE + (if (r.lamp > 0f) r.lamp + ResultFit.GAP else 0f) <= k.room + 0.01f)
                assertTrue(where, r.lamp == 0f || r.lamp in 10f..20f)
            }
        }
        // ふつうの升では、灯は大きいまま、行は決めた所で分かれる
        val usual = KeyFit.of((916f - 48) / 5, (472f - 24) / 3).result("このアプリには\n送りません")
        assertEquals(20f, usual.lamp, 0f)
        assertEquals(15f, usual.text, 0f)
    }

    @Test
    fun stripsShareTheWidthOrLeaveHalfOfTheNextOneVisible() {
        // 4 本と全体とマイク: 幅いっぱいに割る
        assertEquals((916f - 60) / 6, Strips.width(916f, 2, 4), 0.01f)
        // 少ない時は太くしすぎない
        assertEquals(Strips.MAX, Strips.width(916f, 2, 1), 0f)
        for (avail in listOf(916f, 608f)) for (fixed in 1..2) for (rows in 0..17) {
            val w = Strips.width(avail, fixed, rows)
            val n = fixed + rows
            val all = n * w + (n - 1) * Strips.GAP
            assertTrue(w in Strips.MIN..Strips.MAX)
            if (all <= avail + 0.01f) continue
            // 入りきらない: 流す所の右端の列は、半分ほど(2〜8 割)見えている
            val seen = (avail - fixed * (w + Strips.GAP)) / (w + Strips.GAP)
            assertTrue("$avail $fixed $rows: $w $seen", abs(seen - seen.toInt() - 0.5f) <= 0.3f)
        }
    }

    @Test
    fun wideTilesGrowTheirContentWithoutOverflowing() {
        for (w in 300..928 step 7) for (h in 148..900 step 13) {
            val a = TileFit.art(w.toFloat(), h.toFloat())
            assertTrue("$w x $h: $a", a in 60f..220f && a <= h - 2 * TileFit.PAD_V - TileFit.TITLE && w - 2 * TileFit.PAD_H - 14 - a >= 130)
            // 時計: 時刻(5 字)が幅に入り、日付の行と合わせて高さに入る
            val c = TileFit.big(w.toFloat(), h * 1.15f, 3.05f)
            assertTrue("$w x $h: $c", c * 3f <= w - 2 * TileFit.PAD_H && c * TileFit.LINE + (c * 0.32f).coerceIn(15f, 34f) * 1.35f <= h - 2 * TileFit.PAD_V - TileFit.TITLE + 0.01f)
        }
        assertEquals(0f, TileFit.art(240f, 200f), 0f)
    }

    /** 文だけのタイル: 短い文は 1 行で大きく、80 文字までの文はどの広さでも高さに収まる。 */
    @Test fun wordsFitTheTile() {
        for (w in 200..640 step 20) for (h in 148..460 step 12) for (n in listOf(1, 5, 9, 14, 20, 40, 80)) {
            val (size, lines) = TileFit.words(w.toFloat(), h.toFloat(), "あ".repeat(n))
            val where = "$w x $h, $n 字: $size, $lines 行"
            assertTrue(where, size in 15f..34f && lines >= 1 && lines * size * TileFit.WORDS_LINE + TileFit.WORDS_TOP <= h - 2 * TileFit.PAD_V - TileFit.TITLE + 0.01f)
            val perLine = ((w - 2 * TileFit.PAD_H) / size + 0.001f).toInt()
            if (size > 15f) assertTrue(where, kotlin.math.ceil(n / perLine.toDouble()) <= lines) // 縮めきっていないなら全部入っている
        }
        assertEquals(1, TileFit.words(240f, 320f, "録画中 01:23:45").second)
        assertTrue(TileFit.words(240f, 320f, "録画中 01:23:45").first > 24f)
    }

    /** 値の代わりの文: 1 字だけ次の行に落ちる長さなら、縮めて 1 行に。短い文と、折り返すしかない長い文は 17 のまま。 */
    @Test
    fun insteadDoesNotLeaveOneCharacterAlone() {
        val size = TileFit.instead(232f, "センサーが見つかりません")
        assertTrue("$size", size in 16f..16.9f && 12 * size <= 232f - 2 * TileFit.PAD_H)
        assertEquals(17f, TileFit.instead(232f, "確認中"), 0f)
        assertEquals(17f, TileFit.instead(232f, "温度とファンの取得が PC 側でオフになっています"), 0f)
    }

    @Test
    fun bigNumbersFitTheSmallestTile() {
        val w = DashGrid.MIN_WIDTH_DP.toFloat()
        val h = DashGrid.MIN_HEIGHT_DP.toFloat()
        // 「100」と小さな「%」、「1234」と「rpm」、「23:59」
        for (units in listOf(Fit.units("100") + 0.5f, Fit.units("1234") + 0.9f, Fit.units("23:59"))) {
            val s = TileFit.big(w, h, units)
            assertTrue(s * units <= w - 2 * TileFit.PAD_H + 0.01f)
            // 残りに、折れ線か文が 2 行は入る
            assertTrue(h - 2 * TileFit.PAD_V - TileFit.TITLE - s * TileFit.LINE >= 34f)
            assertTrue(s >= 40f)
        }
        assertEquals(132f, TileFit.big(900f, 500f, 3f), 0f)
    }

    /** 切り替えの札は、狭い画面(スマートフォンの縦と横、大きな字の設定)でも、最後の 1 つまで幅に入る。 */
    @Test
    fun segmentsAlwaysShowTheLastLabel() {
        val sets = listOf(listOf("タッチパッド", "テンキー", "文字") to 0, listOf("Touchpad", "Numpad", "Text") to 0, listOf("バーコード", "写真") to 2, listOf("しない", "1 分", "5 分", "15 分") to 0)
        for ((labels, icons) in sets) for (max in listOf(16f, 20.8f)) for (w in 200..900 step 7) {
            val (pad, size) = SegmentFit.of(w.toFloat(), labels, icons, max)
            val used = SegmentFit.FRAME * (labels.size + 1) + SegmentFit.ICON * icons + 2 * pad * labels.size + labels.map(Fit::units).sum() * size
            assertTrue("$labels $w dp: $used", used <= w + 0.01f)
            assertTrue("$labels $w dp: 字 $size", size >= 11f)
        }
        assertEquals(18f to 16f, SegmentFit.of(600f, sets[0].first, 0, 16f)) // 広ければ今までどおり
    }

    /** 入力欄の見出しは bodyLarge と bodySmall の間を動く。行の高さの単位が違うと、欄を出した時に落ちる(1 度落とした)。 */
    @Test
    fun textFieldLabelsCanMoveBetweenTheirTwoStyles() {
        assertEquals(TYPE.bodyLarge.fontSize, lerp(TYPE.bodyLarge, TYPE.bodySmall, 0f).fontSize)
        lerp(TYPE.bodyLarge, TYPE.bodySmall, 0.5f)
    }

    @Test
    fun textWidthIsEstimatedByCharacterKind() {
        assertEquals(1.8f, Fit.units("100"), 0.001f)
        assertEquals(3f, Fit.units("震度弱"), 0.001f)
        assertEquals(1.2f, Fit.units("ｱｲ"), 0.001f)
        assertEquals(19.6f, Fit.size(5f, 100f, 40f), 0.001f) // 2% 余らせる
        assertEquals(40f, Fit.size(0f, 100f, 40f), 0f)
    }
}
