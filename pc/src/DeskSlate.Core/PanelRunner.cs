// パネルのボタンの動作を実行する(仕様書 FR-6〜FR-10・D-9・§10・AC-10・AC-11・AC-41・AC-47)。OS は PanelPorts の口と IKeySender だけで呼ぶ。
// DeskHub が InputGate を通した押下だけを渡す。キーはステップごとに、トグルの側とマルチのステップはその種類で門番を見直す。スクリプトは同時に 1 本、時間切れで打ち切る。
// ログは「種類と結果」だけ(FR-31)。場所・キーの名前・出力はログに書かず、出力は実行の記録(メモリの中)にだけ残す(INV-11)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>実行の記録の 1 行(画面設計書 §3.8。メモリの中だけ。直近 20 件)。Result は ok か §9.3 の reason。</summary>
public sealed record ExecRecord(DateTimeOffset At, string Label, string Result, string? Detail, string OutputHead);

public sealed class PanelRunner : IActionRunner
{
    private const int MaxRecent = 20;
    private static readonly TimeSpan StepGap = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(5);

    private readonly Func<Settings> _settings;
    private readonly IShellOpener _opener;
    private readonly IKeySender _keys;
    private readonly IScriptHost _scripts;
    private readonly Func<string?> _foreground;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Lock _lock = new();
    private readonly List<ExecRecord> _recent = [];
    private IScriptProcess? _running;
    private int _busy;

