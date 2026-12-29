// T1 パネルの決まり(時刻は引数でもらう純粋な部分): ページの決め方(新しい並び・ShowPage と force・フォルダと戻り道)、ボタンに出す値(ButtonLive)、鳴っているタイマー、
// 押下の追跡(pressId・2 秒の応答なし・結果を出す長さ・遅れて届いた結果)、押している間だけのボタンの送り直しと離す、送る関所、
// 結果の理由から重ねる文(画面設計書 §4.2 の表)。
// Compose を参照しない(JVM の単体テストで確かめる)。押下の追跡はメインスレッドだけで触る。
package io.github.takosasidev.deskslate

object Pages {
    /** ページの並び(札となぞって送る列)に出す物: フォルダでないページ。全部がフォルダなら(PC は作らない)全部。 */
    fun row(layout: PanelLayout): List<PanelPage> = layout.pages.filter { !it.folder }.ifEmpty { layout.pages }

    /** 札と列が指すページ(並びにある物): 今のページ。フォルダの中なら、開いた時にいたページ(分からなければ先頭。ページが無ければ null)。 */
    fun base(layout: PanelLayout, current: String?, trail: List<String>): String? {
        val row = row(layout).map { it.id }
        return current.takeIf { it in row } ?: trail.lastOrNull { it in row } ?: row.firstOrNull()
    }

    /** 開いているフォルダ(並びに無いページ)。フォルダの外なら null。 */
    fun folder(layout: PanelLayout, current: String?): PanelPage? = layout.page(current)?.takeIf { it !in row(layout) }

    /** 新しい並びが届いた: 今のページが残っていればそのまま、無ければ [back] と同じ(ページが無ければ null)。 */
    fun afterLayout(layout: PanelLayout, current: String?, trail: List<String> = emptyList()): String? = layout.page(current)?.id ?: back(layout, trail)

    /** フォルダから戻る先: 来た道の最後の、まだあるページ。無ければ並びの先頭。 */
    fun back(layout: PanelLayout, trail: List<String>): String? = trail.lastOrNull { layout.page(it) != null } ?: row(layout).firstOrNull()?.id

    /**
     * [from] から [to] へ移った後の戻り道(後ろが新しい)。フォルダへ入れば [from] を足し、道の途中のフォルダへ戻ればそこまで切る。
     * ふつうのページへ出たら空。消えたページは道からも落とす。
     */
    fun trail(layout: PanelLayout?, from: String?, to: String?, trail: List<String>): List<String> {
        if (layout?.page(to)?.folder != true) return emptyList()
        return (if (from == null) trail else trail + from).takeWhile { it != to }.filter { layout.page(it) != null }
    }

    /**
     * ShowPage(FR-11): 自動の切り替えがオンか、ボタン(ページへ移る)からの [force] のとき、そのページが並びにあれば移る。
     * ほかは今のページのまま(force でも無いページへは移らない)。
     */
    fun onShowPage(layout: PanelLayout?, current: String?, target: String, auto: Boolean, force: Boolean = false): String? =
        if ((auto || force) && layout?.page(target) != null) target else current
}

/** ボタンに出す値(ButtonLive)の決まり。値はセッションの間だけ持ち、切れたら捨てる(Connector の clearPanel)。 */
object Live {
    /** 1 つの値の上限(PC の 20 文字に合わせ、コードポイントで数える)。 */
    const val MAX = 20

    /**
     * 届いた分を足し込む(PC は変わった物だけ送るので置き換えない)。空の文字はその値を消す(仮決め: 契約に消し方が無いため)。
     * 並びに無い ID も残す(並びより先に届いた物と、トグルで並びが送り直された時に消えないように。出すのは並びにあるボタンだけ)。
     */
    fun merge(current: Map<String, String>, incoming: Map<String, String>): Map<String, String> {
        val out = LinkedHashMap(current)
        for ((id, v) in incoming) if (v.isEmpty()) out.remove(id) else out[id] = v
        return out
    }

    /** ボタンの下に出す文字: 無ければ null。制御文字(改行など)は空白にし、[MAX] 文字で切る(1 行で出すため)。 */
    fun text(values: Map<String, String>, buttonId: String): String? {
        val v = values[buttonId]?.map { if (it.isISOControl()) ' ' else it }?.joinToString("")?.trim()
        if (v.isNullOrEmpty()) return null
        return if (v.codePointCount(0, v.length) <= MAX) v else v.substring(0, v.offsetByCodePoints(0, MAX))
    }
}

