// リプレイが残った印: OBS が書き終えた知らせで「リプレイを保存」のボタンが 5 秒だけ点き、最後に残った時刻と数を出す。保存先のパスはどこにも出さない。
// 相手は偽の OBS(メモリの中だけ)、時計とつなぎ直しの待ちも偽。
using System.Text.Json;
using System.Text.Json.Nodes;
using DeskSlate.Probe;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class ObsReplayTests : IAsyncLifetime
{
    private const string Mark = "ZqReplayMark";
    private static readonly ObsAction Save = new() { Command = "replaySave" };

    private readonly FixedClock _clock = new() { UtcNow = Local(23, 41) };
    private readonly FakeObs _obs = new() { ["ReplayBuffer"] = true };
    private readonly StepDelay _delay = new();
    private readonly List<string> _logs = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly ObsClient _client;
    private int _changes;
    private Task _run = Task.CompletedTask;

    public ObsReplayTests()
    {
        _client = new ObsClient(_obs, () => new ObsSettings { Enabled = true }, _ => null, _clock, l =>
        {
            lock (_logs)
            {
                _logs.Add(l);
            }
        }, _delay.Delay);
        _client.Changed += () => Interlocked.Increment(ref _changes);
    }

    // 出す時刻は、この PC の時刻(試験を回す PC の時差によらない)
    private static DateTimeOffset Local(int hour, int minute) => new DateTimeOffset(new DateTime(2026, 11, 25, hour, minute, 30, DateTimeKind.Local)).ToUniversalTime();

    public async Task InitializeAsync()
    {
        await Told(() => _run = Task.Run(() => _client.RunAsync(_stop.Token)));
        Assert.Equal(ObsLink.Connected, _client.Status.Link);
    }

    public async Task DisposeAsync()
    {
        await _stop.CancelAsync();
        await _run.WaitAsync(TimeSpan.FromSeconds(5));
        _stop.Dispose();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    /// <summary>
    /// 何かを 1 つして、その知らせ(Changed)が来るまで待つ。つながりの様子は知らせより先に変わり、つなぎに行った時の返事待ちもつなぎ直しと同じ 5 秒なので、
    /// そちらを見て先へ進むと、遅れて来た知らせや、まだ残っている待ちと取り違える(PC が混むと落ちる)。
    /// </summary>
    private async Task Told(Action tell)
    {
        var before = Volatile.Read(ref _changes);
        tell();
        await Until(() => Volatile.Read(ref _changes) > before);
    }

    private Task Saved(JsonObject? data = null) => Told(() => _obs.Tell("ReplayBufferSaved", data ?? new JsonObject { ["savedReplayPath"] = $@"C:\Videos\{Mark}.mkv" }));

    private LiveSnapshot Live(string language = "ja", string? live = null) =>
        LiveValues.Snapshot(new Settings { Language = language, Panel = Of(Button("s", Save) with { Live = live }) }, _clock.UtcNow, new DeskServices(Obs: _client));

    private void Pass(double seconds)
    {
        _clock.NowUs += (long)(seconds * 1_000_000);
        _clock.UtcNow += TimeSpan.FromSeconds(seconds);
    }

    /// <summary>ボタンに出ている物: 点いているか、値(無ければ null)、次に変わるまで。</summary>
    private static (bool Lit, string? Text, TimeSpan? Next) Of1(LiveSnapshot l) => (l.States["s"], l.Values.GetValueOrDefault("s"), l.Next);

    [Fact]
    public async Task 書き終えると_5_秒だけ点き_最後の時刻と数を出す()
    {
        Assert.Equal((false, null, null), Of1(Live())); // まだ 1 本も無ければ、今までと同じ見た目

        await Saved();
        Assert.Equal((true, "23:41 保存・1 本", TimeSpan.FromSeconds(5)), Of1(Live()));
        Assert.Equal("23:41 · 1 saved", Live("en").Values["s"]);
        Pass(4.9);
        Assert.Equal((true, "23:41 保存・1 本", TimeSpan.FromMilliseconds(100)), Of1(Live()));
        Pass(0.1);
        Assert.Equal((false, "23:41 保存・1 本", null), Of1(Live())); // 消えても、値は残る

        Pass(60);
        await Saved();
        Pass(3);
        await Saved(); // 点いている間の 2 本目は、そこからまた 5 秒
        Pass(4.5);
        Assert.Equal((true, "23:42 保存・3 本", TimeSpan.FromMilliseconds(500)), Of1(Live()));
    }

    [Fact]
    public async Task PC_の時計を直しても_5_秒で消える()
    {
        await Saved();
        _clock.UtcNow += TimeSpan.FromHours(-3);
        Pass(5);
        Assert.False(Live().States["s"]);
        Assert.Equal("23:41 保存・1 本", Live().Values["s"]);
    }

    [Fact]
    public async Task リプレイが新しく始まったら_0_から数え直し_止めただけなら残す()
    {
        await Saved();
        await Saved();
        await Told(() => _obs.TellOutput("ReplayBuffer", "STOPPING", false));
        await Told(() => _obs.TellOutput("ReplayBuffer", "STOPPED", false));
        await Told(() => _obs.TellOutput("ReplayBuffer", "STARTING", false));
        await Told(() => _obs.TellOutput("Record", "STARTED", true)); // 録画の始まりは別の物
        Assert.Equal("23:41 保存・2 本", Live().Values["s"]);

        await Told(() => _obs.TellOutput("ReplayBuffer", "STARTED", true));
        Assert.Equal((false, null, null), Of1(Live()));
        await Saved();
        Assert.Equal("23:41 保存・1 本", Live().Values["s"]);
    }

    [Fact]
    public async Task 切れても値は残って点かず_つなぎ直すと続きから数える()
    {
        await Saved();
        await Saved();
        _obs.Online = false;
        await Told(() => _obs.Drop());
        await Until(() => _delay.Waiting(ObsClient.Retry) == 1);
        Assert.Equal((false, "23:41 保存・2 本", null), Of1(Live()));

        _obs.Online = true;
        await Told(() => _delay.Fire(ObsClient.Retry));
        Assert.Equal(ObsLink.Connected, _client.Status.Link);
        await Saved();
        Assert.Equal("23:41 保存・3 本", Live().Values["s"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OBS_を開き直して_つながる前にリプレイが始まっていても_1_本目から数える(bool stopped)
    {
        await Saved();
        await Saved();
        if (stopped)
        {
            await Told(() => _obs.TellOutput("ReplayBuffer", "STOPPING", false));
            await Told(() => _obs.TellOutput("ReplayBuffer", "STOPPED", false));
        }

        _obs.Online = false;
        await Told(() => _obs.Tell("ExitStarted", new JsonObject()));
        await Until(() => _delay.Waiting(ObsClient.Retry) == 1);
        Assert.Equal("23:41 保存・2 本", Live().Values["s"]); // 閉じている間は残る

        Pass(20 * 3600); // 次の日。始まった知らせは、つながる前だったので来ない
        _obs.Online = true;
        await Told(() => _delay.Fire(ObsClient.Retry));
        Assert.Equal(ObsLink.Connected, _client.Status.Link);
        await Saved();
        Assert.Equal("19:41 保存・1 本", Live().Values["s"]);
        await Saved();
        Assert.Equal("19:41 保存・2 本", Live().Values["s"]);
    }

    [Fact]
    public async Task 値や状態を選んであるボタンは_選んだ物が先()
    {
        await Saved();
        var clock = Live(live: "clock");
        Assert.Equal(("23:41", true, TimeSpan.FromSeconds(5)), (clock.Values["s"], clock.States["s"], clock.Next)); // 値は時計、点くのは残った印
        var running = Live(live: "running:game.exe");
        Assert.False(running.States["s"]); // 状態を選んであれば、点くのもそちら
        Assert.Empty(running.Values);
    }

    [Fact]
    public async Task ほかの_OBS_のボタンには出ない()
    {
        await Saved();
        foreach (var command in ObsAction.Commands.Where(c => c != "replaySave"))
        {
            Assert.Null(_client.Look(new ObsAction { Command = command, Name = "Game" }).Saved);
        }
    }

    [Fact]
    public async Task 保存先のパスは読まず_どこにも出さない()
    {
        await Saved();
        await Saved(new JsonObject());
        await Saved(new JsonObject { ["savedReplayPath"] = 5 });
        await Told(() => _obs.Raw("""{"op":5,"d":{"eventType":"ReplayBufferSaved"}}""")); // 中身が無くても数える(中身を見ていない)
        var live = Live();
        Assert.Equal("23:41 保存・4 本", live.Values["s"]);

        string[] logs;
        lock (_logs)
        {
            logs = [.. _logs];
        }

        Assert.Equal(["obs connected"], logs);
        Assert.DoesNotContain(Mark, JsonSerializer.Serialize(_client.Status) + JsonSerializer.Serialize(live) + _client.Look(Save), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 頼んで残った時も_知らせで点く()
    {
        Assert.Null(await _client.PressAsync(Save).WaitAsync(TimeSpan.FromSeconds(10)));
        await Until(() => Live().States["s"]); // 偽の OBS は、頼まれた少し後に書き終える
        Assert.Equal("23:41 保存・1 本", Live().Values["s"]);

        _obs["ReplayBuffer"] = false;
        Assert.Equal("launch_failed", await _client.PressAsync(Save).WaitAsync(TimeSpan.FromSeconds(10))); // 止まっている間は残らない
        Assert.Equal("23:41 保存・1 本", Live().Values["s"]);
    }
}
