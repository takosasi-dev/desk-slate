// タイルの値と状態の組み立て(仕様書 §9.8 のしきい値・FR-17・FR-18・AC-19)。値の取得はしない。覚えた値(DashInputs)からタイル 1 つ分を作る。
// 端末へ送る値と文の形は契約(INTERFACES-P67.md の「決め」)。取れない値は unavailable と理由の文。文は PC の表示の言葉(地震の行と帯だけは、いつも日本語)。
// 仮決め: WarnAt は温度のほか cpu・memory(既定 90 %)と disk(空きの %、既定 10。bad の 5 は固定)にも効かせる(§9.8「タイルの設定で変えられる」)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>タイルを作る材料。Sensors の値は SensorWaiting(有効にして最初の 1 行を待っている間)なら空。</summary>
/// <param name="Media">再生中の曲(無ければ null)。MediaEnabled は設定の nowPlayingEnabled(偽なら Media は読んでいない)。</param>
/// <param name="Weather">天気(無ければ使っていないのと同じ)。</param>
/// <param name="Ext">外部タイルの覚え(機能がオフなら null)。Now は古くなったかを見る壁時計、English は文の言葉。</param>
public sealed record DashInputs(
    MetricsSample? Metrics,
    IReadOnlyDictionary<string, DiskSample> Disks,
    SensorStatus Sensors,
    bool SensorWaiting,
    IReadOnlyList<MonitorStatus> Monitors,
    QuakeStatus Quake,
    NowPlayingInfo? Media = null,
    bool MediaEnabled = true,
    ExtTileStore? Ext = null,
    DateTimeOffset Now = default,
    bool English = false,
    WeatherStatus? Weather = null);

public sealed class TileBuilder
{
    public static readonly TimeSpan CpuHold = TimeSpan.FromSeconds(10);
    public const double DefaultCpuWarn = 90;
    public const double DefaultMemoryWarn = 90;
    public const double DefaultDiskWarn = 10;
    public const double DiskBad = 5;
    public const double DefaultTempWarn = 85;

