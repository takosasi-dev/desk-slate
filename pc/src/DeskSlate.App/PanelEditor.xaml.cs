// P3 パネルの編集(画面設計書 §3.3・仕様書 FR-5〜FR-12): ページ(ひな形から足すのも)・行と列・盤のマス(押して作る・引いて移す)・選んだボタンの欄(動作 11 種類と値の表示)・ページの切り替えの決まり・書き出しと読み込み。
// 選んだボタンは下書き(_draft)で持ち、PanelRules が誤りを返さない間だけ保存する。トグルの A・B とマルチのステップは同じ欄で直す(_part が今直している所)。文字の欄は離れた時か Enter で保存する。
// スクリプトの場所か引数を変えたら未承認に戻す。承認は確かめの重ねに出した ScriptFacts をそのまま Approve に渡す。確かめ(Smoke)のために、キーとマスの移動の中身は internal の関数に出してある。
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;
using Microsoft.Win32;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

/// <summary>盤の 1 マス。Selected だけが変わる(選び直しで盤を作り直さない = フォーカスを失わない)。</summary>
public sealed class PanelCell(int row, int col, PanelButtonDef? button, bool needsApproval, ImageSource? art = null) : INotifyPropertyChanged
{
    private bool _selected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Row { get; } = row;
    public int Col { get; } = col;
    public string? Id { get; } = button?.Id;
    public bool IsEmpty => Id is null;
    public string Label { get; } = button?.Label ?? "";
    public string? Glyph { get; } = Glyphs.IconOf(button?.Icon);

    /// <summary>記号 exe のボタンの絵(アプリのアイコン)。取れない・記号が exe でなければ null。</summary>
    public ImageSource? Art { get; } = art;
    public string KindGlyph { get; } = button is null ? "" : Glyphs.KindOf(button.Action);
    public bool NeedsApproval { get; } = needsApproval;
    public Brush? Ink { get; } = button is null ? null : PanelEditor.InkOf(button.Color);
    public Brush? Face { get; } = button is null ? null : PanelEditor.FaceOf(button.Color);

    /// <summary>面の縁: 色を薄くした線。</summary>
    public Brush? Edge { get; } = button is null ? null : new SolidColorBrush(((SolidColorBrush)PanelEditor.InkOf(button.Color)).Color) { Opacity = 0.45 };

    public string Tip { get; } = button is null ? Strings.Get("Panel_EmptyTip") : button.Label.Length > 0 ? button.Label : Strings.Get("Btn_NoLabel");

    /// <summary>UI オートメーションの行の名前(行-列 ラベル)。</summary>
    public override string ToString() => $"{Row + 1}-{Col + 1} {Tip}";

    /// <summary>見た目を決める値の全部。同じならマスを作り直さない(押している最中のマスが木から外れて Click が消えるのを防ぐ)。</summary>
    public string Look { get; } = button is null ? $"{row},{col}"
        : $"{row},{col}|{button.Id}|{button.Label}|{button.Color}|{button.Icon}|{Glyphs.KindOf(button.Action)}|{needsApproval}|{(art is null ? "" : (button.Action as OpenAction)?.Target)}";

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }
    }
}

/// <summary>キーの動作の 1 ステップ(番号と鍵帽の並び)。</summary>
public sealed record StepRow(string Number, IReadOnlyList<string> Caps);

/// <summary>マルチアクションのステップの 1 行(番号・種類の記号と名前・中身の短い文・後の待ち)。</summary>
public sealed record MultiRow(int Index, string Number, string Glyph, string Kind, string Summary, string Delay, bool Selected);

/// <summary>ページの切り替えの決まりの 1 行。</summary>
public sealed record RuleRow(string Exe, string PageName);

/// <summary>「動いているアプリから選ぶ」の 1 行(exe 名と窓の題)。</summary>
/// <remarks>record にしない: 並べ直しの後に、中身の同じ行の部品が UI オートメーションで古いまま残る(SafetyView の BlockedRow と同じ)。</remarks>
public sealed class RuleAppRow(string exe, string title)
{
    public string Exe { get; } = exe;

    public string Title { get; } = title;

    public override string ToString() => Exe;
}

/// <summary>「アプリから作る」「アプリが動いている」の一覧の 1 行(exe 名・窓の題・exe の場所)。場所が無いアプリは「アプリから作る」で選べない。</summary>
/// <remarks>record にしない(RuleAppRow と同じ理由)。</remarks>
public sealed class WindowAppRow(string exe, string title, string? path)
{
    public string Exe { get; } = exe;

    public string Title { get; } = title;

    public string? Path { get; } = path;

    /// <summary>「アプリから作る」で選べる(exe の場所が分かる)。</summary>
    public bool CanUse => !string.IsNullOrEmpty(Path);

    /// <summary>2 行目: 窓の題。場所を読めないアプリは、その事を前に付ける。</summary>
    public string Detail => CanUse ? Title : $"{Strings.Get("Open_NoPath")} - {Title}";

    public override string ToString() => Exe;
}

/// <summary>ファイルを選ぶ場面(確かめは偽の選び口を渡す)。</summary>
internal enum PickKind { App, File, Folder, Script, Export, Import }

public partial class PanelEditor : UserControl
{
    public static readonly DependencyProperty GridColumnsProperty =
        DependencyProperty.Register(nameof(GridColumns), typeof(int), typeof(PanelEditor), new PropertyMetadata(PanelLimits.DefaultCols));

    private static readonly string[] OpenKinds = ["app", "file", "folder", "url"];
    private static readonly string[] ActionKinds = ["open", "keys", "media", "script", "text", "toggle", "multi", "page", "audio", "app", "power"];

    /// <summary>トグルの側とマルチのステップに入れられる種類(トグルとマルチを入れない)。</summary>
    private static readonly string[] InnerKinds = [.. ActionKinds.Where(k => k is not ("toggle" or "multi"))];

    private readonly ObservableCollection<PanelCell> _cells = [];
    private int _part; // トグルの側(0 = A・1 = B)か、マルチのステップの番号。ほかの種類では 0
    private bool _manualTarget; // 音量の対象を「exe 名を入れる」にした
    private bool _manualLive; // 消音の状態の対象を「exe 名を入れる」にした
    private string? _outerMessage; // トグル・マルチの欄の文(B のラベル・ステップの待ちを保存しなかった理由)
    private (string, int, int)? _cellsShape;
    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private string? _pageId;
    private string? _selectedId;
    private PanelButtonDef? _draft;
    private object? _renderedKey;
    private bool _rendering;
    private string? _message; // 今直している動作の欄の文(保存しなかった理由。キーの 5 つ目・数字の欄など)
    private Point? _dragStart;

    // exe の場所 → アイコンの絵。ponytail: 消さない(編集した場所の数だけ。取れなかった null も覚えるので、起動し直すまで読み直さない)
    private readonly Dictionary<string, ImageSource?> _art = new(StringComparer.OrdinalIgnoreCase);

    public PanelEditor()
    {
        InitializeComponent();
        foreach (var c in PanelLimits.Colors)
        {
            var radio = new RadioButton { Style = (Style)FindResource("Swatch"), Tag = c, GroupName = "PanelColor", Background = FaceOf(c), BorderBrush = InkOf(c), ToolTip = Strings.Get("Color_" + c) };
            radio.Checked += OnColorChecked;
            ColorList.Children.Add(radio);
        }

        // B の側の色: 先頭は「A と同じ」(null)
        var same = new RadioButton { Style = (Style)FindResource("Swatch"), Tag = "", GroupName = "PanelColorB", ToolTip = Strings.Get("Toggle_SameAsA") };
        same.SetResourceReference(BackgroundProperty, "WellBrush");
        same.SetResourceReference(BorderBrushProperty, "LineHoverBrush");
        same.Checked += OnColorBChecked;
        ColorBList.Children.Add(same);
        foreach (var c in PanelLimits.Colors)
        {
            var radio = new RadioButton { Style = (Style)FindResource("Swatch"), Tag = c, GroupName = "PanelColorB", Background = FaceOf(c), BorderBrush = InkOf(c), ToolTip = Strings.Get("Color_" + c) };
            radio.Checked += OnColorBChecked;
            ColorBList.Children.Add(radio);
        }

        foreach (var radio in ColorBList.Children.OfType<RadioButton>())
        {
            radio.Margin = new Thickness(0, 0, 1, 6); // 9 個を欄の幅(284)の 1 行に収める
        }

        IconBox.Items.Add(Item("", Strings.Get("Icon_None"), null));
        IconBox.Items.Add(Item(PanelLimits.ExeIcon, Strings.Get("Icon_exe"), Glyphs.Apps)); // 開く・app のボタンだけ(B の側には無い)
        IconBBox.Items.Add(Item("", Strings.Get("Toggle_SameAsA"), null));
        foreach (var name in PanelLimits.Icons)
        {
            IconBox.Items.Add(Item(name, Strings.Get("Icon_" + name), Glyphs.IconOf(name)));
            IconBBox.Items.Add(Item(name, Strings.Get("Icon_" + name), Glyphs.IconOf(name)));
        }

        foreach (var k in ActionKinds)
        {
            KindBox.Items.Add(Item(k, Strings.Get("Kind_" + k), Glyphs.KindOf(NewAction(k))));
        }

        foreach (var k in InnerKinds)
        {
            SubKindBox.Items.Add(Item(k, Strings.Get("Kind_" + k), Glyphs.KindOf(NewAction(k))));
        }

        foreach (var k in OpenKinds)
        {
            OpenKindBox.Items.Add(Item(k, Strings.Get("Open_" + k), null));
        }

        foreach (var m in new[] { "playPause", "next", "prev", "volumeUp", "volumeDown", "mute" })
        {
            MediaBox.Items.Add(Item(m, Strings.Get("Media_" + m), null));
        }

        foreach (var c in new[] { "toggleMute", "up", "down", "preset" })
        {
            AudioCommandBox.Items.Add(Item(c, Strings.Get("Audio_" + c), null));
        }

        AppCommandBox.Items.Add(Item("openTab", Strings.Get("App_openTab"), Glyphs.Panel));
        AppCommandBox.Items.Add(Item("panic", Strings.Get("App_panic"), Glyphs.Stop));
        string[] tabGlyphs = [Glyphs.Panel, Glyphs.Mixer, Glyphs.Dashboard, Glyphs.Scan, Glyphs.Pad];
        for (var i = 0; i < DeskHub.FeatureNames.Count; i++)
        {
            AppTabBox.Items.Add(Item(DeskHub.FeatureNames[i], Strings.Get("Feature_" + DeskHub.FeatureNames[i]), tabGlyphs[i]));
        }

        PowerCommandBox.Items.Add(Item("lock", Strings.Get("Power_lock"), Glyphs.IconOf("lock")));
        PowerCommandBox.Items.Add(Item("sleep", Strings.Get("Power_sleep"), Glyphs.IconOf("sleep")));

        LiveBox.Items.Add(Item("", Strings.Get("Live_none"), null));
        foreach (var k in LiveSources.Fixed)
        {
            // media は動作の「メディア」と分けて「再生中の曲」
            LiveBox.Items.Add(Item(k, Strings.TryGet("Live_" + k) ?? Strings.Get("Kind_" + k), k == "media" ? Glyphs.Media : null));
        }

        LiveBox.Items.Add(Item("monitor", Strings.Get("Kind_monitor"), Glyphs.Monitor));
        LiveBox.Items.Add(Item("mute", Strings.Get("Live_mute"), Glyphs.Mute));
        LiveBox.Items.Add(Item("running", Strings.Get("Live_running"), Glyphs.Apps));

        // ひな形の選び: 先頭は「ひな形から足す」(選ぶと足して先頭に戻る)
        foreach (var box in new[] { TemplateBox, EmptyTemplateBox })
        {
            box.Items.Add(Item("", Strings.Get("Panel_FromTemplate"), Glyphs.Add));
            foreach (var t in Templates)
            {
                box.Items.Add(Item(t, Strings.Get("Template_" + t), null));
            }

            box.SelectedIndex = 0;
        }

        CellGrid.ItemsSource = _cells;
        SizeChanged += (_, e) => UseNarrow(e.NewSize.Width < NarrowBelow);
        RowsBox.ItemsSource = Enumerable.Range(PanelLimits.MinRows, PanelLimits.MaxRows - PanelLimits.MinRows + 1).ToList();
        ColsBox.ItemsSource = Enumerable.Range(PanelLimits.MinCols, PanelLimits.MaxCols - PanelLimits.MinCols + 1).ToList();
    }

