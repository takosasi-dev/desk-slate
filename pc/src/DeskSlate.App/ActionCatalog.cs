// 動作の一覧の中身(パネルの編集): 並び・塊・名前・1 行の説明・よみ・記号・置いた時の名前と色と記号・最初の形。画面は持たない。
// 動作の型は 11 種類(Kind)だが、一覧では目的で分けて 23 行にする(「開く」はアプリ・ファイル・フォルダ・Web、音量は上げる・下げる…)。
// 文言は Act_(名前。ボタンのラベルにもなるので 20 文字まで)・ActLine_(説明)・ActYomi_(よみ)・ActGroup_(塊)に鍵を付けた物。
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>動作の一覧の 1 行の元。</summary>
internal sealed class ActionItem(string group, string key, string kind, string glyph, string color, string? icon, Func<string, ButtonAction> make)
{
    public string Group => group;

    public string Key => key;

    /// <summary>動作の型の名前(open・keys…)。PC でオフかどうかはこれで決まる。</summary>
    public string Kind => kind;

    public string Glyph => glyph;

    /// <summary>置いた時の色と記号。</summary>
    public string Color => color;

    public string? Icon => icon;

    public string Name => Strings.Get("Act_" + key);

    public string Line => Strings.Get("ActLine_" + key);

    /// <summary>最初の形。pageId は「ページへ移る」の最初の行き先。</summary>
    public ButtonAction Make(string pageId) => make(pageId);

    /// <summary>名前・説明・よみ・塊の名前のどれかに、この語があるか(大文字小文字・ひらがなカタカナ・全角半角は同じに見る)。</summary>
    public bool Has(string word) => new[] { Name, Line, Strings.Get("ActYomi_" + key), Strings.Get("ActGroup_" + group) }
        .Any(t => FieldKit.Has(t, word));
}

internal static class ActionCatalog
{
    /// <summary>一覧の並び(塊ごとに続いている)。</summary>
    public static readonly IReadOnlyList<ActionItem> All =
    [
        Open("openApp", "app", "blue", null),
        Open("openFile", "file", "gray", "file"),
        Open("openFolder", "folder", "yellow", "folder"),
        Open("openUrl", "url", "blue", "web"),
        new("input", "keys", "keys", Glyphs.Keyboard, "orange", "keyboard", _ => new KeysAction()),
        new("input", "hold", "keys", Glyphs.Down, "orange", "keyboard", _ => new KeysAction { Hold = true }),
        new("input", "text", "text", Glyphs.Text, "orange", "text", _ => new TextAction()),
        Audio("mute", Glyphs.Mute, "red", "mute", new AudioAction()),
        Audio("volUp", Glyphs.PanelIcons["volumeUp"], "teal", "volumeUp", new AudioAction { Command = "up" }),
        Audio("volDown", Glyphs.PanelIcons["volumeDown"], "teal", "volumeDown", new AudioAction { Command = "down" }),
        Audio("mic", Glyphs.PanelIcons["mic"], "red", "mic", new AudioAction { Target = "mic" }),
        Audio("preset", Glyphs.Mixer, "teal", "star", new AudioAction { Command = "preset" }),
        Media("playPause", "play"),
        Media("next", "next"),
        Media("prev", "prev"),
        new("screen", "page", "page", Glyphs.Page, "purple", "pages", page => new PageAction { PageId = page }),
        new("screen", "tab", "app", Glyphs.Device, "purple", "home", _ => new AppAction { Tab = "panel" }),
        new("screen", "panic", "app", Glyphs.Stop, "red", "power", _ => new AppAction { Command = "panic" }),
        new("script", "script", "script", Glyphs.Script, "green", "terminal", _ => new ScriptAction()),
        new("power", "lock", "power", Glyphs.PanelIcons["lock"], "gray", "lock", _ => new PowerAction()),
        new("power", "sleep", "power", Glyphs.PanelIcons["sleep"], "gray", "sleep", _ => new PowerAction { Command = "sleep" }),
        new("combo", "toggle", "toggle", Glyphs.Toggle, "teal", "toggle", _ => new ToggleAction()),
        new("combo", "multi", "multi", Glyphs.Layers, "purple", "layers", _ => new MultiAction { Steps = [new MultiStep()] }),
    ];

