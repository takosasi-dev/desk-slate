// MixerService(仕様書 FR-13〜FR-15・§10・AC-16)を偽の音の口で確かめる: exe でまとめる・並び・16 行・隠す・固定・MixerSet の入れ先・前回との比べ。
// 本物の音量には触らない。
namespace DeskSlate.Core.Tests;

public sealed class MixerServiceTests
{
    private readonly FakeAudio _audio = new();
    private Settings _settings = new() { Language = "ja" };
    private readonly List<string> _log = [];

    private MixerService Mixer() => new(_audio, () => _settings, _log.Add);

    [Fact]
    public void AC16_同じ_exe_の_2_つが_1_行になり_volume_40_で両方に_0_40_が入る()
    {
        _audio.Snapshot = FakeAudio.Of(
            FakeAudio.S("a", "discord.exe", 0.7f, active: true),
            FakeAudio.S("b", "Discord.exe", 0.3f),
            FakeAudio.S("c", "chrome.exe"));
        var m = Mixer();
        m.Refresh();

        var row = Assert.Single(m.Current.Rows, r => r.Key == "discord.exe");
        Assert.Equal(new MixerRow("discord.exe", "discord", 70, false, true), row); // 音量は最初の物、active はどれか
        Assert.Equal(2, m.Current.Rows.Count);

        m.Apply(new MixerSetMsg("discord.exe", Volume: 40));
        Assert.Equal([("a", 0.40f, (bool?)null), ("b", 0.40f, null)], _audio.SessionSets);
    }

    [Fact]
    public void AC16_17_個の_exe_から_16_行になる()
    {
        _audio.Snapshot = FakeAudio.Of([.. Enumerable.Range(0, 17).Select(i => FakeAudio.S($"s{i}", $"app{i:D2}.exe"))]);
        var m = Mixer();
        m.Refresh();

        Assert.Equal(MixerService.MaxRows, m.Current.Rows.Count);
        Assert.Equal(17, m.AllRows.Count);
        Assert.Equal("app00.exe", m.Current.Rows[0].Key);
        Assert.DoesNotContain(m.Current.Rows, r => r.Key == "app16.exe");
    }

    [Fact]
    public void 並びは固定_音あり_名前順で_隠した物は端末に送らず_全部の行には残る()
    {
        _settings = _settings with { MixerPinned = ["Zoom.exe", "steam.exe"], MixerHidden = ["ledkeeper2.exe"] };
        _audio.Snapshot = FakeAudio.Of(
            FakeAudio.S("1", "chrome.exe"),
            FakeAudio.S("2", "discord.exe", active: true),
            FakeAudio.S("3", "steam.exe"),
            FakeAudio.S("4", "zoom.exe"),
            FakeAudio.S("5", "ledkeeper2.exe", active: true),
            FakeAudio.S("6", null, 0.12f, system: true),
            FakeAudio.S("7", null)); // exe 名の取れない物は行にしない
        var m = Mixer();
        m.Refresh();

        Assert.Equal(["zoom.exe", "steam.exe", "discord.exe", "chrome.exe", "system"], m.Current.Rows.Select(r => r.Key));
        Assert.Equal(["zoom.exe", "steam.exe", "discord.exe", "ledkeeper2.exe", "chrome.exe", "system"], m.AllRows.Select(r => r.Key));
        var hidden = m.AllRows.Single(r => r.Key == "ledkeeper2.exe");
        Assert.True(hidden.Hidden);
        Assert.True(m.AllRows[0].Pinned);
        Assert.Equal(new MixerRow("system", "システム音", 12, false, false), m.Current.Rows[^1]);
    }

    [Fact]
    public void ミュートは全部がミュートのときだけ真()
    {
        _audio.Snapshot = FakeAudio.Of(
            FakeAudio.S("a", "x.exe", muted: true), FakeAudio.S("b", "x.exe", muted: false),
            FakeAudio.S("c", "y.exe", muted: true), FakeAudio.S("d", "y.exe", muted: true));
        var m = Mixer();
        m.Refresh();

        Assert.False(m.Current.Rows.Single(r => r.Key == "x.exe").Muted);
        Assert.True(m.Current.Rows.Single(r => r.Key == "y.exe").Muted);
    }

    [Fact]
    public void システム音の名前は言語で変わる()
    {
        Assert.Equal("システム音", MixerService.SystemName("ja"));
        Assert.Equal("System sounds", MixerService.SystemName("en"));
    }

    [Fact]
    public void デバイスが無ければ_noDevice_で行は空()
    {
        var m = Mixer();
        m.Refresh();

        Assert.False(m.HasDevice);
        Assert.True(m.Current.NoDevice);
        Assert.Empty(m.Current.Rows);
        Assert.Equal("""{"master":{"volume":0,"muted":false},"rows":[],"noDevice":true}""", System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(m.Current)));
    }

    [Fact]
    public void Refresh_は中身が変わったときだけ真で_Changed_を出す()
    {
        _audio.Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe", active: true));
        var m = Mixer();
        var changed = 0;
        m.Changed += () => changed++;

        Assert.True(m.Refresh());
        Assert.False(m.Refresh());
        _audio.Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe", active: false));
        Assert.True(m.Refresh());
        _audio.Snapshot = _audio.Snapshot with { Sessions = [FakeAudio.S("other-id", "chrome.exe")] }; // Id だけ違っても送る形は同じ
        Assert.False(m.Refresh());
        Assert.Equal(2, changed);
    }

    [Fact]
    public void master_は全体に入り_音量は丸めて_両方無い物と知らない行は捨てる()
    {
        _audio.Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe"));
        var m = Mixer();
        m.Refresh();

        m.Apply(new MixerSetMsg("master", Volume: 150));
        m.Apply(new MixerSetMsg("master", Muted: true));
        m.Apply(new MixerSetMsg("chrome.exe", Volume: -5));
        m.Apply(new MixerSetMsg("chrome.exe"));
        m.Apply(new MixerSetMsg("gone.exe", Volume: 10));

        Assert.Equal([(1f, (bool?)null), (null, true)], _audio.MasterSets);
        Assert.Equal([("a", 0f, (bool?)null)], _audio.SessionSets);
        Assert.Single(_log);
    }
}
