// パッドの入力を注入する入力に直す(仕様書 FR-26〜FR-28・D-16・§9.3 の PadInput・AC-32・AC-46)。
// 移動に padSpeed を掛け、スクロールは padScrollInvert で向きを決める。ボタンを押したまま 1 秒 PadInput が来なければ離す。
// 仮決め: スクロールは端末の指の動き(画素)で、1 段(120)= 40 画素。既定は指と同じ向きに中身が動く(Windows のタッチパッドの既定と同じ)。
namespace DeskSlate.Core;

public sealed class PadTranslator
{
    /// <summary>押したままの物を離すまでの時間(FR-26)。</summary>
    public static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(1);

    /// <summary>スクロールの 1 段(WHEEL_DELTA)に当てる端末の画素(契約の仮決め)。</summary>
    public const int ScrollPixelsPerNotch = 40;

    private static readonly string[] Numpad =
        ["Num0", "Num1", "Num2", "Num3", "Num4", "Num5", "Num6", "Num7", "Num8", "Num9", "NumDecimal", "NumAdd", "NumSubtract", "NumMultiply", "NumDivide", "NumEnter", "Backspace"];

    private readonly IKeySender _keys;
    private readonly Func<Settings> _settings;
    private readonly IClock _clock;
    private readonly Lock _lock = new();
    private readonly List<byte> _held = [];
    private long _lastUs;

    /// <param name="keys">DeskHub.Keys(押したままを覚え、非常停止で離す口)。</param>
    public PadTranslator(IKeySender keys, Func<Settings> settings, IClock clock)
    {
        _keys = keys;
        _settings = settings;
        _clock = clock;
    }

    /// <summary>InputGate を通った PadInput を注入する。テンキーで表に無い名前は注入せず unknown_key を返す。ほかは null。</summary>
    public string? Handle(PadEvent e)
    {
        var s = _settings();
        lock (_lock)
        {
            _lastUs = _clock.NowUs;
            switch (e)
            {
                case PadEvent.Move m:
                    var dx = Scale(m.Dx, s.PadSpeed);
                    var dy = Scale(m.Dy, s.PadSpeed);
                    if (dx != 0 || dy != 0)
                    {
                        _keys.Send([new(InputKind.MouseMove, 0, false, dx, dy)]);
                    }

                    break;
                case PadEvent.Scroll sc:
                    // 指を下へ動かす(dy > 0)と上へ戻る = ホイールの正。横は指を右へ動かすと左へ = HWHEEL の負
                    var sign = s.PadScrollInvert ? -1 : 1;
                    var wy = sign * sc.Dy * 120 / ScrollPixelsPerNotch;
                    var wx = -sign * sc.Dx * 120 / ScrollPixelsPerNotch;
                    if (wx != 0 || wy != 0)
                    {
                        _keys.Send([new(InputKind.Scroll, 0, false, wx, wy)]);
                    }

                    break;
                case PadEvent.Button b:
                    _keys.Send([new(InputKind.MouseButton, b.Which, b.Down)]);
                    _held.Remove(b.Which);
                    if (b.Down)
                    {
                        _held.Add(b.Which);
                    }

                    break;
                case PadEvent.Click c:
                    _keys.Send([new(InputKind.MouseButton, c.Which, true), new(InputKind.MouseButton, c.Which, false)]);
                    _held.Remove(c.Which);
                    break;
                case PadEvent.NumpadKey k:
                    if (!Numpad.Contains(k.Name, StringComparer.Ordinal) || !KeyTable.TryVk(k.Name, out var vk))
                    {
                        return Reasons.UnknownKey;
                    }

                    _keys.Send([new(InputKind.Key, vk, true), new(InputKind.Key, vk, false)]);
                    break;
            }

            return null;
        }
    }

    /// <summary>定期的に呼ぶ(250 ms ごと)。押したままのボタンがあり、最後の PadInput から HoldTimeout を過ぎていたら離す。</summary>
    public void Tick()
    {
        lock (_lock)
        {
            if (_held.Count > 0 && _clock.NowUs - _lastUs >= (long)HoldTimeout.TotalMicroseconds)
            {
                ReleaseLocked();
            }
        }
    }

    /// <summary>押したままのボタンをすぐ離す(接続が切れたとき)。</summary>
    public void Release()
    {
        lock (_lock)
        {
            ReleaseLocked();
        }
    }

    /// <summary>テンキーの名前(FR-27 の 17 個 = Num0〜Num9・NumDecimal・NumAdd・NumSubtract・NumMultiply・NumDivide・NumEnter・Backspace)。</summary>
    public static IReadOnlyList<string> NumpadNames => Numpad;

    private void ReleaseLocked()
    {
        if (_held.Count == 0)
        {
            return;
        }

        var ups = Enumerable.Reverse(_held).Select(w => new InputEvent(InputKind.MouseButton, w, false)).ToList();
        _held.Clear();
        _keys.Send(ups);
    }

    private static int Scale(short v, double speed) => (int)Math.Round(v * speed, MidpointRounding.AwayFromZero);
}
