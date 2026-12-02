// ダッシュボードと監視の設定の型(仕様書 FR-16〜FR-20・§9.2・§9.6・§9.8)。settings.json の "dashboard" と "monitors"。
// 端末へ送る形(DashLayoutMsg)への写しは ToLayout が作る。値の取得・判定はここに書かない(DashboardService ほか)。
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

public static class DashLimits
{
    public const int MaxPages = 10;
    public const int MaxTiles = 24;
    public const int MaxMonitors = 20;

    /// <summary>§9.8 のタイルの種類と、再生中の曲(media。2026-11-29)。</summary>
    public static readonly IReadOnlyList<string> Kinds =
        ["clock", "cpu", "memory", "disk", "net", "battery", "gpu", "cpuTemp", "gpuTemp", "fan", "monitor", "quakeList", "quakeBanner", "media"];

    public static readonly IReadOnlyList<string> MonitorTypes = ["tcp", "http", "ping", "file"];
}

public sealed record Dashboard
{
    public IReadOnlyList<DashPageDef> Pages { get; init; } = [];

    public Dashboard Normalize() => this with
    {
        Pages = (Pages ?? []).Where(p => p is not null).Select(p => p with
        {
            Id = p.Id ?? "",
            Name = p.Name ?? "",
            Tiles = (p.Tiles ?? []).Where(t => t is not null).ToList(),
        }).ToList(),
    };

    /// <summary>端末へ送る形。タイトルと単位だけで、ドライブ名・監視の中身は載せない。</summary>
    public DashLayoutMsg ToLayout() => new(Pages.Select(p => new DashPage(p.Id, p.Name,
        p.Tiles.Select(t => new DashTile(t.Id, t.Kind, t.Title, t.Unit)).ToList())).ToList());
}

public sealed record DashPageDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<DashTileDef> Tiles { get; init; } = [];
}

/// <summary>タイル。種類ごとの欄: disk は Drive("C:")、fan は Fan("fan:1")、monitor は MonitorId、cpuTemp・gpuTemp は WarnAt(既定 85)。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record DashTileDef
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "cpu";
    public string Title { get; init; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Drive { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fan { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MonitorId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? WarnAt { get; init; }
}

/// <summary>監視の対象(§9.2 の形)。種類で使う欄が違う: tcp は Host・Port、http は Url、ping は Host、file は Path・MaxAgeSec。</summary>
public sealed record MonitorDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Type { get; init; } = "tcp";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Host { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Port { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Path { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxAgeSec { get; init; }

    public int IntervalSec { get; init; } = 30;
    public int TimeoutMs { get; init; } = 3000;
    public int FailThreshold { get; init; } = 2;
}
