// Phase 6〜7 の確かめと写真: P5 ダッシュボードの編集(ページ・タイル・欄の誤り・並べ替え・上限・センサーと地震のスイッチ)、P6 監視(表・重ね・誤り・直近 60 回・上限・消す)、監視の通知。
// 偽の口は決まった値を返すか数えるだけ(ネット・パイプ・UAC を使わない)。状態は作り物の MonitorStatus を ShowStatuses に、センサーと地震の状態は Show〜 に渡して写す。
// 部品は本物の DashboardService(偽の口の上で回る)。--shots は作り物の状態の写真と、部品の状態をそのまま描いた写真(-live)の両方を書く。
using System.IO;
using System.Windows;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>基本の値の偽: 決まった値(CPU 23%、メモリ 9.1 / 32 GB、GPU は取れない、ディスクは 120 / 500 GB)。</summary>
    private sealed class FakeMetrics : IMetricsSource
    {
        public MetricsSample Read() => new(23, 9.1, 32, null, 1.2e6, 3.4e6, null, null);

        public DiskSample ReadDisk(string drive) => new(drive, 120, 500);
    }

    /// <summary>監視の偽: 名前に down を含む対象は失敗(refused)、ほかは成功。ネットにつながない。</summary>
    private sealed class FakeProbes : IProbeNet
    {
        public Task<ProbeResult> CheckAsync(MonitorDef target, CancellationToken ct) =>
            Task.FromResult(target.Name.Contains("down", StringComparison.Ordinal) ? new ProbeResult(false, "refused") : new ProbeResult(true));
    }

    /// <summary>センサーのパイプの偽: 1 行も来ない(パイプを開かない)。</summary>
    private sealed class FakeSensors : ISensorClient
    {
        public event Action<SensorLine>? Line
        {
            add { }
            remove { }
        }

        public Task RunAsync(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);
    }

    /// <summary>タスクの登録の偽: UAC を出さない。Allow が偽なら「断られた」を返す。呼ばれた数を数える。</summary>
    private sealed class FakeSensorTask : ISensorTask
    {
        public bool Allow { get; set; } = true;
        public bool Installed { get; private set; }
        public int Installs { get; private set; }
        public int Removes { get; private set; }

        public bool IsInstalled() => Installed;

        public Task<bool> InstallAsync()
        {
            Installs++;
            Installed |= Allow;
            return Task.FromResult(Allow);
        }

        public Task<bool> RemoveAsync()
        {
            Removes++;
            Installed &= !Allow;
            return Task.FromResult(Allow);
        }
    }

    /// <summary>地震の偽: 接続の数を数え、閉じるまで何も流さない。履歴は空。ネットにつながない。</summary>
    private sealed class FakeQuake : IQuakeSocket
    {
        private int _connects;

        public int Connects => _connects;

        public List<Uri> Hosts { get; } = [];

        public Task RunAsync(Uri ws, Func<string, Task> onMessage, CancellationToken ct)
        {
            Interlocked.Increment(ref _connects);
            lock (Hosts)
            {
                Hosts.Add(ws);
            }

            return Task.Delay(Timeout.Infinite, ct);
        }

        public Task<string> HistoryAsync(Uri rest, int limit, CancellationToken ct) => Task.FromResult("[]");
    }

    /// <summary>復帰の知らせの偽(SystemEvents に触らない)。Fire で「戻った」を出す。</summary>
    private sealed class FakeResume
    {
        private Action? _resumed;

        public int Live { get; private set; }

        public void Fire() => _resumed?.Invoke();

        public IDisposable Watch(Action resumed)
        {
            _resumed = resumed;
            Live++;
            return new Releaser(this);
        }

        private sealed class Releaser(FakeResume owner) : IDisposable
        {
            public void Dispose()
            {
                if (owner._resumed is not null)
                {
                    owner._resumed = null;
                    owner.Live--;
                }
            }
        }
    }

    /// <summary>AppHost の配線: 地震を切っている間は接続 0、復帰の知らせ、ダッシュボードの部品。</summary>
    private static void CheckP67Host(AppHost host, Fakes fakes)
    {
        Check(fakes.Resume.Live == 1, "起動で復帰の知らせを(偽に)付ける");
        fakes.Resume.Fire();
        Check(true, "復帰の知らせで例外が出ない");
        Check(!host.Settings.QuakeEnabled && fakes.Quake.Connects == 0, "quakeEnabled が偽の間、偽の地震の接続が 0 回(AC-26 の App 側)");
        Check(fakes.SensorTask.Installs == 0 && fakes.SensorTask.Removes == 0, "起動ではセンサーのタスクに触らない(スイッチからだけ)");
        Check(ReferenceEquals(host.SensorTask, fakes.SensorTask), "SensorTask は渡した偽の口");
        Check(!host.QuakeSandbox || Environment.GetEnvironmentVariable(AppHost.QuakeSandboxVariable) == "1", "サンドボックスは DESKSLATE_QUAKE_SANDBOX=1 のときだけ");
        var dash = host.Dashboard;
        Check(dash.Layout.Pages.Count == host.Settings.Dashboard.Pages.Count, "DashboardService の並びが設定と同じページ数");
        Check(dash.Snapshot().Tiles is not null && dash.Monitors is not null && dash.Sensors.State.Length > 0, "DashboardService の値と状態を読める(例外なし)");
    }

    // ===== P5 =====

    private static List<DashTileDef> Tiles(AppHost host) => [.. host.Settings.Dashboard.Pages.FirstOrDefault()?.Tiles ?? []];

    /// <summary>P5: ページ・タイルを足す・種類ごとの欄と誤り・変える・並べ替え・外す・上限・センサーと地震のスイッチ(UAC で断られた道も)。</summary>
    private static void CheckDashboard(AppHost host, MainView view, Fakes fakes)
    {
        var dv = view.DashboardPage;
        view.ShowSection(MainView.DashboardSection);
        Check(dv.Visibility == Visibility.Visible, "左の一覧で「ダッシュボード」を選ぶと P5 が出る");
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard(), Monitors = [] }));
        dv.Refresh(force: true);
        Check(dv.NoPagesPanel.Visibility == Visibility.Visible && dv.PageArea.Visibility != Visibility.Visible, "ページが無いと線画と「ページを足す」");

        dv.AddPage();
        Check(host.Settings.Dashboard.Pages.Count == 1 && dv.PageArea.Visibility == Visibility.Visible && dv.NoTiles.Visibility == Visibility.Visible
            && dv.TileCount.Text == $"0 / {DashLimits.MaxTiles}", "ページを足すとタイルの無いページが出る");

        dv.SelectKind("cpu");
        dv.SaveTile();
        dv.SelectKind("disk");
        dv.DriveBox.Text = "dd";
        dv.SaveTile();
        Check(Tiles(host).Count == 1 && dv.DriveError.Visibility == Visibility.Visible, "ドライブの形が違うと欄の下に文を出して足さない");
        dv.DriveBox.Text = "d";
        dv.SaveTile();
        dv.SelectKind("fan");
        dv.FanBox.Text = "0";
        dv.SaveTile();
        Check(Tiles(host).Count == 2 && dv.FanError.Visibility == Visibility.Visible, "ファンの番号 0 は足さない");
        dv.FanBox.Text = "2";
        dv.SaveTile();
        dv.SelectKind("cpuTemp");
        dv.WarnBox.Text = "200";
        dv.SaveTile();
        Check(Tiles(host).Count == 3 && dv.WarnError.Visibility == Visibility.Visible, "しきい値 200 ℃ は足さない");
        dv.WarnBox.Text = "80";
        dv.SaveTile();
        dv.SelectKind("monitor");
        dv.SaveTile();
        Check(Tiles(host).Count == 4 && dv.MonitorError.Text == Strings.Get("Dash_MonitorNone"), "監視の対象が無いと「先に『監視』で足す」");
        var t = Tiles(host);
        Check(t[0] is { Kind: "cpu", Title: "CPU", Unit: "%" } && t[1] is { Kind: "disk", Drive: "D:", Unit: "%" } && t[1].Title == Strings.Format("Dash_DiskTitle", "D:")
            && t[2] is { Kind: "fan", Fan: "fan:2", Unit: "rpm" } && t[3] is { Kind: "cpuTemp", WarnAt: 80, Unit: "\u2103" },
            $"種類ごとの欄がタイルに入る: {string.Join(", ", t.Select(x => $"{x.Kind}/{x.Title}/{x.Drive}{x.Fan}{x.WarnAt}"))}");
        var rows = dv.TileList.Items.Cast<DashTileRow>().ToList();
        Check(rows.Count == 4 && rows[0] is { Number: 1, CanUp: false, CanDown: true } && rows[3] is { CanDown: false } && rows[1].Detail == "D:",
            "並びの行: 番号・上下のボタン・種類ごとの補足");

        dv.MoveTile(t[3].Id, 0);
        Check(Tiles(host).Select(x => x.Kind).SequenceEqual(["cpuTemp", "cpu", "disk", "fan"]), "引いて順番を変える(4 番目を先頭へ)");
        dv.MoveTile(t[3].Id, 1);
        Check(Tiles(host).Select(x => x.Kind).SequenceEqual(["cpu", "cpuTemp", "disk", "fan"]), "下へ 1 つ");

        var cpu = Tiles(host)[0];
        dv.EditTile(cpu.Id);
        Check(dv.FormBox.Header as string == Strings.Get("Dash_EditHeader") && dv.TitleBox.Text == "CPU" && dv.CancelEditButton.Visibility == Visibility.Visible
            && dv.TileList.Items.Cast<DashTileRow>().Single(r => r.Editing).Id == cpu.Id, "「変える」で欄に値が入り、その行が灯る");
        dv.TitleBox.Text = "CPU 全体";
        dv.SaveTile();
        Check(Tiles(host).Count == 4 && Tiles(host)[0] is { Title: "CPU 全体", Id: var id } && id == cpu.Id && dv.FormBox.Header as string == Strings.Get("Dash_AddHeader"),
            "変えると同じ ID のまま置き換わり、欄は「足す」に戻る");
        dv.RemoveTile(Tiles(host)[3].Id);
        Check(Tiles(host).Count == 3, "外す");

        var store = new SettingsStore(DeskSlate.Link.DataPaths.Resolve().Settings, SystemClock.Instance).Load().Settings;
        Check(store.Dashboard.Pages.Single().Tiles.Count == 3 && store.Dashboard.ToLayout().Pages.Single().Tiles[0].Title == "CPU 全体", "タイルが settings.json に残り、端末へ送る並びに出る");

        // 上限: 24 タイル・10 ページ
        var full = Enumerable.Range(0, DashLimits.MaxTiles).Select(i => new DashTileDef { Id = $"t{i}", Kind = "cpu", Title = $"CPU {i}" }).ToList();
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "p-full", Name = "full", Tiles = full }] } }));
        dv.Refresh(force: true);
        dv.SelectKind("memory");
        dv.SaveTile();
        Check(Tiles(host).Count == DashLimits.MaxTiles && dv.PageMessage.Visibility == Visibility.Visible
            && dv.PageMessageText.Text == Strings.Format("DashErr_too_many_tiles", DashLimits.MaxPages, DashLimits.MaxTiles)
            && dv.PageMessageText.Text.Contains("24", StringComparison.Ordinal), $"1 ページ 24 個を超えては足さない: {dv.PageMessageText.Text}");
        var ten = Enumerable.Range(0, DashLimits.MaxPages).Select(i => new DashPageDef { Id = $"p{i}", Name = $"P{i}" }).ToList();
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard { Pages = ten } }));
        dv.Refresh(force: true);
        dv.AddPage();
        Check(host.Settings.Dashboard.Pages.Count == DashLimits.MaxPages && dv.PageMessageText.Text == DashboardView.ErrorText("too_many_pages")
            && dv.PageMessageText.Text.Contains("10", StringComparison.Ordinal), $"ページは 10 個を超えて足さない: {dv.PageMessageText.Text}");
        Check(new[] { "too_many_pages", "too_many_tiles", "unknown_kind" }.All(c => Strings.TryGet("DashErr_" + c) is not null) && DashboardView.ErrorText("x") == Strings.Get("Err_Generic"),
            "DashRules の誤りの符号 3 つに文がある");
        dv.DeletePage("p0");
        Check(host.Settings.Dashboard.Pages.Count == DashLimits.MaxPages - 1 && host.Settings.Dashboard.Pages.All(p => p.Id != "p0"), "ページを消す");
        Check(DashboardView.NormalizeDrive("c") == "C:" && DashboardView.NormalizeDrive(@"e:\") == "E:" && DashboardView.NormalizeDrive("C:/x") is null, "ドライブの欄を C: の形にする");

        // センサーの取得: 確かめ → UAC で断られた(偽)→ オフのまま「管理者の確認が要ります」
        fakes.SensorTask.Allow = false;
        dv.AskSensors();
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayBody.Text == Strings.Get("Dash_SensorConfirm") && view.OverlayOk.Content as string == Strings.Get("Dash_SensorOk"),
            "センサーの取得をオンにする時に §3.5 の確かめを出す");
        view.CloseOverlay();
        Check(fakes.SensorTask.Installs == 0, "確かめで「やめる」ならタスクを登録しない");
        dv.AskSensors();
        view.ConfirmOverlay();
        Check(WaitFor(() => fakes.SensorTask.Installs == 1 && dv.SensorCheck.IsEnabled), "「登録する」でタスクの登録を(偽に)頼む");
        Check(!host.Settings.SensorHostEnabled && dv.SensorCheck.IsChecked == false && dv.SensorMessage.Visibility == Visibility.Visible
            && dv.SensorMessageText.Text == Strings.Get("Dash_SensorNeedsAdmin"), "UAC で断られたらスイッチはオフのまま「管理者の確認が要ります」(§10)");
        fakes.SensorTask.Allow = true;
        Await(dv.SetSensorsAsync(true));
        Check(fakes.SensorTask.Installs == 2 && host.Settings.SensorHostEnabled && dv.SensorCheck.IsChecked == true && dv.SensorMessage.Visibility != Visibility.Visible
            && dv.SensorStateText.Text == Strings.Get("Sensor_State_" + DashboardView.SensorStateOf(host)), $"登録できたらオン、状態の文: {dv.SensorStateText.Text}");
        Await(dv.SetSensorsAsync(false));
        Check(fakes.SensorTask.Removes == 1 && !host.Settings.SensorHostEnabled && !fakes.SensorTask.Installed, "オフでタスクを消す(AC-21 の App 側)");
        Await(host.ApplySettingsAsync(host.Settings with { SensorHostEnabled = true }));
        Await(dv.SetSensorsAsync(false));
        Check(fakes.SensorTask.Removes == 1 && !host.Settings.SensorHostEnabled, "タスクが元から無ければ UAC を出さずにオフにする");
        foreach (var s in new[] { "disabled", "not_running", "driver_missing", "ok" })
        {
            dv.ShowSensorState(s);
            Check(dv.SensorStateText.Text == Strings.Get("Sensor_State_" + s), $"センサーの状態の文 {s}: {dv.SensorStateText.Text}");
        }

        // 地震: 確かめ → オン → 状態の文 → オフ
        Check(fakes.Quake.Connects == 0, "地震を切っている間は接続 0 回");
        dv.AskQuake();
        Check(view.OverlayBody.Text == Strings.Get("Dash_QuakeConfirm"), "地震を表示する時に §3.5 の確かめを出す");
        view.ConfirmOverlay();
        Check(WaitFor(() => host.Settings.QuakeEnabled) && dv.QuakeCheck.IsChecked == true
            && dv.QuakeStateText.Text == Strings.Get("Quake_State_" + DashboardView.QuakeStateOf(host)), $"「表示する」でオン、状態の文: {dv.QuakeStateText.Text}");
        view.RefreshDashboard();
        Check(view.FooterText.Text.Contains(Strings.Get("Quake_State_" + DashboardView.QuakeStateOf(host)), StringComparison.Ordinal)
            && view.FooterText.Text.Contains(Strings.Get("Footer_Sensor_disabled"), StringComparison.Ordinal), $"下の行にセンサーと地震: {view.FooterText.Text}");
        dv.SetQuake(false);
        Check(!host.Settings.QuakeEnabled && dv.QuakeStateText.Text == Strings.Get("Quake_State_off"), "地震を切る");
        Check(fakes.Quake.Hosts.All(h => h.Host.Contains("sandbox", StringComparison.Ordinal) || !host.QuakeSandbox), "サンドボックスのときはサンドボックスにだけつなぐ(偽)");

        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard(), SensorHostEnabled = false, QuakeEnabled = false }));
    }

    // ===== P6 =====

    private static readonly MonitorDef SshMonitor = new() { Id = "m-ssh", Name = "借りたサーバ SSH", Type = "tcp", Host = "10.8.0.2", Port = 22 };
    private static readonly MonitorDef BotMonitor = new() { Id = "m-bot", Name = "Bot の心拍", Type = "file", Path = @"D:\sync\heartbeat.txt", MaxAgeSec = 180 };
    private static readonly MonitorDef SiteMonitor = new() { Id = "m-site", Name = "サイト", Type = "http", Url = "https://example.com/health", IntervalSec = 60, TimeoutMs = 5000 };

    /// <summary>画面設計書 §3.6 の絵に合わせた見本の状態(正常・異常 stale・不明)。直近は正常の物が 60 回のうち 2 回失敗。</summary>
    private static MonitorStatus[] SampleStatuses() =>
    [
        new("m-ssh", SshMonitor.Name, "ok", new DateTimeOffset(2026, 11, 24, 8, 2, 0, TimeSpan.FromHours(9)), null,
            [.. Enumerable.Range(0, 60).Select(i => i is not (17 or 18))]),
        new("m-bot", BotMonitor.Name, "bad", new DateTimeOffset(2026, 11, 24, 9, 15, 0, TimeSpan.FromHours(9)), "stale",
            [.. Enumerable.Range(0, 40).Select(i => i < 36)]),
        new("m-site", SiteMonitor.Name, "unknown", null, null, []),
    ];

    /// <summary>P6: 空・重ね(種類で欄が変わる・数でない欄・保存・名前が空)・Esc・誤りの文・編集・状態と直近 60 回・描き直しの間引き・20 件・消す(タイルも)。</summary>
    private static void CheckMonitors(AppHost host, MainView view)
    {
        var mv = view.MonitorPage;
        view.ShowSection(MainView.MonitorSection);
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [], Dashboard = new Dashboard() }));
        mv.ShowStatuses([]);
        Check(mv.Visibility == Visibility.Visible && mv.EmptyPanel.Visibility == Visibility.Visible && mv.CountText.Text == $"0 / {DashLimits.MaxMonitors}",
            "左の一覧で「監視」を選ぶと P6、対象が無いと空の文");

        mv.OpenDialog(null);
        Check(mv.DialogOpen && mv.DialogTitle.Text == Strings.Get("Mon_AddTitle") && mv.IntervalBox.Text == "30" && mv.TimeoutBox.Text == "3000" && mv.ThresholdBox.Text == "2",
            "追加の重ねに既定値(30 秒・3000 ms・2 回)");
        Check(view.CloseOverlay() && !mv.DialogOpen, "Esc(MainView.CloseOverlay)で重ねを閉じる");
        mv.OpenDialog(null);
        mv.SelectType("http");
        Check(mv.UrlField.Visibility == Visibility.Visible && mv.HostField.Visibility != Visibility.Visible, "種類 HTTP はアドレスの欄");
        mv.SelectType("file");
        Check(mv.PathField.Visibility == Visibility.Visible && mv.TimeoutField.Visibility != Visibility.Visible, "種類 ファイル は場所と上限(待つ時間は無い)");
        mv.SelectType("ping");
        Check(mv.HostField.Visibility == Visibility.Visible && mv.PortField.Visibility != Visibility.Visible, "種類 ping はホストだけ");
        mv.SelectType("tcp");
        Check(mv.PortField.Visibility == Visibility.Visible, "種類 TCP はホストとポート");

        mv.NameBox.Text = SshMonitor.Name;
        mv.HostBox.Text = "10.8.0.2";
        mv.PortBox.Text = "22";
        mv.IntervalBox.Text = "abc";
        Check(!mv.SaveDialog() && mv.DialogOpen && mv.IntervalError.Visibility == Visibility.Visible && mv.IntervalError.Text == Strings.Get("MonErr_bad_interval"),
            "数でない間隔は保存せず、欄の下に「10〜3600 の数字を入れてください」");
        mv.IntervalBox.Text = "30";
        Check(mv.SaveDialog() && !mv.DialogOpen && host.Settings.Monitors.Single() is { Type: "tcp", Host: "10.8.0.2", Port: 22, IntervalSec: 30, FailThreshold: 2 },
            "保存すると monitors に入り、重ねが閉じる");
        var row = mv.MonitorList.Items.Cast<MonitorRow>().Single();
        Check(row is { Target: "10.8.0.2:22", State: "unknown", Since: "-" } && row.StateText == Strings.Get("MonState_unknown") && row.TypeName == "TCP",
            "表の行: 対象は host:port、まだ見ていなければ「不明」");

        mv.OpenDialog(null);
        mv.SelectType("file");
        mv.NameBox.Text = "";
        mv.PathBox.Text = @"D:\sync\heartbeat.txt";
        mv.MaxAgeBox.Text = "5";
        Check(!mv.SaveDialog() && mv.MaxAgeError.Visibility == Visibility.Visible && mv.MaxAgeError.Text == Strings.Get("MonErr_bad_max_age"),
            $"古さの上限 5 秒は保存しない(Core の bad_max_age、10〜604800): {mv.MaxAgeError.Text}");
        mv.MaxAgeBox.Text = "180";
        Check(mv.SaveDialog() && host.Settings.Monitors[1] is { Type: "file", MaxAgeSec: 180, Name: @"D:\sync\heartbeat.txt" }, "名前が空なら対象の文字を名前にする");

        // Core の MonitorRules の判定が欄の下に出る
        mv.OpenDialog(null);
        mv.SelectType("http");
        mv.UrlBox.Text = "https://user:pass@example.com/";
        Check(!mv.SaveDialog() && mv.UrlError.Text == Strings.Get("MonErr_url_userinfo"), "利用者名とパスワードの入ったアドレスは保存しない(AC-23 の App 側)");
        mv.UrlBox.Text = "ftp://example.com/";
        Check(!mv.SaveDialog() && mv.UrlError.Text == Strings.Get("MonErr_url_scheme"), "http か https でないアドレスは保存しない");
        mv.UrlBox.Text = "https://example.com/health";
        mv.IntervalBox.Text = "5";
        Check(!mv.SaveDialog() && mv.IntervalError.Text == Strings.Get("MonErr_bad_interval") && mv.UrlError.Visibility != Visibility.Visible, "間隔 5 秒は保存しない(10〜3600)");
        mv.CloseDialog();

        mv.OpenDialog(null);
        mv.ShowErrors(["url_userinfo", "bad_interval", "too_many"]);
        Check(mv.UrlError.Text == Strings.Get("MonErr_url_userinfo") && mv.IntervalError.Visibility == Visibility.Visible && mv.DialogMessage.Visibility == Visibility.Visible
            && mv.DialogMessageText.Text == Strings.Get("MonErr_too_many") && mv.HostError.Visibility != Visibility.Visible, "誤りの符号はそれぞれの欄の下へ(20 件は重ねの下)");
        string[] codes = ["bad_type", "empty_host", "bad_port", "url_scheme", "url_userinfo", "empty_path", "bad_max_age", "bad_interval", "bad_timeout", "bad_threshold", "too_many"];
        Check(codes.All(c => Strings.TryGet("MonErr_" + c) is not null), "MonitorRules の誤りの符号 11 個すべてに文がある");
        mv.CloseDialog();

        var ssh = host.Settings.Monitors[0].Id;
        mv.Select(ssh);
        mv.OpenDialog(ssh);
        Check(mv.DialogTitle.Text == Strings.Get("Mon_EditTitle") && mv.NameBox.Text == SshMonitor.Name && mv.PortBox.Text == "22" && mv.TypeTcp.IsChecked == true, "編集の重ねに今の値");
        mv.PortBox.Text = "2222";
        Check(mv.SaveDialog() && host.Settings.Monitors.Count == 2 && host.Settings.Monitors[0] is { Port: 2222, Id: var keep } && keep == ssh, "編集は同じ ID のまま置き換える");

        // P5 の監視のタイル: 対象を選んで足す・変えても対象が残る
        var dv = view.DashboardPage;
        dv.AddPage();
        dv.SelectKind("monitor");
        dv.MonitorBox.SelectedItem = host.Settings.Monitors[0];
        dv.SaveTile();
        Check(Tiles(host).SingleOrDefault() is { Kind: "monitor", MonitorId: var mid, Title: var mt } && mid == ssh && mt == SshMonitor.Name,
            "監視のタイルは選んだ対象の ID を持ち、見出しは対象の名前");
        dv.EditTile(Tiles(host)[0].Id);
        Check((dv.MonitorBox.SelectedItem as MonitorDef)?.Id == ssh, "監視のタイルを「変える」と対象が選ばれている");
        dv.SaveTile();
        Check(Tiles(host).Single().MonitorId == ssh, "変えた後も対象の ID が残る");
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard() }));

        // 状態と直近 60 回(作り物)。描き直しの間引き
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [SshMonitor, BotMonitor, SiteMonitor] }));
        mv.ShowStatuses(SampleStatuses());
        mv.Select("m-ssh");
        var rows = mv.MonitorList.Items.Cast<MonitorRow>().ToList();
        Check(rows.Select(r => r.State).SequenceEqual(["ok", "bad", "unknown"]) && rows[1].Reason == "stale" && rows[0].Reason.Length == 0
            && rows[0].StateText == Strings.Get("MonState_ok") && rows[1].StateText == Strings.Get("MonState_bad"), "状態の文と、異常のときだけ理由");
        Check(mv.RecentBar.Items.Count == MonitorView.RecentMax && mv.RecentSummary.Text == Strings.Format("Mon_RecentSummary", 58, 60) && mv.RecentTitle.Text == SshMonitor.Name,
            "選んだ対象の直近 60 回の帯と数");
        var source = mv.MonitorList.ItemsSource;
        mv.ShowStatuses(SampleStatuses());
        Check(ReferenceEquals(source, mv.MonitorList.ItemsSource), "中身が同じなら表を作り直さない(1 秒ごとの描き直しで選びを外さない)");
        mv.Select("m-site");
        Check(mv.RecentBar.Items.Count == 0 && mv.RecentNone.Visibility == Visibility.Visible, "結果の無い対象は「まだ結果がありません」");
        view.ShowMonitorBadge(1);
        Check(view.NavMonitorBadge.Visibility == Visibility.Visible && view.NavMonitorCount.Text == "1", "左の一覧の「監視」に異常の数");
        view.ShowMonitorBadge(0);

        // 20 件で追加を開かない
        var twenty = Enumerable.Range(0, DashLimits.MaxMonitors).Select(i => SshMonitor with { Id = $"m{i}", Name = $"m{i}" }).ToList();
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = twenty }));
        mv.ShowStatuses([]);
        mv.OpenDialog(null);
        Check(!mv.DialogOpen && mv.LimitText.Visibility == Visibility.Visible && mv.LimitText.Text == Strings.Get("MonErr_too_many"), "20 件あれば追加を開かず「20 件までです」");

        // 消すと、その対象を出しているタイルも消える
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Monitors = [SshMonitor, BotMonitor],
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "p", Name = "p", Tiles = [new DashTileDef { Id = "t1", Kind = "monitor", MonitorId = "m-ssh", Title = "x" }, new DashTileDef { Id = "t2", Kind = "cpu", Title = "CPU" }] }] },
        }));
        mv.Delete("m-ssh");
        Check(host.Settings.Monitors.Single().Id == "m-bot" && Tiles(host).Single().Id == "t2", "対象を消すと、それを出しているタイルも消える");
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [], Dashboard = new Dashboard() }));
    }

    /// <summary>監視の通知(画面設計書 §5): 異常になった・正常に戻った。不明は覚えない。同じ種類は 60 秒に 1 回まで。</summary>
    private static void CheckMonitorNotices(AppHost host)
    {
        var got = new List<string>();
        host.Notice += got.Add;
        MonitorStatus S(string id, string state, string? reason = null) => new(id, id == "a" ? "サーバ A" : "サーバ B", state, null, reason, []);
        host.CheckMonitorNotices([S("a", "unknown")]);
        host.CheckMonitorNotices([S("a", "ok")]);
        Check(got.Count == 0, "不明 → 正常(最初の確認)では知らせない");
        host.CheckMonitorNotices([S("a", "bad", "timeout")]);
        Check(got.SequenceEqual([Strings.Format("Notify_MonitorBad", "サーバ A", "timeout")]), $"異常になったら知らせる: {string.Join(" | ", got)}");
        host.CheckMonitorNotices([S("a", "unknown")]);
        host.CheckMonitorNotices([S("a", "bad", "timeout")]);
        Check(got.Count == 1, "異常 → 復帰で不明 → 異常 では知らせ直さない");
        host.CheckMonitorNotices([S("a", "ok")]);
        Check(got.Count == 2 && got[1] == Strings.Format("Notify_MonitorOk", "サーバ A"), "異常から正常に戻ったら知らせる");
        host.CheckMonitorNotices([S("a", "ok"), S("b", "bad", "refused")]);
        Check(got.Count == 2, "同じ種類(異常になった)は 60 秒に 1 回まで");
        host.Notice -= got.Add;
    }

    // ===== 写真 =====

    private static Dashboard SampleDashboard() => new()
    {
        Pages =
        [
            new DashPageDef
            {
                Id = "d-main", Name = Strings.Get("Kind_clock") == "Clock" ? "Desk" : "机",
                Tiles =
                [
                    new DashTileDef { Id = "s1", Kind = "clock", Title = Strings.Get("Kind_clock") },
                    new DashTileDef { Id = "s2", Kind = "cpu", Title = "CPU", Unit = "%" },
                    new DashTileDef { Id = "s3", Kind = "memory", Title = Strings.Get("Kind_memory"), Unit = "%" },
                    new DashTileDef { Id = "s4", Kind = "disk", Title = Strings.Format("Dash_DiskTitle", "C:"), Drive = "C:", Unit = "%" },
                    new DashTileDef { Id = "s5", Kind = "net", Title = Strings.Get("Kind_net") },
                    new DashTileDef { Id = "s6", Kind = "monitor", Title = SshMonitor.Name, MonitorId = "m-ssh" },
                    new DashTileDef { Id = "s7", Kind = "monitor", Title = "Old", MonitorId = "m-gone" },
                    new DashTileDef { Id = "s8", Kind = "cpuTemp", Title = Strings.Get("Kind_cpuTemp"), WarnAt = 85, Unit = "\u2103" },
                    new DashTileDef { Id = "s9", Kind = "fan", Title = Strings.Format("Dash_FanTitle", "1"), Fan = "fan:1", Unit = "rpm" },
                    new DashTileDef { Id = "s10", Kind = "quakeList", Title = Strings.Get("Kind_quakeList") },
                ],
            },
            new DashPageDef { Id = "d-server", Name = "Server", Tiles = [new DashTileDef { Id = "s11", Kind = "quakeBanner", Title = Strings.Get("Kind_quakeBanner") }] },
        ],
    };

    /// <summary>P5・P6 の写真(日本語・英語、広い・狭い)。</summary>
    private static void P67Shots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var dv = view.DashboardPage;
        var mv = view.MonitorPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");

        // P5: ページなし
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard(), Monitors = [], SensorHostEnabled = false, QuakeEnabled = false }));
        view.Refresh();
        view.ShowSection(MainView.DashboardSection);
        Shot(stage, W, 800, P("p5-empty"));

        // P5: 見本のページ(タイル 10、指す先の無い監視のタイル 1)、センサー 取得中・地震 受信中(サンドボックス)
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = SampleDashboard(), Monitors = [SshMonitor, BotMonitor, SiteMonitor], SensorHostEnabled = true, QuakeEnabled = true }));
        view.Refresh();
        dv.Refresh(force: true);
        dv.ShowSensorState("ok");
        dv.ShowQuakeState("on", sandbox: true);
        Shot(stage, W, 800, P("p5-dashboard"));
        Shot(stage, W, null, P("p5-dashboard-full"));
        Shot(stage, NarrowW, null, P("p5-dashboard-narrow-full"));

        // P5: ディスクのタイルを変えている途中で、ドライブの誤り。センサーは UAC で断られた・ドライバが無い、地震は受信できていない
        dv.EditTile("s4");
        dv.DriveBox.Text = "CC";
        dv.SaveTile();
        dv.ShowSensorState("driver_missing");
        dv.ShowQuakeState("lost", sandbox: false);
        Shot(stage, W, null, P("p5-edit-error-full"));
        dv.SelectKind("monitor");
        dv.MonitorBox.SelectedItem = null;
        dv.SaveTile();
        dv.SelectKind("cpuTemp");
        Shot(stage, NarrowW, null, P("p5-edit-temp-narrow-full"));
        dv.CancelEdit();
        Await(host.ApplySettingsAsync(host.Settings with { SensorHostEnabled = false }));
        view.Refresh();

        // 確かめの重ね(センサー・地震)
        dv.AskSensors();
        Shot(stage, W, 800, P("p5-confirm-sensor"));
        view.CloseOverlay();
        dv.AskQuake();
        Shot(stage, W, 800, P("p5-confirm-quake"));
        view.CloseOverlay();

        // P6: 表(正常・異常・不明)と直近 60 回、左の一覧に異常 1
        view.ShowSection(MainView.MonitorSection);
        mv.ShowStatuses(SampleStatuses());
        mv.Select("m-ssh");
        view.ShowMonitorBadge(1);
        Shot(stage, W, 800, P("p6-monitor"));
        Shot(stage, W, null, P("p6-monitor-full"));
        Shot(stage, NarrowW, null, P("p6-monitor-narrow-full"));
        mv.Select("m-bot");
        Shot(stage, W, null, P("p6-monitor-bad-full"));

        // P6: 追加の重ね(TCP)・誤り(HTTP)・ファイル
        mv.OpenDialog(null);
        mv.NameBox.Text = "NAS";
        mv.HostBox.Text = "192.168.1.20";
        mv.PortBox.Text = "445";
        Shot(stage, W, 800, P("p6-dialog-tcp"));
        mv.SelectType("http");
        mv.UrlBox.Text = "https://user:pass@example.com/health";
        mv.IntervalBox.Text = "5";
        mv.ShowErrors(["url_userinfo", "bad_interval"]);
        Shot(stage, W, 800, P("p6-dialog-errors"));
        Shot(stage, NarrowW, 800, P("p6-dialog-errors-narrow"));
        mv.CloseDialog();
        mv.OpenDialog("m-bot");
        Shot(stage, W, 800, P("p6-dialog-file"));
        mv.CloseDialog();

        // 本物の DashboardService が偽の口の上で回した状態をそのまま描く(作り物の状態を渡さない)。
        // 監視は 3 つ(名前に down を含む物は偽の監視が失敗を返す、1 回で異常)、センサーはオン(偽のパイプは 1 行も来ない)、地震はオン(偽の接続)
        MonitorDef[] live =
        [
            SshMonitor with { IntervalSec = 10 },
            new() { Id = "m-nas", Name = "NAS (down)", Type = "tcp", Host = "192.168.1.20", Port = 445, IntervalSec = 10, FailThreshold = 1 },
            SiteMonitor with { IntervalSec = 10 },
        ];
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = SampleDashboard(), Monitors = live, SensorHostEnabled = true, QuakeEnabled = true }));
        var settled = false;
        for (var i = 0; i < 120 && !settled; i++) // 起動の直後のずらし(0〜5 秒)とセンサーの 5 秒を待つ(長くて 30 秒)
        {
            Thread.Sleep(250);
            Pump();
            settled = host.Dashboard.Monitors.Count == 3 && host.Dashboard.Monitors.All(m => m.State != "unknown") && host.Dashboard.Sensors.State == "not_running";
        }

        Check(settled, $"本物の DashboardService が偽の口から状態を作る: {string.Join(", ", host.Dashboard.Monitors.Select(m => $"{m.Name}={m.State}"))} センサー={host.Dashboard.Sensors.State}");
        view.ShowSection(MainView.MonitorSection);
        view.RefreshDashboard();
        mv.Select("m-nas");
        Shot(stage, W, 800, P("p6-monitor-live"));
        view.ShowSection(MainView.DashboardSection);
        dv.Refresh(force: true);
        view.RefreshDashboard();
        Shot(stage, W, null, P("p5-dashboard-live-full"));
        Await(host.ApplySettingsAsync(host.Settings with { SensorHostEnabled = false, QuakeEnabled = false }));

        // P6: 空
        view.ShowSection(MainView.MonitorSection);
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [], Dashboard = new Dashboard() }));
        mv.ShowStatuses([]);
        view.ShowMonitorBadge(0);
        Shot(stage, W, 800, P("p6-empty"));

        // 状態の画面(一覧 8 つ・下の行のセンサーと地震)
        view.ShowSection(MainView.StatusSection);
        view.Refresh();
        Shot(stage, W, 760, P("main-nav8"));
        Shot(stage, NarrowW, 760, P("main-nav8-narrow"));

        Await(host.ApplySettingsAsync(host.Settings with { QuakeEnabled = false, SensorHostEnabled = false }));
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
