// PadTranslator(仕様書 FR-26〜FR-28・AC-32・AC-46)を偽の注入の口と偽の時計で確かめる: 移動の速さ・スクロールの向き・ボタンの離し忘れ・テンキー。
// 本物の SendInput は呼ばない。
namespace DeskSlate.Core.Tests;

public sealed class PadTranslatorTests
{
    private readonly FakeKeys _keys = new();
    private readonly FixedClock _clock = new();
    private Settings _settings = new();

    private PadTranslator Pad() => new(_keys, () => _settings, _clock);

    [Fact]
    public void AC32_移動_10_マイナス4_と_padSpeed_2_から_20_マイナス8()
    {
        _settings = _settings with { PadSpeed = 2.0 };
        Assert.Null(Pad().Handle(new PadEvent.Move(10, -4)));

        Assert.Equal([new InputEvent(InputKind.MouseMove, 0, false, 20, -8)], Assert.Single(_keys.Calls));
    }

    [Fact]
    public void 移動は四捨五入し_0_なら送らない()
    {
        _settings = _settings with { PadSpeed = 0.5 };
        var pad = Pad();
        pad.Handle(new PadEvent.Move(3, -3));
        pad.Handle(new PadEvent.Move(0, 0));

        Assert.Equal([new InputEvent(InputKind.MouseMove, 0, false, 2, -2)], Assert.Single(_keys.Calls));
    }

    [Fact]
    public void AC32_ボタンを押したまま_1_秒来なければ離す入力を_1_回出す()
    {
        var pad = Pad();
        pad.Handle(new PadEvent.Button(1, true));
        _clock.NowUs += 999_999;
        pad.Tick();
        Assert.Single(_keys.Calls);

        _clock.NowUs += 1;
        pad.Tick();
        pad.Tick();
        Assert.Equal(2, _keys.Calls.Count);
        Assert.Equal([new InputEvent(InputKind.MouseButton, 1, false)], _keys.Calls[1]);
    }

    [Fact]
    public void 移動が来ている間は押したままを保ち_離せば何もしない()
    {
        var pad = Pad();
        pad.Handle(new PadEvent.Button(2, true));
        _clock.NowUs += 800_000;
        pad.Handle(new PadEvent.Move(1, 1));
        _clock.NowUs += 800_000;
        pad.Tick();
        Assert.Equal(2, _keys.Calls.Count); // 最後の PadInput から 0.8 秒

        pad.Handle(new PadEvent.Button(2, false));
        _clock.NowUs += 5_000_000;
        pad.Tick();
        Assert.Equal([new InputEvent(InputKind.MouseButton, 2, false)], _keys.Calls[^1]);
        Assert.Equal(3, _keys.Calls.Count);
    }

    [Fact]
    public void Release_は押したままの物を逆の順ですぐ離す()
    {
        var pad = Pad();
        pad.Handle(new PadEvent.Button(1, true));
        pad.Handle(new PadEvent.Button(2, true));
        pad.Release();
        pad.Release();

        Assert.Equal([new InputEvent(InputKind.MouseButton, 2, false), new InputEvent(InputKind.MouseButton, 1, false)], _keys.Calls[^1]);
        Assert.Equal(3, _keys.Calls.Count);
    }

    [Fact]
    public void クリックは押す離すを_1_回で送る()
    {
        Pad().Handle(new PadEvent.Click(2));

        Assert.Equal([new InputEvent(InputKind.MouseButton, 2, true), new InputEvent(InputKind.MouseButton, 2, false)], Assert.Single(_keys.Calls));
    }

    [Theory]
    [InlineData(false, 0, 10, 0, 30)]
    [InlineData(true, 0, 10, 0, -30)]
    [InlineData(false, 40, 0, -120, 0)]
    [InlineData(true, 40, -40, 120, 120)]
    public void スクロールは_40_画素で_1_段_向きは設定で変わる(bool invert, short dx, short dy, int wx, int wy)
    {
        _settings = _settings with { PadScrollInvert = invert, PadSpeed = 3.0 }; // 速さは掛けない
        Pad().Handle(new PadEvent.Scroll(dx, dy));

        Assert.Equal([new InputEvent(InputKind.Scroll, 0, false, wx, wy)], Assert.Single(_keys.Calls));
    }

    [Fact]
    public void AC46_テンキーの_Num7_は_VK_NUMPAD7()
    {
        Assert.Null(Pad().Handle(new PadEvent.NumpadKey("Num7")));

        Assert.Equal([new InputEvent(InputKind.Key, 0x67, true), new InputEvent(InputKind.Key, 0x67, false)], Assert.Single(_keys.Calls));
    }

    [Theory]
    [InlineData("F25")]
    [InlineData("")]
    [InlineData("NumNumNumNumNumNumNumNumNumNumNum")] // 33 文字
    [InlineData("A")] // §9.4 の表にあるがテンキーではない
    [InlineData("num7")]
    public void AC46_表に無い名前は_unknown_key_で注入しない(string name)
    {
        Assert.Equal(Reasons.UnknownKey, Pad().Handle(new PadEvent.NumpadKey(name)));
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public void テンキーは_17_個で全部が表にある()
    {
        Assert.Equal(17, PadTranslator.NumpadNames.Count);
        Assert.All(PadTranslator.NumpadNames, n => Assert.True(KeyTable.TryVk(n, out _)));
        Assert.Contains("Backspace", PadTranslator.NumpadNames);
    }
}
