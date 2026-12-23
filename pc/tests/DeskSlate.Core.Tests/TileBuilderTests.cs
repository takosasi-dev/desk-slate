// TileBuilder: §9.8 のしきい値(AC-19: CPU 95 % が 10 秒で warn・9 秒では ok、ディスクの空き 4 % で bad)と、契約で決めた値と文の形、取れない値の unavailable。
// DashboardService を通した取る間隔(battery 10 秒・disk 30 秒)と、ダッシュボードがオフの間は取らないことも見る。
namespace DeskSlate.Core.Tests;

public sealed class TileBuilderTests
{
    private static readonly IReadOnlyDictionary<string, double> None = new Dictionary<string, double>();

    private static DashInputs In(MetricsSample? m = null, Dictionary<string, DiskSample>? disks = null, SensorStatus? sensors = null, bool waiting = false, QuakeStatus? quake = null) =>
        new(m, disks ?? [], sensors ?? new("disabled", None), waiting, [], quake ?? new(false, false, [], null));

    private static MetricsSample M(double? cpu = 10, double? used = 8, double? total = 16, double? gpu = 5, double? up = 1_200_000, double? down = 3_400_000, double? battery = 80, bool? charging = true) =>
        new(cpu, used, total, gpu, up, down, battery, charging);

    [Fact]
    public void CPU_95パーセントが10秒続くと_warn_9秒では_ok()
    {
        var b = new TileBuilder();
        var cpu = DashRig.T("c", "cpu");
        for (var s = 0; s <= 9; s++)
        {
            b.ObserveCpu(95, s * 1_000_000L);
        }

        Assert.Equal(new DashTileData("ok", 95), b.Build(cpu, In(M(cpu: 95))));
        b.ObserveCpu(95, 10_000_000);
        Assert.Equal(new DashTileData("warn", 95), b.Build(cpu, In(M(cpu: 95))));

        b.ObserveCpu(50, 11_000_000); // 下がったら戻る
        Assert.Equal("ok", b.Build(cpu, In(M(cpu: 50))).State);
    }

    [Fact]
    public void CPU_の続きは途中の低い値と取れない値で切れる()
    {
        var b = new TileBuilder();
        double?[] values = [95, 95, 95, 80, 95, 95, 95, 95, 95, 95, 95, 95, 95, null, 95];
        for (var s = 0; s < values.Length; s++)
        {
            b.ObserveCpu(values[s], s * 1_000_000L);
        }

        Assert.False(b.CpuHigh(90)); // 最後の続きは 1 秒だけ
        for (var s = 15; s <= 24; s++)
        {
            b.ObserveCpu(95, s * 1_000_000L);
        }

        Assert.True(b.CpuHigh(90));
        Assert.False(b.CpuHigh(96));
        Assert.Equal("warn", b.Build(DashRig.T("c", "cpu", warnAt: 94), In(M(cpu: 95))).State);
    }

    [Theory]
    [InlineData(4, 100, "bad", "4.0 GB 空き")]
    [InlineData(5, 100, "warn", "5.0 GB 空き")]
    [InlineData(9.9, 100, "warn", "9.9 GB 空き")]
    [InlineData(10, 100, "ok", "10 GB 空き")]
    [InlineData(120.4, 500, "ok", "120 GB 空き")]
    public void ディスクの空きのしきい値と文(double free, double total, string state, string text)
    {
        var t = new TileBuilder().Build(DashRig.T("d", "disk", drive: "C:"), In(disks: new() { ["C:"] = new("C:", free, total) }));
        Assert.Equal(state, t.State);
        Assert.Equal(text, t.Text);
        Assert.Equal(Math.Round(free / total * 100, 1), t.Value);
    }

