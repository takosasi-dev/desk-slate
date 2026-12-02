// DeskHub のダッシュボードの送り(FR-16・FR-19・FR-20・D-18・§10): つないだ直後に DashLayout、1 秒ごとに DashData、並びが変わったら DashLayout、
// 監視の Alert で DashAlert、警報の帯が出ている間につないだら DashAlert。機能「ダッシュボード」がオフの間は何も送らない。偽の口だけで、OS とネットに触らない。
using System.Threading.Channels;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubDashTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hubdash-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeProbes _probes = new();
    private readonly FakeQuakeSocket _quake = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _trace = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (DeskHub Hub, DashboardService Dash) Make(Settings settings)
    {
        var none = new NoRunners();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), none, none, new FakeKeys(), _clock, _ => { }, () => "notepad.exe");
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        var dash = new DashboardService(() => hub.Settings, new FakeMetrics(), _probes, new FakeSensors(), _quake, _clock, _ => { }, quakeSandbox: true,
            delay: (_, ct) => Task.Delay(1, ct), startJitter: () => TimeSpan.Zero);
        hub.Attach(new DeskServices(Dashboard: dash));
        return (hub, dash);
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, System.Text.Encoding.UTF8.GetString(payload.Span)));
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

    private static async Task WaitUntil(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    private static Settings Sample() =>
        DashRig.With(DashRig.T("cpu", "cpu"), DashRig.T("mon", "monitor", monitorId: "m1"), DashRig.T("banner", "quakeBanner")) with
        {
            Monitors = [DashRig.Tcp("m1", "サーバ", failThreshold: 1)],
        };

    [Fact]
    public async Task つないだ直後に並びを送り_1秒ごとに値の全量を送る()
    {
        var (hub, _) = Make(Sample());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.DashData).Count >= 2);
        ch.Writer.Complete();
        await run;

        var layout = MessageJson.Deserialize<DashLayoutMsg>(System.Text.Encoding.UTF8.GetBytes(Assert.Single(Sent(MessageType.DashLayout))));
        Assert.Equal(["cpu", "mon", "banner"], layout.Pages[0].Tiles.Select(t => t.Id));
        var data = MessageJson.Deserialize<DashDataMsg>(System.Text.Encoding.UTF8.GetBytes(Sent(MessageType.DashData)[0]));
        Assert.Equal(["banner", "cpu", "mon"], data.Tiles.Keys.Order());
        Assert.Equal(new DashTileData("unknown", Text: "不明"), data.Tiles["mon"]);
        Assert.Equal(MessageType.DashLayout, _sent.First(s => s.Type is MessageType.DashLayout or MessageType.DashData).Type);
        Assert.Contains("SENT DashLayout pages=1 tiles=3", _trace);
        Assert.Single(_trace, t => t.StartsWith("SENT DashData", StringComparison.Ordinal)); // 状態の数が変わらなければ 1 行だけ
    }

    [Fact]
    public async Task 機能がオフの間は並びも値も知らせも送らない_オンに戻すと並びから送る()
    {
        var (hub, dash) = Make(Sample() with { Features = new Features { Dashboard = false } });
        _probes.Results["サーバ"] = new(false, "refused");
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        dash.MonitorTick(CancellationToken.None); // 不明 → 異常で Alert が出る
        Assert.Equal("bad", dash.Monitors[0].State);
        await Task.Delay(1300);
        Assert.Empty(Sent(MessageType.DashLayout));
        Assert.Empty(Sent(MessageType.DashData));
        Assert.Empty(Sent(MessageType.DashAlert));

        await hub.UpdateAsync(s => s with { Features = s.Features with { Dashboard = true } });
        await WaitUntil(() => Sent(MessageType.DashData).Count >= 1);
        Assert.Single(Sent(MessageType.DashLayout));
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 監視が異常になったら_DashAlert_を送り_並びを変えたら送り直す()
    {
        var (hub, dash) = Make(Sample());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.DashLayout).Count == 1);

        _probes.Results["サーバ"] = new(false, "timeout");
        dash.MonitorTick(CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.DashAlert).Count == 1);
        Assert.Equal("""{"tileId":"mon","kind":"monitor","text":"サーバ が異常になりました(timeout)"}""", Sent(MessageType.DashAlert)[0]);
        Assert.Contains("SENT DashAlert kind=monitor", _trace);
        Assert.DoesNotContain(_trace, t => t.Contains("サーバ", StringComparison.Ordinal));

        await hub.UpdateAsync(s => s with { Dashboard = DashRig.With(DashRig.T("clock", "clock")).Dashboard });
        await WaitUntil(() => Sent(MessageType.DashLayout).Count == 2);
        Assert.Contains("\"clock\"", Sent(MessageType.DashLayout)[1], StringComparison.Ordinal);
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 警報の帯が出ている間につないだら知らせを出し_帯が過ぎていれば出さない()
    {
        var (hub, dash) = Make(Sample() with { QuakeEnabled = true });
        _quake.Script.Enqueue([P2pFixtures.Read("eew_prod_1.json")]);
        using var cts = new CancellationTokenSource();
        var running = dash.RunAsync(cts.Token);
        await WaitUntil(() => dash.Quake.Banner is not null);

        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.DashData).Count >= 1);
        ch.Writer.Complete();
        await run;
        Assert.Equal("""{"tileId":"banner","kind":"quake","text":"緊急地震速報(警報) 12:40 千島列島 参考の情報です"}""", Assert.Single(Sent(MessageType.DashAlert)));
        Assert.Contains("\"banner\":{\"state\":\"bad\"", Sent(MessageType.DashData)[0], StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromSeconds(180));
        lock (_sent)
        {
            _sent.Clear();
        }

        ch = Channel.CreateUnbounded<Frame>();
        run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.DashData).Count >= 1);
        ch.Writer.Complete();
        await run;
        Assert.Empty(Sent(MessageType.DashAlert));
        await cts.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task 部品が無ければ送らない()
    {
        var none = new NoRunners();
        var hub = new DeskHub(Sample(), new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), none, none, new FakeKeys(), _clock, _ => { }, () => null);
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Task.Delay(300);
        ch.Writer.Complete();
        await run;
        Assert.Empty(Sent(MessageType.DashLayout));
        Assert.Empty(Sent(MessageType.DashData));
    }
}
