// アプリの部品の配線: 設定・ログ・identity・台帳を読み、待ち受け(Link)と adb の見回りを始め、認証の済んだ端末を DeskHub(Core)につなぐ。
// 画面からは状態を読み、非常停止・機能のオンとオフ・設定の反映・端末の追加と解除・切断を頼む。Changed は UI 以外のスレッドからも来る。
// パネルの動作は PanelRunner(電源・マイク・非常停止の口は Extras)、ミキサー・パッド・読み取り・写真・ダッシュボードは DeskHub.Attach へ(OS とネットの口は引数で差し替える。Smoke は偽を渡す)。写真の保存と監視の変化は通知にする。
using System.IO;
using System.Net.Sockets;
using DeskSlate.Core;
using Microsoft.Win32;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.App;

public sealed class AppHost : IAsyncDisposable
{
    private const int AdbPollSec = 3; // TabSpan の adbPollSec の既定と同じ(DeskSlate の設定には無い)

    private readonly IClock _clock;
    private bool _lastPanic;
    private ExecRecord? _lastNotified;
    private readonly DataPaths _paths = DataPaths.Resolve();
    private readonly DeviceRegistry _registry;
    private readonly Lock _saveLock = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LinkServer _server;
    private readonly DeskHub _hub;
    private readonly IRunKey _runKey;
    private readonly IAdbRunner _adbRunner;
    private readonly Func<string, Action, IDisposable?> _registerHotKey;
    private readonly IForegroundWatcher _foreground;
    private readonly bool _ownsForeground;
    private readonly SemaphoreSlim _adbGate = new(1, 1); // adb の見回りの作り直しを 1 本ずつにする
    private readonly PhotoReceiver? _photo;
    private readonly Dictionary<string, long> _lastNotice = [];
    private readonly Lock _noticeLock = new();
    private readonly IDisposable _resumeWatch;
    private readonly Dictionary<string, string> _knownMonitorStates = []; // 監視の対象ごとの、最後に分かった状態(ok・bad。unknown は覚えない)
    private readonly Lock _monitorLock = new();
    private readonly Task _dashLoop;
    private readonly Task _mixerWatch;
    private IDisposable? _hotKey;
    private CancellationTokenSource _adbStop = new();
    private Task _adbLoop = Task.CompletedTask;

