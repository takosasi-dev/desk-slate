// serve の Phase 6〜7 の偽の口: 決まった基本の値、ネットに出ない監視(名前に down を含む対象だけ失敗)、--sensors の 2 秒ごとの cpuTemp 52.0、--quake-file の行を流す地震。
// 本物の P2P地震情報にはつながない(地震の口を Core で持たない。--quake-file が無ければ、つなぐたびに失敗する)。--sample-dashboard の見本のページと監視もここ。
using DeskSlate.Core;

namespace DeskSlate.Probe;

internal sealed class ServeMetrics : IMetricsSource
{
    public MetricsSample Read() => new(23.0, 9.1, 32.0, 12.0, 1_200_000, 3_400_000, 80, true);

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

/// <summary>emit が真なら 2 秒ごとに cpuTemp 52.0 の 1 行(driver ok)。偽なら何も来ない(SensorHost が起動していない)。</summary>
internal sealed class ServeSensors(bool emit) : ISensorClient
{
    public event Action<SensorLine>? Line;

    public async Task RunAsync(CancellationToken ct)
    {
        while (emit)
        {
            Line?.Invoke(new SensorLine(DateTimeOffset.Now, "ok", new Dictionary<string, double> { ["cpuTemp"] = 52.0 }));
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        }

        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
    }
}

/// <summary>file の 1 行を 1 件の報として、つないだ直後に順に流し、閉じずに待つ。file が無ければ、つなぐたびに失敗する。履歴は空。</summary>
internal sealed class ServeQuake(string? file) : IQuakeSocket
{
    public async Task RunAsync(Uri ws, Func<string, Task> onMessage, CancellationToken ct)
    {
        if (file is null)
        {
            throw new IOException("serve は P2P地震情報につながない(--quake-file で偽の報を流す)");
        }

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
    /// <summary>見本のページ 1 つ(帯・cpu・memory・disk C:・net・clock・監視 2 つ・地震の一覧・CPU 温度)と、監視 2 つ(片方は名前に down を含むので失敗する)。</summary>
    public static (Dashboard Dashboard, IReadOnlyList<MonitorDef> Monitors) Create()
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
        MonitorDef[] monitors =
        [
            new() { Id = "sample-m-up", Name = "見本のサーバ", Type = "tcp", Host = "127.0.0.1", Port = 22, IntervalSec = 10, FailThreshold = 2 },
            new() { Id = "sample-m-down", Name = "止まった見本(down)", Type = "tcp", Host = "127.0.0.1", Port = 1, IntervalSec = 10, FailThreshold = 1 },
        ];
        return (dashboard, monitors);
    }
}
