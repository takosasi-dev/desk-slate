// このページを出すアプリ(パネルのページの設定と、ダッシュボードの横の欄で同じ部品)の確かめ: 足す・外す・離れたら戻す・ほかのページから移す・元に戻す・ページの札の印・Esc・読み上げ。
// 窓を出さないので、ボタンは Click、欄のキーは作った KeyEventArgs、スイッチは UI オートメーションの切り替えで動かす。押した後のフォーカスは PressChecks.cs(見えないデスクトップ)で見る。
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>見本の 1 枚目に、アプリを 2 つ付けた物(押して回る確かめと、窓の Tab の回りで、行の部品も通すため)。</summary>
    private static Dashboard WithApps(Dashboard d) =>
        d with { Pages = [d.Pages[0] with { Apps = [new DashApp { Exe = "game.exe", Back = true }, new DashApp { Exe = "obs64.exe" }] }, .. d.Pages.Skip(1)] };

    private static void CheckPageApps(AppHost host, MainView view, DashboardView dv)
    {
        CheckDashApps(host, view, dv);
        CheckRuleBack(host, view, view.PanelPage);
        view.ShowSection(MainView.DashboardSection);
    }

    private static List<RuleRow> RowsOf(PageApps rules) => [.. rules.RulesList.Items.Cast<RuleRow>()];

    private static T RowPart<T>(PageApps rules, string exe) where T : FrameworkElement => FindAll<T>(rules.RulesList).Single(b => b.Tag is string tag && tag == exe);

    /// <summary>ダッシュボードの横の欄。</summary>
    private static void CheckDashApps(AppHost host, MainView view, DashboardView dv)
    {
        var rules = dv.Rules;
        string All() => string.Join(" / ", host.Settings.Dashboard.Pages.Select(p => $"{p.Id}:{string.Join(",", (p.Apps ?? []).Select(a => a.Exe + (a.Back ? "+" : "")))}"));
        string Marks() => string.Join(" / ", dv.PageTabs.Items.Cast<DashPageTab>().Select(t => $"{t.Id}:{t.Status}"));
        string Shows(params string[] exes) => Strings.Format("Page_Auto", string.Join(", ", exes));
        void Type(string text)
        {
            rules.RuleExeBox.Text = text;
            rules.RuleExeBox.RaiseEvent(KeyArgs(Key.Enter));
            Layout(view);
        }

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "desk", Name = "机", Tiles = [Tile("a", "cpu")] }, new DashPageDef { Id = "game", Name = "ゲーム", Tiles = [Tile("b", "gpu")] }] },
        }));
        view.ShowSection(MainView.DashboardSection);
        dv.SelectTile(null);
        dv.OpenPage("desk");
        view.Refresh();
        Layout(view);

        // ----- 何も無い時 -----
        Check(Shown(dv.AppsBox) && dv.AppsBox.Header as string == Strings.Get("Rules_Header") && rules.RulesNote.Text == Strings.Get("Rules_Note") && Shown(rules.RulesNone) && Shown(rules.RuleAddPart) && RowsOf(rules).Count == 0,
            "タイルを選んでいない時の横の欄に「このページを出すアプリ」がある(まだ無い)");
        Check(Marks() == "desk: / game:" && dv.PageTabs.Items.Cast<DashPageTab>().All(t => t.Tip == t.Name) && FindAll<TextBlock>(dv.PageTabs).Where(b => b.Text == Glyphs.Switch).All(b => !Shown(b)), $"札に印は無い: {Marks()}");
        Type("  ");
        Check(All() == "desk: / game:", "空の名前は足さない");

        // ----- 足す: Enter・「追加」・開いているアプリから -----
        Type(" Game ");
        Check(All() == "desk:game.exe+ / game:" && rules.RuleExeBox.Text.Length == 0 && !Shown(rules.RulesNone), $"Enter で足す(小文字と .exe。初めは「戻す」がオン): {All()}");
        Check(RowsOf(rules) is [{ Exe: "game.exe", Back: true, Idle: false }] && RowPart<ClickCheckBox>(rules, "game.exe") is { IsChecked: true, Visibility: Visibility.Visible }, "行に、オンの「戻す」が出る");
        Check(Marks() == $"desk:{Shows("game.exe")} / game:" && dv.PageTabs.Items.Cast<DashPageTab>().First().Tip == $"机\n{Shows("game.exe")}" && FindAll<TextBlock>(dv.PageTabs).Count(b => b.Text == Glyphs.Switch && Shown(b)) == 1,
            $"そのページの札にだけ印が付き、どのアプリかを出す: {Marks()}");
        rules.RuleExeBox.Text = "obs64.exe";
        Click(rules.RuleAddButton);
        Layout(view);
        Check(All() == "desk:game.exe+,obs64.exe+ / game:" && RowsOf(rules).Count == 2, $"「追加」でも足せる: {All()}");
        var before = host.Settings.Dashboard;
        Type("GAME.EXE");
        Check(All() == "desk:game.exe+,obs64.exe+ / game:" && ReferenceEquals(host.Settings.Dashboard.Pages[0].Apps, before.Pages[0].Apps) && rules.RuleExeBox.Text.Length == 0, "もうこのページにあるアプリは、そのまま(保存もしない)");

        FocusOn(rules.RulePickButton);
        Click(rules.RulePickButton);
        Layout(view);
        Check(rules.RuleApps.IsOpen && rules.RuleApps.List.Items.Count == 3, "窓を持つアプリの一覧が出る");
        FocusOn(rules.RuleApps.CloseButton);
        Check(view.CloseOverlay() && !rules.RuleApps.IsOpen && HandFocus(view) == rules.RulePickButton && dv.SelectedId is null, "Esc で一覧だけが閉じて、出したボタンへ戻る");
        Check(!view.CloseOverlay(), "もう閉じる物は無い");
        Click(rules.RulePickButton);
        rules.RuleApps.Choose(rules.RuleApps.List.Items.Cast<WindowAppRow>().Single(r => r.Exe == "discord.exe"));
        Check(rules.RuleExeBox.Text == "discord.exe" && !rules.RuleApps.IsOpen && RowsOf(rules).Count == 2, "選ぶと、欄に名前が入る(足すのは「追加」)");

        // ----- 別のページへ移ると、打ちかけと一覧は片付く -----
        Click(rules.RulePickButton);
        dv.OpenPage("game");
        Layout(view);
        Check(rules.RuleExeBox.Text.Length == 0 && !rules.RuleApps.IsOpen && RowsOf(rules).Count == 0 && Shown(rules.RulesNone), "別のページを開くと、打ちかけの名前と一覧が片付く");
        dv.OpenPage("desk");
        Layout(view);

        // ----- 離れたら戻す -----
        var (row, back) = (RowsOf(rules)[0], RowPart<ClickCheckBox>(rules, "game.exe"));
        UiaToggle(back);
        Check(All() == "desk:game.exe,obs64.exe+ / game:" && back.IsChecked == false, $"「戻す」を切る: {All()}");
        Check(ReferenceEquals(RowsOf(rules)[0], row) && ReferenceEquals(RowPart<ClickCheckBox>(rules, "game.exe"), back) && !row.Back, "行の部品は作り直さない");
        dv.Undo();
        Check(All() == "desk:game.exe+,obs64.exe+ / game:" && back.IsChecked == true, "元に戻すと、スイッチも戻る");
        dv.Redo();
        Check(All() == "desk:game.exe,obs64.exe+ / game:" && back.IsChecked == false, "やり直す");

        // ----- ほかのページから移す(戻すかどうかも付いて行く) -----
        dv.OpenPage("game");
        Type("game");
        var moved = Strings.Format("Rule_Moved", "game.exe", "机");
        Check(All() == "desk:obs64.exe+ / game:game.exe" && Shown(dv.AppMoved) && dv.AppMovedText.Text == moved, $"ほかのページにあったアプリは、「戻す」の設定ごと移して、そう言う: {All()} {dv.AppMovedText.Text}");
        Check(Marks() == $"desk:{Shows("obs64.exe")} / game:{Shows("game.exe")}", $"両方の札の印が合う: {Marks()}");
        dv.Undo();
        Layout(view);
        Check(All() == "desk:game.exe,obs64.exe+ / game:" && RowsOf(rules).Count == 0 && dv.PageTabs.Items.Cast<DashPageTab>().Single(t => t.Selected).Id == "game" && !Shown(dv.AppMoved), $"元に戻すと、前のページへ返る(開いているページは動かない): {All()}");
        dv.Redo();
        Layout(view);
        Check(All() == "desk:obs64.exe+ / game:game.exe" && RowsOf(rules) is [{ Exe: "game.exe", Back: false }], "やり直すと、また移る");
        Type("obs64.exe");
        Check(Shown(dv.AppMoved), "もう 1 つ移すと、知らせが出る");
        dv.SelectTile("b");
        Check(!Shown(dv.AppsBox) && Shown(dv.EditForm), "タイルを選ぶと、横の欄はタイルの欄だけになる");
        dv.SelectTile(null);
        Check(Shown(dv.AppsBox) && !Shown(dv.AppMoved), "選びを外すと戻る。知らせは消えている");

        // ----- 元に戻す時は、変わった所が見える -----
        dv.SelectTile("b");
        dv.Undo();
        Check(All() == "desk:obs64.exe+ / game:game.exe" && dv.SelectedId is null && Shown(dv.AppsBox), "アプリの変更を戻すと、選びを外して、変わった一覧を見せる");
        dv.OpenPage("desk");
        dv.Undo();
        Check(All() == "desk:game.exe,obs64.exe+ / game:" && dv.PageTabs.Items.Cast<DashPageTab>().Single(t => t.Selected).Id == "desk", "ほかのページを見ていても、開いているページが変わったなら、そのまま");

        // ----- 外す・ほかの変更に付いて来る -----
        Layout(view);
        Click(RowPart<Button>(rules, "obs64.exe"));
        Check(All() == "desk:game.exe / game:" && RowsOf(rules) is [{ Exe: "game.exe" }] && Marks() == $"desk:{Shows("game.exe")} / game:", $"外す: {All()}");
        dv.AddTile("clock");
        dv.RemoveTile("a");
        dv.SelectTile(null);
        Check(All() == "desk:game.exe / game:", "タイルを足して外しても、アプリは残る");
        dv.DeletePage("desk");
        Check(All() == "game:", "ページを消すと、そのページのアプリも消える");
        dv.Undo();
        Check(All() == "desk:game.exe / game:" && Marks() == $"desk:{Shows("game.exe")} / game:", "ページを戻すと、アプリも戻る");
        var stored = new SettingsStore(DeskSlate.Link.DataPaths.Resolve().Settings, SystemClock.Instance).Load().Settings.Dashboard;
        Check(stored.Pages[0].Apps is [{ Exe: "game.exe", Back: false }] && stored.Pages[1].Apps is null, "settings.json に残る(無いページには書かない)");
        Layout(view);
        Click(RowPart<Button>(rules, "game.exe"));
        Check(All() == "desk: / game:" && host.Settings.Dashboard.Pages[0].Apps is null && Shown(rules.RulesNone), "最後の 1 つを外すと、初めに戻る");

        // ----- 読み上げ: どのアプリの行かが分かる -----
        Type("game.exe");
        var (name, remove) = (Strings.Get("Rules_Back"), RowPart<Button>(rules, "game.exe"));
        back = RowPart<ClickCheckBox>(rules, "game.exe");
        Check(UIElementAutomationPeer.CreatePeerForElement(back) is var b && b.GetName() == name && b.GetHelpText() == "game.exe" && UIElementAutomationPeer.CreatePeerForElement(remove) is var r && r.GetName() == Strings.Get("Rules_Remove") && r.GetHelpText() == "game.exe",
            "スイッチと「外す」の名前と、どのアプリか");
        Check(AutomationProperties.GetItemStatus(FindAll<RadioButton>(dv.PageTabs).First()) == Shows("game.exe"), "札の状態として、出すアプリを読む");

        // ----- 「移しました」は、今の並びの話をしている間だけ -----
        dv.OpenPage("game");
        Type("game.exe");
        Await(host.ApplySettingsAsync(s => s with { NowPlayingEnabled = !s.NowPlayingEnabled }));
        view.Refresh();
        Check(Shown(dv.AppMoved), "関係の無い設定が変わっても、移した知らせは残る");
        Await(host.ApplySettingsAsync(s => s with { Dashboard = before, NowPlayingEnabled = !s.NowPlayingEnabled }));
        view.Refresh();
        Check(!Shown(dv.AppMoved) && !dv.CanUndo, "ほかの画面が並びを変えたら、移した知らせは消える(元に戻す事もできない)");
    }

    /// <summary>パネルのページの設定: 初めは戻さない・スイッチ・移しても付いて行く・効かない行には出さない。</summary>
    private static void CheckRuleBack(AppHost host, MainView view, PanelEditor ed)
    {
        var (keep, rules) = (host.Settings.Panel, ed.PageProps.Rules);
        string All() => string.Join(" ", host.Settings.Panel.PageRules.Select(r => $"{r.PageId}:{r.Exe}{(r.Back ? "+" : "")}"));
        void Type(string text)
        {
            rules.RuleExeBox.Text = text;
            rules.RuleExeBox.RaiseEvent(KeyArgs(Key.Enter));
            Layout(view);
        }

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = new Panel
            {
                Pages = [new PanelPageDef { Id = "work", Name = "作業", Rows = 2, Cols = 3 }, new PanelPageDef { Id = "talk", Name = "会話", Rows = 2, Cols = 3 }],
                PageRules = [new PageRule { Exe = "lost.exe", PageId = "gone", Back = true }],
            },
        }));
        view.ShowSection(MainView.PanelSection);
        view.Refresh();
        ed.OpenPage("work");
        Layout(view);
        Check(RowsOf(rules) is [{ Exe: "lost.exe", Lost: true, Idle: true }] && !Shown(RowPart<ClickCheckBox>(rules, "lost.exe")) && Shown(RowPart<Button>(rules, "lost.exe")), "行き先の無い行には「戻す」を出さない(外せる)");
        Click(RowPart<Button>(rules, "lost.exe"));

        Type("CODE");
        Check(All() == "work:code.exe" && RowPart<ClickCheckBox>(rules, "code.exe") is { IsChecked: false } off && Shown(off), $"パネルで足した時は、今までと同じく戻さない: {All()}");
        var back = RowPart<ClickCheckBox>(rules, "code.exe");
        UiaToggle(back);
        Check(All() == "work:code.exe+" && back.IsChecked == true && ReferenceEquals(RowPart<ClickCheckBox>(rules, "code.exe"), back), $"「戻す」をオンにする: {All()}");
        Type("code.exe");
        Check(All() == "work:code.exe+", $"同じページに足し直しても、「戻す」は消えない: {All()}");
        ed.OpenPage("talk");
        Layout(view);
        Type("code");
        Check(All() == "talk:code.exe+" && ed.ToastText.Text == Strings.Format("Rule_Moved", "code.exe", "作業"), $"ほかのページから移しても、付いて行く: {All()} {ed.ToastText.Text}");
        UiaToggle(RowPart<ClickCheckBox>(rules, "code.exe"));
        Check(All() == "talk:code.exe", "切る");
        ed.Undo();
        ed.Undo();
        Check(All() == "work:code.exe+", $"元に戻すと、前のページへ返る: {All()}");

        // フォルダのページは、アプリが前に来ても出ない
        ed.OpenPage("work");
        ed.SetFolder("work", on: true);
        Layout(view);
        Check(RowsOf(rules) is [{ Exe: "code.exe", Idle: true, Lost: false }] && !Shown(RowPart<ClickCheckBox>(rules, "code.exe")) && Shown(RowPart<Button>(rules, "code.exe")) && !Shown(rules.RuleAddPart), "フォルダのページでは「戻す」を出さない(外せる)");
        ed.Undo();

        Await(host.ApplySettingsAsync(host.Settings with { Panel = keep }));
        view.Refresh();
    }

    /// <summary>写真(--shots &lt;フォルダ&gt; apps で、これだけ)。ダッシュボードは、無い時・足して移した後・長い名前と 10 枚の札・開いた一覧。パネルは、入り切り・フォルダ・行き先の無い行。</summary>
    private static void PageAppsShots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var (view, stage, ja, keep) = (main.View, Stage(main), lang == "ja", host.Settings);
        var (dv, ed) = (view.DashboardPage, view.PanelPage);
        const string Long = "SomeVeryLongGameName-Win64-Shipping.exe";
        void Both(string name)
        {
            Shot(stage, W, null, Path.Combine(outDir, $"{name}-{lang}.png"));
            Shot(stage, NarrowW, null, Path.Combine(outDir, $"{name}-narrow-{lang}.png"));
        }

        void Dash(params DashPageDef[] pages)
        {
            Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard { Pages = pages } }));
            view.ShowSection(MainView.DashboardSection);
            view.Refresh();
            dv.OpenPage(pages[0].Id);
        }

        DashPageDef Page(string id, string name, params (string Exe, bool Back)[] apps) =>
            new() { Id = id, Name = name, Tiles = ManyTiles(7), Apps = apps.Length == 0 ? null : [.. apps.Select(a => new DashApp { Exe = a.Exe, Back = a.Back })] };

        Dash(Page("a", ja ? "机" : "Desk"));
        Both("apps-dash-none");
        Dash(Page("a", ja ? "ゲーム中" : "Gaming", ("game.exe", true)), Page("b", ja ? "配信" : "Streaming", ("obs64.exe", false), ("discord.exe", true)), Page("c", ja ? "机" : "Desk"));
        dv.AddApp("obs64.exe");
        Both("apps-dash-moved");
        Dash([.. Enumerable.Range(1, DashLimits.MaxPages).Select(i => Page($"t{i}", i % 3 == 1 ? (ja ? "とても長い名前を付けたページの札" : "A page with a really long name on it") : $"{(ja ? "ページ" : "Page")} {i}",
            i % 2 == 0 ? [] : i == 1 ? [(Long, true), ("x.exe", false)] : [($"app{i}.exe", true)]))]);
        dv.Rules.ShowRuleApps();
        Both("apps-dash-long");

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = new Panel
            {
                Pages = [new PanelPageDef { Id = "work", Name = ja ? "作業" : "Work" }, new PanelPageDef { Id = "box", Name = ja ? "道具箱" : "Toolbox", Folder = true }],
                PageRules =
                [
                    new PageRule { Exe = "code.exe", PageId = "work" }, new PageRule { Exe = Long, PageId = "work", Back = true }, new PageRule { Exe = "old.exe", PageId = "box" },
                    new PageRule { Exe = "lost.exe", PageId = "gone", Back = true },
                ],
            },
        }));
        view.ShowSection(MainView.PanelSection);
        view.Refresh();
        ed.OpenPage("work");
        Both("apps-panel");
        ed.OpenPage("box");
        Both("apps-panel-folder");

        Await(host.ApplySettingsAsync(keep));
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
