// App の窓を出さない確かめ: STA で App.InitializeComponent を通し(OnStartup が本物の部品と窓を作らないこと)、AppHost を偽物で作り、MainView と MainWindow を作って描き直す。
// ふだんの組は Show も EnsureHandle も呼ばない(OS の窓はできない)。窓が要る --window・--press・--soak は、利用者に見えない別のデスクトップに開く(WindowChecks.cs)。トレイは作らず、本物のレジストリ・adb・ホットキー・音に触らない。待ち受けは 127.0.0.1 の空いているポートだけ。
// データは一時フォルダ(DESKSLATE_DATA_DIR)。日本語と英語の 2 周で画面を作る。失敗が 1 つでもあれば終了コード 1。TabSpan の Smoke の形を写した。
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskSlate.App;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    /// <param name="args">"en-US" などを渡すと、その UI の言語の OS として動かす(英語の OS で画面の定義を読めるかの確かめ)。"part=1"〜"part=5" を足すと、その組だけ(別々のプロセスで同時に回せる)。</param>
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Motion.Off = true; // 動きの途中(Opacity 0 など)を確かめや写真に写さない
        MainView.ReadAddresses = () => ["192.168.1.10"]; // 本物を読むと、写真に家の中のアドレスが写る
        var part = args.FirstOrDefault(a => a.StartsWith("part=", StringComparison.Ordinal));
        args = [.. args.Where(a => a != part)];
        // --shots <フォルダ>: 確かめの代わりに、窓を出さずに画面の写真(PNG)を書く(Shots.cs)
        var shotsDir = args.Length >= 2 && args[0] == "--shots" ? Path.GetFullPath(args[1]) : null;
        if (shotsDir is null && args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal))
        {
            var ui = CultureInfo.GetCultureInfo(args[0]);
            CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = ui;
            Check(Strings.Resolve("auto", ui).Name == (ui.TwoLetterISOLanguageName == "ja" ? "ja" : "en"), $"auto の言語が OS の UI の言語({ui.Name})に合う");
        }

        var dir = Path.Combine(Path.GetTempPath(), "deskslate-smoke-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir);

        // 投げっぱなしの Task(_ = XAsync())が黙って失敗したら、確かめの失敗にする(消えた Task の失敗は GC の時に分かる)
        var unseen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        TaskScheduler.UnobservedTaskException += (_, x) => unseen.Enqueue("誰も見ていない Task の失敗: " + Loops.Describe(x.Exception));

        // --real-start: 本番と同じく Platform の本物を既定で作る道を、窓を出さずに 3 秒回す(Smoke はいつも偽を渡すので、ここだけが本物の組み立てを通る)。
        // 偽にするのは自動起動・adb・ホットキーだけ。ポートは 47951(127.0.0.1)、USB は切る。何も実行しない(端末がつながらないので押下が来ない)
        if (args is ["--real-start"])
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "port": 47951, "usbEnabled": false }""");
            var real = new AppHost(runKey: new FakeRunKey(), adbRunner: new FakeAdb(), registerHotKey: (_, _) => null);
            Thread.Sleep(3000);
            real.RefreshMixer(); // 本物の音のデバイスを読むだけ
            real.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Directory.Delete(dir, recursive: true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Console.WriteLine(unseen.IsEmpty ? "REAL START OK" : "REAL START FAILED " + string.Join(" | ", unseen));
            return unseen.IsEmpty ? 0 : 1;
        }


        // 本番の操作は Dispatcher の中から来る。外から呼ぶ確かめと写真でも、await の続きを画面のスレッドへ戻す(トレイの部品を通らない組では、誰も入れてくれない)
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            if (args is ["--window"])
            {
                OnHiddenDesktop(CheckWindow);
            }
            else if (args is ["--press", var turn])
            {
                var (at, of) = (int.Parse(turn.Split('/')[0], CultureInfo.InvariantCulture), int.Parse(turn.Split('/')[1], CultureInfo.InvariantCulture));
                OnHiddenDesktop(p => CheckPress(p, at, of));
            }
            else if (args is ["--soak", var time])
            {
                OnHiddenDesktop(p => CheckSoak(p, int.Parse(time, CultureInfo.InvariantCulture)));
            }
            else if (shotsDir is null)
            {
                Run(part is null ? null : int.Parse(part[5..], CultureInfo.InvariantCulture));
            }
            else if (args.ElementAtOrDefault(2) == "readme")
            {
                ReadmeShot(shotsDir, args[3]);
            }
            else
            {
                RunShots(shotsDir, args.ElementAtOrDefault(2));
            }
        }
#pragma warning disable CA1031 // 確かめの途中の例外は失敗として数えて出す
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Failures.Add("例外: " + ex);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // ログが開いたままなど。一時フォルダなので残してよい
            }
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Failures.AddRange(unseen);
        foreach (var f in Failures)
        {
            Console.WriteLine("FAIL " + f);
        }

        if (shotsDir is not null)
        {
            Console.WriteLine(Failures.Count == 0 ? $"SHOTS OK ({_passed} files in {shotsDir})" : "SHOTS FAILED");
            return Failures.Count == 0 ? 0 : 1;
        }

        Console.WriteLine(Failures.Count == 0 ? $"SMOKE OK ({_passed} checks)" : $"SMOKE FAILED ({Failures.Count} of {_passed + Failures.Count})");
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        if (ok)
        {
            _passed++;
        }
        else
        {
            Failures.Add(what);
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static bool WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            Thread.Sleep(25);
            Pump();
        }

        return condition();
    }

    /// <summary>UI のスレッドを止めずに Task を待つ(AppHost は UI のスレッドへ戻ってくる)。</summary>
    private static void Await(Task task, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        Check(WaitFor(() => task.IsCompleted) && task.IsCompletedSuccessfully, $"Task が 5 秒以内に終わる({Path.GetFileName(file)}:{line} {task.Status} {task.Exception?.InnerException?.GetType().Name})");

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static void Run(int? part)
    {
        var app = new App();
        app.InitializeComponent(); // 飛ばさない(画面の定義と Theme.xaml の読み込みを通す)
        var cultureBefore = Strings.Culture;
        Pump();
        Check(app.MainWindow is null && app.Windows.Count == 0 && Strings.Culture == cultureBefore, "Smoke では App.OnStartup が本物の部品と窓を作らない");

        // 組どうしは何も分け合わない(どれも自分の AppHost を作る)。時間がそろうように分けてある
        var paths = DataPaths.Resolve();
        Action<DataPaths>[] parts =
        [
            CheckShared,
            p =>
            {
                CheckBroken(p);
                CheckUsbAfterResume(p);
                CheckSoundsWired(p);
                CheckObs(p);
                CheckTemplates(p);
                CheckBalance(p);
                CheckEditor(p);
                CheckStatus(p);
            },
            CheckRecovery,
            CheckMixerDesk,
            CheckEditorHands,
        ];
        foreach (var run in part is { } n ? parts[(n - 1)..n] : parts)
        {
            Strings.UseLanguage("ja");
            run(paths);
        }
    }

    /// <summary>1 つの AppHost と画面で続けて見る物。</summary>
    private static void CheckShared(DataPaths paths)
    {
        CheckStrings();
        Check(App.ShowsWindow([]) && !App.ShowsWindow([StartupRegistration.TrayArgument]), "自動起動の --tray では窓を出さない");
        File.WriteAllText(paths.Settings, $$"""{ "schemaVersion": 1, "port": {{FreePort()}} }""");
        var runKey = new FakeRunKey();
        var adb = new FakeAdb();
        var hotKeys = new FakeHotKeys();
        var fakes = new Fakes();
        var host = NewHost(fakes, runKey, adb, hotKeys);
        try
        {
            CheckHost(host, paths, runKey, hotKeys);
            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                CheckView(host, lang);
            }

            Strings.UseLanguage("ja");
            var view = new MainView();
            view.Attach(host);
            CheckPanel(host, view, fakes, Path.GetDirectoryName(paths.Settings)!);
            CheckSafety(host, view, fakes);
            CheckA11y(host, view);
            CheckMixer(host, view, fakes);
            CheckPresets(host, view, fakes);
            CheckPictures();
            CheckQuickApply(host, view, fakes);
            CheckPresetAction(host, view, fakes);
            CheckScanPad(host, view);
            CheckNotice(host);
            CheckP67Host(host, fakes);
            CheckExt(host, view, fakes);
            CheckDashboard(host, view, fakes);
            CheckDashEditor(host, view, fakes);
            CheckWeather(host, view, fakes);
            CheckMonitors(host, view);
            CheckMonitorNotices(host);
            CheckActions(host, view, fakes, Path.GetDirectoryName(paths.Settings)!);
            CheckHold(host, view);
            CheckHeadline(host, view, fakes);
            view.Detach();
        }
        finally
        {
            Strings.UseLanguage("ja");
            var closing = host.DisposeAsync().AsTask();
            Check(closing.Wait(TimeSpan.FromSeconds(30)), "AppHost を 30 秒以内に閉じる");
        }

        Check(fakes.Resume.Live == 0, "閉じたら復帰の知らせを外す");

        Check(adb.Calls.All(c => c.Length == 1 && c[0] == "version"), "adb には version だけを(偽物に)頼む: " + string.Join(" | ", adb.Calls.Select(c => string.Join(' ', c))));
        Check(hotKeys.Live == 0, "閉じたらホットキーを外す");
        Check(fakes.Audio.Sets.Count == 0 && fakes.Clipboard.Writes == 0, "音量とクリップボードには(偽にも)書かない");
    }

    /// <summary>壊れた設定は非常停止を入れて始め、解いたら壊れていた知らせも消す(依頼者の判断 2026-11-26)。</summary>
    private static void CheckBroken(DataPaths paths)
    {
        File.WriteAllText(paths.Settings, "{ 壊れている");
        var broken = NewHost(new Fakes(), new FakeRunKey(), new FakeAdb(), new FakeHotKeys());
        try
        {
            Check(broken.Settings.Panic && broken.SettingsBroken, "壊れた設定は非常停止を入れて始める");
            broken.SetPanicAsync(false).GetAwaiter().GetResult();
            Check(!broken.Settings.Panic && !broken.SettingsBroken, "非常停止を解くと、壊れていた知らせも消える");
        }
        finally
        {
            Check(broken.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "壊れた設定の AppHost を 30 秒以内に閉じる");
        }
    }

    /// <summary>スリープから戻ったら、USB の端末に reverse をすぐ張り直す(眠っている間に端末側の待ち受けが黙って消える。2026-12-22)。</summary>
    private static void CheckUsbAfterResume(DataPaths paths)
    {
        var adbFile = Path.Combine(Path.GetDirectoryName(paths.Settings)!, "adb.exe"); // 中身は空(実行は偽物が受ける)
        File.WriteAllText(adbFile, "");
        File.WriteAllText(paths.Settings, System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, port = FreePort(), adbPath = adbFile }));
        var usb = new FakeAdb { Working = true };
        var fakes = new Fakes();
        var host = NewHost(fakes, new FakeRunKey(), usb, new FakeHotKeys());
        try
        {
            Check(WaitFor(() => usb.Reverses == 1), "USB の端末を見つけたら reverse を張る");
            fakes.Resume.Fire();
            Check(WaitFor(() => usb.Reverses == 2), "復帰したらすぐ張り直す");
        }
        finally
        {
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "USB の確かめの AppHost を 30 秒以内に閉じる");
        }
    }

    private static void CheckStrings()
    {
        var ja = Strings.SetOf(CultureInfo.GetCultureInfo("ja"))!.Cast<System.Collections.DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        var en = Strings.SetOf(CultureInfo.GetCultureInfo("en"))?.Cast<System.Collections.DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        Check(en is not null, "英語の Satellite(en\\DeskSlate.App.resources.dll)を読める");
        if (en is null)
        {
            return;
        }

        var onlyJa = ja.Keys.Except(en.Keys).ToList();
        var onlyEn = en.Keys.Except(ja.Keys).ToList();
        Check(onlyJa.Count == 0 && onlyEn.Count == 0, $"ja と en のキーがそろう(ja だけ: {string.Join(",", onlyJa)} / en だけ: {string.Join(",", onlyEn)})");
        Check(ja.Values.Concat(en.Values).All(v => v.Length > 0), "空の文言が無い");
        Check(en.Values.All(v => !v.Any(c => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿') || v == "日本語"), "英語の文言に日本語が混ざらない");
        Check(ja.Values.Concat(en.Values).All(v => !v.EnumerateRunes().Any(r => r.Value >= 0x1F000)), "絵文字を使わない");
        Strings.UseLanguage("en");
        Check(Strings.Get("Main_State") == "Status:", "UseLanguage(en) で英語を引く");
        Strings.UseLanguage("ja");
        Check(Strings.Get("Main_State") == "状態:", "UseLanguage(ja) で日本語を引く");
        Check(Strings.Resolve("auto", CultureInfo.GetCultureInfo("ja-JP")).Name == "ja" && Strings.Resolve("auto", CultureInfo.GetCultureInfo("de-DE")).Name == "en", "auto は OS の UI の言語で決める");

        Check(Tray.TipOf(TrayState.Waiting, null) == "DeskSlate: 待機中" && Tray.TipOf(TrayState.Stopped, null) == "DeskSlate: 操作を止めています"
            && Tray.TipOf(TrayState.Connected, "Tab").Contains("Tab", StringComparison.Ordinal) && Tray.TipOf(TrayState.Problem, null) == "DeskSlate: 問題があります",
            "トレイのツールチップが 4 つの状態で違う");
        Check(Tray.TipOf(TrayState.Connected, new string('x', 100)).Length == 63, "ツールチップは 63 文字に切る");
        using (var menu = new TrayMenu(() => { }, _ => { }, () => { }))
        {
            menu.Show(TrayState.Connected, "Tab", panic: false);
            Check(menu.StatusText == "接続中 - Tab" && menu.Strip.Renderer is TrayMenuRenderer && !menu.Strip.IsHandleCreated,
                $"トレイのメニューの上に今の状態、暗い配色(ハンドルは作らない): {menu.StatusText}");
        }
    }

    private static void CheckHost(AppHost host, DataPaths paths, FakeRunKey runKey, FakeHotKeys hotKeys)
    {
        Check(!host.PortUnavailable && host.State == TrayState.Waiting, $"127.0.0.1 で待ち受けて待機中({host.State})");
        Check(hotKeys.Registered.LastOrDefault() == "Ctrl+Alt+P" && !host.HotKeyFailed, "起動で非常停止のホットキー(既定 Ctrl+Alt+P)を偽物に登録する");
        Check(WaitFor(() => host.AdbMissing), "偽の adb の version が通らないと「adb が見つからない」");

        var store = new SettingsStore(paths.Settings, SystemClock.Instance);
        Await(host.SetPanicAsync(true));
        Check(host.State == TrayState.Stopped && store.Load().Settings.Panic, "非常停止を入れると「操作を止めている」になり、settings.json に残る");
        hotKeys.Press();
        Check(WaitFor(() => !host.Settings.Panic), "ホットキーで非常停止を解く");

        Await(host.ApplySettingsAsync(host.Settings with { Features = DeskHub.Toggle(host.Settings.Features, "mixer")! }));
        Check(!store.Load().Settings.Features.Mixer, "機能のオフが保存される");
        Await(host.ApplySettingsAsync(host.Settings with { StartWithWindows = true }));
        Check(runKey.Value == StartupRegistration.CommandFor(Environment.ProcessPath!), "FR-34 startWithWindows を真にすると Run に書く(偽物)");
        Await(host.ApplySettingsAsync(host.Settings with { StartWithWindows = false }));
        Check(runKey.Value is null, "FR-34 偽にすると消す");
        Await(host.ApplySettingsAsync(host.Settings with { PanicHotkey = "Ctrl+Shift+F9" }));
        Check(hotKeys.Registered.Last() == "Ctrl+Shift+F9" && hotKeys.Live == 1 && !host.HotKeyFailed, "ホットキーを変えると前のを外して登録し直す");
        hotKeys.FailNext = true;
        Await(host.ApplySettingsAsync(host.Settings with { PanicHotkey = "Ctrl+Alt+Q" }));
        Check(host.HotKeyFailed && hotKeys.Live == 0, "登録できなければ HotKeyFailed(画面に出す)");
        Await(host.ApplySettingsAsync(host.Settings with { PanicHotkey = "Ctrl+Alt+P" }));
    }

    private static void CheckView(AppHost host, string lang)
    {
        var view = new MainView();
        view.Attach(host);
        Pump();
        Check(view.StateText.Text == (lang == "ja" ? "待機中" : "Waiting"), $"[{lang}] 状態の文: {view.StateText.Text}");
        Check(view.LampWaiting.Visibility == Visibility.Visible && view.LampConnected.Visibility != Visibility.Visible, $"[{lang}] 待機中の灯は消えた輪");
        Check(view.RouteChip.Visibility != Visibility.Visible && view.DisconnectButton.Visibility != Visibility.Visible, $"[{lang}] つないでいない間は経路と切断を出さない");
        Check(view.EmptyDevices.Visibility == Visibility.Visible, $"[{lang}] 端末が無いと空の絵と案内");
        Check(string.Join("+", (string[])view.PanicKeys.ItemsSource) == host.Settings.PanicHotkey && view.PanicHotKeyBefore.Text.Length > 0
            && !view.PanicHotKeyBefore.Text.Contains("{0}", StringComparison.Ordinal) && !view.PanicHotKeyAfter.Text.Contains("{0}", StringComparison.Ordinal),
            $"[{lang}] ホットキーは文の {{0}} の所に鍵帽で: {view.PanicHotKeyBefore.Text} [..] {view.PanicHotKeyAfter.Text}");
        Check(view.SafetyPage.HotkeyPreview.Items.Count == 3, $"[{lang}] 『安全』のホットキーの欄の横に鍵帽 3 つ");
        view.SafetyPage.HotkeyBox.Text = "Ctrl+Nope";
        Check(view.SafetyPage.HotkeyPreview.ItemsSource is null, $"[{lang}] 形の違うホットキーは鍵帽を出さない");
        view.SafetyPage.HotkeyBox.Text = host.Settings.PanicHotkey;
        Check(view.FooterText.Text.Contains(host.Settings.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal), $"[{lang}] 下の帯にポート: {view.FooterText.Text}");
        Check(view.Banner.Visibility == Visibility.Visible && view.BannerText.Text == Strings.Get("Note_AdbMissing"), $"[{lang}] adb が無いと帯に案内: {view.BannerText.Text}");
        UIElement[] pages = [view.StatusPage, view.PanelPage, view.MixerPage, view.DashboardPage, view.MonitorPage, view.ScanPadPage, view.SafetyPage, view.SettingsPage];
        Check(view.NavList.Items.Count == 8 && view.Pages.SequenceEqual(pages),
            $"[{lang}] 左の一覧は 状態・パネル・ミキサー・ダッシュボード・監視・読み取りとパッド・安全・設定 の 8 つ(画面設計書 §1 の順)");
        foreach (var i in new[] { MainView.PanelSection, MainView.MixerSection, MainView.DashboardSection, MainView.MonitorSection, MainView.ScanPadSection, MainView.SafetySection,
            MainView.SettingsSection, MainView.StatusSection })
        {
            view.ShowSection(i);
            Check(pages.Count(p => p.Visibility == Visibility.Visible) == 1 && pages[i].Visibility == Visibility.Visible, $"[{lang}] 左の一覧で中身が 1 つだけ出る({i})");
        }

        Check(view.PanicButton.Content as string == Strings.Get("Panic_Stop"), $"[{lang}] 非常停止のボタン");
        var checks = view.FeatureList.Children.OfType<CheckBox>().ToList();
        Check(checks.Count == 5 && checks.All(c => c.IsChecked == DeskHub.IsOn(host.Settings.Features, (string)c.Tag)), $"[{lang}] 機能のスイッチが設定と同じ");
        Check(view.PortBox.Text == host.Settings.Port.ToString(CultureInfo.InvariantCulture) && view.SafetyPage.HotkeyBox.Text == host.Settings.PanicHotkey, $"[{lang}] 設定の欄に今の値");

        Await(host.SetPanicAsync(true));
        view.Refresh();
        Check(view.StateText.Text == Strings.Get("State_Stopped") && view.PanicButton.Content as string == Strings.Get("Panic_Resume"), $"[{lang}] 非常停止の間の表示");
        Check(view.PanicButton.IsChecked == true && view.PanicBand.Visibility == Visibility.Visible && view.LampStopped.Visibility == Visibility.Visible,
            $"[{lang}] 止めている間はきのこが沈み、斜線の帯と赤い四角の灯");
        Await(host.SetPanicAsync(false));
        view.Refresh();
        Check(view.PanicButton.IsChecked == false && view.PanicBand.Visibility != Visibility.Visible, $"[{lang}] 再開すると帯が消える");
        Check(!MainView.TryRange("1023", 1024, 65535, out _) && MainView.TryRange(" 65535 ", 1024, 65535, out var p) && p == 65535 && !MainView.TryRange("abc", 1024, 65535, out _),
            "範囲の外・数字でない物は保存しない");

        // 状態ごとの灯は 1 つだけ出る(形でも分かれる)
        var lamps = new FrameworkElement[] { view.LampWaiting, view.LampConnected, view.LampStopped, view.LampProblem };
        foreach (var s in Enum.GetValues<TrayState>())
        {
            view.ShowStatus(s, s == TrayState.Connected ? "dtab" : null, usb: true);
            Check(lamps.Count(l => l.Visibility == Visibility.Visible) == 1 && lamps[s switch { TrayState.Waiting => 0, TrayState.Connected => 1, TrayState.Stopped => 2, _ => 3 }].Visibility == Visibility.Visible,
                $"[{lang}] {s} の灯");
        }

        Check(view.RouteText.Text == "USB" && view.RouteChip.Visibility != Visibility.Visible, $"[{lang}] 経路の札は接続中だけ");
        view.ShowStatus(TrayState.Connected, "dtab", usb: false);
        Check(view.RouteText.Text == "LAN" && view.RouteGlyph.Text == Glyphs.Lan && view.RouteChip.Visibility == Visibility.Visible && view.DisconnectButton.Visibility == Visibility.Visible,
            $"[{lang}] LAN の接続は LAN の札と切断");

        // ペアリング: 輪の弧と、要求の 6 桁の升(3 桁ずつ)
        Check(MainView.Arc(1) is EllipseGeometry && MainView.Arc(0.5).Bounds.Width is > 25 and < 27 && MainView.Arc(0.25).Bounds.Height is > 25 and < 27,
            "残り時間の輪の弧(全部・半分・4 分の 1)");
        view.StartPairing();
        Check(view.PairPanel.Visibility == Visibility.Visible && view.PairRing.Visibility == Visibility.Visible && view.PairLeftText.Text is "2:00" or "1:59"
            && view.EmptyDevices.Visibility != Visibility.Visible, $"[{lang}] 端末を追加で輪と残り: {view.PairLeftText.Text}");
        var decision = new TaskCompletionSource<bool>();
        view.ShowRequest(new PairingPrompt("dev-x", "dtab", "407193"), decision);
        Check(string.Concat((string[])view.CodeCells.ItemsSource) == "407 193" && view.ApproveButton is { IsEnabled: false, IsDefault: false },
            $"[{lang}] 6 桁の升(3 + 3)、許可は 1 秒押せず Enter にも付けない");
        view.ShowResult(false);
        Check(decision.Task.IsCompleted is false && view.PairGlyph.Text == Glyphs.Cancel && view.AddDeviceButton.Visibility == Visibility.Visible, $"[{lang}] 拒否の結果");
        view.ShowRemaining(TimeSpan.Zero);
        Check(view.PairText.Text == Strings.Get("Pair_TimedOut"), $"[{lang}] 時間切れ");

        view.ShowFooter(false, "x");
        Check(view.FooterLamp.Fill is null && view.FooterLamp.Stroke is not null, $"[{lang}] 待ち受けられないと下の帯の灯は消えた輪");

        // 動き: 1 回だけ本当に走らせて例外が出ないこと(Windows の設定で切れていれば何もしない)
        Motion.Off = false;
        Motion.Pulse(view.StateLamp);
        Motion.Appear(view.PairPanel);
        view.ShowSection(0);
        view.Measure(new Size(1200, 800));
        view.Arrange(new Rect(0, 0, 1200, 800));
        view.UpdateLayout();
        view.ShowSection(3);
        var row = (ListBoxItem)view.NavList.SelectedItem;
        var mark = (row.Template.FindName("Bar", row) as UIElement)?.RenderTransform as TranslateTransform;
        var sw = new CheckBox { IsChecked = true };
        sw.BeginInit(); // 画面に載せていない物にも、テーマの見た目を付ける
        sw.EndInit();
        sw.Measure(new Size(100, 40));
        Motion.Flip(sw);
        var knob = (sw.Template.FindName("Knob", sw) as UIElement)?.RenderTransform as TranslateTransform;
        Check(!SystemParameters.ClientAreaAnimation || (mark is { HasAnimatedProperties: true } && knob is { HasAnimatedProperties: true }), $"[{lang}] 画面を替えると左の印が、スイッチを押すとつまみが、前の所から滑る: {mark?.Y} {knob?.X}");

        // 押した時の動きは、Click を受けた画面が値を戻した後で決める(確かめを出すスイッチは、押してもまだオフのまま)
        TranslateTransform? Pressed(bool refuse)
        {
            var box = new ClickCheckBox();
            box.BeginInit();
            box.EndInit();
            box.Measure(new Size(100, 40));
            box.Click += (_, _) => box.IsChecked = !refuse && box.IsChecked == true;
            typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, null);
            return (box.Template.FindName("Knob", box) as UIElement)?.RenderTransform as TranslateTransform;
        }

        Check(!SystemParameters.ClientAreaAnimation || Pressed(refuse: false) is { HasAnimatedProperties: true }, $"[{lang}] スイッチを押すと、つまみが滑る");
        Check(Pressed(refuse: true) is not { HasAnimatedProperties: true }, $"[{lang}] 確かめを出してオフのままのスイッチでは、つまみは動かない");
        Pump();
        view.ShowSection(0);
        Motion.Off = true;
        Check(true, $"[{lang}] 動き(Pulse・Appear)が例外を出さない(ClientAreaAnimation = {SystemParameters.ClientAreaAnimation})");

        view.Detach();

        // メインの窓の定義(MainWindow.xaml と DeskSlateWindow の型)も読む。Show も EnsureHandle も呼ばないので、OS の窓はできない
        var main = new MainWindow(host);
        var closed = false;
        main.Closed += (_, _) => closed = true;
        Check(new WindowInteropHelper(main).Handle == IntPtr.Zero, $"[{lang}] MainWindow を作っても OS の窓はできていない");
        Check(main.Title == "DeskSlate" && main.Background is System.Windows.Media.SolidColorBrush { Color: { R: 0x0F, G: 0x17, B: 0x20 } }, $"[{lang}] メインの題と地の色(Theme.xaml の Bg)");
        Check(main.View.StateText.Text.Length > 0, $"[{lang}] メインの窓の中の MainView が描かれている");
        main.Close();
        Pump();
        Check(!closed, $"[{lang}] × ではトレイにしまう(閉じない)");
        main.AllowClose = true;
        main.Close();
        Pump();
        Check(closed && new WindowInteropHelper(main).Handle == IntPtr.Zero, $"[{lang}] 終了のときは閉じる(窓は最後までできない)");
    }

    private sealed class FakeRunKey : IRunKey
    {
        public string? Value { get; private set; }

        /// <summary>真なら、会社の決まりなどで書けないレジストリのふりをする。</summary>
        public bool Locked { get; set; }

        public string? Get() => Value;

        public void Set(string command) => Value = Locked ? throw new UnauthorizedAccessException("書けない(偽)") : command;

        public void Delete() => Value = null;
    }

    private sealed class FakeAdb : IAdbRunner
    {
        public List<string[]> Calls { get; } = [];

        /// <summary>真なら、端末が 1 台つながっている adb のふりをする。</summary>
        public bool Working { get; set; }

        public int Reverses
        {
            get
            {
                lock (Calls)
                {
                    return Calls.Count(c => c.Length == 5 && c[2] == "reverse" && c[3] != "--remove");
                }
            }
        }

        public Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct)
        {
            lock (Calls)
            {
                Calls.Add([.. args]);
            }

            return Task.FromResult(Working
                ? new AdbResult(0, args[0] == "devices" ? "List of devices attached\nFAKE1\tdevice\n" : "")
                : new AdbResult(1, "")); // version が通らない = 使えない
        }
    }

    private sealed class FakeHotKeys
    {
        private Action? _pressed;

        public List<string> Registered { get; } = [];

        public int Live { get; private set; }

        public bool FailNext { get; set; }

        public void Press() => _pressed?.Invoke();

        public IDisposable? Register(string text, Action pressed)
        {
            Registered.Add(text);
            if (FailNext)
            {
                FailNext = false;
                return null;
            }

            Live++;
            _pressed = pressed;
            return new Releaser(this);
        }

        private sealed class Releaser(FakeHotKeys owner) : IDisposable
        {
            private bool _done;

            public void Dispose()
            {
                if (!_done)
                {
                    _done = true;
                    owner.Live--;
                }
            }
        }
    }
}
