// キーボードだけで使えるかの確かめ(--press <番>/<数>。番号で分けて並列に回せる)。窓は、利用者の画面とは別の見えないデスクトップに開く(WindowChecks.cs)。
// 全部の画面の全部のボタンを 1 つずつ Space で押し(そのたびに設定を初めへ戻す)、押した後のフォーカスが見える部品に残るかを見る(窓そのものへ落ちると、次の Tab が左の一覧の頭からになる)。
// 一覧の矢印、重ねの中のキー、消した物を戻した後のキーも見る。外へ出る口(ファイルの窓・フォルダ・キー・音・スクリプト)は全部偽。
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckPress(DataPaths paths, int part, int parts)
    {
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Pump();
        Strings.UseLanguage("ja");
        var dir = Path.GetDirectoryName(paths.Settings)!;
        File.WriteAllText(paths.Settings, SettingsStore.Serialize(new Settings
        {
            Port = FreePort(), Panel = EditorSamplePanel(dir), Dashboard = WithApps(SampleDashboard()), Monitors = [SshMonitor, BotMonitor], BlockedApps = ["game.exe", "other.exe"],
            AllowKeyActions = true, AllowScriptActions = true,
        }));
        var host = NewHost(new Fakes(), adb: new FakeAdb { Working = true });
        var main = new MainWindow(host);
        try
        {
            main.ShowAndActivate();
            Pump();
            if (part == 0)
            {
                CheckLists(main.View, main);
                CheckOverlays(host, main.View, main);
                CheckUndoButtons(host, main.View, main);
                CheckPairing(main.View, main);
                CheckFieldUndo(host, main.View, main);
                CheckKeyDialFocus(main.View, main);
            }

            var bad = PressEverything(host, main, part, parts, out var pressed);
            Check(pressed > 300 / parts, $"ボタンを押して回れた: {pressed}");
            Check(bad.Count == 0, $"{pressed} 個のボタンを押した後も、フォーカスが見える部品に残る:\n    {string.Join("\n    ", bad)}");
            Check(OnUserScreen() == 0, $"利用者の画面には何も出ていない: {OnUserScreen()}");
            main.AllowClose = true;
            main.Close();
            Pump();
        }
        finally
        {
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }
    }

    /// <summary>一覧の矢印: 選びが動いて描き直しが来ても、フォーカスは一覧に残る。</summary>
    private static void CheckLists(MainView view, MainWindow main)
    {
        var seen = 0;
        for (var i = 0; i < view.Pages.Length; i++)
        {
            view.ShowSection(i);
            Pump();
            foreach (var list in FindAll<ListBox>(view.Pages[i]).Where(l => l.IsVisible && l.Items.Count > 1).ToList())
            {
                (list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                Check(list.IsKeyboardFocusWithin, $"{i + 1} 番目の画面の一覧 {list.Name} にフォーカスが入る");
                foreach (var key in new[] { Key.Down, Key.Down, Key.Up, Key.Right, Key.Left })
                {
                    Press(main, key);
                    Check(list.IsKeyboardFocusWithin, $"{i + 1} 番目の画面の一覧 {list.Name} の中で {key} を押しても、一覧の中にいる: {PartName(Keyboard.FocusedElement as DependencyObject)}");
                }

                seen++;
            }
        }

        Check(seen >= 3, $"一覧を見て回れた: {seen}");
    }

    /// <summary>確かめと、監視の追加の重ね: どのキーでも後ろの画面へ出ない。閉じたら、出した所へ戻る。</summary>
    private static void CheckOverlays(AppHost host, MainView view, MainWindow main)
    {
        var (ed, first) = (view.PanelPage, host.Settings.Panel.Pages[0]);
        int Buttons() => host.Settings.Panel.Pages[0].Buttons.Count;
        void Walk(FrameworkElement inside, string what)
        {
            foreach (var (key, ctrl) in new[] { (Key.Down, false), (Key.Down, false), (Key.Up, false), (Key.Left, false), (Key.Right, false), (Key.Tab, false), (Key.Tab, false), (Key.Tab, true), (Key.Tab, true) })
            {
                Press(main, key, ctrl);
                Check(inside.IsKeyboardFocusWithin, $"{what}: {(ctrl ? "Ctrl+" : "")}{key} で後ろの画面へ出ない: {PartName(Keyboard.FocusedElement as DependencyObject)}");
            }
        }

        // ボタンを消す確かめ → やめる → 消す → 元に戻す → 続けてキーで動かす
        view.ShowSection(MainView.PanelSection);
        ed.OpenPage(first.Id);
        ed.PickCell(first.Buttons[0].Row, first.Buttons[0].Col);
        ed.Board.FocusCell();
        var all = Buttons();
        Press(main, Key.Delete);
        Check(view.Overlay.IsVisible && view.OverlayCancel.IsKeyboardFocused, "Delete で確かめが出て、「やめる」にフォーカスがある");
        Walk(view.Overlay, "消す確かめ");
        Press(main, Key.Escape);
        Check(!view.Overlay.IsVisible && main.IsVisible && Buttons() == all && ed.Board.IsKeyboardFocusWithin, "Esc で確かめだけが閉じ、下絵に戻る");
        Press(main, Key.Delete);
        view.OverlayOk.Focus();
        Press(main, Key.Enter);
        Check(Buttons() == all - 1 && ed.Board.IsKeyboardFocusWithin, $"「消す」で消え、下絵に戻る: {Buttons()}");
        Press(main, Key.Z, ctrl: true);
        Check(Buttons() == all && ed.SelectedId == first.Buttons[0].Id, "Ctrl+Z で戻り、戻ったボタンが選ばれている");
        Press(main, Key.D, ctrl: true);
        Check(Buttons() == all + 1, $"そのまま Ctrl+D で複製できる: {Buttons()}");
        Press(main, Key.Z, ctrl: true);

        // 監視の追加と編集
        view.ShowSection(MainView.MonitorSection);
        var page = view.MonitorPage;
        Pump();
        page.AddButton.Focus();
        Press(main, Key.Enter);
        Check(page.DialogOpen && page.NameBox.IsKeyboardFocused, "監視の「追加」で重ねが出て、名前の欄にフォーカスがある");
        Walk(page.Dialog, "監視の追加");
        Press(main, Key.Escape);
        Check(!page.DialogOpen && main.IsVisible && page.AddButton.IsKeyboardFocused, $"Esc で重ねが閉じ、「追加」に戻る: {page.DialogOpen} {main.IsVisible} {PartName(Keyboard.FocusedElement as DependencyObject)}");
        page.EditButton.Focus();
        Press(main, Key.Enter);
        Check(page.SaveDialog() && page.EditButton.IsKeyboardFocused, "「編集」で開いて保存すると、「編集」に戻る");
    }

    /// <summary>「元に戻す」を使い切ると「やり直す」へ、「やり直す」を使い切ると「元に戻す」へ、フォーカスが移る(押せなくなったボタンに残すと、窓へ落ちる)。</summary>
    private static void CheckUndoButtons(AppHost host, MainView view, MainWindow main)
    {
        void Walk(string what, Button undo, Button redo)
        {
            foreach (var (press, next) in new[] { (undo, redo), (redo, undo), (undo, redo) })
            {
                press.Focus();
                for (var i = 0; i < 60 && press.IsEnabled; i++)
                {
                    Check(press.IsKeyboardFocused, $"{what}: 押せる間は {press.Name} にいる: {PartName(Keyboard.FocusedElement as DependencyObject)}");
                    Press(main, Key.Space);
                }

                Pump();
                Check(!press.IsEnabled && next.IsKeyboardFocused, $"{what}: {press.Name} を使い切ると {next.Name} へ: {PartName(Keyboard.FocusedElement as DependencyObject)}");
            }
        }

        var ed = view.PanelPage;
        view.ShowSection(MainView.PanelSection);
        ed.PickCell(host.Settings.Panel.Pages[0].Buttons[0].Row, host.Settings.Panel.Pages[0].Buttons[0].Col);
        ed.DuplicateSelected();
        ed.DuplicateSelected();
        Pump();
        Walk("パネル", ed.UndoButton, ed.RedoButton);

        var dv = view.DashboardPage;
        view.ShowSection(MainView.DashboardSection);
        dv.AddPage();
        dv.AddPage();
        Pump();
        Walk("ダッシュボード", dv.UndoButton, dv.RedoButton);
    }

    /// <summary>ペアリングをキーだけで: 「端末を追加」→「やめる」→ 戻る。要求が来てもフォーカスは「やめる」のまま(番号を見ずに許可しない)。「許可」を押した後は「端末を追加」へ。</summary>
    private static void CheckPairing(MainView view, MainWindow main)
    {
        string At() => PartName(Keyboard.FocusedElement as DependencyObject);
        view.ShowSection(MainView.StatusSection);
        Pump();
        view.AddDeviceButton.Focus();
        Press(main, Key.Space);
        Check(view.CancelPairButton.IsKeyboardFocused, $"「端末を追加」を押すと「やめる」へ: {At()}");
        Press(main, Key.Space);
        Check(view.AddDeviceButton.IsKeyboardFocused, $"「やめる」で「端末を追加」へ戻る: {At()}");
        view.AddDeviceButton.Focus();
        Press(main, Key.Space);
        var asked = view.DecideAsync(new PairingPrompt("dev-x", "dtab", "407193"), CancellationToken.None);
        Check(WaitFor(() => view.ApproveButton is { IsVisible: true, IsEnabled: true }) && view.CancelPairButton.IsKeyboardFocused, $"要求が来ても、フォーカスは「やめる」のまま: {At()}");
        view.ApproveButton.Focus();
        Press(main, Key.Space);
        Check(WaitFor(() => asked.IsCompleted) && asked.Result, "「許可」で決まる");
        Check(WaitFor(() => view.AddDeviceButton.IsKeyboardFocused), $"結果が出ると「端末を追加」へ: {At()}");
    }

    /// <summary>使い回す欄(監視の重ね・ダッシュボードのタイル・名前の重ね): 別の物を開いた後の Ctrl+Z で、前の物の文が戻らない(戻ると、そのまま今の物に保存される)。</summary>
    private static void CheckFieldUndo(AppHost host, MainView view, MainWindow main)
    {
        var seen = 0;
        void Keep(string what, FrameworkElement of)
        {
            Pump();
            foreach (var box in FindAll<TextBox>(of).Where(b => b is { IsVisible: true, IsReadOnly: false }).ToList())
            {
                var text = box.Text;
                box.Focus();
                Press(main, Key.Z, ctrl: true);
                Check(box.IsKeyboardFocused && box.Text == text, $"{what} の {box.Name}: Ctrl+Z で前の物の文が戻らない: 「{text}」→「{box.Text}」");
                seen++;
            }
        }

        view.ShowSection(MainView.MonitorSection);
        var page = view.MonitorPage;
        foreach (var m in host.Settings.Monitors.Concat(host.Settings.Monitors))
        {
            page.OpenDialog(m.Id);
            Keep($"監視 {m.Name}", page.Dialog);
            page.CloseDialog();
        }

        view.ShowSection(MainView.DashboardSection);
        var (dv, tiles) = (view.DashboardPage, host.Settings.Dashboard.Pages[0]);
        dv.OpenPage(tiles.Id);
        foreach (var t in tiles.Tiles)
        {
            dv.SelectTile(t.Id);
            Keep($"タイル {t.Kind} {t.Title}", dv.SideBox);
        }

        foreach (var name in new[] { "1 つ目", "2 つ目" })
        {
            view.Ask(new Confirmation(Glyphs.Rename, "名前", "", "変える", _ => { }, Input: name));
            Keep($"名前の重ね {name}", view.Overlay);
            view.CloseOverlay();
        }

        Check(seen > 20, $"欄を見て回れた: {seen}");
    }

    /// <summary>キーのつまみの登録: 前の欄からフォーカスが移っても、移った先は待ち続ける(離れた欄が止めるのは自分だけ)。ほかへ移れば止まる。</summary>
    private static void CheckKeyDialFocus(MainView view, MainWindow main)
    {
        var ed = view.PanelPage;
        view.ShowSection(MainView.PanelSection);
        ActNew(view, ed, "keyDial");
        Pump();
        var k = ed.Inspector.Root.KeyDial;
        k.DownButton.Focus();
        Press(main, Key.Space);
        Check(k.DownButton.IsChecked == true && k.DownButton.IsKeyboardFocused, "Space で「下」が待ち始める");
        foreach (var slot in new[] { k.PressButton, k.UpButton })
        {
            slot.IsChecked = true;
            Pump();
            Check(slot.IsKeyboardFocused && new[] { k.UpButton, k.DownButton, k.PressButton }.Where(b => b.IsChecked == true).SequenceEqual([slot]), $"{slot.Name} だけが待っている");
        }

        ed.LabelBox.Focus();
        Pump();
        Check(!ed.Capturing, "名前の欄へ移ると、待つのをやめる");
        Press(main, Key.Escape);
    }

    private static string PartName(DependencyObject? at) => at switch
    {
        null => "(どこにも無い)",
        Window => "(窓)",
        FrameworkElement f => $"{f.GetType().Name} {(f.Name.Length > 0 ? f.Name : UIElementAutomationPeer.CreatePeerForElement(f)?.GetName())}",
        _ => at.GetType().Name,
    };

    /// <summary>
    /// 全部のボタンを押して回る(parts 個に 1 つずつ)。見る物: 窓がしまわれない、押した後のフォーカスが見える部品に残る(流す枠だけに残るのは、落ちたのと同じ)、確かめは中にフォーカスを持ち、Esc で押したボタンへ戻る。
    /// </summary>
    private static List<string> PressEverything(AppHost host, MainWindow main, int part, int parts, out int pressed)
    {
        var (start, bad, count) = (host.Settings, new List<string>(), 0);
        var (view, ed) = (main.View, main.View.PanelPage);
        ed.Pick = _ => null;
        view.ScanPadPage.PickFolder = _ => null;

        void Reset()
        {
            for (var i = 0; i < 5 && view.CloseOverlay(); i++)
            {
                Pump();
            }

            ed.DiscardDraft();
            var set = host.ApplySettingsAsync(start);
            WaitFor(() => set.IsCompleted);
            view.Refresh();
            if (!main.IsVisible)
            {
                main.ShowAndActivate();
            }
        }

        void Round(string at, Func<DependencyObject> root, Action ready)
        {
            for (var i = 0; ; i++)
            {
                if (i % parts != part)
                {
                    continue;
                }

                Reset();
                ready();
                Pump();
                var all = FindAll<ButtonBase>(root()).Where(b => b is { IsVisible: true, IsEnabled: true, Focusable: true, IsTabStop: true } && b.TemplatedParent is not (ComboBox or ScrollBar or Slider)).ToList();
                if (i >= all.Count)
                {
                    return;
                }

                var b = all[i];
                if (b.Name is "LanCheck")
                {
                    continue; // オンにすると、外から見える口を開く
                }

                var name = PartName(b);
                void Say(string what) => bad.Add($"{at} [{i}] {name}: {what}");
                b.Focus();
                if (!b.IsKeyboardFocused)
                {
                    Say("フォーカスが入らない: " + PartName(Keyboard.FocusedElement as DependencyObject));
                    continue;
                }

                count++;
                Press(main, Key.Space);
                if (view.Overlay.IsVisible)
                {
                    if (!view.Overlay.IsKeyboardFocusWithin)
                    {
                        Say("確かめの中にフォーカスが無い: " + PartName(Keyboard.FocusedElement as DependencyObject));
                    }

                    Press(main, Key.Escape);
                    if (view.Overlay.IsVisible || !main.IsVisible)
                    {
                        Say($"Esc で確かめだけが閉じない(重ね {view.Overlay.IsVisible} 窓 {main.IsVisible})");
                        continue;
                    }

                    if (PartName(Keyboard.FocusedElement as DependencyObject) is var back && back != name)
                    {
                        Say("確かめをやめた後のフォーカス: " + back);
                        continue;
                    }

                    Press(main, Key.Space);
                    WaitFor(() => view.OverlayOk.IsEnabled);
                    view.BackupResult.Visibility = Visibility.Collapsed; // 前に戻した時の文
                    view.ConfirmOverlay();
                    if (FieldKit.Up(b).Contains(view.BackupList))
                    {
                        WaitFor(() => view.BackupResult.IsVisible); // 控えに戻すのは、ファイルを読み書きした後。待たないと、次の場面の途中で設定が入れ替わる
                    }
                }

                Pump();
                Pump();
                if (InputManager.Current.IsInMenuMode || Keyboard.FocusedElement is MenuItem or ContextMenu)
                {
                    Press(main, Key.Escape);
                }

                if (!main.IsVisible)
                {
                    Say("窓がしまわれた");
                }
                else if (!WaitFor(() => Keyboard.FocusedElement is FrameworkElement { IsVisible: true } and not (Window or ScrollViewer))) // 「試す」は、終わるのを待ってから戻る
                {
                    Say("押した後のフォーカス: " + PartName(Keyboard.FocusedElement as DependencyObject));
                }
            }
        }

        foreach (var i in Enumerable.Range(0, view.Pages.Length).Where(i => i != MainView.PanelSection))
        {
            Round($"{i + 1} 番目の画面", () => view.Pages[i], () => view.ShowSection(i));
        }

        view.ShowSection(MainView.PanelSection);
        var first = start.Panel.Pages[0];
        Round("パネル(何も選んでいない)", () => ed, () => ed.OpenPage(first.Id));
        foreach (var page in start.Panel.Pages.Take(3))
        {
            foreach (var d in page.Buttons)
            {
                Round($"パネル {page.Name} {d.Label}({PanelEditor.KindName(d.Action)})", () => ed.Side, () =>
                {
                    ed.OpenPage(page.Id);
                    ed.PickCell(d.Row, d.Col);
                });
            }
        }

        Round("パネル 空のマス", () => ed.Side, () =>
        {
            ed.OpenPage(first.Id);
            var (row, col) = ed.FreeSlot()!.Value;
            ed.PickCell(row, col);
        });

        // ほかのページの固定ボタンが出る空きのマス: 「元のボタンを開く」は、押すと自分が消える
        var (pin, to) = first.Buttons.SelectMany(_ => start.Panel.Pages.Skip(1), (b, p) => (b, p)).First(x => x.b.Row < x.p.Rows && x.b.Col < x.p.Cols && x.p.Buttons.All(o => (o.Row, o.Col) != (x.b.Row, x.b.Col)));
        Round("パネル 固定ボタンの出る空きのマス", () => ed.SlotPin, () =>
        {
            ed.OpenPage(first.Id);
            ed.SelectButton(pin.Id);
            ed.SetPinned(true);
            ed.OpenPage(to.Id);
            ed.PickCell(pin.Row, pin.Col);
        });
        Reset();
        pressed = count;
        return bad;
    }
}