    /// <param name="runKey">自動起動の書き込み先(既定は HKCU の Run キー)。</param>
    /// <param name="adbRunner">adb を呼ぶ口(既定は本物のプロセス)。</param>
    /// <param name="registerHotKey">ホットキーの登録(既定は RegisterHotKey。登録できなければ null)。UI のスレッドで呼ぶ。</param>
    /// <param name="opener">「開く」の口(既定は Platform の ShellOpener)。</param>
    /// <param name="keys">キーとマウスの注入の口(既定は SendInput)。DeskHub が押したままを覚える口で包む。</param>
    /// <param name="scripts">スクリプトの起動の口(既定はジョブ オブジェクトに入れる JobScriptHost)。</param>
    /// <param name="foreground">前面のアプリの見張り(既定は SetWinEventHook。UI のスレッドで作る)。</param>
    /// <param name="runningApps">「今動いているアプリから足す」の一覧(既定は動いているプロセスの exe 名)。</param>
    /// <param name="audio">既定の再生デバイスの音量の口(既定は Platform の CoreAudioDevice)。</param>
    /// <param name="clipboard">クリップボードに書く口(既定は Platform の WindowsClipboard)。</param>
    /// <param name="metrics">基本の値(既定は Platform の SystemMetrics)。</param>
    /// <param name="probes">監視の 1 回分(既定は Platform の Monitors.NetProbe)。</param>
    /// <param name="sensors">SensorHost のパイプを読む口(既定は Platform の SensorPipeClient)。</param>
    /// <param name="sensorTask">SensorHost のタスクの登録と削除(既定は Platform の SensorTask。UAC が出る)。</param>
    /// <param name="quake">P2P地震情報の口(既定は Platform の Quake.P2PQuakeSocket)。</param>
    /// <param name="watchResume">スリープからの復帰を知らせる口(既定は SystemEvents.PowerModeChanged)。返した物を Dispose で外す。</param>
    /// <param name="power">電源の動作の口(既定は Platform の PowerControl。本当にロック・スリープする)。</param>
    /// <param name="mic">既定の録音デバイスのミュートの口(既定は Platform の Microphone)。</param>
    /// <param name="windowApps">ページの切り替えの決まりで選ぶ、窓を持つアプリの一覧(既定は Platform の RunningApps.WindowApps。依頼者の窓の題を読む)。</param>
    /// <param name="nowPlaying">再生中の曲(既定は Platform の WindowsNowPlaying。依頼者の曲の題を読む)。</param>
    /// <param name="icons">exe のアイコンの PNG(既定は Platform の ExeIconSource)。</param>
    /// <param name="focus">開く・app の FocusIfRunning で窓を前へ出す口(既定は Platform の WindowFocus。本当に前面を変える)。</param>
    public AppHost(IRunKey? runKey = null, IAdbRunner? adbRunner = null, Func<string, Action, IDisposable?>? registerHotKey = null, IClock? clock = null,
        IShellOpener? opener = null, IKeySender? keys = null, IScriptHost? scripts = null, IForegroundWatcher? foreground = null,
        Func<IReadOnlyList<string>>? runningApps = null, IAudioDevice? audio = null, IClipboard? clipboard = null,
        IMetricsSource? metrics = null, IProbeNet? probes = null, ISensorClient? sensors = null, ISensorTask? sensorTask = null, IQuakeSocket? quake = null,
        Func<Action, IDisposable>? watchResume = null, IPowerControl? power = null, IMicrophone? mic = null,
        Func<IReadOnlyList<WindowApp>>? windowApps = null,
        INowPlaying? nowPlaying = null, IIconSource? icons = null, IWindowFocus? focus = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _runKey = runKey ?? new RegistryRunKey();
        _adbRunner = adbRunner ?? new ProcessAdbRunner();
        _registerHotKey = registerHotKey ?? HotKey.TryRegister;
        // Platform の本物は、引数が null のとき(App の本番の起動)だけ作る。Smoke と --shots は必ず偽を渡す
        opener ??= new ShellOpener();
        keys ??= new SendInputKeySender();
        scripts ??= new JobScriptHost();
        audio ??= new CoreAudioDevice();
        clipboard ??= new WindowsClipboard();
        metrics ??= new SystemMetrics();
        probes ??= new NetProbe();
        sensors ??= new SensorPipeClient();
        sensorTask ??= new SensorTask();
        quake ??= new P2PQuakeSocket();
        power ??= new PowerControl();
        mic ??= new Microphone();
        nowPlaying ??= new WindowsNowPlaying();
        icons ??= new ExeIconSource();
        focus ??= new WindowFocus();
        Icons = icons;
        SensorTask = sensorTask;
        QuakeSandbox = Environment.GetEnvironmentVariable(QuakeSandboxVariable) == "1";
        _ownsForeground = foreground is null;
        _foreground = foreground ?? new ForegroundWatcher();
        RunningExeNames = runningApps ?? RunningApps.ExeNames;
        WindowApps = windowApps ?? RunningApps.WindowApps;
        Log = new FileLog(_paths.LogDir, _clock);
        Log.DeleteOld();
        var store = new SettingsStore(_paths.Settings, _clock);
        var (settings, brokenSettings) = store.Load();
        if (brokenSettings is not null)
        {
            // 壊れた設定は、非常停止を入れて始める(FR-4 を FR-30 より先にする。依頼者の判断 2026-11-26)。保存は Normalize の後の初めての変更の時
            settings = settings with { Panic = true };
            SettingsBroken = true;
            Log.Write($"設定を読めないので既定値で、非常停止を入れて始める(元のファイルは {Path.GetFileName(brokenSettings)})");
        }

        // PanelRunner は DeskHub.Keys(押したままを覚え、非常停止で離す口。INV-10)で送る。DeskHub と互いに要るので、DeskHub には後から引く口を渡す
        _hub = new DeskHub(settings, store, new LateRunner(() => Runner!), new NoRunners(), keys, _clock, Log.Write, () => _foreground.Current);
        _lastPanic = settings.Panic;
        _hub.Changed += () =>
        {
            // 画面設計書 §5: 非常停止を入れたら知らせる(戻し方のホットキーも出す)
            var panic = _hub.Settings.Panic;
            if (panic && !_lastPanic)
            {
                Notify("panic", Strings.Format("Notify_Panic", _hub.Settings.PanicHotkey));
            }

            _lastPanic = panic;
            SettingsBroken &= panic; // 非常停止を解いたら、壊れていた知らせも消す
            Changed?.Invoke();
        };
        Runner = new PanelRunner(() => _hub.Settings, opener, _hub.Keys, scripts, () => _foreground.Current, _clock, Log.Write);
        Runner.RecentChanged += () =>
        {
            // 画面設計書 §5: スクリプトが承認待ちで断られたら知らせる(新しい記録の 1 件目だけ見る)
            if (Runner.Recent is [{ Result: Reasons.NotApproved } latest, ..] && latest != _lastNotified)
            {
                _lastNotified = latest;
                Notify("not_approved", Strings.Format("Notify_NotApproved", latest.Label));
            }

            Changed?.Invoke();
        };
        _foreground.Changed += OnForegroundChanged;

        // Phase 3〜5 の部品(押す口は DeskHub.Keys = 押したままを覚え、非常停止で離す口)。つないだ直後の 1 回を逃さないよう、待ち受けより先に付ける
        Mixer = new MixerService(audio, () => _hub.Settings, Log.Write) { Save = _hub.UpdateAsync };
        Mixer.Changed += () => Changed?.Invoke();
        _mixerWatch = Task.Run(() => WatchMixerAsync(_stop.Token));
        var pad = new PadTranslator(_hub.Keys, () => _hub.Settings, _clock);
        var scan = new ScanService(_hub.Keys, clipboard, () => _hub.Settings, Log.Write) { Slot = Runner.Slot };
        _photo = new PhotoReceiver(() => _hub.Settings, clipboard, _clock, Log.Write, OnPhotoSaved);
        Dashboard = new DashboardService(() => _hub.Settings, metrics, probes, sensors, quake, _clock, Log.Write, QuakeSandbox) { NowPlaying = nowPlaying };
        Dashboard.Changed += OnDashboardChanged;
        _dashLoop = Task.Run(() => RunDashboardAsync(Dashboard, _stop.Token));

        var hold = new HoldKeys(_hub.Keys, () => _hub.Settings, () => _foreground.Current, _clock, Log.Write, Runner.Slot); // 押している間だけのキー(打ち込みの枠は Runner と同じ物)
        // マイクは mute:mic の値にも使う(Extras と同じ物)。再生中の曲・exe のアイコン・クリップボードを読む口・動いている exe は目玉の 4 機能(2026-11-29)
        _hub.Attach(new DeskServices(Mixer, pad, scan, _photo, Dashboard, Mic: mic, Hold: hold,
            NowPlaying: nowPlaying, Icons: icons, Clipboard: clipboard, RunningExes: RunningExeNames));

        // 新しい種類の動作の口(ミキサーとマイクは上と同じ物)。非常停止は入れるだけ(解く口は渡さない。D-11)。窓を前へ出す口と、トグルの次の側を決める状態
        Runner.Extras = new PanelExtras(power, mic, Mixer, _hub.ShowPageAsync, _hub.ShowTabAsync, () => _hub.SetPanicAsync(true), focus, _hub.LiveStateOf);
        _resumeWatch = (watchResume ?? WatchPowerResume)(OnResume);

        var (identity, created, brokenIdentity) = Identity.LoadOrCreate(_paths.Identity, _clock);
        var (entries, brokenDevices) = DeviceStore.Load(_paths.Devices, _clock);
        PairingDataLost = brokenIdentity is not null || brokenDevices is not null;
        _registry = new DeviceRegistry(created ? [] : entries);
        if (created)
        {
            SaveDevices(); // 鍵を作り直したので台帳を空にする
        }

        _server = new LinkServer(new LinkOptions { Port = settings.Port, LanEnabled = settings.LanEnabled, AppVersion = typeof(AppHost).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
            identity, _registry, SaveDevices, new AuthThrottle(_clock), _clock, Log.Write, (s, ct) => _hub.RunSessionAsync(s.SendAsync, s.Incoming, ct));
        _server.Changed += () => Changed?.Invoke();
        try
        {
            _server.Start();
        }
        catch (SocketException ex)
        {
            PortUnavailable = true;
            Log.Write($"ポート {settings.Port} を使えない: {ex.SocketErrorCode}");
        }

        if (settings.UsbEnabled)
        {
            _adbLoop = StartAdbAsync(_adbStop.Token);
        }

        RegisterHotKey();
    }

    public FileLog Log { get; }

    public Settings Settings => _hub.Settings;

    public bool PortUnavailable { get; private set; }

    public bool PairingDataLost { get; }

    /// <summary>設定を読めず、既定値に非常停止を入れて始めた。</summary>
    public bool SettingsBroken { get; private set; }

    public bool AdbMissing { get; private set; }

    public AdbWatcher? Watcher { get; private set; }

    public bool HotKeyFailed { get; private set; }

    public LinkSession? Session => _server.Active;

    /// <summary>パネルのボタンの実行器(画面の「試す」と実行の記録)。</summary>
    public PanelRunner Runner { get; }

    /// <summary>前面のアプリの exe 名(小文字)。取れないときは null。</summary>
    public string? ForegroundExe => _foreground.Current;

    /// <summary>今動いているアプリの exe 名(小文字、名前順)。</summary>
    public Func<IReadOnlyList<string>> RunningExeNames { get; }

    /// <summary>窓を持つアプリ(exe 名と窓の題。手前の窓から)。</summary>
    public Func<IReadOnlyList<WindowApp>> WindowApps { get; }

    /// <summary>exe のアイコンの PNG(DeskHub に渡した物と同じ口)。PC の編集の画面の盤で、記号 exe のボタンの絵に読む。</summary>
    public IIconSource Icons { get; }

    public IReadOnlyList<DeviceEntry> Devices => _registry.Entries;

    /// <summary>状態が変わった(UI 以外のスレッドからも来る)。</summary>
    public event Action? Changed;

    /// <summary>PC 側の通知の本文(画面設計書 §5。題は DeskSlate)。同じ種類は 60 秒に 1 回まで。UI 以外のスレッドからも来る。</summary>
    public event Action<string>? Notice;

    /// <summary>音量ミキサー(P4 が AllRows を読む)。合流までは null のことがある。</summary>
    public MixerService? Mixer { get; }

    /// <summary>環境変数がこの値 "1" なら、地震はサンドボックスにつなぐ(INV-9)。</summary>
    public const string QuakeSandboxVariable = "DESKSLATE_QUAKE_SANDBOX";

    /// <summary>ダッシュボード(P5・P6 が状態を読む)。</summary>
    public DashboardService Dashboard { get; }

    /// <summary>SensorHost のタスクの登録と削除(P5 のスイッチからだけ呼ぶ。UAC が出る)。</summary>
    public ISensorTask SensorTask { get; }

    /// <summary>地震をサンドボックスにつないでいるか(DESKSLATE_QUAKE_SANDBOX=1)。</summary>
    public bool QuakeSandbox { get; }

    /// <summary>ダッシュボードの状態が変わった(1 秒ごとにも来る。UI 以外のスレッドから)。P5・P6・下の行だけを描き直す。</summary>
    public event Action? DashboardChanged;

    /// <summary>スリープから戻った(§10): 監視を見直し、地震をつなぎ直す(中身は DashboardService)。</summary>
    public void OnResume()
    {
        Log.Write("スリープから戻った");
        Dashboard.OnResume();
    }

    /// <summary>既定の復帰の口: SystemEvents.PowerModeChanged の Resume だけを拾う(static の事なので Dispose で外す)。</summary>
    private static IDisposable WatchPowerResume(Action resumed)
    {
        void OnPower(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                resumed();
            }
        }

        SystemEvents.PowerModeChanged += OnPower;
        return new Unsubscriber(() => SystemEvents.PowerModeChanged -= OnPower);
    }

