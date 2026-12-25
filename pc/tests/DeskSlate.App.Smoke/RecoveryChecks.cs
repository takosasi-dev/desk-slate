// 使えなかった物が後から使えるようになった時の確かめ: adb・待ち受けのポート・設定と台帳の保存・復帰の直後の知らせ・ペアリングの 2 回目・起動できない時。
// それぞれ自分の AppHost を作る(偽の口だけ)。やり直しの間隔は RetryEvery を短くして待つ。
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckRecovery(DataPaths paths)
    {
        var every = AppHost.RetryEvery;
        AppHost.RetryEvery = TimeSpan.FromMilliseconds(100);
        try
        {
            CheckAdbFoundLater(paths);
            CheckPortFreedLater(paths);
            CheckQuietNotices(paths);
            CheckUnsaved(paths);
            CheckUnpairUnsaved(paths);
            CheckUnreadableAction(paths);
            CheckSurvives(paths);
            CheckSensorPipe(paths);
        }
        finally
        {
            AppHost.RetryEvery = every;
        }

        var told = new List<string>();
        var lines = new ConcurrentQueue<string>();
        var log = new FileLog(paths.LogDir, SystemClock.Instance);
        log.Written += lines.Enqueue;
        Check(App.TryCreateHost(() => throw new IOException("ひみつの場所"), () => log, told.Add) is null && told.SequenceEqual([Strings.Get("Start_Failed")]),
            "データのファイルを読めなければ、落ちずに知らせて終わる(既定値では始めない)");
        Check(lines.Count == 1 && lines.Single() is { } line && line.Contains("始められない: IOException", StringComparison.Ordinal) && !line.Contains("ひみつ", StringComparison.Ordinal),
            $"始められなかった理由は、型と起きた所だけをログに残す: {string.Join(" | ", lines)}");
        CheckCrashLog(paths);
    }

    /// <summary>思わぬ例外で落ちる前に、理由をログに残す(本物の起動で付ける物を、そのまま付けて確かめる)。待っていない処理の失敗は、Smoke そのものが見張っている。</summary>
    private static void CheckCrashLog(DataPaths paths)
    {
        var lines = new ConcurrentQueue<string>();
        var log = new FileLog(paths.LogDir, SystemClock.Instance);
        log.Written += lines.Enqueue;
        App.LogCrashes(() => log);
        ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent(new IOException("ひみつの場所"));
        Check(lines.Count == 1 && lines.Single() is { } line && line.Contains("落ちた: IOException", StringComparison.Ordinal) && !line.Contains("ひみつ", StringComparison.Ordinal),
            $"落ちる時に、型と起きた所だけをログに残す: {string.Join(" | ", lines)}");
    }

    private sealed class StoppedClock : IClock
    {
        public long NowUs { get; set; } = 1_000_000_000;

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    /// <summary>画面の処理の思わぬ例外: ログ(型と場所だけ)と知らせを出して続ける。10 秒の間に 5 回を超えたら続けない(描くたびに起きる物)。</summary>
    private static void CheckSurvives(DataPaths paths)
    {
        File.WriteAllText(paths.Settings, JsonSerializer.Serialize(new { schemaVersion = 1, port = FreePort(), usbEnabled = false }));
        var clock = new StoppedClock();
        var host = NewHost(new Fakes(), clock: clock);
        try
        {
            var (lines, told) = (new System.Collections.Concurrent.ConcurrentQueue<string>(), new List<string>());
            host.Log.Written += lines.Enqueue;
            host.Notice += told.Add;

            // App.OnStartup と同じつなぎ方で、本当に画面の処理の中から投げる
            void Caught(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs x) => x.Handled = host.Survives(x.Exception);
            Application.Current.DispatcherUnhandledException += Caught;
            try
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => throw new FormatException("ひみつの文字")));
                Pump();
            }
            finally
            {
                Application.Current.DispatcherUnhandledException -= Caught;
            }

            Check(lines.Count == 1 && lines.Single().Contains("画面の処理で思わぬ例外: FormatException (", StringComparison.Ordinal) && !lines.Single().Contains("ひみつ", StringComparison.Ordinal),
                $"画面の思わぬ例外を受けて、型と場所だけをログに残す: {string.Join(" | ", lines)}");
            Check(told.SequenceEqual([Strings.Get("Notify_Trouble")]), $"知らせる: {string.Join(" | ", told)}");
            var more = Enumerable.Range(0, 5).Select(_ => host.Survives(new FormatException())).ToList();
            Check(more.SequenceEqual([true, true, true, true, false]) && told.Count == 1, $"10 秒の間に 5 回までは続け、6 回目は続けない。知らせは 1 回だけ: {string.Join(',', more)}");
            clock.NowUs += 10_000_001;
            Check(host.Survives(new FormatException()), "間が空けば、また続ける");
        }
        finally
        {
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "思わぬ例外の確かめの AppHost を 30 秒以内に閉じる");
        }
    }

    /// <summary>センサーの exe が書く 1 行が、本体のタイルの値になる(パイプは試験だけの名前。センサーの exe は動かさない)。</summary>
    private static void CheckSensorPipe(DataPaths paths)
    {
        var name = "DeskSlate.Smoke." + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var settings = new Settings
        {
            Port = FreePort(), UsbEnabled = false, SensorHostEnabled = true,
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "d", Name = "d", Tiles = [new DashTileDef { Id = "ct", Kind = "cpuTemp" }] }] },
        };
        WithHost(paths, settings, new Fakes { Sensors = new SensorPipeClient(name, TimeSpan.FromMilliseconds(100)) }, new FakeAdb(), host =>
        {
            Check(pipe.WaitForConnectionAsync().Wait(TimeSpan.FromSeconds(10)), "センサーの取得がオンなら、本体がパイプへ読みに行く");
            pipe.Write("""{ "at": "2026-11-24T10:00:00+09:00", "driver": "ok", "sensors": [ { "id": "cpuTemp", "value": 52.0 }, { "id": "gpuTemp", "value": 48.0 }, { "id": "fan:1", "value": 820 } ] }"""u8);
            pipe.WriteByte((byte)'\n');
            Check(WaitFor(() => host.Dashboard.Snapshot().Tiles["ct"] is { State: "ok", Value: 52.0 }), $"パイプの 1 行が、CPU の温度のタイルに出る: {host.Dashboard.Snapshot().Tiles["ct"]}");
        });
    }

    /// <summary>設定を書いて AppHost を作り、確かめて、閉じる。</summary>
    private static void WithHost(DataPaths paths, object settings, Fakes fakes, FakeAdb adb, Action<AppHost> check, FakeRunKey? runKey = null)
    {
        File.WriteAllText(paths.Settings, settings is Settings s ? SettingsStore.Serialize(s) : JsonSerializer.Serialize(settings));
        var host = NewHost(fakes, runKey, adb, new FakeHotKeys());
        try
        {
            check(host);
        }
        finally
        {
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "確かめの AppHost を 30 秒以内に閉じる");
        }
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>ほかのアプリがファイルを開いたまま(書き換えも読みもできない)のふり。</summary>
    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    private static void CheckAdbFoundLater(DataPaths paths)
    {
        var adb = new FakeAdb();
        var adbFile = Path.Combine(Path.GetDirectoryName(paths.Settings)!, "adb.exe");
        File.WriteAllText(adbFile, "");
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), adbPath = adbFile }, new Fakes(), adb, host =>
        {
            var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
            host.Log.Written += lines.Enqueue;
            Check(WaitFor(() => host.AdbMissing), "adb が使えない間は「見つからない」");
            Thread.Sleep(500); // 何回かやり直す
            Check(lines.Count(l => l.Contains("adb が見つからない", StringComparison.Ordinal)) <= 1, "見つからない間、ログは 1 行だけ");
            adb.Working = true; // 後から入れた・アップデートの途中だった
            Check(WaitFor(() => !host.AdbMissing && adb.Reverses == 1), "後から使えるようになった adb を自分で拾い、USB の端末に reverse を張る");
        });
    }

    private static void CheckPortFreedLater(DataPaths paths)
    {
        var port = FreePort();
        var other = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        other.Start();
        try
        {
            WithHost(paths, new { schemaVersion = 1, port, usbEnabled = false }, new Fakes(), new FakeAdb(), host =>
            {
                var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
                host.Log.Written += lines.Enqueue;
                Check(host.PortUnavailable && host.State == TrayState.Problem, "ポートをほかのアプリが使っていると「問題があります」");
                Thread.Sleep(500);
                Check(host.PortUnavailable && lines.IsEmpty, $"使えない間、やり直してもログを増やさない: {string.Join(" | ", lines)}");
                other.Stop();
                Check(WaitFor(() => !host.PortUnavailable) && host.State == TrayState.Waiting, "ほかのアプリがポートを放したら、自分で待ち受けを始める");
                using var tablet = new TcpClient();
                var connected = tablet.ConnectAsync(IPAddress.Loopback, port).ContinueWith(t => t.IsCompletedSuccessfully, TaskScheduler.Default);
                Check(connected.Wait(TimeSpan.FromSeconds(3)) && connected.Result, "端末からつながる");
            });
        }
        finally
        {
            other.Stop();
        }
    }

    /// <summary>復帰の直後 30 秒は、まだネットが戻っていないだけの「異常」を PC の通知に出さない。覚えもしないので、過ぎても異常なら知らせる。</summary>
    private static void CheckQuietNotices(DataPaths paths)
    {
        var fakes = new Fakes();
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false }, fakes, new FakeAdb(), host =>
        {
            var got = new System.Collections.Concurrent.ConcurrentQueue<string>();
            host.Notice += got.Enqueue;
            fakes.Resume.Fire();
            Await(host.ApplySettingsAsync(host.Settings with { Monitors = [SshMonitor with { Id = "m-down", Name = "down", FailThreshold = 1 }] }));
            Check(WaitFor(() => host.Dashboard.Monitors is [{ State: "bad" }]), "復帰の直後に監視が異常になる(偽)");
            Thread.Sleep(1200); // ダッシュボードの 1 拍
            Check(got.IsEmpty, $"復帰の直後 30 秒は、監視の異常を通知しない: {string.Join(" | ", got)}");
            host.CheckMonitorNotices(host.Dashboard.Monitors);
            Check(got.Count == 1, "過ぎてもまだ異常なら知らせる(静かな間の異常を、もう知らせた物として覚えない)");

            // 異常のまま対象を消し、控えから戻したら、今は正常だった(昔の異常と比べて「正常に戻りました」と言わない。逆に、また異常なら知らせる)
            host.CheckMonitorNotices([]);
            host.CheckMonitorNotices([host.Dashboard.Monitors[0] with { State = "ok" }]);
            Check(got.Count == 1, $"消した監視の状態は忘れる: {string.Join(" | ", got)}");
        });
    }

    private static void CheckUnsaved(DataPaths paths) =>
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false }, new Fakes(), new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            using (Hold(paths.Settings))
            {
                view.PortBox.Text = $"{FreePort()}";
                Click(view.PortSaveButton);
                Check(WaitFor(() => view.PortText.Text.Length > 0) && view.PortText.Text == Strings.Get("Set_NotSaved"), $"書けなかったら「保存しました」と言わない: {view.PortText.Text}");
                view.Refresh();
                Check(host.SaveFailed && host.State == TrayState.Problem && view.Banner.Visibility == Visibility.Visible && view.BannerText.Text == Strings.Get("Problem_Save"),
                    $"設定を書けていない間は帯で知らせる: {view.BannerText.Text}");
            }

            Click(view.PortSaveButton);
            Check(WaitFor(() => view.PortText.Text == Strings.Get("Set_Saved")) && !host.SaveFailed, "書けたら「保存しました」");
            view.Refresh();
            Check(view.BannerText.Text != Strings.Get("Problem_Save"), "書けたら帯も消える");
            view.Detach();
        });

    private static void CheckUnpairUnsaved(DataPaths paths)
    {
        DeviceStore.Save(paths.Devices, [new DeviceEntry("dev-old", "dtab", new string('a', 64), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)]);
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false }, new Fakes(), new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            var unpair = new Button { Tag = "dev-old" };
            view.OnUnpair(unpair, new RoutedEventArgs());
            Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayTitle.Text.Contains("dtab", StringComparison.Ordinal) && host.Devices.Count == 1,
                $"解除の前に確かめる: {view.OverlayTitle.Text}");
            using (Hold(paths.Devices))
            {
                view.ConfirmOverlay();
                Check(WaitFor(() => host.Devices.Count == 0 && host.SaveFailed), "台帳を書けなくても解除は今すぐ効き、書けていない事を知らせる");
                view.Refresh();
                Check(view.BannerText.Text == Strings.Get("Problem_Save"), $"帯で知らせる: {view.BannerText.Text}");
            }

            Check(WaitFor(() => !host.SaveFailed) && DeviceStore.Load(paths.Devices, SystemClock.Instance).Entries.Count == 0,
                "書けるようになったら自分で書く(再起動しても、解除した端末が戻らない)");

            // ペアリングの 2 回目の要求も断れる(1 回目を決めた時に押せなくしたまま戻さなかった)
            for (var i = 1; i <= 2; i++)
            {
                view.StartPairing();
                var asked = view.DecideAsync(new PairingPrompt("dev-x", "dtab", "407193"), CancellationToken.None);
                Check(WaitFor(() => view.DenyButton.Visibility == Visibility.Visible) && view.DenyButton.IsEnabled, $"{i} 回目の要求で「拒否」を押せる");
                Click(view.DenyButton);
                Check(WaitFor(() => asked.IsCompleted) && !asked.Result, $"{i} 回目を拒否した");
                Check(WaitFor(() => view.AddDeviceButton.Visibility == Visibility.Visible), $"{i} 回目の受け付けを閉じる");
            }

            view.Detach();
        });
    }

    /// <summary>この版が知らない動作のボタン: 中身を残したまま始め、いくつあるかをログに残す。</summary>
    private static void CheckUnreadableAction(DataPaths paths)
    {
        var buttons = new object[] { new { id = "b1", row = 0, col = 0, label = "x", action = new { type = "from-the-future", speed = 3 } } };
        var panel = new { pages = new[] { new { id = "p1", name = "p", rows = 2, cols = 2, buttons } } };
        WithHost(paths, new { schemaVersion = 1, port = FreePort(), usbEnabled = false, panel }, new Fakes(), new FakeAdb(), host =>
        {
            Check(host.Settings.Panel.Pages[0].Buttons is [{ Action: UnknownAction }], "知らない動作のボタンがあっても、設定を読む");
            var log = string.Concat(Directory.GetFiles(paths.LogDir, "*.log").Select(f =>
            {
                using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                return s.ReadToEnd();
            }));
            Check(log.Contains("読めない動作のボタンが 1 個", StringComparison.Ordinal), "読めない動作の数をログに残す");
        });
    }
}