    private readonly List<(long Us, double? Percent)> _cpu = [];
    private (WeatherReport Report, DateTime Hour, string Place, bool English, DashTileData Tile)? _weather; // 作ったタイル。中身が変わらない間は同じ物を返す(画面が作り直さない)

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
        "cpu" => Percent(x, x.Metrics?.CpuPercent, CpuHigh(tile.WarnAt ?? DefaultCpuWarn)),
        "gpu" => Percent(x, x.Metrics?.GpuPercent, false),
        "memory" => Memory(x, tile.WarnAt ?? DefaultMemoryWarn),
        "disk" => Disk(tile.Drive, x, tile.WarnAt ?? DefaultDiskWarn),
        "net" => Net(x),
        "battery" => Battery(x),
        "cpuTemp" or "gpuTemp" => Sensor(tile.Kind, x, tile.WarnAt ?? DefaultTempWarn),
        "fan" => tile.Fan is { Length: > 0 } fan ? Sensor(fan, x, null) : Unavailable(x, "ファンが指定されていません", "No fan is set"),
        "monitor" => Monitor(tile.MonitorId, x),
        "quakeList" => QuakeList(x),
        "quakeBanner" => x.Quake.Banner is { } b ? new("bad", Text: BannerText(b)) : new("ok"),
        "media" => Media(x),
        "ext" => Ext(tile, x),
        "weather" => Weather(x),
        _ => Unavailable(x, "知らない種類です", "Unknown kind"),
    };

    /// <summary>再生中の曲: 文字だけ(「題 — 歌手」)。再生中は ok、止めている間は unknown(仮決め: 止まっているの専用の状態が無い)。</summary>
    private static DashTileData Media(DashInputs x) =>
        !x.MediaEnabled ? Unavailable(x, "無効", "Off")
        : x.Media is not { Title.Length: > 0 } m ? Unavailable(x, "再生していません", "Nothing playing")
        : new(m.Playing ? "ok" : "unknown", Text: m.Artist.Length > 0 ? $"{m.Title} — {m.Artist}" : m.Title);

    /// <summary>
    /// 外部タイル(追補1 FR-6・FR-7): 状態はファイルのまま。値と文字は、両方あれば両方を載せる(値と単位を大きく、文字を小さく出す。単位は DashLayout 側)。
    /// </summary>
    private static DashTileData Ext(DashTileDef t, DashInputs x)
    {
        var (item, why) = x.Ext?.Look(t.Source, t.ExtId, x.Now) ?? (null, "off");
        return item is not null ? new(item.State, item.Value, item.Text)
            : why is null ? new("unknown")
            : new("unavailable", Text: ExtText(why, x.English));
    }

    /// <summary>天気: 値は今の気温、文は空のようす。状態の色は付けない。出せない時は理由の文だけ。</summary>
    private DashTileData Weather(DashInputs x)
    {
        if (x.Weather is not { State: "ok", Report: { } report } w)
        {
            var (ja, en) = WeatherStatus.Why(x.Weather?.State ?? "off");
            return Unavailable(x, ja, en);
        }

        var local = report.LocalTime(x.Now);
        var hour = local.Date.AddHours(local.Hour);
        if (_weather is not { } made || !ReferenceEquals(made.Report, report) || (made.Hour, made.Place, made.English) != (hour, w.Place, x.English))
        {
            var sky = WeatherSky.Of(report.Code);
            _weather = made = (report, hour, w.Place, x.English, new("ok", R(report.Temp), WeatherSky.Text(sky, x.English), Weather: report.ToTile(local, w.Place)));
        }

        return made.Tile;
    }

    /// <summary>外部タイルを出せない理由(ExtTileStore.Look の Why と off)の文。端末にもこのまま出る。</summary>
    public static string ExtText(string why, bool english) => why switch
    {
        "off" => english ? "External tiles are off" : "外部タイルがオフです",
        "stale" => english ? "Updates have stopped" : "更新が止まっています",
        "missing" => english ? "The file is missing" : "ファイルがありません",
        "no_tile" => english ? "The file has no such tile" : "ファイルにこのタイルがありません",
        "too_many" => english ? "Not read: too many files" : "多すぎるため読んでいません",
        "unreadable" => english ? "Cannot be read" : "読めません",
        _ => english ? "The file is not in the right form" : "形が合いません",
    };

    /// <summary>帯の文(契約の「決め」。§8.5 の「非推奨」を受けて「参考の情報です」を添える)。</summary>
    public static string BannerText(QuakeBanner b) => b.Cancelled
        ? "緊急地震速報(警報)は取り消されました"
        : $"緊急地震速報(警報) {QuakeFeed.FormatJst(b.IssuedAt, "HH:mm")}{(b.Epicenter is { } e ? " " + e : "")} 参考の情報です";

    /// <summary>地震情報 1 件の行:「11/25 21:04 宮古島近海 M4.0 最大震度 1」。不明は「—」。端末がこの形を読み分けるので、英語の表示でも変えない。</summary>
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

    private static string Say(DashInputs x, string ja, string en) => x.English ? en : ja;

    private static DashTileData Unavailable(DashInputs x, string ja, string en) => new("unavailable", Text: Say(x, ja, en));

    private static DashTileData NotAvailable(DashInputs x) => Unavailable(x, "取得できません", "Not available");

    private static double R(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);

    private static string F(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

    private static DashTileData Percent(DashInputs x, double? value, bool warn) =>
        value is { } v ? new(warn ? "warn" : "ok", R(v)) : NotAvailable(x);

    private static DashTileData Memory(DashInputs x, double warnAt)
    {
        if (x.Metrics is not { MemUsedGb: { } used, MemTotalGb: { } total } || total <= 0)
        {
            return NotAvailable(x);
        }

        var pct = used / total * 100;
        return new(pct >= warnAt ? "warn" : "ok", R(pct), $"{F(used, "0.0")} / {F(total, "0.0")} GB");
    }

    private static DashTileData Disk(string? drive, DashInputs x, double warnAt)
    {
        if (string.IsNullOrWhiteSpace(drive))
        {
            return Unavailable(x, "ドライブが指定されていません", "No drive is set");
        }

        if (!x.Disks.TryGetValue(drive, out var d))
        {
            return new("unknown");
        }

        if (d is not { FreeGb: { } free, TotalGb: { } total } || total <= 0)
        {
            return NotAvailable(x);
        }

        var pct = free / total * 100;
        var state = pct < DiskBad ? "bad" : pct < warnAt ? "warn" : "ok";
        return new(state, R(pct), $"{F(free, free >= 10 ? "0" : "0.0")} GB {Say(x, "空き", "free")}");
    }

    private static DashTileData Net(DashInputs x) =>
        x.Metrics is { NetSendBytesPerSec: { } up, NetRecvBytesPerSec: { } down }
            ? new("ok", Text: $"↑ {Speed(up)} ↓ {Speed(down)}")
            : NotAvailable(x);

    /// <summary>1000 で区切る(Probe と同じ)。1 MB/s 未満は KB/s。</summary>
    public static string Speed(double bytesPerSec) =>
        bytesPerSec >= 1_000_000 ? $"{F(bytesPerSec / 1_000_000, "0.0")} MB/s" : $"{F(bytesPerSec / 1_000, "0.0")} KB/s";

    private static DashTileData Battery(DashInputs x) =>
        x.Metrics is { BatteryPercent: { } p } m
            ? new("ok", R(p), m.BatteryCharging switch { true => Say(x, "充電中", "Charging"), false => Say(x, "電池で動作中", "On battery"), null => null })
            : Unavailable(x, "バッテリーがありません", "No battery");

    private static DashTileData Sensor(string id, DashInputs x, double? warnAt)
    {
        switch (x.Sensors.State)
        {
            case "disabled":
                return Unavailable(x, "無効", "Off");
            case "not_running":
                return Unavailable(x, "起動していません", "Not running");
            case "driver_missing":
                return Unavailable(x, "ドライバ(PawnIO)が入っていません", "Driver (PawnIO) is not installed");
        }

        if (x.SensorWaiting)
        {
            return new("unknown");
        }

        if (!x.Sensors.Values.TryGetValue(id, out var v))
        {
            return Unavailable(x, "センサーが見つかりません", "Sensor not found");
        }

        return new(warnAt is { } w && v >= w ? "warn" : "ok", R(v));
    }

    private static DashTileData Monitor(string? id, DashInputs x)
    {
        if (x.Monitors.FirstOrDefault(m => m.Id == id) is not { } m)
        {
            return Unavailable(x, "監視の対象がありません", "Monitor not found");
        }

        var since = m.Since is { } s ? Iso(s) : null;
        return m.State switch
        {
            "ok" => new("ok", Text: Say(x, "正常", "Up"), Since: since),
            "bad" => new("bad", Text: $"{Say(x, "異常", "Down")}\n{m.LastReason}", Since: since),
            _ => new("unknown", Text: Say(x, "不明", "Unknown"), Since: since),
        };
    }

    private static DashTileData QuakeList(DashInputs x)
    {
        var q = x.Quake;
        if (!q.Enabled)
        {
            return Unavailable(x, "無効", "Off");
        }

        if (!q.Connected)
        {
            return Unavailable(x, "受信できていません", "Not receiving");
        }

        return new("ok", Text: q.Recent.Count == 0 ? Say(x, "地震情報はまだありません", "No earthquakes yet") : string.Join("\n", q.Recent.Select(QuakeLine)));
    }
}
