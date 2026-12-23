// serve の Phase 6〜7 の偽の口: 決まった基本の値、ネットに出ない監視(名前に down を含む対象だけ失敗)、--sensors の 2 秒ごとの cpuTemp 52.0、--quake-file の行を流す地震。
// 本物の P2P地震情報にはつながない(地震の口を Core で持たない。--quake-file が無ければ、つなぐたびに失敗する)。--sample-dashboard の見本のページと監視もここ。
using DeskSlate.Core;

namespace DeskSlate.Probe;

internal sealed class ServeMetrics(bool wave) : IMetricsSource
{
    private readonly long _start = Environment.TickCount64;

    public MetricsSample Read()
    {
        if (!wave)
        {
            return new(23.0, 9.1, 32.0, 12.0, 1_200_000, 3_400_000, 80, true);
        }

        // 折れ線を見るための作り物: ゆっくりしたうねりに細かい揺れと、ときどきの山を重ねる
        var t = (Environment.TickCount64 - _start) / 1000.0;
        var peak = t % 97 < 6 ? 45 : 0;
        return new(Math.Clamp(28 + (18 * Math.Sin(t / 130)) + (7 * Math.Sin(t / 5)) + peak, 0, 100), 9.1, 32.0, Math.Clamp(40 + (35 * Math.Sin(t / 210)) + (6 * Math.Sin(t / 3)), 0, 100),
            200_000 + (180_000 * Math.Sin(t / 11)), 2_600_000 + (2_400_000 * Math.Sin(t / 160)) + (peak * 60_000), 80, true);
    }

    public DiskSample ReadDisk(string drive) => drive.Equals("C:", StringComparison.OrdinalIgnoreCase) ? new(drive, 120, 500) : new(drive, null, null);
}

/// <summary>何にもつながず、名前に down を含む対象は refused、ほかは成功。RUN probe の 1 行を出す(宛先は出さない)。</summary>
internal sealed class ServeProbes(Action<string> output) : IProbeNet
{
    public Task<ProbeResult> CheckAsync(MonitorDef target, CancellationToken ct)
    {
        var ok = !target.Name.Contains("down", StringComparison.OrdinalIgnoreCase);
        output($"RUN probe {target.Type} {(ok ? "ok" : "refused")}");
        return Task.FromResult(ok ? new ProbeResult(true) : new ProbeResult(false, "refused"));
    }
}

/// <summary>emit が真なら 2 秒ごとに cpuTemp 52.0(wave なら 44〜60)の 1 行(driver ok)。偽なら何も来ない(SensorHost が起動していない)。</summary>
internal sealed class ServeSensors(bool emit, bool wave) : ISensorClient
{
    public event Action<SensorLine>? Line;

    public async Task RunAsync(CancellationToken ct)
    {
        while (emit)
        {
            Line?.Invoke(new SensorLine(DateTimeOffset.Now, "ok", new Dictionary<string, double> { ["cpuTemp"] = wave ? 52 + (8 * Math.Sin(Environment.TickCount64 / 90_000.0)) : 52.0 }));
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        }

        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
    }
}

/// <summary>file の 1 行を 1 件の報として、つないだ直後に順に流し、閉じずに待つ。file が無ければ、つなぐたびに失敗する。履歴は空。</summary>
internal sealed class ServeQuake(string? file) : IQuakeSocket
{
    public async Task RunAsync(Uri ws, Action opened, Func<string, Task> onMessage, CancellationToken ct)
    {
        if (file is null)
        {
            throw new IOException("serve は P2P地震情報につながない(--quake-file で偽の報を流す)");
        }

        opened();
        foreach (var line in await File.ReadAllLinesAsync(file, ct).ConfigureAwait(false))
        {
            if (line.Trim().Length > 0)
            {
                await onMessage(line).ConfigureAwait(false);
            }
        }

        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
    }

    public Task<string> HistoryAsync(Uri rest, int limit, CancellationToken ct) => Task.FromResult("[]");
}

internal static class SampleDashboard
{
    /// <summary>見本のページ 1 つ(帯・cpu・memory・disk C:・net・clock・監視 2 つ・地震の一覧・CPU 温度)と、監視 2 つ(片方は名前に down を含むので失敗する)。置いてある外部タイルがあれば 2 ページ目に並べる。</summary>
    public static (Dashboard Dashboard, IReadOnlyList<MonitorDef> Monitors) Create(IReadOnlyList<ExtChoice> ext)
    {
        static DashTileDef T(string id, string kind, string title, string? unit = null, string? drive = null, string? monitorId = null) =>
            new() { Id = id, Kind = kind, Title = title, Unit = unit, Drive = drive, MonitorId = monitorId };

        var dashboard = new Dashboard
        {
            Pages =
            [
                new DashPageDef
                {
                    Id = "sample-d1", Name = "見本",
                    Tiles =
                    [
                        T("d-banner", "quakeBanner", "緊急地震速報"),
                        T("d-cpu", "cpu", "CPU", "%"),
                        T("d-mem", "memory", "メモリ", "%"),
                        T("d-disk", "disk", "ディスク C:", "%", drive: "C:"),
                        T("d-net", "net", "ネットワーク"),
                        T("d-clock", "clock", "時計"),
                        T("d-up", "monitor", "見本のサーバ", monitorId: "sample-m-up"),
                        T("d-down", "monitor", "止まった見本", monitorId: "sample-m-down"),
                        T("d-quake", "quakeList", "直近の地震"),
                        T("d-temp", "cpuTemp", "CPU 温度", "℃"),
                    ],
                },
            ],
        };
        if (ext.Count > 0)
        {
            var tiles = ext.Take(DashLimits.MaxTiles).Select((c, i) => new DashTileDef { Id = $"d-ext{i}", Kind = "ext", Title = "", Source = c.Source, ExtId = c.Id });
            dashboard = dashboard with { Pages = [.. dashboard.Pages, new DashPageDef { Id = "sample-d2", Name = "外部", Tiles = [.. tiles] }] };
        }

        MonitorDef[] monitors =
        [
            new() { Id = "sample-m-up", Name = "見本のサーバ", Type = "tcp", Host = "127.0.0.1", Port = 22, IntervalSec = 10, FailThreshold = 2 },
            new() { Id = "sample-m-down", Name = "止まった見本(down)", Type = "tcp", Host = "127.0.0.1", Port = 1, IntervalSec = 10, FailThreshold = 1 },
        ];
        return (dashboard, monitors);
    }
}