/** 真ん中のあるつまみ(並びの mid): 値は 0〜100 のままで、50 を 0 として、上を +、下を - で見せる。 */
object MidDial {
    const val CENTER = 50
    /** 数字の幅([Fit.units] の数え方で、いちばん長い「-100」)。 */
    const val UNITS = 2.4f
    private const val CATCH = 2

    fun number(level: Int): String = ((level - CENTER) * 2).let { if (it > 0) "+$it" else "$it" }

    /** 真ん中の近くでは、真ん中に吸い付く(見ないで戻せるように)。 */
    fun caught(level: Int): Int = if (level in CENTER - CATCH..CENTER + CATCH) CENTER else level

    /** [i] 番目の目盛りの点き具合(0〜1)。[at] は今の所(目盛りの数え方)、[center] は真ん中の目盛り(いつも点く)。 */
    fun lit(at: Float, i: Int, center: Int): Float = when {
        i > center -> (at - i + 1).coerceIn(0f, 1f)
        i < center -> (i - at + 1).coerceIn(0f, 1f)
        else -> 1f
    }
}

/** 鳴っているタイマー 1 つ。[until] を過ぎたら、PC から何も届かなくても帯を消す。 */
data class Ring(val buttonId: String, val until: Long)

/** 鳴っているタイマー(TimerDone で足し、触って止めるまで上の帯に出す。古い順)。 */
object Ringing {
    /** 帯を出しておく上限。PC が点滅させる 1 分より少し長く(値が届かなくなっても、帯が残り続けないように)。 */
    const val MAX_MS = 65_000L
    private const val ZERO = "0:00"

    fun start(ringing: List<Ring>, buttonId: String, now: Long): List<Ring> = stop(ringing, buttonId) + Ring(buttonId, now + MAX_MS)

    fun stop(ringing: List<Ring>, buttonId: String): List<Ring> = ringing.filter { it.buttonId != buttonId }

    /** 時が進んだ: 上限を過ぎた物を消す。 */
    fun tick(ringing: List<Ring>, now: Long): List<Ring> = ringing.filter { it.until > now }

    /** 値が届いた: 「0:00」から別の値に変わったタイマーは、止まった(押した・PC の 1 分が過ぎた・もう一度始めた)。 */
    fun afterLive(ringing: List<Ring>, before: Map<String, String>, incoming: Map<String, String>): List<Ring> =
        ringing.filterNot { before[it.buttonId] == ZERO && (incoming[it.buttonId] ?: ZERO) != ZERO }

    fun afterLayout(ringing: List<Ring>, layout: PanelLayout): List<Ring> = ringing.filter { layout.button(it.buttonId) != null }
}

/** ボタンの上に重ねる結果。[reason] は成功なら null、2 秒返らなければ [PressTracker.NO_RESPONSE]。[until] まで出す。 */
data class Overlay(val ok: Boolean, val reason: String?, val detail: String?, val until: Long)

/**
 * 押下の番号と結果の待ち(FR-10)。押すたびに pressId を 1 ずつ増やし(セッションをまたいでも戻さない)、
 * [ACK_MS] 返らなければ「応答なし」を重ねる。その後に届いた結果(長いスクリプトなど)も、覚えている間は重ねて出す。
 */
class PressTracker {
    private class Sent(val buttonId: String, val at: Long, val hold: Boolean) {
        var timedOut = false
    }

    private var lastId = 0L
    private val sent = LinkedHashMap<Long, Sent>()

    /** ボタンの ID → 今重ねている結果。 */
    var overlays: Map<String, Overlay> = emptyMap()
        private set

    /** 結果を待っているボタンの ID(押したままのボタンは沈んだ鍵が答えなので入れない)。 */
    val waiting: Set<String> get() = sent.values.filter { !it.timedOut && !it.hold }.mapTo(HashSet()) { it.buttonId }

    /**
     * そのボタンの結果を待っている最中か(「応答なし」になった後は偽)。真の間は同じボタンの押下を送らない:
     * 1 回触れたつもりの押下が 0.2 秒の間に 3 回届いた事があった(本物の実行の確かめ 2026-11-27)。結果はふつう数十 ms で返るので、
     * 音量のような続けて押すボタンは今までどおり押せる。長いスクリプトは 2 秒で「応答なし」になり、その後の押下は PC が busy で返す。
     */
    fun pending(buttonId: String): Boolean = sent.values.any { it.buttonId == buttonId && !it.timedOut }

