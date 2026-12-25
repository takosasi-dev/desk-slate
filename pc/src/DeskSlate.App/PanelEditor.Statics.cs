// パネルの編集の、画面を持たない決まり: 色のブラシ・承認の要る数・動作の中の直す所・種類の名前と短い文・誤りと結果の文・引数とキーの読み替え・ひな形・ファイルを選ぶ窓。
// ほかの画面(ミキサーの色・安全の画面の実行の記録・上の帯)と、確かめ(Smoke)も使う。
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using Microsoft.Win32;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

/// <summary>ファイルを選ぶ場面(確かめは偽の選び口を渡す)。</summary>
internal enum PickKind { App, File, Folder, Script, Picture, Sound, Export, Import }

public partial class PanelEditor
{
    internal static Brush InkOf(string color) => (Brush)Application.Current.FindResource("Btn" + Cap(color) + "Ink");

    internal static Brush FaceOf(string color) => (Brush)Application.Current.FindResource("Btn" + Cap(color) + "Face");

    /// <summary>色の名前の頭を大きく(Theme.xaml の Btn(名前)Ink・Btn(名前)Face)。知らない色は灰。</summary>
    internal static string Cap(string color) => PanelLimits.Colors.Contains(color) ? char.ToUpperInvariant(color[0]) + color[1..] : "Gray";

    /// <summary>承認の要るスクリプト(未承認と、承認の後に中身が変わった物)の数。帯と左の一覧の印に使う。ファイルを読み直す。</summary>
    internal static int NeedsApproval(Panel panel) =>
        panel.Pages.SelectMany(p => p.Buttons).Count(NeedsApproval);

    /// <summary>普段の動作か、長く押した時の動作に、承認の要るスクリプトがある。</summary>
    internal static bool NeedsApproval(PanelButtonDef b) => ActionsOf(b).Any(NeedsApproval);

    internal static bool NeedsApproval(ButtonAction action) => Parts(action).Any(NeedsOwnApproval);

    private static bool NeedsOwnApproval(ButtonAction action) =>
        action is ScriptAction s && StatusOf(s) is ScriptStatus.Unapproved or ScriptStatus.Changed;

