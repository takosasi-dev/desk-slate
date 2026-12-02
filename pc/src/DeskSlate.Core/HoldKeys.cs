// 押している間だけ押すキーのボタン(ButtonHold 0x57。docs/protocol.md)。押す・延ばす・離す・1 秒の見張りと、すぐ離す場面の見直し。
// 押したままにできるのは同時に 1 つ。押している間は打ち込みの枠(TypingSlot)を持ち続け、キー・文字・マルチ・読み取りの打ち込みを busy にする。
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
    private readonly Lock _lock = new();
    private Held? _held;
    private long? _seen; // 最後に「最初の down」として扱った pressId

    /// <param name="keys">DeskHub.Keys(押したままを覚え、非常停止で離す口)。</param>
    /// <param name="slot">PanelRunner.Slot(打ち込みの枠)。</param>
    public HoldKeys(IKeySender keys, Func<Settings> settings, Func<string?> foreground, IClock clock, Action<string> log, TypingSlot slot)
    {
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
                else if (!StillAllowed(h))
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

    /// <summary>設定か前面のアプリが変わった: 門番(パネル・非常停止・キーの動作・入力を送らないアプリ)に通らないか、押したボタンが書き換わったら離す。</summary>
    public void Recheck()
    {
        lock (_lock)
        {
            if (_held is { } h && !StillAllowed(h))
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
        if (s.Panel.Find(m.ButtonId)?.Button.Action is not KeysAction { Hold: true } k)
        {
            return new(m.PressId, false, Reasons.UnknownButton);
        }

        var verdict = InputGate.Decide(Operation.ButtonKeys, new GateState(true, s, _foreground()));
        if (verdict != GateVerdict.Allow)
        {
            return new(m.PressId, false, InputGate.ToReason(verdict));
        }

        if (PanelRules.CheckKeys(k) is not null)
        {
            return new(m.PressId, false, Reasons.UnknownKey);
        }

        if (_held is not null || !_slot.TryEnter())
        {
            return new(m.PressId, false, Reasons.Busy);
        }

        var (down, up) = KeyPlanner.Hold(k);
        _held = new Held(m.ButtonId, m.PressId, k.Steps[0], up) { LastUs = _clock.NowUs };
        _keys.Send(down);
        return new(m.PressId, true);
    }

    private bool StillAllowed(Held h) =>
        _settings() is var s
        && InputGate.Decide(Operation.ButtonKeys, new GateState(true, s, _foreground())) == GateVerdict.Allow
        && s.Panel.Find(h.ButtonId)?.Button.Action is KeysAction { Hold: true, Steps: [var step] }
        && step.Key == h.Step.Key && step.Mods.SequenceEqual(h.Step.Mods);

    private void ReleaseLocked()
    {
        if (_held is not { } h)
        {
            return;
        }

        _held = null;
        try
        {
            _keys.Send(h.Up); // 非常停止の間は HeldInputs が落とすが、非常停止を入れた時に ReleaseAll が先に離している
        }
        finally
        {
            _slot.Exit();
        }
    }

    private sealed record Held(string ButtonId, long PressId, KeyStep Step, IReadOnlyList<InputEvent> Up)
    {
        public long LastUs { get; set; }
    }
}
