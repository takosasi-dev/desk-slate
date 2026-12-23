// バーコードの文字を打つかクリップボードに入れる(仕様書 FR-24・D-10・§10・AC-28)。
// 数字だけは仮想キー、それ以外は KEYEVENTF_UNICODE。打つ間隔は scanKeyIntervalMs、末尾のキーは scanSuffix。
// ログには種類と文字数だけを書く(INV-11)。仮決め: クリップボードに書けなかったときの理由は write_failed(§9.3 に専用の理由が無い)。
using System.Globalization;
using System.Text;

namespace DeskSlate.Core;

public static class TypePlanner
{
    public const int MaxTypeLength = 256;
    public const int MaxClipboardLength = 4096;

    /// <summary>
    /// 1 文字ずつの入力の並び(1 文字 = 押す・離すの 1 組 = 1 回の Send)と、末尾のキー(enter・tab。none なら足さない)。
    /// 打てない(印字できる ASCII 0x20〜0x7E の外を含む・256 文字を超える・空)なら null。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<InputEvent>>? Plan(string text, string suffix)
    {
        if (text.Length is 0 or > MaxTypeLength || text.Any(c => c is < ' ' or > '~'))
        {
            return null;
        }

        var digits = text.All(char.IsAsciiDigit);
        var steps = text.Select(c => digits ? Press(InputKind.Key, c) : Press(InputKind.Unicode, c)).ToList(); // '0'〜'9' の仮想キーは文字の番号と同じ
        ushort end = suffix switch { "enter" => 0x0D, "tab" => 0x09, _ => 0 };
        if (end != 0)
        {
            steps.Add(Press(InputKind.Key, end));
        }

        return steps;
    }

    /// <summary>
    /// パネルの「文字を打つ」の並び(1 文字 = 1 回の Send)。\n は Enter、\t は Tab の仮想キー、\r とほかの制御文字は捨てる。
    /// BMP の外の文字は、サロゲートの組の押す 2 つと離す 2 つを 1 回の Send に入れる。長さは PanelRules.CheckText が見る。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<InputEvent>> PlanText(string text)
    {
        var steps = new List<IReadOnlyList<InputEvent>>();
        Span<char> units = stackalloc char[2];
        foreach (var r in text.EnumerateRunes())
        {
            if (r.Value is '\n' or '\t')
            {
                steps.Add(Press(InputKind.Key, (ushort)(r.Value == '\n' ? 0x0D : 0x09)));
            }
            else if (!Rune.IsControl(r))
            {
                var n = r.EncodeToUtf16(units);
                steps.Add(n == 1
                    ? Press(InputKind.Unicode, units[0])
                    : [new(InputKind.Unicode, units[0], true), new(InputKind.Unicode, units[1], true), new(InputKind.Unicode, units[0], false), new(InputKind.Unicode, units[1], false)]);
            }
        }

        return steps;
    }

    private static IReadOnlyList<InputEvent> Press(InputKind kind, ushort code) => [new(kind, code, true), new(kind, code, false)];
}

public sealed class ScanService
{
    private readonly IKeySender _keys;
    private readonly IClipboard _clipboard;
    private readonly Func<Settings> _settings;
    private readonly Action<string> _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    /// <summary>打ち込みの枠。PanelRunner.Slot を渡すと、ボタンの文字・マルチ・キーと交互に入らない(埋まっていれば busy)。</summary>
    public TypingSlot Slot { get; set; } = new();

    /// <param name="keys">DeskHub.Keys。</param>
    /// <param name="delay">文字の間の待ち。テストは偽。既定は Task.Delay。</param>
    public ScanService(IKeySender keys, IClipboard clipboard, Func<Settings> settings, Action<string> log,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _keys = keys;
        _clipboard = clipboard;
        _settings = settings;
        _log = log;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>
    /// 読み取った文字を打つ(かクリップボードに入れる)。結果の reason は not_typable・too_long・busy(ボタンの打ち込みの途中)と、門番の理由。
    /// 仕様書 §10 は「FR-3 の判定は打ち始めに 1 回」だが、非常停止の間は何も注入しない(INV-10)に合わせ、1 文字ごとに見て、断られたらそこで止める。
    /// </summary>
    /// <param name="gate">その操作を今断るなら理由(DeskHub の門番)。null なら見ない。</param>
    public async Task<ScanResultMsg> HandleAsync(ScanTextMsg scan, CancellationToken ct, Func<Operation, string?>? gate = null)
    {
        var s = _settings();
        var chars = scan.Text.Length.ToString(CultureInfo.InvariantCulture);
        if (s.ScanMode == "clipboard")
        {
            if (gate?.Invoke(Operation.ScanClipboard) is { } closed)
            {
                _log($"scan clipboard {closed} chars={chars}");
                return new(scan.ScanId, false, closed);
            }

            if (scan.Text.Length > TypePlanner.MaxClipboardLength)
            {
                _log($"scan clipboard too_long chars={chars}");
                return new(scan.ScanId, false, Reasons.TooLong);
            }

            var ok = _clipboard.SetText(scan.Text);
            _log($"scan clipboard {(ok ? "ok" : "write_failed")} chars={chars}");
            return ok ? new(scan.ScanId, true) : new(scan.ScanId, false, Reasons.WriteFailed);
        }

        if (TypePlanner.Plan(scan.Text, s.ScanSuffix) is not { } steps)
        {
            _log($"scan type not_typable chars={chars}");
            return new(scan.ScanId, false, Reasons.NotTypable);
        }

        if (!Slot.TryEnter())
        {
            _log($"scan type busy chars={chars}");
            return new(scan.ScanId, false, Reasons.Busy);
        }

        try
        {
            var interval = TimeSpan.FromMilliseconds(s.ScanKeyIntervalMs);
            for (var i = 0; i < steps.Count; i++)
            {
                if (i > 0 && interval > TimeSpan.Zero)
                {
                    await _delay(interval, ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                if (gate?.Invoke(Operation.ScanType) is { } blocked)
                {
                    _log($"scan type {blocked} chars={chars}");
                    return new(scan.ScanId, false, blocked);
                }

                _keys.Send(steps[i]);
            }
        }
        finally
        {
            Slot.Exit();
        }

        _log($"scan type ok chars={chars}");
        return new(scan.ScanId, true);
    }
}
