// ダッシュボードのまとめ役(仕様書 FR-16〜FR-21・D-18・§9.6〜§9.9・§10)。基本の値・監視・センサー・地震を集め、1 秒ごとの DashData と DashAlert を作る。
// 取得は RunAsync の中で §9.8 の間隔で行い、Snapshot は覚えた値から組み立てるだけ。送るのは DeskHub(セッションの中から)。PC 側の画面(P5・P6)はここから状態を読む。
// ログに監視の宛先(ホスト・URL・パス)と例外の文を出さない(AC-37)。出すのは名前・型名・理由の符号だけ。
namespace DeskSlate.Core;

/// <summary>監視の対象 1 つの状態(P6)。State は unknown・ok・bad。Recent は直近 60 回(古い順、真 = 成功)。</summary>
public sealed record MonitorStatus(string Id, string Name, string State, DateTimeOffset? Since, string? LastReason, IReadOnlyList<bool> Recent);

/// <summary>地震情報 1 件(§9.7)。不明な項目は null(画面は「—」)。MaxScale は §8.5 の数(10〜70)。</summary>
public sealed record QuakeItem(string Id, DateTimeOffset? Time, string? Epicenter, double? Magnitude, int? MaxScale);

/// <summary>緊急地震速報(警報)の帯。Cancelled なら「取り消されました」。Until を過ぎたら出さない。</summary>
public sealed record QuakeBanner(DateTimeOffset IssuedAt, string? Epicenter, bool Cancelled, DateTimeOffset Until);

/// <summary>地震の受信の状態(P5 の文と端末のタイル)。</summary>
public sealed record QuakeStatus(bool Enabled, bool Connected, IReadOnlyList<QuakeItem> Recent, QuakeBanner? Banner);

/// <summary>センサーの状態: disabled・not_running・driver_missing・ok(画面設計書 §3.5 の文に写す)。</summary>
public sealed record SensorStatus(string State, IReadOnlyDictionary<string, double> Values);

