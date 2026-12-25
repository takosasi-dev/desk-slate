// TypePlanner と ScanService(仕様書 FR-24・D-10・AC-28・INV-11)を偽の注入の口と偽のクリップボードで確かめる。
// 本物の SendInput とクリップボードには触らない。待ちは偽で、頼まれた長さだけを覚える。
namespace DeskSlate.Core.Tests;

public sealed class ScanServiceTests
{
    private readonly FakeKeys _keys = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly List<TimeSpan> _waits = [];
    private readonly List<string> _log = [];
    private Settings _settings = new();

    private ScanService Scan() => new(_keys, _clipboard, () => _settings, _log.Add, (t, _) =>
    {
        _waits.Add(t);
        return Task.CompletedTask;
    });

    [Fact]
    public void AC28_数字だけは仮想キー_13_個と末尾の_Enter()
    {
        var plan = TypePlanner.Plan("4901234567894", "enter")!;

        Assert.Equal(14, plan.Count);
        Assert.All(plan, step => Assert.All(step, e => Assert.Equal(InputKind.Key, e.Kind)));
        Assert.Equal([new InputEvent(InputKind.Key, 0x34, true), new InputEvent(InputKind.Key, 0x34, false)], plan[0]);
        Assert.Equal([new InputEvent(InputKind.Key, 0x0D, true), new InputEvent(InputKind.Key, 0x0D, false)], plan[^1]);
    }

    [Fact]
    public void AC28_ABC_123_は_Unicode_の_7_文字()
    {
        var plan = TypePlanner.Plan("ABC-123", "none")!;

        Assert.Equal(7, plan.Count);
        Assert.All(plan, step => Assert.All(step, e => Assert.Equal(InputKind.Unicode, e.Kind)));
        Assert.Equal([new InputEvent(InputKind.Unicode, '-', true), new InputEvent(InputKind.Unicode, '-', false)], plan[3]);
    }

    [Fact]
    public void 末尾の_tab()
    {
        Assert.Equal([new InputEvent(InputKind.Key, 0x09, true), new InputEvent(InputKind.Key, 0x09, false)], TypePlanner.Plan("1", "tab")![^1]);
    }

    [Theory]
    [InlineData("日本語")]
    [InlineData("")]
    [InlineData("tab\there")]
    [InlineData("del\u007f")]
    public void AC28_打てない文字は_null(string text) => Assert.Null(TypePlanner.Plan(text, "enter"));

    [Fact]
    public void AC28_257_文字は打てず_256_文字は打てる()
    {
        Assert.Null(TypePlanner.Plan(new string('A', 257), "none"));
        Assert.Equal(256, TypePlanner.Plan(new string('A', 256), "none")!.Count);
    }

    [Fact]
    public async Task 打つ_1_文字ごとに_1_回送り_間に_scanKeyIntervalMs_待つ()
    {
        _settings = _settings with { ScanKeyIntervalMs = 7 };
        var r = await Scan().HandleAsync(new ScanTextMsg(5, "EAN_13", "4901234567894"), default);

        Assert.Equal(new ScanResultMsg(5, true), r);
        Assert.Equal(14, _keys.Calls.Count);
        Assert.Equal(13, _waits.Count);
        Assert.All(_waits, w => Assert.Equal(TimeSpan.FromMilliseconds(7), w));
        Assert.Empty(_clipboard.Texts);
    }

    [Fact]
    public async Task 間隔_0_なら待たない()
    {
        _settings = _settings with { ScanKeyIntervalMs = 0, ScanSuffix = "none" };
        await Scan().HandleAsync(new ScanTextMsg(1, "QR_CODE", "abc"), default);

        Assert.Empty(_waits);
        Assert.Equal(3, _keys.Calls.Count);
    }

    [Fact]
    public async Task AC28_打てない物は_not_typable_で何も送らない()
    {
        var r = await Scan().HandleAsync(new ScanTextMsg(2, "QR_CODE", "日本語"), default);
        var tooMany = await Scan().HandleAsync(new ScanTextMsg(3, "QR_CODE", new string('A', 257)), default);

        Assert.Equal(new ScanResultMsg(2, false, Reasons.NotTypable), r);
        Assert.Equal(new ScanResultMsg(3, false, Reasons.NotTypable), tooMany);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task AC28_clipboard_は_4096_文字まで入れ_4097_文字は_too_long()
    {
        _settings = _settings with { ScanMode = "clipboard" };
        var ok = await Scan().HandleAsync(new ScanTextMsg(3, "QR_CODE", "日本語" + new string('x', 4093)), default);
        var tooLong = await Scan().HandleAsync(new ScanTextMsg(4, "QR_CODE", new string('x', 4097)), default);

        Assert.Equal(new ScanResultMsg(3, true), ok);
        Assert.Equal(new ScanResultMsg(4, false, Reasons.TooLong), tooLong);
        Assert.Single(_clipboard.Texts);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task クリップボードに書けなければ_write_failed()
    {
        _settings = _settings with { ScanMode = "clipboard" };
        _clipboard.Result = false;

        Assert.Equal(new ScanResultMsg(6, false, Reasons.WriteFailed), await Scan().HandleAsync(new ScanTextMsg(6, "EAN_8", "12345670"), default));
    }

    [Fact]
    public async Task INV11_ログに中身を書かない()
    {
        await Scan().HandleAsync(new ScanTextMsg(1, "EAN_13", "4901234567894"), default);
        _settings = _settings with { ScanMode = "clipboard" };
        await Scan().HandleAsync(new ScanTextMsg(2, "QR_CODE", "secret-token"), default);

        Assert.Equal(["scan type ok chars=13", "scan clipboard ok chars=12"], _log);
    }
}
