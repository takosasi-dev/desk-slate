// 本物の窓でしか通らない所の確かめ(--window): 利用者の画面とは別の「見えないデスクトップ」(CreateDesktop)のスレッドで窓を開く。
// 入力を受けているデスクトップには何も出ず、フォーカスも奪わない(作れなければ、何も開かずに失敗にする)。キーは自分の窓へ直に渡す(注入しない)。
// 見る物: 起動画面、開く大きさ、しまう・最大化・覚えた大きさ、全部の画面と選びの一覧、Tab の回り、Esc と Ctrl+1〜8、見えている間だけ動く物、思わぬ例外の後も使えるか。
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void OnHiddenDesktop(Action<DataPaths> run)
    {
        var desk = Native.CreateDesktopW("DeskSlateSmoke-" + Guid.NewGuid().ToString("N")[..8], 0, 0, 0, 0x10000000 /* GENERIC_ALL */, 0);
        if (desk == 0)
        {
            Check(false, $"見えないデスクトップを作れない({Marshal.GetLastPInvokeError()})");
            return;
        }

        var thread = new Thread(() =>
        {
            // 窓を 1 つも作らないうちに移る。移れなければ、利用者の画面に出てしまうので何もしない
            if (!Native.SetThreadDesktop(desk) || Native.GetThreadDesktop(Native.GetCurrentThreadId()) != desk)
            {
                Check(false, "見えないデスクトップへ移れない");
                return;
            }

            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                run(DataPaths.Resolve());
            }
#pragma warning disable CA1031 // 確かめの途中の例外は失敗として数えて出す
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Failures.Add("例外: " + ex);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Native.CloseDesktop(desk);
    }

    private static void CheckWindow(DataPaths paths)
    {
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Pump();
        var faults = new List<string>();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        PresentationTraceSources.DataBindingSource.Listeners.Add(new Catch(faults));

        var dir = Path.GetDirectoryName(paths.Settings)!;
        foreach (var lang in new[] { "ja", "en" })
        {
            Strings.UseLanguage(lang);
            File.Delete(Path.Combine(dir, "window.json"));
            File.WriteAllText(paths.Settings, SettingsStore.Serialize(new Settings { Port = FreePort(), Panel = SamplePanel(dir), Dashboard = WithApps(SampleDashboard()), Monitors = [SshMonitor, BotMonitor], AllowKeyActions = true, AllowScriptActions = true }));
            var host = NewHost(new Fakes(), adb: new FakeAdb { Working = true });
            try
            {
                CheckOpenAndKeep(host, lang);
                CheckEverySection(host, lang);
            }
            finally
            {
                host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
            }

            Check(faults.Count == 0, $"[{lang}] 窓: 画面の値の結び付けに誤りが無い: {string.Join(" / ", faults.Distinct().Take(5))}");
            faults.Clear();
        }

        CheckTrouble(app, paths);
    }

    /// <summary>
    /// 窓とトレイの処理の思わぬ例外。ログと知らせだけで済み、その後も使える:
    /// 起動画面が残らない、しまう途中なら窓が閉じたきりにならない(WPF は Closing から投げると本当に閉じる)、トレイなら WinForms の「.NET」の窓が出ない。
    /// </summary>
    private static void CheckTrouble(App app, DataPaths paths)
    {
        File.WriteAllText(paths.Settings, SettingsStore.Serialize(new Settings { Port = FreePort(), UsbEnabled = false }));
        var clock = new StoppedClock();
        var host = NewHost(new Fakes(), clock: clock);
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        host.Log.Written += lines.Enqueue;
        app.Guard(host);
        try
        {
            foreach (var where in new[] { "SourceInitialized", "IsVisibleChanged", "Loaded" })
            {
                var splash = new SplashScreen(typeof(App).Assembly, App.SplashResource);
                splash.Show(autoClose: false, topMost: false);
                var before = Splashes();
                var main = new MainWindow(host);
                app.EndSplash(splash, main);
                var throws = true;
                void Throw()
                {
                    if (throws)
                    {
                        throws = false;
                        throw new FormatException("起動の途中(偽)");
                    }
                }

                main.SourceInitialized += (_, _) => Later(where == "SourceInitialized", Throw);
                main.IsVisibleChanged += (_, _) => Later(where == "IsVisibleChanged", Throw);
                main.Loaded += (_, _) => Later(where == "Loaded", Throw);
                Dispatcher.CurrentDispatcher.BeginInvoke(main.ShowAndActivate);
                Pump();
                Check(!throws && Seen(lines), $"窓: 開く途中({where})の例外をログに残す: {string.Join(" | ", lines)}");
                Check((before, Splashes()) == (1, 0), $"窓: 開く途中({where})で失敗しても、起動画面は残らない: {before} → {Splashes()}");
                main.ShowAndActivate(); // トレイの「開く」
                Pump();
                Native.SetFocus(Handle(main));
                Press(main, Key.D3, ctrl: true);
                Check(Native.IsWindowVisible(Handle(main)) && main.View.MixerPage is { IsVisible: true, ActualHeight: > 100 }, $"窓: 開く途中({where})で失敗しても、次に開けて、キーも効く");
                main.AllowClose = true;
                main.Close();
                Pump();
                lines.Clear();
                clock.NowUs += 10_000_001;
            }

            foreach (var where in new[] { "欄を離れる", "しまう" })
            {
                var main = new MainWindow(host);
                main.ShowAndActivate();
                main.View.ShowSection(MainView.SettingsSection);
                Pump();
                main.View.PortBox.Focus();
                var throws = true;
                main.View.PortBox.LostKeyboardFocus += (_, _) => Later(throws && where == "欄を離れる", () => throw new FormatException("しまう途中(偽)"));
                main.IsVisibleChanged += (_, _) => Later(throws && where == "しまう", () => throw new FormatException("しまう途中(偽)"));
                Native.PostMessageW(Handle(main), 0x0010 /* WM_CLOSE */, 0, 0);
                Pump();
                Check(!main.IsVisible && Seen(lines), $"窓: × の途中({where})の例外をログに残し、窓はしまう: {main.IsVisible} {string.Join(" | ", lines)}");
                throws = false;
                main.ShowAndActivate();
                Pump();
                Check(main.IsVisible, $"窓: × の途中({where})で失敗しても、また開ける");
                main.AllowClose = true;
                main.Close();
                Pump();
                lines.Clear();
                clock.NowUs += 10_000_001;
            }

            // トレイのダブルクリックを、NotifyIcon の受け口の窓へ直に渡す(アイコンは出さない)
            using var tray = new Tray(() => throw new FormatException("トレイ(偽)"), _ => { }, () => { });
            const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var icon = typeof(Tray).GetField("_icon", Hidden)!.GetValue(tray)!;
            var inbox = (System.Windows.Forms.NativeWindow)icon.GetType().GetField("_window", Hidden)!.GetValue(icon)!;
            inbox.CreateHandle(new System.Windows.Forms.CreateParams());
            var dialogs = 0;
            var closer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Normal, (_, _) =>
            {
                foreach (var form in System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().ToList())
                {
                    dialogs++;
                    form.Close();
                }
            }, Dispatcher.CurrentDispatcher);
            Native.SendMessageW(inbox.Handle, 0x0400 + 1024 /* WM_TRAYMOUSEMESSAGE */, 0, 0x0203 /* WM_LBUTTONDBLCLK */);
            Pump();
            closer.Stop();
            inbox.DestroyHandle();
            Check(dialogs == 0 && Seen(lines), $"トレイの処理の例外も、窓を出さずにログに残して続ける: 窓 {dialogs} {string.Join(" | ", lines)}");
            Check(OnUserScreen() == 0, $"思わぬ例外の後も、利用者の画面には何も出ていない: {OnUserScreen()}");
        }
        finally
        {
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }

        static void Later(bool now, Action run)
        {
            if (now)
            {
                run();
            }
        }

        static bool Seen(IEnumerable<string> lines) => lines.Count(l => l.Contains("画面の処理で思わぬ例外: FormatException (", StringComparison.Ordinal)) == 1;
    }

    /// <summary>起動画面 → 開く → Esc でしまう → 大きさを変える → 最大化 → 閉じて開き直す。</summary>
    private static void CheckOpenAndKeep(AppHost host, string lang)
    {
        var splash = new SplashScreen(typeof(App).Assembly, App.SplashResource);
        splash.Show(autoClose: false, topMost: false);
        var main = new MainWindow(host);
        var drawn = false;
        main.ContentRendered += (_, _) =>
        {
            drawn = true;
            splash.Close(TimeSpan.Zero);
        };
        main.ShowAndActivate();
        Check(WaitFor(() => drawn) && main.IsVisible, $"[{lang}] 窓: 起動画面の後に開いて、描き終える");
        Check(OnUserScreen() == 0, $"[{lang}] 窓: 利用者の画面には何も出ていない: {OnUserScreen()}");
        var area = System.Windows.Forms.Screen.FromHandle(Handle(main)).WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(main);
        var want = MainWindow.Fit(new Rect(area.X / dpi.DpiScaleX, area.Y / dpi.DpiScaleY, area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY), MainWindow.First);
        Check(Near(new Rect(main.Left, main.Top, main.ActualWidth, main.ActualHeight), want), $"[{lang}] 窓: 初めては画面の真ん中に、決めた大きさで開く: {main.Left},{main.Top} {main.ActualWidth}×{main.ActualHeight}({want})");

        // Esc でしまい、同じ所へ出る
        (main.Left, main.Top, main.Width, main.Height) = (40, 30, 900, 620);
        Pump();
        Press(main, Key.Escape);
        Check(!main.IsVisible && MainWindow.Load(host.WindowFile) is { Width: 900, Height: 620, Maximized: false }, $"[{lang}] 窓: Esc でしまい、大きさを覚える: {main.IsVisible} {MainWindow.Load(host.WindowFile)}");
        main.ShowAndActivate();
        Check(main.IsVisible && Near(new Rect(main.Left, main.Top, main.ActualWidth, main.ActualHeight), new Rect(40, 30, 900, 620)), $"[{lang}] 窓: もう一度出すと、同じ所に同じ大きさ: {main.Left},{main.Top} {main.ActualWidth}×{main.ActualHeight}");
        Native.SetFocus(Handle(main)); // ふつうの画面では、前に出た時に OS が送る(見えないデスクトップには、ほかの窓が無くて来ない)
        Press(main, Key.D3, ctrl: true);
        Check(main.View.MixerPage.IsVisible, $"[{lang}] 窓: しまって出した後も、そのまま Ctrl+3 が効く");

        // 文字の欄の中の Esc は欄を離れるだけで、次の Ctrl+数字と Esc も届く
        main.View.ShowSection(MainView.SettingsSection);
        Pump();
        main.View.PortBox.Focus();
        Check(main.View.PortBox.IsKeyboardFocused, $"[{lang}] 窓: 欄にフォーカスが入る");
        Press(main, Key.Escape);
        Check(main.IsVisible && !main.View.PortBox.IsKeyboardFocused, $"[{lang}] 窓: 欄の中の Esc は、欄を離れるだけ");
        Press(main, Key.D3, ctrl: true);
        Check(main.View.MixerPage.IsVisible, $"[{lang}] 窓: 欄を離れた後も、Ctrl+3 でミキサーへ移れる");

        // 最大化・最小化・しまう
        main.WindowState = WindowState.Maximized;
        Pump();
        main.WindowState = WindowState.Minimized;
        Pump();
        Check(main.Maximized, $"[{lang}] 窓: 最小化の間も、最大化だった事を覚えている");
        main.ShowAndActivate();
        Pump();
        Check(main.WindowState == WindowState.Maximized, $"[{lang}] 窓: 最小化から出すと、最大化に戻る: {main.WindowState}");
        main.Close();
        Pump();
        Check(!main.IsVisible && MainWindow.Load(host.WindowFile) is { Width: 900, Height: 620, Maximized: true }, $"[{lang}] 窓: × でしまい、最大化と元の大きさを覚える: {MainWindow.Load(host.WindowFile)}");
        main.AllowClose = true;
        main.Close();
        Pump();

        var next = new MainWindow(host);
        next.ShowAndActivate();
        Pump();
        Check(next.WindowState == WindowState.Maximized && Near(new Size(next.RestoreBounds.Width, next.RestoreBounds.Height), new Size(900, 620)), $"[{lang}] 窓: 次に開くと最大化で、戻すと前の大きさ: {next.WindowState} {next.RestoreBounds}");
        next.WindowState = WindowState.Normal;
        next.AllowClose = true;
        next.Close();
        Pump();

        File.WriteAllText(host.WindowFile, "{ \"Width\": -5");
        var broken = new MainWindow(host);
        broken.ShowAndActivate();
        Pump();
        Check(Near(new Size(broken.ActualWidth, broken.ActualHeight), want.Size), $"[{lang}] 窓: 覚えが壊れていれば、初めての大きさ: {broken.ActualWidth}×{broken.ActualHeight}");
        broken.AllowClose = true;
        broken.Close();
        Pump();
    }

    /// <summary>全部の画面を 3 つの大きさで出し、選びの一覧を全部開き、Tab で一回りする。</summary>
    private static void CheckEverySection(AppHost host, string lang)
    {
        var main = new MainWindow(host);
        main.ShowAndActivate();
        var view = main.View;
        for (var i = 0; i < view.Pages.Length; i++)
        {
            Motion.Off = false;
            Press(main, Key.D1 + i, ctrl: true);
            Motion.Off = true;
            Check(!view.Pages[i].HasAnimatedProperties, $"[{lang}] 窓: Ctrl+{i + 1} では、画面を動かさずにすぐ出す");
            Check(view.Pages[i].IsVisible && view.Pages.Count(p => p.IsVisible) == 1, $"[{lang}] 窓: Ctrl+{i + 1} で {i + 1} 番目の画面だけが出る");
            foreach (var size in new[] { MainWindow.Least, MainWindow.First, new Size(1700, 1000) })
            {
                (main.Width, main.Height) = (size.Width, size.Height);
                Pump();
                Check(view.Pages[i] is FrameworkElement { ActualWidth: > 100, ActualHeight: > 100 }, $"[{lang}] 窓: {i + 1} 番目の画面が {size} で並ぶ");
            }

            foreach (var box in FindAll<ComboBox>(view.Pages[i]).Where(b => b.IsVisible && b.IsEnabled && b.Items.Count > 0))
            {
                box.Focus();
                box.IsDropDownOpen = true;
                Pump();
                var popup = (Popup?)box.Template.FindName("PART_Popup", box);
                Check(popup is { IsOpen: true, Child: FrameworkElement { ActualHeight: > 10 } }, $"[{lang}] 窓: {i + 1} 番目の画面の選びの一覧が開く: {box.Name}");
                Press(main, Key.Escape);
                Check(!box.IsDropDownOpen && main.IsVisible, $"[{lang}] 窓: 開いた一覧の Esc は、一覧だけを閉じる: {box.Name} 開 {box.IsDropDownOpen} 窓 {main.IsVisible}");
                if (!main.IsVisible)
                {
                    main.ShowAndActivate();
                }
            }

            var (stops, loops, lost) = TabRound(main);
            Check(loops && lost.Count == 0 && stops > 3, $"[{lang}] 窓: {i + 1} 番目の画面を Tab で一回りして戻る({stops} 個): {string.Join(" / ", lost.Take(4))}");
        }

        Check(OnUserScreen() == 0, $"[{lang}] 窓: 一覧を開いても、利用者の画面には何も出ていない: {OnUserScreen()}");

        // 見えている間だけ動く物: ミキサーの読み直し
        view.ShowSection(MainView.MixerSection);
        Pump();
        var live = view.MixerPage.Live;
        main.WindowState = WindowState.Minimized;
        Pump();
        var small = view.MixerPage.Live;
        main.ShowAndActivate();
        Pump();
        var back = view.MixerPage.Live;
        main.Hide();
        Pump();
        Check((live, small, back, view.MixerPage.Live) == (true, false, true, false), $"[{lang}] 窓: ミキサーは見えている間だけ読む(出す・最小化・戻す・しまう): {live} {small} {back} {view.MixerPage.Live}");
        main.AllowClose = true;
        main.Close();
        Pump();
    }

    /// <summary>左の一覧から Tab を送り続けて、同じ物に戻るまで(止まる物の数・戻れたか・見えない物や行き止まりや名前の無い物)。</summary>
    private static (int Stops, bool Loops, List<string> Lost) TabRound(MainWindow main)
    {
        var (seen, lost) = (new List<IInputElement>(), new List<string>());
        main.View.NavList.Focus();
        (main.View.NavList.ItemContainerGenerator.ContainerFromIndex(main.View.NavList.SelectedIndex) as ListBoxItem)?.Focus();
        for (var i = 0; i < 400; i++)
        {
            if (Keyboard.FocusedElement is not FrameworkElement at)
            {
                lost.Add($"{seen.Count} 個目の後で、フォーカスがどこにも無い({(seen.LastOrDefault() as FrameworkElement)?.Name})");
                return (seen.Count, false, lost);
            }

            if (seen.IndexOf(at) is var back and >= 0)
            {
                return (seen.Count, back == 0, back == 0 ? lost : [.. lost, $"{seen.Count} 個目の次が、頭でなく {back} 個目({at.GetType().Name} {at.Name})"]);
            }

            seen.Add(at);
            if (!at.IsVisible || at.ActualWidth < 1 || at.ActualHeight < 1)
            {
                lost.Add($"見えない物に止まる({at.GetType().Name} {at.Name})");
            }

            if (UIElementAutomationPeer.CreatePeerForElement(at)?.GetName() is not { Length: > 0 } name || name.Contains(" { ", StringComparison.Ordinal) || name.StartsWith("DeskSlate.", StringComparison.Ordinal))
            {
                lost.Add($"読み上げの名前が無い({at.GetType().Name} {at.Name})");
            }

            Press(main, Key.Tab);
        }

        return (seen.Count, false, [.. lost, "400 個まで戻らない"]);
    }

    /// <summary>キーを、窓の知らせとして自分の窓だけに渡す(OS への注入ではない)。修飾キーは、このスレッドのキーの表にだけ立てる。</summary>
    private static void Press(Window window, Key key, bool ctrl = false)
    {
        const int Down = 0x0100, Up = 0x0101, Control = 0x11, LeftControl = 0xA2;
        var table = new byte[256];
        table[Control] = table[LeftControl] = ctrl ? (byte)0x80 : (byte)0; // WPF は左右の別で見る
        Native.SetKeyboardState(table);
        var vk = KeyInterop.VirtualKeyFromKey(key);
        // 開いた一覧は別の窓なので、フォーカスを持つ窓へ
        var to = Native.GetFocus() is var focus and not 0 ? focus : Handle(window);
        Native.PostMessageW(to, Down, vk, 1);
        Native.PostMessageW(to, Up, vk, unchecked((nint)0xC0000001));
        Pump();
        table[Control] = table[LeftControl] = 0;
        Native.SetKeyboardState(table);
    }

    private static nint Handle(Window w) => new WindowInteropHelper(w).Handle;

    private static bool Near(Rect a, Rect b) => Near(a.Size, b.Size) && Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1;

    private static bool Near(Size a, Size b) => Math.Abs(a.Width - b.Width) <= 1 && Math.Abs(a.Height - b.Height) <= 1;

    /// <summary>利用者の画面(入力を受けているデスクトップ)に出ている、このプロセスの見える窓の数。いつも 0 のはず。</summary>
    private static int OnUserScreen()
    {
        var input = Native.OpenInputDesktop(0, false, 0x0041 /* READOBJECTS | ENUMERATE */);
        var count = input == 0 ? -1 : 0;
        if (input != 0)
        {
            Native.EnumDesktopWindows(input, (hwnd, _) =>
            {
                Native.GetWindowThreadProcessId(hwnd, out var pid);
                count += pid == Environment.ProcessId && Native.IsWindowVisible(hwnd) ? 1 : 0;
                return true;
            }, 0);
            Native.CloseDesktop(input);
        }

        return count;
    }

    /// <summary>この見えないデスクトップに出ている、このプロセスの起動画面の数。</summary>
    private static int Splashes()
    {
        var count = 0;
        Native.EnumDesktopWindows(Native.GetThreadDesktop(Native.GetCurrentThreadId()), (hwnd, _) =>
        {
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            var name = new char[40];
            count += pid == Environment.ProcessId && Native.IsWindowVisible(hwnd) && new string(name, 0, Native.GetClassNameW(hwnd, name, name.Length)).StartsWith("SplashScreen", StringComparison.Ordinal) ? 1 : 0;
            return true;
        }, 0);
        return count;
    }

    private sealed class Catch(List<string> into) : TraceListener
    {
        public override void Write(string? message)
        {
        }

        /// <summary>「親がまだ無い」は数えない: 一覧の行を作り直す途中で捨てた絵(メーターの拡大率)の分で、画面に残る物には出ない。</summary>
        public override void WriteLine(string? message)
        {
            if (message?.StartsWith("Cannot find governing FrameworkElement", StringComparison.Ordinal) != true)
            {
                into.Add(message ?? "");
            }
        }
    }

    private static class Native
    {
        public delegate bool EnumProc(nint hwnd, nint param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        public static extern nint CreateDesktopW(string name, nint device, nint mode, int flags, uint access, nint security);

        [DllImport("user32.dll")]
        public static extern bool SetThreadDesktop(nint desktop);

        [DllImport("user32.dll")]
        public static extern nint GetThreadDesktop(uint thread);

        [DllImport("user32.dll")]
        public static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

        [DllImport("user32.dll")]
        public static extern bool CloseDesktop(nint desktop);

        [DllImport("user32.dll")]
        public static extern bool EnumDesktopWindows(nint desktop, EnumProc proc, nint param);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(nint hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int GetClassNameW(nint hwnd, [Out] char[] name, int max);

        [DllImport("user32.dll")]
        public static extern nint GetFocus();

        [DllImport("user32.dll")]
        public static extern nint SetFocus(nint hwnd);

        [DllImport("user32.dll")]
        public static extern bool SetKeyboardState(byte[] keys);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern bool PostMessageW(nint hwnd, int message, nint wParam, nint lParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern nint SendMessageW(nint hwnd, int message, nint wParam, nint lParam);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();
    }
}
