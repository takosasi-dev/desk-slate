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

    /// <summary>使えなかった物(adb・待ち受けのポート・台帳の保存)をやり直す間隔。確かめだけが短くする。</summary>
    internal static TimeSpan RetryEvery { get; set; } = TimeSpan.FromSeconds(30);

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
    private readonly IShellOpener _opener;
    private readonly ExtTileWatcher _extWatcher;
    private readonly Task _extLoop;
    private readonly Task _mixerWatch;
    private readonly Task _timerLoop;
    private readonly SoundBoard? _sounds; // 鳴っている音(終わる時に止める)
    private readonly Task _retryLoop;
    private readonly Task _obsLoop;
    private (ObsLink Link, string Names) _shownObs; // 画面に知らせた、OBS のつながりと一覧
    private bool _devicesUnsaved; // _saveLock の中で書く
    private IDisposable? _hotKey;
    private CancellationTokenSource _adbStop = new();
    private Task _adbLoop = Task.CompletedTask;
    private volatile Connection? _connection;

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
    /// <param name="sounds">音のファイルを鳴らす口(既定は Platform の SoundPlayer。本当に鳴る)。</param>
    /// <param name="obs">OBS との線の口(既定は Platform の Obs.ObsSocket。設定の Obs.Enabled の間だけ、この PC の中の OBS につなぐ)。</param>
    /// <param name="weather">天気サービスの口(既定は Platform の Weather.OpenMeteoSource。外へ出る)。</param>
    public AppHost(IRunKey? runKey = null, IAdbRunner? adbRunner = null, Func<string, Action, IDisposable?>? registerHotKey = null, IClock? clock = null,
        IShellOpener? opener = null, IKeySender? keys = null, IScriptHost? scripts = null, IForegroundWatcher? foreground = null,
        Func<IReadOnlyList<string>>? runningApps = null, IAudioDevice? audio = null, IClipboard? clipboard = null,
        IMetricsSource? metrics = null, IProbeNet? probes = null, ISensorClient? sensors = null, ISensorTask? sensorTask = null, IQuakeSocket? quake = null,
        Func<Action, IDisposable>? watchResume = null, IPowerControl? power = null, IMicrophone? mic = null,
        Func<IReadOnlyList<WindowApp>>? windowApps = null,
        INowPlaying? nowPlaying = null, IIconSource? icons = null, IWindowFocus? focus = null, ISoundPlayer? sounds = null, IObsSocket? obs = null, IWeatherSource? weather = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _runKey = runKey ?? new RegistryRunKey();
        _adbRunner = adbRunner ?? new ProcessAdbRunner();
        _registerHotKey = registerHotKey ?? HotKey.TryRegister;
        // Platform の本物は、引数が null のとき(App の本番の起動)だけ作る。Smoke と --shots は必ず偽を渡す
        _opener = opener ??= new ShellOpener();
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
        sounds ??= new SoundPlayer(line => Log!.Write(line)); // Log を作るのはこの後(呼ばれるのは鳴らす時)
        obs ??= new ObsSocket();
        weather ??= new OpenMeteoSource();
        Icons = icons;
        Pictures = new PictureStore(_paths.Icons);
        SensorTask = sensorTask;
        QuakeSandbox = Environment.GetEnvironmentVariable(QuakeSandboxVariable) == "1";
        _ownsForeground = foreground is null;
        _foreground = foreground ?? new ForegroundWatcher();
        RunningExeNames = runningApps ?? RunningApps.ExeNames;
        WindowApps = windowApps ?? RunningApps.WindowApps;
        AudioOutputs = audio.Outputs;
        Log = new FileLog(_paths.LogDir, _clock);
        var store = new SettingsStore(_paths.Settings, _clock);
        var (settings, brokenSettings) = store.Load();
        if (brokenSettings is not null)
        {
            // 壊れた設定は、非常停止を入れて始める(FR-4 を FR-30 より先にする。依頼者の判断 2026-11-26)。保存は Normalize の後の初めての変更の時
            settings = settings with { Panic = true };
            SettingsBroken = true;
            Log.Write($"設定を読めないので既定値で、非常停止を入れて始める(元のファイルは {Path.GetFileName(brokenSettings)})");
        }

        Backups = new SettingsBackup(_paths.Settings, _clock, Log.Write);
        Backups.TakeAtStart(settings, Version); // 最初の保存より前に取る(壊れた設定を除けた時は、ファイルが無いので取らない)

        // PanelRunner は DeskHub.Keys(押したままを覚え、非常停止で離す口。INV-10)で送る。DeskHub と互いに要るので、DeskHub には後から引く口を渡す
        _hub = new DeskHub(settings, store, new LateRunner(() => Runner!), new NoRunners(), keys, _clock, Log.Write, () => _foreground.Current);
        _lastPanic = settings.Panic;
        if (settings.Panel.Pages.Sum(p => p.Buttons.Count(b => b.Action is UnknownAction || b.LongAction is UnknownAction)) is > 0 and var unreadable)
        {
            Log.Write($"読めない動作のボタンが {unreadable} 個ある(中身は変えずに残す。押すと「見つかりません」)");
        }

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
        Mixer = new MixerService(audio, () => _hub.Settings, Log.Write) { Save = _hub.UpdateAsync, Unsaved = () => _hub.SaveFailed, Mic = mic, Icons = icons };
        Mixer.Changed += () => Changed?.Invoke();
        _mixerWatch = Task.Run(() => Loops.KeepAsync("ミキサーの見回り", WatchMixerAsync, Log.Write, _stop.Token));
        var pad = new PadTranslator(_hub.Keys, () => _hub.Settings, _clock);
        var scan = new ScanService(_hub.Keys, clipboard, () => _hub.Settings, Log.Write) { Slot = Runner.Slot };
        _photo = new PhotoReceiver(() => _hub.Settings, clipboard, _clock, Log.Write, OnPhotoSaved);
        Ext = new ExtTileStore(Log.Write);
        _extWatcher = new ExtTileWatcher(ExtFolder, Ext, () => _hub.Settings.Features.Ext, _clock, Log.Write);
        _extLoop = Task.Run(() => Loops.KeepAsync("外部タイルの見張り", _extWatcher.RunAsync, Log.Write, _stop.Token)); // 機能がオフの間はフォルダに触らない
        Dashboard = new DashboardService(() => _hub.Settings, metrics, probes, sensors, quake, _clock, Log.Write, QuakeSandbox, weather: weather)
        {
            NowPlaying = nowPlaying,
            Ext = Ext,
            English = () => Strings.Culture.TwoLetterISOLanguageName == "en",
        };
        Dashboard.Changed += OnDashboardChanged;
        _dashLoop = Dashboard.RunAsync(_stop.Token);

        var hold = new HoldKeys(_hub.Keys, () => _hub.Settings, () => _foreground.Current, _clock, Log.Write, Runner.Slot, mic); // 押している間だけのキーとマイク(打ち込みの枠は Runner と同じ物)
        _sounds = sounds is null ? null : new SoundBoard(sounds, audio);
        var timers = new ButtonTimers(_clock);
        timers.Finished += OnTimerFinished;
        _timerLoop = Task.Run(() => Loops.KeepAsync("タイマー", timers.RunAsync, Log.Write, _stop.Token));
        var client = new ObsClient(obs, () => _hub.Settings.Obs, ObsPassword.Unprotect, _clock, Log.Write);
        Obs = client;
        _hub.Changed += client.SettingsChanged;
        client.Changed += OnObsChanged;
        _obsLoop = Task.Run(() => Loops.KeepAsync("OBS のつなぎ", client.RunAsync, Log.Write, _stop.Token));
        // マイクは mute:mic の値にも使う(Extras と同じ物)。再生中の曲・exe のアイコン・クリップボードを読む口・動いている exe は目玉の 4 機能(2026-11-29)
        _hub.Attach(new DeskServices(Mixer, pad, scan, _photo, Dashboard, Mic: mic, Hold: hold,
            NowPlaying: nowPlaying, Icons: icons, Clipboard: clipboard, RunningExes: RunningExeNames, Pictures: Pictures.Read, Sounds: _sounds, Timers: timers, Obs: client));

        // 新しい種類の動作の口(ミキサーとマイクは上と同じ物)。非常停止は入れるだけ(解く口は渡さない。D-11)。窓を前へ出す口と、トグルの次の側を決める状態
        Runner.Extras = new PanelExtras(power, mic, Mixer, _hub.ShowPageAsync, _hub.ShowTabAsync, () => _hub.SetPanicAsync(true), focus, _hub.LiveStateOf,
            _sounds, timers, _hub.CountAsync, client);
        _resumeWatch = (watchResume ?? WatchPowerResume)(OnResume);

        var (identity, created, brokenIdentity) = Identity.LoadOrCreate(_paths.Identity, _clock);
        var (entries, brokenDevices) = DeviceStore.Load(_paths.Devices, _clock);
        PairingDataLost = brokenIdentity is not null || brokenDevices is not null;
        _registry = new DeviceRegistry(created ? [] : entries);
        if (created)
        {
            SaveDevices(); // 鍵を作り直したので台帳を空にする
        }

        _server = new LinkServer(new LinkOptions { Port = settings.Port, LanEnabled = settings.LanEnabled, AppVersion = Version },
            identity, _registry, SaveDevices, new AuthThrottle(_clock), _clock, Log.Write, RunSessionAsync);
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
            _adbLoop = Loops.KeepAsync("adb の見回り", StartAdbAsync, Log.Write, _adbStop.Token);
        }

        RegisterHotKey();
        _retryLoop = Task.Run(() => Loops.KeepAsync("やり直しの見回り", RetryAsync, Log.Write, _stop.Token));
    }

    public FileLog Log { get; }

    public Settings Settings => _hub.Settings;

    public bool PortUnavailable { get; private set; }

    /// <summary>LAN がオンなのに、端末からの探索(UDP)を受けられない。アドレスを手で入れればつながる(自動でやり直している)。</summary>
    public bool DiscoveryUnavailable => _server.DiscoveryFailed;

    public bool PairingDataLost { get; }

    /// <summary>設定を読めず、既定値に非常停止を入れて始めた。</summary>
    public bool SettingsBroken { get; private set; }

    public bool AdbMissing { get; private set; }

    /// <summary>設定か台帳をファイルに書けていない(自動でやり直している。このまま終わると元に戻る)。</summary>
    public bool SaveFailed => _hub.SaveFailed || _devicesUnsaved;

    public AdbWatcher? Watcher { get; private set; }

    public bool HotKeyFailed { get; private set; }

    public LinkSession? Session => _server.Active;

    /// <summary>つないでからの時間。つないでいなければ null。</summary>
    public TimeSpan? ConnectedFor => Session is not { } s ? null
        : _connection is { } c && c.Session == s ? TimeSpan.FromMicroseconds(_clock.NowUs - c.SinceUs)
        : TimeSpan.Zero;

    /// <summary>端末から来た操作の結果(メモリの中だけ。状態の画面の「最近の操作」)。</summary>
    public RecentOps Recent => _hub.Recent;

    /// <summary>設定の控え(設定の画面の一覧)。</summary>
    public SettingsBackup Backups { get; }

    /// <summary>アプリの版(アセンブリの版の 3 桁)。</summary>
    public static string Version { get; } = typeof(AppHost).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>メインの窓の大きさの覚え(MainWindow が読み書きする)。</summary>
    internal string WindowFile => Path.Combine(_paths.DataDir, "window.json");

    /// <summary>パネルのボタンの実行器(画面の「試す」と実行の記録)。</summary>
    public PanelRunner Runner { get; }

    /// <summary>前面のアプリの exe 名(小文字)。取れないときは null。</summary>
    public string? ForegroundExe => _foreground.Current;

    /// <summary>今動いているアプリの exe 名(小文字、名前順)。</summary>
    public Func<IReadOnlyList<string>> RunningExeNames { get; }

    /// <summary>窓を持つアプリ(exe 名と窓の題。手前の窓から)。</summary>
    public Func<IReadOnlyList<WindowApp>> WindowApps { get; }

    /// <summary>今つながっている再生デバイス(パネルの編集で、音を出す先と切り替える先に選ぶ)。</summary>
    public Func<IReadOnlyList<AudioOutput>> AudioOutputs { get; }

    /// <summary>exe のアイコンの PNG(DeskHub に渡した物と同じ口)。PC の編集の画面の盤で、記号 exe のボタンの絵に読む。</summary>
    public IIconSource Icons { get; }

    /// <summary>ボタンに出す自分の画像のしまい場所(設定の隣の icons)。</summary>
    public PictureStore Pictures { get; }

    public IReadOnlyList<DeviceEntry> Devices => _registry.Entries;

    /// <summary>状態が変わった(UI 以外のスレッドからも来る)。</summary>
    public event Action? Changed;

    /// <summary>PC 側の通知の本文(画面設計書 §5。題は DeskSlate)。同じ種類は 60 秒に 1 回まで。UI 以外のスレッドからも来る。</summary>
    public event Action<string>? Notice;

    /// <summary>音量ミキサー(P4 が AllRows を読む)。合流までは null のことがある。</summary>
    public MixerService? Mixer { get; }

    /// <summary>OBS の操作(「設定」の札が様子を、パネルの編集が場面と入力の一覧を読む)。</summary>
    public IObsControl Obs { get; }

    /// <summary>環境変数がこの値 "1" なら、地震はサンドボックスにつなぐ(INV-9)。</summary>
    public const string QuakeSandboxVariable = "DESKSLATE_QUAKE_SANDBOX";

    /// <summary>ダッシュボード(P5・P6 が状態を読む)。</summary>
    public DashboardService Dashboard { get; }

    /// <summary>外部タイル(追補1)の覚え。見張りが書き、「外部タイル」の画面とダッシュボードの編集が読む。</summary>
    public ExtTileStore Ext { get; }

    /// <summary>外部タイルの口のフォルダ。</summary>
    public string ExtFolder => Path.Combine(_paths.DataDir, "ext");

    /// <summary>口のフォルダを読めない(作れない・開けない・フォルダ自身がリンク)。</summary>
    public bool ExtFolderFailed => _extWatcher.FolderFailed;

    /// <summary>外部タイルの書き方(配布物の docs\ext-tiles.md)。場所は決まった物で、置かれたファイルの中身からは決めない(INV-1)。</summary>
    internal static string ExtGuide => Path.Combine(AppContext.BaseDirectory, "docs", "ext-tiles.md");

    /// <summary>口のフォルダをエクスプローラーで開く。開けなければ偽。</summary>
    public bool OpenExtFolder() => _opener.Open(new OpenAction { Kind = "folder", Target = ExtFolder });

    /// <summary>設定のフォルダ(settings.json・控え・画像)を開く。開けなければ偽。</summary>
    public bool OpenDataFolder() => _opener.Open(new OpenAction { Kind = "folder", Target = _paths.DataDir });

    /// <summary>ログのフォルダを開く。開けなければ偽。</summary>
    public bool OpenLogFolder() => _opener.Open(new OpenAction { Kind = "folder", Target = _paths.LogDir });

    /// <summary>天気のデータの出どころ(Open-Meteo)を、ブラウザーで開く。リンクを押した時だけ。</summary>
    public bool OpenWeatherSite() => _opener.Open(new OpenAction { Kind = "url", Target = "https://open-meteo.com/" });

    /// <summary>書き方を開く。.md を開くアプリが無ければ、入っているフォルダを開く。どちらもできなければ偽。</summary>
    public bool OpenExtGuide() =>
        _opener.Open(new OpenAction { Kind = "file", Target = ExtGuide })
        || _opener.Open(new OpenAction { Kind = "folder", Target = Path.GetDirectoryName(ExtGuide)! });

    /// <summary>SensorHost のタスクの登録と削除(P5 のスイッチからだけ呼ぶ。UAC が出る)。</summary>
    public ISensorTask SensorTask { get; }

    /// <summary>地震をサンドボックスにつないでいるか(DESKSLATE_QUAKE_SANDBOX=1)。</summary>
    public bool QuakeSandbox { get; }

    /// <summary>ダッシュボードの状態が変わった(1 秒ごとにも来る。UI 以外のスレッドから)。P5・P6・下の行だけを描き直す。</summary>
    public event Action? DashboardChanged;

    /// <summary>スリープから戻った(§10): 監視を見直し、地震をつなぎ直す(中身は DashboardService)。USB の端末は初めからやり直す(眠っている間に reverse が消える)。</summary>
    public void OnResume()
    {
        Log.Write("スリープから戻った");
        Dashboard.OnResume();
        Watcher?.StartOver();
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

    private readonly Queue<long> _troubles = []; // 画面の思わぬ例外を受けた時刻

    /// <summary>
    /// 画面の処理の思わぬ例外を受ける: ログに残し、知らせて、真(続けてよい)を返す。端末とのつながりと、端末からの操作まで道連れにしない。
    /// 10 秒の間に 5 回を超えたら偽(描くたびに起きる物は、続けても使えない。ふつうに落とす)。画面のスレッドから呼ぶ。
    /// </summary>
    internal bool Survives(Exception ex)
    {
        Log.Write($"画面の処理で思わぬ例外: {Loops.Describe(ex)}");
        var now = _clock.NowUs;
        _troubles.Enqueue(now);
        while (now - _troubles.Peek() > 10_000_000)
        {
            _troubles.Dequeue();
        }

        if (_troubles.Count > 5)
        {
            return false;
        }

        Notify("trouble", Strings.Get("Notify_Trouble"));
        return true;
    }

    /// <summary>
    /// デバイスで自動切り替え(mixerAutoPreset、既定 偽)がオンの間だけ、端末も PC のミキサーの画面も無くても 1 秒ごとにミキサーを読み直す
    /// (既定の再生デバイスが替わったのに気づくため。今のプリセットへの書き戻しもこの間は動く)。
    /// 声とゲームの音のつまみで寄せている間も 1 秒ごと(後から鳴り出したアプリも下げる)、返していない音量がある間は 5 秒ごと(そのアプリやデバイスが現れたら返す)。どれでもなければ何もしない。
    /// </summary>
    private async Task WatchMixerAsync(CancellationToken ct)
    {
        for (var n = 0; ; n++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            if (Settings is { MixerAutoPreset: true, Features.Mixer: true } || Mixer is { Restless: true } || (n % 5 == 0 && Mixer is { Owes: true }))
            {
                Mixer?.Refresh();
            }
        }
    }

    /// <summary>OBS が変わった(受け取りのスレッドから来る)。画面に要るのはつながりと一覧だけなので、点く・消えるだけの時は描き直さない(端末へは DeskHub が送る)。</summary>
    private void OnObsChanged()
    {
        var s = Obs.Status;
        var now = (s.Link, string.Join('\n', [.. s.Scenes, "", .. s.Inputs]));
        if (now != _shownObs)
        {
            _shownObs = now;
            Changed?.Invoke();
        }
    }

    private void OnDashboardChanged()
    {
        // 復帰の直後は、ネットが戻っていないだけの異常が並ぶ。覚えもしないので、静かな間が過ぎてもまだ異常なら知らせる
        if (!Dashboard.Quiet)
        {
            CheckMonitorNotices(Dashboard.Monitors);
        }

        DashboardChanged?.Invoke();
    }

    /// <summary>
    /// 監視の通知(画面設計書 §5): 異常になった・異常から正常に戻った。同じ種類は 60 秒に 1 回まで。
    /// 仮決め: 不明(起動の直後・復帰の直後)は覚えず、最後に分かった状態と比べる(異常 → 復帰で不明 → 異常 では知らせ直さない)。
    /// 消した対象の分は忘れる(控えから戻すと、同じ ID で帰ってくる)。
    /// </summary>
    internal void CheckMonitorNotices(IReadOnlyList<MonitorStatus> now)
    {
        var notices = new List<(string Kind, string Text)>();
        lock (_monitorLock)
        {
            foreach (var gone in _knownMonitorStates.Keys.Except(now.Select(m => m.Id)).ToList())
            {
                _knownMonitorStates.Remove(gone);
            }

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

    /// <summary>タイマーの時間になった(タイマーの見回りから来る)。端末へ知らせて音を鳴らすのは DeskHub、ここは PC の通知だけ。</summary>
    private void OnTimerFinished(string id)
    {
        if (_hub.Settings.Panel.Find(id) is { Button: var b })
        {
            Notice?.Invoke(Strings.Format("Notify_Timer", string.IsNullOrWhiteSpace(b.Label) ? Strings.Get("Kind_timer") : b.Label)); // 60 秒に 1 回の間引き(Notify)は通さない(60 秒より短いタイマーを続けて使う)
        }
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
        : PortUnavailable || SaveFailed || Watcher is { ReverseFailing: true } ? TrayState.Problem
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

    internal Task ApplySettingsAsync(Settings next) => ApplySettingsAsync(_ => next);

    /// <summary>
    /// 設定を変えて保存し、効く物に反映する(値は変えた時点で呼ぶ)。features と panic の変化は DeskHub が端末へ送る。
    /// change には今の設定が来る(画面が前に読んだ設定から作ると、その間に端末が変えたトグルや、書き戻したプリセットを消してしまう)。
    /// </summary>
    public async Task ApplySettingsAsync(Func<Settings, Settings> change)
    {
        var prev = Settings;
        await _hub.UpdateAsync(s => change(prev = s)).ConfigureAwait(true); // 続きのホットキーの登録は UI のスレッドで
        var next = Settings;
        if (prev.PanicHotkey != next.PanicHotkey)
        {
            RegisterHotKey();
        }

        if (prev.StartWithWindows != next.StartWithWindows && !ApplyRunKey(next.StartWithWindows))
        {
            await _hub.UpdateAsync(s => s with { StartWithWindows = prev.StartWithWindows }).ConfigureAwait(true); // 登録を書けていないのに、オンのまま見せない
        }

        if ((prev.UsbEnabled, prev.AdbPath) != (next.UsbEnabled, next.AdbPath))
        {
            if (!next.UsbEnabled && Session is { IsUsb: true } usb)
            {
                // reverse を外しても、つながっている線は残る。LAN がオンなら、そちらでつなぎ直してもらう(user だと、端末はつなぎ直すのをやめる)
                _connection?.Cut = RecentOps.CutSettings;
                _ = usb.CloseAsync(next.LanEnabled ? "shutdown" : "user");
            }

            _ = RestartAdbAsync();
        }

        if ((prev.Port, prev.LanEnabled) != (next.Port, next.LanEnabled))
        {
            _ = ReconfigureAsync(next, prev.Port != next.Port);
        }

        if (prev.Features.Ext != next.Features.Ext)
        {
            _extWatcher.Wake(); // 5 秒の見回りを待たずに、読むのを始める・やめる
        }

        // language は次の起動から。autoLaunchAndroidApp は読む側が毎回 Settings を見る
        Changed?.Invoke();
    }

    /// <summary>
    /// 控えに戻す(何を戻すかは SettingsBackup.Restore)。戻す直前の設定を先に控えに取り、その名前を Undo に返す。取れなければ、戻す道が無くなるので何も変えない。
    /// Problem は、戻せなかった理由の文のキー(戻せたら null)。UI のスレッドで呼ぶ。
    /// </summary>
    public async Task<(string? Undo, string? Problem)> RestoreAsync(string name)
    {
        if (await Task.Run(() => Backups.Read(name)).ConfigureAwait(true) is not { } then)
        {
            return (null, "Backup_Unreadable");
        }

        var now = Settings;
        if (await Task.Run(() => Backups.Take(now)).ConfigureAwait(true) is not { } undo)
        {
            return (null, "Backup_NoUndo");
        }

        Mixer?.SetCurrent(new MixerPreset()); // 今の音量が、戻したばかりのプリセットへ書き戻されないように(Restore が印を外すのと組)
        await ApplySettingsAsync(s => SettingsBackup.Restore(s, then)).ConfigureAwait(true);
        Log.Write("設定を控えに戻した");
        return (undo, null);
    }

    private async Task ReconfigureAsync(Settings next, bool portChanged)
    {
        if (_connection is { } c && (portChanged || (!next.LanEnabled && !c.Session.IsUsb)))
        {
            c.Cut = RecentOps.CutSettings; // LinkServer.ReconfigureAsync が閉じるのと同じ時
        }

        try
        {
            await _server.ReconfigureAsync(next.Port, next.LanEnabled).ConfigureAwait(false);
            PortUnavailable = false;
            Log.Write($"待ち受けを作り直した(ポート {next.Port}、LAN {(next.LanEnabled ? "オン" : "オフ")})");
        }
        catch (SocketException ex)
        {
            if (!PortUnavailable || portChanged)
            {
                Log.Write($"ポート {next.Port} を使えない: {ex.SocketErrorCode}"); // やり直しのたびには書かない
            }

            PortUnavailable = true;
        }

        if (portChanged)
        {
            await RestartAdbAsync().ConfigureAwait(false); // reverse のポートも変わる
        }

        Changed?.Invoke();
    }

    /// <summary>使えなかった物を RetryEvery ごとにやり直す: 待ち受けのポートと探索の UDP(ほかのアプリが放した後)、台帳の保存。adb は StartAdbAsync、設定の保存は DeskHub が自分でやり直す。</summary>
    private async Task RetryAsync(CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(RetryEvery, ct).ConfigureAwait(false);
            if (PortUnavailable)
            {
                await ReconfigureAsync(Settings, portChanged: false).ConfigureAwait(false);
            }
            else if (DiscoveryUnavailable)
            {
                await _server.RetryDiscoveryAsync().ConfigureAwait(false);
                if (!DiscoveryUnavailable)
                {
                    Log.Write("探索の UDP を使えるようになった");
                    Changed?.Invoke();
                }
            }

            if (_devicesUnsaved)
            {
                SaveDevices();
                Changed?.Invoke();
            }
        }
    }

    public async Task UnpairAsync(string deviceId)
    {
        if (_connection is { } c && c.Session.Hello.DeviceId == deviceId)
        {
            c.Cut = RecentOps.CutUnpaired;
        }

        await _server.UnpairAsync(deviceId).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public IDisposable OpenPairing(Func<PairingPrompt, CancellationToken, Task<bool>> decide, Action<string> rejected) => _server.OpenPairing(decide, rejected: rejected);

    public Task DisconnectAsync()
    {
        _connection?.Cut = RecentOps.CutUser;
        return _server.DisconnectAsync();
    }

    /// <summary>つないでいる端末: つないだ時刻(単調の時計)と、PC の側から切る時の理由。</summary>
    private sealed class Connection(LinkSession session, long sinceUs)
    {
        public LinkSession Session { get; } = session;

        public long SinceUs { get; } = sinceUs;

        /// <summary>切れた理由(RecentOps.Cut*)。切る前に書く。書かずに終われば CutLost(端末が閉じたか、届かなくなった)。</summary>
        public string? Cut { get; set; }
    }

    /// <summary>認証の済んだ 1 本: つながった・切れたを最近の操作に残し、間は DeskHub に渡す。</summary>
    private async Task RunSessionAsync(LinkSession session, CancellationToken ct)
    {
        var connection = _connection = new Connection(session, _clock.NowUs);
        Recent.Add(session.IsUsb ? RecentKinds.ConnectedUsb : RecentKinds.ConnectedLan, session.DeviceName);
        try
        {
            await _hub.RunSessionAsync(session.SendAsync, session.Incoming, ct, session.Hello.DeviceId).ConfigureAwait(false);
        }
        finally
        {
            Recent.Add(RecentKinds.Disconnected, session.DeviceName, connection.Cut ?? RecentOps.CutLost);
        }
    }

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

    private bool ApplyRunKey(bool enabled)
    {
        try
        {
            StartupRegistration.Apply(_runKey, enabled, Environment.ProcessPath ?? "");
            Log.Write($"Windows の起動時に開始する: {(enabled ? "オン" : "オフ")}");
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write($"自動起動の設定を書けない: {ex.GetType().Name}");
            return false;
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
                _adbLoop = Loops.KeepAsync("adb の見回り", StartAdbAsync, Log.Write, _adbStop.Token);
            }
        }
        finally
        {
            _adbGate.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>adb を探して見回る。ct の取り消し(USB を切った・adb の設定を変えた・終了)まで。</summary>
    private async Task StartAdbAsync(CancellationToken ct)
    {
        string? adb;
        while ((adb = await AdbLocator.FindAsync(Settings.AdbPath, Environment.GetEnvironmentVariable("PATH"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _adbRunner, ct).ConfigureAwait(false)) is null)
        {
            if (!AdbMissing)
            {
                AdbMissing = true;
                Log.Write("adb が見つからない");
                Changed?.Invoke();
            }

            await Task.Delay(RetryEvery, ct).ConfigureAwait(false); // 後から入れた・入れ替えの途中だった adb を拾う
        }

        if (AdbMissing)
        {
            AdbMissing = false;
            Log.Write("adb が見つかった");
        }

        Watcher = new AdbWatcher(_adbRunner, adb, Settings.Port, () => Settings.AutoLaunchAndroidApp && _registry.Entries.Count > 0, Log.Write,
            () => Session is not null, _clock);
        Watcher.Changed += () => Changed?.Invoke();
        Changed?.Invoke();
        await Watcher.RunAsync(TimeSpan.FromSeconds(AdbPollSec), ct).ConfigureAwait(false);
    }

    /// <summary>前面のアプリが変わった: 端末の画面の切り替えを DeskHub に頼み、帯を描き直す。</summary>
    private void OnForegroundChanged(string? exe)
    {
        _ = _hub.ForegroundChangedAsync(exe);
        Changed?.Invoke();
    }

    /// <summary>DeskHub に渡す実行器の口。DeskHub の後に作る PanelRunner へ回す。</summary>
    private sealed class LateRunner(Func<IActionRunner> runner) : IActionRunner
    {
        public Operation? KindOf(string buttonId, bool longPress = false) => runner().KindOf(buttonId, longPress);

        public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) => runner().RunAsync(press, ct);

        public string? Turn(string buttonId, int steps) => runner().Turn(buttonId, steps);
    }

    /// <summary>台帳を書く。書けなくても例外にせず(解除もペアリングも今すぐ効かせる)、帯で知らせて RetryAsync が書き直す。</summary>
    private void SaveDevices()
    {
        lock (_saveLock)
        {
            try
            {
                DeviceStore.Save(_paths.Devices, _registry.Entries);
                _devicesUnsaved = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!_devicesUnsaved)
                {
                    Log.Write($"端末の一覧を保存できない: {ex.GetType().Name}");
                }

                _devicesUnsaved = true;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _hotKey?.Dispose();
        _resumeWatch.Dispose();
        // 画面設計書 §3.1・仕様書 §10: 実行中のスクリプトを終わらせ、押したままのキーとボタンを離してから閉じる
        _foreground.Changed -= OnForegroundChanged;
        Runner.KillRunning();
        _sounds?.StopAll();
        _hub.Keys.ReleaseAll();
        await Task.WhenAny(Task.Run(() => Mixer?.Close()), Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false); // つまみで下げた音量を戻す。音の口が返らなければ待たない(元の音量は設定にあるので、次の起動で返す)
        if (_ownsForeground && _foreground is IDisposable watcher)
        {
            watcher.Dispose();
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await _retryLoop.ConfigureAwait(false); // 閉じた後に待ち受けを作り直さない
        await _adbGate.WaitAsync().ConfigureAwait(false); // 作り直しの途中なら終わるのを待つ
        await _adbStop.CancelAsync().ConfigureAwait(false);
        await _server.DisposeAsync().ConfigureAwait(false); // Bye(shutdown)
        _photo?.Dispose(); // 途中の写真の .part を消す
        await _dashLoop.ConfigureAwait(false); // _stop で止まる(地震の接続も閉じる)
        await _mixerWatch.ConfigureAwait(false);
        await _timerLoop.ConfigureAwait(false);
        await _obsLoop.ConfigureAwait(false);
        await _extLoop.ConfigureAwait(false);
        _extWatcher.Dispose();
        Dashboard.Dispose();
        await _adbLoop.ConfigureAwait(false);
        if (Watcher is { } w)
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await w.RemoveAllAsync(cleanup.Token).ConfigureAwait(false);
        }

        // まだ書けていない物は、終わる前にもう 1 回
        _hub.SaveIfFailed();
        if (_devicesUnsaved)
        {
            SaveDevices();
        }

        _server.Identity.Dispose();
        _adbStop.Dispose();
        _stop.Dispose();
    }
}
