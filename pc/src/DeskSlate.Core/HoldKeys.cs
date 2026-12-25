// 押している間だけの動作のボタン(ButtonHold 0x57。docs/protocol.md): キーを押したままにする(押して話す)と、マイクを切る(2026-12-24)。押す・延ばす・離す・1 秒の見張りと、すぐ離す場面の見直し。
// 押したままにできるのは同時に 1 つ。キーの間は打ち込みの枠(TypingSlot)を持ち続け、キー・文字・マルチ・読み取りの打ち込みを busy にする(マイクの間は、どれも打てる)。
// マイクは、押す前に切れていなかった時だけ、離した時に戻す。どの場面で離しても必ず戻す(切れたままの事故より、気付きやすい)。
// 離し忘れを起こさないことを先にする: 離したら同じ pressId の送り直しでは押し直さない(押し直すのは新しい pressId だけ)。
namespace DeskSlate.Core;

public sealed class HoldKeys
{
    /// <summary>押したまま ButtonHold が来なければ離すまでの時間(パッドの左右と同じ)。</summary>
    public static readonly TimeSpan Timeout = PadTranslator.HoldTimeout;

    private readonly IKeySender _keys;
    private readonly Func<Settings> _settings;
    private readonly Func<string?> _foreground;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly TypingSlot _slot;
    private readonly IMicrophone? _mic;
    private readonly Lock _lock = new();
    private Held? _held;
    private long? _seen; // 最後に「最初の down」として扱った pressId

    /// <param name="keys">DeskHub.Keys(押したままを覚え、非常停止で離す口)。</param>
    /// <param name="slot">PanelRunner.Slot(打ち込みの枠)。</param>
    /// <param name="mic">押している間だけ切るマイク(PanelExtras.Mic と同じ物)。無ければ launch_failed。</param>
    public HoldKeys(IKeySender keys, Func<Settings> settings, Func<string?> foreground, IClock clock, Action<string> log, TypingSlot slot, IMicrophone? mic = null)
    {
        _mic = mic;
        _keys = keys;
        _settings = settings;
        _foreground = foreground;
        _clock = clock;
        _log = log;
        _slot = slot;
    }

    /// <summary>押したままのボタンの ID(無ければ null)。</summary>
    public string? HeldButton
    {
        get
        {
            lock (_lock)
            {
                return _held?.ButtonId;
            }
        }
    }

    /// <summary>認証の済んだ ButtonHold を扱う(門番はここで見る)。返すのは最初の down=true の結果だけ(送り直しと離すは null)。</summary>
    public ButtonResultMsg? Handle(ButtonHoldMsg m)
    {
        lock (_lock)
        {
            if (_held is { } h && h.PressId == m.PressId)
            {
                if (!m.Down)
                {
                    ReleaseLocked();
                }
                else if (!StillAllowed(h, _foreground()))
                {
                    ReleaseLocked();
                }
                else
                {
                    h.LastUs = _clock.NowUs;
                }

                return null;
            }

            if (!m.Down || m.PressId == _seen)
            {
                return null;
            }

            _seen = m.PressId;
            var r = Press(m);
            _log($"button hold {(r.Ok ? "ok" : r.Reason)}");
            return r;
        }
    }

    /// <summary>定期的に呼ぶ。押したまま Timeout の間 ButtonHold が来なければ離す。</summary>
    public void Tick()
    {
        lock (_lock)
        {
            if (_held is { } h && _clock.NowUs - h.LastUs >= (long)Timeout.TotalMicroseconds)
            {
                ReleaseLocked();
                _log("button hold released (timeout)");
            }
        }
    }

    /// <summary>設定が変わった: 門番(パネル・非常停止・キーの動作・入力を送らないアプリ)に通らないか、押したボタンが書き換わったら離す。</summary>
    public void Recheck() => Recheck(_foreground());

    /// <summary>前面のアプリが変わった(知らせに付いてきた exe で見る。キーは入力を送らないアプリの前で離し、マイクは切ったまま)。</summary>
    public void Recheck(string? foreground)
    {
        lock (_lock)
        {
            if (_held is { } h && !StillAllowed(h, foreground))
            {
                ReleaseLocked();
            }
        }
    }

    /// <summary>押したままの物をすぐ離す。</summary>
    public void Release()
    {
        lock (_lock)
        {
            ReleaseLocked();
        }
    }

    /// <summary>端末が切れた: 離して、pressId の覚えも消す(次の接続は番号を 1 から数え直すことがある)。</summary>
    public void Reset()
    {
        lock (_lock)
        {
            ReleaseLocked();
            _seen = null;
        }
    }

    private ButtonResultMsg Press(ButtonHoldMsg m)
    {
        var s = _settings();
        if (s.Panel.Find(m.ButtonId)?.Button.Action is not { WhileHeld: true } action)
        {
            return new(m.PressId, false, Reasons.UnknownButton);
        }

        var verdict = InputGate.Decide(action.Op, new GateState(true, s, _foreground()));
        if (verdict != GateVerdict.Allow)
        {
            return new(m.PressId, false, InputGate.ToReason(verdict));
        }

        if (PanelRules.CheckAction(action) is not null)
        {
            return new(m.PressId, false, action is KeysAction ? Reasons.UnknownKey : Reasons.NotFound);
        }

        if (_held is not null)
        {
            return new(m.PressId, false, Reasons.Busy);
        }

        var reason = action is KeysAction k ? HoldKey(m, k) : HoldMic(m, action);
        return new(m.PressId, reason is null, reason);
    }

    private string? HoldKey(ButtonHoldMsg m, KeysAction k)
    {
        if (!_slot.TryEnter())
        {
            return Reasons.Busy;
        }

        var (down, up) = KeyPlanner.Hold(k);
        _held = new Held(m.ButtonId, m.PressId, k, () =>
        {
            try
            {
                _keys.Send(up); // 非常停止の間は HeldInputs が落とすが、非常停止を入れた時に ReleaseAll が先に離している
            }
            finally
            {
                _slot.Exit();
            }
        }) { LastUs = _clock.NowUs };
        _keys.Send(down);
        return null;
    }

    private string? HoldMic(ButtonHoldMsg m, ButtonAction action)
    {
        if (_mic is null)
        {
            return Reasons.LaunchFailed;
        }

        if (_mic.Muted is null)
        {
            return Reasons.NotFound;
        }

        if (_mic.Cut() is not { } back)
        {
            return Reasons.LaunchFailed;
        }

        _held = new Held(m.ButtonId, m.PressId, action, back) { LastUs = _clock.NowUs };
        return null;
    }

    private bool StillAllowed(Held h, string? foreground) =>
        _settings() is var s
        && InputGate.Decide(h.Action.Op, new GateState(true, s, foreground)) == GateVerdict.Allow
        && Same(s.Panel.Find(h.ButtonId)?.Button.Action, h.Action);

    private static bool Same(ButtonAction? now, ButtonAction held) => (now, held) switch
    {
        (KeysAction { Hold: true, Steps: [var a] }, KeysAction { Steps: [var b] }) => a.Key == b.Key && a.Mods.SequenceEqual(b.Mods), // 一覧の中身は record の == では比べない
        (AudioAction a, AudioAction b) => a == b,
        _ => false,
    };

    private void ReleaseLocked()
    {
        if (_held is not { } h)
        {
            return;
        }

        _held = null;
        h.LetGo();
    }

    private sealed record Held(string ButtonId, long PressId, ButtonAction Action, Action LetGo)
    {
        public long LastUs { get; set; }
    }
}