    /** 押した: 新しい pressId を返す。そのボタンの前の結果は消す。[hold] は押したままのボタンの最初の down=true(成功の結果を重ねない)。 */
    fun press(buttonId: String, now: Long, hold: Boolean = false): Long {
        val id = ++lastId
        sent[id] = Sent(buttonId, now, hold)
        // 遅れて届く結果のために覚えるのは直近の分だけ
        while (sent.size > KEEP) sent.remove(sent.keys.first())
        overlays = overlays - buttonId
        return id
    }

    /**
     * 結果が届いた: 覚えている押下なら、そのボタンに重ねて真(成功は [SHOW_MS]、断りと失敗は理由を読めるよう [FAIL_SHOW_MS])。知らない pressId は捨てて偽。
     * 押したままのボタンの成功は重ねない(沈んだ鍵が答え)。「応答なし」を出していれば消す。
     */
    fun result(r: ButtonResult, now: Long): Boolean {
        val s = sent.remove(r.pressId) ?: return false
        overlays = if (s.hold && r.ok) {
            overlays - s.buttonId
        } else {
            overlays + (s.buttonId to Overlay(r.ok, if (r.ok) null else r.reason, r.detail, now + if (r.ok) SHOW_MS else FAIL_SHOW_MS))
        }
        return true
    }

    /** 押下でない操作(キーのつまみを回した)が断られた: 理由だけを重ねる。 */
    fun refused(buttonId: String, reason: String, now: Long) {
        overlays = overlays + (buttonId to Overlay(false, reason, null, now + FAIL_SHOW_MS))
    }

    /** 時が進んだ: 返らないまま [ACK_MS] 過ぎた押下に「応答なし」を重ね、出し終えた重ねを消す。変わったら真。 */
    fun tick(now: Long): Boolean {
        var changed = false
        for (s in sent.values) {
            if (!s.timedOut && now - s.at >= ACK_MS) {
                s.timedOut = true
                overlays = overlays + (s.buttonId to Overlay(false, NO_RESPONSE, null, now + FAIL_SHOW_MS))
                changed = true
            }
        }
        val kept = overlays.filterValues { it.until > now }
        if (kept.size != overlays.size) {
            overlays = kept
            changed = true
        }
        return changed
    }

    /** 次に [tick] を呼ぶ時刻(待つ物が無ければ null)。 */
    fun nextDue(): Long? = (sent.values.filter { !it.timedOut }.map { it.at + ACK_MS } + overlays.values.map { it.until }).minOrNull()

    /** セッションが変わった: 待ちと重ねを全部捨てる(古い「応答なし」を新しいセッションに出さない)。pressId は戻さない。 */
    fun clear() {
        sent.clear()
        overlays = emptyMap()
    }

    companion object {
        const val ACK_MS = 2_000L
        const val SHOW_MS = 1_000L
        const val FAIL_SHOW_MS = 2_500L
        const val NO_RESPONSE = "no_response"
        private const val KEEP = 32
    }
}

/**
 * パネルの押下を送る関所(ButtonPress と ButtonHold で同じ): 認証の後・機能「パネル」がオン・非常停止でない・並びにその ID がある。
 * 押したままを続けるかもこれで見る(偽になったら離す)。
 */
fun panelOpen(authed: Boolean, features: Features?, panic: Boolean, layout: PanelLayout?, buttonId: String): Boolean =
    authed && features?.panel == true && !panic && layout?.button(buttonId) != null

/**
 * 押している間だけのボタン(docs/protocol.md の ButtonHold)の端末の状態。押しているのは同時に 1 つで、押している間は [RESEND_MS] ごとに
 * 同じ pressId で送り直す。離す([up])は押した物を 1 回だけ返す(どの終わり方でも down=false を 1 回にし、PC のキーを押したままにしない)。
 * 時刻は引数でもらう。メインスレッドだけで触る。
 */
class HoldTracker {
    data class Held(val buttonId: String, val pressId: Long)

    var held: Held? = null
        private set
    private var nextAt = 0L

    /** 触れた: 押していなければ覚えて真。もう別の指で押しているなら偽(送らない。PC は同時に 1 つしか押さない)。 */
    fun down(buttonId: String, pressId: Long, now: Long): Boolean {
        if (held != null) return false
        held = Held(buttonId, pressId)
        nextAt = now + RESEND_MS
        return true
    }

    /** 送り直す時刻なら押している物を返し、次の時刻を決める(早ければ null)。 */
    fun resend(now: Long): Held? {
        val h = held ?: return null
        if (now < nextAt) return null
        nextAt = now + RESEND_MS
        return h
    }

    /** 次に [resend] を呼ぶ時刻(押していなければ null)。 */
    fun nextDue(): Long? = if (held == null) null else nextAt