    /// <summary>この幅より狭いと、右の欄を盤の下へ、ファイルの組を決まりの下へ回す(窓の最小幅 820 で盤に 8 列が入るように)。</summary>
    internal const double NarrowBelow = 760;

    /// <summary>狭い形と広い形を切り替える。</summary>
    internal void UseNarrow(bool narrow)
    {
        foreach (var (grid, second) in new (Grid, FrameworkElement)[] { (MainGrid, EditorCard), (BottomGrid, FileBox) })
        {
            grid.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 16);
            grid.ColumnDefinitions[2].Width = new GridLength(narrow ? 0 : 320);
            Grid.SetRow(second, narrow ? 1 : 0);
            Grid.SetColumn(second, narrow ? 0 : 2);
        }

        EditorCard.Margin = new Thickness(0, narrow ? 16 : 0, 0, 0);
    }

    /// <summary>盤の列の数(UniformGrid が見る)。</summary>
    public int GridColumns
    {
        get => (int)GetValue(GridColumnsProperty);
        set => SetValue(GridColumnsProperty, value);
    }

    /// <summary>ファイルを選ぶ口(既定は Windows のダイアログ)。確かめは偽を入れる。</summary>
    internal Func<PickKind, string?> Pick { get; set; } = DefaultPick;

    /// <summary>承認の時刻(確かめは決まった時刻を入れる)。</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>「キーを押して登録」が待っている。</summary>
    internal bool Capturing => CaptureButton.IsChecked == true;

    internal string? SelectedId => _selectedId;

    internal string? PageId => _pageId;

    internal PanelButtonDef? Draft => _draft;

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        _host = host;
        _ask = ask;
        Refresh(force: true);
    }

    // ===== 値から絵へ =====

    internal static Brush InkOf(string color) => (Brush)Application.Current.FindResource("Btn" + Cap(color) + "Ink");

    internal static Brush FaceOf(string color) => (Brush)Application.Current.FindResource("Btn" + Cap(color) + "Face");

    private static string Cap(string color) => PanelLimits.Colors.Contains(color) ? char.ToUpperInvariant(color[0]) + color[1..] : "Gray";

    /// <summary>承認の要るスクリプト(未承認と、承認の後に中身が変わった物)の数。帯と左の一覧の印に使う。ファイルを読み直す。</summary>
    internal static int NeedsApproval(Panel panel) =>
        panel.Pages.SelectMany(p => p.Buttons).Count(b => NeedsApproval(b.Action));

    private static bool NeedsApproval(ButtonAction action) => Parts(action).Any(NeedsOwnApproval);

    private static bool NeedsOwnApproval(ButtonAction action) =>
        action is ScriptAction s && ScriptApproval.StatusOf(s) is ScriptStatus.Unapproved or ScriptStatus.Changed;

    /// <summary>動作の中の、直す所の並び(トグルは A・B、マルチはステップ、ほかは自分だけ)。番号が _part。</summary>
    internal static IReadOnlyList<ButtonAction> Parts(ButtonAction action) => action switch
    {
        ToggleAction t => [t.A, t.B],
        MultiAction m => [.. m.Steps.Select(s => s.Action)],
        _ => [action],
    };

    /// <summary>part 番目を next に差し替えた動作(トグル・マルチでなければ next そのもの)。</summary>
    internal static ButtonAction Replace(ButtonAction root, int part, ButtonAction next) => root switch
    {
        ToggleAction t => part == 0 ? t with { A = next } : t with { B = next },
        MultiAction m when part < m.Steps.Count => m with { Steps = [.. m.Steps.Select((s, i) => i == part ? s with { Action = next } : s)] },
        _ => next,
    };


    /// <summary>動作の種類の名前(KindBox の Tag・Kind_ の文言)。</summary>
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
        _ => "media",
    };

    /// <summary>種類の最初の形(開く = URL、マルチ = メディアのステップ 1 つ、DeskSlate = パネルのタブ)。ページは pageId へ。</summary>
    internal static ButtonAction NewAction(string kind, string pageId = "") => kind switch
    {
        "open" => new OpenAction { Kind = "url", Target = "" },
        "keys" => new KeysAction(),
        "script" => new ScriptAction(),
        "text" => new TextAction(),
        "toggle" => new ToggleAction(),
        "multi" => new MultiAction { Steps = [new MultiStep()] },
        "page" => new PageAction { PageId = pageId },
        "audio" => new AudioAction(),
        "app" => new AppAction { Tab = "panel" },
        "power" => new PowerAction(),
        _ => new MediaAction(),
    };

    /// <summary>音量と消音の対象の名前(全体・マイク・exe 名)。</summary>
    internal static string TargetName(string target) => target is "master" or "mic" ? Strings.Get("Audio_" + target) : target;

    /// <summary>ステップの並びに出す、動作の中身の短い文。</summary>
    internal static string Summary(ButtonAction action, Panel panel, IReadOnlyList<MixerPreset> presets) => action switch
    {
        OpenAction o => o.Target.Length > 0 ? o.Target : Strings.Get("Open_" + (OpenKinds.Contains(o.Kind) ? o.Kind : "url")),
        KeysAction k => k.Steps.Count == 0 ? "-" : string.Join(", ", k.Steps.Select(s => string.Join("+", CapsOf(s)))),
        ScriptAction s => s.Path.Length > 0 ? Path.GetFileName(s.Path) : "-",
        TextAction t => t.Text.Length > 0 ? t.Text.ReplaceLineEndings(" ") : "-",
        PageAction p => panel.Pages.FirstOrDefault(x => x.Id == p.PageId)?.Name ?? "-",
        AudioAction { Command: "preset" } a => Strings.Format("Audio_PresetSummary", presets.FirstOrDefault(p => p.Id == a.Preset)?.Name ?? "-"),
        AudioAction a => $"{TargetName(a.Target)} {Strings.TryGet("Audio_" + a.Command) ?? a.Command}{(a.Command is "up" or "down" ? " " + a.Step.ToString(CultureInfo.InvariantCulture) : "")}",
        AppAction a => a.Command == "panic" ? Strings.Get("App_panic") : Strings.TryGet("Feature_" + a.Tab) ?? "-",
        PowerAction p => Strings.TryGet("Power_" + p.Command) ?? p.Command,
        MediaAction m => Strings.TryGet("Media_" + m.Command) ?? m.Command,
        _ => "",
    };

    /// <summary>今欄で直している動作(トグルなら A か B、マルチなら選んだステップ、ほかは根)。ステップが 0 なら null。</summary>
    internal ButtonAction? Current => _draft is { } d && Parts(d.Action) is { Count: > 0 } parts ? parts[Math.Clamp(_part, 0, parts.Count - 1)] : null;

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

    private static ComboBoxItem Item(string tag, string text, string? glyph)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null)
        {
            var g = new TextBlock { Text = glyph, Width = 22, Margin = new Thickness(0, 1, 6, 0) };
            g.SetResourceReference(StyleProperty, "Icon");
            g.FontSize = 14;
            sp.Children.Add(g);
        }

        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var item = new ComboBoxItem { Tag = tag, Content = sp };
        System.Windows.Automation.AutomationProperties.SetName(item, text); // 中身が文字列でないので、読み上げ用の名前は自分で付ける
        return item;
    }

    private static void Select(Selector box, string tag) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag);

    private static string? TagOf(Selector box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private static void SetText(TextBox box, string text)
    {
        if (box.Text != text)
        {
            box.Text = text; // 同じ文字なら触らない(打っている途中の欄の文字と位置を崩さない)
        }
    }

    private static void ShowError(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ===== 描く =====

    /// <summary>設定のパネルか、動作の種類のオンとオフが変わったときだけ描き直す(force で必ず)。</summary>
    internal void Refresh(bool force = false)
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        // プリセットは選びに出す所(ID・名前・デバイス名)だけ比べる(今のプリセットは音量を変えるたびに中身が書き換わる)
        var key = (s.Panel, s.AllowKeyActions, s.AllowScriptActions, s.AllowPowerActions, s.Monitors,
            string.Join('\n', s.MixerPresets.Select(p => $"{p.Id}\t{p.Name}\t{p.DeviceName}")));
        if (!force && Equals(key, _renderedKey))
        {
            return;
        }

        _renderedKey = key;
        Render(s);
    }

    private void Render(Settings s)
    {
        _rendering = true;
        try
        {
            var panel = s.Panel;
            var page = panel.Pages.FirstOrDefault(p => p.Id == _pageId) ?? panel.Pages.FirstOrDefault();
            _pageId = page?.Id;
            NoPagesPanel.Visibility = page is null ? Visibility.Visible : Visibility.Collapsed;
            PageArea.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
            PageBox.ItemsSource = panel.Pages;
            PageBox.SelectedItem = page;
            AddPageButton.IsEnabled = TemplateBox.IsEnabled = panel.Pages.Count < PanelLimits.MaxPages;

            var found = page?.Buttons.FirstOrDefault(b => b.Id == _selectedId);
            if (found is null)
            {
                _selectedId = null;
                _draft = null;
            }
            else if (_draft is null || _draft.Id != found.Id)
            {
                _draft = found;
            }
            else
            {
                _draft = WithSavedOn(_draft);
            }

            if (page is not null)
            {
                RowsBox.SelectedItem = page.Rows;
                ColsBox.SelectedItem = page.Cols;
                GridColumns = page.Cols;
                SyncCells(page);
            }
            else
            {
                _cells.Clear();
                _cellsShape = null;
            }

            RulesList.ItemsSource = panel.PageRules.Select(r => new RuleRow(r.Exe, panel.Pages.FirstOrDefault(p => p.Id == r.PageId)?.Name ?? "-")).ToList();
            RulesNone.Visibility = panel.PageRules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var rulePage = (RulePageBox.SelectedItem as PanelPageDef)?.Id;
            RulePageBox.ItemsSource = panel.Pages;
            RulePageBox.SelectedItem = panel.Pages.FirstOrDefault(p => p.Id == rulePage) ?? page;
            ShowEditor(s);
        }
        finally
        {
            _rendering = false;
        }
    }

    /// <summary>盤のマスをそろえる。ページと行と列が同じなら、見た目の変わったマスだけ差し替える(保存のたびに盤を作り直さない)。</summary>
    private void SyncCells(PanelPageDef page)
    {
        var shape = (page.Id, page.Rows, page.Cols);
        if (_cellsShape != shape)
        {
            _cells.Clear();
            _cellsShape = shape;
        }

        var i = 0;
        for (var r = 0; r < page.Rows; r++)
        {
            for (var c = 0; c < page.Cols; c++, i++)
            {
                var b = page.Buttons.FirstOrDefault(x => x.Row == r && x.Col == c);
                var cell = new PanelCell(r, c, b, b is not null && NeedsApproval(b.Action), ArtOf(b)) { Selected = b is not null && b.Id == _selectedId };
                if (i >= _cells.Count)
                {
                    _cells.Add(cell);
                }
                else if (_cells[i].Look != cell.Look)
                {
                    _cells[i] = cell;
                }
                else
                {
                    _cells[i].Selected = cell.Selected;
                }
            }
        }
    }

    /// <summary>記号 exe で、動作が開く・app のボタンの絵(host の IIconSource の PNG)。それ以外・取れなければ null。</summary>
    internal ImageSource? ArtOf(PanelButtonDef? b)
    {
        if (b is not { Icon: PanelLimits.ExeIcon, Action: OpenAction { Kind: "app", Target: { Length: > 0 } target } } || _host is not { } host)
        {
            return null;
        }

        if (!_art.TryGetValue(target, out var image))
        {
            _art[target] = image = Decode(host.Icons.PngFor(target));
        }

        return image;
    }

    private static BitmapImage? Decode(byte[]? png)
    {
        if (png is null)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            return null; // 壊れた PNG は絵なし(記号もなし。端末と同じ)
        }
    }

    /// <summary>選んだボタンの欄を下書きから描く。</summary>
    private void ShowEditor(Settings s)
    {
        var wasRendering = _rendering;
        _rendering = true;
        try
        {
            EditorEmpty.Visibility = _draft is null ? Visibility.Visible : Visibility.Collapsed;
            EditorBody.Visibility = _draft is null ? Visibility.Collapsed : Visibility.Visible;
            if (_draft is not { } d)
            {
                return;
            }

            PositionText.Text = $"{d.Row + 1}-{d.Col + 1}";
            SetText(LabelBox, d.Label);
            ShowLabelCount(d.Label);
            foreach (var radio in ColorList.Children.OfType<RadioButton>())
            {
                radio.IsChecked = (string)radio.Tag == d.Color;
            }

            // アプリのアイコンは開く・app のボタンだけ選べる(今それが付いていれば、選び直せるように残す)
            foreach (var item in IconBox.Items.OfType<ComboBoxItem>().Where(i => (string)i.Tag == PanelLimits.ExeIcon))
            {
                item.IsEnabled = d.Action is OpenAction { Kind: "app" } || d.Icon == PanelLimits.ExeIcon;
            }

            Select(IconBox, d.Icon ?? "");
            Select(KindBox, KindName(d.Action));
            _part = Math.Clamp(_part, 0, Math.Max(0, Parts(d.Action).Count - 1));
            var cur = Current;
            var kind = cur is null ? "" : KindName(cur);
            var nested = d.Action is ToggleAction or MultiAction;
            Show(OpenFields, kind == "open");
            Show(KeysFields, kind == "keys");
            Show(MediaFields, kind == "media");
            Show(ScriptFields, kind == "script");
            Show(TextFields, kind == "text");
            Show(PageFields, kind == "page");
            Show(AudioFields, kind == "audio");
            Show(AppFields, kind == "app");
            Show(PowerFields, kind == "power");
            Show(ToggleFields, d.Action is ToggleAction);
            Show(MultiFields, d.Action is MultiAction);
            Show(SubKindPanel, nested && cur is not null);
            Show(KindOffNote, kind switch { "keys" or "text" => !s.AllowKeyActions, "script" => !s.AllowScriptActions, "power" => !s.AllowPowerActions, _ => false });

            // 誤りの置き場: 見た目(ラベル・値・B の側)と、今直している動作と、トグル・マルチ全体(今の所の誤りと違うとき)
            var looks = PanelRules.CheckLooks(d);
            var act = PanelRules.CheckAction(d.Action, s.Panel);
            var curAct = cur is null ? null : PanelRules.CheckAction(cur, s.Panel);
            var outer = act is not null && act != curAct ? ErrorText(act) : null;
            var looksOnB = looks is not null && d.Action is ToggleAction && PanelRules.CheckLooks(d with { Action = new MediaAction() }) is null;
            var curText = _message ?? (curAct is null ? null : ErrorText(curAct));
            ShowError(LabelError, looks is null or "live_source" or "exe_icon" || looksOnB ? null : ErrorText(looks));
            ShowError(IconError, looks == "exe_icon" ? ErrorText(looks) : null);
            ShowLive(d, s, looks == "live_source" ? ErrorText(looks) : null);
            foreach (var block in new[] { OpenError, ScriptError, KeysError, TextError, PageError, AudioError, AppError, PowerError })
            {
                ShowError(block, null);
            }

            if (d.Action is ToggleAction toggle)
            {
                ShowToggle(toggle, PanelRunner.IsOn(d, _host is { } h ? h.LiveStateOf : null),_outerMessage ?? outer ?? (looksOnB ? ErrorText(looks!) : null));
            }
            else if (d.Action is MultiAction multi)
            {
                ShowMulti(multi, s.Panel, s.MixerPresets, _outerMessage ?? outer);
            }

            if (nested && cur is not null)
            {
                Select(SubKindBox, kind);
                SubKindCaption.Text = Strings.Format("Field_SideAction", d.Action is ToggleAction ? (_part == 0 ? "A" : "B") : Strings.Format("Multi_Step", _part + 1));
            }

            switch (cur)
            {
                case OpenAction o:
                    Select(OpenKindBox, o.Kind);
                    SetText(TargetBox, o.Target);
                    SetText(OpenArgsBox, JoinArgs(o.Args));
                    OpenArgsPanel.Visibility = o.Kind == "app" ? Visibility.Visible : Visibility.Collapsed;
                    Show(OpenAppPanel, o.Kind == "app");
                    if (o.Kind != "app")
                    {
                        OpenAppsPanel.Visibility = Visibility.Collapsed;
                    }

                    FocusCheck.IsChecked = o.FocusIfRunning;
                    TargetBrowse.Visibility = o.Kind == "url" ? Visibility.Collapsed : Visibility.Visible;
                    ShowError(OpenError, curText);
                    break;
                case KeysAction k:
                    StepsList.ItemsSource = k.Steps.Select((st, i) => new StepRow((i + 1).ToString(CultureInfo.InvariantCulture), CapsOf(st))).ToList();
                    RemoveStepButton.IsEnabled = ClearStepsButton.IsEnabled = k.Steps.Count > 0;
                    HoldCheck.IsChecked = k.Hold;
                    Show(HoldCheck, !nested); // トグルの側とマルチのステップには入れられない(hold_nested)
                    Show(HoldNote, k.Hold);
                    Show(KeysNote, !k.Hold);
                    ShowError(KeysError, curText);
                    break;
                case MediaAction m:
                    Select(MediaBox, m.Command);
                    break;
                case ScriptAction sc:
                    SetText(ScriptPathBox, sc.Path);
                    SetText(ScriptArgsBox, JoinArgs(sc.Args));
                    ShowError(ScriptError, sc.Path.Length == 0 ? Strings.Get("Err_script_empty") : curText);
                    ShowScriptState(curAct is null && sc.Path.Length > 0 ? ScriptApproval.StatusOf(sc) : null, sc.ApprovedAt);
                    ApproveScriptButton.IsEnabled = curAct is null && sc.Path.Length > 0;
                    break;
                case TextAction tx:
                    // 欄の \r\n と保存した \n を同じと見る。断った文を出している間は打った文字を残す
                    if (_message is null && TypedText(TypeBox.Text) != tx.Text)
                    {
                        TypeBox.Text = tx.Text;
                    }

                    ShowTextCount(TypeBox.Text);
                    ShowError(TextError, curText);
                    break;
                case PageAction p:
                    PageTargetBox.ItemsSource = s.Panel.Pages;
                    PageTargetBox.SelectedItem = s.Panel.Pages.FirstOrDefault(x => x.Id == p.PageId);
                    ShowError(PageError, curText);
                    break;
                case AudioAction a:
                    Show(AudioTargetPanel, a.Command != "preset");
                    Show(AudioPresetPanel, a.Command == "preset");
                    if (a.Command == "preset")
                    {
                        FillPresets(a.Preset, s.MixerPresets);
                    }
                    else
                    {
                        FillTargets(AudioTargetBox, AudioExeBox, a.Target, _manualTarget);
                    }

                    Select(AudioCommandBox, a.Command);
                    Show(AudioStepPanel, a.Command is "up" or "down");
                    if (_message is null)
                    {
                        SetText(AudioStepBox, a.Step.ToString(CultureInfo.InvariantCulture)); // 断った文を出している間は打った数字を残す
                    }
                    ShowError(AudioError, curText);
                    break;
                case AppAction ap:
                    Select(AppCommandBox, ap.Command);
                    Select(AppTabBox, ap.Tab ?? "");
                    Show(AppTabPanel, ap.Command == "openTab");
                    Show(AppPanicNote, ap.Command == "panic");
                    ShowError(AppError, curText);
                    break;
                case PowerAction pw:
                    Select(PowerCommandBox, pw.Command);
                    ShowError(PowerError, curText);
                    break;
            }

            TryButton.IsEnabled = looks is null && act is null;
        }
        finally
        {
            _rendering = wasRendering;
        }
    }

    private void ShowLabelCount(string label) =>
        LabelCount.Text = $"{new StringInfo(label).LengthInTextElements}/{PanelLimits.MaxLabel}";

    private static void Show(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>打つ文字の数(\r を捨てた UTF-16 の数。仮決め: 厳しい側で数える)。</summary>
    private static string TypedText(string text) => text.Replace("\r", "", StringComparison.Ordinal);

    private void ShowTextCount(string text) =>
        TextCount.Text = $"{TypedText(text).Length}/{TextAction.MaxLength}";

    /// <summary>トグル: 直している側・次に押すと動く側(on。状態を持つ値の付いたトグルは今の状態で決まる)・B の側の見た目。</summary>
    private void ShowToggle(ToggleAction t, bool on, string? error)
    {
        SideA.IsChecked = _part == 0;
        SideB.IsChecked = _part == 1;
        ToggleNextText.Text = Strings.Format("Toggle_Next", on ? "B" : "A");
        Show(LooksBFields, _part == 1);
        if (_outerMessage is null)
        {
            SetText(LabelBBox, t.LabelB ?? "");
        }
        foreach (var radio in ColorBList.Children.OfType<RadioButton>())
        {
            radio.IsChecked = (string)radio.Tag == (t.ColorB ?? "");
        }

        Select(IconBBox, t.IconB ?? "");
        ShowError(ToggleError, error);
    }

    /// <summary>マルチ: ステップの並び・足す(8 つまで)・上下・消す・選んだステップの後の待ち。</summary>
    private void ShowMulti(MultiAction m, Panel panel, IReadOnlyList<MixerPreset> presets, string? error)
    {
        MultiList.ItemsSource = m.Steps.Select((st, i) => new MultiRow(i, (i + 1).ToString(CultureInfo.InvariantCulture), Glyphs.KindOf(st.Action),
            Strings.Get("Kind_" + KindName(st.Action)), Summary(st.Action, panel, presets), st.DelayMs > 0 ? $"+{st.DelayMs} ms" : "", i == _part)).ToList();
        AddMultiStepButton.IsEnabled = m.Steps.Count < MultiAction.MaxSteps;
        StepUpButton.IsEnabled = _part > 0;
        StepDownButton.IsEnabled = _part < m.Steps.Count - 1;
        StepRemoveButton.IsEnabled = m.Steps.Count > 1;
        Show(DelayPanel, m.Steps.Count > 0);
        if (_outerMessage is null)
        {
            SetText(DelayBox, m.Steps.Count > 0 ? m.Steps[_part].DelayMs.ToString(CultureInfo.InvariantCulture) : ""); // 断った文を出している間は打った数字を残す
        }
        ShowError(MultiError, error);
    }

    /// <summary>ボタンに値を出す: なし・時計・CPU・メモリ・監視(対象を選ぶ)・消音の状態(対象を選ぶ)。監視の対象が無ければ「監視」は選べない。</summary>
    private void ShowLive(PanelButtonDef d, Settings s, string? error)
    {
        var live = d.Live ?? "";
        var kind = live.Split(':')[0];
        foreach (var item in LiveBox.Items.OfType<ComboBoxItem>().Where(i => (string)i.Tag == "monitor"))
        {
            item.IsEnabled = s.Monitors.Count > 0 || kind == "monitor";
            item.ToolTip = s.Monitors.Count > 0 ? null : Strings.Get("Dash_MonitorNone");
        }

        Select(LiveBox, kind);
        Show(LiveMonitorPanel, kind == "monitor");
        Show(LiveMutePanel, kind == "mute");
        Show(LiveRunningPanel, kind == "running");
        Show(LiveNote, kind.Length > 0 && kind != "running"); // running は値の文字を出さない
        Show(LiveRunningNote, kind == "running");
        Show(LiveStateNote, LiveSources.HasState(d.Live));
        if (kind != "running")
        {
            LiveAppsPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetText(LiveRunningBox, live["running:".Length..]);
            if (error is not null && live == "running:")
            {
                error = Strings.Get("Live_RunningEmpty"); // まだ exe 名が無い(選んだ直後)
            }
        }

        if (kind == "monitor")
        {
            LiveMonitorBox.ItemsSource = s.Monitors;
            LiveMonitorBox.SelectedItem = s.Monitors.FirstOrDefault(m => "monitor:" + m.Id == live);
        }
        else if (kind == "mute")
        {
            FillTargets(LiveMuteBox, LiveExeBox, live["mute:".Length..], _manualLive);
        }

        ShowError(LiveError, error);
    }

    /// <summary>
    /// 対象の選び(音量と消音の状態で同じ): 全体・マイク・音を出しているアプリ(ミキサーの行)・「exe 名を入れる」。
    /// 今の exe が一覧に無いか「exe 名を入れる」を選んだ後なら、下の欄を出してそこに exe 名を入れる。
    /// </summary>
    private void FillTargets(ComboBox box, TextBox exeBox, string target, bool manual)
    {
        box.Items.Clear();
        box.Items.Add(Item("master", Strings.Get("Audio_master"), Glyphs.Volume));
        box.Items.Add(Item("mic", Strings.Get("Audio_mic"), Glyphs.IconOf("mic")));
        foreach (var exe in RunningAudioApps())
        {
            box.Items.Add(Item(exe, exe, Glyphs.Apps));
        }

        box.Items.Add(Item("*", Strings.Get("Audio_Manual"), Glyphs.Rename));
        manual |= !box.Items.OfType<ComboBoxItem>().Any(i => (string)i.Tag == target);
        Select(box, manual ? "*" : target);
        Show(exeBox, manual);
        SetText(exeBox, manual && target is not ("master" or "mic") ? target : "");
    }

    private string? _presetItemsKey;

    /// <summary>「音量プリセットを当てる」の選び: 保存したプリセット("名前 (デバイス名)")。無ければ案内、選んだ物が消えていれば「消えています」。</summary>
    private void FillPresets(string? id, IReadOnlyList<MixerPreset> presets)
    {
        // 並びが同じなら作り直さない: 選んだ直後の描き直し(SelectionChanged の中)で項目を消すと、選んだ物が欄に出なくなる
        var labels = presets.Select(p => (p.Id, Text: p.DeviceName.Length > 0 ? $"{p.Name} ({p.DeviceName})" : p.Name)).ToList();
        var key = string.Join("\n", labels.Select(l => l.Id + "\t" + l.Text));
        if (key != _presetItemsKey)
        {
            _presetItemsKey = key;
            AudioPresetBox.Items.Clear();
            foreach (var (pid, text) in labels)
            {
                // 中身は文字のまま(部品にすると、欄には部品の写し(VisualBrush)が出て、一度も開いていない間は空に見える)
                AudioPresetBox.Items.Add(new ComboBoxItem { Tag = pid, Content = text });
            }
        }

        Select(AudioPresetBox, id ?? "");
        var notes = new List<string>();
        if (!string.IsNullOrEmpty(id) && AudioPresetBox.SelectedItem is null)
        {
            notes.Add(Strings.Get("Audio_PresetGone"));
        }

        if (presets.Count == 0)
        {
            notes.Add(Strings.Get("Audio_PresetNone"));
        }

        AudioPresetNote.Text = string.Join("\n", notes);
        Show(AudioPresetNote, notes.Count > 0);
    }

    /// <summary>音を出しているアプリの exe 名(ミキサーの行。システム音を除く)。読み直してから引く。</summary>
    private IEnumerable<string> RunningAudioApps()
    {
        _host?.RefreshMixer();
        return _host?.Mixer?.AllRows.Where(r => r.Key != MixerService.SystemKey).Select(r => r.Key) ?? [];
    }

    /// <summary>「ページへ移る」の最初の行き先: 今のページでない最初のページ(無ければ今のページ)。</summary>
    private string DefaultPageId() =>
        _host?.Settings.Panel.Pages.FirstOrDefault(p => p.Id != _pageId)?.Id ?? _pageId ?? "";

    /// <summary>今直している動作を next に差し替えて Apply する。</summary>
    internal void ApplyCurrent(ButtonAction next)
    {
        var part = _part;
        Apply(d => d with { Action = Replace(d.Action, part, next) });
    }

    /// <summary>トグルの側かマルチのステップを選んで、下の欄で直す。</summary>
    internal void SelectPart(int part)
    {
        if (_host is not { } host)
        {
            return;
        }

        _part = part;
        _message = _outerMessage = null;
        _manualTarget = false;
        CaptureButton.IsChecked = false;
        ShowEditor(host.Settings);
    }

    /// <summary>スクリプトの状態の文(画面設計書 §3.3)。null は場所が登録できない間(文を出さない)。</summary>
    internal void ShowScriptState(ScriptStatus? status, string? approvedAt)
    {
        ScriptStateBox.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
        if (status is not { } st)
        {
            return;
        }

        var date = DateTimeOffset.TryParse(approvedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        ScriptStateText.Text = st switch
        {
            ScriptStatus.Approved => Strings.Format("Script_Approved", date),
            ScriptStatus.Changed => Strings.Get("Script_Changed"),
            ScriptStatus.Missing => Strings.Get("Script_Missing"),
            _ => Strings.Get("Script_Unapproved"),
        };
        var (glyph, brush, line, back) = st switch
        {
            ScriptStatus.Approved => (Glyphs.Check, "AccentBrush", "AccentLineBrush", "AccentSoftBrush"),
            ScriptStatus.Unapproved => (Glyphs.Shield, "TextMutedBrush", "LineBrush", "WellBrush"),
            _ => (Glyphs.Warning, "WarningBrush", "WarningLineBrush", "WarningSoftBrush"),
        };
        ScriptStateGlyph.Text = glyph;
        ScriptStateGlyph.Foreground = ScriptStateText.Foreground = (Brush)FindResource(brush);
        ScriptStateBox.BorderBrush = (Brush)FindResource(line);
        ScriptStateBox.Background = (Brush)FindResource(back);
    }

    // ===== 保存 =====

    private void SavePanel(Func<Panel, Panel> change)
    {
        if (_host is not { } host)
        {
            return;
        }

        _ = host.ApplySettingsAsync(host.Settings with { Panel = change(host.Settings.Panel) }); // 設定はこの呼び出しの中で入れ替わる(送るのは後)
        Refresh(force: true);
    }

    private static Panel ReplacePage(Panel panel, string pageId, Func<PanelPageDef, PanelPageDef> change) =>
        panel with { Pages = panel.Pages.Select(p => p.Id == pageId ? change(p) : p).ToList() };

    /// <summary>トグルの On は押下と「試す」の成功で Core が変えて保存する(画面では変えない)。下書きはいつも保存済みの On にそろえる(古い On を書き戻さない)。</summary>
    private PanelButtonDef WithSavedOn(PanelButtonDef d) =>
        d.Action is ToggleAction t && _host?.Settings.Panel.Find(d.Id)?.Button.Action is ToggleAction saved && saved.On != t.On
            ? d with { Action = t with { On = saved.On } }
            : d;

    /// <summary>下書きを変える。PanelRules が誤りを返さなければ保存し、返せば欄の下に出して保存しない。</summary>
    internal void Apply(Func<PanelButtonDef, PanelButtonDef> change)
    {
        if (_draft is null || _pageId is not { } pageId || _host is not { } host)
        {
            return;
        }

        _draft = WithSavedOn(change(_draft));
        _message = _outerMessage = null;
        if (PanelRules.CheckLooks(_draft) is null && PanelRules.CheckAction(_draft.Action, host.Settings.Panel) is null)
        {
            var d = _draft;
            SavePanel(p => ReplacePage(p, pageId, pg => pg with { Buttons = pg.Buttons.Select(b => b.Id == d.Id ? d : b).ToList() }));
        }
        else
        {
            ShowEditor(host.Settings);
        }
    }

    /// <summary>ボタンを選ぶ(null で外す)。</summary>
    internal void SelectButton(string? id)
    {
        if (_host is not { } host)
        {
            return;
        }

        CaptureButton.IsChecked = false;
        _selectedId = id;
        _draft = host.Settings.Panel.Pages.FirstOrDefault(p => p.Id == _pageId)?.Buttons.FirstOrDefault(b => b.Id == id);
        _message = _outerMessage = null;
        _part = 0;
        _manualTarget = _manualLive = false;
        TryResultChip.Visibility = Visibility.Collapsed;
        foreach (var cell in CellGrid.Items.OfType<PanelCell>())
        {
            cell.Selected = cell.Id is not null && cell.Id == id;
        }

        ShowEditor(host.Settings);
        if (_draft is not null)
        {
            Motion.Appear(EditorBody);
        }
    }

    /// <summary>空のマスにボタンを作って選ぶ(既定はメディアの再生/一時停止。登録できる形なのですぐ保存できる)。</summary>
    internal void CreateAt(int row, int col)
    {
        if (_pageId is not { } pageId)
        {
            return;
        }

        var b = new PanelButtonDef { Id = Guid.NewGuid().ToString(), Row = row, Col = col, Label = Strings.Get("Btn_NewLabel"), Color = "gray", Action = new MediaAction() };
        SavePanel(p => ReplacePage(p, pageId, pg => pg with { Buttons = [.. pg.Buttons, b] }));
        SelectButton(b.Id);
        LabelBox.Focus();
        LabelBox.SelectAll();
    }

    /// <summary>ボタンを別のマスへ移す。行き先にボタンがあれば入れ替える。</summary>
    internal void MoveButton(string id, int row, int col)
    {
        if (_pageId is not { } pageId || _host?.Settings.Panel.Pages.FirstOrDefault(p => p.Id == pageId) is not { } page
            || page.Buttons.FirstOrDefault(b => b.Id == id) is not { } moving || (moving.Row == row && moving.Col == col))
        {
            return;
        }

        SavePanel(p => ReplacePage(p, pageId, pg => pg with
        {
            Buttons = pg.Buttons.Select(b => b.Id == id ? b with { Row = row, Col = col }
                : b.Row == row && b.Col == col ? b with { Row = moving.Row, Col = moving.Col } : b).ToList(),
        }));
        if (_draft?.Id == id)
        {
            _draft = _draft with { Row = row, Col = col };
        }

        SelectButton(id);
    }

    /// <summary>ステップを 1 つ足す(4 つを超える・登録できない組み合わせは足さずに文を出す)。</summary>
    internal void AddStep(KeyStep step)
    {
        if (Current is not KeysAction keys || _host is not { } host)
        {
            return;
        }

        if (keys.Hold && keys.Steps.Count >= 1)
        {
            _message = ErrorText("hold_steps"); // 押している間だけ押すキーは 1 つだけ
            ShowEditor(host.Settings);
            return;
        }

        if (keys.Steps.Count >= PanelLimits.MaxSteps)
        {
            _message = ErrorText("too_many_steps");
            ShowEditor(host.Settings);
            return;
        }

        var next = keys with { Steps = [.. keys.Steps, step] };
        if (PanelRules.CheckKeys(next) is { } code)
        {
            _message = ErrorText(code);
            ShowEditor(host.Settings);
            return;
        }

        ApplyCurrent(next);
    }

    /// <summary>今の page の中で、承認の要るスクリプトの最初のボタンを選ぶ(帯の「パネルを開く」)。トグル・マルチの中なら、その側かステップを開く。</summary>
    internal void SelectFirstUnapproved()
    {
        if (_host is not { } host)
        {
            return;
        }

        foreach (var page in host.Settings.Panel.Pages)
        {
            if (page.Buttons.FirstOrDefault(b => NeedsApproval(b.Action)) is { } b)
            {
                _pageId = page.Id;
                _selectedId = b.Id;
                _draft = null;
                _part = Math.Max(0, Parts(b.Action).ToList().FindIndex(NeedsOwnApproval));
                Refresh(force: true);
                return;
            }
        }
    }

    // ===== ページ =====

    private PanelPageDef? CurrentPage => _host?.Settings.Panel.Pages.FirstOrDefault(p => p.Id == _pageId);

    private void ShowPageMessage(string? text)
    {
        PageMessage.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        PageMessageText.Text = text ?? "";
    }

    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || PageBox.SelectedItem is not PanelPageDef page)
        {
            return;
        }

        _pageId = page.Id;
        _selectedId = null;
        _draft = null;
        ShowPageMessage(null);
        Refresh(force: true);
    }

    internal void AddPage()
    {
        if (_host is not { } host)
        {
            return;
        }

        var count = host.Settings.Panel.Pages.Count;
        if (count >= PanelLimits.MaxPages)
        {
            ShowPageMessage(ErrorText("too_many_pages"));
            return;
        }

        var page = new PanelPageDef { Id = Guid.NewGuid().ToString(), Name = Strings.Format("Page_New", count + 1) };
        _pageId = page.Id;
        _selectedId = null;
        _draft = null;
        ShowPageMessage(null);
        SavePanel(p => p with { Pages = [.. p.Pages, page] });
    }

    private void OnAddPage(object sender, RoutedEventArgs e) => AddPage();

    /// <summary>ひな形の名前(TemplateBox の Tag・Template_ の文言)。増やすときはここと TemplatePage に足す。</summary>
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

    /// <summary>ひな形のページを末尾に足して選ぶ(今あるページは変えない)。その exe の切り替えの決まりが無ければ足す。ページが 20 なら足さずに文。</summary>
    internal void AddTemplatePage(string name)
    {
        if (_host is not { } host)
        {
            return;
        }

        if (host.Settings.Panel.Pages.Count >= PanelLimits.MaxPages)
        {
            ShowPageMessage(ErrorText("too_many_pages"));
            return;
        }

        var (page, exe) = TemplatePage(name);
        _pageId = page.Id;
        _selectedId = null;
        _draft = null;
        ShowPageMessage(null);
        SavePanel(p => p with
        {
            Pages = [.. p.Pages, page],
            PageRules = p.PageRules.Any(r => r.Exe == exe) ? p.PageRules : [.. p.PageRules, new PageRule { Exe = exe, PageId = page.Id }],
        });
    }

    private void OnTemplatePicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox box && TagOf(box) is { Length: > 0 } name)
        {
            box.SelectedIndex = 0; // 先頭の「ひな形から足す」に戻す
            AddTemplatePage(name);
        }
    }

    private void OnRenamePage(object sender, RoutedEventArgs e)
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Rename, Strings.Get("Rename_Title"), "", Strings.Get("Rename_Ok"), name =>
        {
            name = name.Trim();
            if (name.Length > 0)
            {
                SavePanel(p => ReplacePage(p, page.Id, pg => pg with { Name = name }));
            }
        }, Input: page.Name));
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", page.Name), Strings.Format("Confirm_DeletePageBody", page.Buttons.Count),
            Strings.Get("Confirm_DeleteOk"), _ =>
            {
                _pageId = null;
                SavePanel(p => p with
                {
                    Pages = p.Pages.Where(x => x.Id != page.Id).ToList(),
                    PageRules = p.PageRules.Where(r => r.PageId != page.Id).ToList(),
                });
            }, Danger: true));
    }

    private void OnSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || CurrentPage is not { } page || RowsBox.SelectedItem is not int rows || ColsBox.SelectedItem is not int cols)
        {
            return;
        }

        SetSize(page, rows, cols);
    }

    /// <summary>行と列を変える。はみ出るボタンがあれば変えずに文を出す(画面設計書 §3.3)。</summary>
    internal void SetSize(PanelPageDef page, int rows, int cols)
    {
        var over = PanelRules.Overflow(page, rows, cols);
        if (over > 0)
        {
            ShowPageMessage(Strings.Format("Panel_Overflow", over));
            Refresh(force: true); // 選びを元に戻す
            return;
        }

        ShowPageMessage(null);
        SavePanel(p => ReplacePage(p, page.Id, pg => pg with { Rows = rows, Cols = cols }));
    }

    // ===== 盤 =====

    private void OnCellClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PanelCell cell })
        {
            return;
        }

        if (cell.IsEmpty)
        {
            CreateAt(cell.Row, cell.Col);
        }
        else
        {
            SelectButton(cell.Id);
        }
    }

    /// <summary>Delete で選んだボタンを消す(盤にフォーカスがあるときだけ)。</summary>
    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _draft is not null)
        {
            e.Handled = true;
            AskDeleteButton();
        }
    }

    private void OnCellMouseDown(object sender, MouseButtonEventArgs e) => _dragStart = e.GetPosition(this);

    private void OnCellMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed || sender is not Button { DataContext: PanelCell { IsEmpty: false } } button)
        {
            return;
        }

        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragStart = null;
        DragDrop.DoDragDrop(button, new DataObject(typeof(PanelCell), button.DataContext), DragDropEffects.Move);
    }

    private void OnCellDragEnter(object sender, DragEventArgs e)
    {
        if (sender is Button b && e.Data.GetDataPresent(typeof(PanelCell)))
        {
            b.BorderBrush = (Brush)FindResource("AccentBrush");
        }
    }

    private void OnCellDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Button b)
        {
            b.BorderBrush = Brushes.Transparent;
        }
    }

    private void OnCellDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(PanelCell)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnCellDrop(object sender, DragEventArgs e)
    {
        if (sender is Button { DataContext: PanelCell target } b && e.Data.GetData(typeof(PanelCell)) is PanelCell { Id: { } id })
        {
            b.BorderBrush = Brushes.Transparent;
            MoveButton(id, target.Row, target.Col);
        }
    }

    // ===== 選んだボタンの欄 =====

    private void OnLabelTyping(object sender, TextChangedEventArgs e) => ShowLabelCount(LabelBox.Text);

    private void OnFieldEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnFieldCommit(sender, e);
        }
    }

    /// <summary>文字の欄を離れたか Enter: その欄の値を下書きに入れる。</summary>
    private void OnFieldCommit(object sender, RoutedEventArgs e)
    {
        if (_rendering || _draft is null)
        {
            return;
        }

        var cur = Current;
        if (sender == LabelBox && LabelBox.Text != _draft.Label)
        {
            Apply(d => d with { Label = LabelBox.Text });
        }
        else if (sender == LabelBBox && _draft.Action is ToggleAction t && LabelBBox.Text != (t.LabelB ?? ""))
        {
            SetLabelB(LabelBBox.Text);
        }
        else if (sender == DelayBox && _draft.Action is MultiAction m && _part < m.Steps.Count && DelayBox.Text.Trim() != m.Steps[_part].DelayMs.ToString(CultureInfo.InvariantCulture))
        {
            SetDelay(DelayBox.Text);
        }
        else if (sender == LiveExeBox && LiveExeBox.Text.Trim().Length > 0 && "mute:" + NormalizeExe(LiveExeBox.Text) != _draft.Live)
        {
            Apply(d => d with { Live = "mute:" + NormalizeExe(LiveExeBox.Text) });
        }
        else if (sender == LiveRunningBox && "running:" + NormalizeExe(LiveRunningBox.Text) != _draft.Live)
        {
            Apply(d => d with { Live = "running:" + NormalizeExe(LiveRunningBox.Text) });
        }
        else if (cur is OpenAction o && sender == TargetBox && TargetBox.Text.Trim() != o.Target)
        {
            ApplyCurrent(o with { Target = TargetBox.Text.Trim() });
        }
        else if (cur is OpenAction o2 && sender == OpenArgsBox && JoinArgs(SplitArgs(OpenArgsBox.Text)) != JoinArgs(o2.Args))
        {
            ApplyCurrent(o2 with { Args = SplitArgs(OpenArgsBox.Text) });
        }
        else if (cur is ScriptAction s && sender == ScriptPathBox && ScriptPathBox.Text.Trim() != s.Path)
        {
            ApplyCurrent((s with { Path = ScriptPathBox.Text.Trim() }).Unapproved());
        }
        else if (cur is ScriptAction s2 && sender == ScriptArgsBox && JoinArgs(SplitArgs(ScriptArgsBox.Text)) != JoinArgs(s2.Args))
        {
            ApplyCurrent((s2 with { Args = SplitArgs(ScriptArgsBox.Text) }).Unapproved());
        }
        else if (cur is TextAction tx && sender == TypeBox && TypedText(TypeBox.Text) != tx.Text)
        {
            SetTypedText(TypeBox.Text);
        }
        else if (cur is AudioAction a && sender == AudioExeBox && NormalizeExe(AudioExeBox.Text) != a.Target)
        {
            ApplyCurrent(a with { Target = NormalizeExe(AudioExeBox.Text) });
        }
        else if (cur is AudioAction a2 && sender == AudioStepBox && AudioStepBox.Text.Trim() != a2.Step.ToString(CultureInfo.InvariantCulture))
        {
            SetAudioStep(AudioStepBox.Text);
        }
    }

    /// <summary>B の側のラベル(空なら A と同じ)。20 文字を超えたら保存せずにトグルの欄に文を出す。</summary>
    internal void SetLabelB(string text)
    {
        if (_draft?.Action is not ToggleAction t || _host is not { } host)
        {
            return;
        }

        if (new StringInfo(text).LengthInTextElements > PanelLimits.MaxLabel)
        {
            _outerMessage = ErrorText("label_too_long");
            ShowEditor(host.Settings);
            return;
        }

        Apply(d => d with { Action = t with { LabelB = text.Length == 0 ? null : text } });
    }

    /// <summary>打つ文字を入れる(\r は捨てる)。1000 文字か、改行とタブが合わせて 20 個を超えたら保存せずに文を出す。</summary>
    internal void SetTypedText(string text)
    {
        if (Current is not TextAction t || _host is not { } host)
        {
            return;
        }

        text = TypedText(text);
        if (PanelRules.CheckText(new TextAction { Text = text }) is { } error && error != "text_empty")
        {
            _message = ErrorText(error);
            ShowEditor(host.Settings);
            return;
        }

        ApplyCurrent(t with { Text = text });
    }

    /// <summary>音量の量(1〜25)。範囲の外・数字でない物は保存せずに文を出す。</summary>
    internal void SetAudioStep(string text)
    {
        if (Current is not AudioAction a || _host is not { } host)
        {
            return;
        }

        if (!MainView.TryRange(text, 1, 25, out var step))
        {
            _message = ErrorText("audio_step");
            ShowEditor(host.Settings);
            return;
        }

        ApplyCurrent(a with { Step = step });
    }

    /// <summary>選んだステップの後の待ち(0〜5000 ms)。範囲の外・数字でない物は保存せずに文を出す。</summary>
    internal void SetDelay(string text)
    {
        if (_draft?.Action is not MultiAction m || _part >= m.Steps.Count || _host is not { } host)
        {
            return;
        }

        if (!MainView.TryRange(text, 0, MultiAction.MaxDelayMs, out var ms))
        {
            _outerMessage = ErrorText("multi_delay");
            ShowEditor(host.Settings);
            return;
        }

        var part = _part;
        Apply(d => d with { Action = m with { Steps = [.. m.Steps.Select((s, i) => i == part ? s with { DelayMs = ms } : s)] } });
    }

    // ----- トグルとマルチ -----

    private void OnSideChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is RadioButton { Tag: string tag })
        {
            SelectPart(tag == "1" ? 1 : 0);
        }
    }

    private void OnStepChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is RadioButton { Tag: int index } && index != _part)
        {
            SelectPart(index);
        }
    }

    private void OnColorBChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is RadioButton { Tag: string color } && _draft?.Action is ToggleAction t)
        {
            Apply(d => d with { Action = t with { ColorB = color.Length == 0 ? null : color } });
        }
    }

    private void OnIconBChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(IconBBox) is { } icon && _draft?.Action is ToggleAction t)
        {
            Apply(d => d with { Action = t with { IconB = icon.Length == 0 ? null : icon } });
        }
    }

    private void OnAddMultiStep(object sender, RoutedEventArgs e) => AddMultiStep();

    /// <summary>ステップを末尾に足して選ぶ(メディアの再生/一時停止から。8 つまで)。</summary>
    internal void AddMultiStep()
    {
        if (_draft?.Action is MultiAction m && m.Steps.Count < MultiAction.MaxSteps)
        {
            _part = m.Steps.Count;
            Apply(d => d with { Action = m with { Steps = [.. m.Steps, new MultiStep()] } });
        }
    }

    private void OnRemoveMultiStep(object sender, RoutedEventArgs e) => RemoveMultiStep();

    /// <summary>選んだステップを消す(最後の 1 つは消さない。マルチをやめるときは種類を変える)。</summary>
    internal void RemoveMultiStep()
    {
        if (_draft?.Action is MultiAction m && m.Steps.Count > 1 && _part < m.Steps.Count)
        {
            var part = _part;
            _part = Math.Max(0, Math.Min(part, m.Steps.Count - 2));
            Apply(d => d with { Action = m with { Steps = [.. m.Steps.Where((_, i) => i != part)] } });
        }
    }

    private void OnStepUp(object sender, RoutedEventArgs e) => MoveMultiStep(-1);

    private void OnStepDown(object sender, RoutedEventArgs e) => MoveMultiStep(1);

    /// <summary>選んだステップを上(-1)か下(+1)へ。選びも付いていく。</summary>
    internal void MoveMultiStep(int delta)
    {
        if (_draft?.Action is not MultiAction m || _part + delta < 0 || _part + delta >= m.Steps.Count)
        {
            return;
        }

        var steps = m.Steps.ToList();
        (steps[_part], steps[_part + delta]) = (steps[_part + delta], steps[_part]);
        _part += delta;
        Apply(d => d with { Action = m with { Steps = steps } });
    }

    private void OnSubKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(SubKindBox) is { } kind)
        {
            SetSubKind(kind);
        }
    }

    /// <summary>トグルの側・マルチのステップの種類を変える(同じ種類なら何もしない)。</summary>
    internal void SetSubKind(string kind)
    {
        if (Current is { } cur && KindName(cur) != kind && InnerKinds.Contains(kind))
        {
            _manualTarget = false;
            ApplyCurrent(NewAction(kind, DefaultPageId()));
        }
    }

    // ----- 新しい種類の欄 -----

    private void OnTypeTyping(object sender, TextChangedEventArgs e) => ShowTextCount(TypeBox.Text);

    private void OnPageTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is PageAction p && PageTargetBox.SelectedItem is PanelPageDef page && page.Id != p.PageId)
        {
            ApplyCurrent(p with { PageId = page.Id });
        }
    }

    private void OnAudioTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is AudioAction a && TagOf(AudioTargetBox) is { } tag)
        {
            SetAudioTarget(a, tag);
        }
    }

    /// <summary>音量の対象を選ぶ。「*」は exe 名の欄を出すだけ。マイクにしたら操作をミュートの切り替えにする(マイクはそれだけ)。</summary>
    internal void SetAudioTarget(AudioAction a, string tag)
    {
        _manualTarget = tag == "*";
        if (_manualTarget)
        {
            ShowEditor(_host!.Settings);
            AudioExeBox.Focus();
            return;
        }

        ApplyCurrent(a with { Target = tag, Command = tag == "mic" ? "toggleMute" : a.Command });
    }

    private void OnAudioCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is AudioAction a && TagOf(AudioCommandBox) is { } c && c != a.Command)
        {
            ApplyCurrent(a with { Command = c, Preset = c == "preset" ? a.Preset : null });
        }
    }

    private void OnAudioPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(AudioPresetBox) is { } id)
        {
            SetAudioPreset(id);
        }
    }

    /// <summary>当てる音量プリセットを選ぶ。ラベルが空か初期のままなら、プリセットの名前を入れる。</summary>
    internal void SetAudioPreset(string id)
    {
        if (Current is not AudioAction { Command: "preset" } a || a.Preset == id || _host?.Settings.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } preset)
        {
            return;
        }

        var part = _part;
        Apply(d => d with
        {
            Action = Replace(d.Action, part, a with { Preset = id }),
            Label = d.Label.Length == 0 || d.Label == Strings.Get("Btn_NewLabel") ? TrimLabel(preset.Name) : d.Label,
        });
    }

    private void OnAppCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is AppAction a && TagOf(AppCommandBox) is { } c && c != a.Command)
        {
            ApplyCurrent(a with { Command = c, Tab = c == "openTab" ? a.Tab ?? "panel" : null });
        }
    }

    private void OnAppTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is AppAction a && TagOf(AppTabBox) is { } tab && tab != a.Tab)
        {
            ApplyCurrent(a with { Tab = tab });
        }
    }

    private void OnPowerCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is PowerAction p && TagOf(PowerCommandBox) is { } c && c != p.Command)
        {
            ApplyCurrent(p with { Command = c });
        }
    }

    // ----- ボタンに値を出す -----

    private void OnLiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(LiveBox) is { } kind)
        {
            SetLiveKind(kind);
        }
    }

    /// <summary>値の種類を選ぶ。監視は最初の対象、消音の状態は全体から、アプリが動いているは exe 名が空(入れるまで保存しない)。同じ種類なら何もしない。</summary>
    internal void SetLiveKind(string kind)
    {
        if (_draft is not { } d || _host is not { } host || (d.Live ?? "").Split(':')[0] == kind)
        {
            return;
        }

        _manualLive = false;
        var live = kind switch
        {
            "" => null,
            "monitor" => host.Settings.Monitors.FirstOrDefault() is { } m ? "monitor:" + m.Id : null,
            "mute" => "mute:master",
            "running" => "running:",
            _ => kind,
        };
        Apply(x => x with { Live = live });
    }

    private void OnShowLiveApps(object sender, RoutedEventArgs e) => ShowLiveApps();

    /// <summary>「アプリが動いている」の対象を、窓を持つアプリ(手前の窓から)から選ぶ一覧を出す。</summary>
    internal void ShowLiveApps()
    {
        if (_host is not { } host)
        {
            return;
        }

        var rows = AppRows(host.WindowApps());
        LiveAppsList.ItemsSource = rows;
        LiveAppsNone.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveAppsPanel.Visibility = Visibility.Visible;
        Motion.Appear(LiveAppsPanel);
    }

    private void OnHideLiveApps(object sender, RoutedEventArgs e) => LiveAppsPanel.Visibility = Visibility.Collapsed;

    private void OnPickLiveApp(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string exe })
        {
            PickLiveApp(exe);
        }
    }

    /// <summary>選んだアプリが動いている間に点くようにする(一覧は閉じる)。</summary>
    internal void PickLiveApp(string exe)
    {
        LiveAppsPanel.Visibility = Visibility.Collapsed;
        Apply(d => d with { Live = "running:" + NormalizeExe(exe) });
    }

    /// <summary>窓を持つアプリの行(同じ exe は手前の 1 つだけ)。</summary>
    internal static List<WindowAppRow> AppRows(IEnumerable<DeskSlate.Platform.WindowApp> apps) =>
        [.. apps.DistinctBy(a => a.Exe, StringComparer.OrdinalIgnoreCase).Select(a => new WindowAppRow(a.Exe, a.Title, a.Path))];

    private void OnShowOpenApps(object sender, RoutedEventArgs e) => ShowOpenApps();

    /// <summary>「アプリから作る」の一覧を出す(場所の無いアプリは選べない行)。</summary>
    internal void ShowOpenApps()
    {
        if (_host is not { } host)
        {
            return;
        }

        var rows = AppRows(host.WindowApps());
        OpenAppsList.ItemsSource = rows;
        OpenAppsNone.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenAppsPanel.Visibility = Visibility.Visible;
        Motion.Appear(OpenAppsPanel);
    }

    private void OnHideOpenApps(object sender, RoutedEventArgs e) => OpenAppsPanel.Visibility = Visibility.Collapsed;

    private void OnPickOpenApp(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WindowAppRow { Path: { Length: > 0 } path } row })
        {
            MakeFromApp(row.Exe, path);
        }
    }

    /// <summary>
    /// 選んだアプリから作る: 開く・app・場所・FocusIfRunning = 真。ラベルは空(か新しいボタンの既定の名前)の時だけ exe 名から拡張子を取った物(20 文字まで)。
    /// 記号はアプリのアイコン(exe)。ただしトグル・マルチの中の「開く」では記号を変えない(exe はボタンの動作が開く・app の時だけ登録できる)。
    /// </summary>
    internal void MakeFromApp(string exe, string path)
    {
        if (Current is not OpenAction o || _draft is null)
        {
            return;
        }

        OpenAppsPanel.Visibility = Visibility.Collapsed;
        var root = _draft.Action is OpenAction;
        var part = _part;
        var next = o with { Kind = "app", Target = path, Args = [], FocusIfRunning = true };
        Apply(d => d with
        {
            Action = Replace(d.Action, part, next),
            Label = d.Label.Length == 0 || d.Label == Strings.Get("Btn_NewLabel") ? LabelOfExe(exe) : d.Label,
            Icon = root ? PanelLimits.ExeIcon : d.Icon,
        });
    }

    /// <summary>exe 名から拡張子を取った名前(ラベルの 20 文字まで)。</summary>
    internal static string LabelOfExe(string exe) => TrimLabel(Path.GetFileNameWithoutExtension(exe));

    /// <summary>ラベルの 20 文字(表示の 1 文字単位)までに切る。</summary>
    internal static string TrimLabel(string text)
    {
        var name = new StringInfo(text);
        return name.LengthInTextElements > PanelLimits.MaxLabel ? name.SubstringByTextElements(0, PanelLimits.MaxLabel) : name.String;
    }

    private void OnFocusClick(object sender, RoutedEventArgs e) => SetFocusIfRunning(FocusCheck.IsChecked == true);

    /// <summary>「動いていれば前へ出す」(開く・app だけ)。</summary>
    internal void SetFocusIfRunning(bool on)
    {
        if (!_rendering && Current is OpenAction { Kind: "app" } o && o.FocusIfRunning != on)
        {
            ApplyCurrent(o with { FocusIfRunning = on });
        }
    }

    private void OnLiveMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && LiveMonitorBox.SelectedItem is MonitorDef m && _draft?.Live != "monitor:" + m.Id)
        {
            Apply(d => d with { Live = "monitor:" + m.Id });
        }
    }

    private void OnLiveMuteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || TagOf(LiveMuteBox) is not { } tag || _host is not { } host)
        {
            return;
        }

        _manualLive = tag == "*";
        if (_manualLive)
        {
            ShowEditor(host.Settings);
            LiveExeBox.Focus();
            return;
        }

        Apply(d => d with { Live = "mute:" + tag });
    }

    private void OnColorChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is RadioButton { Tag: string color })
        {
            Apply(d => d with { Color = color });
        }
    }

    private void OnIconChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(IconBox) is { } icon)
        {
            Apply(d => d with { Icon = icon.Length == 0 ? null : icon });
        }
    }

    /// <summary>動作の種類を変える。同じ種類なら何もしない。新しい種類は空の形から(開く = URL、メディア = 再生/一時停止)。</summary>
    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || TagOf(KindBox) is not { } kind)
        {
            return;
        }

        SetKind(kind);
    }

    internal void SetKind(string kind)
    {
        if (_draft is null || KindName(_draft.Action) == kind)
        {
            return;
        }

        _part = 0;
        _manualTarget = false;
        var next = NewAction(kind, DefaultPageId());
        Apply(d => d with { Action = next });
    }

    private void OnOpenKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is OpenAction o && TagOf(OpenKindBox) is { } k && k != o.Kind)
        {
            ApplyCurrent(o with { Kind = k, Args = k == "app" ? o.Args : [] });
        }
    }

    private void OnMediaChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && Current is MediaAction m && TagOf(MediaBox) is { } c && c != m.Command)
        {
            ApplyCurrent(m with { Command = c });
        }
    }

    private void OnBrowseTarget(object sender, RoutedEventArgs e)
    {
        if (Current is OpenAction o && Pick(o.Kind switch { "app" => PickKind.App, "folder" => PickKind.Folder, _ => PickKind.File }) is { } path)
        {
            ApplyCurrent(o with { Target = path });
        }
    }

    private void OnBrowseScript(object sender, RoutedEventArgs e)
    {
        if (Current is ScriptAction s && Pick(PickKind.Script) is { } path)
        {
            ApplyCurrent((s with { Path = path }).Unapproved());
        }
    }

    // ----- キーの登録 -----

    private void OnCaptureArmed(object sender, RoutedEventArgs e)
    {
        CaptureText.Text = Strings.Get("Keys_Armed");
        CaptureButton.Focus();
    }

    private void OnCaptureLost(object sender, KeyboardFocusChangedEventArgs e) => Disarm();

    private void Disarm()
    {
        CaptureButton.IsChecked = false;
        CaptureText.Text = Strings.Get("Keys_Capture");
    }

    /// <summary>待っている間に押されたキーを 1 ステップにする(Esc・Tab・Enter・Space も登録するキーとして受ける)。</summary>
    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        if (!Capturing)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var (step, code) = StepOf(key, Keyboard.Modifiers);
        if (step is null && code is null)
        {
            return; // 修飾キーだけ: 主キーを待つ
        }

        Disarm();
        if (code is not null)
        {
            _message = ErrorText(code);
            ShowEditor(_host!.Settings);
            return;
        }

        AddStep(step!);
    }

    private void OnHoldClick(object sender, RoutedEventArgs e) => SetHold(HoldCheck.IsChecked == true);

    /// <summary>「押している間だけ押す」を入れるか外す。ステップが 1 つでなければ保存せずに文を出す(hold_steps)。</summary>
    internal void SetHold(bool on)
    {
        if (!_rendering && _draft?.Action is KeysAction k && k.Hold != on)
        {
            ApplyCurrent(k with { Hold = on });
        }
    }

    private void OnRemoveStep(object sender, RoutedEventArgs e)
    {
        if (Current is KeysAction k && k.Steps.Count > 0)
        {
            ApplyCurrent(k with { Steps = k.Steps.Take(k.Steps.Count - 1).ToList() });
        }
    }

    private void OnClearSteps(object sender, RoutedEventArgs e)
    {
        if (Current is KeysAction k)
        {
            ApplyCurrent(k with { Steps = [] });
        }
    }

    // ----- スクリプトの承認 -----

    private void OnApproveScript(object sender, RoutedEventArgs e) => AskApprove();

    /// <summary>承認の確かめ(画面設計書 §3.3): 場所・大きさ・更新・SHA-256 の先頭 12 文字。出した事実をそのまま承認に使う。</summary>
    internal void AskApprove()
    {
        if (_draft is null || Current is not ScriptAction s)
        {
            return;
        }

        if (ScriptApproval.Inspect(s.Path) is not { } facts)
        {
            ShowScriptState(ScriptStatus.Missing, null);
            return;
        }

        var (id, part) = (_draft.Id, _part);
        _ask(new Confirmation(Glyphs.Shield, Strings.Get("Approve_Title"), Strings.Get("Approve_Body"), Strings.Get("Approve_Ok"), _ =>
        {
            if (_draft?.Id == id && _part == part && Current is ScriptAction now && now.Path == facts.Path)
            {
                ApplyCurrent(ScriptApproval.Approve(now, facts, Now()));
            }
        },
        [
            new Fact(Strings.Get("Approve_Path"), facts.Path),
            new Fact(Strings.Get("Approve_Size"), Strings.Format("Approve_SizeValue", facts.Bytes)),
            new Fact(Strings.Get("Approve_Modified"), facts.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            new Fact("SHA-256", facts.Sha256[..12] + "..."),
        ], Strings.Get("Approve_Note")));
    }

    // ----- 試す・消す -----

    private void OnTry(object sender, RoutedEventArgs e) => _ = TrySelectedAsync();

    /// <summary>選んだボタンを PC 側で 1 回動かす(FR-5)。非常停止・動作の種類のオフ・入力を送らないアプリの判定は PanelRunner が通す。</summary>
    internal async Task TrySelectedAsync()
    {
        if (_host is not { } host || _draft is not { } d)
        {
            return;
        }

        TryButton.IsEnabled = false;
        try
        {
            // 実行する側は端末の押下と同じく今の状態で決まる(状態を持つ値の付いたトグル)。成功したら、その側を wasOn に渡す
            var wasOn = host.Settings.Panel.Find(d.Id)?.Button is { Action: ToggleAction } saved ? PanelRunner.IsOn(saved, host.LiveStateOf) : (bool?)null;
            var r = await host.Runner.TryAsync(d.Id, CancellationToken.None).ConfigureAwait(true);
            if (r.Ok && wasOn is { } on)
            {
                await host.ToggleDoneAsync(d.Id, on).ConfigureAwait(true); // 端末の押下と同じく、成功したときだけ反転して保存
            }

            ShowTryResult(r);
        }
        finally
        {
            TryButton.IsEnabled = true;
        }
    }

    /// <summary>「試す」の結果を札で出す(成功 = 差し色のチェック、断り・失敗 = 注意の三角)。</summary>
    internal void ShowTryResult(ButtonResultMsg r)
    {
        TryResultChip.Visibility = Visibility.Visible;
        TryResultText.Text = ResultText(r.Ok ? "ok" : r.Reason ?? "", r.Detail);
        TryResultGlyph.Text = r.Ok ? Glyphs.Check : Glyphs.Warning;
        TryResultGlyph.Foreground = TryResultText.Foreground = (Brush)FindResource(r.Ok ? "AccentBrush" : "WarningBrush");
        TryResultChip.Background = (Brush)FindResource(r.Ok ? "AccentSoftBrush" : "WarningSoftBrush");
        Motion.Appear(TryResultChip);
    }

    private void OnDeleteButton(object sender, RoutedEventArgs e) => AskDeleteButton();

    internal void AskDeleteButton()
    {
        if (_draft is not { } d || _pageId is not { } pageId)
        {
            return;
        }

        var name = d.Label.Length > 0 ? d.Label : Strings.Get("Btn_NoLabel");
        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", name), "", Strings.Get("Confirm_DeleteOk"), _ =>
        {
            _selectedId = null;
            _draft = null;
            SavePanel(p => ReplacePage(p, pageId, pg => pg with { Buttons = pg.Buttons.Where(b => b.Id != d.Id).ToList() }));
        }, Danger: true));
    }

    // ===== ページの切り替えの決まり =====

    private void OnRuleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnAddRule(sender, e);
        }
    }

    /// <summary>exe 名を小文字にし、拡張子が無ければ .exe を足す(仮決め)。同じ exe の決まりは置き換える。</summary>
    internal static string NormalizeExe(string text)
    {
        var exe = text.Trim().ToLowerInvariant();
        return exe.Length == 0 || exe.Contains('.', StringComparison.Ordinal) ? exe : exe + ".exe";
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        if (RulePageBox.SelectedItem is PanelPageDef page && AddRule(RuleExeBox.Text, page.Id))
        {
            RuleExeBox.Text = "";
        }
    }

    internal bool AddRule(string text, string pageId)
    {
        var exe = NormalizeExe(text);
        if (exe.Length == 0)
        {
            return false;
        }

        SavePanel(p => p with { PageRules = [.. p.PageRules.Where(r => r.Exe != exe), new PageRule { Exe = exe, PageId = pageId }] });
        return true;
    }

    private void OnShowRuleApps(object sender, RoutedEventArgs e) => ShowRuleApps();

    /// <summary>窓を持つアプリ(ゲームやソフト)を、手前の窓から並べる。押すと exe 名が欄に入る(足すのは「追加」)。</summary>
    internal void ShowRuleApps()
    {
        if (_host is not { } host)
        {
            return;
        }

        var apps = host.WindowApps().Select(a => new RuleAppRow(a.Exe, a.Title)).ToList();
        RuleAppsList.ItemsSource = apps;
        RuleAppsNone.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RuleAppsPanel.Visibility = Visibility.Visible;
        Motion.Appear(RuleAppsPanel);
    }

    private void OnHideRuleApps(object sender, RoutedEventArgs e) => RuleAppsPanel.Visibility = Visibility.Collapsed;

    private void OnPickRuleApp(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string exe })
        {
            PickRuleApp(exe);
        }
    }

    internal void PickRuleApp(string exe)
    {
        RuleExeBox.Text = exe;
        RuleAppsPanel.Visibility = Visibility.Collapsed;
        RuleExeBox.Focus();
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string exe })
        {
            SavePanel(p => p with { PageRules = p.PageRules.Where(r => r.Exe != exe).ToList() });
        }
    }

    // ===== 書き出す・読み込む(FR-12) =====

    private void ShowFileResult(string text, bool ok)
    {
        FileResult.Text = text;
        FileResult.Foreground = (Brush)FindResource(ok ? "AccentBrush" : "WarningBrush");
        FileResult.Visibility = Visibility.Visible;
    }

    private void OnExport(object sender, RoutedEventArgs e) => Export();

    internal void Export()
    {
        if (_host is not { } host || Pick(PickKind.Export) is not { } path)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, PanelFile.Export(host.Settings.Panel));
            ShowFileResult(Strings.Format("Export_Done", Path.GetFileName(path)), ok: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowFileResult(Strings.Get("Export_Failed"), ok: false);
        }
    }

    private void OnImport(object sender, RoutedEventArgs e) => Import();

    /// <summary>読み込み: 読めたら置き換えの確かめを出す(スクリプトは未承認になる)。</summary>
    internal void Import()
    {
        if (_host is not { } host || Pick(PickKind.Import) is not { } path)
        {
            return;
        }

        Panel loaded;
        try
        {
            loaded = PanelFile.Import(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            ShowFileResult(Strings.Get("Import_Failed"), ok: false);
            return;
        }

        _ask(new Confirmation(Glyphs.Import, Strings.Get("Import_Title"),
            Strings.Format("Import_Body", host.Settings.Panel.Pages.Count, loaded.Pages.Count), Strings.Get("Import_Ok"), _ =>
            {
                _pageId = null;
                _selectedId = null;
                _draft = null;
                SavePanel(_ => loaded);
                ShowFileResult(Strings.Get("Import_Done"), ok: true);
            }, Danger: true));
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

        var open = new OpenFileDialog
        {
            Filter = kind switch
            {
                PickKind.App => "*.exe|*.exe",
                PickKind.Script => "*.ps1;*.bat;*.cmd;*.exe|*.ps1;*.bat;*.cmd;*.exe",
                PickKind.Import => "JSON (*.json)|*.json",
                _ => "*.*|*.*",
            },
        };
        return open.ShowDialog() == true ? open.FileName : null;
    }
}
