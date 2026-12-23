// 読み上げソフト・UI オートメーションから見た画面(本物の実行の確かめ 2026-11-27 で見つけた分)。
// 窓は出さない: 画面を決まった大きさで並べ、AutomationPeer を UI オートメーションと同じ順にたどる。
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>UI オートメーションの「切り替え」(スクリーン リーダーの操作)。マウスのクリックとは別の道を通る。</summary>
    private static void UiaToggle(UIElement element) =>
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(element).GetPattern(PatternInterface.Toggle)).Toggle();

    private static void Layout(FrameworkElement root)
    {
        root.InvalidateMeasure();
        root.Measure(new Size(1180, 900));
        root.Arrange(new Rect(0, 0, 1180, 900));
        root.UpdateLayout();
        Pump();
        root.UpdateLayout();
    }

    /// <param name="fresh">前にたどった時の子の覚えを捨てる(その時に隠れていた画面は、子が空のまま覚えられている)。</param>
    private static List<AutomationPeer> Peers(AutomationPeer root, bool fresh = false)
    {
        var all = new List<AutomationPeer>();
        void Walk(AutomationPeer p)
        {
            all.Add(p);
            if (fresh)
            {
                p.ResetChildrenCache();
            }

            foreach (var c in p.GetChildren() ?? [])
            {
                Walk(c);
            }
        }

        Walk(root);
        return all;
    }

    private static void CheckA11y(AppHost host, MainView view)
    {
        var sv = view.SafetyPage;
        view.ShowSection(MainView.SafetySection);

        // ----- 1. スイッチは UI オートメーションの切り替えでも設定に入る -----
        Await(host.ApplySettingsAsync(host.Settings with { AllowKeyActions = true, Panic = false }));
        view.Refresh();
        UiaToggle(sv.KeyActionsCheck);
        Check(WaitFor(() => !host.Settings.AllowKeyActions), "UIA の切り替えで「キーの動作を使う」がオフになる(見た目だけ変わらない)");
        view.Refresh();
        UiaToggle(sv.KeyActionsCheck);
        Check(view.Overlay.Visibility == Visibility.Visible && !host.Settings.AllowKeyActions && sv.KeyActionsCheck.IsChecked == false,
            "UIA の切り替えでオンにする時も、確かめを出す(まだオフ)");
        view.ConfirmOverlay();
        Check(WaitFor(() => host.Settings.AllowKeyActions), "UIA の切り替え → 確かめ →「オンにする」でオン");
        Await(host.ApplySettingsAsync(host.Settings with { AllowKeyActions = false }));

        UiaToggle(sv.PanicButton);
        Check(WaitFor(() => host.Settings.Panic), "UIA の切り替えで非常停止が入る(『安全』のボタン)");
        view.Refresh();
        UiaToggle(view.PanicButton);
        Check(WaitFor(() => !host.Settings.Panic), "UIA の切り替えで非常停止が解ける(『状態』のボタン)");
        view.Refresh();

        var clicks = 0;
        var box = new ClickCheckBox();
        box.Click += (_, _) => clicks++;
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, null);
        Check(clicks == 1 && box.IsChecked == true, $"マウスやキーのクリックでは Click は 1 回だけ: {clicks}");
        UiaToggle(box);
        Check(clicks == 2 && box.IsChecked == false, $"UIA の切り替えでも Click が 1 回出る: {clicks}");

        // ----- 2. 部品の名前 -----
        Layout(view);
        var root = UIElementAutomationPeer.CreatePeerForElement(view);
        var names = Peers(root).Select(p => p.GetName()).ToList();
        string[] nav = ["Nav_Status", "Nav_Panel", "Nav_Mixer", "Nav_Dashboard", "Nav_Monitor", "Nav_ScanPad", "Nav_Safety", "Nav_Settings"];
        var navNames = view.NavList.Items.Cast<ListBoxItem>().Select(i => UIElementAutomationPeer.CreatePeerForElement(i).GetName()).ToList();
        Check(navNames.SequenceEqual(nav.Select(Strings.Get)), $"左の一覧の 8 項目に名前がある: {string.Join("/", navNames)}");
        string[] switches = ["Safety_AllowKeys", "Safety_AllowScripts", "Safety_AllowPower"];
        var switchNames = new[] { sv.KeyActionsCheck, sv.ScriptActionsCheck, sv.PowerActionsCheck }.Select(c => UIElementAutomationPeer.CreatePeerForElement(c).GetName()).ToList();
        Check(switchNames.SequenceEqual(switches.Select(Strings.Get)), $"動作の種類のスイッチに名前がある: {string.Join("/", switchNames)}");
        Check(names.Contains(Strings.Get("Safety_Add")) && names.Contains(Strings.Get("Safety_AddRunning")), "記号と字を並べたボタン(追加・今動いているアプリから足す)に名前がある");

        // 全部の画面の、打つ欄・選びの箱・つまみに名前がある(隣の見出しの字は、読み上げの名前にならない)
        var nameless = new List<string>();
        for (var i = 0; i < view.NavList.Items.Count; i++)
        {
            view.ShowSection(i);
            Layout(view);
            nameless.AddRange(FindAll<Control>(view).Where(c => c is TextBox or ComboBox or Slider && c.TemplatedParent is not ComboBox)
                .Where(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() is null or "").Select(c => $"{i}:{c.GetType().Name} {c.Name}"));
        }

        view.ShowSection(MainView.SafetySection);
        Check(nameless.Count == 0, $"全部の画面の、打つ欄・選びの箱・つまみに名前がある: {string.Join(", ", nameless.Distinct())}");

        // ----- 3. 入力を送らないアプリの「外す」が、描き直しの後も UI オートメーションに出る -----
        // WPF は行の部品(ItemAutomationPeer)を行の中身の Equals で引いて使い回す。文字列をそのまま並べると、描き直しの後も前の行の部品が残り、
        // その子(外す)は画面から外れた古いボタンを指す(実物の UI オートメーションでは行の中が空に見えた)
        var listPeer = UIElementAutomationPeer.CreatePeerForElement(sv.BlockedList);
        List<(string Name, int Live)> BlockedRows()
        {
            Layout(view);
            listPeer.ResetChildrenCache();
            return (listPeer.GetChildren() ?? []).Select(r => (r.GetName(), Peers(r).Count(p => p.GetAutomationControlType() == AutomationControlType.Button
                && p is UIElementAutomationPeer { Owner: Visual v } && v.IsDescendantOf(sv.BlockedList)))).ToList();
        }

        Await(host.ApplySettingsAsync(host.Settings with { BlockedApps = ["code.exe"] }));
        view.Refresh();
        _ = BlockedRows();
        Await(host.ApplySettingsAsync(host.Settings with { BlockedApps = ["code.exe", "other.exe"] }));
        view.Refresh(); // ItemsSource を入れ直す(名前の同じ行が残る)
        var rows = BlockedRows();
        Check(rows.SequenceEqual([("code.exe", 1), ("other.exe", 1)]), $"入力を送らないアプリの各行に、今の画面の「外す」が出る: {string.Join(", ", rows)}");
        Await(host.ApplySettingsAsync(host.Settings with { BlockedApps = [] }));
        view.Refresh();

        // ----- 4. 実行の記録: 中身の同じ行が 1 つにまとまらない -----
        var at = new DateTimeOffset(2026, 11, 27, 19, 42, 17, TimeSpan.FromHours(9));
        var same = new ExecRecord(at, "スクリプト", Reasons.NotApproved, null, "");
        sv.ShowLog([same, same, same]);
        Layout(view);
        var logPeer = UIElementAutomationPeer.CreatePeerForElement(sv.LogList);
        logPeer.ResetChildrenCache();
        var logRows = logPeer.GetChildren() ?? [];
        Check(logRows.Count == 3 && logRows.All(r => r.GetName().Contains("スクリプト", StringComparison.Ordinal)), $"実行の記録の同じ中身の 3 行が 3 行のまま見える: {logRows.Count}");
        sv.ShowLog([]);

        // ----- 5. パネルのマスに名前がある -----
        view.ShowSection(MainView.PanelSection);
        Layout(view);
        var gridPeer = UIElementAutomationPeer.CreatePeerForElement(view.PanelPage.CellGrid);
        gridPeer.ResetChildrenCache();
        var cells = Peers(gridPeer).Where(p => p.GetAutomationControlType() == AutomationControlType.ListItem).ToList();
        Check(cells.Count > 0 && cells.All(c => c.GetName().Length > 0), $"パネルのマスに名前がある: {cells.Count(c => c.GetName().Length > 0)}/{cells.Count}");
        var picks = view.PanelPage.PagesList.AddMenu().Items.Cast<MenuItem>().Select(i => UIElementAutomationPeer.CreatePeerForElement(i).GetName()).ToList();
        Check(picks.Count >= 2 && picks.All(n => n.Length > 0) && picks.Contains("Discord"), $"コードで作る項目(ページを足す)に名前がある: {string.Join("/", picks)}");
        view.ShowSection(MainView.SafetySection);
    }
}
