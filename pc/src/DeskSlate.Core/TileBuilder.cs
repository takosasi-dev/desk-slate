// タイルの値と状態の組み立て(仕様書 §9.8 のしきい値・FR-17・FR-18・AC-19)。値の取得はしない。覚えた値(DashInputs)からタイル 1 つ分を作る。
// 端末へ送る値と文の形は契約(INTERFACES-P67.md の「決め」)。取れない値は unavailable と理由の文。
// 仮決め: WarnAt は温度のほか cpu・memory(既定 90 %)と disk(空きの %、既定 10。bad の 5 は固定)にも効かせる(§9.8「タイルの設定で変えられる」)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>タイルを作る材料。Sensors の値は SensorWaiting(有効にして最初の 1 行を待っている間)なら空。</summary>
/// <param name="Media">再生中の曲(無ければ null)。MediaEnabled は設定の nowPlayingEnabled(偽なら Media は読んでいない)。</param>
public sealed record DashInputs(
    MetricsSample? Metrics,
    IReadOnlyDictionary<string, DiskSample> Disks,
    SensorStatus Sensors,
    bool SensorWaiting,
    IReadOnlyList<MonitorStatus> Monitors,
    QuakeStatus Quake,
    NowPlayingInfo? Media = null,
    bool MediaEnabled = true);

public sealed class TileBuilder
{
    public static readonly TimeSpan CpuHold = TimeSpan.FromSeconds(10);
    public const double DefaultCpuWarn = 90;
    public const double DefaultMemoryWarn = 90;
    public const double DefaultDiskWarn = 10;
    public const double DiskBad = 5;
    public const double DefaultTempWarn = 85;

    private readonly List<(long Us, double? Percent)> _cpu = [];

    /// <summary>1 秒ごとの CPU の使用率を入れる(取れなければ null。続きが切れる)。</summary>
    public void ObserveCpu(double? percent, long nowUs)
    {
        _cpu.Add((nowUs, percent));
        // 10 秒より前の物は、境目の 1 つだけ残す
        while (_cpu.Count > 1 && _cpu[1].Us <= nowUs - (long)CpuHold.TotalMicroseconds)
        {
            _cpu.RemoveAt(0);
        }
    }

    /// <summary>直近の値から遡って threshold 以上が続き、その長さが 10 秒以上か。</summary>
    public bool CpuHigh(double threshold)
    {
        if (_cpu.Count == 0 || _cpu[^1].Percent is not { } last || last < threshold)
        {
            return false;
        }

        var start = _cpu[^1].Us;
        for (var i = _cpu.Count - 1; i >= 0 && _cpu[i].Percent is { } p && p >= threshold; i--)
        {
            start = _cpu[i].Us;
        }

        return _cpu[^1].Us - start >= (long)CpuHold.TotalMicroseconds;
    }

    public DashTileData Build(DashTileDef tile, DashInputs x) => tile.Kind switch
    {
        "clock" => new("ok"),
        "cpu" => Percent(x.Metrics?.CpuPercent, CpuHigh(tile.WarnAt ?? DefaultCpuWarn)),
        "gpu" => Percent(x.Metrics?.GpuPercent, false),
        "memory" => Memory(x.Metrics, tile.WarnAt ?? DefaultMemoryWarn),
        "disk" => Disk(tile.Drive, x.Disks, tile.WarnAt ?? DefaultDiskWarn),
        "net" => Net(x.Metrics),
        "battery" => Battery(x.Metrics),
        "cpuTemp" or "gpuTemp" => Sensor(tile.Kind, x, tile.WarnAt ?? DefaultTempWarn),
        "fan" => tile.Fan is { Length: > 0 } fan ? Sensor(fan, x, null) : Unavailable("ファンが指定されていません"),
        "monitor" => Monitor(tile.MonitorId, x.Monitors),
        "quakeList" => QuakeList(x.Quake),
        "quakeBanner" => x.Quake.Banner is { } b ? new("bad", Text: BannerText(b)) : new("ok"),
        "media" => Media(x),
        _ => Unavailable("知らない種類です"),
    };

    /// <summary>再生中の曲: 文字だけ(「題 — 歌手」)。再生中は ok、止めている間は unknown(仮決め: 止まっているの専用の状態が無い)。</summary>
    private static DashTileData Media(DashInputs x) =>
        !x.MediaEnabled ? Unavailable("無効")
        : x.Media is not { Title.Length: > 0 } m ? Unavailable("再生していません")
        : new(m.Playing ? "ok" : "unknown", Text: m.Artist.Length > 0 ? $"{m.Title} — {m.Artist}" : m.Title);

    /// <summary>帯の文(契約の「決め」。§8.5 の「非推奨」を受けて「参考の情報です」を添える)。</summary>
    public static string BannerText(QuakeBanner b) => b.Cancelled
        ? "緊急地震速報(警報)は取り消されました"
        : $"緊急地震速報(警報) {QuakeFeed.FormatJst(b.IssuedAt, "HH:mm")}{(b.Epicenter is { } e ? " " + e : "")} 参考の情報です";