    private sealed class Unsubscriber(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>値の取得・監視・センサー・地震の見回りを、アプリの寿命の間回す。</summary>
    private async Task RunDashboardAsync(DashboardService dash, CancellationToken ct)
    {
        try
        {
            await dash.RunAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 終了
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Write($"ダッシュボードの見回りが止まった: {ex.GetType().Name}"); // 終了を止めない
        }
    }

    /// <summary>
    /// デバイスで自動切り替え(mixerAutoPreset、既定 偽)がオンの間だけ、端末も PC のミキサーの画面も無くても 1 秒ごとにミキサーを読み直す
    /// (既定の再生デバイスが替わったのに気づくため。今のプリセットへの書き戻しもこの間は動く)。オフの間は何もしない。
    /// </summary>
    private async Task WatchMixerAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                if (Settings is { MixerAutoPreset: true, Features.Mixer: true })
                {
                    Mixer?.Refresh();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 終了
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Write($"ミキサーの見回りが止まった: {ex.GetType().Name}"); // 終了を止めない
        }
    }

    private void OnDashboardChanged()
    {
        CheckMonitorNotices(Dashboard.Monitors);
        DashboardChanged?.Invoke();
    }

    /// <summary>
    /// 監視の通知(画面設計書 §5): 異常になった・異常から正常に戻った。同じ種類は 60 秒に 1 回まで。
    /// 仮決め: 不明(起動の直後・復帰の直後)は覚えず、最後に分かった状態と比べる(異常 → 復帰で不明 → 異常 では知らせ直さない)。
    /// 消した対象の分は残す(ID は作り直さないので、残っても当たらない。数は 20 件 × 消した回数で小さい)。
    /// </summary>
    internal void CheckMonitorNotices(IReadOnlyList<MonitorStatus> now)
    {
        var notices = new List<(string Kind, string Text)>();
        lock (_monitorLock)
        {
            foreach (var m in now)
            {
                if (m.State is not ("ok" or "bad"))
                {
                    continue;
                }

                var before = _knownMonitorStates.GetValueOrDefault(m.Id);
                _knownMonitorStates[m.Id] = m.State;
                if (m.State == "bad" && before != "bad")
                {
                    notices.Add(("monitor-bad", Strings.Format("Notify_MonitorBad", m.Name, m.LastReason ?? "-")));
                }
                else if (m.State == "ok" && before == "bad")
                {
                    notices.Add(("monitor-ok", Strings.Format("Notify_MonitorOk", m.Name)));
                }
            }
        }

        foreach (var (kind, text) in notices)
        {
            Notify(kind, text);
        }
    }