    /// <param name="settings">今の設定(パネル・allowKeyActions・blockedApps・scriptTimeoutSec)を毎回読む。</param>
    /// <param name="keys">DeskHub.Keys(押したままを覚える口)を渡す。</param>
    /// <param name="foreground">前面のアプリの exe 名(小文字、取れなければ null)。キーのステップごとに読む。</param>
    /// <param name="delay">ステップの間の 30 ms とスクリプトの時間切れの待ち。テストは偽を渡す。既定は Task.Delay。</param>
    public PanelRunner(Func<Settings> settings, IShellOpener opener, IKeySender keys, IScriptHost scripts, Func<string?> foreground,
        IClock clock, Action<string> log, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _settings = settings;
        _opener = opener;
        _keys = keys;
        _scripts = scripts;
        _foreground = foreground;
        _clock = clock;
        _log = log;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>電源・マイク・ミキサー・ページ・タブ・非常停止の口(作った後に入れる。PanelExtras.cs)。</summary>
    public PanelExtras Extras { get; set; } = new();

    /// <summary>実行の記録(新しい順、最大 20 件)。スクリプトの実行だけを残す。</summary>
    public IReadOnlyList<ExecRecord> Recent
    {
        get
        {
            lock (_lock)
            {
                return [.. _recent];
            }
        }
    }

    /// <summary>実行の記録が変わった(UI 以外のスレッドからも来る)。</summary>
    public event Action? RecentChanged;

    public Operation? KindOf(string buttonId, bool longPress = false) => _settings().Panel.Find(buttonId)?.Button.ActionFor(longPress)?.Op;

    public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct)
    {
        var longPress = press.Long == true;
        if (_settings().Panel.Find(press.ButtonId) is not { } found || found.Button.ActionFor(longPress) is not { } action)
        {
            return Task.FromResult(new ButtonResultMsg(press.PressId, false, Reasons.UnknownButton));
        }

        var (id, b) = (press.PressId, found.Button);
        // スリープから戻った直後は、眠っている間に届いた押下(押し直し)を捨てる。また眠らないように(依頼者の判断 2026-11-26)。非常停止だけは待たせない
        if (action is not AppAction { Command: "panic" } && JustWoke)
        {
            return Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.Busy)));
        }

        if (b.NeedsLongPress && !longPress)
        {
            return Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.LongPress)));
        }

        return action switch
        {
            // 手で直した設定の歯止め: トグルの側(On)と押したままは、普段の動作の物しか覚えない
            ToggleAction or { WhileHeld: true } when longPress && !b.NeedsLongPress => Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.NotFound))),
            ToggleAction t => ToggleAsync(id, b, t, IsOn(b, Extras.LiveState), ct),
            MultiAction { Random: true } m => AnyAsync(id, b, m, ct),
            MultiAction m => Exclusive(id, "multi", () => MultiAsync(id, b, m, ct)),
            TextAction x => Exclusive(id, "text", () => TextAsync(id, x, ct)),
            KeysAction { Hold: true } k => Exclusive(id, "keys", () => TapAsync(id, k, ct)),
            KeysAction k => Exclusive(id, "keys", () => KeysAsync(id, k, ct)),
            KeyDialAction d => Exclusive(id, "keys", () => DialPressAsync(id, d, ct)),
            AudioAction { WhileHeld: true } a => MicTapAsync(id, a, ct),
            TimerAction t => TimerAsync(id, b.Id, t, longPress),
            var a => RunOneAsync(id, b, a, ct),
        };
    }

    private bool JustWoke => _clock.UtcNow.UtcTicks < Interlocked.Read(ref _quietUntilTicks);

    // キーのつまみを軽く押した: 決めた 1 打鍵。決めていなければ何も送らない(古い端末では、押すだけのボタンになる)
    private Task<ButtonResultMsg> DialPressAsync(long id, KeyDialAction d, CancellationToken ct) =>
        PanelRules.CheckKeyDial(d) is not null ? Task.FromResult(Done("keys", new(id, false, Reasons.UnknownKey)))
        : d.Press is { } step ? KeysAsync(id, new KeysAction { Steps = [step] }, ct)
        : Task.FromResult(Done("keys", new(id, true)));

    /// <summary>1 つの DialTurn で送る打鍵の上限と、1 秒に送る打鍵の上限(超えた分は捨てる。ためない)。</summary>
    public const int MaxTurn = 6, TurnsPerSec = 30;

    private double _turnsLeft = MaxTurn;
    private long _turnedAtUs;

    /// <summary>
    /// キーのつまみ: 段の数だけ、その場で 1 打鍵ずつ送る(1 打鍵ごとに門番を見直す)。待ち・予約・くり返しは持たない(INV-17 を、指が動いて届いた分だけ緩めた形)。
    /// うまくいった時はログに書かない(1 秒に 20 回ほど来る)。
    /// </summary>
    public string? Turn(string buttonId, int steps)
    {
        if (_settings().Panel.Find(buttonId)?.Button.Action is not KeyDialAction d)
        {
            return Reasons.UnknownButton;
        }

        if (PanelRules.CheckKeyDial(d) is not null)
        {
            return Refused(Reasons.UnknownKey);
        }

        if (JustWoke || !Slot.TryEnter())
        {
            return Refused(Reasons.Busy);
        }

        try
        {
            var key = KeyPlanner.Plan(new KeysAction { Steps = [steps > 0 ? d.Up : d.Down] })[0];
            for (var left = TakeTurns(Math.Abs(Math.Clamp(steps, -MaxTurn, MaxTurn))); left > 0; left--)
            {
                var verdict = Decide(Operation.ButtonKeys, _settings());
                if (verdict != GateVerdict.Allow)
                {
                    return Refused(InputGate.ToReason(verdict)!);
                }

                _keys.Send(key);
            }

            return null;
        }
        finally
        {
            Slot.Exit();
        }

        string Refused(string reason) => Done("keys", new(0, false, reason)).Reason!;
    }

    private int TakeTurns(int want)
    {
        lock (_lock)
        {
            var now = _clock.NowUs;
            _turnsLeft = Math.Min(MaxTurn, _turnsLeft + (now - _turnedAtUs) * TurnsPerSec / 1e6);
            _turnedAtUs = now;
            var take = Math.Min(want, (int)_turnsLeft);
            _turnsLeft -= take;
            return take;
        }
    }

    /// <summary>押している間だけ押すキーを、押して離す 1 回の打鍵にするまでの間(古い端末の ButtonPress と PC の画面の「試す」)。</summary>
    public static readonly TimeSpan TapHold = TimeSpan.FromMilliseconds(120);

    /// <summary>押している間だけ押すキーへの ButtonPress: 押して TapHold の後に離す。離すのは待ちが取り消されても必ず。</summary>
    private async Task<ButtonResultMsg> TapAsync(long id, KeysAction k, CancellationToken ct)
    {
        if (PanelRules.CheckKeys(k) is not null)
        {
            return Done("keys", new(id, false, Reasons.UnknownKey));
        }

        var verdict = Decide(Operation.ButtonKeys, _settings());
        if (verdict != GateVerdict.Allow)
        {
            return Done("keys", new(id, false, InputGate.ToReason(verdict)));
        }

        var (down, up) = KeyPlanner.Hold(k);
        _keys.Send(down);
        try
        {
            await _delay(TapHold, ct).ConfigureAwait(false);
        }
        finally
        {
            _keys.Send(up);
        }

        return Done("keys", new(id, true));
    }

    /// <summary>押している間だけマイクを切るボタンへの ButtonPress: 切って TapHold の後に、押す前の状態へ戻す(初めから切ってある物には触らない)。</summary>
    private async Task<ButtonResultMsg> MicTapAsync(long id, AudioAction a, CancellationToken ct)
    {
        if (Extras.Mic is not { } mic)
        {
            return Done("audio", new(id, false, Reasons.LaunchFailed));
        }

        if (PanelRules.CheckAudio(a) is not null || mic.Muted is null)
        {
            return Done("audio", new(id, false, Reasons.NotFound));
        }

        if (mic.Cut() is not { } back)
        {
            return Done("audio", new(id, false, Reasons.LaunchFailed));
        }

        try
        {
            await _delay(TapHold, ct).ConfigureAwait(false);
        }
        finally
        {
            back();
        }

        return Done("audio", new(id, true));
    }

    // 1 つの動作(ボタン・トグルの側・マルチのステップで共用)。トグル・マルチ・タイマーは来ない(PanelRules が入れ子を断る)
    private Task<ButtonResultMsg> RunOneAsync(long id, PanelButtonDef b, ButtonAction action, CancellationToken ct) => action switch
    {
        OpenAction o => OpenAsync(id, o),
        KeysAction k => KeysAsync(id, k, ct),
        MediaAction m => Task.FromResult(Done("media", Media(id, m))),
        ScriptAction s => ScriptAsync(id, b.Label, s),
        TextAction x => TextAsync(id, x, ct),
        PageAction p => PageAsync(id, p),
        AudioAction a => Task.FromResult(Done("audio", Audio(id, a))),
        AppAction a => AppAsync(id, a),
        PowerAction p => Task.FromResult(Done("power", Power(id, p))),
        SoundAction s => SoundAsync(id, b.Id, s, ct),
        CloseAction c => CloseAsync(id, c),
        ObsAction o => ObsAsync(id, o),
        _ => Task.FromResult(Done("unknown", new ButtonResultMsg(id, false, Reasons.NotFound))), // 読めない動作(UnknownAction)
    };

    /// <summary>
    /// PC 側の画面の「試す」(FR-5)。端末の押下と同じ判定(非常停止・動作の種類のオフ・入力を送らないアプリ)を通す。
    /// 違うのは、機能「パネル」をオフにしていても試せることと、長く押した時だけ動くボタンも押すだけで試せること。pressId は 0。longPress は長く押した時の動作を試す。
    /// </summary>
    public async Task<ButtonResultMsg> TryAsync(string buttonId, CancellationToken ct, bool longPress = false)
    {
        // async の中で立てる(戻ると呼び手の側では元に戻る)。この中から続く await の間だけ「試す」になる
        _trying.Value = true;
        return await TryCoreAsync(buttonId, longPress, ct).ConfigureAwait(false);
    }

    private Task<ButtonResultMsg> TryCoreAsync(string buttonId, bool longPress, CancellationToken ct)
    {
        var s = _settings();
        var button = s.Panel.Find(buttonId)?.Button;
        longPress |= button is { NeedsLongPress: true };
        if (button?.ActionFor(longPress) is not { } action)
        {
            return Task.FromResult(new ButtonResultMsg(0, false, Reasons.UnknownButton));
        }

        var op = action.Op;
        var verdict = Decide(op, s);
        return verdict == GateVerdict.Allow
            ? RunAsync(new ButtonPressMsg(buttonId, 0, longPress ? true : null), ct)
            : Task.FromResult(Done(KindName(op), new ButtonResultMsg(0, false, InputGate.ToReason(verdict))));
    }

    private static readonly AsyncLocal<bool> _trying = new();

    public void ClearRecent()
    {
        lock (_lock)
        {
            _recent.Clear();
        }

        OnRecentChanged();
    }

    /// <summary>実行中のスクリプトを終わらせる(PC 側の終了の時。§10)。</summary>
    public void KillRunning()
    {
        lock (_lock)
        {
            _running?.Kill();
        }
    }

    // 応答しない共有フォルダでは、あるかを見るだけで数十秒かかる。呼んだ側(PC の画面の「試す」・マルチの続き)のスレッドを止めない
    private async Task<ButtonResultMsg> OpenAsync(long id, OpenAction o) => Done("open", await Task.Run(() => Open(id, o)).ConfigureAwait(false));

    private ButtonResultMsg Open(long id, OpenAction o)
    {
        // 登録の判定に通らない物(手で直した設定など)は実行しない。念のための歯止めなので理由は not_found にまとめる
        if (PanelRules.CheckOpen(o) is not null || (o.Kind != "url" && !_opener.Exists(o.Kind, o.Target)))
        {
            return new(id, false, Reasons.NotFound);
        }

        // 同じ exe の窓があれば起動せずに前へ出す(キーは送らない。2026-11-29)。口が無い・窓が無ければ今までどおり起動する
        if (o is { Kind: "app", FocusIfRunning: true } && Extras.Focus is { } focus && focus.Focus(Path.GetFileName(o.Target).ToLowerInvariant()))
        {
            return new(id, true);
        }

        return _opener.Open(o) ? new(id, true) : new(id, false, Reasons.LaunchFailed);
    }

    private async Task<ButtonResultMsg> CloseAsync(long id, CloseAction c)
    {
        var reason = PanelRules.CheckAction(c) is not null ? Reasons.NotFound
            : Extras.Focus is not { } windows ? Reasons.LaunchFailed
            : await Task.Run(() => windows.Close(c.Exe)).ConfigureAwait(false) switch
            {
                null => Reasons.NotFound,
                false => Reasons.LaunchFailed,
                true => null,
            };
        return Done("close", new(id, reason is null, reason));
    }

    // 1 回だけ頼む。つながっていなければすぐ断る(後でつながっても、やり直さない)。同じ操作の返事を待つ間の 2 回目は ObsClient が busy
    private async Task<ButtonResultMsg> ObsAsync(long id, ObsAction o)
    {
        var reason = PanelRules.CheckObs(o) is not null ? Reasons.NotFound
            : Extras.Obs is { } obs ? await obs.PressAsync(o).ConfigureAwait(false)
            : Reasons.ObsOffline;
        return Done("obs", new(id, reason is null, reason));
    }

    // ファイルを開いて鳴り始めるまで待つ。呼んだ側(PC の画面の「試す」・マルチの続き)のスレッドを止めない
    private async Task<ButtonResultMsg> SoundAsync(long id, string buttonId, SoundAction s, CancellationToken ct)
    {
        // 押してから鳴らすまでの間に、端末が切れた(止めるボタンが手元に無い)か、非常停止かパネルのオフが入ったら鳴らさない
        string? Refused() => ct.IsCancellationRequested ? Reasons.Timeout : InputGate.ToReason(Decide(Operation.ButtonSound, _settings()));
        var reason = Extras.Sounds is { } sounds ? await Task.Run(() => sounds.Press(buttonId, s, Refused)).ConfigureAwait(false) : Reasons.LaunchFailed;
        return Done("sound", new(id, reason is null, reason));
    }

    /// <summary>
    /// タイマー・ストップウォッチ・カウンター: 押すと始める・止める(カウンターは足す)、長く押すと初めに戻す(reset)。
    /// 時間になって鳴っている音は、どちらの押し方でも止める。
    /// </summary>
    private async Task<ButtonResultMsg> TimerAsync(long id, string buttonId, TimerAction t, bool reset)
    {
        if (PanelRules.CheckTimer(t) is not null)
        {
            return Done("timer", new(id, false, Reasons.NotFound));
        }

        if (t.Kind == "counter" && Extras.Count is { } count)
        {
            await count(buttonId, reset ? null : t.Step).ConfigureAwait(false);
        }
        else if (t.Kind != "counter" && Extras.Timers is { } timers)
        {
            timers.Press(buttonId, t, reset);
            Extras.Sounds?.Stop(buttonId); // タイマーより後(先に止めると、ちょうど開いている途中の終わりの音が後から鳴る。DeskHub.TimerDoneAsync)
        }
        else
        {
            return Done("timer", new(id, false, Reasons.LaunchFailed));
        }

        return Done("timer", new(id, true));
    }

    /// <summary>
    /// トグルの今の側(真 = 次は B を実行する)。状態を持つ Live の付いたトグルは実際の状態で決め(状態が真なら On = 真と同じ側)、分からなければ On で決める。
    /// DeskHub の反転の保存と PC の画面の「試す」の後始末も、これで実行した側を知る。
    /// </summary>
    public static bool IsOn(PanelButtonDef button, Func<string, bool?>? liveState) =>
        button.Action is ToggleAction t
        && (LiveSources.HasState(button.Live) && liveState?.Invoke(button.Live!) is { } state ? state : t.On);

    private async Task<ButtonResultMsg> KeysAsync(long id, KeysAction k, CancellationToken ct)
    {
        if (PanelRules.CheckKeys(k) is not null)
        {
            return Done("keys", new(id, false, Reasons.UnknownKey));
        }

        var plan = KeyPlanner.Plan(k); // ステップは 4 つまで(INV-17)。くり返しの経路は無い
        for (var i = 0; i < plan.Count; i++)
        {
            if (i > 0)
            {
                await _delay(StepGap, ct).ConfigureAwait(false);
            }

            // 前面のアプリ・非常停止・動作の種類のオフを、ステップごとに見直す(§10)
            var verdict = Decide(Operation.ButtonKeys, _settings());
            if (verdict != GateVerdict.Allow)
            {
                (_keys as HeldInputs)?.ReleaseAll();
                return Done("keys", new(id, false, InputGate.ToReason(verdict)));
            }

            _keys.Send(plan[i]);
        }

        return Done("keys", new(id, true));
    }

    private ButtonResultMsg Media(long id, MediaAction m)
    {
        if (PanelRules.CheckMedia(m) is not null)
        {
            return new(id, false, Reasons.UnknownKey);
        }

        var verdict = Decide(Operation.ButtonMedia, _settings());
        if (verdict != GateVerdict.Allow)
        {
            return new(id, false, InputGate.ToReason(verdict));
        }

        _keys.Send(KeyPlanner.Media(m));
        return new(id, true);
    }

    /// <summary>トグル: 今の側(on が偽なら A、真なら B。IsOn)をその種類の門番に通してから実行する。On の反転と保存は DeskHub(成功したときだけ)。</summary>
    private async Task<ButtonResultMsg> ToggleAsync(long id, PanelButtonDef b, ToggleAction t, bool on, CancellationToken ct) =>
        Done("toggle", PanelRules.CheckToggle(t) is not null
            ? new(id, false, Reasons.NotFound) // 手で直した設定などの歯止め
            : await RunSideAsync(id, b, on ? t.B : t.A, ct).ConfigureAwait(false));

    /// <summary>
    /// どれか 1 つを実行する(MultiAction.Random、2026-12-24): 前に選んだ物のほかから 1 つ選び、その種類の門番に通してから実行する。待ちは使わない。
    /// 前に選んだ音がまだ鳴っていれば、音のボタンと同じに扱う(もう一度押すと止まる音なら、止めるだけ)。
    /// </summary>
    private async Task<ButtonResultMsg> AnyAsync(long id, PanelButtonDef b, MultiAction m, CancellationToken ct) =>
        Done("multi", PanelRules.CheckMulti(m) is not null ? new(id, false, Reasons.NotFound)
            : Extras.Sounds is { } sounds && await Task.Run(() => sounds.Again(b.Id, m)).ConfigureAwait(false) ? new(id, true)
            : await RunSideAsync(id, b, m.Steps[Choose(b.Id, m.Steps.Count)].Action, ct).ConfigureAwait(false));

    /// <summary>0 以上 n 未満の数を 1 つ選ぶ。テストは決まった数を返す。</summary>
    internal Func<int, int> Pick { get; init; } = Random.Shared.Next;

    private readonly Dictionary<string, int> _picked = new(StringComparer.Ordinal); // どれか 1 つを実行するボタンが、前に選んだ番号

    private int Choose(string buttonId, int count)
    {
        lock (_lock)
        {
            var last = count > 1 && _picked.TryGetValue(buttonId, out var p) && p < count ? p : count;
            var i = Pick(last < count ? count - 1 : count);
            return _picked[buttonId] = i < last ? i : i + 1;
        }
    }

    // トグルの側と、どれか 1 つで選んだ物。キーと文字だけが打ち込みの枠を取る(スクリプトや音の間、ほかの打ち込みを止めない)
    private Task<ButtonResultMsg> RunSideAsync(long id, PanelButtonDef b, ButtonAction side, CancellationToken ct)
    {
        var verdict = Decide(side.Op, _settings());
        return verdict != GateVerdict.Allow ? Task.FromResult(new ButtonResultMsg(id, false, InputGate.ToReason(verdict))) : side switch
        {
            TextAction x => Exclusive(id, "text", () => TextAsync(id, x, ct)),
            KeysAction k => Exclusive(id, "keys", () => KeysAsync(id, k, ct)),
            _ => RunOneAsync(id, b, side, ct),
        };
    }

    /// <summary>
    /// マルチアクション: ステップを順に 1 回ずつ。各ステップの前にその種類で門番を見直し、断られたら押したままを離してそこで止める。
    /// ステップが失敗しても止める。待ちは最後のステップの後には入れない。くり返しの経路は無い(INV-17 をこの形の分だけ緩めた)。
    /// </summary>
    private async Task<ButtonResultMsg> MultiAsync(long id, PanelButtonDef b, MultiAction m, CancellationToken ct)
    {
        if (PanelRules.CheckMulti(m) is not null)
        {
            return Done("multi", new(id, false, Reasons.NotFound));
        }

        for (var i = 0; i < m.Steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested(); // 端末が切れたら、待ち 0 の後のステップも走らせない
            var step = m.Steps[i];
            var verdict = Decide(step.Action.Op, _settings());
            if (verdict != GateVerdict.Allow)
            {
                (_keys as HeldInputs)?.ReleaseAll();
                return Done("multi", new(id, false, InputGate.ToReason(verdict)));
            }

            var r = await RunOneAsync(id, b, step.Action, ct).ConfigureAwait(false);
            if (!r.Ok)
            {
                return Done("multi", r);
            }

            if (step.Action is PowerAction { Command: "sleep" })
            {
                break; // 眠った後のステップは、戻った時に思わぬ時に走るので実行しない
            }

            if (step.DelayMs > 0 && i < m.Steps.Count - 1)
            {
                await _delay(TimeSpan.FromMilliseconds(step.DelayMs), ct).ConfigureAwait(false);
            }
        }

        return Done("multi", new(id, true));
    }

    /// <summary>
    /// 文字を打つ: 門番(非常停止・allowKeyActions・入力を送らないアプリ)を 1 文字ごとに見て、断られたらそこで止める。打つ間隔は scanKeyIntervalMs。
    /// ログに文字と文字数を出さない。
    /// </summary>
    private async Task<ButtonResultMsg> TextAsync(long id, TextAction x, CancellationToken ct)
    {
        if (PanelRules.CheckText(x) is not null)
        {
            return Done("text", new(id, false, Reasons.NotTypable));
        }

        var s = _settings();
        var verdict = Decide(Operation.ButtonText, s);
        if (verdict != GateVerdict.Allow)
        {
            return Done("text", new(id, false, InputGate.ToReason(verdict)));
        }

        var steps = TypePlanner.PlanText(x.Text);
        var interval = TimeSpan.FromMilliseconds(s.ScanKeyIntervalMs);
        for (var i = 0; i < steps.Count; i++)
        {
            if (i > 0 && interval > TimeSpan.Zero)
            {
                await _delay(interval, ct).ConfigureAwait(false);
            }

            // 1 文字ごとに門番を見直す(非常停止・パネルのオフ・allowKeyActions・入力を送らないアプリ。点検 2026-11-26)
            ct.ThrowIfCancellationRequested();
            var again = Decide(Operation.ButtonText, _settings());
            if (again != GateVerdict.Allow)
            {
                return Done("text", new(id, false, InputGate.ToReason(again)));
            }

            _keys.Send(steps[i]);
        }

        return Done("text", new(id, true));
    }

    /// <summary>ページへ移る: PC は何も実行せず、端末へ ShowPage(force) を送る。無いページは not_found。</summary>
    private async Task<ButtonResultMsg> PageAsync(long id, PageAction p)
    {
        if (PanelRules.CheckPage(p, _settings().Panel) is not null)
        {
            return Done("page", new(id, false, Reasons.NotFound));
        }

        if (Extras.ShowPage is not { } show)
        {
            return Done("page", new(id, false, Reasons.LaunchFailed));
        }

        await show(p.PageId).ConfigureAwait(false);
        return Done("page", new(id, true));
    }

    /// <summary>音量とマイク: master と exe はミキサーを読み直して今の値から変える(上げ下げは 0〜100 に丸める。set は決めた値)。mic は消音の切り替えだけ。output は出力先。balance は真ん中に戻す。無い対象は not_found。</summary>
    private ButtonResultMsg Audio(long id, AudioAction a)
    {
        if (PanelRules.CheckAudio(a) is not null)
        {
            return new(id, false, Reasons.NotFound);
        }

        if (a.Command == "preset")
        {
            if (Extras.Mixer is not { } presetMixer)
            {
                return new(id, false, Reasons.LaunchFailed);
            }

            var preset = _settings().MixerPresets.FirstOrDefault(p => p.Id == a.Preset);
            return preset is null ? new(id, false, Reasons.NotFound)
                : presetMixer.ApplyPreset(preset) is { } reason ? new(id, false, reason) : new(id, true);
        }

        if (a.Command == "output")
        {
            var why = Extras.Mixer is { } outputs ? outputs.SwitchOutput(a.Device!, a.Device2) : Reasons.LaunchFailed;
            return new(id, why is null, why);
        }

        if (a.Target == "mic")
        {
            if (Extras.Mic is not { } mic)
            {
                return new(id, false, Reasons.LaunchFailed);
            }

            return mic.Muted is not { } muted ? new(id, false, Reasons.NotFound)
                : mic.SetMuted(!muted) ? new(id, true) : new(id, false, Reasons.LaunchFailed);
        }

        if (Extras.Mixer is not { } mixer)
        {
            return new(id, false, Reasons.LaunchFailed);
        }

        mixer.Refresh();
        if (a.Command == "balance")
        {
            var why = mixer.Balance(a.Target, 50);
            return new(id, why is null, why);
        }

        if (mixer.LevelOf(a.Target) is not var (volume, isMuted))
        {
            return new(id, false, Reasons.NotFound);
        }

        mixer.Apply(a.Command switch
        {
            "toggleMute" or "dial" => new MixerSetMsg(a.Target, Muted: !isMuted),
            "set" => new MixerSetMsg(a.Target, Volume: a.Level),
            "up" => new MixerSetMsg(a.Target, Volume: Math.Clamp(volume + a.Step, 0, 100)),
            _ => new MixerSetMsg(a.Target, Volume: Math.Clamp(volume - a.Step, 0, 100)),
        });
        return new(id, true);
    }

    /// <summary>DeskSlate 自身: panic は非常停止を入れる(解く動作は無い。D-11)。openTab は端末へ ShowTab(非常停止の間は panic)。</summary>
    private async Task<ButtonResultMsg> AppAsync(long id, AppAction a)
    {
        if (PanelRules.CheckApp(a) is not null)
        {
            return Done("app", new(id, false, Reasons.NotFound));
        }

        if (a.Command == "openTab" && _settings().Panic)
        {
            return Done("app", new(id, false, Reasons.Panic));
        }

        Func<Task>? run = a.Command == "panic" ? Extras.Panic : Extras.ShowTab is { } tab ? () => tab(a.Tab!) : null;
        if (run is null)
        {
            return Done("app", new(id, false, Reasons.LaunchFailed));
        }

        await run().ConfigureAwait(false);
        return Done("app", new(id, true));
    }

    /// <summary>電源: lock と sleep だけ。allowPowerActions を実行の直前にも見直す。</summary>
    private ButtonResultMsg Power(long id, PowerAction p)
    {
        if (PanelRules.CheckPower(p) is not null)
        {
            return new(id, false, Reasons.NotFound);
        }

        var verdict = Decide(Operation.ButtonPower, _settings());
        if (verdict != GateVerdict.Allow)
        {
            return new(id, false, InputGate.ToReason(verdict));
        }

        if (Extras.Power is not { } power)
        {
            return new(id, false, Reasons.LaunchFailed);
        }

        if (p.Command == "lock")
        {
            return power.Lock() ? new(id, true) : new(id, false, Reasons.LaunchFailed);
        }

        var slept = power.Sleep(); // 戻るのは復帰の後
        Interlocked.Exchange(ref _quietUntilTicks, (_clock.UtcNow + SleepQuiet).UtcTicks);
        return slept ? new(id, true) : new(id, false, Reasons.LaunchFailed);
    }

    private static readonly TimeSpan SleepQuiet = TimeSpan.FromSeconds(5);
    private long _quietUntilTicks;

    /// <summary>打ち込みの枠: マルチ・文字・キー・読み取りの打ち込みは同時に 1 本(交互に入らない)。ScanService にも同じ物を渡す。</summary>
    public TypingSlot Slot { get; } = new();

    /// <summary>枠が埋まっていれば busy。枠は最初の await の前に同期で取る。</summary>
    private async Task<ButtonResultMsg> Exclusive(long id, string kind, Func<Task<ButtonResultMsg>> run)
    {
        if (!Slot.TryEnter())
        {
            return Done(kind, new(id, false, Reasons.Busy));
        }

        try
        {
            return await run().ConfigureAwait(false);
        }
        finally
        {
            Slot.Exit();
        }
    }

    private async Task<ButtonResultMsg> ScriptAsync(long id, string label, ScriptAction s)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return Done("script", new(id, false, Reasons.Busy));
        }

        ButtonResultMsg result;
        var output = "";
        try
        {
            // 登録の判定に通らない場所(手で直した設定など)は、承認されていない物として扱う
            var status = PanelRules.CheckScript(s) is null ? ScriptApproval.StatusOf(s) : ScriptStatus.Unapproved;
            // SHA-256 の計算の間に入れた非常停止と、種類のオフを、起動の直前にもう一度見る(点検 2026-11-26)
            var verdict = Decide(Operation.ButtonScript, _settings());
            if (status != ScriptStatus.Approved)
            {
                result = new(id, false, status == ScriptStatus.Missing ? Reasons.NotFound : Reasons.NotApproved);
            }
            else if (verdict != GateVerdict.Allow)
            {
                result = new(id, false, InputGate.ToReason(verdict));
            }
            else if (_scripts.Start(ScriptApproval.CommandOf(s)) is not { } proc)
            {
                result = new(id, false, Reasons.LaunchFailed);
            }
            else
            {
                (result, output) = await WaitAsync(id, proc).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }

        Record(label, result, output);
        return Done("script", result);
    }

    private async Task<(ButtonResultMsg, string)> WaitAsync(long id, IScriptProcess proc)
    {
        try
        {
            lock (_lock)
            {
                _running = proc;
            }

            using var stop = new CancellationTokenSource();
            var timeout = _delay(TimeSpan.FromSeconds(_settings().ScriptTimeoutSec), stop.Token);
            if (await Task.WhenAny(proc.Exited, timeout).ConfigureAwait(false) != proc.Exited)
            {
                proc.Kill(); // ジョブごと終わらせる(§9.5)
                // Exited を待ってから Dispose する(先に Dispose すると Exited が終わらないことがある)。5 秒で諦める
                await Task.WhenAny(proc.Exited, _delay(KillWait, CancellationToken.None)).ConfigureAwait(false);
                return (new(id, false, Reasons.Timeout), proc.OutputHead);
            }

            await stop.CancelAsync().ConfigureAwait(false);
            var code = await proc.Exited.ConfigureAwait(false);
            return (code == 0 ? new(id, true) :new(id, false, Reasons.ExitCode, code.ToString(CultureInfo.InvariantCulture)), proc.OutputHead);
        }
        finally
        {
            lock (_lock)
            {
                _running = null;
            }

            proc.Dispose();
        }
    }

    private void Record(string label, ButtonResultMsg r, string output)
    {
        lock (_lock)
        {
            _recent.Insert(0, new ExecRecord(_clock.UtcNow, label, r.Ok ? "ok" : r.Reason ?? "", r.Detail, output));
            if (_recent.Count > MaxRecent)
            {
                _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
            }
        }

        OnRecentChanged();
    }

    /// <summary>ログは種類と結果だけ(FR-31。例: button script ok exit=0)。</summary>
    private ButtonResultMsg Done(string kind, ButtonResultMsg r)
    {
        var exit = kind != "script" ? "" : r.Ok ? " exit=0" : r.Reason == Reasons.ExitCode ? " exit=" + r.Detail : "";
        _log($"button {kind} {(r.Ok ? "ok" : r.Reason)}{exit}");
        return r;
    }

    // 試すときだけ機能「パネル」のオフを見ない(FR-5)。端末からの押下は途中の見直しでもオフを見る(マルチ・トグル・文字・スクリプトの途中でオフにしたら止める。点検 2026-11-26)
    private GateVerdict Decide(Operation op, Settings s) =>
        InputGate.Decide(op, new GateState(true, _trying.Value ? s with { Features = s.Features with { Panel = true } } : s, _foreground()));

    internal static string KindName(Operation? op) => op switch
    {
        Operation.ButtonOpen => "open",
        Operation.ButtonKeys => "keys",
        Operation.ButtonMedia => "media",
        Operation.ButtonScript => "script",
        Operation.ButtonText => "text",
        Operation.ButtonToggle => "toggle",
        Operation.ButtonMulti => "multi",
        Operation.ButtonPage => "page",
        Operation.ButtonAudio => "audio",
        Operation.ButtonApp => "app",
        Operation.ButtonPower => "power",
        Operation.ButtonSound => "sound",
        Operation.ButtonTimer => "timer",
        Operation.ButtonClose => "close",
        Operation.ButtonObs => "obs",
        _ => "unknown",
    };

    private void OnRecentChanged() => RecentChanged?.Invoke();
}

/// <summary>打ち込みの枠(同時に 1 本)。取れなければ待たずに断る。</summary>
public sealed class TypingSlot
{
    private int _busy;

    public bool TryEnter() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    public void Exit() => Volatile.Write(ref _busy, 0);
}
