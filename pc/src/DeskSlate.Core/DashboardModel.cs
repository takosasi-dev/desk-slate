// ダッシュボードと監視の設定の型(仕様書 FR-16〜FR-20・§9.2・§9.6・§9.8)。settings.json の "dashboard" と "monitors"。
// 端末へ送る形(DashLayoutMsg)への写しは ToLayout が作る。値の取得・判定はここに書かない(DashboardService ほか)。
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

public static class DashLimits
{
    public const int MaxPages = 10;
    public const int MaxTiles = 24;
    public const int MaxMonitors = 20;

    /// <summary>§9.8 のタイルの種類と、再生中の曲(media。2026-11-29)と、外部タイル(ext。追補1)と、天気(weather。2026-12-25)。</summary>
    public static readonly IReadOnlyList<string> Kinds =
        ["clock", "cpu", "memory", "disk", "net", "battery", "gpu", "cpuTemp", "gpuTemp", "fan", "monitor", "quakeList", "quakeBanner", "media", "ext", "weather"];

    public static readonly IReadOnlyList<string> MonitorTypes = ["tcp", "http", "ping", "file"];
}

public sealed record Dashboard
{
    public IReadOnlyList<DashPageDef> Pages { get; init; } = [];

    /// <summary>手で書いた物を直す: null の一覧は空に、文字の null は空に、知らない大きさは種類に任せ、空の ID と重なる ID には新しい ID を付ける。</summary>
    public Dashboard Normalize()
    {
        var pages = (Pages ?? []).Where(p => p is not null).Select(p => p with { Name = p.Name ?? "", Tiles = (p.Tiles ?? []).Where(t => t is not null).ToList() }).ToList();
        var ids = new OwnIds(pages.SelectMany(p => p.Tiles.Select(t => t.Id).Prepend(p.Id)));
        return this with
        {
            Pages = pages.Select(p => p with
            {
                Id = ids.Of(p.Id),
                Tiles = p.Tiles.Select(t => t with { Id = ids.Of(t.Id), Kind = t.Kind ?? "", Title = t.Title ?? "", Size = DashPacking.Sizes.Contains(t.Size) ? t.Size : null }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>
    /// 端末へ送る形。タイトルと単位だけで、ドライブ名・監視の中身は載せない。外部タイルの題(付けていなければ)と単位は ext から引く。
    /// 手で直した設定で同じ ID が 2 つあるページは、先の物だけにする(端末の画面は ID で部品を見分ける)。
    /// </summary>
    public DashLayoutMsg ToLayout(ExtTileStore? ext = null) => new(Pages.Select(p => new DashPage(p.Id, p.Name,
        p.Tiles.DistinctBy(t => t.WireId).Select(t => t.Kind == "ext" && ext?.Find(t.Source, t.ExtId) is var e
            ? new DashTile(t.WireId, t.Kind, t.Title.Length > 0 ? t.Title : e?.Title ?? $"{t.Source} / {t.ExtId}", e?.Unit, t.Size)
            : new DashTile(t.WireId, t.Kind, t.Title, t.Unit, t.Size)).ToList())).ToList());
}

public sealed record DashPageDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<DashTileDef> Tiles { get; init; } = [];
}

/// <summary>
/// タイル。種類ごとの欄: disk は Drive("C:")、fan は Fan("fan:1")、monitor は MonitorId、cpuTemp・gpuTemp は WarnAt(既定 85)、
/// ext は Source(ファイルの名前)と ExtId(ファイルの中の id。題が空ならファイルの題を出す)。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record DashTileDef
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "cpu";
    public string Title { get; init; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    /// <summary>升目の大きさ(small・wide・large)。null は種類に任せる。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Drive { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fan { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MonitorId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? WarnAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExtId { get; init; }

    /// <summary>端末へ送る ID(DashLayout と DashData の鍵)。外部タイルは ext:&lt;source&gt;:&lt;id&gt;(D-7)、ほかは Id。</summary>
    [JsonIgnore]
    public string WireId => Kind == "ext" && Source is not null && ExtId is not null ? $"ext:{Source}:{ExtId}" : Id;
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
