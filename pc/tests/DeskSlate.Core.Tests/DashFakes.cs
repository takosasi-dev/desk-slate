// Phase 6〜7 のテストの道具: 偽の基本の値・監視・センサーのパイプ・地震の口と、§8.5 の実物の報(Fixtures\p2p)。
// どれも OS とネットに触らない(INV-9: 地震の口は渡された JSON を流すだけ)。
namespace DeskSlate.Core.Tests;

internal sealed class FakeMetrics : IMetricsSource
{
    public MetricsSample Sample { get; set; } = new(10, 8, 16, 5, 1_200_000, 3_400_000, 80, true);
    public Dictionary<string, DiskSample> Disks { get; } = new() { ["C:"] = new("C:", 120, 500) };
    public int Reads { get; private set; }
    public List<string> DiskReads { get; } = [];

    public MetricsSample Read()
    {
        Reads++;
        return Sample;
    }

    public DiskSample ReadDisk(string drive)
    {
        DiskReads.Add(drive);
        return Disks.TryGetValue(drive, out var d) ? d : new(drive, null, null);
    }
}

/// <summary>名前ごとに結果を返す偽の監視。Gate を入れると、開けるまで返さない(同時に見る数を数える)。</summary>
internal sealed class FakeProbes : IProbeNet
{
    private int _now;

    public Dictionary<string, ProbeResult> Results { get; } = [];
    public List<string> Checked { get; } = [];
    public TaskCompletionSource? Gate { get; set; }
    public int MaxConcurrent { get; private set; }

    public async Task<ProbeResult> CheckAsync(MonitorDef target, CancellationToken ct)
    {
        lock (Checked)
        {
            Checked.Add(target.Name);
            MaxConcurrent = Math.Max(MaxConcurrent, ++_now);
        }

        try
        {
            if (Gate is { } g)
            {
                await g.Task.WaitAsync(ct);
            }

            return Results.TryGetValue(target.Name, out var r) ? r : new(true);
        }
        finally
        {
            lock (Checked)
            {
                _now--;
            }
        }
    }
}

internal sealed class FakeSensors : ISensorClient
{
    public event Action<SensorLine>? Line;

    public int Runs { get; private set; }

    public void Send(string driver, params (string Id, double Value)[] values) =>
        Line?.Invoke(new SensorLine(DateTimeOffset.UnixEpoch, driver, values.ToDictionary(v => v.Id, v => v.Value)));

    public async Task RunAsync(CancellationToken ct)
    {
        Runs++;
        await Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>
/// 偽の地震の口。Connects ごとに、Script の先頭の動き(null なら即座に失敗、文字の列なら流してから ct まで開いたまま)を 1 つ使う。
/// 渡されたアドレスを覚える(サンドボックスだけにつなぐことを確かめる)。
/// </summary>
internal sealed class FakeQuakeSocket : IQuakeSocket
{
    public Queue<string[]?> Script { get; } = new();
    public List<Uri> Connects { get; } = [];
    public List<Uri> Histories { get; } = [];
    public string History { get; set; } = "[]";

    /// <summary>真なら、つなぎに行ったまま返ってこない(つながったの合図も出さない)。</summary>
    public bool Stuck { get; set; }

    public async Task RunAsync(Uri ws, Action opened, Func<string, Task> onMessage, CancellationToken ct)
    {
        Connects.Add(ws);
        if (Stuck)
        {
            await Task.Delay(Timeout.Infinite, ct);
        }

        var step = Script.Count > 0 ? Script.Dequeue() : null;
        if (step is null)
        {
            throw new IOException("つながらない(偽)");
        }

        opened();
        var close = _close;
        foreach (var m in step)
        {
            await onMessage(m);
        }

        await Task.WhenAny(Task.Delay(Timeout.Infinite, ct), close.Task);
        ct.ThrowIfCancellationRequested();
    }

    private TaskCompletionSource _close = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>開いている接続を、向こうから閉じられたように戻す(10 分の強制切断)。</summary>
    public void CloseCurrent() => Interlocked.Exchange(ref _close, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    public Task<string> HistoryAsync(Uri rest, int limit, CancellationToken ct)
    {
        lock (Histories)
        {
            Histories.Add(rest);
        }

        return Task.FromResult(History);
    }
}

/// <summary>DashboardService と偽の口一式。設定は Settings を差し替える。監視のずらしは Jitter の列から順に(尽きたら 0)。</summary>
internal sealed class DashRig : IDisposable
{
    public DashRig(Settings? settings = null, ExtTileStore? ext = null, bool english = false)
    {
        Settings = settings ?? new Settings();
        Service = new DashboardService(() => Settings, Metrics, Probes, Sensors, Quake, Clock, l =>
        {
            lock (Logs)
            {
                Logs.Add(l);
            }
        }, quakeSandbox: true, delay: (_, ct) => Task.Delay(1, ct), startJitter: () => Jitter.Count > 0 ? Jitter.Dequeue() : TimeSpan.Zero) { Ext = ext, English = () => english };
        Service.Alert += a =>
        {
            lock (Alerts)
            {
                Alerts.Add(a);
            }
        };
    }

    public Settings Settings { get; set; }
    public FixedClock Clock { get; } = new();
    public FakeMetrics Metrics { get; } = new();
    public FakeProbes Probes { get; } = new();
    public FakeSensors Sensors { get; } = new();
    public FakeQuakeSocket Quake { get; } = new();
    public Queue<TimeSpan> Jitter { get; } = new();
    public List<string> Logs { get; } = [];
    public List<DashAlertMsg> Alerts { get; } = [];
    public DashboardService Service { get; }

    public DashTileData Tile(string id) => Service.Snapshot().Tiles[id];

    public void Dispose() => Service.Dispose();

    public static Settings With(params DashTileDef[] tiles) =>
        new() { Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "p1", Name = "1", Tiles = tiles }] } };

    public static DashTileDef T(string id, string kind, string? drive = null, string? fan = null, string? monitorId = null, double? warnAt = null) =>
        new() { Id = id, Kind = kind, Title = id, Drive = drive, Fan = fan, MonitorId = monitorId, WarnAt = warnAt };

    public static MonitorDef Tcp(string id, string name, int intervalSec = 30, int failThreshold = 2) =>
        new() { Id = id, Name = name, Type = "tcp", Host = "127.0.0.1", Port = 47901, IntervalSec = intervalSec, FailThreshold = failThreshold };
}

internal static class P2pFixtures
{
    /// <summary>Fixtures\p2p の実物(ShindoAtlas のテストから写した。551 はサンドボックスの WebSocket、556 は本番の報)。</summary>
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "p2p", name));

    public static void Advance(this FixedClock clock, TimeSpan t)
    {
        clock.NowUs += (long)t.TotalMicroseconds;
        clock.UtcNow += t;
    }
}