public sealed class DashboardService : IDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SensorSilence = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SensorRetry = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ResumeQuiet = TimeSpan.FromSeconds(30);
    public const int MaxConcurrentProbes = 4;
    private const int BatteryEvery = 10; // §9.8 の取る間隔(秒)
    private const int DiskEvery = 30;
    private static readonly IReadOnlyDictionary<string, double> NoValues = new Dictionary<string, double>();

    private readonly Func<Settings> _settings;
    private readonly IMetricsSource _metrics;
    private readonly IProbeNet _probes;
    private readonly ISensorClient _sensors;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<TimeSpan> _startJitter;
    private readonly QuakeFeed _quake;
    private readonly WeatherFeed? _weather;
    private readonly Lock _lock = new();
    private readonly TileBuilder _tiles = new();
    private readonly Dictionary<string, DiskSample> _disks = [];
    private readonly Dictionary<string, MonitorMachine> _machines = [];
    private readonly List<Task> _probing = [];
    private readonly SemaphoreSlim _probeGate = new(MaxConcurrentProbes);
    private MetricsSample? _sample;
    private long _tick;
    private bool _metricsFailing;
    private SensorLine? _lastLine;
    private long _lastLineUs;
    private long _sensorStartUs;
    private long _quietUntilUs = long.MinValue;

    /// <param name="quakeSandbox">真ならサンドボックスにつなぐ(QuakeEndpoints.Pick)。</param>
    /// <param name="delay">見回りの 1 秒・つなぎ直しの待ち。テストは偽。既定は Task.Delay。</param>
    /// <param name="startJitter">監視を始めるときのずらし(§9.6 の 0〜5 秒)。テストは偽。</param>
    /// <param name="weather">天気サービスの口。無ければ天気のタイルは「無効」。</param>
    public DashboardService(Func<Settings> settings, IMetricsSource metrics, IProbeNet probes, ISensorClient sensors, IQuakeSocket quake,
        IClock clock, Action<string> log, bool quakeSandbox, Func<TimeSpan, CancellationToken, Task>? delay = null, Func<TimeSpan>? startJitter = null,
        IWeatherSource? weather = null)
    {
        _settings = settings;
        _metrics = metrics;
        _probes = probes;
        _sensors = sensors;
        _clock = clock;
        _log = log;
        _delay = delay ?? Task.Delay;
        _startJitter = startJitter ?? (() => TimeSpan.FromMilliseconds(Random.Shared.Next(0, 5001)));
        _sensorStartUs = clock.NowUs;
        _quake = new QuakeFeed(quake, settings, clock, log, quakeSandbox, _delay, b => RaiseAlert(QuakeAlert(b)), OnChanged);
        _weather = weather is null ? null : new WeatherFeed(weather, settings, clock, log, _delay, OnChanged);
        _sensors.Line += OnSensorLine;
    }

    /// <summary>今の設定から作った端末へ送る並び。</summary>
    public DashLayoutMsg Layout => _settings().Dashboard.ToLayout(Ext);

    /// <summary>タイル media の元(2026-11-29。無ければ「再生していません」)。nowPlayingEnabled が偽の間と、media のタイルが無い間は読まない。</summary>
    public INowPlaying? NowPlaying { get; init; }

    /// <summary>外部タイル(追補1)の覚え。無ければ外部タイルは全部「オフ」。DashAlert には関わらない(FR-10)。</summary>
    public ExtTileStore? Ext { get; init; }

    /// <summary>タイルの文を英語で書くか(PC の表示の言葉)。</summary>
    public Func<bool> English { get; init; } = () => false;

    /// <summary>今のタイルの値の全量(1 秒ごとに DeskHub が送る)。覚えた値から組み立てるだけで、OS には触らない(再生中の曲は口が中で覚えた物)。</summary>
    public DashDataMsg Snapshot()
    {
        var s = _settings();
        var (sensors, waiting) = ReadSensors(s);
        var monitors = Monitors;
        var quake = _quake.Status;
        var media = s.NowPlayingEnabled && s.Dashboard.Pages.Any(p => p.Tiles.Any(t => t.Kind == "media")) ? NowPlaying?.Current : null;
        var tiles = new Dictionary<string, DashTileData>();
        lock (_lock)
        {
            var inputs = new DashInputs(_sample, new Dictionary<string, DiskSample>(_disks), sensors, waiting, monitors, quake, media, s.NowPlayingEnabled,
                s.Features.Ext ? Ext : null, _clock.UtcNow, English(), Weather);
            foreach (var t in s.Dashboard.Pages.SelectMany(p => p.Tiles))
            {
                tiles.TryAdd(t.WireId, _tiles.Build(t, inputs));
            }
        }

        return new(TileBuilder.Iso(_clock.UtcNow), tiles);
    }

    public IReadOnlyList<MonitorStatus> Monitors
    {
        get
        {
            var defs = _settings().Monitors;
            lock (_lock)
            {
                return defs.Select(m => _machines.TryGetValue(m.Id, out var mm) && mm.Def == m
                    ? mm.Status
                    : new MonitorStatus(m.Id, m.Name, "unknown", null, null, [])).ToList();
            }
        }
    }

    public QuakeStatus Quake => _quake.Status;

    public WeatherStatus Weather => _weather?.Status ?? WeatherStatus.Off;

    /// <summary>天気の場所を地名で探す(利用者が「探す」を押した時だけ呼ぶ)。</summary>
    public Task<WeatherSearch> SearchWeatherAsync(string text, string language, CancellationToken ct = default) =>
        _weather?.SearchAsync(text, language, ct) ?? Task.FromResult(new WeatherSearch([], "off"));

    /// <summary>最後に取った基本の値(ボタンに出す値の cpu・memory。LiveValues)。取れていなければ null。</summary>
    public MetricsSample? LastSample
    {
        get
        {
            lock (_lock)
            {
                return _sample;
            }
        }
    }

    /// <summary>警報の帯が出ている間(取消を除く)の知らせ。端末がつながった時に DeskHub が送る(§10)。帯が無ければ null。</summary>
    public DashAlertMsg? BannerAlert() => Quake.Banner is { Cancelled: false } b ? QuakeAlert(b) : null;

    public SensorStatus Sensors => ReadSensors(_settings()).Status;

    /// <summary>監視の状態が変わった・緊急地震速報(警報)を受けた(復帰の直後 30 秒は出さない。§10)。タイルが無ければ TileId は空。</summary>
    public event Action<DashAlertMsg>? Alert;

    /// <summary>画面の描き直しの合図(UI 以外のスレッドからも来る)。</summary>
    public event Action? Changed;

    /// <summary>値の取得・監視・センサー・地震の見回りを回す(アプリの寿命の間 1 本)。設定の変化(quakeEnabled・sensorHostEnabled・monitors)は中で読み直す。ct の取り消しで戻る。</summary>
    public Task RunAsync(CancellationToken ct)
    {
        // 呼んだ側(App の UI スレッドのことがある)で最初の 1 回を回さない。1 本が思わぬ例外で止まっても、ほかは回り続け、その 1 本もやり直す
        Task Keep(string name, Func<CancellationToken, Task> loop, TimeSpan? again = null) => Task.Run(() => Loops.KeepAsync(name, loop, _log, ct, again));
        return Task.WhenAll(
            Keep("基本の値の取得", MetricsLoopAsync), Keep("監視の見回り", MonitorLoopAsync), Keep("センサーの受け取り", SensorLoopAsync),
            Keep("地震の受信", _quake.RunAsync, QuakeFeed.MaxWait), // つなぎ直しの間隔の決まり(INV-9)を、やり直しで崩さない
            Keep("天気の取得", ct2 => _weather?.RunAsync(ct2) ?? Task.CompletedTask, WeatherFeed.MaxWait)); // 間を空ける決まりも同じ
    }

    /// <summary>スリープからの復帰(§10): 監視を不明に戻して見直し、地震をつなぎ直し、30 秒は DashAlert を出さない。</summary>
    public void OnResume()
    {
        var now = _clock.NowUs;
        lock (_lock)
        {
            _quietUntilUs = now + (long)ResumeQuiet.TotalMicroseconds;
            foreach (var mm in _machines.Values)
            {
                mm.Reset();
                mm.DueUs = now;
            }
        }

        _log("スリープからの復帰: 監視を見直し、地震をつなぎ直す");
        _quake.Reconnect();
        OnChanged();
    }

    /// <summary>スリープから戻って 30 秒の間(監視と地震の知らせを出さない)。PC の通知も同じ間は出さない(AppHost)。</summary>
    public bool Quiet
    {
        get
        {
            lock (_lock)
            {
                return _clock.NowUs < _quietUntilUs;
            }
        }
    }

    public void Dispose() => _sensors.Line -= OnSensorLine;

    // ---- 基本の値(§9.8: cpu・memory・net・gpu は 1 秒、battery は 10 秒、disk は 30 秒) ----

    private async Task MetricsLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // パネルのボタンが cpu・memory を出している間も取る(機能「ダッシュボード」がオフでも)
                if (_settings() is var s && (s.Features.Dashboard || LiveValues.NeedsMetrics(s)))
                {
                    SampleMetrics();
                }

                await _delay(Tick, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>1 秒分の取得(RunAsync が回す。テストは直接呼ぶ)。</summary>
    internal void SampleMetrics()
    {
        var s = _settings();
        MetricsSample? m = null;
        try
        {
            m = _metrics.Read();
            _metricsFailing = false;
        }
        catch (Exception ex) when (PortFailed(ex))
        {
            if (!_metricsFailing)
            {
                _log($"基本の値を取れない: {ex.GetType().Name}");
            }

            _metricsFailing = true;
        }

        long tick;
        lock (_lock)
        {
            tick = _tick++;
            if (m is not null && tick % BatteryEvery != 0 && _sample is { } prev)
            {
                m = m with { BatteryPercent = prev.BatteryPercent, BatteryCharging = prev.BatteryCharging };
            }

            _sample = m;
            _tiles.ObserveCpu(m?.CpuPercent, _clock.NowUs);
        }

        var drives = s.Dashboard.Pages.SelectMany(p => p.Tiles).Where(t => t.Kind == "disk" && !string.IsNullOrWhiteSpace(t.Drive)).Select(t => t.Drive!).Distinct();
        foreach (var drive in drives)
        {
            bool known;
            lock (_lock)
            {
                known = _disks.ContainsKey(drive);
            }

            if (known && tick % DiskEvery != 0)
            {
                continue;
            }

            DiskSample d;
            try
            {
                d = _metrics.ReadDisk(drive);
            }
            catch (Exception ex) when (PortFailed(ex))
            {
                _log($"ディスクの空きを取れない: {ex.GetType().Name}");
                d = new(drive, null, null);
            }

            lock (_lock)
            {
                _disks[drive] = d;
            }
        }
    }

    // ---- 監視(§9.6) ----

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                MonitorTick(ct);
                await _delay(Tick, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }

        Task[] probing;
        lock (_lock)
        {
            probing = [.. _probing];
        }

        await Task.WhenAll(probing).ConfigureAwait(false);
    }

    /// <summary>
    /// 設定の対象と見比べ(足した物は 0〜5 秒ずらして始める。変えた物は不明から)、時刻の来た対象を見始める(待たない)。同時に見るのは 4 つまで。
    /// 登録の判定に落ちる対象と、21 件目からは見ない。
    /// </summary>
    internal void MonitorTick(CancellationToken ct)
    {
        var defs = _settings().Monitors.Take(DashLimits.MaxMonitors).Where(m => MonitorRules.Check(m) is null).ToList();
        var now = _clock.NowUs;
        var due = new List<MonitorMachine>();
        lock (_lock)
        {
            foreach (var id in _machines.Keys.Where(id => defs.All(d => d.Id != id)).ToList())
            {
                _machines.Remove(id);
            }

            foreach (var def in defs)
            {
                if (!_machines.TryGetValue(def.Id, out var mm) || mm.Def != def)
                {
                    _machines[def.Id] = new MonitorMachine(def) { DueUs = now + (long)_startJitter().TotalMicroseconds };
                }
            }

            foreach (var mm in _machines.Values.Where(m => !m.Running && m.DueUs <= now))
            {
                mm.Running = true;
                mm.DueUs = now + mm.Def.IntervalSec * 1_000_000L;
                due.Add(mm);
            }

            _probing.RemoveAll(t => t.IsCompleted);
        }

        var started = due.Select(mm => ProbeAsync(mm, ct)).ToList();
        lock (_lock)
        {
            _probing.AddRange(started);
        }
    }

    private async Task ProbeAsync(MonitorMachine mm, CancellationToken ct)
    {
        int epoch;
        lock (_lock)
        {
            epoch = mm.Epoch;
        }

        ProbeResult result;
        try
        {
            await _probeGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                result = await _probes.CheckAsync(mm.Def, ct).ConfigureAwait(false);
            }
            finally
            {
                _probeGate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_lock)
            {
                mm.Running = false;
            }

            return;
        }
        catch (Exception ex) when (PortFailed(ex))
        {
            _log($"監視「{mm.Def.Name}」を見られない: {ex.GetType().Name}");
            result = new(false, "error");
        }

        string? alert;
        string? moved = null;
        lock (_lock)
        {
            mm.Running = false;
            // 見ている間に消した・変えた・復帰で戻した対象の結果は捨てる
            if (!_machines.TryGetValue(mm.Def.Id, out var current) || !ReferenceEquals(current, mm) || mm.Epoch != epoch)
            {
                return;
            }

            var before = mm.State;
            alert = mm.Record(result, _clock.UtcNow, English());
            if (before != mm.State)
            {
                moved = $"監視「{mm.Def.Name}」: {before} → {mm.State}{(mm.LastReason is { } r ? " " + r : "")}";
            }
        }

        if (moved is not null)
        {
            _log(moved); // ロックの外で(ログの先が UI でも Monitors を読む側を止めない)
        }

        OnChanged();
        if (alert is not null)
        {
            RaiseAlert(new DashAlertMsg(TileFor(t => t.Kind == "monitor" && t.MonitorId == mm.Def.Id), "monitor", alert));
        }
    }

    // ---- センサー(§9.9・FR-18) ----

    private async Task SensorLoopAsync(CancellationToken ct)
    {
        var last = Sensors.State;
        void Notify()
        {
            var now = Sensors.State;
            if (now != last)
            {
                last = now;
                OnChanged();
            }
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!_settings().SensorHostEnabled)
                {
                    Notify();
                    await _delay(Tick, ct).ConfigureAwait(false);
                    continue;
                }

                using var conn = CancellationTokenSource.CreateLinkedTokenSource(ct);
                lock (_lock)
                {
                    _lastLine = null;
                    _sensorStartUs = _clock.NowUs;
                }

                Task run;
                try
                {
                    run = _sensors.RunAsync(conn.Token);
                }
                catch (Exception ex) when (PortFailed(ex))
                {
                    run = Task.FromException(ex);
                }

                while (!run.IsCompleted && !conn.IsCancellationRequested)
                {
                    await Task.WhenAny(run, _delay(Tick, conn.Token)).ConfigureAwait(false);
                    Notify();
                    if (!_settings().SensorHostEnabled)
                    {
                        await conn.CancelAsync().ConfigureAwait(false);
                    }
                }

                try
                {
                    await run.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (conn.IsCancellationRequested)
                {
                }
                catch (Exception ex) when (PortFailed(ex))
                {
                    _log($"センサーのパイプを読めない: {ex.GetType().Name}");
                }

                lock (_lock)
                {
                    _lastLine = null;
                }

                Notify();
                if (!ct.IsCancellationRequested && _settings().SensorHostEnabled)
                {
                    await _delay(SensorRetry, ct).ConfigureAwait(false); // 読む側が戻ってきた。10 秒おきにつなぎ直す
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private void OnSensorLine(SensorLine line)
    {
        var s = _settings();
        if (!s.SensorHostEnabled)
        {
            return;
        }

        var before = ReadSensors(s).Status.State;
        lock (_lock)
        {
            _lastLine = line;
            _lastLineUs = _clock.NowUs;
        }

        if (ReadSensors(s).Status.State != before)
        {
            OnChanged();
        }
    }

    /// <summary>Waiting は、有効にして最初の 1 行を待っている間(5 秒まで)。</summary>
    private (SensorStatus Status, bool Waiting) ReadSensors(Settings s)
    {
        if (!s.SensorHostEnabled)
        {
            return (new("disabled", NoValues), false);
        }

        var silence = (long)SensorSilence.TotalMicroseconds;
        var now = _clock.NowUs;
        lock (_lock)
        {
            if (_lastLine is not { } line)
            {
                return now - _sensorStartUs >= silence ? (new("not_running", NoValues), false) : (new("ok", NoValues), true);
            }

            if (now - _lastLineUs >= silence)
            {
                return (new("not_running", NoValues), false);
            }

            return line.Driver == "missing" ? (new("driver_missing", NoValues), false) : (new("ok", line.Values), false);
        }
    }

    // ---- 知らせ ----

    private DashAlertMsg QuakeAlert(QuakeBanner b) =>
        new(TileFor(t => t.Kind == "quakeBanner") is { Length: > 0 } id ? id : TileFor(t => t.Kind == "quakeList"), "quake", TileBuilder.BannerText(b));

    /// <summary>条件に合う最初のタイルの ID(ページの順)。無ければ空。</summary>
    private string TileFor(Func<DashTileDef, bool> match) =>
        _settings().Dashboard.Pages.SelectMany(p => p.Tiles).FirstOrDefault(match)?.Id ?? "";

    private void RaiseAlert(DashAlertMsg a)
    {
        if (Quiet)
        {
            _log($"復帰の直後なので {a.Kind} の知らせを出さない");
            return;
        }

        Alert?.Invoke(a);
    }

    private void OnChanged() => Changed?.Invoke();

    /// <summary>
    /// 口の向こう(Platform の値・パイプ・監視・WebSocket・HTTP)の失敗。型が決まらないので広く受けて、型名をログに残して続ける(見回りを止めない)。
    /// メモリが尽きた時だけは受けない。
    /// </summary>
    internal static bool PortFailed(Exception ex) => ex is not OutOfMemoryException;
}
