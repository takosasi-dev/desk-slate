// 操作パネルの設定の型(仕様書 FR-5〜FR-12・§9.2 のボタンの動作の形)。settings.json の "panel" と、書き出すファイル(FR-12)の中身。
// 端末へ送る形(PanelLayoutMsg)への写しは ToLayout だけが作る(D-12: 動作の種類と中身を載せない)。
// 動作の判定(登録できるか・実行)はここに書かない(PanelRules・PanelRunner)。
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DeskSlate.Core;

public static partial class PanelLimits
{
    public const int MaxPages = 20;
    public const int MinRows = 2, MaxRows = 6, DefaultRows = 3;
    public const int MinCols = 2, MaxCols = 8, DefaultCols = 5;
    public const int MaxLabel = 20;
    public const int MaxSteps = 4;

    public static readonly IReadOnlyList<string> Colors = ["gray", "red", "orange", "yellow", "green", "teal", "blue", "purple"];

    /// <summary>ボタンの記号の名前(仮決め。仕様書は「内蔵の記号」とだけ書く)。PC と端末がそれぞれ同じ名前の絵を持つ。知らない名前は記号なしで出す。</summary>
    public static readonly IReadOnlyList<string> Icons =
        ["play", "pause", "next", "prev", "volumeUp", "volumeDown", "mute", "mic", "folder", "file", "web", "terminal", "code", "keyboard", "camera", "star", "home", "power", "micOff", "lock", "sleep", "pages", "text", "toggle", "layers"];

    public static bool IsSha256(string? s) => s is not null && Sha256Hex().IsMatch(s);

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    /// <summary>記号の名前の特別な値: 動作(開く・app)の exe のアイコンを絵として出す(2026-11-29)。端末へは Art の印と PNG だけが行く。</summary>
    public const string ExeIcon = "exe";
}

public sealed record Panel
{
    public IReadOnlyList<PanelPageDef> Pages { get; init; } = [];
    public IReadOnlyList<PageRule> PageRules { get; init; } = [];

    /// <summary>
    /// 読み込んだ値を直す。null の一覧は空に、行と列の範囲の外は既定(3 行 5 列)に、色の名前が無効なら gray に、
    /// 形の合わない sha256 の承認は「未承認」に戻す(FR-30 の仮決め: 壊れた承認を信じない)。ボタンの位置のはみ出しは直さない(PanelRules が見る)。
    /// </summary>
    public Panel Normalize() => this with
    {
        Pages = (Pages ?? []).Where(p => p is not null).Select(p => p.Normalize()).ToList(),
        PageRules = (PageRules ?? []).Where(r => r is not null && !string.IsNullOrEmpty(r.Exe) && !string.IsNullOrEmpty(r.PageId))
            .Select(r => r with { Exe = r.Exe.ToLowerInvariant() }).ToList(),
    };

    /// <summary>
    /// 端末へ送る見た目だけの形(D-12・AC-7)。On のトグルは B の見た目(null の項目は A の物)で出す。
    /// 状態を持つ Live の付いたトグルは On を見ず、A の見た目を Label・Color・Icon に、B の見た目を On* に入れる(端末が状態で差し替える。2026-11-29)。
    /// 押している間だけ押すキーのボタンには hold = 真を付ける(キーの中身は載せない)。記号の exe は送らない(絵の印 Art は DeskHub が入れる)。
    /// </summary>
    public PanelLayoutMsg ToLayout() => new(Pages.Select(p => new PanelPage(p.Id, p.Name, p.Rows, p.Cols, p.Buttons.Select(LayoutOf).ToList())).ToList());

