// 出したまま・使い続けても重くならないかの確かめ(--soak <秒>。ふだんの検査では回さない)。見えないデスクトップに窓を開き、音量・音の柱・曲・ダッシュボードの値を動かしたまま、8 つの画面を回る。
// 一回りごとに、片付けた後のメモリと、窓・GDI・ハンドルの数を書く。初めの数回は部品が作られて増えるので、後ろの半分での増え方だけを見る。
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>音量と音の柱がいつも動いている、偽の音の口。</summary>
    private sealed class LiveAudio : IAudioDevice
    {
        private static float Wave(double speed) => (float)Math.Abs(Math.Sin(Environment.TickCount64 / 1000.0 * speed));

        public AudioSnapshot Read() => new(true, "fake-speakers", Wave(0.3), false,
            [.. Enumerable.Range(0, 6).Select(i => new AudioSessionInfo("s" + i, $"app{i}.exe", false, Wave(0.2 + (i * 0.1)), Wave(0.1) > 0.8, true))], "Speakers");

        public void SetMaster(float? volume, bool? muted)
        {
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
        }

        public IReadOnlyList<AudioOutput> Outputs() => [new("fake-speakers", "Speakers"), new("fake-headphones", "Headphones")];

        public IAudioMeter OpenMeter() => new Meter();

        private sealed class Meter : IAudioMeter
        {
            public IReadOnlyDictionary<string, float> Read() => Enumerable.Range(0, 6).ToDictionary(i => "s" + i, i => Wave(2 + i)).Append(new("", Wave(1.7))).ToDictionary();

            public void Dispose()
            {
            }
        }
    }

    /// <summary>2 秒ごとに曲とジャケットが替わる、偽の再生中の曲。</summary>
    private sealed class LiveNowPlaying : INowPlaying
    {
        private readonly byte[][] _arts = [.. Enumerable.Range(8, 6).Select(n => SolidImage(new System.Windows.Media.Imaging.JpegBitmapEncoder(), n))];

        public NowPlayingInfo Current => Environment.TickCount64 / 2000 is var n
            ? new($"Sample Song {n}", "Sample Artist", true, Environment.TickCount64 % 180_000, 180_000, _arts[n % _arts.Length]) : null!;
    }

    private sealed class LiveMetrics : IMetricsSource
    {
        public MetricsSample Read() => new(Environment.TickCount64 / 100 % 100, 9.1, 32, 50, Environment.TickCount64 % 5e6, 3.4e6, null, null);

        public DiskSample ReadDisk(string drive) => new(drive, 120 + (Environment.TickCount64 / 1000 % 50), 500);
    }

    private static void CheckSoak(DataPaths paths, int seconds)
    {
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Pump();
        Strings.UseLanguage("ja");
        var dir = Path.GetDirectoryName(paths.Settings)!;
        File.WriteAllText(paths.Settings, SettingsStore.Serialize(new Settings
        {
            Port = FreePort(), Panel = EditorSamplePanel(dir), Dashboard = SampleDashboard(), Monitors = [SshMonitor, BotMonitor], BlockedApps = ["game.exe"], AllowKeyActions = true, AllowScriptActions = true,
        }));
        var f = new Fakes();
        var host = new AppHost(new FakeRunKey(), new FakeAdb { Working = true }, new FakeHotKeys().Register, null, f.Opener, f.Keys, f.Scripts, f.Foreground, f.Running,
            new LiveAudio(), f.Clipboard, new LiveMetrics(), f.Probes, f.Sensors, f.SensorTask, f.Quake, f.Resume.Watch, f.Power, f.Mic, f.Windows, new LiveNowPlaying(), f.Icons, f.Focus, f.Sounds, f.Obs, f.Weather);
        var main = new MainWindow(host);
        var (rows, me, until) = (new List<(double Managed, double Private, int Gdi, int User, int Handles)>(), Process.GetCurrentProcess(), Environment.TickCount64 + (seconds * 1000L));
        try
        {
            main.ShowAndActivate();
            Pump();
            while (rows.Count < 8 || Environment.TickCount64 < until)
            {
                Round(host, main);
                for (var i = 0; i < 3; i++)
                {
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();

                    // WPF は、使い終わった一覧の控えを「手が空いた時」に片付ける。Pump はそこまで待たないので、ここだけ一番低い順番まで回す
                    var idle = new DispatcherFrame();
                    Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.SystemIdle, () => idle.Continue = false);
                    Dispatcher.PushFrame(idle);
                }

                me.Refresh();
                rows.Add((GC.GetTotalMemory(true) / 1048576.0, me.PrivateMemorySize64 / 1048576.0, GuiResources.GetGuiResources(me.Handle, 0), GuiResources.GetGuiResources(me.Handle, 1), me.HandleCount));
                Console.WriteLine($"INFO 一回り {rows.Count}: 管理 {rows[^1].Managed:0.0} MB、全体 {rows[^1].Private:0} MB、GDI {rows[^1].Gdi}、USER {rows[^1].User}、ハンドル {rows[^1].Handles}");
            }

            // 後ろの半分を 2 つに割り、真ん中どうしの差を一回りの数で割る(1 回だけの揺れに引かれない)
            double Growth(Func<(double Managed, double Private, int Gdi, int User, int Handles), double> of)
            {
                var late = rows.Skip(rows.Count / 2).Select(of).ToList();
                var half = late.Count / 2;
                double Middle(IEnumerable<double> x) => x.Order().ElementAt(half / 2);
                return (Middle(late.TakeLast(half)) - Middle(late.Take(half))) / half;
            }

            var (managed, all, gdi, user, handles) = (Growth(r => r.Managed), Growth(r => r.Private), Growth(r => r.Gdi), Growth(r => r.User), Growth(r => r.Handles));
            Console.WriteLine($"INFO 一回りあたりの増え方: 管理 {managed:0.000} MB、全体 {all:0.00} MB、GDI {gdi:0.00}、USER {user:0.00}、ハンドル {handles:0.00}");
            Check(managed < 0.05 && gdi < 0.5 && user < 0.5 && handles < 1, "使い続けても、片付けた後のメモリと部品が増え続けない");
            Check(OnUserScreen() == 0, $"利用者の画面には何も出ていない: {OnUserScreen()}");
            IdleCpu(main);
            main.AllowClose = true;
            main.Close();
            Pump();
        }
        finally
        {
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }
    }

    /// <summary>一回り: 全部の画面を少しずつ見て、パネルのマスと欄を開き、重ねを出し、窓をしまって出す。</summary>
    private static void Round(AppHost host, MainWindow main)
    {
        var view = main.View;
        void Watch(int ms)
        {
            for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end;)
            {
                Pump();
                Thread.Sleep(5);
            }
        }

        for (var i = 0; i < view.Pages.Length; i++)
        {
            view.ShowSection(i);
            Watch(i == MainView.MixerSection ? 1500 : 250);
        }

        var ed = view.PanelPage;
        view.ShowSection(MainView.PanelSection);
        foreach (var page in host.Settings.Panel.Pages)
        {
            ed.OpenPage(page.Id);
            foreach (var b in page.Buttons)
            {
                ed.PickCell(b.Row, b.Col);
                Pump();
            }
        }

        ed.DuplicateSelected();
        ed.Undo();
        view.ShowSection(MainView.DashboardSection);
        foreach (var t in host.Settings.Dashboard.Pages[0].Tiles)
        {
            view.DashboardPage.SelectTile(t.Id);
            Pump();
        }

        view.ShowSection(MainView.MonitorSection);
        view.MonitorPage.OpenDialog(host.Settings.Monitors[0].Id);
        Pump();
        view.MonitorPage.CloseDialog();
        view.Ask(new Confirmation(Glyphs.Rename, "名前", "", "変える", _ => { }, Input: "見本"));
        Pump();
        view.CloseOverlay();
        foreach (var box in FindAll<ComboBox>(view.MixerPage).Take(2))
        {
            box.IsDropDownOpen = true;
            Pump();
            box.IsDropDownOpen = false;
        }

        main.Hide();
        Watch(200);
        main.ShowAndActivate();
        view.ShowSection(MainView.StatusSection);
        Watch(250);
    }

    /// <summary>触らずに出したままの CPU(1 つのコアの何 % か)を、画面ごとに 4 秒ずつ測る。窓をしまった時も。</summary>
    private static void IdleCpu(MainWindow main)
    {
        double Cpu(int ms)
        {
            var (frame, me) = (new DispatcherFrame(), Process.GetCurrentProcess());
            var end = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Send, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            var (cpu, clock) = (me.TotalProcessorTime, Stopwatch.StartNew());
            end.Start();
            Dispatcher.PushFrame(frame);
            end.Stop();
            me.Refresh();
            return (me.TotalProcessorTime - cpu) / clock.Elapsed * 100;
        }

        for (var i = 0; i < main.View.Pages.Length; i++)
        {
            main.View.ShowSection(i);
            Cpu(700); // 出したばかりの組み立ての分は捨てる
            Console.WriteLine($"INFO 出したまま: {main.View.Pages[i].GetType().Name} {Cpu(4000):0.0} %");
        }

        main.Hide();
        Cpu(700);
        Console.WriteLine($"INFO しまったまま: {Cpu(6000):0.0} %");
    }

    private static class GuiResources
    {
        [DllImport("user32.dll")]
        public static extern int GetGuiResources(nint process, int kind);
    }
}