    /** 離す: [buttonId](null なら何でも)を押していれば忘れて返す。2 回目からは null。 */
    fun up(buttonId: String? = null): Held? {
        val h = held ?: return null
        if (buttonId != null && h.buttonId != buttonId) return null
        held = null
        return h
    }

    companion object {
        /** PC が押したままを離す 1 秒より短く(パッドの左右と同じ)。 */
        const val RESEND_MS = 400L
    }
}

/**
 * キーのつまみの送り: 指が回した段をためて、[INTERVAL_MS] に 1 回まで送る。指が動いた分だけで、止めている間は何も送らない(時計でのくり返しは無い)。
 * 行って戻った分は打ち消し合い、一度に送るのは [MAX] 段まで(PC も 1 秒の数を抑え、超えた分は捨てる)。断られたら、そのなぞりの残りは送らない。一度に回せるのは 1 つ。
 */
class TurnSender {
    /** 触れているつまみ(ボタンの ID)。 */
    var active: String? = null
        private set
    /** 最後に触れたつまみ(断りは、離した後に届く事もある)。 */
    var last: String? = null
        private set
    private var refused = false
    private var pending = 0
    private var sentAt: Long? = null

    /** 指が触れてなぞり始めた(別のつまみを回している間は何もしない)。 */
    fun begin(id: String) {
        if (active != null) return
        active = id
        last = id
        refused = false
        pending = 0
    }

    /** 回した: 今送る段を返す(間引きの間なら null で、[flushAt] に送る)。 */
    fun move(id: String, steps: Int, now: Long): Int? {
        if (id != active || refused) return null
        pending += steps
        return flush(now)
    }

    /** 間引いた分を送る時刻(無ければ null)。 */
    fun flushAt(): Long? = if (pending != 0) (sentAt ?: 0L) + INTERVAL_MS else null

    fun flush(now: Long): Int? = if (pending == 0 || sentAt.let { it != null && now - it < INTERVAL_MS }) null else take(now)

    /** 指を離した: 残りの段を返す(無ければ null。何度呼んでもよい)。 */
    fun end(id: String, now: Long): Int? {
        if (id != active) return null
        active = null
        return if (pending == 0) null else take(now)
    }

    /** 断られた: 残りを捨てる。[last] を返す(その鍵に理由を出す)。 */
    fun refuse(): String? {
        refused = true
        pending = 0
        return last
    }

    /** セッションが変わった。 */
    fun clear() {
        active = null
        last = null
        pending = 0
    }

    private fun take(now: Long): Int {
        val n = pending.coerceIn(-MAX, MAX)
        pending = 0
        sentAt = now
        return n
    }

    companion object {
        const val INTERVAL_MS = 50L
        /** PC が 1 つの DialTurn で受ける段の上限と同じ。 */
        const val MAX = 6
    }
}

/** 重ねる文(画面設計書 §4.2 の表。違うのは disabled だけ: 非常停止と見分けられるように分けた。launch_failed と知らない理由は表に無いので仮決めの文)。 */
fun overlayText(o: Overlay): UiText = when {
    o.ok -> UiText(R.string.result_ok)
    else -> when (o.reason) {
        "not_approved" -> UiText(R.string.result_not_approved)
        "not_found" -> UiText(R.string.result_not_found)
        "busy" -> UiText(R.string.result_busy)
        "timeout" -> UiText(R.string.result_timeout)
        "exit_code" -> UiText(R.string.result_exit_code, o.detail ?: "?")
        "blocked_app" -> UiText(R.string.key_blocked_app)
        "panic" -> UiText(R.string.result_stopped)
        "disabled" -> UiText(R.string.result_disabled) // PC の「安全」でその種類の動作がオフ
        "unknown_button" -> UiText(R.string.result_unknown_button)
        "launch_failed" -> UiText(R.string.result_launch_failed)
        "obs_offline" -> UiText(R.string.result_obs_offline)
        LONG_PRESS -> UiText(R.string.result_long_press)
        PressTracker.NO_RESPONSE -> UiText(R.string.result_no_response)
        else -> UiText(R.string.result_failed)
    }
}

/** 長く押した時だけ動くボタンを短く押した(失敗ではなく、押し方の案内)。 */
private const val LONG_PRESS = "long_press"

/** 重ねの灯: 成功は OK、応答なしと押し方の案内は待機(消えた灯)、断りと失敗は問題。 */
fun overlayTone(o: Overlay): Tone = when {
    o.ok -> Tone.OK
    o.reason == PressTracker.NO_RESPONSE || o.reason == LONG_PRESS -> Tone.IDLE
    else -> Tone.PROBLEM
}