    private static PanelButton LayoutOf(PanelButtonDef b)
    {
        var icon = b.Icon == PanelLimits.ExeIcon ? null : b.Icon;
        return b.Action switch
        {
            ToggleAction t when LiveSources.HasState(b.Live) => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, OnLabel: t.LabelB, OnColor: t.ColorB, OnIcon: t.IconB),
            ToggleAction { On: true } t => new PanelButton(b.Id, b.Row, b.Col, t.LabelB ?? b.Label, t.ColorB ?? b.Color, t.IconB ?? icon),
            KeysAction { Hold: true } => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, true),
            _ => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon),
        };
    }

    /// <summary>トグルのボタンの On を入れた物(トグルでない・無いボタンなら同じ物)。</summary>
    public Panel WithToggle(string buttonId, bool on) => this with
    {
        Pages = Pages.Select(p => p with
        {
            Buttons = p.Buttons.Select(b => b.Id == buttonId && b.Action is ToggleAction t ? b with { Action = t with { On = on } } : b).ToList(),
        }).ToList(),
    };

    /// <summary>ボタンの ID から、ボタンとそのページを引く。無ければ null。</summary>
    public (PanelPageDef Page, PanelButtonDef Button)? Find(string buttonId)
    {
        foreach (var p in Pages)
        {
            foreach (var b in p.Buttons)
            {
                if (b.Id == buttonId)
                {
                    return (p, b);
                }
            }
        }

        return null;
    }

    /// <summary>スクリプトの動作をすべて「未承認」にした物(FR-12 の読み込み)。トグルの A・B とマルチのステップの中も戻す。</summary>
    public Panel WithoutApprovals() => this with
    {
        Pages = Pages.Select(p => p with { Buttons = p.Buttons.Select(b => b with { Action = Unapprove(b.Action) }).ToList() }).ToList(),
    };

    private static ButtonAction Unapprove(ButtonAction a) => a switch
    {
        ScriptAction s => s.Unapproved(),
        ToggleAction t => t with { A = Unapprove(t.A), B = Unapprove(t.B) },
        MultiAction m => m with { Steps = m.Steps.Select(s => s with { Action = Unapprove(s.Action) }).ToList() },
        _ => a,
    };
}

/// <summary>ページ。ID は UUID の文字。</summary>
public sealed record PanelPageDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Rows { get; init; } = PanelLimits.DefaultRows;
    public int Cols { get; init; } = PanelLimits.DefaultCols;
    public IReadOnlyList<PanelButtonDef> Buttons { get; init; } = [];

    public PanelPageDef Normalize() => this with
    {
        Id = Id ?? "",
        Name = Name ?? "",
        Rows = Rows is >= PanelLimits.MinRows and <= PanelLimits.MaxRows ? Rows : PanelLimits.DefaultRows,
        Cols = Cols is >= PanelLimits.MinCols and <= PanelLimits.MaxCols ? Cols : PanelLimits.DefaultCols,
        Buttons = (Buttons ?? []).Where(b => b is not null).Select(b => b.Normalize()).ToList(),
    };
}

/// <summary>ボタン。Icon は内蔵の記号の名前(無しは null)。Action は 1 つ。</summary>
public sealed record PanelButtonDef
{
    public string Id { get; init; } = "";
    public int Row { get; init; }
    public int Col { get; init; }
    public string Label { get; init; } = "";
    public string Color { get; init; } = "gray";
    public string? Icon { get; init; }

    /// <summary>ボタンの上に出し続ける値と状態(clock・cpu・memory・media・monitor:&lt;ID&gt;・mute:&lt;master|mic|exe 名&gt;・running:&lt;exe 名&gt;)。無しは null。PanelExtras.cs の LiveSources。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Live { get; init; }
    public ButtonAction Action { get; init; } = new MediaAction();

    public PanelButtonDef Normalize() => this with
    {
        Id = Id ?? "",
        Label = Label ?? "",
        Color = PanelLimits.Colors.Contains(Color) ? Color : "gray",
        Icon = string.IsNullOrEmpty(Icon) ? null : Icon,
        Live = string.IsNullOrEmpty(Live) ? null : Live,
        Action = (Action ?? new MediaAction()).Normalize(),
    };
}