    // 場所 → 前に読んだ事実。大きさと更新の時刻が同じなら使う(帯と印は設定や音量が変わるたびに描き直すので、毎回ハッシュを取ると大きい exe で画面が止まる)
    private static readonly Dictionary<string, ScriptFacts> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>画面に出す状態。実行の直前の照合は PanelRunner が毎回ファイルを読み直す(INV-6)。</summary>
    internal static ScriptStatus StatusOf(ScriptAction action) => ScriptApproval.StatusOf(action, path =>
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && Seen.TryGetValue(path, out var seen) && seen.Bytes == info.Length && seen.LastWriteUtc == info.LastWriteTimeUtc)
            {
                return seen;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        var facts = ScriptApproval.Inspect(path);
        if (facts is not null)
        {
            Seen[path] = facts;
        }

        return facts;
    });

    /// <summary>動作の中の、直す所の並び(トグルは A・B、マルチはステップ、ほかは自分だけ)。番号が、欄で直している所。</summary>
    internal static IReadOnlyList<ButtonAction> Parts(ButtonAction action) => action.Parts();

    /// <summary>part 番目を next に差し替えた動作(トグル・マルチでなければ next そのもの)。</summary>
    internal static ButtonAction Replace(ButtonAction root, int part, ButtonAction next) => root switch
    {
        ToggleAction t => part == 0 ? t with { A = next } : t with { B = next },
        MultiAction m when part < m.Steps.Count => m with { Steps = [.. m.Steps.Select((s, i) => i == part ? s with { Action = next } : s)] },
        _ => next,
    };

    /// <summary>動作の種類の名前(Kind_ の文言)。</summary>
    internal static string KindName(ButtonAction action) => action switch
    {
        OpenAction => "open",
        KeysAction => "keys",
        ScriptAction => "script",
        TextAction => "text",
        ToggleAction => "toggle",
        MultiAction => "multi",
        PageAction => "page",
        AudioAction => "audio",
        AppAction => "app",
        PowerAction => "power",
        MediaAction => "media",
        SoundAction => "sound",
        TimerAction => "timer",
        CloseAction => "close",
        KeyDialAction => "keyDial",
        ObsAction => "obs",
        _ => "unknown", // この版では読めない動作(UnknownAction)
    };

    /// <summary>音量と消音の対象の名前(全体・マイク・exe 名)。</summary>
    internal static string TargetName(string target) => target is "master" or "mic" ? Strings.Get("Audio_" + target) : target;

    /// <summary>ステップの並びに出す、動作の中身の短い文。</summary>
    internal static string Summary(ButtonAction action, Panel panel, IReadOnlyList<MixerPreset> presets) => action switch
    {
        OpenAction o => o.Target.Length > 0 ? o.Target : Strings.Get("Open_" + (o.Kind is "app" or "file" or "folder" ? o.Kind : "url")),
        KeysAction k => k.Steps.Count == 0 ? "-" : string.Join(", ", k.Steps.Select(s => string.Join("+", CapsOf(s)))),
        KeyDialAction d => string.Join(" / ", new[] { d.Up, d.Down }.Select(s => s.Key.Length == 0 ? "-" : string.Join("+", CapsOf(s)))),
        ScriptAction s => s.Path.Length > 0 ? Path.GetFileName(s.Path) : "-",
        TextAction t => t.Text.Length > 0 ? t.Text.ReplaceLineEndings(" ") : "-",
        PageAction p => panel.Pages.FirstOrDefault(x => x.Id == p.PageId)?.Name ?? "-",
        AudioAction { Command: "preset" } a => Strings.Format("Audio_PresetSummary", presets.FirstOrDefault(p => p.Id == a.Preset)?.Name ?? "-"),
        AudioAction { OwnTouch: true } a => a.WhileHeld ? "" : TargetName(a.Target),
        AudioAction { Command: "set" } a => $"{TargetName(a.Target)} {a.Level?.ToString(CultureInfo.InvariantCulture) ?? "-"}%",
        AudioAction { Command: "output" } a => a.Device is null ? "-" : string.Join(" / ", new[] { a.Device, a.Device2 }.OfType<DeviceRef>().Select(d => d.Name)),
        AudioAction a => $"{TargetName(a.Target)} {Strings.TryGet("Audio_" + a.Command) ?? a.Command}{(a.Command is "up" or "down" ? " " + a.Step.ToString(CultureInfo.InvariantCulture) : "")}",
        AppAction a => a.Command == "panic" ? Strings.Get("App_panic") : Strings.TryGet("Feature_" + a.Tab) ?? "-",
        PowerAction p => Strings.TryGet("Power_" + p.Command) ?? p.Command,
        MediaAction m => Strings.TryGet("Media_" + m.Command) ?? m.Command,
        SoundAction { Command: "play" } s => s.Path.Length > 0 ? Path.GetFileName(s.Path) : "-",
        CloseAction c => c.Exe.Length > 0 ? c.Exe : "-",
        ObsAction { Named: true } o => o.Name ?? "-",
        _ => "",
    };

    /// <summary>このボタンが登録できない理由の符号。登録できるなら null。</summary>
    internal static string? ErrorOf(PanelButtonDef b, Panel panel) => PanelRules.CheckLooks(b) ?? PanelRules.CheckAction(b.Action, panel) ?? PanelRules.CheckLong(b, panel);

    /// <summary>保存してあるのに、押しても動かない理由の文: 消したページ・消した音量プリセットへ向いている、手で書いたファイルの間違い。無ければ null。</summary>
    private static string? ProblemOf(PanelButtonDef b, Settings s) =>
        ErrorOf(b, s.Panel) is { } code ? ErrorText(code)
        : ActionsOf(b).SelectMany(Parts).Any(a => a is AudioAction { Command: "preset" } p && s.MixerPresets.All(x => x.Id != p.Preset)) ? Strings.Get("Audio_PresetGone")
        : null;

    /// <summary>誤りの符号(契約の表)を画面の文に。表で「出ない」とした符号と知らない符号は総称の文。</summary>
    internal static string ErrorText(string code) => Strings.TryGet("Err_" + code) ?? Strings.Get("Err_Generic");

    /// <summary>実行の結果(ok か §9.3 の reason)を画面の文に。「試す」と実行の記録で使う。</summary>
    internal static string ResultText(string result, string? detail) =>
        result == "ok" ? Strings.Get("Result_ok")
        : Strings.TryGet("Result_" + result) is { } t ? string.Format(Strings.Culture, t, detail ?? "")
        : Strings.Format("Result_Other", result);

    /// <summary>引数の欄の文字を並びに(空白で区切る、"" で囲めば空白を含められる)。</summary>
    internal static IReadOnlyList<string> SplitArgs(string text)
    {
        // ponytail: "" の中の \" は扱わない。要るようになったら CommandLineToArgvW の決まりに寄せる
        var args = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var ch in text)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (any)
                {
                    args.Add(cur.ToString());
                }

                cur.Clear();
                any = false;
            }
            else
            {
                cur.Append(ch);
                any = true;
            }
        }

        if (any)
        {
            args.Add(cur.ToString());
        }

        return args;
    }

    internal static string JoinArgs(IReadOnlyList<string> args) =>
        string.Join(' ', args.Select(a => a.Length == 0 || a.Any(char.IsWhiteSpace) ? $"\"{a}\"" : a));

    /// <summary>「キーを押して登録」が待っている間に押されたキーから 1 ステップ(Alt と一緒の時と、日本語入力の間のキーも)。</summary>
    internal static (KeyStep? Step, string? Code) StepOf(KeyEventArgs e) =>
        StepOf(e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key, Keyboard.Modifiers);

    /// <summary>押したキーから 1 ステップ。修飾キーだけの押下は (null, null)、§9.4 に無いキーは (null, unknown_key)。</summary>
    internal static (KeyStep? Step, string? Code) StepOf(Key key, ModifierKeys mods)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None)
        {
            return (null, null);
        }

        if (NameOf(key) is not { } name)
        {
            return (null, "unknown_key");
        }

        var m = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control))
        {
            m.Add("ctrl");
        }

        if (mods.HasFlag(ModifierKeys.Shift))
        {
            m.Add("shift");
        }

        if (mods.HasFlag(ModifierKeys.Alt))
        {
            m.Add("alt");
        }

        if (mods.HasFlag(ModifierKeys.Windows))
        {
            m.Add("win");
        }

        return (new KeyStep { Mods = m, Key = name }, null);
    }

    /// <summary>WPF のキーから §9.4 の名前。テンキーの Enter は WPF で Enter と見分けられないので Enter になる。</summary>
    internal static string? NameOf(Key key) => key switch
    {
        >= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.F1 and <= Key.F24 => "F" + (key - Key.F1 + 1).ToString(CultureInfo.InvariantCulture),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (key - Key.NumPad0).ToString(CultureInfo.InvariantCulture),
        Key.Return => "Enter",
        Key.Tab => "Tab",
        Key.Escape => "Esc",
        Key.Space => "Space",
        Key.Back => "Backspace",
        Key.Delete => "Delete",
        Key.Insert => "Insert",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Left => "Left",
        Key.Right => "Right",
        Key.Snapshot => "PrintScreen",
        Key.Decimal => "NumDecimal",
        Key.Add => "NumAdd",
        Key.Subtract => "NumSubtract",
        Key.Multiply => "NumMultiply",
        Key.Divide => "NumDivide",
        _ => null,
    };

    /// <summary>ステップの鍵帽(Ctrl・Shift・Alt・Win・主キー)。</summary>
    internal static IReadOnlyList<string> CapsOf(KeyStep step) =>
        [.. step.Mods.Select(m => m switch { "ctrl" => "Ctrl", "shift" => "Shift", "alt" => "Alt", "win" => "Win", _ => m }), step.Key];

    /// <summary>exe 名から拡張子を取った名前(ラベルの 20 文字まで)。</summary>
    internal static string LabelOfExe(string exe) => TrimLabel(Path.GetFileNameWithoutExtension(exe));

    /// <summary>ラベルの 20 文字(表示の 1 文字単位)までに切る。max は、前か後ろに言葉を足す時の残り。</summary>
    internal static string TrimLabel(string text, int max = PanelLimits.MaxLabel)
    {
        var name = new StringInfo(text);
        return name.LengthInTextElements > max ? name.SubstringByTextElements(0, max) : name.String;
    }

    /// <summary>exe 名を小文字にし、拡張子が無ければ .exe を足す(仮決め)。同じ exe の決まりは置き換える。</summary>
    internal static string NormalizeExe(string text)
    {
        var exe = text.Trim().ToLowerInvariant();
        return exe.Length == 0 || exe.Contains('.', StringComparison.Ordinal) ? exe : exe + ".exe";
    }

    /// <summary>ひな形の名前(Template_ の文言)。増やすときはここと TemplatePage に足す。</summary>
    internal static readonly string[] Templates = ["discord"];

    /// <summary>
    /// ひな形のページ(ラベルは今の表示言語)と、そのページへ切り替える前面のアプリの exe 名。ID は毎回新しく作る(重ならない)。
    /// Discord: F13〜F15 はキーボードに無いので他と重ならない。利用者が Discord のキー割り当てに同じキーを覚えさせて使う。
    /// </summary>
    internal static (PanelPageDef Page, string Exe) TemplatePage(string name)
    {
        if (name != "discord")
        {
            throw new ArgumentOutOfRangeException(nameof(name), name, "知らないひな形");
        }

        const string exe = "discord.exe";
        static PanelButtonDef B(int row, int col, string label, string color, string icon, ButtonAction action, string? live = null) =>
            new() { Id = Guid.NewGuid().ToString(), Row = row, Col = col, Label = Strings.Get(label), Color = color, Icon = icon, Action = action, Live = live };
        static KeysAction Key(string key, bool hold = false) => new() { Hold = hold, Steps = [new KeyStep { Key = key }] };
        var page = new PanelPageDef
        {
            Id = Guid.NewGuid().ToString(),
            Name = Strings.Get("Template_discord"),
            Rows = 3,
            Cols = 3,
            Buttons =
            [
                B(0, 0, "Tpl_PushToTalk", "green", "mic", Key("F13", hold: true)),
                B(0, 1, "Tpl_Mute", "red", "micOff", Key("F14")),
                B(0, 2, "Tpl_Deafen", "orange", "mute", Key("F15")),
                B(1, 0, "Tpl_Mic", "teal", "mic", new AudioAction { Target = "mic", Command = "toggleMute" }, "mute:mic"),
                B(1, 1, "Tpl_DiscordUp", "blue", "volumeUp", new AudioAction { Target = exe, Command = "up", Step = 5 }),
                B(1, 2, "Tpl_DiscordDown", "blue", "volumeDown", new AudioAction { Target = exe, Command = "down", Step = 5 }),
                B(2, 0, "Tpl_DiscordMute", "purple", "mute", new AudioAction { Target = exe, Command = "toggleMute" }, "mute:" + exe),
            ],
        };
        return (page, exe);
    }

    private static string? DefaultPick(PickKind kind)
    {
        if (kind == PickKind.Folder)
        {
            var folder = new OpenFolderDialog();
            return folder.ShowDialog() == true ? folder.FolderName : null;
        }

        if (kind == PickKind.Export)
        {
            var save = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "deskslate-panel.json" };
            return save.ShowDialog() == true ? save.FileName : null;
        }

        static string Only(IEnumerable<string> extensions)
        {
            var list = string.Join(';', extensions.Select(x => "*" + x));
            return list + "|" + list;
        }

        var open = new OpenFileDialog
        {
            Filter = kind switch
            {
                PickKind.App => "*.exe|*.exe",
                PickKind.Script => "*.ps1;*.bat;*.cmd;*.exe|*.ps1;*.bat;*.cmd;*.exe",
                PickKind.Picture => Only(PictureFile.Extensions),
                PickKind.Sound => Only(SoundAction.Extensions),
                PickKind.Import => "JSON (*.json)|*.json",
                _ => "*.*|*.*",
            },
        };
        return open.ShowDialog() == true ? open.FileName : null;
    }
}
