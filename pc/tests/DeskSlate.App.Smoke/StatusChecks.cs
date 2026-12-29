// 状態の画面・最近の操作・設定の控え・窓の収まりの確かめと、その写真(--shots <フォルダ> status)。
// 写真は、窓の 4 つの大きさ(720×460・900×600・1040×800・1600×1000)で全部の画面を写す。データは見本だけ(本物の端末・音・設定に触らない)。
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>窓の大きさと、その中身の大きさ(枠と題の帯を引いた分)。</summary>
    private static readonly (string Name, double W, double H)[] WindowSizes =
        [("0720x0460", 704, 421), ("0900x0600", 884, 561), ("1040x0800", 1024, 761), ("1600x1000", 1584, 961)];

    private static readonly string[] SectionNames = ["status", "panel", "mixer", "dash", "monitor", "scanpad", "safety", "settings"];

    private static string[] Constants(Type type) => [.. type.GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!)];

    /// <summary>ボタンの種類(動作の種類の名前。知らない動作は unknown)。</summary>
    private static string[] ButtonKinds => [.. typeof(ButtonAction).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
        .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().Select(a => RecentKinds.Button + a.TypeDiscriminator), RecentKinds.Button + "unknown"];

    /// <summary>最近の操作に入る種類の全部。</summary>
    private static string[] AllKinds => [.. Constants(typeof(RecentKinds)).Where(k => k != RecentKinds.Button), .. ButtonKinds];

    /// <summary>通らなかった物の、種類と理由の組(Core が返す物。同じ文になる種類は 1 つで代える)。</summary>
    private static readonly (string Kind, string Reason)[] AllFailures =
    [
        .. new[] { Reasons.Disabled, Reasons.Panic, Reasons.NotFound, Reasons.NotApproved, Reasons.Busy, Reasons.Timeout, Reasons.ExitCode, Reasons.LaunchFailed }.Select(r => (RecentKinds.Button + "script", r)),
        (RecentKinds.Button + "keys", Reasons.BlockedApp), (RecentKinds.Button + "keys", Reasons.UnknownKey), (RecentKinds.Button + "text", Reasons.NotTypable), (RecentKinds.Button + "audio", Reasons.WriteFailed),
        (RecentKinds.Button + "unknown", Reasons.UnknownButton),
        .. new[] { Reasons.Disabled, Reasons.Panic, Reasons.BlockedApp, Reasons.NotTypable, Reasons.TooLong, Reasons.Busy }.Select(r => (RecentKinds.Text, r)),
        (RecentKinds.Scan, Reasons.NotTypable), (RecentKinds.Scan, Reasons.TooLong), (RecentKinds.Scan, Reasons.WriteFailed), (RecentKinds.ClipboardSet, Reasons.WriteFailed),
        .. new[] { Reasons.Disabled, Reasons.NotJpeg, Reasons.TooLarge, Reasons.HashMismatch, Reasons.WriteFailed }.Select(r => (RecentKinds.Photo, r)),
        .. new[] { Reasons.Disabled, Reasons.Panic, Reasons.NotFound, Reasons.WriteFailed }.Select(r => (RecentKinds.Preset, r)),
        (RecentKinds.PresetUndo, Reasons.NotFound), (RecentKinds.Output, Reasons.WriteFailed), (RecentKinds.MicMute, Reasons.WriteFailed), (RecentKinds.Volume, Reasons.NotFound),
        (RecentKinds.PresetSave, Reasons.Full), (RecentKinds.PresetSave, Reasons.Empty), (RecentKinds.PresetSave, Reasons.NotFound), (RecentKinds.PresetSave, Reasons.WriteFailed),
        (RecentKinds.ClipboardGet, Reasons.NotFound), (RecentKinds.ClipboardGet, Reasons.Disabled), (RecentKinds.Media, Reasons.Disabled), (RecentKinds.Media, Reasons.UnknownKey),
        .. new[] { RecentOps.CutUser, RecentOps.CutUnpaired, RecentOps.CutSettings, RecentOps.CutLost }.Select(r => (RecentKinds.Disconnected, r)),
    ];

    // ===== 確かめ =====

    private static void CheckStatus(DataPaths paths)
    {
        CheckWindowSize(paths);
        CheckStatusTexts();
        CheckFit(paths, "en");
        CheckFit(paths, "ja");
        CheckRecentList(paths);
        CheckTablet(paths);
        CheckPairingRefused(paths);
        CheckSettingsPage(paths);
        CheckBackupPage(paths);
        CheckMonitorDelete(paths);
    }

    /// <summary>開く時に作業領域へ収める決め(Fit)と、前の大きさの覚え(window.json)。</summary>
    private static void CheckWindowSize(DataPaths paths)
    {
        Rect hd = new(0, 0, 1920, 1040); // Full HD から、下のタスクバーを引いた物
        foreach (var (area, want, at, expected) in new (Rect, Size, Point?, Rect)[]
        {
            (hd, MainWindow.First, null, new(440, 120, 1040, 800)),
            (new(0, 0, 1280, 672), MainWindow.First, null, new(120, 13, 1040, 645)), // 150 %: 高さだけ入らない
            (new(0, 0, 960, 516), MainWindow.First, null, new(19, 10, 921, 495)), // 200 %
            (new(0, 0, 768, 408), MainWindow.First, null, new(15, 0, 737, 408)), // 最小より低い画面: 作業領域は超えない
            (new(0, 0, 700, 400), MainWindow.First, null, new(0, 0, 700, 400)),
            (new(-1920, 40, 1920, 1040), MainWindow.First, null, new(-1480, 160, 1040, 800)), // 左に置いた画面
            (hd, new(1600, 1000), null, new(160, 20, 1600, 1000)), // 前の大きさ
            (hd, new(100, 50), null, new(600, 290, 720, 460)),
            (hd, MainWindow.First, new Point(1500, 900), new(880, 240, 1040, 800)), // 前の場所: 画面の中へずらす
            (hd, MainWindow.First, new Point(-50, -20), new(0, 0, 1040, 800)),
        })
        {
            var r = MainWindow.Fit(area, want, at);
            Check(r == expected, $"窓: 作業領域 {area} に {want} を開く(前の場所 {at}): {r}");
        }

        double[] widths = [640, 719, 720, 749, 750, 960, 1280, 1366, 1920, 2560], heights = [360, 459, 460, 479, 480, 516, 672, 728, 1040, 1400];
        Size[] wants = [MainWindow.First, MainWindow.Least, new(5000, 5000), new(100, 50), new(double.PositiveInfinity, 1)];
        var bad = (from w in widths from h in heights from want in wants let area = new Rect(-w, 40, w, h) let r = MainWindow.Fit(area, want)
                   where !area.Contains(r) || r.Width < Math.Min(MainWindow.Least.Width, w) || r.Height < Math.Min(MainWindow.Least.Height, h) select $"{area} {want} {r}").ToList();
        Check(bad.Count == 0, $"窓: どの画面でも、はみ出さず、最小より小さくならない: {string.Join(" / ", bad.Take(3))}");

        // 最大化のまま最小化しても、解いた時の形を覚えている(窓は出さない。OS から来る知らせの代わりに、形を変えてから口を呼ぶ)
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false }, new Fakes(), new FakeAdb(), host =>
        {
            var main = new MainWindow(host);
            var changed = typeof(MainWindow).GetMethod("OnStateChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            string Rest(params WindowState[] states)
            {
                foreach (var state in states)
                {
                    main.WindowState = state;
                    changed.Invoke(main, [EventArgs.Empty]);
                }

                return main.Maximized ? "最大化" : "ふつう";
            }

            Check((Rest(WindowState.Maximized), Rest(WindowState.Minimized), Rest(WindowState.Normal), Rest(WindowState.Minimized)) == ("最大化", "最大化", "ふつう", "ふつう"), "窓: 最小化の間も、解いた時に最大化へ戻るかを覚えている");
            main.View.Detach();
            main.AllowClose = true;
            main.Close();
        });

        var file = Path.Combine(paths.DataDir, "window-check.json");
        var logs = new List<string>();
        Check(MainWindow.Load(file) is null, "窓: 覚えが無ければ、初めての大きさ");
        MainWindow.Save(file, new WindowSize(900.5, 620, true), logs.Add);
        Check(MainWindow.Load(file) == new WindowSize(900.5, 620, true) && logs.Count == 0, "窓: 大きさと最大化を覚えて、次に読める");
        using (Hold(file))
        {
            MainWindow.Save(file, new WindowSize(1000, 700, false), logs.Add);
            Check(MainWindow.Load(file) is null && logs.Count == 1 && !logs[0].Contains("window", StringComparison.Ordinal), $"窓: 書けない・読めない時も落ちず、ログに 1 行(場所は書かない): {string.Join(" / ", logs)}");
        }

        string[] broken = ["", "null", "{ ", "[1]", "{}", """{ "Width": "x", "Height": 700 }""", """{ "Width": -5, "Height": 700 }""", """{ "Width": 900, "Height": 0 }"""];
        var kept = broken.Where(text =>
        {
            File.WriteAllText(file, text);
            return MainWindow.Load(file) is not null;
        }).ToList();
        Check(kept.Count == 0, $"窓: 壊れた覚えは捨てて、初めての大きさで開く: {string.Join(" / ", kept)}");
        File.Delete(file);
    }

    /// <summary>次の 1 歩・つないでからの時間・最近の操作の種類と理由の文(日英)。</summary>
    private static void CheckStatusTexts()
    {
        static string Next(bool usb, bool lan, bool adbMissing, bool unauthorized, bool paired) =>
            MainView.NextStep(new Settings { UsbEnabled = usb, LanEnabled = lan }, adbMissing, unauthorized, paired)["Status_Next_".Length..];
        Check(Next(false, false, true, true, false) == "Usb" && Next(true, false, true, true, false) == "Adb" && Next(true, false, false, true, false) == "Allow"
            && Next(true, false, false, false, false) == "Pair" && Next(true, false, false, false, true) == "Open", "次の 1 歩: USB がオフ → adb が無い → 端末が未承認 → ペアリングが無い の順に、1 つだけ");
        Check(Next(false, true, true, false, true) == "Open" && Next(true, true, true, false, true) == "Open" && Next(false, true, true, false, false) == "Usb",
            "次の 1 歩: 無線でつながる端末があれば、USB の 2 つは言わない(初めての 1 台は USB でペアリングする)");

        string[] cuts = [.. Constants(typeof(RecentOps)).Where(r => r != RecentOps.Ok)];
        foreach (var lang in new[] { "en", "ja" })
        {
            Strings.UseLanguage(lang);
            var other = Strings.Get("Result_Other");
            bool Broken(string text) => text.Length == 0 || text[0] == '[' || text == other || text.Contains('{', StringComparison.Ordinal);
            var steps = new[] { "Usb", "Adb", "Allow", "Pair", "Open" }.Where(n => Broken(Strings.Get("Status_Next_" + n))).ToList();
            var kinds = AllKinds.Where(k => Broken(RecentText.Kind(k)) || RecentText.Glyph(k).Length == 0).ToList();
            Check(steps.Count == 0 && kinds.Count == 0 && AllKinds.Length > 30, $"[{lang}] 最近の操作: どの種類にも名前と記号がある({AllKinds.Length} 種): {string.Join(", ", steps.Concat(kinds))}");
            var whys = (from kind in AllKinds from reason in Constants(typeof(Reasons)).Concat(cuts)
                        let op = new RecentOp(1, DateTimeOffset.UnixEpoch, kind, null, reason, reason == Reasons.ExitCode ? 3 : null, 1)
                        where Broken(RecentText.Why(op)) || (RecentText.Hint(op) is { Length: > 0 } hint && Broken(hint)) || (RecentText.Lamp(op) is "ok") select $"{kind}/{reason}").ToList();
            Check(whys.Count == 0, $"[{lang}] 最近の操作: どの理由にも、種類に合う文がある(「失敗しました」だけで終わらない): {string.Join(", ", whys.Take(8))}");
            var exit = new RecentOp(1, DateTimeOffset.UnixEpoch, RecentKinds.Button + "script", "x", Reasons.ExitCode, 3, 1);
            Check(RecentText.Why(exit).Contains('3', StringComparison.Ordinal) && RecentText.Why(exit with { Result = RecentOps.Ok }).Length == 0 && RecentText.Hint(exit with { Result = RecentOps.Ok }).Length == 0,
                $"[{lang}] 最近の操作: 終了コードは文の中に、通った物には理由も案内も付けない: {RecentText.Why(exit)}");
        }

        Check(MainView.Elapsed(TimeSpan.FromSeconds(59)) == "1 分未満" && MainView.Elapsed(TimeSpan.FromMinutes(12.9)) == "12 分" && MainView.Elapsed(TimeSpan.FromMinutes(72)) == "1 時間 12 分"
            && MainView.Elapsed(TimeSpan.FromHours(49)) == "49 時間 0 分", "つないでからの時間: 1 分未満 → 分 → 時間と分(1 日を超えても時間)");
    }

    /// <summary>画面の中で字が切れている所・横にはみ出した物・重なった字(「…」に縮める字は数えない)。Headless の中で使う。</summary>
    private static List<string> CutText(FrameworkElement page)
    {
        static bool Holds(Rect outer, Rect inner, bool wide) => inner.Left >= outer.Left - 1 && inner.Right <= outer.Right + 1 && (wide || (inner.Top >= outer.Top - 1 && inner.Bottom <= outer.Bottom + 1));
        Rect In(FrameworkElement e, Visual outer) => e == outer ? new Rect(e.RenderSize) : e.TransformToAncestor(outer).TransformBounds(new Rect(e.RenderSize));

        var cut = new List<string>();
        var texts = new List<(string Text, Rect Box)>();
        foreach (var e in Descendants(page).OfType<FrameworkElement>().Where(e => e.IsVisible && e.ActualWidth > 0 && e.ActualHeight > 0 && e is TextBlock or TextBoxBase or ComboBox or ButtonBase))
        {
            var name = $"{e.GetType().Name} {e.Name} {(e as TextBlock)?.Text}";
            var box = In(e, page); // 見えている所
            if (!Holds(new Rect(page.RenderSize), box, wide: true))
            {
                cut.Add("横にはみ出す " + name);
            }

            var whole = e is TextBlock { TextTrimming: TextTrimming.None } or ButtonBase;
            for (DependencyObject a = e; a != page; a = VisualTreeHelper.GetParent(a))
            {
                if (a is FrameworkElement f && LayoutInformation.GetLayoutClip(f) is { } clip)
                {
                    if (whole && !Holds(clip.Bounds, In(e, f), wide: f is ScrollContentPresenter))
                    {
                        cut.Add($"切れる({f.GetType().Name} {f.Name}) {name}");
                        whole = false;
                    }

                    box.Intersect(f.TransformToAncestor(page).TransformBounds(clip.Bounds)); // 流れる枠の外は見えない
                }
            }

            if (e is TextBlock { Text.Length: > 0 } t && !box.IsEmpty && !t.FontFamily.Source.Contains("Icon", StringComparison.OrdinalIgnoreCase))
            {
                texts.Add((name, box));
            }
        }

        for (var i = 0; i < texts.Count; i++)
        {
            for (var j = i + 1; j < texts.Count; j++)
            {
                var both = Rect.Intersect(texts[i].Box, texts[j].Box);
                if (!both.IsEmpty && both.Width > 3 && both.Height > 3)
                {
                    cut.Add($"重なる {texts[i].Text} / {texts[j].Text}");
                }
            }
        }

        return cut;
    }

    /// <summary>触れる物の数と、そのうち読み上げの名前が無い物(記号だけの名前も、無いのと同じ)。</summary>
    private static (int All, string Nameless) Spoken(UIElement page)
    {
        AutomationControlType[] touch = [AutomationControlType.Button, AutomationControlType.CheckBox, AutomationControlType.RadioButton, AutomationControlType.ComboBox, AutomationControlType.Edit, AutomationControlType.ListItem];
        var all = Peers(UIElementAutomationPeer.CreatePeerForElement(page), fresh: true)
            .Where(p => touch.Contains(p.GetAutomationControlType()) && p is not UIElementAutomationPeer { Owner: RepeatButton or ToggleButton { TemplatedParent: ComboBox } }).ToList();
        return (all.Count, string.Join(", ", all.Where(p => !p.GetName().Any(char.IsLetterOrDigit)).Select(p => p is UIElementAutomationPeer { Owner: FrameworkElement f } ? f.Name : p.GetClassName())));
    }

    /// <summary>窓の 4 つの大きさで: 上の段の列・左の一覧の形・字とボタンの切れと重なり。続けて、Tab の順と読み上げの名前。</summary>
    private static void CheckFit(DataPaths paths, string lang)
    {
        Strings.UseLanguage(lang);
        var settings = new Settings { Language = lang, UsbEnabled = false, Monitors = [SshMonitor, BotMonitor, SiteMonitor], BlockedApps = ["game.exe"] };
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), new Fakes(), settings, (host, main) =>
        {
            var view = main.View;
            var monitors = view.MonitorPage;
            Check(new Size(main.Width, main.Height) == MainWindow.First && new Size(main.MinWidth, main.MinHeight) == MainWindow.Least, "窓: 定義の大きさが、Fit の決めと同じ");
            var stage = Stage(main);
            using var shown = new Headless(stage);
            void Fill(double w, double h, bool banner = true)
            {
                view.Refresh();
                view.ShowStatus(TrayState.Connected, "dtab d-01J", usb: true);
                view.ShowLink(3_200, TimeSpan.FromMinutes(72));
                view.ShowDevices(FakeRows());
                view.ShowRecent(RecentSamples(lang == "ja"));
                view.ShowBackups(BackupSamples());
                monitors.ShowStatuses(SampleStatuses());
                view.ShowBanner(banner ? Strings.Get("Banner_Panic") : null, BannerKind.Stopped, Strings.Get("Banner_Resume"), () => { });
                Arranged(stage, w, h);
                Pump();
                stage.UpdateLayout();
            }

            monitors.Select("m-ssh");
            foreach (var i in new[] { MainView.StatusSection, MainView.MonitorSection, MainView.ScanPadSection, MainView.SafetySection, MainView.SettingsSection })
            {
                if (i == MainView.SettingsSection)
                {
                    ShowSettings(view);
                }

                view.ShowSection(i);
                foreach (var (name, w, h) in WindowSizes)
                {
                    Fill(w, h);
                    var cut = CutText((FrameworkElement)view.Pages[i]);
                    Check(cut.Count == 0, $"[{lang}] {SectionNames[i]} {name}: 字とボタンが切れない・重ならない・横に出ない: {string.Join(" | ", cut.Take(6))}");
                    if (i != MainView.StatusSection)
                    {
                        continue;
                    }

                    // 上の段(書いた順に 接続の札・非常停止・最近の操作・機能): 広ければ 2 列で下がそろい、狭ければ書いた順に 1 列
                    var b = view.StatusTop.Children.Cast<UIElement>().Select(e => e.TransformToAncestor(view.StatusTop).TransformBounds(new Rect(e.RenderSize))).ToList();
                    var two = w > 1000;
                    Check(view.FeatureList.Columns == (two ? 1 : 2) && (two
                            ? b[0].X == 0 && b[2].X == 0 && b[1].X >= b[0].Right && b[3].X == b[1].X && b[2].Top >= b[0].Bottom && b[3].Top >= b[1].Bottom && Near(b[2].Bottom, b[3].Bottom, 1)
                            : b.All(r => r.X == 0 && Near(r.Width, b[0].Width, 1)) && b[1].Top >= b[0].Bottom && b[2].Top >= b[1].Bottom && b[3].Top >= b[2].Bottom),
                        $"[{lang}] 状態 {name}: {(two ? "左右 2 列で、下がそろう" : "札 → 非常停止 → 最近の操作 → 機能 の 1 列")}: {string.Join(" / ", b)}");
                }

                if (i is MainView.StatusSection or MainView.MonitorSection or MainView.SettingsSection)
                {
                    var (all, nameless) = Spoken(view.Pages[i]);
                    Check(all > 3 && nameless.Length == 0, $"[{lang}] {SectionNames[i]}: 触れる物に全部、読み上げの名前がある({all} 個): {nameless}");
                }
            }

            // 左の一覧: 中身の幅 884(窓の 900)未満で記号だけ。名前とキーは残り、低い窓に帯が出ていても 8 つ全部見える
            var items = view.NavList.Items.Cast<ListBoxItem>().ToList();
            string[] names = [.. new[] { "Status", "Panel", "Mixer", "Dashboard", "Monitor", "ScanPad", "Safety", "Settings" }.Select(n => Strings.Get("Nav_" + n))];
            foreach (var (w, h) in new[] { (704.0, 421.0), (883, 561), (884, 561), (884, 530), (1024, 529) })
            {
                Fill(w, h);
                var narrow = w < 884;
                var scroll = (ScrollViewer)((FrameworkElement)view.NavList).Parent;
                var left = view.Sections.TransformToAncestor(view).Transform(default).X;
                Check(view.NavCompact == narrow && view.NavShort == h < 530 && left == (narrow ? 60 : 200) && scroll.ScrollableHeight == 0 && items.All(x => FindAll<TextBlock>(x).Count(t => t.IsVisible) >= (narrow ? 1 : 3))
                    && items.Select(NameOf).SequenceEqual(names) && items.Select(x => x.ToolTip as string).SequenceEqual(names.Select((n, k) => narrow ? $"{n} (Ctrl+{k + 1})" : null)),
                    $"[{lang}] 左の一覧({w}×{h}): {(narrow ? "記号だけで、名前はツールチップと読み上げに" : "名前も出る")}、8 つ全部見える: 幅 {left}、流れ {scroll.ScrollableHeight}");
            }

            Fill(704, 421);
            Check(view.Shortcut(Key.D6, ModifierKeys.Control) && view.ScanPadPage.IsVisible, $"[{lang}] 左の一覧: 細い形でも Ctrl+数字で切り替わる");

            // Tab の順: 接続の札 → 非常停止 → 最近の操作(消す・一覧)→ 機能 → 端末
            view.ShowSection(MainView.StatusSection);
            Fill(1024, 761, banner: false);
            List<object?> want = [view.DisconnectButton, view.PanicButton, view.RecentClear, view.RecentList.ItemContainerGenerator.ContainerFromIndex(0), .. view.FeatureList.Children, view.NowPlayingCheck,
                .. FindAll<Button>(view.DeviceList), view.AddDeviceButton];
            var stops = TabStops(items[0], 40);
            Check(want.Count >= 11 && stops.Take(want.Count).SequenceEqual(want), $"[{lang}] Tab: 状態の画面を上から順に、全部の物で止まる: {string.Join(" / ", stops.Select(x => $"{x.GetType().Name}:{x.Name}"))}");
            view.ShowRecent([]);
            stage.UpdateLayout();
            Check(!TabStops(items[0], 40).Any(x => x is ListBoxItem i && ItemsControl.ItemsControlFromItemContainer(i) == view.RecentList || x == view.RecentList), $"[{lang}] Tab: 空の一覧には止まらない");

            // 監視の編集の重ね: 低い窓でも題とボタンは見えたまま。Tab は重ねの中を回り、誤りの欄まで流れる
            view.ShowSection(MainView.MonitorSection);
            monitors.OpenDialog("m-ssh");
            Fill(704, 421);
            Rect In(FrameworkElement e, Visual outer) => e.TransformToAncestor(outer).TransformBounds(new Rect(e.RenderSize));
            Check(monitors.DialogFields.ScrollableHeight > 0 && In(monitors.DialogTitle, monitors).Top >= 0 && In(monitors.DialogSave, monitors).Bottom <= monitors.ActualHeight && CutText(monitors.DialogCard) is { Count: 0 },
                $"[{lang}] 監視の重ね: 低い窓では欄だけが流れ、題とボタンは見えたまま: {string.Join(" | ", CutText(monitors.DialogCard))}");
            stops = TabStops(monitors.NameBox, 40);
            Check(stops.Count > 6 && stops[^1] == monitors.NameBox && stops.Contains(monitors.DialogCancel) && stops.Contains(monitors.DialogSave) && stops.All(x => x.IsDescendantOf(monitors.Dialog)),
                $"[{lang}] Tab: 監視の重ねの中を回り、後ろの画面へ出ない: {string.Join(" / ", stops.Select(x => x.Name))}");
            foreach (var type in new[] { monitors.TypeHttp, monitors.TypeFile, monitors.TypeTcp })
            {
                type.IsChecked = true; // 種類ごとの欄を 1 回ずつ出す
                stage.UpdateLayout();
                Check(CutText(monitors.DialogCard) is { Count: 0 } && Spoken(monitors).Nameless.Length == 0, $"[{lang}] 監視の重ね({type.Tag}): 欄が切れず、読み上げの名前がある: {Spoken(monitors).Nameless} {string.Join(" | ", CutText(monitors.DialogCard))}");
            }

            var (fields, unnamed) = Spoken(monitors);
            Check(fields > 8 && unnamed.Length == 0, $"[{lang}] 監視の重ね: 欄とボタンに全部、読み上げの名前がある({fields} 個): {unnamed}");
            monitors.ThresholdBox.Text = "x";
            monitors.SaveDialog();
            stage.UpdateLayout();
            Pump();
            stage.UpdateLayout();
            Check(monitors.ThresholdError.IsVisible && In(monitors.ThresholdError, monitors.DialogFields) is var error && error.Top >= 0 && error.Bottom <= monitors.DialogFields.ViewportHeight + 1,
                $"[{lang}] 監視の重ね: 保存できない時は、誤りの欄まで流す: {In(monitors.ThresholdError, monitors.DialogFields)}");
            Check(monitors.CloseDialog(), $"[{lang}] 監視の重ねを閉じる");

            // 確かめの重ね: 長い事実(スクリプトの場所と引数)は、低い窓では表の中だけが流れる。流れる間は Tab で表に止まれて、キーで読める
            void AskFacts(string path) => view.Ask(new Confirmation(Glyphs.Warning, "題", "文", "進む", _ => { }, [.. Enumerable.Range(0, 4).Select(_ => new Fact("場所", path))], "注"));
            AskFacts(string.Concat(Enumerable.Repeat(@"C:\long\path\", 14)));
            Fill(704, 421);
            var table = FindAll<ScrollViewer>(view.OverlayFacts).FirstOrDefault();
            stops = TabStops(view.OverlayCancel, 10);
            Check(table is { ScrollableHeight: > 0 } && In(view.OverlayTitle, view).Top >= 0 && In(view.OverlayOk, view).Bottom <= view.ActualHeight && stops.SequenceEqual([view.OverlayOk, table, view.OverlayCancel]),
                $"[{lang}] 確かめの重ね: 低い窓では事実の表だけが流れ、Tab で止まれる。題とボタンは見えたまま: {string.Join(" / ", stops.Select(x => x.Name))}");
            AskFacts(@"C:\a");
            Fill(704, 421);
            stops = TabStops(view.OverlayCancel, 10);
            Check(stops.SequenceEqual([view.OverlayOk, view.OverlayCancel]), $"[{lang}] 確かめの重ね: 表が収まっている間は、Tab で表に止まらない: {string.Join(" / ", stops.Select(x => x.Name))}");
            Check(view.CloseOverlay(), $"[{lang}] 確かめの重ねを閉じる");

            var cells = Enumerable.Range(0, monitors.RecentBar.Items.Count).Select(k => In((FrameworkElement)monitors.RecentBar.ItemContainerGenerator.ContainerFromIndex(k), monitors.RecentBar)).ToList();
            Check(cells.Count == MonitorView.RecentMax && cells.All(c => c.Top == cells[0].Top) && cells[^1].Right <= monitors.RecentBar.ActualWidth + 1, $"[{lang}] 監視: 直近 60 回の帯は、狭い窓でも 1 段: {cells.Count}");
        });
    }

    /// <summary>最近の操作の一覧: 行を作り直さず、200 ms に 1 回まで描く。まとめ・消す・読み上げ・車輪。</summary>
    private static void CheckRecentList(DataPaths paths) =>
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), new Fakes(), new Settings { UsbEnabled = false }, (host, main) =>
        {
            var view = main.View;
            var list = view.RecentList;
            view.ShowSection(MainView.StatusSection);
            var stage = Stage(main);
            using var shown = new Headless(stage);
            Layout(stage);
            Check(view.RecentNone.IsVisible && !list.IsVisible && !view.RecentClear.IsEnabled, "最近の操作: 空の間は案内だけで、「消す」は押せない");

            RecentRow Row(int i) => (RecentRow)list.Items[i];
            Await(Task.Run(() => // 本物の知らせは、受け取りのスレッドから来る
            {
                host.Recent.Add(RecentKinds.Button + "open", "作業");
                host.Recent.Add(RecentKinds.Volume, "chrome");
            }));
            Check(WaitFor(() => list.Items.Count == 2) && Row(0) is { Title: "chrome", Count: "", Lamp: "ok" } && Row(1).Title == "作業" && list.IsVisible && !view.RecentNone.IsVisible, "最近の操作: 新しい物が上に出る");
            Layout(stage);
            var (volume, box) = (Row(0), list.ItemContainerGenerator.ContainerFromIndex(0));
            list.SelectedIndex = 0;
            host.Recent.Add(RecentKinds.Volume, "chrome");
            Check(WaitFor(() => volume.Count == "×2") && list.Items.Count == 2, "最近の操作: 続けて同じ物は、同じ行の回数が増える");
            host.Recent.Add(RecentKinds.Scan, null, Reasons.NotTypable);
            Check(WaitFor(() => list.Items.Count == 3) && Row(0) is { Lamp: "fail" } scan && scan.Title == Strings.Get("Recent_scan") && scan.Why == Strings.Get("Recent_Why_not_typable_scan"), "最近の操作: 通らなかった物は理由つき");
            Layout(stage);
            Check(Row(1) == volume && list.SelectedItem == volume && list.ItemContainerGenerator.ContainerFromItem(volume) == box && ((ListBoxItem)box).IsSelected, "最近の操作: 増えても、前の行は作り直さない(選んだ行も残る)");

            var spoken = Peers(UIElementAutomationPeer.CreatePeerForElement(list), fresh: true).Where(p => p.GetAutomationControlType() == AutomationControlType.ListItem).Select(p => p.GetName()).ToList();
            Check(spoken.SequenceEqual(list.Items.Cast<RecentRow>().Select(r => r.Spoken)) && spoken[0].Contains(Row(0).Time, StringComparison.Ordinal) && spoken[0].Contains(Strings.Get("Recent_Why_not_typable_scan"), StringComparison.Ordinal)
                && spoken[1].Contains(Strings.Format("Recent_Times", 2), StringComparison.Ordinal) && spoken[1].Contains(Strings.Get("Result_ok"), StringComparison.Ordinal), $"最近の操作: 行の読み上げに、時刻・名前・結果・回数: {string.Join(" | ", spoken)}");

            var draws = 0;
            volume.PropertyChanged += (_, _) => draws++;
            var start = Environment.TickCount64;
            for (var added = 0; added < 21 || Environment.TickCount64 - start < 1000; added++) // 混んだ PC でも、下の「20 回より多い」に足りるまで足す
            {
                host.Recent.Add(RecentKinds.Volume, "chrome");
                Thread.Sleep(5);
                Pump();
            }

            var most = ((Environment.TickCount64 - start) / (long)MainView.RecentEvery.TotalMilliseconds) + 2;
            Check(draws >= 2 && draws <= most, $"最近の操作: 続けて変わる間は、200 ms に 1 回まで描く: {draws} 回({most} 回まで)");
            Check(host.Recent.Items[0].Count > 20 && WaitFor(() => Row(0).Count == $"×{host.Recent.Items[0].Count}"), $"最近の操作: 止まれば、最後の回数まで出る: {Row(0).Count}");

            Click(view.RecentClear);
            Check(WaitFor(() => list.Items.Count == 0) && host.Recent.Items.Count == 0 && view.RecentNone.IsVisible, "最近の操作: 「消す」で空の案内に戻る");

            // 車輪: 一覧がその向きに流れる間は一覧に任せ、端まで来たらページが流れる
            view.ShowRecent(RecentSamples(ja: true));
            Arranged(stage, 704, 421);
            var scroll = (ScrollViewer)list.Template.FindName("Scroll", list);
            bool Wheel(int delta)
            {
                var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                list.RaiseEvent(e);
                stage.UpdateLayout();
                return e.Handled;
            }

            view.StatusPage.ScrollToVerticalOffset(200);
            stage.UpdateLayout();
            Check(scroll.ScrollableHeight > 0 && !Wheel(-120) && view.StatusPage.VerticalOffset == 200, "車輪: 最近の操作がまだ流れる向きは、一覧に任せる");
            Check(Wheel(120) && view.StatusPage.VerticalOffset is > 0 and < 200, $"車輪: 一覧の上の端では、ページが戻る: {view.StatusPage.VerticalOffset}");
            scroll.ScrollToEnd();
            stage.UpdateLayout();
            var before = view.StatusPage.VerticalOffset;
            Check(Wheel(-120) && view.StatusPage.VerticalOffset > before, "車輪: 一覧の下の端では、ページが進む");

            // 2 列の時の一覧は、右の段の下端までを使う。そこに収まる数なら、縦の棒を出さない
            Arranged(stage, 1024, 761);
            var bars = Enumerable.Range(8, 13).Select(n =>
            {
                view.ShowRecent([.. Enumerable.Range(0, n).Select(k => new RecentOp(100 + n - k, DateTimeOffset.UnixEpoch, RecentKinds.Scan, null, RecentOps.Ok, null, 1))]);
                stage.UpdateLayout();
                return (Fits: scroll.ExtentHeight <= scroll.ViewportHeight, Bar: scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible);
            }).ToList();
            Check(view.RecentPanel.ActualHeight > StatusColumns.ListHeight && bars.Any(b => b.Fits) && bars.Any(b => b.Bar) && bars.All(b => b.Bar != b.Fits), $"最近の操作: 右の段の下端までに収まる数なら、縦の棒を出さない: {string.Join(" ", bars)}");

            view.Detach();
            var rows = list.Items.Count;
            host.Recent.Add(RecentKinds.Scan);
            Linger(300);
            Check(list.Items.Count == rows, "最近の操作: 外した画面は、もう描かない");
        });

    /// <summary>台帳に載った 1 台のふりをして、本物の TLS でつなぐ。Ping には Pong を返し続ける。</summary>
    private sealed class FakeTablet : IDisposable
    {
        internal const string Id = "dev-smoke", DeviceName = "dtab d-01J";
        private static readonly byte[] Token = RandomNumberGenerator.GetBytes(32);

        private readonly TcpClient _tcp = new();
        private readonly SemaphoreSlim _sending = new(1, 1);
        private SslStream? _stream;
        private long _press;

        internal static DeviceEntry Entry { get; } = new(Id, DeviceName, Convert.ToHexStringLower(SHA256.HashData(Token)), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        /// <summary>届いた結果(ok か理由)。</summary>
        internal ConcurrentQueue<string> Results { get; } = new();

        /// <summary>PC が開かせたページ(ShowPage)。</summary>
        internal ConcurrentQueue<string> Pages { get; } = new();

        public void Dispose()
        {
            _stream?.Dispose();
            _tcp.Dispose();
        }

        internal async Task ConnectAsync(int port)
        {
            await OpenAsync(port).ConfigureAwait(false);
            await SendAsync(MessageType.Hello, Messages.ToJson(new HelloMsg(1, Messages.App, Id, Convert.ToBase64String(Token), DeviceName, "0.0.1", new ScreenInfo(1280, 800, 213)))).ConfigureAwait(false);
            _ = Task.Run(AnswerAsync);
        }

        /// <summary>ペアリングを頼むだけ。返事は読まずに、閉じるまでつないだままにする。</summary>
        internal async Task AskPairingAsync(int port, string deviceId)
        {
            await OpenAsync(port).ConfigureAwait(false);
            await SendAsync(MessageType.PairRequest, Messages.ToJson(new PairRequestMsg(1, deviceId, deviceId, Convert.ToBase64String(new byte[16])))).ConfigureAwait(false);
        }

        private async Task OpenAsync(int port)
        {
            await _tcp.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            _stream = new SslStream(_tcp.GetStream());
            await _stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                EnabledSslProtocols = SslProtocols.Tls12,
                RemoteCertificateValidationCallback = (_, _, _, _) => true, // 相手はこの確かめの AppHost(自己署名)
            }).ConfigureAwait(false);
        }

        internal Task PressAsync(string buttonId) => SendAsync(MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(buttonId, ++_press)));

        private async Task SendAsync(MessageType type, byte[] payload)
        {
            await _sending.WaitAsync().ConfigureAwait(false); // SslStream は、同時に 2 つ書けない
            try
            {
                await FrameCodec.WriteAsync(_stream!, (byte)type, payload, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _sending.Release();
            }
        }

        private async Task AnswerAsync()
        {
            try
            {
                while (await FrameCodec.ReadAsync(_stream!, CancellationToken.None).ConfigureAwait(false) is { } f)
                {
                    if (f.Type == (byte)MessageType.Ping)
                    {
                        await SendAsync(MessageType.Pong, Messages.Pong(Messages.ParsePing(f.Payload.Span), 0)).ConfigureAwait(false);
                    }
                    else if (f.Type == (byte)MessageType.ButtonResult)
                    {
                        var r = MessageJson.Deserialize<ButtonResultMsg>(f.Payload.Span);
                        Results.Enqueue(r.Ok ? RecentOps.Ok : r.Reason ?? "");
                    }
                    else if (f.Type == (byte)MessageType.ShowPage)
                    {
                        Pages.Enqueue(MessageJson.Deserialize<ShowPageMsg>(f.Payload.Span).PageId);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // 切れた(確かめの側が閉じたか、PC が切った)
            }
        }
    }

    /// <summary>「端末を追加」で要求を断った理由が、画面に出る(TabSpan の画面設計書 P3 と同じ)。LAN からの要求だけは、LAN に待ち受けを開かず、画面の受け口を直に呼ぶ。</summary>
    private static void CheckPairingRefused(DataPaths paths)
    {
        DeviceStore.Save(paths.Devices, [.. Enumerable.Range(0, DeviceRegistry.MaxDevices).Select(i => new DeviceEntry($"dev-{i}", $"dtab {i}", new string('a', 64), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch))]);
        var port = FreePort();
        WithHost(paths, new { schemaVersion = 1, port, usbEnabled = false }, new Fakes(), new FakeAdb(), host =>
        {
            var lines = new ConcurrentQueue<string>();
            host.Log.Written += lines.Enqueue;
            var view = new MainView();
            view.Attach(host);
            static bool Seen(UIElement e) => e.Visibility == Visibility.Visible;
            FakeTablet Asked(string deviceId)
            {
                var t = new FakeTablet();
                Await(t.AskPairingAsync(port, deviceId));
                return t;
            }

            // 11 台目: 待っても足せないので、理由を出してそこで終わる
            view.StartPairing();
            using (Asked("dev-new"))
            {
                Check(WaitFor(() => view.PairText.Text == Strings.Get("Pair_Full")), $"11 台目の要求は、断った理由を画面に出す: {view.PairText.Text}");
            }

            Linger(600); // 残り時間の表示(250 ミリ秒ごと)で、理由を消さない
            Check(view.PairText.Text == Strings.Get("Pair_Full") && view.PairGlyph.Text == Glyphs.Warning && Seen(view.PairGlyph) && !Seen(view.PairRing) && !Seen(view.PairButtons) && !Seen(view.PairRejectText)
                && Seen(view.AddDeviceButton), "理由は印と文で残し、「端末を追加」を出し直す");
            using (Asked("dev-0"))
            {
                Check(WaitFor(() => lines.Any(l => l.Contains("ペアリングを断った(not_accepting)", StringComparison.Ordinal))), "断って終わったら、受け付けも止めている");
            }

            view.ShowRejected("full");
            view.ShowRejected("busy");
            Check(view.PairText.Text == Strings.Get("Pair_Full") && !Seen(view.PairRejectText), "受け付けを閉じた後に届いた理由は出さない");

            // LAN から頼まれた: 待つのは続ける(知らない相手に、ペアリングを止めさせない)
            Await(host.UnpairAsync("dev-0"));
            view.StartPairing();
            var waiting = view.PairText.Text;
            view.ShowRejected("usb_only");
            Check(Seen(view.PairRejectText) && view.PairRejectText.Text == Strings.Get("Pair_UsbOnly") && view.PairText.Text == waiting && Seen(view.PairRing), $"LAN からの要求は、理由を下に足して待ち続ける: {view.PairRejectText.Text}");
            Check(WaitFor(() => view.PairText.Text != waiting && view.PairText.Text != Strings.Get("Pair_Full")), $"残り時間は進む: {view.PairText.Text}");
            view.ShowRejected("version");
            Check(view.PairRejectText.Text == Strings.Get("Pair_UsbOnly"), "表に無い理由は出さない");

            // 番号が出ている間に、別の端末から頼まれた: 番号とボタンの場所を動かさない
            Point At(FrameworkElement e)
            {
                view.Measure(new Size(1024, 761));
                view.Arrange(new Rect(0, 0, 1024, 761));
                view.UpdateLayout();
                return e.TranslatePoint(default, view.PairPanel);
            }

            using var first = Asked("dev-first");
            Check(WaitFor(() => Seen(view.CodeCells)) && !Seen(view.PairRejectText), "要求が来たら番号を出し、前の理由は消す");
            string Code() => string.Concat((string[])view.CodeCells.ItemsSource);
            var before = (Code(), At(view.CodeCells), At(view.DenyButton), At(view.ApproveButton));
            using var second = Asked("dev-second");
            Check(WaitFor(() => Seen(view.PairRejectText)) && view.PairRejectText.Text == Strings.Get("Pair_Busy"), $"別の要求を断った理由を足す: {view.PairRejectText.Text}");
            Check(Seen(view.CodeCells) && Seen(view.DenyButton) && Seen(view.ApproveButton) && before == (Code(), At(view.CodeCells), At(view.DenyButton), At(view.ApproveButton))
                && At(view.PairRejectText).Y > At(view.ApproveButton).Y && At(view.ApproveButton).Y > 0, "番号と「拒否」「許可」は同じ場所のまま、その下に足す");
            Check(At(view.PairRejectText).Y + view.PairRejectText.ActualHeight < view.PairPanel.ActualHeight, $"足した理由も枠の中に収まる: {At(view.PairRejectText).Y + view.PairRejectText.ActualHeight:0} / {view.PairPanel.ActualHeight:0}");
            Click(view.DenyButton);
            Check(WaitFor(() => view.PairText.Text == Strings.Get("Pair_Denied")) && !Seen(view.PairRejectText), "決めたら、足した理由は消す");
            view.Detach();
        });
    }

    /// <summary>本物のセッションで: つながった・断られた・切れた が、理由つきで並ぶ。応答と時間の札。</summary>
    private static void CheckTablet(DataPaths paths)
    {
        DeviceStore.Save(paths.Devices, [FakeTablet.Entry]);
        var settings = new Settings { UsbEnabled = false, AllowScriptActions = true, Panel = SamplePanel(paths.DataDir) };
        var fakes = new Fakes();
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), fakes, settings, (host, main) =>
        {
            var view = main.View;
            view.ShowSection(MainView.StatusSection);
            var stage = Stage(main);
            using var shown = new Headless(stage); // 1 秒ごとの札は、見えている間だけ動く
            view.Refresh();
            Layout(stage);
            RecentRow? Top() => view.RecentList.Items.Count == 0 ? null : (RecentRow)view.RecentList.Items[0];
            bool Says(string title, string lamp, string? why) => WaitFor(() => Top() is { } r && r.Title == title && r.Lamp == lamp && r.Why == (why is null ? "" : Strings.Get(why)));
            Check(view.DeviceText.Text == Strings.Get("Status_Next_Usb") && view.LastText.IsVisible && view.LastText.Text.Contains(FakeTablet.DeviceName, StringComparison.Ordinal) && !view.RttChip.IsVisible && !view.SinceChip.IsVisible,
                $"待機中: 次の 1 歩と、前につないだ端末: {view.DeviceText.Text} / {view.LastText.Text}");

            FakeTablet Connect()
            {
                var t = new FakeTablet();
                Await(t.ConnectAsync(host.Settings.Port));
                Check(Says(FakeTablet.DeviceName, "link", null) && Top()!.Kind == Strings.Get("Recent_connected_usb") && WaitFor(() => host.State is TrayState.Connected), "つながった: 端末の名前と経路が、最近の操作に出る");
                return t;
            }

            using (var tablet = Connect())
            {
                view.Refresh();
                Layout(stage);
                Check(view.DeviceText.Text == FakeTablet.DeviceName && view.RouteText.Text == "USB" && !view.LastText.IsVisible && view.SinceChip.IsVisible && view.SinceText.Text == Strings.Format("Status_Since", Strings.Get("Status_UnderMinute")),
                    $"接続中: 端末・経路・つないでからの時間: {view.SinceText.Text}");
                Check(WaitFor(() => view.RttChip.IsVisible) && view.RttText.Text.EndsWith(" ms", StringComparison.Ordinal), $"接続中: 応答の速さが、最初の Pong の後に(描き直しを頼まなくても)出る: {view.RttText.Text}");
                var unpair = FindAll<Button>(view.DeviceList).Single();
                view.Refresh();
                Layout(stage);
                Check(FindAll<Button>(view.DeviceList).Single() == unpair, "同じ中身の描き直しで、端末の「解除」を作り直さない(押している最中に木から外れない)");

                fakes.Foreground.Set("code.exe");
                fakes.Foreground.Set("notepad.exe"); // 決まりに無い
                fakes.Foreground.Set("game.exe");
                Check(WaitFor(() => tablet.Pages.Count >= 2) && tablet.Pages.SequenceEqual(["page-work", "page-game"]), $"前面のアプリが変わると、決まりのあるアプリの時だけ、端末のページを 1 回ずつ切り替える: {string.Join(", ", tablet.Pages)}");
                fakes.Foreground.Set("notepad.exe");

                string Id(string label) => host.Settings.Panel.Pages[0].Buttons.Single(b => b.Label == label).Id;
                Await(tablet.PressAsync(Id("デプロイ")));
                Check(Says("デプロイ", "fail", "Result_not_approved") && Top()!.Hint == Strings.Get("Recent_Hint_not_approved") && Top()!.Kind == Strings.Get("Kind_script"), "断った押下: 未承認のスクリプトが、理由と直し方つきで出る");
                Await(tablet.PressAsync("no-such-button"));
                Check(Says(Strings.Get("Recent_button_unknown"), "fail", "Result_unknown_button"), "断った押下: 知らないボタン");
                Await(tablet.PressAsync(Id("作業モード")));
                Check(Says("作業モード", "ok", null), "通った押下は、灯だけ");
                Await(host.SetPanicAsync(true));
                Check(WaitFor(() => Top() is { Lamp: "stop" }), "非常停止も、最近の操作に出る");
                Await(tablet.PressAsync(Id("作業モード")));
                Check(Says("作業モード", "fail", "Result_panic"), "断った押下: 非常停止の間");
                Check(WaitFor(() => tablet.Results.SequenceEqual([Reasons.NotApproved, Reasons.UnknownButton, RecentOps.Ok, Reasons.Panic])), $"端末に返した結果と同じ: {string.Join(", ", tablet.Results)}");
                Await(host.SetPanicAsync(false));
                Await(host.DisconnectAsync());
                Check(Says(FakeTablet.DeviceName, "cut", "Recent_Why_cut_user"), "切れた理由: PC の画面の「切断」");
            }

            Connect().Dispose();
            Check(Says(FakeTablet.DeviceName, "cut", "Recent_Why_cut_lost"), "切れた理由: 端末が閉じた・届かなくなった");
            using (Connect())
            {
                Await(host.ApplySettingsAsync(host.Settings with { Port = FreePort() }));
                Check(Says(FakeTablet.DeviceName, "cut", "Recent_Why_cut_settings"), "切れた理由: 接続の設定を変えた");
            }

            // 転送(adb reverse)を外しても、つながっている線は残る。切らないと「オフなのに動かせる端末」が残る
            Await(host.ApplySettingsAsync(s => s with { UsbEnabled = true }));
            using (Connect())
            {
                Await(host.ApplySettingsAsync(s => s with { UsbEnabled = false }));
                Check(Says(FakeTablet.DeviceName, "cut", "Recent_Why_cut_settings") && WaitFor(() => host.Session is null), "「USB でつなぐ」を切ると、USB でつないでいる端末も切れる");
            }

            using (Connect())
            {
                Await(host.UnpairAsync(FakeTablet.Id));
                Check(Says(FakeTablet.DeviceName, "cut", "Recent_Why_cut_unpaired"), "切れた理由: ペアリングを解除した");
            }

            Check(WaitFor(() => host.Session is null), "解除した端末は切れている");
            view.Refresh();
            Check(!view.RttChip.IsVisible && !view.SinceChip.IsVisible && view.EmptyDevices.Visibility == Visibility.Visible, "切れたら、応答と時間の札は消える");
        });
        File.Delete(paths.Devices);
    }

    /// <summary>設定の画面: 入切と言語は触った時に効く(保存を押し忘れて「オンに見えるのに効いていない」にならない)。ポートだけは保存を押した時。</summary>
    private static void CheckSettingsPage(DataPaths paths)
    {
        var (fakes, runKey) = (new Fakes(), new FakeRunKey { Locked = true });
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false }, fakes, new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.SettingsSection);
            UiaToggle(view.StartupCheck);
            Check(WaitFor(() => view.StartupText.Visibility == Visibility.Visible) && !host.Settings.StartWithWindows && view.StartupCheck.IsChecked == false && runKey.Value is null,
                "設定: Windows の登録を書けなければ、スイッチも設定も元に戻し、文を出す");
            runKey.Locked = false;
            UiaToggle(view.UsbCheck);
            UiaToggle(view.StartupCheck);
            view.LanguageBox.SelectedIndex = 2;
            Check(WaitFor(() => host.Settings is { UsbEnabled: true, StartWithWindows: true, Language: "en" }) && runKey.Value is not null && view.StartupText.Visibility != Visibility.Visible, "設定: USB・起動時に開始・言語は、触った時に設定に入る");
            view.Refresh();
            Check(view is { UsbCheck.IsChecked: true, StartupCheck.IsChecked: true, LanguageBox.SelectedIndex: 2 }, "設定: 描き直しても、今の値のまま");
            Await(host.ApplySettingsAsync(s => s with { UsbEnabled = false, StartWithWindows = false, Language = "auto" }));
            view.Refresh();
            Check(view is { UsbCheck.IsChecked: false, StartupCheck.IsChecked: false, LanguageBox.SelectedIndex: 0 } && host.Settings.Language == "auto", "設定: ほかの所で変わった値に合い、書き戻さない");

            var port = host.Settings.Port;
            view.PortBox.Text = "80";
            Click(view.PortSaveButton);
            Check(view.PortText.Text == Strings.Get("Set_Invalid") && view.PortText.Visibility == Visibility.Visible && host.Settings.Port == port, "設定: 範囲の外のポートは保存しない");
            view.PortBox.Text = $"{FreePort()}";
            view.Refresh();
            Check(host.Settings.Port == port && view.PortBox.Text != $"{port}", "設定: ポートは保存を押すまで変えず、打ちかけは描き直しで消えない");
            view.ShowSection(MainView.StatusSection);
            view.ShowSection(MainView.SettingsSection);
            Check(view.PortBox.Text == $"{port}" && view.PortText.Visibility != Visibility.Visible, "設定: 保存しなかったポートは、画面を離れたら今の値に戻る");

            Click(view.DataFolderButton);
            var data = fakes.Opener.Last;
            Click(view.LogFolderButton);
            Check(data is { Kind: "folder" } && data.Target == paths.DataDir && fakes.Opener.Last is { Kind: "folder" } log && log.Target == paths.LogDir && view.FolderText.Visibility != Visibility.Visible, "設定: 設定とログのフォルダを開く");
            fakes.Opener.Result = false;
            Click(view.LogFolderButton);
            Check(view.FolderText.Visibility == Visibility.Visible, "設定: 開けなければ文を出す");

            // LAN は、本当にオンにすると全部の口で待ち受けるので、画面だけを見る
            Check(view.AddressLine.Visibility != Visibility.Visible, "設定: LAN がオフの間は、アドレスを出さない");
            view.ShowSettings(host.Settings with { LanEnabled = true });
            Await(view.LoadAddressAsync());
            Check(view.AddressLine.Visibility == Visibility.Visible && view.AddressText.Text == "192.168.1.10" && view.HiddenText.Visibility != Visibility.Visible, $"設定: LAN がオンなら、この PC のアドレス: {view.AddressText.Text}");
            view.ShowSettings(host.Settings with { LanEnabled = true }, hidden: true);
            Check(view.HiddenText.Visibility == Visibility.Visible, "設定: 探索の UDP を使えない間は、アドレスの下で知らせる");
            view.Detach();
        }, runKey);
    }

    /// <summary>設定の「控え」: 一覧・確かめ・戻す・元に戻す・読めない物。パネルの読み込みの直前にも取る。</summary>
    private static void CheckBackupPage(DataPaths paths)
    {
        var folder = Path.Combine(paths.DataDir, "backup");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true); // 前の確かめの分
        }

        var panel = SamplePanel(paths.DataDir);
        var settings = new Settings { UsbEnabled = false, AllowScriptActions = true, Panel = panel, Monitors = [SshMonitor], MixerPresets = [FakePreset("a", "机", "dev-a", "Speakers (Realtek Audio)", 1)] };
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), new Fakes(), settings, (host, main) =>
        {
            var view = main.View;
            var stage = Stage(main);
            ShowSettings(view);
            Layout(stage);
            Check(view.BackupList.Items.Count == 1 && view.BackupList.Items[0] is BackupRow { Readable: true } first && first.Detail == Strings.Format("Backup_Counts", 2, 11, 0, 1, 1) && view.BackupNone.Visibility != Visibility.Visible,
                $"控え: 起動した時の 1 つが、中身の数つきで出る: {string.Join(" / ", view.BackupList.Items.Cast<object>())}");
            Check(view.VersionText.Text == AppHost.Version && AppHost.Version == typeof(AppHost).Assembly.GetName().Version!.ToString(3) && AppHost.Version != "1.0.0", $"設定の画面に、アプリの版(既定の 1.0.0 のままにしない): {view.VersionText.Text}");

            // 作り込んだ並びを消し、許可も変えてから、戻す
            Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel(), Monitors = [], AllowScriptActions = false, Panic = true }));
            File.WriteAllText(Path.Combine(folder, "settings-20200101-000000.json"), "{ 壊れている");
            ShowSettings(view);
            Layout(stage);
            var row = (BackupRow)view.BackupList.Items[0];
            var buttons = FindAll<Button>(view.BackupList).ToList();
            Check(buttons.Count == 2 && buttons[0].IsEnabled && !buttons[1].IsEnabled && ((BackupRow)view.BackupList.Items[1]).Detail == Strings.Get("Backup_Bad") && NameOf(buttons[0]).Contains(row.When, StringComparison.Ordinal),
                "控え: 読めない物は「読めません」と出し、戻せない。ボタンの読み上げに日時");
            Click(buttons[0]);
            Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayTitle.Text == Strings.Format("Backup_Title", row.When) && view.OverlayFacts.Items.Cast<Fact>().Select(f => f.Label).SequenceEqual([Strings.Get("Backup_Back"), Strings.Get("Backup_Kept")])
                && view.OverlayNote.Text == Strings.Get("Backup_ScriptNote") && host.Settings.Panel.Pages.Count == 0, "控え: 戻す前に、戻る物・そのままの物・承認が外れることを確かめる(まだ戻さない)");
            view.ConfirmOverlay();
            Check(WaitFor(() => view.BackupResult.Visibility == Visibility.Visible) && view.BackupText.Text == Strings.Format("Backup_Done", row.When) && view.BackupUndo.Visibility == Visibility.Visible, $"控え: 戻した文と「元に戻す」: {view.BackupText.Text}");
            var s = host.Settings;
            Check(s.Panel.Pages.Count == 2 && s.Monitors.Count == 1 && PanelEditor.NeedsApproval(s.Panel) == 2 && s.Panic && !s.AllowScriptActions, "控え: 並びは戻り、スクリプトは未承認、非常停止と許可は今のまま");
            Click(view.BackupUndo);
            Check(WaitFor(() => view.BackupText.Text == Strings.Get("Backup_Undone")) && host.Settings.Panel.Pages.Count == 0 && host.Settings.Monitors.Count == 0, "控え: 「元に戻す」で、戻す前に戻る");
            Await(view.RestoreAsync("settings-19990101-000000.json", "x"));
            Check(view.BackupText.Text == Strings.Get("Backup_Unreadable") && host.Settings.Panel.Pages.Count == 0 && view.BackupUndo.Visibility == Visibility.Visible, "控え: 無い物・読めない物では、何も変えない");

            // 「元に戻す」は直後だけ。画面を離れたら消す(後で直した並びを、確かめ無しで捨てない)
            view.ShowSection(MainView.StatusSection);
            ShowSettings(view);
            Check(view.BackupResult.Visibility != Visibility.Visible, "控え: 設定の画面を離れたら「元に戻す」は文ごと消える");

            // 戻す直前の控えを書けなければ、戻さない(これから 30 秒の間の名前を、フォルダでふさぐ)
            var walls = Enumerable.Range(0, 30).Select(i => Path.Combine(folder, $"settings-{DateTime.Now.AddSeconds(i):yyyyMMdd-HHmmss}.json")).Where(p => !File.Exists(p)).Select(Directory.CreateDirectory).ToList();
            Await(host.ApplySettingsAsync(host.Settings with { PadSpeed = 2.5 }));
            Await(view.RestoreAsync(row.Name, "x"));
            Check(view.BackupText.Text == Strings.Get("Backup_NoUndo") && host.Settings.Panel.Pages.Count == 0 && host.Settings.PadSpeed == 2.5, "控え: 戻す直前の控えを取れない時は、戻すのをやめる");
            walls.ForEach(w => w.Delete());

            // パネルの読み込み(並びを丸ごと置き換える)は、進めた時に、置き換える前の物を控えに取る
            var file = Path.Combine(paths.DataDir, "panel-check.json");
            var ed = view.PanelPage;
            ed.Pick = _ => file;
            Await(host.ApplySettingsAsync(host.Settings with { Panel = panel }));
            ed.Export();
            Await(host.ApplySettingsAsync(host.Settings with { Panel = panel with { Pages = [panel.Pages[1]] } }));
            view.Refresh();
            var before = host.Backups.List().Count;
            ed.Import();
            Check(view.Overlay.Visibility == Visibility.Visible && host.Backups.List().Count == before, "パネルの読み込み: 確かめの間は、まだ控えを取らない");
            view.ConfirmOverlay();
            Check(host.Backups.List() is [{ Counts: { Pages: 1, Buttons: 1 } }, ..] taken && taken.Count == before + 1 && WaitFor(() => host.Settings.Panel.Pages.Count == 2), "パネルの読み込み: 置き換える直前の並びが、控えに残る");
        });
    }

    /// <summary>監視の対象を消す確かめに、使っているタイルとボタンの数を出す。ボタンの 4 色。</summary>
    private static void CheckMonitorDelete(DataPaths paths)
    {
        var panel = SamplePanel(paths.DataDir);
        panel = panel with { Pages = [.. panel.Pages.Select(p => p with { Buttons = [.. p.Buttons.Select((b, i) => i == 0 ? b with { Live = "monitor:m-ssh" } : b)] })] }; // どのページも 1 つ目のボタン
        var settings = new Settings { UsbEnabled = false, Panel = panel, Monitors = [SshMonitor, SiteMonitor], Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "d", Name = "d", Tiles = [Tile("t", "monitor") with { MonitorId = "m-ssh" }] }] } };
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), new Fakes(), settings, (host, main) =>
        {
            var view = main.View;
            string Uses(string id)
            {
                view.MonitorPage.Refresh();
                view.MonitorPage.Select(id);
                Click(view.MonitorPage.DeleteButton);
                return string.Join(" / ", (view.OverlayFacts.ItemsSource as IEnumerable<Fact> ?? []).Select(f => $"{f.Label}={f.Value}"));
            }

            view.ShowSection(MainView.MonitorSection);
            var unused = Uses("m-site");
            Check(unused.Length == 0 && view.OverlayBody.Visibility != Visibility.Visible && view.CloseOverlay(), $"監視を消す: 使っていない物は、数を出さない: {unused}");
            var used = Uses("m-ssh");
            Check(used == $"{Strings.Get("Mon_UsedTiles")}={Strings.Format("Mon_UsedTilesNote", 1)} / {Strings.Get("Mon_UsedButtons")}={Strings.Format("Mon_UsedButtonsNote", 2)}" && view.OverlayBody.Text == Strings.Get("Mon_DeleteBody"),
                $"監視を消す: 使っているタイルとボタンの数を出す: {used}");
            view.ConfirmOverlay();
            Check(WaitFor(() => host.Settings.Monitors.Count == 1) && Tiles(host).Count == 0 && host.Settings.Panel.Pages.Sum(p => p.Buttons.Count(b => b.Live == "monitor:m-ssh")) == 2, "監視を消す: タイルは一緒に消え、ボタンは残る");
        });

        // 端末の Theme.kt の KeyOrange・KeyYellow・KeyGreen・KeyPurple と同じ色
        foreach (var (key, hex) in new[] { ("BtnOrangeInk", "#FFF08A4B"), ("BtnYellowInk", "#FFE9C64A"), ("BtnGreenInk", "#FF5CC97B"), ("BtnPurpleInk", "#FFA58BF2") })
        {
            Check(Application.Current.FindResource(key) is SolidColorBrush brush && brush.Color.ToString(System.Globalization.CultureInfo.InvariantCulture) == hex, $"ボタンの色 {key} が端末と同じ");
        }
    }

    // ===== 写真 =====

    /// <summary>最近の操作の見本: 通った物・理由いろいろ・切れた・まとめた回数・長い名前。</summary>
    private static List<RecentOp> RecentSamples(bool ja)
    {
        (string Kind, string? Name, string Result, int? Exit, int Count)[] rows =
        [
            (RecentKinds.Button + "script", ja ? "デプロイ" : "Deploy", Reasons.NotApproved, null, 1),
            (RecentKinds.Volume, "chrome", RecentOps.Ok, null, 37),
            (RecentKinds.Button + "open", ja ? "作業モード" : "Work mode", RecentOps.Ok, null, 1),
            (RecentKinds.Button + "keys", ja ? "タブを戻す" : "Reopen tab", Reasons.BlockedApp, null, 3),
            (RecentKinds.MicMute, null, RecentOps.Ok, null, 1),
            (RecentKinds.Preset, ja ? "夜のヘッドホン" : "Night headphones", Reasons.NotFound, null, 1),
            (RecentKinds.Scan, null, RecentOps.Ok, null, 2),
            (RecentKinds.Button + "script", ja ? "とても長い名前のボタン(夜の控えを取ってから全部を止める)" : "A button with a very long name (back up everything, then stop)", Reasons.ExitCode, 3, 1),
            (RecentKinds.PanicOff, null, RecentOps.Ok, null, 1),
            (RecentKinds.PanicOn, null, RecentOps.Ok, null, 1),
            (RecentKinds.Photo, null, Reasons.TooLarge, null, 1),
            (RecentKinds.ConnectedUsb, "dtab d-01J", RecentOps.Ok, null, 1),
            (RecentKinds.Disconnected, "dtab d-01J", RecentOps.CutLost, null, 1),
            (RecentKinds.Media, null, RecentOps.Ok, null, 4),
            (RecentKinds.ConnectedLan, "dtab d-01J", RecentOps.Ok, null, 1),
        ];
        var at = new DateTimeOffset(2026, 12, 22, 21, 4, 31, TimeSpan.FromHours(9));
        return [.. rows.Select((r, i) => new RecentOp(rows.Length - i, at.AddSeconds(-7 * i * i), r.Kind, r.Name, r.Result, r.Exit, r.Count))];
    }

    private static BackupInfo[] BackupSamples()
    {
        var at = new DateTimeOffset(2026, 12, 22, 21, 4, 31, TimeSpan.FromHours(9));
        return
        [
            new("a", at, 48_300, new BackupCounts(3, 41, 4, 5, 22)),
            new("b", at.AddDays(-1).AddHours(-3), 47_100, new BackupCounts(3, 40, 4, 5, 21)),
            new("c", at.AddDays(-4), 12, null),
            new("d", at.AddDays(-9), 900, new BackupCounts(0, 0, 0, 0, 0)),
        ];
    }

    private static void StatusShots(string lang, string outDir)
    {
        var ja = lang == "ja";
        var paths = DataPaths.Resolve();
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        AudioSessionInfo[] apps =
        [
            Session("chrome.exe", 100, art: true), Session("discord.exe", 85, muted: true), Session("spotify.exe", 60, active: false), Session("game.exe", 45, art: true),
            Session("a-very-long-application-name.exe", 70), Session("vlc.exe", 90, active: false), SystemSounds(40),
        ];
        var settings = new Settings
        {
            Language = lang, UsbEnabled = false, AllowScriptActions = true, BlockedApps = ["game.exe", "valorant.exe"],
            Panel = SamplePanel(Path.GetDirectoryName(paths.Settings)!),
            Dashboard = SampleDashboard(), Monitors = [SshMonitor, BotMonitor, SiteMonitor], SensorHostEnabled = true, QuakeEnabled = true,
            MixerPresets = [FakePreset("a", ja ? "机のスピーカー" : "Desk speakers", "dev-a", "Speakers (Realtek Audio)", 5), FakePreset("b", ja ? "夜のヘッドホン" : "Night headphones", "dev-b", "Headphones (USB DAC)", 3)],
            MixerCurrentPreset = "a", MixerPinned = ["game.exe"],
        };
        WithDesk(paths, new DeskAudio(apps) { Peaks = apps.ToDictionary(s => s.Id, s => s.Active ? 0.6f : 0f) }, new Fakes(), settings, (host, main) =>
        {
            var view = main.View;
            var stage = Stage(main);
            var samples = RecentSamples(ja);

            // 全部の画面を、窓の 4 つの大きさで。狭い 2 つの幅は、下まで全部も写す
            void Connected()
            {
                view.Refresh();
                view.ShowStatus(TrayState.Connected, "dtab d-01J", usb: true);
                view.ShowLink(3_200, TimeSpan.FromMinutes(72));
                view.ShowDevices(FakeRows());
                view.ShowRecent(samples);
                view.ShowBackups(BackupSamples());
                view.MonitorPage.ShowStatuses(SampleStatuses());
            }

            host.RefreshMixer();
            Connected();
            view.PanelPage.SelectButton(host.Settings.Panel.Pages[0].Buttons.Single(b => b.Label == "ビルド").Id);
            for (var i = 0; i < SectionNames.Length; i++)
            {
                if (i == MainView.SettingsSection)
                {
                    ShowSettings(view);
                }

                view.ShowSection(i);
                Connected();
                foreach (var (name, w, h) in WindowSizes)
                {
                    Shot(stage, w, h, P($"{SectionNames[i]}-{name}"));
                    if (w < 1000)
                    {
                        Shot(stage, w, null, P($"{SectionNames[i]}-{name}-full"));
                    }
                }
            }

            // 設定: LAN がオンの時(本当に待ち受けないよう、画面だけ)と、保存できないポート
            ShowSettings(view);
            view.ShowSettings(host.Settings with { LanEnabled = true });
            Await(view.LoadAddressAsync());
            view.PortBox.Text = "80";
            Click(view.PortSaveButton);
            Shot(stage, 1024, null, P("settings-lan"));
            Shot(stage, 704, null, P("settings-lan-narrow"));
            view.ShowSettings(host.Settings with { LanEnabled = true }, hidden: true);
            view.StartupText.Visibility = Visibility.Visible;
            Shot(stage, 704, null, P("settings-notes-narrow"));

            // 監視: 異常な対象を選ぶと、理由の説明が出る
            view.ShowSection(MainView.MonitorSection);
            view.MonitorPage.Select("m-bot");
            Shot(stage, 704, null, P("monitor-why-narrow"));
            view.MonitorPage.Select("m-ssh");

            // 状態の画面の各状態
            view.ShowSection(MainView.StatusSection);
            void Both(string name)
            {
                Shot(stage, 1024, null, P($"st-{name}"));
                Shot(stage, 704, null, P($"st-{name}-narrow"));
            }

            var last = Strings.Format("Status_Last", "dtab d-01J", "2026-12-21 23:10");
            view.ShowLink(null, null);
            view.ShowDevices([FakeRows()[1]]);
            view.ShowStatus(TrayState.Waiting, null, usb: false, Strings.Get("Status_Next_Open"), last);
            Both("waiting");
            view.ShowDevices([]);
            view.ShowRecent([]);
            view.ShowStatus(TrayState.Waiting, null, usb: false, Strings.Get("Status_Next_Pair"));
            Both("first");
            view.ShowStatus(TrayState.Problem, null, usb: false, null, last);
            view.ShowBanner(Strings.Format("Problem_Port", 47900), BannerKind.Problem, Strings.Get("Banner_OpenSettings"), () => { });
            view.ShowPanic(false, "Ctrl+Alt+P", hotKeyFailed: true);
            Both("problem");
            view.ShowBanner(Strings.Get("Banner_Panic"), BannerKind.Stopped, Strings.Get("Banner_Resume"), () => { });
            view.ShowStatus(TrayState.Stopped, "Galaxy Tab S9 FE", usb: false);
            view.ShowLink(640, TimeSpan.FromSeconds(12));
            view.ShowPanic(true, "Ctrl+Alt+P", hotKeyFailed: false);
            view.ShowNavMarks(true, 12);
            view.ShowMonitorBadge(3);
            view.ShowRecent(samples);
            Both("stopped");
            foreach (var (name, w, h) in WindowSizes)
            {
                Shot(stage, w, h, P($"st-stopped-{name}"));
            }

            view.Refresh();
            view.ShowRecent(samples);
            foreach (var next in new[] { "Usb", "Adb", "Allow", "Pair", "Open" })
            {
                view.ShowStatus(TrayState.Waiting, null, usb: false, Strings.Get("Status_Next_" + next), last);
                Part(view.StatusCard, P($"part-next-{next}"));
            }

            view.StartPairing();
            view.ShowRemaining(TimeSpan.FromSeconds(83));
            view.ShowRequest(new PairingPrompt("dev-x", "dtab d-01J", "407193"), new TaskCompletionSource<bool>());
            Both("pairing");
            view.ShowResult(false);

            // 種類の記号と、実際に出る理由の文の全部。言い方・折り返し・豆腐を見る
            var columns = new WrapPanel { Margin = new Thickness(8) };
            foreach (var ops in AllKinds.Select(k => new RecentOp(0, DateTimeOffset.UnixEpoch, k, null, RecentOps.Ok, null, 1)).Chunk(18)
                .Concat(AllFailures.Select(f => new RecentOp(0, DateTimeOffset.UnixEpoch, f.Kind, null, f.Reason, f.Reason == Reasons.ExitCode ? 2 : null, 1)).Chunk(18)))
            {
                var rows = new Style(typeof(ContentPresenter));
                rows.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8, 5, 8, 5)));
                columns.Children.Add(new ItemsControl { Width = 440, ItemTemplate = view.RecentList.ItemTemplate, ItemContainerStyle = rows, ItemsSource = ops.Select(o => new RecentRow(o)).ToList() });
            }

            Shot(Backed(columns), 1800, null, P("part-recent-all"));

            // 設定の控え: 戻した後・戻せなかった時・空・確かめの重ね(低い窓でも)
            ShowSettings(view);
            view.ShowBackups([]);
            Shot(stage, 1024, null, P("backup-none"));
            view.ShowBackups(BackupSamples());
            Layout(stage);
            Click(FindAll<Button>(view.BackupList).First());
            Shot(stage, 1024, 761, P("backup-ask"));
            Shot(stage, 704, 421, P("backup-ask-min"));
            view.CloseOverlay();

            // 監視の対象を消す確かめ(タイルとボタンの数)と、編集の重ね
            view.ShowSection(MainView.MonitorSection);
            Await(host.ApplySettingsAsync(host.Settings with { Panel = host.Settings.Panel with { Pages = [host.Settings.Panel.Pages[0] with { Buttons = [.. host.Settings.Panel.Pages[0].Buttons.Select(b => b with { Live = "monitor:m-ssh" })] }] } }));
            view.MonitorPage.ShowStatuses(SampleStatuses());
            view.MonitorPage.Select("m-ssh");
            Click(view.MonitorPage.DeleteButton);
            Shot(stage, 1024, 761, P("monitor-delete"));
            Shot(stage, 704, 421, P("monitor-delete-min"));
            view.CloseOverlay();

            // 確かめの重ねの長い事実(スクリプトの場所と引数): 低い窓では表の中だけが流れる
            view.Ask(new Confirmation(Glyphs.Warning, Strings.Get("Import_Title"), Strings.Get("Backup_Body"), Strings.Get("Backup_Ok"), _ => { },
                [.. Enumerable.Range(1, 4).Select(k => new Fact($"{k}", string.Concat(Enumerable.Repeat(@"C:\long\path\", 9))))], Strings.Get("Backup_ScriptNote")));
            Shot(stage, 704, 421, P("confirm-facts-min"));
            view.CloseOverlay();
            view.MonitorPage.OpenDialog("m-ssh");
            Shot(stage, 704, 421, P("monitor-dialog-min"));
            view.MonitorPage.ThresholdBox.Text = "x";
            view.MonitorPage.SaveDialog();
            Shot(stage, 704, 421, P("monitor-dialog-min-error"));
            Shot(stage, 1024, 761, P("monitor-dialog"));
            view.MonitorPage.CloseDialog();
        });
    }

    /// <summary>設定の画面を開き、控えの一覧(別のスレッドで読む)が来るのを待つ。</summary>
    private static void ShowSettings(MainView view)
    {
        view.ShowSection(MainView.StatusSection);
        view.BackupList.ItemsSource = null;
        view.ShowSection(MainView.SettingsSection);
        Check(WaitFor(() => view.BackupList.ItemsSource is not null), "控えの一覧が出る");
    }
}