    /// <summary>トグルの側とマルチのステップに入れられる物(トグルとマルチを入れない。押している間だけ押すキーも入れられない)。</summary>
    public static readonly IReadOnlyList<ActionItem> Inner = [.. All.Where(i => i.Key is not ("toggle" or "multi" or "hold"))];

    /// <summary>長く押した時の動作に選べる物。トグル(どちらの側かをボタンに 1 つだけ覚える)と、押している間だけ押すキー(押し方が重なる)は選べない。</summary>
    public static readonly IReadOnlyList<ActionItem> Long = [.. All.Where(i => i.Key is not ("toggle" or "hold"))];

    public static ActionItem Get(string key) => All.First(i => i.Key == key);

    /// <summary>この動作に当たる行。無ければ null(メディアのキーの音量とミュート・読めない動作)。</summary>
    public static ActionItem? Of(ButtonAction? action)
    {
        var key = action switch
        {
            OpenAction { Kind: "app" } => "openApp",
            OpenAction { Kind: "file" } => "openFile",
            OpenAction { Kind: "folder" } => "openFolder",
            OpenAction => "openUrl",
            KeysAction k => k.Hold ? "hold" : "keys",
            TextAction => "text",
            AudioAction { Command: "preset" } => "preset",
            AudioAction { Target: "mic" } => "mic",
            AudioAction { Command: "up" } => "volUp",
            AudioAction { Command: "down" } => "volDown",
            AudioAction => "mute",
            MediaAction m => m.Command,
            PageAction => "page",
            AppAction a => a.Command == "panic" ? "panic" : "tab",
            ScriptAction => "script",
            PowerAction p => p.Command,
            ToggleAction => "toggle",
            MultiAction => "multi",
            _ => null,
        };
        return key is null || (action is MediaAction && key == "mute") ? null : All.FirstOrDefault(i => i.Key == key);
    }

    /// <summary>右の欄とステップの行に出す、動作の名前。</summary>
    public static string NameOf(ButtonAction action) =>
        Of(action)?.Name
        ?? (action is MediaAction m ? Strings.TryGet("Media_" + m.Command) : null)
        ?? Strings.Get("Kind_" + PanelEditor.KindName(action));

    /// <summary>絞り込み: 空白で区切った語の全部に当たる行。</summary>
    public static IEnumerable<ActionItem> Search(IEnumerable<ActionItem> items, string text)
    {
        var words = FieldKit.Words(text);
        return items.Where(i => words.All(i.Has));
    }

    /// <summary>この種類の動作を、PC の「安全」の画面で切っているか。</summary>
    public static bool IsOff(string kind, Settings s) => kind switch
    {
        "keys" or "text" => !s.AllowKeyActions,
        "script" => !s.AllowScriptActions,
        "power" => !s.AllowPowerActions,
        _ => false,
    };

    /// <summary>
    /// 動作を替えた時・行き先が決まった時の見た目。前の動作の既定のまま(か空・新しいボタンの初期の名前)の物だけを、項目ごとに新しい物へ。手で直した物は変えない。
    /// アプリのアイコン(exe)は「アプリを開く」に自動で付く物なので、既定と同じに見る(残すと、ほかの動作では登録できない)。
    /// </summary>
    public static PanelButtonDef Dress(PanelButtonDef d, ActionItem? before, string label, string? color, string? icon) => d with
    {
        Label = d.Label.Length == 0 || d.Label == Strings.Get("Btn_NewLabel") || d.Label == before?.Name ? label : d.Label,
        Color = color is not null && (d.Color == before?.Color || Untouched(d)) ? color : d.Color,
        Icon = d.Icon == before?.Icon || (d.Icon == PanelLimits.ExeIcon && before?.Key == "openApp") || Untouched(d) ? icon : d.Icon,
    };

    // 新しいボタンの初期の見た目(灰・記号なし)
    private static bool Untouched(PanelButtonDef d) => d is { Color: "gray", Icon: null };

    private static ActionItem Open(string key, string kind, string color, string? icon) =>
        new("open", key, "open", icon is null ? Glyphs.Open : Glyphs.PanelIcons[icon], color, icon, _ => new OpenAction { Kind = kind, FocusIfRunning = kind == "app" });

    private static ActionItem Audio(string key, string glyph, string color, string icon, AudioAction action) => new("audio", key, "audio", glyph, color, icon, _ => action);

    private static ActionItem Media(string command, string icon) => new("media", command, "media", Glyphs.PanelIcons[icon], "green", icon, _ => new MediaAction { Command = command });
}
