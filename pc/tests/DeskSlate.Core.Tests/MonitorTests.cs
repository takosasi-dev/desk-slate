// 監視: 状態の移り変わりを docs/test-vectors/monitors.json で(AC-22)、登録の判定を MonitorRules と DashRules で(AC-23 の登録の部分)、
// 見回り(0〜5 秒のずらし・intervalSec・同時に 4 つまで・判定に落ちる対象を見ない)と DashAlert・復帰の 30 秒を偽の監視と偽の時計で確かめる。
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public sealed class MonitorTests
{
    private static JsonElement Vectors()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "test-vectors", "monitors.json")));
        return doc.RootElement.Clone();
    }

    public static TheoryData<string> CaseNames()
    {
        var data = new TheoryData<string>();
        foreach (var c in Vectors().GetProperty("cases").EnumerateArray())
        {
            data.Add(c.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void 表のとおりに移る(string name)
    {
        var c = Vectors().GetProperty("cases").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        var m = new MonitorMachine(DashRig.Tcp("m1", "サーバ", failThreshold: c.GetProperty("failThreshold").GetInt32()));
        var t0 = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset? since = null;
        var i = 0;
        foreach (var step in c.GetProperty("steps").EnumerateArray())
        {
            var now = t0.AddSeconds(i++);
            var result = step.GetProperty("result").GetString()!;
            var alert = m.Record(result == "ok" ? new ProbeResult(true) : new ProbeResult(false, result), now);
            if (step.GetProperty("changed").GetBoolean())
            {
                since = now;
            }

            Assert.Equal(step.GetProperty("state").GetString(), m.State);
            Assert.Equal(step.GetProperty("alert").GetString(), alert);
            Assert.Equal(since, m.Since);
            var tile = new TileBuilder().Build(DashRig.T("t", "monitor", monitorId: "m1"), Inputs([m.Status]));
            Assert.Equal(step.GetProperty("tile").GetString(), tile.Text);
            Assert.Equal(m.State, tile.State);
        }
    }

    [Fact]
    public void 表は不明から正常と異常と戻りを全部持つ()
    {
        var states = Vectors().GetProperty("cases").EnumerateArray().SelectMany(c => c.GetProperty("steps").EnumerateArray()).Select(s => s.GetProperty("state").GetString()).ToHashSet();
        Assert.Equal(["bad", "ok", "unknown"], states.Order());
    }

    private static DashInputs Inputs(IReadOnlyList<MonitorStatus> monitors) =>
        new(null, new Dictionary<string, DiskSample>(), new SensorStatus("disabled", new Dictionary<string, double>()), false, monitors, new QuakeStatus(false, false, [], null));

    [Fact]
    public void 直近は60回まで_古い順()
    {
        var m = new MonitorMachine(DashRig.Tcp("m1", "サーバ"));
        for (var i = 0; i < 70; i++)
        {
            m.Record(new ProbeResult(i % 2 == 0), DateTimeOffset.UnixEpoch);
        }

        Assert.Equal(60, m.Status.Recent.Count);
        Assert.True(m.Status.Recent[0]); // 10 回目(i = 10)は成功
        Assert.False(m.Status.Recent[^1]);
    }

    [Fact]
    public void Reset_で不明に戻り_直近は残る()
    {
        var m = new MonitorMachine(DashRig.Tcp("m1", "サーバ", failThreshold: 1));
        m.Record(new ProbeResult(false, "timeout"), DateTimeOffset.UnixEpoch);
        m.Reset();
        Assert.Equal(("unknown", (DateTimeOffset?)null, (string?)null, 1), (m.State, m.Since, m.LastReason, m.Epoch));
        Assert.Single(m.Status.Recent);
        Assert.Null(m.Record(new ProbeResult(true), DateTimeOffset.UnixEpoch)); // 不明から正常は知らせない
    }

    public static TheoryData<MonitorDef, string?> RuleCases() => new()
    {
        { DashRig.Tcp("a", "a"), null },
        { new MonitorDef { Type = "smtp", Host = "h" }, "bad_type" },
        { new MonitorDef { Type = "tcp", Host = " ", Port = 22 }, "empty_host" },
        { new MonitorDef { Type = "tcp", Host = "h" }, "bad_port" },
        { new MonitorDef { Type = "tcp", Host = "h", Port = 70000 }, "bad_port" },
        { new MonitorDef { Type = "http", Url = "https://example.com/health" }, null },
        { new MonitorDef { Type = "http", Url = "HTTP://example.com/" }, null },
        { new MonitorDef { Type = "http", Url = "https://user:pass@example.com/" }, "url_userinfo" },
        { new MonitorDef { Type = "http", Url = "http://user@example.com/" }, "url_userinfo" },
        { new MonitorDef { Type = "http", Url = "ftp://example.com/" }, "url_scheme" },
        { new MonitorDef { Type = "http", Url = "file:///C:/a.txt" }, "url_scheme" },
        { new MonitorDef { Type = "http", Url = "example.com" }, "url_scheme" },
        { new MonitorDef { Type = "http", Url = "http://" }, "url_scheme" },
        { new MonitorDef { Type = "http" }, "url_scheme" },
        { new MonitorDef { Type = "ping", Host = "192.168.1.1" }, null },
        { new MonitorDef { Type = "ping" }, "empty_host" },
        { new MonitorDef { Type = "file", Path = @"D:\sync\heartbeat.txt", MaxAgeSec = 180 }, null },
        { new MonitorDef { Type = "file", MaxAgeSec = 180 }, "empty_path" },
        { new MonitorDef { Type = "file", Path = @"D:\a.txt" }, "bad_max_age" },
        { new MonitorDef { Type = "file", Path = @"D:\a.txt", MaxAgeSec = 5 }, "bad_max_age" },
        { DashRig.Tcp("a", "a", intervalSec: 9), "bad_interval" },
        { DashRig.Tcp("a", "a", intervalSec: 3601), "bad_interval" },
        { DashRig.Tcp("a", "a") with { TimeoutMs = 499 }, "bad_timeout" },
        { DashRig.Tcp("a", "a") with { TimeoutMs = 30001 }, "bad_timeout" },
        { DashRig.Tcp("a", "a", failThreshold: 0), "bad_threshold" },
        { DashRig.Tcp("a", "a", failThreshold: 11), "bad_threshold" },
    };

    [Theory]
    [MemberData(nameof(RuleCases))]
    public void 登録できるかを符号で返す(MonitorDef def, string? expected) => Assert.Equal(expected, MonitorRules.Check(def));

    [Fact]
    public void 二十件より多くは足せないが_今ある物の編集はできる()
    {
        var all = Enumerable.Range(0, 20).Select(i => DashRig.Tcp($"m{i}", $"m{i}")).ToList();
        Assert.Equal("too_many", MonitorRules.Check(DashRig.Tcp("new", "new"), all));
        Assert.Null(MonitorRules.Check(all[3] with { Port = 23 }, all));
        Assert.Null(MonitorRules.Check(DashRig.Tcp("new", "new"), all[..19]));
    }

    [Fact]
    public void ダッシュボードの判定()
    {
        var ok = DashRig.With(DashRig.T("a", "cpu"), DashRig.T("b", "quakeBanner")).Dashboard;
        Assert.Empty(DashRules.Check(ok));
        Assert.Equal(["unknown_kind"], DashRules.Check(DashRig.With(DashRig.T("a", "weather")).Dashboard));
        var tiles = Enumerable.Range(0, 25).Select(i => DashRig.T($"t{i}", "clock")).ToList();
        var page = new DashPageDef { Id = "p", Tiles = tiles };
        var big = new Dashboard { Pages = Enumerable.Repeat(page, 11).ToList() };
        var errors = DashRules.Check(big);
        Assert.Equal("too_many_pages", errors[0]);
        Assert.Equal(11, errors.Count(e => e == "too_many_tiles"));
        Assert.False(DashRules.CanAddPage(big with { Pages = big.Pages.Take(10).ToList() }));
        Assert.True(DashRules.CanAddPage(ok));
        Assert.False(DashRules.CanAddTile(page with { Tiles = tiles.Take(24).ToList() }));
        Assert.True(DashRules.CanAddTile(page with { Tiles = tiles.Take(23).ToList() }));
    }

    // ---- 見回り ----

    [Fact]
    public void 起動の直後はずらして始め_intervalSec_ごとに見る()
    {
        using var rig = new DashRig(new Settings { Monitors = [DashRig.Tcp("a", "A", intervalSec: 10), DashRig.Tcp("b", "B", intervalSec: 10)] });
        rig.Jitter.Enqueue(TimeSpan.Zero);
        rig.Jitter.Enqueue(TimeSpan.FromSeconds(3));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(["A"], rig.Probes.Checked);

        rig.Clock.Advance(TimeSpan.FromSeconds(2));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(["A"], rig.Probes.Checked);

        rig.Clock.Advance(TimeSpan.FromSeconds(1));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(["A", "B"], rig.Probes.Checked);

        rig.Clock.Advance(TimeSpan.FromSeconds(7));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(["A", "B", "A"], rig.Probes.Checked);
        Assert.All(rig.Service.Monitors, m => Assert.Equal("ok", m.State));
    }

    [Fact]
    public async Task 同時に見るのは4つまで()
    {
        using var rig = new DashRig(new Settings { Monitors = Enumerable.Range(0, 6).Select(i => DashRig.Tcp($"m{i}", $"M{i}")).ToList() });
        rig.Probes.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Service.MonitorTick(CancellationToken.None);
        await Task.Delay(100);
        Assert.Equal(4, rig.Probes.Checked.Count);

        rig.Service.MonitorTick(CancellationToken.None); // 見ている途中の対象は重ねて見ない
        rig.Probes.Gate.SetResult();
        for (var i = 0; i < 50 && rig.Service.Monitors.Any(m => m.State != "ok"); i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(6, rig.Probes.Checked.Count);
        Assert.Equal(4, rig.Probes.MaxConcurrent);
    }

    [Fact]
    public void 判定に落ちる対象と21件目からは見ない()
    {
        var monitors = Enumerable.Range(0, 21).Select(i => DashRig.Tcp($"m{i}", $"M{i}")).ToList();
        monitors[0] = monitors[0] with { Host = "" };
        using var rig = new DashRig(new Settings { Monitors = monitors });
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(19, rig.Probes.Checked.Count);
        Assert.DoesNotContain("M0", rig.Probes.Checked);
        Assert.DoesNotContain("M20", rig.Probes.Checked);
        Assert.Equal("unknown", rig.Service.Monitors[0].State);
    }

    [Fact]
    public void 状態が変わった時だけ知らせ_タイルの_ID_を付ける_タイルが無ければ空()
    {
        var settings = DashRig.With(DashRig.T("cpu", "cpu"), DashRig.T("tile-b", "monitor", monitorId: "b")) with
        {
            Monitors = [DashRig.Tcp("a", "A", intervalSec: 10, failThreshold: 1), DashRig.Tcp("b", "B", intervalSec: 10, failThreshold: 1)],
        };
        using var rig = new DashRig(settings);
        rig.Service.MonitorTick(CancellationToken.None); // 不明 → 正常は知らせない
        Assert.Empty(rig.Alerts);

        rig.Probes.Results["A"] = new(false, "refused");
        rig.Probes.Results["B"] = new(false, "timeout");
        rig.Clock.Advance(TimeSpan.FromSeconds(10));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(
            [new DashAlertMsg("", "monitor", "A が異常になりました(refused)"), new DashAlertMsg("tile-b", "monitor", "B が異常になりました(timeout)")],
            rig.Alerts.OrderBy(a => a.Text));
        Assert.Equal(new DashTileData("bad", Text: "異常\ntimeout", Since: TileBuilder.Iso(rig.Clock.UtcNow)), rig.Tile("tile-b"));

        rig.Clock.Advance(TimeSpan.FromSeconds(10));
        rig.Service.MonitorTick(CancellationToken.None); // 異常のまま
        Assert.Equal(2, rig.Alerts.Count);
        Assert.Equal([true, false, false], rig.Service.Monitors[1].Recent);
    }

    [Fact]
    public void PC_の表示が英語なら_監視の知らせも英語()
    {
        using var rig = new DashRig(new Settings { Monitors = [DashRig.Tcp("a", "NAS", intervalSec: 10, failThreshold: 1)] }, english: true);
        rig.Probes.Results["NAS"] = new(false, "timeout");
        rig.Service.MonitorTick(CancellationToken.None);
        rig.Probes.Results["NAS"] = new(true);
        rig.Clock.Advance(TimeSpan.FromSeconds(10));
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal(["NAS is down (timeout)", "NAS is back up"], rig.Alerts.Select(x => x.Text));
    }

    [Fact]
    public void 復帰で不明に戻ってすぐ見直し_30秒は知らせない()
    {
        using var rig = new DashRig(new Settings { Monitors = [DashRig.Tcp("a", "A", intervalSec: 60, failThreshold: 1)] });
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal("ok", rig.Service.Monitors[0].State);

        rig.Probes.Results["A"] = new(false, "timeout");
        rig.Clock.Advance(TimeSpan.FromSeconds(5));
        rig.Service.OnResume();
        Assert.Equal("unknown", rig.Service.Monitors[0].State);
        rig.Service.MonitorTick(CancellationToken.None); // intervalSec を待たずに見直す
        Assert.Equal(2, rig.Probes.Checked.Count);
        Assert.Equal("bad", rig.Service.Monitors[0].State);
        Assert.Empty(rig.Alerts);
        Assert.Contains(rig.Logs, l => l.Contains("復帰の直後", StringComparison.Ordinal));

        rig.Probes.Results["A"] = new(true);
        rig.Clock.Advance(TimeSpan.FromSeconds(60));
        rig.Service.MonitorTick(CancellationToken.None); // 30 秒を過ぎたら知らせる
        Assert.Equal(["A が正常に戻りました"], rig.Alerts.Select(a => a.Text));
    }

    [Fact]
    public void 設定を変えた対象は不明から_消した対象は一覧から消える()
    {
        using var rig = new DashRig(new Settings { Monitors = [DashRig.Tcp("a", "A"), DashRig.Tcp("b", "B")] });
        rig.Service.MonitorTick(CancellationToken.None);
        rig.Settings = rig.Settings with { Monitors = [DashRig.Tcp("a", "A") with { Port = 22 }] };
        Assert.Equal("unknown", Assert.Single(rig.Service.Monitors).State);
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Equal("ok", Assert.Single(rig.Service.Monitors).State);
    }

    [Fact]
    public void ログに宛先を出さない()
    {
        var http = new MonitorDef { Id = "h", Name = "サイト", Type = "http", Url = "https://example.com/?token=abc", IntervalSec = 10, FailThreshold = 1 };
        using var rig = new DashRig(new Settings { Monitors = [http] });
        rig.Probes.Results["サイト"] = new(false, "status 503");
        rig.Service.MonitorTick(CancellationToken.None);
        Assert.Contains(rig.Logs, l => l.Contains("status 503", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Logs, l => l.Contains("token=abc", StringComparison.Ordinal) || l.Contains("example.com", StringComparison.Ordinal));
    }
}
