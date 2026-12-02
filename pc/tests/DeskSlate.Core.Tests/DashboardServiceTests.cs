// DashboardService のセンサーの見張り(AC-20 の本体側): 偽のパイプの 1 行で cpuTemp のタイルに 52.0、5 秒来なければ unavailable(起動していません)、
// 無効・ドライバが無い・最初の 1 行を待つ間。RunAsync で sensorHostEnabled の間だけパイプを読むことと、Snapshot と Layout の形も見る。
namespace DeskSlate.Core.Tests;

public sealed class DashboardServiceTests
{
    private static Settings Sensing(bool enabled = true) =>
        DashRig.With(DashRig.T("ct", "cpuTemp"), DashRig.T("gt", "gpuTemp"), DashRig.T("f1", "fan", fan: "fan:1")) with { SensorHostEnabled = enabled };

    [Fact]
    public void パイプの1行で温度を出し_5秒来なければ起動していないにする()
    {
        using var rig = new DashRig(Sensing());
        rig.Sensors.Send("ok", ("cpuTemp", 52.0), ("gpuTemp", 48.0), ("fan:1", 820));
        Assert.Equal(new DashTileData("ok", 52.0), rig.Tile("ct"));
        Assert.Equal(new DashTileData("ok", 820), rig.Tile("f1"));
        Assert.Equal("ok", rig.Service.Sensors.State);

        rig.Clock.Advance(TimeSpan.FromSeconds(4.9));
        Assert.Equal(52.0, rig.Tile("ct").Value);
        rig.Clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Equal(new DashTileData("unavailable", Text: "起動していません"), rig.Tile("ct"));
        Assert.Equal(new SensorStatus("not_running", new Dictionary<string, double>()).State, rig.Service.Sensors.State);
        Assert.Empty(rig.Service.Sensors.Values);

        rig.Sensors.Send("ok", ("cpuTemp", 60.5)); // また来たら戻る
        Assert.Equal(60.5, rig.Tile("ct").Value);
        Assert.Equal(new DashTileData("unavailable", Text: "センサーが見つかりません"), rig.Tile("gt"));
    }

    [Fact]
    public void 最初の1行を待つ間は確認中で_5秒で起動していないにする()
    {
        using var rig = new DashRig(Sensing());
        Assert.Equal(new DashTileData("unknown"), rig.Tile("ct"));
        Assert.Equal("ok", rig.Service.Sensors.State);
        rig.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("起動していません", rig.Tile("ct").Text);
        Assert.Equal("not_running", rig.Service.Sensors.State);
    }

    [Fact]
    public void 無効の間は行を受けても出さない_ドライバが無ければその理由()
    {
        using var rig = new DashRig(Sensing(enabled: false));
        rig.Sensors.Send("ok", ("cpuTemp", 52.0));
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), rig.Tile("ct"));
        Assert.Equal("disabled", rig.Service.Sensors.State);

        rig.Settings = Sensing();
        rig.Sensors.Send("missing");
        Assert.Equal(new DashTileData("unavailable", Text: "ドライバ(PawnIO)が入っていません"), rig.Tile("ct"));
        Assert.Equal("driver_missing", rig.Service.Sensors.State);
    }

    [Fact]
    public async Task 有効の間だけパイプを読み_無効にしたら止める()
    {
        using var rig = new DashRig(Sensing(enabled: false));
        using var cts = new CancellationTokenSource();
        var changed = 0;
        rig.Service.Changed += () => Interlocked.Increment(ref changed);
        var run = rig.Service.RunAsync(cts.Token);
        await Task.Delay(100);
        Assert.Equal(0, rig.Sensors.Runs);

        rig.Settings = Sensing();
        for (var i = 0; i < 100 && rig.Sensors.Runs == 0; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(1, rig.Sensors.Runs);
        rig.Sensors.Send("ok", ("cpuTemp", 52.0));
        Assert.Equal(52.0, rig.Tile("ct").Value);
        for (var i = 0; i < 100 && Volatile.Read(ref changed) == 0; i++)
        {
            await Task.Delay(20);
        }

        Assert.True(Volatile.Read(ref changed) > 0); // 無効 → 取得中で、P5 の文を描き直す合図(見回りの 1 回後)

        rig.Settings = Sensing(enabled: false);
        await Task.Delay(300); // 見直しの間隔(本物は 1 秒、偽は 1 ms)
        Assert.Equal("disabled", rig.Service.Sensors.State);
        Assert.Equal(1, rig.Sensors.Runs);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Snapshot_はすべてのページのタイルを持ち_Layout_は設定の並び()
    {
        var settings = new Settings
        {
            Dashboard = new Dashboard
            {
                Pages =
                [
                    new DashPageDef { Id = "p1", Name = "基本", Tiles = [DashRig.T("cpu", "cpu"), DashRig.T("clock", "clock")] },
                    new DashPageDef { Id = "p2", Name = "監視", Tiles = [DashRig.T("disk", "disk", drive: "C:") with { Unit = "%" }] },
                ],
            },
        };
        using var rig = new DashRig(settings);
        rig.Service.SampleMetrics();
        var snap = rig.Service.Snapshot();
        Assert.Equal(["clock", "cpu", "disk"], snap.Tiles.Keys.Order());
        Assert.Equal(TileBuilder.Iso(rig.Clock.UtcNow), snap.At);
        Assert.Equal(new DashTileData("ok", 10), snap.Tiles["cpu"]);
        Assert.Equal(new DashTileData("ok", 24, "120 GB 空き"), snap.Tiles["disk"]);

        var layout = rig.Service.Layout;
        Assert.Equal(["p1", "p2"], layout.Pages.Select(p => p.Id));
        Assert.Equal(new DashTile("disk", "disk", "disk", "%"), layout.Pages[1].Tiles[0]);
        Assert.DoesNotContain("C:", System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(layout)), StringComparison.Ordinal); // ドライブ名は送らない
    }

    [Fact]
    public void 基本の値の口が例外を投げても続け_ログは型名だけで1回()
    {
        using var rig = new DashRig(DashRig.With(DashRig.T("cpu", "cpu")));
        var throwing = new ThrowingMetrics();
        var svc = new DashboardService(() => rig.Settings, throwing, rig.Probes, rig.Sensors, rig.Quake, rig.Clock, rig.Logs.Add, quakeSandbox: true);
        svc.SampleMetrics();
        svc.SampleMetrics();
        Assert.Equal(["基本の値を取れない: InvalidOperationException"], rig.Logs);
        Assert.Equal(new DashTileData("unavailable", Text: "取得できません"), svc.Snapshot().Tiles["cpu"]);
    }

    private sealed class ThrowingMetrics : IMetricsSource
    {
        public MetricsSample Read() => throw new InvalidOperationException("秘密のパス C:\\x");

        public DiskSample ReadDisk(string drive) => throw new InvalidOperationException();
    }
}
