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

        var id = press.PressId;
        var label = found.Button.Label;
        // スリープから戻った直後は、眠っている間に届いた押下(押し直し)を捨てる。また眠らないように(依頼者の判断 2026-11-26)。非常停止だけは待たせない
        if (action is not AppAction { Command: "panic" } && _clock.UtcNow.UtcTicks < Interlocked.Read(ref _quietUntilTicks))
        {
            return Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.Busy)));
        }

        if (found.Button.NeedsLongPress && !longPress)
        {
            return Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.LongPress)));
        }

        return action switch
        {
            // 手で直した設定の歯止め: トグルの側(On)と押したままは、普段の動作の物しか覚えない
            ToggleAction or KeysAction { Hold: true } when longPress && !found.Button.NeedsLongPress => Task.FromResult(Done(KindName(action.Op), new ButtonResultMsg(id, false, Reasons.NotFound))),
            ToggleAction t => ToggleAsync(id, label, t, IsOn(found.Button, Extras.LiveState), ct),
            MultiAction m => Exclusive(id, "multi", () => MultiAsync(id, label, m, ct)),
            TextAction x => Exclusive(id, "text", () => TextAsync(id, x, ct)),
            KeysAction { Hold: true } k => Exclusive(id, "keys", () => TapAsync(id, k, ct)),
            KeysAction k => Exclusive(id, "keys", () => KeysAsync(id, k, ct)),
            var a => RunOneAsync(id, label, a, ct),
        };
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

    // 1 つの動作(ボタン・トグルの側・マルチのステップで共用)。トグルとマルチは来ない(PanelRules が入れ子を断る)
    private Task<ButtonResultMsg> RunOneAsync(long id, string label, ButtonAction action, CancellationToken ct) => action switch
    {
        OpenAction o => OpenAsync(id, o),
        KeysAction k => KeysAsync(id, k, ct),
        MediaAction m => Task.FromResult(Done("media", Media(id, m))),
        ScriptAction s => ScriptAsync(id, label, s),
        TextAction x => TextAsync(id, x, ct),
        PageAction p => PageAsync(id, p),
        AudioAction a => Task.FromResult(Done("audio", Audio(id, a))),
        AppAction a => AppAsync(id, a),
        PowerAction p => Task.FromResult(Done("power", Power(id, p))),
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
    private async Task<ButtonResultMsg> ToggleAsync(long id, string label, ToggleAction t, bool on, CancellationToken ct)
    {
        if (PanelRules.CheckToggle(t) is not null)
        {
            return Done("toggle", new(id, false, Reasons.NotFound)); // 手で直した設定などの歯止め
        }

        var side = on ? t.B : t.A;
        var verdict = Decide(side.Op, _settings());
        if (verdict != GateVerdict.Allow)
        {
            return Done("toggle", new(id, false, InputGate.ToReason(verdict)));
        }

        var r = side switch
        {
            TextAction x => await Exclusive(id, "text", () => TextAsync(id, x, ct)).ConfigureAwait(false),
            KeysAction k => await Exclusive(id, "keys", () => KeysAsync(id, k, ct)).ConfigureAwait(false),
            _ => await RunOneAsync(id, label, side, ct).ConfigureAwait(false),
        };
        return Done("toggle", r);
    }

    /// <summary>
    /// マルチアクション: ステップを順に 1 回ずつ。各ステップの前にその種類で門番を見直し、断られたら押したままを離してそこで止める。
    /// ステップが失敗しても止める。待ちは最後のステップの後には入れない。くり返しの経路は無い(INV-17 をこの形の分だけ緩めた)。
    /// </summary>
    private async Task<ButtonResultMsg> MultiAsync(long id, string label, MultiAction m, CancellationToken ct)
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

            var r = await RunOneAsync(id, label, step.Action, ct).ConfigureAwait(false);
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

    /// <summary>音量とマイク: master と exe はミキサーを読み直して今の値から変える(上げ下げは 0〜100 に丸める)。mic は消音の切り替えだけ。無い対象は not_found。</summary>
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
        int volume;
        bool isMuted;
        if (a.Target == MixerService.MasterKey)
        {
            if (!mixer.HasDevice)
            {
                return new(id, false, Reasons.NotFound);
            }

            (volume, isMuted) = (mixer.Current.Master.Volume, mixer.Current.Master.Muted);
        }
        else if (mixer.AllRows.FirstOrDefault(r => r.Key == a.Target) is { } row)
        {
            (volume, isMuted) = (row.Volume, row.Muted);
        }
        else
        {
            return new(id, false, Reasons.NotFound);
        }

        mixer.Apply(a.Command switch
        {
            "toggleMute" => new MixerSetMsg(a.Target, Muted: !isMuted),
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
