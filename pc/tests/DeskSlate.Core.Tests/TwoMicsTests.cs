// 既定の録音デバイスと通話の既定が別の機器の PC で、押している間だけマイクを切るボタン(HoldKeys)と、その「試す」・古い端末の押下(PanelRunner.MicTapAsync)が、
// 自分で切った物だけを戻すこと。マイクは偽(本物の消音には触らない)。
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

/// <summary>マイクが何台かある PC。Defaults が、既定と通話の既定。</summary>
internal sealed class FakeMics : IMicrophone
{
    /// <summary>機器ごとの消音。</summary>
    public Dictionary<string, bool> Cut { get; } = new(StringComparer.Ordinal) { ["web"] = false, ["head"] = false };

    public List<string> Defaults { get; } = ["web", "head"];

    /// <summary>触ると失敗する機器(抜かれた途中など)。</summary>
    public string? Broken { get; set; }

    public bool? Muted => Defaults.Count == 0 ? null : Defaults.TrueForAll(d => Cut[d]);

    public bool SetMuted(bool muted) => SetMuted(Defaults, muted);

    public IReadOnlyList<string> Live => Defaults.Where(d => !Cut[d]).ToList();

    public bool SetMuted(IReadOnlyList<string> ids, bool muted)
    {
        foreach (var id in ids.Where(i => i != Broken))
        {
            Cut[id] = muted;
        }

        return !ids.Contains(Broken);
    }
}

public sealed class TwoMicsTests
{
    private readonly FakeMics _mics = new();
    private readonly FixedClock _clock = new();
    private readonly Settings _settings = new() { Panel = Of(Button("mic", new AudioAction { Target = "mic", Command = "hold" })) };

    /// <summary>押して、切れている間に during をして、離す。</summary>
    private async Task<string?> Cough(bool tap, Action during)
    {
        if (!tap)
        {
            var hold = new HoldKeys(new FakeKeys(), () => _settings, () => null, _clock, _ => { }, new TypingSlot(), _mics);
            var r = hold.Handle(new ButtonHoldMsg("mic", 1, true))!;
            if (r.Ok)
            {
                during();
            }

            hold.Handle(new ButtonHoldMsg("mic", 1, false));
            return r.Reason;
        }

        var delay = new FakeDelay { OnAsk = during };
        delay.Fire();
        var runner = new PanelRunner(() => _settings, new FakeOpener(), new FakeKeys(), new FakeScripts(), () => null, _clock, _ => { }, delay.Delay) { Extras = new PanelExtras(Mic: _mics) };
        return (await runner.RunAsync(new ButtonPressMsg("mic", 1), default)).Reason;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 片方だけ自分で切ってあったマイクは_離しても切れたまま(bool tap)
    {
        _mics.Cut["web"] = true;
        Assert.Null(await Cough(tap, () => Assert.All(_mics.Cut.Values, Assert.True)));
        Assert.True(_mics.Cut["web"]);
        Assert.False(_mics.Cut["head"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 押している間に既定のマイクが替わっても_切ったマイクを戻す(bool tap)
    {
        Assert.Null(await Cough(tap, () =>
        {
            _mics.Cut["usb"] = true; // 新しく既定になった、自分で切ってあるマイク
            _mics.Defaults.Clear();
            _mics.Defaults.Add("usb");
        }));
        Assert.Equal((false, false, true), (_mics.Cut["web"], _mics.Cut["head"], _mics.Cut["usb"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 片方しか切れなければ_切った方を戻して断る(bool tap)
    {
        _mics.Broken = "head"; // 切れたつもりで話すと、もう片方から聞こえてしまう
        Assert.Equal(Reasons.LaunchFailed, await Cough(tap, () => Assert.Fail("切れていないのに進んだ")));
        Assert.All(_mics.Cut.Values, Assert.False);
    }
}
