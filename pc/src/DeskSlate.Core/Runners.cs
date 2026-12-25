// OS を呼ぶ層の差し替え口(仕様書 §9.10)のうち、Phase 1 の振り分け(DeskHub)が使う 3 つと、注入する入力の型。
// Phase 1 には本物の実行器が無い。NoRunners は「何も実行しない」実行器で、App と Probe の serve が使う。
// 仮決め: IActionRunner に「ボタンの ID → 動作の種類」の引き当て(KindOf)も持たせた。Phase 2 で ActionResolver に分ける。
namespace DeskSlate.Core;

public interface IActionRunner
{
    /// <summary>ボタンの ID から動作の種類(ButtonOpen・ButtonKeys・ButtonMedia・ButtonScript)を引く。設定に無い ID と、長く押した時の動作の無いボタンの longPress は null。</summary>
    Operation? KindOf(string buttonId, bool longPress = false);

    /// <summary>InputGate を通った押下だけが来る。</summary>
    Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct);

    /// <summary>キーのつまみを steps 段回す(+ が上)。その場で送り終え、待たない・後から送らない。断った理由か null。</summary>
    string? Turn(string buttonId, int steps);
}

public interface IAudioSessions
{
    /// <summary>InputGate を通った MixerSet だけが来る。</summary>
    void Apply(MixerSetMsg set);
}

/// <summary>Unicode は 1 文字(UTF-16 の 1 単位)を KEYEVENTF_UNICODE で、MouseMove は相対の移動、Scroll はホイールの量(Dy が縦、Dx が横。1 段 = 120)。</summary>
public enum InputKind { Key, MouseButton, Unicode, MouseMove, Scroll }

/// <param name="Code">Key なら仮想キーの番号、MouseButton なら 1 = 左・2 = 右(§9.3 の PadInput と同じ)、Unicode なら UTF-16 の 1 単位。MouseMove と Scroll では 0。</param>
/// <param name="Down">Key・MouseButton・Unicode の押す(真)と離す(偽)。MouseMove と Scroll では偽。</param>
/// <param name="Dx">MouseMove と Scroll の量。ほかは 0。</param>
public readonly record struct InputEvent(InputKind Kind, ushort Code, bool Down, int Dx = 0, int Dy = 0);

public interface IKeySender
{
    /// <summary>入力の並びを 1 回で注入する(FR-7: 1 回の SendInput にまとめる)。</summary>
    void Send(IReadOnlyList<InputEvent> inputs);
}

/// <summary>Phase 1 の実行器: ボタンは 1 つも無く(unknown_button)、音量と入力は何もしない。</summary>
public sealed class NoRunners : IActionRunner, IAudioSessions, IKeySender
{
    public Operation? KindOf(string buttonId, bool longPress = false) => null;

    public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) =>
        Task.FromResult(new ButtonResultMsg(press.PressId, false, Reasons.UnknownButton));

    public string? Turn(string buttonId, int steps) => Reasons.UnknownButton;

    public void Apply(MixerSetMsg set)
    {
    }

    public void Send(IReadOnlyList<InputEvent> inputs)
    {
    }
}

/// <summary>
/// 注入の口を包み、押したままのキーとマウスのボタンを覚える。ReleaseAll で、押した順の逆で全部離す(INV-10・AC-5)。
/// stopped が真の間(非常停止)は、離す入力のほかは注入しない(INV-10)。押していない物の「離す」は送らない(ReleaseAll の後に遅れて来た分が、入力を送らないアプリに届かない)。
/// </summary>
public sealed class HeldInputs(IKeySender inner, Func<bool> stopped) : IKeySender
{
    private readonly Lock _lock = new();
    private readonly List<InputEvent> _held = [];

    public void Send(IReadOnlyList<InputEvent> inputs)
    {
        lock (_lock)
        {
            if (stopped())
            {
                return;
            }

            var send = new List<InputEvent>(inputs.Count);
            foreach (var e in inputs)
            {
                var held = _held.RemoveAll(h => h.Kind == e.Kind && h.Code == e.Code) > 0;
                if (e.Down)
                {
                    _held.Add(e);
                }
                else if (!held && e.Kind is InputKind.Key or InputKind.MouseButton or InputKind.Unicode)
                {
                    continue;
                }

                send.Add(e);
            }

            if (send.Count > 0)
            {
                inner.Send(send);
            }
        }
    }

    public void ReleaseAll()
    {
        lock (_lock)
        {
            if (_held.Count == 0)
            {
                return;
            }

            var ups = Enumerable.Reverse(_held).Select(h => h with { Down = false }).ToList();
            _held.Clear();
            inner.Send(ups);
        }
    }
}
