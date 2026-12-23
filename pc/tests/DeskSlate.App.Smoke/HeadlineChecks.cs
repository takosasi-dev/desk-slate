// 目玉の 4 機能の PC の画面の確かめと写真: P3 の「アプリが動いている」「再生中の曲」の値・「アプリから作る」・記号 exe(盤の絵)・「動いていれば前へ出す」・
// 状態で決まるトグルの「試す」、P8 の Enter とクリップボードのスイッチ、状態の画面の「再生中の曲を端末に出す」、ダッシュボードのタイル media の名前。
// 偽の口だけを使う(窓の一覧・アイコン・曲・前へ出す口は NewHost の偽)。名前は hl- で始める。
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private const string GamePath = @"C:\SampleApps\Game\game.exe";
    private const string DiscordPath = @"C:\SampleApps\Discord\discord.exe";

    /// <summary>4 機能の画面。終わったら設定を戻す。「試す」は開く(偽の起動器と偽の前へ出す口)とメディア(偽のキー)だけ。</summary>
    private static void CheckHeadline(AppHost host, MainView view, Fakes fakes)
    {
        var keep = host.Settings;
        var ed = view.PanelPage;
        var sv = view.SafetyPage;
        Check(!new Settings().AllowRemoteEnter && !new Settings().AllowClipboardRead && new Settings().NowPlayingEnabled, "既定: Enter とクリップボードはオフ、再生中の曲はオン");

        Await(host.ApplySettingsAsync(host.Settings with { Panic = false, BlockedApps = [], Panel = new Panel { Pages = [new PanelPageDef { Id = "hl", Name = "HL" }] } }));
        view.ShowSection(MainView.PanelSection);
        ed.Refresh(force: true);
        ed.CreateAt(0, 0);
        var id = ed.SelectedId;

        // ----- 1. ボタンに出す値: アプリが動いている・再生中の曲 -----
        var liveNames = ed.LiveBox.Items.OfType<ComboBoxItem>().ToDictionary(i => (string)i.Tag, System.Windows.Automation.AutomationProperties.GetName);
        Check(liveNames["media"] == Strings.Get("Live_media") && liveNames["running"] == Strings.Get("Live_running") && liveNames["media"] != Strings.Get("Kind_media"),
            $"値の選びに「再生中の曲」と「アプリが動いている」(動作の「メディア」と別の名前): {liveNames["media"]} / {liveNames["running"]}");
        Pick(ed.LiveBox, "running");
        Check(Saved(host, id)!.Live is null && ed.LiveRunningPanel.Visibility == Visibility.Visible && ed.LiveError.Text == Strings.Get("Live_RunningEmpty")
            && ed.LiveStateNote.Visibility == Visibility.Visible && ed.LiveNote.Visibility != Visibility.Visible && ed.LiveRunningNote.Visibility == Visibility.Visible,
            $"「アプリが動いている」は exe 名が入るまで保存せず、点く事の文を出す: {ed.LiveError.Text}");
        Commit(ed.LiveRunningBox, "Game");
        Check(Saved(host, id)!.Live == "running:game.exe" && ed.LiveError.Visibility != Visibility.Visible, "exe 名の欄は小文字と .exe で保存する");
        Commit(ed.LiveRunningBox, @"C:\x\game.exe");
        Check(Saved(host, id)!.Live == "running:game.exe" && ed.LiveError.Visibility == Visibility.Visible, "場所を含む exe 名は保存しない(live_source)");
        ed.SelectButton(id);
        ed.ShowLiveApps();
        Check(ed.LiveAppsPanel.Visibility == Visibility.Visible && ed.LiveAppsList.Items.Count == 3 && ed.LiveAppsNone.Visibility != Visibility.Visible, "窓を持つアプリ(偽の一覧)から選ぶ口");
        ed.PickLiveApp("discord.exe");
        Check(Saved(host, id)!.Live == "running:discord.exe" && ed.LiveAppsPanel.Visibility != Visibility.Visible && ed.LiveRunningBox.Text == "discord.exe", "選ぶと running:<exe> で保存し、一覧を閉じる");
        Check(host.LiveStateOf("running:game.exe") == true && host.LiveStateOf("running:nothing.exe") == false && host.LiveStateOf("clock") is null,
            "状態は動いている exe の偽の一覧で決まる(状態の無い値は null)");
        Pick(ed.LiveBox, "media");
        Check(Saved(host, id)!.Live == "media" && ed.LiveStateNote.Visibility == Visibility.Visible && ed.LiveNote.Visibility == Visibility.Visible
            && ed.LiveRunningPanel.Visibility != Visibility.Visible, "再生中の曲: 値(曲の題)と点く事の文");
        Pick(ed.LiveBox, "clock");
        Check(ed.LiveStateNote.Visibility != Visibility.Visible, "時計は状態を持たない(点く事の文を出さない)");
        Pick(ed.LiveBox, "");

        // ----- 2. 記号「アプリのアイコン」は開く・app のボタンだけ -----
        var exeItem = ed.IconPick.Choices.Single(c => c.Key == PanelLimits.ExeIcon);
        Check(!exeItem.CanUse && exeItem.Name == Strings.Get("Icon_exe"), "メディアのボタンでは「アプリのアイコン」を選べない");
        ed.Apply(d => d with { Icon = PanelLimits.ExeIcon });
        Check(Saved(host, id)!.Icon != PanelLimits.ExeIcon && ed.IconError.Text == Strings.Get("Err_exe_icon") && ed.LabelError.Visibility != Visibility.Visible,
            $"開く・app でないボタンの exe は保存せず、記号の下に文: {ed.IconError.Text}");
        ed.SelectButton(id);

        // ----- 3. アプリから作る -----
        ed.SetKind("open");
        Pick(ed.OpenKindBox, "app");
        Check(ed.OpenAppPanel.Visibility == Visibility.Visible && ed.FocusCheck.Visibility == Visibility.Visible, "開く・app で「アプリから作る」と「動いていれば前へ出す」");
        ed.ShowOpenApps();
        Check(ed.OpenAppsPanel.Visibility == Visibility.Visible && ed.OpenAppsList.Items.Cast<WindowAppRow>().Count(r => r.CanUse) == 3, "アプリから作るの一覧(偽の 3 つ、どれも場所あり)");
        var rows = WindowAppRow.Of([new("a.exe", "A", null), new("a.exe", "A2", @"C:\x\a.exe"), new("b.exe", "B", @"C:\x\b.exe")], needPath: true);
        Check(rows.Count == 2 && !rows[0].CanUse && rows[0].Detail.StartsWith(Strings.Get("Open_NoPath"), StringComparison.Ordinal) && rows[1].CanUse,
            "場所の無いアプリは選べない行(同じ exe は手前の 1 つだけ)");
        var iconCalls = fakes.Icons.Calls;
        ed.MakeFromApp("game.exe", GamePath);
        Check(Saved(host, id) is { Label: "game", Icon: PanelLimits.ExeIcon, Action: OpenAction { Kind: "app", Target: GamePath, FocusIfRunning: true, Args.Count: 0 } }
            && ed.OpenAppsPanel.Visibility != Visibility.Visible && ed.FocusCheck.IsChecked == true && exeItem.CanUse,
            "選ぶと 開く・app・場所・ラベル(新しいボタンの名前は空と同じ扱い)・記号 exe・前へ出す を入れて保存");
        var cell = ed.CellGrid.Items.Cast<PanelCell>().Single(c => c.Id == id);
        Check(cell.Look is { Art: not null, Symbol: null } && fakes.Icons.Calls > iconCalls, "盤のボタンにアプリのアイコンの絵(偽の口の PNG)");
        ed.Apply(d => d with { Label = "ゲーム" });
        ed.MakeFromApp("discord.exe", DiscordPath);
        Check(Saved(host, id) is { Label: "ゲーム", Action: OpenAction { Target: DiscordPath } }, "ラベルがあれば変えない");
        Check(PanelEditor.LabelOfExe("averyveryverylongapplicationname.exe") == "averyveryverylongapp" && PanelEditor.LabelOfExe("obs64.exe") == "obs64", "ラベルは拡張子を取って 20 文字まで");
        Layout(view);
        UiaToggle(ed.FocusCheck);
        Check(WaitFor(() => Saved(host, id)!.Action is OpenAction { FocusIfRunning: false }), "UIA の切り替えで「動いていれば前へ出す」を外す");
        UiaToggle(ed.FocusCheck);
        Check(WaitFor(() => Saved(host, id)!.Action is OpenAction { FocusIfRunning: true }), "もう一度で入れる");

        // 試す: 前へ出せたら起動しない、出せなければ起動する(どちらも偽の口)
        var (opens, focuses) = (fakes.Opener.Opens, fakes.Focus.Calls);
        fakes.Focus.Result = true;
        Await(ed.TrySelectedAsync());
        Check(fakes.Focus.Calls == focuses + 1 && fakes.Opener.Opens == opens && ed.TryResultText.Text == Strings.Get("Result_ok"), "動いていれば前へ出して、起動しない");
        fakes.Focus.Result = false;
        Await(ed.TrySelectedAsync());
        Check(fakes.Focus.Calls == focuses + 2 && fakes.Opener.Opens == opens + 1, "前へ出せなければ起動する");

        // 自動で付いた記号 exe は、種類を変えると新しい動作の記号に替わる(2026-12-23)。手で exe を選べない事と、exe のままでは保存しない事は、上の 2. で見た
        ed.SetKind("media");
        Check(Saved(host, id) is { Icon: "play", Action: MediaAction } && ed.IconError.Visibility != Visibility.Visible && !exeItem.CanUse, $"記号が exe のボタンの種類を変えると、新しい動作の記号で保存する: {Saved(host, id)!.Icon}");
        ed.Undo();
        Check(Saved(host, id) is { Icon: PanelLimits.ExeIcon, Action: OpenAction { Target: DiscordPath } }, "元に戻すと、アプリとそのアイコンに戻る");
        ed.SelectButton(id);

        // トグルとマルチの中の「開く」から作っても、記号は変えない(exe はボタンの動作が開く・app の時だけ)
        ed.SelectButton(null);
        ed.CreateAt(0, 2);
        var nestedId = ed.SelectedId;
        ed.SetKind("toggle");
        ed.SetSubKind("open");
        ed.Apply(d => d with { Action = ((ToggleAction)d.Action) with { A = new OpenAction { Kind = "app", Target = DiscordPath } } });
        var nestedIcon = Saved(host, nestedId)!.Icon;
        ed.MakeFromApp("game.exe", GamePath);
        Check(Saved(host, nestedId) is { Action: ToggleAction { A: OpenAction { Target: GamePath, FocusIfRunning: true } } } nested && nested.Icon == nestedIcon && nestedIcon != PanelLimits.ExeIcon,
            "トグルの側の「開く」から作ると、記号は変えない");

        // ----- 4. 状態で決まるトグルの「試す」 -----
        ed.SelectButton(null);
        ed.CreateAt(0, 1);
        var tid = ed.SelectedId!;
        ed.Apply(d => d with { Live = "running:game.exe", Action = new ToggleAction { A = new MediaAction { Command = "playPause" }, B = new MediaAction { Command = "next" } } });
        Check(Saved(host, tid)!.Action is ToggleAction { On: false } && ed.ToggleNextText.Text == Strings.Format("Toggle_Next", "B"), $"動いている間は次に B(On は偽のまま): {ed.ToggleNextText.Text}");
        var sends = fakes.Keys.Sends;
        Await(ed.TrySelectedAsync());
        Check(fakes.Keys.Sends == sends + 1 && Saved(host, tid)!.Action is ToggleAction { On: false }, "状態が真なら B を実行し、wasOn = 真を渡す(On は偽のまま)");
        ed.Apply(d => d with { Live = "running:nothing.exe" });
        Await(ed.TrySelectedAsync());
        Check(Saved(host, tid)!.Action is ToggleAction { On: true }, "状態が偽なら A を実行し、On が真になる");

        // ----- 5. 『安全』: Enter とクリップボード(オンは確かめ・オフはすぐ) -----
        view.ShowSection(MainView.SafetySection);
        sv.Refresh();
        Check(sv.RemoteEnterCheck.IsChecked == false && sv.ClipboardReadCheck.IsChecked == false, "Enter とクリップボードのスイッチは既定でオフ");
        sv.SetAllow("enter", on: true);
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayBody.Text == Strings.Get("Allow_EnterBody") && !host.Settings.AllowRemoteEnter && sv.RemoteEnterCheck.IsChecked == false,
            "Enter をオンにする時は確かめ(まだオフ)");
        view.ConfirmOverlay();
        Check(host.Settings.AllowRemoteEnter && sv.RemoteEnterCheck.IsChecked == true, "「オンにする」で Enter がオン");
        sv.SetAllow("enter", on: false);
        Check(!host.Settings.AllowRemoteEnter && view.Overlay.Visibility != Visibility.Visible, "Enter のオフはすぐ");
        Layout(view);
        UiaToggle(sv.ClipboardReadCheck);
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayBody.Text == Strings.Get("Allow_ClipboardBody") && !host.Settings.AllowClipboardRead,
            "UIA の切り替えでクリップボードをオンにする時も確かめ");
        view.ConfirmOverlay();
        Check(WaitFor(() => host.Settings.AllowClipboardRead) && sv.ClipboardReadCheck.IsChecked == true, "確かめの後にクリップボードがオン");
        view.Refresh();
        UiaToggle(sv.ClipboardReadCheck);
        Check(WaitFor(() => !host.Settings.AllowClipboardRead), "UIA の切り替えでクリップボードをすぐオフ");

        // ----- 6. 状態の画面: 再生中の曲を端末に出す -----
        view.ShowSection(MainView.StatusSection);
        view.Refresh();
        Check(view.NowPlayingCheck.IsChecked == true, "「再生中の曲を端末に出す」は既定でオン");
        Layout(view);
        UiaToggle(view.NowPlayingCheck);
        Check(WaitFor(() => !host.Settings.NowPlayingEnabled), "UIA の切り替えで再生中の曲をオフ");
        view.Refresh();
        UiaToggle(view.NowPlayingCheck);
        Check(WaitFor(() => host.Settings.NowPlayingEnabled), "もう一度でオン");

        // ----- 7. 読み上げ用の名前 -----
        string NameOf(UIElement e) => UIElementAutomationPeer.CreatePeerForElement(e).GetName();
        view.ShowSection(MainView.SafetySection);
        Layout(view);
        Check(NameOf(sv.RemoteEnterCheck) == Strings.Get("Safety_AllowRemoteEnter") && NameOf(sv.ClipboardReadCheck) == Strings.Get("Safety_AllowClipboardRead"),
            $"『安全』の新しいスイッチに名前: {NameOf(sv.RemoteEnterCheck)} / {NameOf(sv.ClipboardReadCheck)}");
        view.ShowSection(MainView.StatusSection);
        Layout(view);
        Check(NameOf(view.NowPlayingCheck) == Strings.Get("Features_NowPlaying"), $"再生中の曲のスイッチに名前: {NameOf(view.NowPlayingCheck)}");
        view.ShowSection(MainView.PanelSection);
        ed.SelectButton(id);
        Pick(ed.LiveBox, "running");
        ed.ShowLiveApps();
        Layout(view);
        Check(NameOf(ed.FocusCheck) == Strings.Get("Open_FocusIfRunning") || ed.FocusCheck.Visibility != Visibility.Visible, "前へ出すスイッチに名前");
        Check(NameOf(ed.LiveRunningBox) == Strings.Get("Live_RunningExe"), $"exe 名の欄に名前: {NameOf(ed.LiveRunningBox)}");
        var appButtons = FindAll<Button>(ed.LiveAppsList).ToList();
        Check(appButtons.Count == 3 && appButtons.All(b => NameOf(b).EndsWith(".exe", StringComparison.Ordinal)), $"アプリの一覧の行に exe 名の名前: {string.Join("/", appButtons.Select(NameOf))}");

        // ----- 8. ダッシュボードのタイル media は動作の「メディア」と別の名前 -----
        Check(DashboardView.KindName("media") == Strings.Get("Tile_media") && DashboardView.KindName("cpu") == Strings.Get("Kind_cpu"), "タイル media の名前は「再生中の曲」");

        Await(host.ApplySettingsAsync(keep with { Panic = false }));
        ed.SelectButton(null);
        ed.Refresh(force: true);
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var found in FindAll<T>(child))
            {
                yield return found;
            }
        }
    }

    /// <summary>写真用の見本: アプリのアイコンのボタン・動いている間に点くトグル・再生中の曲を出すボタン。</summary>
    private static Panel HeadlineSamplePanel() => new()
    {
        Pages =
        [
            new PanelPageDef
            {
                Id = "page-hl", Name = "ゲーム", Rows = 3, Cols = 5,
                Buttons =
                [
                    B(0, 0, "game", "blue", PanelLimits.ExeIcon, new OpenAction { Kind = "app", Target = GamePath, FocusIfRunning = true }),
                    B(0, 1, "Discord", "purple", PanelLimits.ExeIcon, new OpenAction { Kind = "app", Target = DiscordPath, FocusIfRunning = true }) with { Live = "running:discord.exe" },
                    B(0, 2, "録画", "red", "camera", new ToggleAction
                    {
                        A = new KeysAction { Steps = [new KeyStep { Mods = ["alt"], Key = "F9" }] }, B = new KeysAction { Steps = [new KeyStep { Mods = ["alt"], Key = "F9" }] },
                        LabelB = "録画中", ColorB = "red", IconB = "camera",
                    }) with { Live = "running:game.exe" },
                    B(1, 0, "再生/停止", "green", "play", new MediaAction { Command = "playPause" }) with { Live = "media" },
                    B(1, 1, Strings.Get("Btn_NewLabel"), "gray", null, new OpenAction { Kind = "app", Target = "" }),
                ],
            },
        ],
    };

    /// <summary>4 機能の欄と一覧(広い窓と狭い窓)、P8 の新しいスイッチと確かめ、状態の画面のスイッチ、ダッシュボードのタイル media。</summary>
    private static void HeadlineShots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var ed = view.PanelPage;
        string P(string name) => Path.Combine(outDir, $"hl-{name}-{lang}.png");

        static void Snap(FrameworkElement element, string path)
        {
            Pump();
            Part(element, path);
        }

        var keep = host.Settings;
        Await(host.ApplySettingsAsync(host.Settings with { Panel = HeadlineSamplePanel(), AllowKeyActions = true, BlockedApps = [], Panic = false }));
        view.Refresh();
        view.ShowSection(MainView.PanelSection);
        ed.Refresh(force: true);
        var buttons = host.Settings.Panel.Pages[0].Buttons;
        string Id(string label) => buttons.Single(b => b.Label == label).Id;

        // アプリのアイコンのボタン(盤の絵・開く・app の欄・前へ出す)
        // 選びの箱は作った直後の 1 枚目で空に写ることがあるので、部分の写真で 1 度並べてから全体を写す
        ed.SelectButton(Id("Discord"));
        Snap(ed.EditorBody, P("part-app-icon"));
        Shot(stage, W, null, P("p3-app-icon-full"));

        // アプリから作る: 一覧(長い題の行も)を広い窓と狭い窓で
        ed.SelectButton(Id(Strings.Get("Btn_NewLabel")));
        ed.ShowOpenApps();
        Snap(ed.EditorBody, P("part-from-app"));
        Shot(stage, W, null, P("p3-from-app-full"));
        Shot(stage, NarrowW, null, P("p3-from-app-narrow-full"));
        ed.MakeFromApp("code.exe", @"C:\SampleApps\Code\code.exe");
        Snap(ed.EditorBody, P("part-from-app-done"));

        // アプリが動いている(トグル): 値の欄と一覧
        ed.SelectButton(Id("録画"));
        ed.ShowLiveApps();
        Snap(ed.EditorBody, P("part-live-running"));
        Shot(stage, W, null, P("p3-live-running-full"));
        Shot(stage, NarrowW, null, P("p3-live-running-narrow-full"));

        // 再生中の曲の値、記号 exe の誤り
        ed.SelectButton(Id("再生/停止"));
        Snap(ed.EditorBody, P("part-live-media"));
        ed.Apply(d => d with { Icon = PanelLimits.ExeIcon });
        Snap(ed.EditorBody, P("part-exe-icon-error"));

        // P8: 新しいスイッチと、オンにする時の確かめ
        view.ShowSection(MainView.SafetySection);
        view.SafetyPage.Refresh();
        Shot(stage, W, 800, P("p8-safety"));
        Shot(stage, NarrowW, null, P("p8-safety-narrow-full"));
        view.SafetyPage.SetAllow("enter", on: true);
        Shot(stage, W, 800, P("p8-enter-confirm"));
        view.CloseOverlay();
        view.SafetyPage.SetAllow("clipboard", on: true);
        Shot(stage, NarrowW, 800, P("p8-clipboard-confirm-narrow"));
        view.CloseOverlay();

        // 状態の画面: 機能のタイルの下のスイッチ
        view.ShowSection(MainView.StatusSection);
        view.Refresh();
        Shot(stage, W, null, P("main-nowplaying-full"));
        Shot(stage, NarrowW, null, P("main-nowplaying-narrow-full"));

        // ダッシュボード: タイルの種類 media(下絵と、選んだ時の欄)
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "dash-hl", Name = "PC", Tiles = [new DashTileDef { Id = "t-media", Kind = "media", Title = DashboardView.KindName("media") }] }] },
        }));
        view.ShowSection(MainView.DashboardSection);
        view.Refresh();
        view.DashboardPage.Refresh(force: true);
        view.DashboardPage.SelectTile("t-media");
        Shot(stage, W, 800, P("dash-media-kind"));

        Await(host.ApplySettingsAsync(keep with { Panic = false }));
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