    [Fact]
    public void ディスクの取れない場合()
    {
        var b = new TileBuilder();
        Assert.Equal(new DashTileData("unavailable", Text: "ドライブが指定されていません"), b.Build(DashRig.T("d", "disk"), In()));
        Assert.Equal("unknown", b.Build(DashRig.T("d", "disk", drive: "Z:"), In()).State); // まだ取っていない
        Assert.Equal(new DashTileData("unavailable", Text: "取得できません"), b.Build(DashRig.T("d", "disk", drive: "Z:"), In(disks: new() { ["Z:"] = new("Z:", null, null) })));
    }

    [Fact]
    public void メモリは_GB_の文と_90パーセントで_warn()
    {
        var b = new TileBuilder();
        Assert.Equal(new DashTileData("ok", 38.4, "12.3 / 32.0 GB"), b.Build(DashRig.T("m", "memory"), In(M(used: 12.3, total: 32))));
        Assert.Equal(new DashTileData("warn", 93.8, "15.0 / 16.0 GB"), b.Build(DashRig.T("m", "memory"), In(M(used: 15, total: 16))));
        Assert.Equal("ok", b.Build(DashRig.T("m", "memory"), In(M(used: 14, total: 16))).State); // 87.5 %
        Assert.Equal("unavailable", b.Build(DashRig.T("m", "memory"), In(M(used: null))).State);
    }

    [Fact]
    public void ネット_GPU_バッテリー_時計の形()
    {
        var b = new TileBuilder();
        Assert.Equal(new DashTileData("ok", Text: "↑ 1.2 MB/s ↓ 3.4 MB/s"), b.Build(DashRig.T("n", "net"), In(M())));
        Assert.Equal("↑ 0.5 KB/s ↓ 999.9 KB/s", b.Build(DashRig.T("n", "net"), In(M(up: 512, down: 999_900))).Text);
        Assert.Equal(new DashTileData("ok", 5), b.Build(DashRig.T("g", "gpu"), In(M())));
        Assert.Equal(new DashTileData("unavailable", Text: "取得できません"), b.Build(DashRig.T("g", "gpu"), In(M(gpu: null))));
        Assert.Equal(new DashTileData("ok", 80, "充電中"), b.Build(DashRig.T("b", "battery"), In(M())));
        Assert.Equal("電池で動作中", b.Build(DashRig.T("b", "battery"), In(M(charging: false))).Text);
        Assert.Equal(new DashTileData("unavailable", Text: "バッテリーがありません"), b.Build(DashRig.T("b", "battery"), In(M(battery: null))));
        Assert.Equal(new DashTileData("ok"), b.Build(DashRig.T("k", "clock"), In()));
        Assert.Equal("unavailable", b.Build(DashRig.T("x", "cpu"), In()).State); // まだ 1 回も取っていない
    }