/// <summary>前面のアプリの exe 名(小文字)→ ページの ID(FR-11)。</summary>
public sealed record PageRule
{
    public string Exe { get; init; } = "";
    public string PageId { get; init; } = "";
}

/// <summary>ボタンの動作。JSON では "type" で種類を見分ける(§9.2)。知らない種類は JsonException(ファイル全体を壊れているとして扱う)。</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OpenAction), "open")]
[JsonDerivedType(typeof(KeysAction), "keys")]
[JsonDerivedType(typeof(MediaAction), "media")]
[JsonDerivedType(typeof(ScriptAction), "script")]
[JsonDerivedType(typeof(TextAction), "text")]
[JsonDerivedType(typeof(ToggleAction), "toggle")]
[JsonDerivedType(typeof(MultiAction), "multi")]
[JsonDerivedType(typeof(PageAction), "page")]
[JsonDerivedType(typeof(AudioAction), "audio")]
[JsonDerivedType(typeof(AppAction), "app")]
[JsonDerivedType(typeof(PowerAction), "power")]
public abstract record ButtonAction
{
    [JsonIgnore]
    public abstract Operation Op { get; }

    public abstract ButtonAction Normalize();
}

/// <param name="Kind">app・file・folder・url。</param>
public sealed record OpenAction : ButtonAction
{
    public string Kind { get; init; } = "url";
    public string Target { get; init; } = "";
    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>app だけ: 同じ exe 名の窓があれば、起動せずにその窓を前へ出す(2026-11-29)。偽なら書かない(古いファイルと同じ形)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FocusIfRunning { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonOpen;

    public override ButtonAction Normalize() => this with { Kind = Kind ?? "", Target = Target ?? "", Args = Args ?? [] };
}

public sealed record KeysAction : ButtonAction
{
    /// <summary>端末のボタンを押している間だけキーを押したままにする(Discord のプッシュトゥトークなど。ステップはちょうど 1 つ)。偽なら書かない(古いファイルと同じ形)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hold { get; init; }

    public IReadOnlyList<KeyStep> Steps { get; init; } = [];

    [JsonIgnore]
    public override Operation Op => Operation.ButtonKeys;

    public override ButtonAction Normalize() => this with
    {
        Steps = (Steps ?? []).Where(s => s is not null).Select(s => s with { Mods = (s.Mods ?? []).Select(m => m.ToLowerInvariant()).ToList(), Key = s.Key ?? "" }).ToList(),
    };
}

/// <param name="Mods">ctrl・shift・alt・win の組み合わせ(小文字)。</param>
/// <param name="Key">§9.4 の名前(A・F5・PageUp など)。</param>
public sealed record KeyStep
{
    public IReadOnlyList<string> Mods { get; init; } = [];
    public string Key { get; init; } = "";
}

/// <param name="Command">playPause・next・prev・volumeUp・volumeDown・mute。</param>
public sealed record MediaAction : ButtonAction
{
    public string Command { get; init; } = "playPause";

    [JsonIgnore]
    public override Operation Op => Operation.ButtonMedia;

    public override ButtonAction Normalize() => this with { Command = Command ?? "" };
}

/// <summary>Sha256 が空なら「未承認」(§9.2)。ApprovedAt は ISO 8601 の文字。</summary>
public sealed record ScriptAction : ButtonAction
{
    public string Path { get; init; } = "";
    public IReadOnlyList<string> Args { get; init; } = [];
    public string Sha256 { get; init; } = "";
    public string? ApprovedAt { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonScript;

    [JsonIgnore]
    public bool Approved => Sha256.Length > 0;

    public ScriptAction Unapproved() => this with { Sha256 = "", ApprovedAt = null };

    public override ButtonAction Normalize()
    {
        var s = this with { Path = Path ?? "", Args = Args ?? [], Sha256 = (Sha256 ?? "").ToLowerInvariant() };
        return s.Sha256.Length == 0 || PanelLimits.IsSha256(s.Sha256) ? s : s.Unapproved();
    }
}
