// 操作パネルの設定の型(仕様書 FR-5〜FR-12・§9.2 のボタンの動作の形)。settings.json の "panel" と、書き出すファイル(FR-12)の中身。
// 端末へ送る形(PanelLayoutMsg)への写しは ToLayout だけが作る(D-12: 動作の種類と中身を載せない)。
// 動作の判定(登録できるか・実行)はここに書かない(PanelRules・PanelRunner)。
using System.Text.Json;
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
        ["play", "pause", "next", "prev", "volumeUp", "volumeDown", "mute", "mic", "folder", "file", "web", "terminal", "code", "keyboard", "camera", "star", "home", "power", "micOff", "lock", "sleep", "pages", "text", "toggle", "layers",
         "monitor", "headphones", "chat", "mail", "calendar", "clock", "search", "copy", "paste", "save", "undo", "refresh",
         "trash", "settings", "game", "record", "image", "music", "bell", "bulb", "sun", "heart", "bolt",
         "sound", "stop", "timer", "stopwatch", "plus", "minus", "shuffle", "back", "close"];

    public static bool IsSha256(string? s) => s is not null && Sha256Hex().IsMatch(s);

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    /// <summary>記号の名前の特別な値: 動作(開く・app)の exe のアイコンを絵として出す(2026-11-29)。端末へは Art の印と PNG だけが行く。</summary>
    public const string ExeIcon = "exe";

    /// <summary>記号の名前の特別な値の頭: 自分の画像(img:&lt;印&gt;。中身は PictureStore)。端末へは exe と同じく Art の印と PNG だけが行く。</summary>
    public const string PicturePrefix = "img:";

    /// <summary>自分の画像の印(16 桁の 16 進)。画像でない記号と、形の違う物は null。</summary>
    public static string? PictureOf(string? icon) => icon is not null && PictureIcon().IsMatch(icon) ? icon[PicturePrefix.Length..] : null;

    [GeneratedRegex("^img:[0-9a-f]{16}\\z")]
    private static partial Regex PictureIcon();
}

public sealed record Panel
{
    public IReadOnlyList<PanelPageDef> Pages { get; init; } = [];
    public IReadOnlyList<PageRule> PageRules { get; init; } = [];

    /// <summary>
    /// 読み込んだ値を直す。null の一覧は空に、行と列の範囲の外は近い方の端に、色の名前が無効なら gray に、
    /// 形の合わない sha256 の承認は「未承認」に戻す(FR-30 の仮決め: 壊れた承認を信じない)。
    /// 手で書いたファイルの、空の ID と前に出た物と同じ ID には新しい ID を付ける(押下も編集も ID だけで引くので、別のボタンが動く)。ボタンの位置は PanelPageDef.Normalize。
    /// </summary>
    public Panel Normalize()
    {
        var pages = (Pages ?? []).Where(p => p is not null).SelectMany(p => p.Normalize()).ToList();
        var ids = new OwnIds(pages.SelectMany(p => p.Buttons.Select(b => b.Id).Prepend(p.Id))); // ページとボタンで 1 つ(PanelRules.CheckPanel と同じ)
        if (pages.Count > 0 && pages.All(p => p.Folder))
        {
            pages[0] = pages[0] with { Folder = false }; // 全部がフォルダだと、端末に何も出ない
        }

        pages = pages.Select(p => p with { Id = ids.Of(p.Id) }).ToList(); // ページが先: ページへ移る動作と PageRules の行き先なので、同じ ID のボタンに譲らない
        return this with
        {
            Pages = pages.Select(p => p with { Buttons = p.Buttons.Select(b => b with { Id = ids.Of(b.Id) }).ToList() }).ToList(),
            PageRules = (PageRules ?? []).Where(r => r is not null && !string.IsNullOrEmpty(r.Exe) && !string.IsNullOrEmpty(r.PageId))
                .Select(r => r with { Exe = r.Exe.ToLowerInvariant() }).ToList(),
        };
    }