    private static readonly TimeSpan NoticeGap = TimeSpan.FromSeconds(60);

    /// <summary>通知を出す(同じ kind は 60 秒に 1 回まで)。出したら真。</summary>
    internal bool Notify(string kind, string text)
    {
        var now = _clock.NowUs;
        lock (_noticeLock)
        {
            if (_lastNotice.TryGetValue(kind, out var last) && now - last < (long)NoticeGap.TotalMicroseconds)
            {
                return false;
            }

            _lastNotice[kind] = now;
        }

        Notice?.Invoke(text);
        return true;
    }

    /// <summary>PhotoReceiver が保存した(受け取りのスレッドから来る)。</summary>
    internal void OnPhotoSaved(string fileName) => Notify("photo", Strings.Format("Notify_PhotoSaved", fileName));

    /// <summary>
    /// P4 が出ている間に mixerPollMs ごとに呼ぶ。音のセッションを読み直す(DeskHub はつないでいて機能がオンの間しか読まないため)。
    /// DeskHub は Refresh の戻り値でなく送った物との差で MixerState を送るので、画面から読み直しても端末への送りは欠けない。
    /// </summary>
    public void RefreshMixer() => Mixer?.Refresh();

    /// <summary>
    /// トレイと画面の状態。仮決め: 重なったときは、操作を止めている → 問題あり → 接続中 → 待機 の順に出す
    /// (非常停止は利用者が自分で入れた安全の状態なので、いちばん目立たせる)。
    /// </summary>
    public TrayState State =>
        Settings.Panic ? TrayState.Stopped
        : PortUnavailable || Watcher is { ReverseFailing: true } ? TrayState.Problem
        : Session is not null ? TrayState.Connected
        : TrayState.Waiting;

