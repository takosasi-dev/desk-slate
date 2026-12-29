// 声とゲームの音のつまみ(2026-12-26)の、動作の側: 検査・端末へ知らせる印・押した時・ボタンに出す値・端末から回した時・並びを送り直さない事。
// 音量を下げて返す側は MixerBalanceTests。音の口はそこの偽(本物の音量に触らない)。
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class BalanceDialTests : IDisposable
{
    private const string Voice = "discord.exe";
    private const string Game = "game.exe";
    private static readonly AudioAction Knob = new() { Command = "balance", Target = Voice };

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-balance-").FullName;
    private readonly MixerBalanceTests.Pc _pc = new();
    private readonly FixedClock _clock = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly MixerService _mixer;
    private readonly DeskHub _hub;
    private readonly PanelRunner _runner;

    public BalanceDialTests()
    {
        _pc.Open(Voice, 0.8f);
        _pc.Open(Game, 0.6f);
        var settings = new Settings
        {
            Panel = Of(
                Button("mid", Knob),
                Button("vol", new AudioAction { Command = "dial", Target = Game }),
                Button("gone", Knob with { Target = "gone.exe" }),
                Button("both", new MultiAction { Steps = [new() { Action = Knob }] })), // 画面では作れない(手で書いた設定)
        };
        PanelRunner? runner = null;
        _hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => runner!), new NoRunners(), new FakeKeys(), _clock, _ => { }, () => "notepad.exe")
        {
            LiveEvery = TimeSpan.FromMinutes(1), // 1 秒ごとの見回りに頼らず届くことを見る
            SaveRetry = TimeSpan.FromMilliseconds(50),
        };
        _mixer = new MixerService(_pc, () => _hub.Settings, _ => { }, []) { Save = _hub.UpdateAsync, Unsaved = () => _hub.SaveFailed, Clock = _clock };
        _runner = runner = new PanelRunner(() => _hub.Settings, new FakeOpener(), _hub.Keys, new FakeScripts(), () => "notepad.exe", _clock, _ => { }) { Extras = new PanelExtras(Mixer: _mixer) };
        _hub.Attach(new DeskServices(Mixer: _mixer));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, Encoding.UTF8.GetString(payload.Span)));
        }

        return ValueTask.CompletedTask;
    }

    private List<string> Sent(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).Select(s => s.Json).ToList();
        }
    }

    private static Frame Dial(string id, int volume) => new((byte)MessageType.DialSet, MessageJson.Serialize(new DialSetMsg(id, volume)));

    private static Frame Press(string id) => new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, 1)));

    /// <summary>端末をつなぎ、枠を順に送って、全部を扱い終わるまで待つ。</summary>
    private async Task Play(params Frame[] frames)
    {
        _sent.Clear();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = _hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        for (var i = 0; i < 300 && Sent(MessageType.ButtonLive).Count == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.All(frames, f => ch.Writer.TryWrite(f));
        ch.Writer.Complete();
        await run;
    }

    private LiveSnapshot Live() => LiveValues.Snapshot(_hub.Settings, _clock.UtcNow, new DeskServices(Mixer: _mixer));

    [Theory]
    [InlineData(Voice, null)]
    [InlineData("master", "audio_voice")]
    [InlineData("mic", "audio_voice")]
    [InlineData("system", "audio_voice")]
    [InlineData("", "audio_voice")]
    public void 声のアプリは_exe_の名前だけ(string target, string? expected) => Assert.Equal(expected, PanelRules.CheckAudio(Knob with { Target = target }));

    [Fact]
    public void トグルとマルチの中と_長く押した時の動作には入れられない()
    {
        Assert.Equal("dial_nested", PanelRules.CheckToggle(new ToggleAction { A = Knob }));
        Assert.Equal("dial_nested", PanelRules.CheckToggle(new ToggleAction { B = Knob }));
        Assert.Equal("dial_nested", PanelRules.CheckMulti(new MultiAction { Steps = [new() { Action = Knob }] }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("a", Knob) with { LongAction = new MediaAction() }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("a", new MediaAction()) with { LongAction = Knob }));
        Assert.Null(PanelRules.CheckLong(Button("a", Knob)));
    }

    [Fact]
    public void 端末へは_dial_と_mid_で知らせ_ふつうのつまみに_mid_は付かない()
    {
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(_hub.Settings.Panel.ToLayout()));
        Assert.Equal(2, json.Split("\"dial\":true,\"mid\":true").Length - 1);
        Assert.Equal(2, json.Split("\"mid\":").Length - 1);
        Assert.Equal(3, json.Split("\"dial\":true").Length - 1);
    }

    [Fact]
    public async Task 回すと反対の側が下がり_声のアプリの音量は位置にならない()
    {
        await Play(Dial("mid", 100), Dial("mid", 75));
        Assert.Equal([0.8f], _pc.Of(Voice));
        Assert.Equal([0.3f], _pc.Of(Game));
        Assert.Empty(Sent(MessageType.Reject));
        Assert.Equal((RecentKinds.Volume, "discord", RecentOps.Ok, 2), (_hub.Recent.Items[0].Kind, _hub.Recent.Items[0].Name, _hub.Recent.Items[0].Result, _hub.Recent.Items[0].Count));

        await Play(Dial("mid", -5)); // 範囲の外は端まで
        Assert.Equal((0f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
        await Play(Dial("vol", 40)); // ふつうのつまみは今までどおり
        Assert.Equal([0.4f], _pc.Of(Game));
    }

    [Fact]
    public async Task 押すと真ん中に戻る_声のアプリの音量は一段も下がらない()
    {
        await Play(Press("mid"));
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
        Assert.Contains("\"ok\":true", Assert.Single(Sent(MessageType.ButtonResult)), StringComparison.Ordinal);
        await Play(Dial("mid", 20));
        Assert.NotEqual(0.8f, _pc.Of(Voice)[0]);
        await Play(Press("mid"));
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
        Assert.False(_mixer.Leaning);

        await Play(Press("both")); // マルチの中の物は動かさない
        Assert.Contains("\"ok\":false", Assert.Single(Sent(MessageType.ButtonResult)), StringComparison.Ordinal);
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
    }

    [Fact]
    public async Task 声のアプリが居なければ_押しても回しても_not_found()
    {
        await Play(Dial("gone", 80), Press("gone"));
        Assert.Equal("""{"forType":93,"reason":"not_found"}""", Assert.Single(Sent(MessageType.Reject)));
        Assert.Contains("not_found", Assert.Single(Sent(MessageType.ButtonResult)), StringComparison.Ordinal);
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
        Assert.Null(_hub.Settings.MixerOwed);
    }

    [Theory]
    [InlineData("panic")]
    [InlineData("disabled")]
    public async Task 非常停止の間は動かず位置が残り_機能パネルのオフでは真ん中に戻る(string why)
    {
        await Play(Dial("mid", 100));
        await _hub.UpdateAsync(s => why == "panic" ? s with { Panic = true } : s with { Features = s.Features with { Panel = false } });
        await Play(Dial("mid", 75));
        Assert.Contains(why, Assert.Single(Sent(MessageType.Reject)), StringComparison.Ordinal);
        _mixer.Refresh();
        Assert.Equal(why == "panic" ? 100 : 50, _mixer.BalanceOf(Voice));
        Assert.Equal([why == "panic" ? 0f : 0.6f], _pc.Of(Game));
    }

    [Fact]
    public async Task ボタンの値は真ん中からの振れで_動かせない間は横棒()
    {
        var at = Live();
        Assert.Equal(["0", "60%", "—"], new[] { "mid", "vol", "gone" }.Select(id => at.Values[id]));
        Assert.Equal([50, 60, LiveValues.NoLevel], new[] { "mid", "vol", "gone" }.Select(id => at.Levels[id]));
        foreach (var (pos, text) in new[] { (100, "+100"), (75, "+50"), (51, "+2"), (50, "0"), (25, "-50"), (0, "-100") })
        {
            _mixer.Balance(Voice, pos);
            Assert.Equal((text, pos, false), (Live().Values["mid"], Live().Levels["mid"], Live().States["mid"]));
        }

        _mixer.Balance(Voice, 90);
        await Play(); // つないだ端末へ、同じ形で届く
        using var live = JsonDocument.Parse(Sent(MessageType.ButtonLive)[0]);
        Assert.Equal("+80", live.RootElement.GetProperty("values").GetProperty("mid").GetString());
        Assert.Equal(90, live.RootElement.GetProperty("levels").GetProperty("mid").GetInt32());
        _pc.Close(Voice);
        _mixer.Refresh();
        _clock.NowUs += (long)MixerService.VoiceGrace.TotalMicroseconds;
        Assert.Equal(("—", LiveValues.NoLevel), (Live().Values["mid"], Live().Levels["mid"]));
    }

    [Fact]
    public async Task 元の音量を設定に書いても_端末へ並びを送り直さない()
    {
        await Play(Dial("mid", 100), Dial("mid", 50), Dial("mid", 0));
        Assert.NotNull(_hub.Settings.MixerOwed);
        Assert.Single(Sent(MessageType.PanelLayout));
        Assert.Contains("mixerOwed", File.ReadAllText(Path.Combine(_dir, "settings.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 下げる時には_元の音量がもうファイルに書いてある()
    {
        // MixerService は、保存から戻ったら書けたと見て下げる。DeskHub.UpdateAsync がファイルへ書く前に戻るようになると、落ちた時に返せない
        var path = Path.Combine(_dir, "settings.json");
        List<string> seen = [];
        _pc.Setting = (exe, _) => seen.Add($"{exe} {File.Exists(path) && File.ReadAllText(path).Contains("mixerOwed", StringComparison.Ordinal)}");
        await Play(Dial("mid", 100));
        Assert.Equal([Game + " True"], seen);
    }

    [Theory]
    [InlineData("vol")]
    [InlineData("mid")]
    public async Task 機能_パネル_がオフの間も_PC_の画面の_試す_は動く(string id)
    {
        await _hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
        var r = await _runner.TryAsync(id, CancellationToken.None);
        Assert.True(r.Ok, r.Reason);
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));
    }

    [Fact]
    public async Task 設定のファイルに書けない間は_つまみを回しても下げず_書けるようになったら下げる()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(path); // 同じ名前のフォルダがあると、置き換えられない
        await Play(Dial("mid", 100), Dial("mid", 90));
        Assert.True(_hub.SaveFailed);
        Assert.Equal((0.8f, 0.6f), (_pc.Of(Voice)[0], _pc.Of(Game)[0]));

        Directory.Delete(path);
        for (var i = 0; i < 300 && _hub.SaveFailed; i++)
        {
            await Task.Delay(10);
        }

        _mixer.Refresh();
        Assert.InRange(_pc.Of(Game)[0], 0.1199f, 0.1201f);
        Assert.Contains("mixerOwed", File.ReadAllText(path), StringComparison.Ordinal);
    }
}