    /// <summary>
    /// 端末へ送る見た目だけの形(D-12・AC-7)。On のトグルは B の見た目(null の項目は A の物)で出す。
    /// 状態を持つ Live の付いたトグルは On を見ず、A の見た目を Label・Color・Icon に、B の見た目を On* に入れる(端末が状態で差し替える。2026-11-29)。
    /// 押している間だけのボタン(キー・マイクを切る)には hold = 真を、音量のつまみには dial = 真を、キーのつまみには turn = 真を、長く押した時に動く物のあるボタン(タイマーの「戻す」も)には long = 真を、フォルダのページには folder = 真を付ける(中身は載せない)。記号の exe と自分の画像は送らない(絵の印 Art・OnArt は DeskHub が入れる)。
    /// 固定ボタンは、ほかのページにも同じ ID で入る(PanelPins.Shown)。
    /// </summary>
    public PanelLayoutMsg ToLayout() => new(this.Shown().Select(p => new PanelPage(p.Id, p.Name, p.Rows, p.Cols, p.Buttons.Select(LayoutOf).ToList(), p.Folder ? true : null)).ToList());

    private static PanelButton LayoutOf(PanelButtonDef b)
    {
        var (raw, on) = IconsOf(b);
        var icon = Named(raw);
        var look = b.Action switch
        {
            ToggleAction t when LiveSources.HasState(b.Live) => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, OnLabel: t.LabelB, OnColor: t.ColorB, OnIcon: Named(on)),
            ToggleAction { On: true } t => new PanelButton(b.Id, b.Row, b.Col, t.LabelB ?? b.Label, t.ColorB ?? b.Color, icon),
            { WhileHeld: true } => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, true),
            AudioAction { Dial: true } a => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, Dial: true, Mid: a.Command == "balance" ? true : null),
            KeyDialAction => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon, Turn: true),
            _ => new PanelButton(b.Id, b.Row, b.Col, b.Label, b.Color, icon),
        };
        return b.ActionFor(longPress: true) is null ? look : look with { Long = true };
    }

    /// <summary>今出す記号と、状態が真の間の記号(設定に書いてある値のまま)。On のトグルは B の物(無ければ A の物)。</summary>
    internal static (string? Icon, string? On) IconsOf(PanelButtonDef b) => b.Action switch
    {
        ToggleAction t when LiveSources.HasState(b.Live) => (b.Icon, t.IconB),
        ToggleAction { On: true, IconB: { } icon } => (icon, null),
        _ => (b.Icon, null),
    };

    // 端末が名前で知っている記号だけ(exe と自分の画像は、代わりに絵の印を送る)
    private static string? Named(string? icon) => icon == PanelLimits.ExeIcon || PanelLimits.PictureOf(icon) is not null ? null : icon;

    /// <summary>設定が指している自分の画像の印(重なりなし)。</summary>
    public IReadOnlyList<string> Pictures() => Pages.SelectMany(p => p.Buttons).SelectMany(b => new[] { b.Icon, (b.Action as ToggleAction)?.IconB })
        .Select(PanelLimits.PictureOf).OfType<string>().Distinct().ToList();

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

    /// <summary>スクリプトの動作をすべて「未承認」にした物(FR-12 の読み込み)。トグルの A・B とマルチのステップの中も、長く押した時の動作も戻す。</summary>
    public Panel WithoutApprovals() => this with
    {
        Pages = Pages.Select(p => p with
        {
            Buttons = p.Buttons.Select(b => b with { Action = Unapprove(b.Action), LongAction = b.LongAction is { } l ? Unapprove(l) : null }).ToList(),
        }).ToList(),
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

    /// <summary>フォルダ(2026-12-24): 端末は、スワイプとページの札に出さず、「ページへ移る」ボタンで開いた時だけ出す。偽なら書かない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Folder { get; init; }

    public IReadOnlyList<PanelButtonDef> Buttons { get; init; } = [];

    /// <summary>
    /// 読み込んだ値を直す。範囲の外のボタンと、前のボタンと同じマスのボタンは、左上から順に空いたマスへ置く(どちらも画面に出ないので、直すことも消すこともできない)。
    /// 1 枚に入らない分は、すぐ後ろに同じ名前と大きさのページを足して置く(ID は空。Panel.Normalize が付ける。フォルダにはしない: 開くボタンが無い)。捨てると、次の保存で元のファイルからも消える。
    /// </summary>
    public IReadOnlyList<PanelPageDef> Normalize()
    {
        var rows = Math.Clamp(Rows, PanelLimits.MinRows, PanelLimits.MaxRows);
        var cols = Math.Clamp(Cols, PanelLimits.MinCols, PanelLimits.MaxCols);
        var buttons = (Buttons ?? []).Where(b => b is not null).Select(b => b.Normalize()).ToList();
        var free = Enumerable.Range(0, rows).SelectMany(r => Enumerable.Range(0, cols).Select(c => (Row: r, Col: c))).ToList();
        var stays = buttons.Select(b => free.Remove((b.Row, b.Col))).ToList(); // 正しい場所の物が先
        List<PanelButtonDef> placed = [], rest = [];
        foreach (var (b, stay) in buttons.Zip(stays))
        {
            if (stay)
            {
                placed.Add(b);
            }
            else if (free.Count > 0)
            {
                placed.Add(b with { Row = free[0].Row, Col = free[0].Col });
                free.RemoveAt(0);
            }
            else
            {
                rest.Add(b);
            }
        }

        var page = this with { Id = Id ?? "", Name = Name ?? "", Rows = rows, Cols = cols, Buttons = placed };
        return [page, .. rest.Chunk(rows * cols).Select(more => page with { Id = "", Folder = false, Buttons = more.Select((b, i) => b with { Row = i / cols, Col = i % cols }).ToList() })];
    }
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

    [JsonConverter(typeof(ActionConverter))]
    public ButtonAction Action { get; init; } = new MediaAction();

    /// <summary>長く押した時の動作(2026-12-22)。無しは null で、書かない(古いファイルと同じ形)。付けられない組み合わせは PanelRules.CheckLong。</summary>
    [JsonConverter(typeof(ActionConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonAction? LongAction { get; init; }

    /// <summary>押し間違いを防ぐ: 短く押しても動かさず、長く押した時だけ Action を動かす(2026-12-22)。LongAction があってもこちらが勝つ。偽なら書かない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LongOnly { get; init; }

    /// <summary>固定: ほかのどのページでも、同じマスに出す(2026-12-25。出ない時の決まりは PanelPins)。偽なら書かない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pinned { get; init; }

    /// <summary>短い押下を断るボタンか(長く押すことに自分の意味がある動作には当てはまらない)。</summary>
    [JsonIgnore]
    public bool NeedsLongPress => LongOnly && !Action.OwnTouch;

    /// <summary>押し方に合う動作。長く押した時に動く物が無いボタンの longPress は null(タイマーは同じ動作 = 0 に戻す)。短い押下を断るかは NeedsLongPress。</summary>
    public ButtonAction? ActionFor(bool longPress) => !longPress || NeedsLongPress || Action is TimerAction ? Action : Action.OwnTouch ? null : LongAction;

    public PanelButtonDef Normalize() => this with
    {
        Id = Id ?? "",
        Label = Label ?? "",
        Color = PanelLimits.Colors.Contains(Color) ? Color : "gray",
        Icon = string.IsNullOrEmpty(Icon) ? null : Icon,
        Live = string.IsNullOrEmpty(Live) ? null : Live,
        Action = (Action ?? new MediaAction()).Normalize(),
        LongAction = LongAction?.Normalize(),
    };
}

/// <summary>前面のアプリの exe 名(小文字)→ ページの ID(FR-11)。</summary>
public sealed record PageRule
{
    public string Exe { get; init; } = "";
    public string PageId { get; init; } = "";

    /// <summary>離れたら、替わる前の画面へ戻す(AutoScreens)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Back { get; init; }
}

/// <summary>
/// 読めない動作(新しい版の種類・手で直した間違い)。元の JSON のまま持ち、保存でそのまま書き戻す。押しても何も実行せず not_found を返す。
/// トグルやマルチの中の 1 つが読めない時は、そのトグル・マルチごとこれになる(半分だけ実行しない)。
/// </summary>
public sealed record UnknownAction(JsonElement Raw) : ButtonAction
{
    [JsonIgnore]
    public override Operation Op => Operation.ButtonPage; // 注入しない種類(PanelRunner が何も呼ばずに断る)

    public override ButtonAction Normalize() => this;
}

/// <summary>ボタンの動作 1 つの読み書き。読めない動作で設定のファイル全体を壊れた物にしない(2026-12-22。仕様書 FR-30 からの変更)。</summary>
internal sealed class ActionConverter : JsonConverter<ButtonAction>
{
    public override ButtonAction? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var raw = JsonElement.ParseValue(ref reader);
        try
        {
            return raw.Deserialize<ButtonAction>(options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) // "type" の無い動作は NotSupportedException で来る
        {
            return new UnknownAction(raw);
        }
    }

    public override void Write(Utf8JsonWriter writer, ButtonAction value, JsonSerializerOptions options)
    {
        if (value is UnknownAction unknown)
        {
            unknown.Raw.WriteTo(writer);
        }
        else
        {
            JsonSerializer.Serialize(writer, value, options);
        }
    }
}

/// <summary>ボタンの動作。JSON では "type" で種類を見分ける(§9.2)。知らない種類は UnknownAction(PanelFile の読み込みでは JsonException)。</summary>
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
[JsonDerivedType(typeof(SoundAction), "sound")]
[JsonDerivedType(typeof(TimerAction), "timer")]
[JsonDerivedType(typeof(CloseAction), "close")]
[JsonDerivedType(typeof(KeyDialAction), "keyDial")]
[JsonDerivedType(typeof(ObsAction), "obs")]
public abstract record ButtonAction
{
    [JsonIgnore]
    public abstract Operation Op { get; }

    /// <summary>端末のボタンを押している間だけ効く動作か(押して話すキー・押している間だけマイクを切る)。HoldKeys が扱う。長く押した時の動作とは一緒に使えない。</summary>
    [JsonIgnore]
    public virtual bool WhileHeld => false;

    /// <summary>長く押すことに自分の意味がある動作か(押している間だけの動作・長く押すと戻すタイマー・なぞるつまみ)。長く押した時の動作と、押し間違いを防ぐ(LongOnly)は一緒に使えない。</summary>
    [JsonIgnore]
    public virtual bool OwnTouch => WhileHeld;

    /// <summary>押した時に実行されうる物(トグルは A・B、マルチはステップ、ほかは自分だけ)。</summary>
    public IReadOnlyList<ButtonAction> Parts() => this switch
    {
        ToggleAction t => [t.A, t.B],
        MultiAction m => [.. m.Steps.Select(s => s.Action)],
        _ => [this],
    };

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

    public override ButtonAction Normalize() => this with { Kind = Kind ?? "", Target = Target ?? "", Args = (Args ?? []).Where(a => a is not null).ToList() };
}

public sealed record KeysAction : ButtonAction
{
    /// <summary>端末のボタンを押している間だけキーを押したままにする(Discord のプッシュトゥトークなど。ステップはちょうど 1 つ)。偽なら書かない(古いファイルと同じ形)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hold { get; init; }

    public IReadOnlyList<KeyStep> Steps { get; init; } = [];

    [JsonIgnore]
    public override Operation Op => Operation.ButtonKeys;

    [JsonIgnore]
    public override bool WhileHeld => Hold;

    public override ButtonAction Normalize() => this with
    {
        Steps = (Steps ?? []).Where(s => s is not null).Select(s => s.Normalize()).ToList(),
    };
}

/// <param name="Mods">ctrl・shift・alt・win の組み合わせ(小文字)。</param>
/// <param name="Key">§9.4 の名前(A・F5・PageUp など)。</param>
public sealed record KeyStep
{
    public IReadOnlyList<string> Mods { get; init; } = [];
    public string Key { get; init; } = "";

    public KeyStep Normalize() => this with { Mods = (Mods ?? []).Where(m => m is not null).Select(m => m.ToLowerInvariant()).ToList(), Key = Key ?? "" };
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
        var s = this with { Path = Path ?? "", Args = (Args ?? []).Where(a => a is not null).ToList(), Sha256 = (Sha256 ?? "").ToLowerInvariant() };
        return s.Sha256.Length == 0 || PanelLimits.IsSha256(s.Sha256) ? s : s.Unapproved();
    }
}
