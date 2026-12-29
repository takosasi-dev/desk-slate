// 動作の一覧の中身(パネルの編集): 並び・塊・名前・1 行の説明・よみ・記号・置いた時の名前と色と記号・最初の形。画面は持たない。
// 動作の型は 16 種類(Kind)だが、一覧では目的で分けて 45 行にする(「開く」はアプリ・ファイル・フォルダ・Web、音量は上げる・下げる…)。
// 文言は Act_(名前。ボタンのラベルにもなるので 20 文字まで)・ActLabel_(置いた時のラベルが、名前と違う物だけ)・ActLine_(説明)・ActYomi_(よみ)・ActGroup_(塊)に鍵を付けた物。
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

    /// <summary>置いた時に付ける値の表示(出力先を切り替えるボタンに、今の出力先の名前)。</summary>
    public string? Live => key == "output" ? "output" : null;

    public string Name => Strings.Get("Act_" + key);

    /// <summary>置いた時のラベル。ふつうは名前と同じ(名前だけでは、端末で回す向きが分からない物に、別の物がある)。</summary>
    public string Label => Strings.TryGet("ActLabel_" + key) ?? Name;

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
        new("open", "close", "close", Glyphs.Close, "gray", "close", _ => new CloseAction()),
        new("input", "keys", "keys", Glyphs.Keyboard, "orange", "keyboard", _ => new KeysAction()),
        new("input", "hold", "keys", Glyphs.Down, "orange", "keyboard", _ => new KeysAction { Hold = true }),
        new("input", "keyDial", "keyDial", "\uE7AD", "orange", "keyboard", _ => new KeyDialAction()),
        new("input", "text", "text", Glyphs.Text, "orange", "text", _ => new TextAction()),
        Audio("mute", Glyphs.Mute, "red", "mute", new AudioAction()),
        Audio("volUp", Glyphs.PanelIcons["volumeUp"], "teal", "volumeUp", new AudioAction { Command = "up" }),
        Audio("volDown", Glyphs.PanelIcons["volumeDown"], "teal", "volumeDown", new AudioAction { Command = "down" }),
        Audio("volDial", "\uE8CB", "teal", "volumeUp", new AudioAction { Command = "dial" }),
        Audio("balance", Glyphs.Switch, "teal", "headphones", new AudioAction { Command = "balance" }), // 声のアプリは PanelEditor が見当を付けるか、欄で選ぶ
        Audio("volSet", "\uE994", "teal", "volumeUp", new AudioAction { Command = "set", Level = 50 }),
        Audio("output", "\uE7F6", "teal", "headphones", new AudioAction { Command = "output" }),
        Audio("mic", Glyphs.PanelIcons["mic"], "red", "mic", new AudioAction { Target = "mic" }),
        Audio("micHold", Glyphs.PanelIcons["micOff"], "red", "micOff", new AudioAction { Target = "mic", Command = "hold" }),
        Audio("preset", Glyphs.Mixer, "teal", "star", new AudioAction { Command = "preset" }),
        new("sound", "sound", "sound", Glyphs.Sound, "purple", "sound", _ => new SoundAction()),
        new("sound", "soundStop", "sound", Glyphs.Stop, "red", "stop", _ => new SoundAction { Command = "stopAll" }),
        Media("playPause", "play"),
        Media("next", "next"),
        Media("prev", "prev"),
        Obs("obsStream", Glyphs.PanelIcons["web"], "red", "web", "stream"),
        Obs("obsRecord", Glyphs.Record, "red", "record", "record"),
        Obs("obsRecordPause", "\uE769", "orange", "pause", "recordPause"),
        Obs("obsScene", Glyphs.Layers, "blue", "layers", "scene"),
        Obs("obsMute", Glyphs.Mute, "red", "mute", "mute"),
        Obs("obsReplay", "\uE72C", "teal", "refresh", "replay"),
        Obs("obsReplaySave", Glyphs.Save, "teal", "save", "replaySave"),
        Obs("obsVirtualCam", Glyphs.Camera, "purple", "camera", "virtualCam"),
        new("screen", "page", "page", Glyphs.Page, "purple", "pages", page => new PageAction { PageId = page }),
        new("screen", "folder", "page", Glyphs.PanelIcons["folder"], "yellow", "folder", page => new PageAction { PageId = page }), // 行き先のページは PanelEditor が一緒に作る
        new("screen", "tab", "app", Glyphs.Device, "purple", "home", _ => new AppAction { Tab = "panel" }),
        new("screen", "panic", "app", Glyphs.Stop, "red", "power", _ => new AppAction { Command = "panic" }),
        new("time", "timer", "timer", "\uE823", "orange", "timer", _ => new TimerAction()),
        new("time", "stopwatch", "timer", Glyphs.Timer, "orange", "stopwatch", _ => new TimerAction { Kind = "stopwatch" }),
        new("time", "counter", "timer", Glyphs.Add, "orange", "plus", _ => new TimerAction { Kind = "counter" }),
        new("script", "script", "script", Glyphs.Script, "green", "terminal", _ => new ScriptAction()),
        new("power", "lock", "power", Glyphs.PanelIcons["lock"], "gray", "lock", _ => new PowerAction()),
        new("power", "sleep", "power", Glyphs.PanelIcons["sleep"], "gray", "sleep", _ => new PowerAction { Command = "sleep" }),
        new("combo", "toggle", "toggle", Glyphs.Toggle, "teal", "toggle", _ => new ToggleAction()),
        new("combo", "multi", "multi", Glyphs.Layers, "purple", "layers", _ => new MultiAction { Steps = [new MultiStep()] }),
        new("combo", "random", "multi", "\uE8B1", "purple", "shuffle", _ => new MultiAction { Random = true, Steps = [new MultiStep()] }),
    ];

    /// <summary>
    /// 長く押した時の動作に選べる物。トグル(どちらの側かをボタンに 1 つだけ覚える)、押し方に自分の意味がある物(押している間だけ・つまみ・タイマー類)、
    /// フォルダ(ページも一緒に作る。できたフォルダへは「ページへ移る」で行ける)は選べない。
    /// </summary>
    public static readonly IReadOnlyList<ActionItem> Long = [.. All.Where(i => i.Key is not ("toggle" or "folder") && !i.Make("").OwnTouch)];

    /// <summary>トグルの側とマルチのステップに入れられる物(長く押した時に選べる物から、マルチを除く)。</summary>
    public static readonly IReadOnlyList<ActionItem> Inner = [.. Long.Where(i => i.Kind != "multi")];

    public static ActionItem Get(string key) => All.First(i => i.Key == key);

    /// <summary>この動作に当たる行。無ければ null(メディアのキーの音量とミュート・読めない動作)。panel を渡すと、フォルダのページへ移る物は「フォルダ」の行。</summary>
    public static ActionItem? Of(ButtonAction? action, Panel? panel = null)
    {
        var key = action switch
        {
            OpenAction { Kind: "app" } => "openApp",
            OpenAction { Kind: "file" } => "openFile",
            OpenAction { Kind: "folder" } => "openFolder",
            OpenAction => "openUrl",
            KeysAction k => k.Hold ? "hold" : "keys",
            KeyDialAction => "keyDial",
            TextAction => "text",
            AudioAction { Command: "preset" } => "preset",
            AudioAction { Command: "output" } => "output",
            AudioAction { Command: "dial" } => "volDial",
            AudioAction { Command: "balance" } => "balance",
            AudioAction { Command: "set" } => "volSet",
            AudioAction { Command: "hold" } => "micHold",
            AudioAction { Target: "mic" } => "mic",
            AudioAction { Command: "up" } => "volUp",
            AudioAction { Command: "down" } => "volDown",
            AudioAction => "mute",
            MediaAction m => m.Command,
            PageAction p => panel?.Pages.Any(x => x.Folder && x.Id == p.PageId) == true ? "folder" : "page",
            AppAction a => a.Command == "panic" ? "panic" : "tab",
            ScriptAction => "script",
            PowerAction p => p.Command,
            SoundAction s => s.Command == "stopAll" ? "soundStop" : "sound",
            TimerAction t => t.Kind is "stopwatch" or "counter" ? t.Kind : "timer",
            CloseAction => "close",
            ObsAction { Command.Length: > 0 } o => "obs" + char.ToUpperInvariant(o.Command[0]) + o.Command[1..],
            ToggleAction => "toggle",
            MultiAction m => m.Random ? "random" : "multi",
            _ => null,
        };
        return key is null || (action is MediaAction && key == "mute") ? null : All.FirstOrDefault(i => i.Key == key);
    }

    /// <summary>右の欄とステップの行に出す、動作の名前。</summary>
    public static string NameOf(ButtonAction action, Panel? panel = null) =>
        Of(action, panel)?.Name
        ?? (action is MediaAction m ? Strings.TryGet("Media_" + m.Command) : null)
        ?? Strings.Get("Kind_" + PanelEditor.KindName(action));

    /// <summary>絞り込み: 空白で区切った語の全部に当たる行。</summary>
    public static IEnumerable<ActionItem> Search(IEnumerable<ActionItem> items, string text)
    {
        var words = FieldKit.Words(text);
        return items.Where(i => words.All(i.Has));
    }

    /// <summary>この種類の動作を、PC の「安全」の画面(OBS は「設定」)で切っているか。</summary>
    public static bool IsOff(string kind, Settings s) => kind switch
    {
        "keys" or "keyDial" or "text" => !s.AllowKeyActions,
        "script" => !s.AllowScriptActions,
        "power" => !s.AllowPowerActions,
        "obs" => !s.Obs.Enabled,
        _ => false,
    };

    /// <summary>
    /// 動作を替えた時・行き先が決まった時の見た目。前の動作の既定のまま(か空・新しいボタンの初期の名前)の物だけを、項目ごとに新しい物へ。手で直した物は変えない。
    /// アプリのアイコン(exe)は「アプリを開く」に自動で付く物なので、既定と同じに見る(残すと、ほかの動作では登録できない)。label と icon は、行の既定と違う物にする時。
    /// </summary>
    public static PanelButtonDef Dress(PanelButtonDef d, ActionItem? before, ActionItem after, string? label = null, string? icon = null) => d with
    {
        Label = d.Label.Length == 0 || d.Label == Strings.Get("Btn_NewLabel") || d.Label == before?.Label ? label ?? after.Label : d.Label,
        Color = d.Color == before?.Color || Untouched(d) ? after.Color : d.Color,
        Icon = d.Icon == before?.Icon || (d.Icon == PanelLimits.ExeIcon && before?.Key == "openApp") || Untouched(d) ? icon ?? after.Icon : d.Icon,
        Live = d.Live == before?.Live ? after.Live : d.Live,
    };

    // 新しいボタンの初期の見た目(灰・記号なし)
    private static bool Untouched(PanelButtonDef d) => d is { Color: "gray", Icon: null };

    private static ActionItem Open(string key, string kind, string color, string? icon) =>
        new("open", key, "open", icon is null ? Glyphs.Open : Glyphs.PanelIcons[icon], color, icon, _ => new OpenAction { Kind = kind, FocusIfRunning = kind == "app" });

    private static ActionItem Audio(string key, string glyph, string color, string icon, AudioAction action) => new("audio", key, "audio", glyph, color, icon, _ => action);

    private static ActionItem Obs(string key, string glyph, string color, string icon, string command) => new("obs", key, "obs", glyph, color, icon, _ => new ObsAction { Command = command });

    private static ActionItem Media(string command, string icon) => new("media", command, "media", Glyphs.PanelIcons[icon], "green", icon, _ => new MediaAction { Command = command });
}