    public Task SetPanicAsync(bool on) => _hub.SetPanicAsync(on);

    public Task TogglePanicAsync() => _hub.SetPanicAsync(!Settings.Panic);

    /// <summary>「試す」でトグルが成功した: 端末の押下と同じく On を反転して保存し、PanelLayout を送り直す(DeskHub)。</summary>
    public Task ToggleDoneAsync(string buttonId, bool wasOn) => _hub.ToggleDoneAsync(buttonId, wasOn);

    /// <summary>
    /// ボタンの Live の今の状態(真 = 点いている。状態を持たない元・分からない時は null)。
    /// 「試す」でトグルを実行する前に PanelRunner.IsOn(ボタン, LiveStateOf) で実行する側を知り、成功したらそれを ToggleDoneAsync の wasOn に渡す。
    /// </summary>
    public bool? LiveStateOf(string live) => _hub.LiveStateOf(live);

    /// <summary>設定を保存し、効く物に反映する(値は変えた時点で呼ぶ)。features と panic の変化は DeskHub が端末へ送る。</summary>
    public async Task ApplySettingsAsync(Settings next)
    {
        var prev = Settings;
        await _hub.UpdateAsync(_ => next).ConfigureAwait(true); // 続きのホットキーの登録は UI のスレッドで
        next = Settings;
        if (prev.PanicHotkey != next.PanicHotkey)
        {
            RegisterHotKey();
        }

        if (prev.StartWithWindows != next.StartWithWindows)
        {
            ApplyRunKey(next.StartWithWindows);
        }

        if ((prev.UsbEnabled, prev.AdbPath) != (next.UsbEnabled, next.AdbPath))
        {
            _ = RestartAdbAsync();
        }

        if ((prev.Port, prev.LanEnabled) != (next.Port, next.LanEnabled))
        {
            _ = ReconfigureAsync(next, prev.Port != next.Port);
        }

        // language は次の起動から。autoLaunchAndroidApp は読む側が毎回 Settings を見る
        Changed?.Invoke();
    }