    /// <summary>地震情報 1 件の行:「11/25 21:04 宮古島近海 M4.0 最大震度 1」。不明は「—」。</summary>
    public static string QuakeLine(QuakeItem q) =>
        $"{(q.Time is { } t ? QuakeFeed.FormatJst(t, "MM/dd HH:mm") : "—")} {q.Epicenter ?? "—"} M{(q.Magnitude is { } m ? m.ToString("0.0", CultureInfo.InvariantCulture) : "—")} 最大震度 {ScaleText(q.MaxScale)}";

    /// <summary>§8.5 の数(10〜70)を震度の文字に。知らない数は「—」。</summary>
    public static string ScaleText(int? scale) => scale switch
    {
        10 => "1",
        20 => "2",
        30 => "3",
        40 => "4",
        45 => "5弱",
        50 => "5強",
        55 => "6弱",
        60 => "6強",
        70 => "7",
        _ => "—",
    };

    /// <summary>ISO 8601(PC の時計とタイムゾーン)。DashData の at と since。</summary>
    public static string Iso(DateTimeOffset t) => t.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static DashTileData Unavailable(string why) => new("unavailable", Text: why);

    private static double R(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);

    private static string F(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

    private static DashTileData Percent(double? value, bool warn) =>
        value is { } v ? new(warn ? "warn" : "ok", R(v)) : Unavailable("取得できません");

    private static DashTileData Memory(MetricsSample? m, double warnAt)
    {
        if (m is not { MemUsedGb: { } used, MemTotalGb: { } total } || total <= 0)
        {
            return Unavailable("取得できません");
        }

        var pct = used / total * 100;
        return new(pct >= warnAt ? "warn" : "ok", R(pct), $"{F(used, "0.0")} / {F(total, "0.0")} GB");
    }

    private static DashTileData Disk(string? drive, IReadOnlyDictionary<string, DiskSample> disks, double warnAt)
    {
        if (string.IsNullOrWhiteSpace(drive))
        {
            return Unavailable("ドライブが指定されていません");
        }

        if (!disks.TryGetValue(drive, out var d))
        {
            return new("unknown");
        }

        if (d is not { FreeGb: { } free, TotalGb: { } total } || total <= 0)
        {
            return Unavailable("取得できません");
        }

        var pct = free / total * 100;
        var state = pct < DiskBad ? "bad" : pct < warnAt ? "warn" : "ok";
        return new(state, R(pct), $"{F(free, free >= 10 ? "0" : "0.0")} GB 空き");
    }

    private static DashTileData Net(MetricsSample? m) =>
        m is { NetSendBytesPerSec: { } up, NetRecvBytesPerSec: { } down }
            ? new("ok", Text: $"↑ {Speed(up)} ↓ {Speed(down)}")
            : Unavailable("取得できません");

    /// <summary>1000 で区切る(Probe と同じ)。1 MB/s 未満は KB/s。</summary>
    public static string Speed(double bytesPerSec) =>
        bytesPerSec >= 1_000_000 ? $"{F(bytesPerSec / 1_000_000, "0.0")} MB/s" : $"{F(bytesPerSec / 1_000, "0.0")} KB/s";

    private static DashTileData Battery(MetricsSample? m) =>
        m?.BatteryPercent is { } p
            ? new("ok", R(p), m.BatteryCharging switch { true => "充電中", false => "電池で動作中", null => null })
            : Unavailable("バッテリーがありません");

    private static DashTileData Sensor(string id, DashInputs x, double? warnAt)
    {
        switch (x.Sensors.State)
        {
            case "disabled":
                return Unavailable("無効");
            case "not_running":
                return Unavailable("起動していません");
            case "driver_missing":
                return Unavailable("ドライバ(PawnIO)が入っていません");
        }

        if (x.SensorWaiting)
        {
            return new("unknown");
        }

        if (!x.Sensors.Values.TryGetValue(id, out var v))
        {
            return Unavailable("センサーが見つかりません");
        }

        return new(warnAt is { } w && v >= w ? "warn" : "ok", R(v));
    }

    private static DashTileData Monitor(string? id, IReadOnlyList<MonitorStatus> monitors)
    {
        if (monitors.FirstOrDefault(m => m.Id == id) is not { } m)
        {
            return Unavailable("監視の対象がありません");
        }

        var since = m.Since is { } s ? Iso(s) : null;
        return m.State switch
        {
            "ok" => new("ok", Text: "正常", Since: since),
            "bad" => new("bad", Text: $"異常\n{m.LastReason}", Since: since),
            _ => new("unknown", Text: "不明", Since: since),
        };
    }

    private static DashTileData QuakeList(QuakeStatus q)
    {
        if (!q.Enabled)
        {
            return Unavailable("無効");
        }

        if (!q.Connected)
        {
            return Unavailable("受信できていません");
        }

        return new("ok", Text: q.Recent.Count == 0 ? "地震情報はまだありません" : string.Join("\n", q.Recent.Select(QuakeLine)));
    }
}
