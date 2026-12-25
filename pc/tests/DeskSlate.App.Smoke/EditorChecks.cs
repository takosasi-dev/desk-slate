// パネルの編集で「直した物が消える」のを防ぐ確かめ: 打っている途中の欄・触れただけの選び・種類の変え直し・元に戻す・直している途中のボタン・読めない動作。
// フォーカスは窓なしでも付く論理フォーカス(FocusManager)で作る。
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static Panel EditorPanel() => new()
    {
        Pages =
        [
            new PanelPageDef
            {
                Id = "p1", Name = "1", Rows = 2, Cols = 3,
                Buttons =
                [
                    new PanelButtonDef { Id = "multi", Row = 0, Col = 0, Label = "multi", Action = new MultiAction { Steps = [.. Enumerable.Range(1, 8).Select(i => new MultiStep { DelayMs = i })] } },
                    new PanelButtonDef { Id = "toggle", Row = 0, Col = 1, Label = "toggle", Action = new ToggleAction() },
                    new PanelButtonDef { Id = "media", Row = 0, Col = 2, Label = "media", Action = new MediaAction() },
                ],
            },
            new PanelPageDef { Id = "p2", Name = "2", Rows = 2, Cols = 2 },
        ],
    };

    private static void CheckEditor(DataPaths paths)
    {
        var settings = new Settings { Port = FreePort(), UsbEnabled = false, Panel = EditorPanel() };
        WithHost(paths, settings, new Fakes(), new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.PanelSection);
            var ed = view.PanelPage;
            CheckTyping(host, view, ed);
            CheckUntouched(host, view, ed);
            CheckKindBack(host, ed);
            CheckUndo(host, view, ed);
            CheckDrafts(host, view, ed);
            CheckTryChip(ed);
            view.Detach();
        });
        CheckUnknownInEditor(paths);
        CheckLeaving(paths);
    }

    private static void FocusOn(IInputElement element) => FocusManager.SetFocusedElement(FocusManager.GetFocusScope((DependencyObject)element), element);

    /// <summary>打っている途中に、端末がトグルを押す・プリセットが書き戻される(どちらも設定の保存)。</summary>
    private static void CheckTyping(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("toggle");
        ed.LabelBox.Text = "打っている途中";
        Await(host.ApplySettingsAsync(host.Settings with { ScriptTimeoutSec = 61 }));
        view.Refresh();
        Check(ed.LabelBox.Text == "打っている途中", $"パネルの中身が変わらない保存では、欄を描き直さない: {ed.LabelBox.Text}");

        FocusOn(ed.LabelBox);
        Await(host.ToggleDoneAsync("toggle", wasOn: false)); // 端末でトグルを押した
        view.Refresh();
        Check(host.Settings.Panel.Find("toggle")?.Button.Action is ToggleAction { On: true } && ed.LabelBox.Text == "打っている途中", $"パネルの中身が変わっても、打っている欄の文字を戻さない: {ed.LabelBox.Text}");
        FocusOn(ed.ChangeButton); // 欄を離れる
        Check(host.Settings.Panel.Find("toggle")?.Button is { Label: "打っている途中", Action: ToggleAction { On: true } }, "欄を離れたら保存する(端末が変えた入り切りはそのまま)");

        // 打つ文字(複数行の欄)も同じ
        ed.SelectButton("media");
        ed.SetKind("text");
        FocusOn(ed.TypeBox);
        ed.TypeBox.Text = "本文の途中";
        Await(host.ToggleDoneAsync("toggle", wasOn: true));
        view.Refresh();
        Check(ed.TypeBox.Text == "本文の途中", $"打つ文字の欄も戻さない: {ed.TypeBox.Text}");
        FocusOn(ed.ChangeButton);
        Check(host.Settings.Panel.Find("media")?.Button.Action is TextAction { Text: "本文の途中" }, "打つ文字の欄を離れたら保存する");
        ed.SetKind("media");
    }

    private sealed class NoSource : PresentationSource
    {
        public override Visual RootVisual { get => null!; set { } }

        public override bool IsDisposed => false;

        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    /// <summary>閉じたままの選びは、車輪・矢印では変わらない(選んだ瞬間に保存されるので、触れただけで中身が消える)。</summary>
    private static void CheckUntouched(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("multi");
        var before = JsonSerializer.Serialize(host.Settings.Panel, SettingsStore.Options);
        var pages = host.Settings.Panel.Pages.Count;
        var scrolled = 0;
        void OnWheel(object s, MouseWheelEventArgs e) => scrolled++;
        view.AddHandler(UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnWheel), handledEventsToo: true);
        ComboBox[] boxes =
        [
            ed.OpenKindBox, ed.Fields.MediaBox, ed.PageTargetBox, ed.AudioTargetBox, ed.AudioCommandBox, ed.AudioPresetBox, ed.AppCommandBox, ed.AppTabBox, ed.PowerCommandBox,
            ed.Fields.SoundModeBox, ed.Fields.SoundOutputBox, ed.Fields.SoundOutput2Box, ed.Fields.AudioDeviceBox, ed.Fields.AudioDevice2Box,
            ed.LiveBox, ed.LiveMonitorBox, ed.LiveMuteBox, ed.PageProps.RowsBox, ed.PageProps.ColsBox, view.LanguageBox, view.MixerPage.QuickBox,
        ];
        foreach (var box in boxes)
        {
            var index = box.SelectedIndex;
            scrolled = 0;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            box.RaiseEvent(wheel);
            Check(wheel.Handled && box.SelectedIndex == index && scrolled == 1, $"{box.Name}: 閉じている間の車輪は中身を変えず、ページの巻きに回す({scrolled})");
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Down) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            box.RaiseEvent(key);
            Check(key.Handled && box.SelectedIndex == index, $"{box.Name}: 閉じている間の矢印は中身を変えない(一覧を開く)");
        }

        view.RemoveHandler(UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnWheel));
        Check(JsonSerializer.Serialize(host.Settings.Panel, SettingsStore.Options) == before && host.Settings.Panel.Pages.Count == pages, "8 ステップのマルチもページの数もそのまま");
    }

    /// <summary>種類を変えて、すぐ元の種類に戻したら、中身も戻る。</summary>
    private static void CheckKindBack(AppHost host, PanelEditor ed)
    {
        ed.SelectButton("multi");
        ed.SetKind("media");
        Check(host.Settings.Panel.Find("multi")?.Button.Action is MediaAction, "種類を変えると保存する");
        ed.SetKind("multi");
        Check(host.Settings.Panel.Find("multi")?.Button.Action is MultiAction { Steps.Count: 8 } m && m.Steps[7].DelayMs == 8, "元の種類に戻すと、前の 8 ステップが戻る");
    }

    private static void CheckUndo(AppHost host, MainView view, PanelEditor ed)
    {
        string Now() => JsonSerializer.Serialize(host.Settings.Panel, SettingsStore.Options);
        while (ed.CanUndo)
        {
            ed.Undo();
        }

        var start = Now();
        Check(!ed.UndoButton.IsEnabled && ed.RedoButton.IsEnabled, "全部戻したら「元に戻す」は押せず、「やり直す」が押せる");
        Check(host.Settings.Panel.Find("multi")?.Button.Action is MultiAction { Steps.Count: 8 } && host.Settings.Panel.Find("toggle")?.Button.Label == "toggle", "いちばん初めまで戻る");
        Check(host.Settings.Panel.Find("toggle")?.Button.Action is ToggleAction { On: false }, "トグルの入り切りは、戻さずに今のまま");

        ed.SelectButton("media");
        ed.Apply(d => d with { Color = "gray" });
        Check(!ed.CanUndo && ed.RedoButton.IsEnabled, "何も変わらない操作は積まない");
        ed.Apply(d => d with { Label = "x" });
        Check(!ed.RedoButton.IsEnabled, "新しく変えたら「やり直す」は消える");
        ed.AddPage();
        Check(ed.PageId is not ("p1" or null), "足したページを開いている");
        Await(host.ToggleDoneAsync("toggle", wasOn: false));
        ed.Undo();
        Check(host.Settings.Panel.Pages.Count == 2 && host.Settings.Panel.Find("media")?.Button.Label == "x", "1 つずつ戻る(ページを足す前)");
        ed.Undo();
        Check(host.Settings.Panel.Find("media")?.Button.Label == "media" && ed.PageId == "p1", "変わったページを開く");
        Check(host.Settings.Panel.Find("toggle")?.Button.Action is ToggleAction { On: true }, "間に端末が変えた入り切りは残る");
        ed.Redo();
        Check(host.Settings.Panel.Find("media")?.Button.Label == "x", "やり直す");
        ed.SelectButton("media");
        FocusOn(ed.LabelBox);
        Check(!view.Shortcut(Key.Z, ModifierKeys.Control) && !view.Shortcut(Key.Z, ModifierKeys.None), "文字の欄の中の Ctrl+Z は、欄の中の元に戻すに譲る");
        ed.LabelBox.Text = "打ちかけ";
        ed.Undo();
        Check(ed.LabelBox.Text == "media", $"戻したら、打ちかけの欄も戻した中身になる: {ed.LabelBox.Text}");
        FocusOn(ed.ChangeButton);
        Check(host.Settings.Panel.Find("media")?.Button.Label == "media" && view.Shortcut(Key.Y, ModifierKeys.Control) && host.Settings.Panel.Find("media")?.Button.Label == "x", "欄の外の Ctrl+Y でやり直す");
        Check(view.Shortcut(Key.Z, ModifierKeys.Control) && host.Settings.Panel.Find("media")?.Button.Label == "media", "欄の外の Ctrl+Z で戻す");
        Await(host.ToggleDoneAsync("toggle", wasOn: true));
        Check(Now() == start, "戻し切ると初めと同じ");
    }

    /// <summary>動作がまだ登録できない形の間: 直した物は全部書きかけとして覚えて、ほかのボタンを見て戻っても残す。端末で動く物と名前は前のまま、登録できた時にまとめて入る。</summary>
    private static void CheckDrafts(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("media");
        ed.SetKind("open"); // 対象が空 = まだ登録できない
        var before = JsonSerializer.Serialize(host.Settings.Panel.Find("media")?.Button, SettingsStore.Options);
        ed.Apply(d => d with { Label = "新しい名前", Color = "teal" });
        Check(JsonSerializer.Serialize(host.Settings.Panel.Find("media")?.Button, SettingsStore.Options) == before && before.Contains("media", StringComparison.Ordinal) && ed.Draft is { Label: "新しい名前", Color: "teal" },
            "動作が書きかけの間は、直したラベルと色も書きかけ(動く物も名前も前のまま)");
        Check(ed.DraftNote.Visibility == Visibility.Visible, "「この動作はまだ保存していません」を出す");
        ed.SelectButton("multi");
        Check(ed.DraftNote.Visibility != Visibility.Visible, "書きかけでないボタンには出さない");
        var cell = ed.CellGrid.Items.Cast<PanelCell>().Single(c => c.Id == "media");
        Check(cell.Unsaved && cell.Tip.Contains(Strings.Get("Draft_Mark"), StringComparison.Ordinal), $"盤のマスに書きかけの印: {cell.Tip}");
        ed.SelectButton("media");
        Check(ed.Draft is { Label: "新しい名前", Color: "teal", Action: OpenAction } && ed.OpenFields.Visibility == Visibility.Visible, "戻ってくると、書きかけの動作とラベルと色が残っている");
        Await(host.ApplySettingsAsync(host.Settings with { ScriptTimeoutSec = 62 }));
        view.Refresh();
        Check(ed.Draft?.Action is OpenAction, "ほかの保存でも書きかけは消えない");
        ed.MoveButton("media", 1, 1);
        Check(ed.Draft is { Action: OpenAction, Row: 1, Col: 1 } && host.Settings.Panel.Find("media")?.Button is { Row: 1, Col: 1, Action: MediaAction }, "書きかけのまま移せる");
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "https://example.com/" } });
        Check(host.Settings.Panel.Find("media")?.Button is { Row: 1, Col: 1, Label: "新しい名前", Color: "teal", Action: OpenAction } && ed.DraftNote.Visibility != Visibility.Visible, "登録できる形になったら、ラベルと色も一緒に保存して、印を消す");
        ed.SetKind("script");
        Click(ed.DraftDiscard);
        Check(ed.Draft?.Action is OpenAction { Target: "https://example.com/" } && ed.DraftNote.Visibility != Visibility.Visible, "書きかけをやめて、保存してある動作に戻せる");
    }

    /// <summary>「試す」の結果の札は、試したボタンを選んでいる間だけ出す。</summary>
    private static void CheckTryChip(PanelEditor ed)
    {
        ed.SelectButton("multi");
        var trying = ed.TrySelectedAsync(); // ステップの間に待ちがある
        ed.SelectButton("media");
        Await(trying);
        Check(ed.TryResultChip.Visibility != Visibility.Visible, "試した結果を、選び直した別のボタンに出さない");
    }

    /// <summary>この版が知らない動作: メディアに見せず、中身を残したまま、見た目だけ直せる。</summary>
    private static void CheckUnknownInEditor(DataPaths paths)
    {
        var buttons = new object[] { new { id = "b1", row = 0, col = 0, label = "x", action = new { type = "from-the-future", speed = 3 } } };
        var panel = new { pages = new[] { new { id = "p1", name = "p", rows = 2, cols = 2, buttons } } };
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false, panel }, new Fakes(), new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            var ed = view.PanelPage;
            ed.SelectButton("b1");
            Check(ed.Fields.KindText.Text == Strings.Get("Kind_unknown") && ed.MediaFields.Visibility != Visibility.Visible && ed.UnknownNote.Visibility == Visibility.Visible,
                "読めない動作は、メディアに見せずに「読めない動作」と出す");
            var cell = ed.CellGrid.Items.Cast<PanelCell>().First();
            Check(cell.KindGlyph == Glyphs.Warning, "盤の種類の印も分ける");
            ed.Apply(d => d);
            Check(ed.DraftNote.Visibility != Visibility.Visible && !cell.Unsaved, "読めない動作は、触っただけでは書きかけにならない");
            ed.Apply(d => d with { Label = "名前だけ変える" });
            Check(host.Settings.Panel.Find("b1")?.Button is { Label: "名前だけ変える", Action: UnknownAction } b
                && JsonSerializer.Serialize(b, SettingsStore.Options).Contains("from-the-future", StringComparison.Ordinal) && ed.DraftNote.Visibility != Visibility.Visible, "ラベルを変えても、読めない中身は残る(書きかけにもしない)");
            ed.SetKind("media");
            Check(host.Settings.Panel.Find("b1")?.Button.Action is MediaAction && ed.UnknownNote.Visibility != Visibility.Visible, "種類を選べば置き換わる");
            view.Detach();
        });
    }

    /// <summary>打っている途中で画面を切り替える・窓をしまう: どちらも LostFocus が来ないので、先に保存する。</summary>
    private static void CheckLeaving(DataPaths paths) =>
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = EditorPanel() }, new Fakes(), new FakeAdb(), host =>
        {
            var main = new MainWindow(host);
            var ed = main.View.PanelPage;
            main.View.ShowSection(MainView.PanelSection);
            ed.SelectButton("media");
            FocusOn(ed.LabelBox);
            ed.LabelBox.Text = "切り替え";
            main.View.ShowSection(MainView.MixerSection);
            Check(host.Settings.Panel.Find("media")?.Button.Label == "切り替え", "打っている途中で画面を切り替えても保存する");

            main.View.ShowSection(MainView.PanelSection);
            FocusOn(ed.LabelBox);
            ed.LabelBox.Text = "Esc で";
            var esc = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            ed.LabelBox.RaiseEvent(esc);
            Check(esc.Handled && host.Settings.Panel.Find("media")?.Button.Label == "Esc で" && !ed.LabelBox.IsFocused, "欄の中の Esc は、保存して欄を離れる(窓はしまわない)");

            var item = (ComboBoxItem)ed.LiveBox.Items[0]!;
            esc = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            item.RaiseEvent(esc);
            Check(!esc.Handled, "開いている選びの Esc は、窓が取らない(一覧だけが閉じる)");
            Check(main.View.Shortcut(Key.D3, ModifierKeys.Control) && main.View.MixerPage.Visibility == Visibility.Visible, "Ctrl+3 でミキサー");
            Check(!main.View.Shortcut(Key.Z, ModifierKeys.Control), "パネルの画面のほかでは Ctrl+Z を使わない");
            main.View.ShowSection(MainView.PanelSection);

            FocusOn(ed.LabelBox);
            ed.LabelBox.Text = "しまう";
            main.Close(); // × = トレイにしまう
            Check(host.Settings.Panel.Find("media")?.Button.Label == "しまう", "打っている途中で × を押しても保存する");
            main.AllowClose = true;
            main.Close();
            Pump();
        });
}