    private async Task ReconfigureAsync(Settings next, bool portChanged)
    {
        try
        {
            await _server.ReconfigureAsync(next.Port, next.LanEnabled).ConfigureAwait(false);
            PortUnavailable = false;
            Log.Write($"待ち受けを作り直した(ポート {next.Port}、LAN {(next.LanEnabled ? "オン" : "オフ")})");
        }
        catch (SocketException ex)
        {
            PortUnavailable = true;
            Log.Write($"ポート {next.Port} を使えない: {ex.SocketErrorCode}");
        }

        if (portChanged)
        {
            await RestartAdbAsync().ConfigureAwait(false); // reverse のポートも変わる
        }

        Changed?.Invoke();
    }

    public async Task UnpairAsync(string deviceId)
    {
        await _server.UnpairAsync(deviceId).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public IDisposable OpenPairing(Func<PairingPrompt, CancellationToken, Task<bool>> decide) => _server.OpenPairing(decide);

    public Task DisconnectAsync() => _server.DisconnectAsync();

    private void RegisterHotKey()
    {
        _hotKey?.Dispose();
        _hotKey = _registerHotKey(Settings.PanicHotkey, () => _ = TogglePanicAsync());
        HotKeyFailed = _hotKey is null;
        if (HotKeyFailed)
        {
            Log.Write($"ホットキー {Settings.PanicHotkey} を登録できない");
        }
    }

    private void ApplyRunKey(bool enabled)
    {
        try
        {
            StartupRegistration.Apply(_runKey, enabled, Environment.ProcessPath ?? "");
            Log.Write($"Windows の起動時に開始する: {(enabled ? "オン" : "オフ")}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write($"自動起動の設定を書けない: {ex.GetType().Name}");
        }
    }

    private async Task RestartAdbAsync()
    {
        await _adbGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _adbStop.CancelAsync().ConfigureAwait(false);
            await _adbLoop.ConfigureAwait(false);
            if (Watcher is { } w)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await w.RemoveAllAsync(cleanup.Token).ConfigureAwait(false);
            }

            Watcher = null;
            AdbMissing = false;
            _adbStop.Dispose();
            _adbStop = new CancellationTokenSource();
            if (Settings.UsbEnabled && !_stop.IsCancellationRequested)
            {
                _adbLoop = StartAdbAsync(_adbStop.Token);
            }
        }
        finally
        {
            _adbGate.Release();
        }

        Changed?.Invoke();
    }