    [Fact]
    public void 温度とファン()
    {
        var b = new TileBuilder();
        var ok = new SensorStatus("ok", new Dictionary<string, double> { ["cpuTemp"] = 52.04, ["gpuTemp"] = 85, ["fan:1"] = 820 });
        Assert.Equal(new DashTileData("ok", 52.0), b.Build(DashRig.T("t", "cpuTemp"), In(sensors: ok)));
        Assert.Equal(new DashTileData("warn", 85), b.Build(DashRig.T("t", "gpuTemp"), In(sensors: ok)));
        Assert.Equal("ok", b.Build(DashRig.T("t", "gpuTemp", warnAt: 90), In(sensors: ok)).State);
        Assert.Equal(new DashTileData("ok", 820), b.Build(DashRig.T("f", "fan", fan: "fan:1"), In(sensors: ok)));
        Assert.Equal(new DashTileData("unavailable", Text: "センサーが見つかりません"), b.Build(DashRig.T("f", "fan", fan: "fan:2"), In(sensors: ok)));
        Assert.Equal(new DashTileData("unavailable", Text: "ファンが指定されていません"), b.Build(DashRig.T("f", "fan"), In(sensors: ok)));
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), b.Build(DashRig.T("t", "cpuTemp"), In()));
        Assert.Equal(new DashTileData("unavailable", Text: "起動していません"), b.Build(DashRig.T("t", "cpuTemp"), In(sensors: new("not_running", None))));
        Assert.Equal(new DashTileData("unavailable", Text: "ドライバ(PawnIO)が入っていません"), b.Build(DashRig.T("t", "cpuTemp"), In(sensors: new("driver_missing", None))));
        Assert.Equal(new DashTileData("unknown"), b.Build(DashRig.T("t", "cpuTemp"), In(sensors: new("ok", None), waiting: true)));
    }

    [Fact]
    public void 監視の対象が無いタイルと知らない種類()
    {
        var b = new TileBuilder();
        Assert.Equal(new DashTileData("unavailable", Text: "監視の対象がありません"), b.Build(DashRig.T("m", "monitor", monitorId: "gone"), In()));
        Assert.Equal("unavailable", b.Build(DashRig.T("w", "weather"), In()).State);
    }

    [Fact]
    public void 地震の一覧と帯の文()
    {
        var b = new TileBuilder();
        var t = new DateTimeOffset(2026, 11, 25, 21, 4, 0, TimeSpan.FromHours(9));
        QuakeItem[] items = [new("1", t, "宮古島近海", 4.0, 10), new("2", null, null, null, null), new("3", t.ToUniversalTime(), "石川県能登地方", 7.6, 70)];
        var list = b.Build(DashRig.T("q", "quakeList"), In(quake: new(true, true, items, null)));
        Assert.Equal(new DashTileData("ok", Text: "11/25 21:04 宮古島近海 M4.0 最大震度 1\n— — M— 最大震度 —\n11/25 21:04 石川県能登地方 M7.6 最大震度 7"), list);
        Assert.Equal(new DashTileData("ok", Text: "地震情報はまだありません"), b.Build(DashRig.T("q", "quakeList"), In(quake: new(true, true, [], null))));
        Assert.Equal(new DashTileData("unavailable", Text: "受信できていません"), b.Build(DashRig.T("q", "quakeList"), In(quake: new(true, false, items, null))));
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), b.Build(DashRig.T("q", "quakeList"), In()));

        var until = t.AddMinutes(3);
        Assert.Equal(new DashTileData("ok"), b.Build(DashRig.T("w", "quakeBanner"), In(quake: new(true, true, [], null))));
        Assert.Equal(new DashTileData("bad", Text: "緊急地震速報(警報) 21:04 宗谷地方北部 参考の情報です"),
            b.Build(DashRig.T("w", "quakeBanner"), In(quake: new(true, true, [], new(t, "宗谷地方北部", false, until)))));
        Assert.Equal("緊急地震速報(警報) 21:04 参考の情報です", TileBuilder.BannerText(new(t, null, false, until)));
        Assert.Equal("緊急地震速報(警報)は取り消されました", TileBuilder.BannerText(new(t, "宗谷地方北部", true, until)));
    }

    /// <summary>
    /// 英語の表示なら、値に添える文と出せない理由は英語。日本語のまま残すのは、地震の行と緊急地震速報の帯だけ(地名が日本語で届き、端末がこの形を読み分ける)。
    /// </summary>
    [Fact]
    public void 英語の表示なら文に日本語を混ぜない()
    {
        var b = new TileBuilder();
        var t = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        MonitorStatus[] monitors = [new("ok", "a", "ok", t, null, []), new("bad", "b", "bad", t, "timeout", []), new("new", "c", "unknown", null, null, [])];
        var disks = new Dictionary<string, DiskSample> { ["C:"] = new("C:", 120, 500), ["E:"] = new("E:", null, null) };
        var full = In(M(), disks) with { Monitors = monitors, English = true };
        DashInputs[] all =
        [
            full,
            full with { Metrics = M(charging: false), Sensors = new("not_running", None), Quake = new(true, true, [], null), MediaEnabled = false },
            full with { Metrics = null, Sensors = new("driver_missing", None), Quake = new(true, false, [], null) },
            full with { Sensors = new("ok", None) },
        ];
        DashTileDef[] tiles =
        [
            .. DashLimits.Kinds.Select(k => DashRig.T(k, k)),
            DashRig.T("d1", "disk", drive: "C:"), DashRig.T("d2", "disk", drive: "E:"), DashRig.T("f", "fan", fan: "fan:1"), DashRig.T("w", "weather"),
            .. monitors.Select(m => DashRig.T("m-" + m.Id, "monitor", monitorId: m.Id)),
        ];

        var texts = all.SelectMany(x => tiles.Select(tile => (tile.Id, b.Build(tile, x).Text))).Where(x => x.Text is not null).Distinct().ToList();
        Assert.All(texts, x => Assert.DoesNotContain(x.Text!, c => c is (>= '\u3000' and <= '\u9FFF') or (>= '\uFF00' and <= '\uFFEF')));

        // 日本語の表示と同じ所に同じ数だけ出る(英語にしたつもりで文が消えていない)
        var japanese = all.Select(x => x with { English = false }).SelectMany(x => tiles.Select(tile => (tile.Id, b.Build(tile, x).Text))).Where(x => x.Text is not null).Distinct().Count();
        Assert.Equal(japanese, texts.Count);
        Assert.Contains(("d1", "120 GB free"), texts);
        Assert.Contains(("m-bad", "Down\ntimeout"), texts);

        QuakeItem[] quakes = [new("1", t, "宮古島近海", 4.0, 45)];
        Assert.Equal("12/22 18:00 宮古島近海 M4.0 最大震度 5弱", b.Build(DashRig.T("q", "quakeList"), full with { Quake = new(true, true, quakes, null) }).Text);
    }

    [Theory]
    [InlineData(10, "1")]
    [InlineData(45, "5弱")]
    [InlineData(50, "5強")]
    [InlineData(55, "6弱")]
    [InlineData(60, "6強")]
    [InlineData(70, "7")]
    [InlineData(46, "—")]
    [InlineData(-1, "—")]
    public void 震度の文字(int scale, string text) => Assert.Equal(text, TileBuilder.ScaleText(scale));

    [Fact]
    public void バッテリーは10秒_ディスクは30秒ごとに取り_足したドライブはすぐ取る()
    {
        using var rig = new DashRig(DashRig.With(DashRig.T("b", "battery"), DashRig.T("d", "disk", drive: "C:")));
        rig.Service.SampleMetrics(); // 0 秒
        Assert.Equal(80, rig.Tile("b").Value);
        Assert.Equal(["C:"], rig.Metrics.DiskReads);

        rig.Metrics.Sample = rig.Metrics.Sample with { BatteryPercent = 70 };
        for (var i = 1; i <= 9; i++)
        {
            rig.Service.SampleMetrics();
        }

        Assert.Equal(80, rig.Tile("b").Value);
        rig.Service.SampleMetrics(); // 10 秒
        Assert.Equal(70, rig.Tile("b").Value);

        rig.Settings = DashRig.With(DashRig.T("d", "disk", drive: "C:"), DashRig.T("e", "disk", drive: "D:"));
        rig.Service.SampleMetrics(); // 11 秒: D: は初めてなので取る
        Assert.Equal(["C:", "D:"], rig.Metrics.DiskReads);
        for (var i = 12; i <= 30; i++)
        {
            rig.Service.SampleMetrics();
        }

        Assert.Equal(["C:", "D:", "C:", "D:"], rig.Metrics.DiskReads);
        Assert.Equal(31, rig.Metrics.Reads);
    }

    [Fact]
    public async Task ダッシュボードがオフの間は基本の値を取らない()
    {
        using var rig = new DashRig(new Settings { Features = new Features { Dashboard = false } });
        using var cts = new CancellationTokenSource();
        var run = rig.Service.RunAsync(cts.Token);
        await Task.Delay(100);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, rig.Metrics.Reads);
        Assert.Empty(rig.Quake.Connects); // quakeEnabled は既定で偽
        Assert.Equal(0, rig.Sensors.Runs); // sensorHostEnabled も既定で偽
    }
}