    private async Task StartAdbAsync(CancellationToken ct)
    {
        try
        {
            var adb = await AdbLocator.FindAsync(Settings.AdbPath, Environment.GetEnvironmentVariable("PATH"),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _adbRunner, ct).ConfigureAwait(false);
            if (adb is null)
            {
                AdbMissing = true;
                Log.Write("adb が見つからない");
                Changed?.Invoke();
                return;
            }

            Watcher = new AdbWatcher(_adbRunner, adb, Settings.Port, () => Settings.AutoLaunchAndroidApp && _registry.Entries.Count > 0, Log.Write);
            Watcher.Changed += () => Changed?.Invoke();
            Changed?.Invoke();
            await Watcher.RunAsync(TimeSpan.FromSeconds(AdbPollSec), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 止めた(USB を切った・adb の設定を変えた・終了)
        }
    }

    /// <summary>前面のアプリが変わった: ページの切り替え(ShowPage)を DeskHub に頼み、帯を描き直す。</summary>
    private void OnForegroundChanged(string? exe)
    {
        _ = _hub.ForegroundChangedAsync(exe);
        Changed?.Invoke();
    }

    /// <summary>DeskHub に渡す実行器の口。DeskHub の後に作る PanelRunner へ回す。</summary>
    private sealed class LateRunner(Func<IActionRunner> runner) : IActionRunner
    {
        public Operation? KindOf(string buttonId) => runner().KindOf(buttonId);

        public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) => runner().RunAsync(press, ct);
    }

    private void SaveDevices()
    {
        lock (_saveLock)
        {
            DeviceStore.Save(_paths.Devices, _registry.Entries);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _hotKey?.Dispose();
        _resumeWatch.Dispose();
        // 画面設計書 §3.1・仕様書 §10: 実行中のスクリプトを終わらせ、押したままのキーとボタンを離してから閉じる
        _foreground.Changed -= OnForegroundChanged;
        Runner.KillRunning();
        _hub.Keys.ReleaseAll();
        if (_ownsForeground && _foreground is IDisposable watcher)
        {
            watcher.Dispose();
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await _adbGate.WaitAsync().ConfigureAwait(false); // 作り直しの途中なら終わるのを待つ
        await _adbStop.CancelAsync().ConfigureAwait(false);
        await _server.DisposeAsync().ConfigureAwait(false); // Bye(shutdown)
        _photo?.Dispose(); // 途中の写真の .part を消す
        await _dashLoop.ConfigureAwait(false); // _stop で止まる(地震の接続も閉じる)
        await _mixerWatch.ConfigureAwait(false);
        Dashboard.Dispose();
        await _adbLoop.ConfigureAwait(false);
        if (Watcher is { } w)
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await w.RemoveAllAsync(cleanup.Token).ConfigureAwait(false);
        }

        _server.Identity.Dispose();
        _adbStop.Dispose();
        _stop.Dispose();
    }
}
