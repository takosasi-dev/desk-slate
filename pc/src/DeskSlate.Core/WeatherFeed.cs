// 天気をいつ取りに行くか(2026-12-25。INV-8 の緩め)。使う設定がオンで、場所が決まっていて、天気のタイルがある間だけ、30 分おきに 1 回。失敗したら 1 分から倍に 30 分まで空ける。
// 設定(オン・オフと場所)が変わったら、すぐに 1 回(ただし前から 1 分は空ける)。場所を探すのは、頼まれた時だけ。
// ログに書くのは「weather ok」と「weather failed (理由の符号)」だけ。場所の名前・座標・打った文字・例外の文は書かない。
namespace DeskSlate.Core;

/// <summary>天気の状態: off・no_place・no_tile・waiting(まだ 1 回も取れていない)・failed(取れない)・ok。Report は ok の時だけ。</summary>
public sealed record WeatherStatus(string State, WeatherReport? Report, string Place)
{
    public static readonly WeatherStatus Off = new("off", null, "");

    /// <summary>天気を出せない理由の文(日本語と英語)。端末にもこのまま出る。</summary>
    internal static (string Ja, string En) Why(string state) => state switch
    {
        "off" => ("無効", "Off"),
        "no_place" => ("場所が決まっていません", "No place is set"),
        "failed" => ("天気を取れていません", "Cannot get the weather"),
        _ => ("まだ取れていません", "Not loaded yet"),
    };
}

/// <param name="Reason">探せなかった理由の符号: off(使っていない)・short(1 文字以下)・bad_data と、WeatherReply の符号。null なら探せた(Places が空なら見つからない)。</param>
public sealed record WeatherSearch(IReadOnlyList<WeatherPlace> Places, string? Reason = null);

public sealed class WeatherFeed(IWeatherSource source, Func<Settings> settings, IClock clock, Action<string> log,
    Func<TimeSpan, CancellationToken, Task> delay, Action changed)
{
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(30);

    /// <summary>設定を続けて変えても、前に取りに行ってから空ける長さ。</summary>
    public static readonly TimeSpan MinGap = TimeSpan.FromMinutes(1);

    /// <summary>取れなくなってから、前の物を出し続ける長さ。</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromHours(3);

    public const int MinSearch = 2; // 1 文字では何も返らない(サービスの決まり)

    private readonly Lock _lock = new();
    private WeatherReport? _report;
    private bool _failing;

    // ここから下は、見回りの 1 本だけが触る
    private readonly HashSet<string> _logged = []; // 続いている失敗の間に、もう書いた理由
    private (bool On, double? Lat, double? Lon)? _key;
    private TimeSpan _wait = FirstWait;
    private long? _lastUs;
    private long _dueUs;
    private bool _ok;

    public WeatherStatus Status
    {
        get
        {
            var s = settings();
            var w = s.Weather;
            if (!w.Enabled)
            {
                return WeatherStatus.Off;
            }

            if (w is not { Lat: { } lat, Lon: { } lon })
            {
                return new("no_place", null, w.Name);
            }

            lock (_lock)
            {
                var report = _report is { } r && r.Lat == lat && r.Lon == lon && clock.UtcNow - r.At <= Keep ? r : null;
                return new(!HasTile(s) ? "no_tile" : report is not null ? "ok" : _failing ? "failed" : "waiting", report, w.Name);
            }
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await StepAsync(ct).ConfigureAwait(false);
                await delay(Poll, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>1 回分の見回り: 行く時刻が来ていれば取りに行く(終わるまで待つ)。</summary>
    internal async Task StepAsync(CancellationToken ct)
    {
        var key = KeyOf(settings());
        var now = clock.NowUs;
        if (key != _key)
        {
            _key = key;
            _wait = FirstWait;
            _dueUs = _lastUs is { } last ? Math.Max(now, last + (long)MinGap.TotalMicroseconds) : now;
            lock (_lock)
            {
                _failing = false;
                _report = key.On ? _report : null; // オフにしたら、取った物も捨てる
            }
        }

        if (!Wanted(settings(), key) || key is not { Lat: { } lat, Lon: { } lon } || now < _dueUs)
        {
            return;
        }

        _lastUs = now;
        _dueUs = now + (long)MinGap.TotalMicroseconds; // 途中でやめた時も、続けては行かない
        if (await FetchAsync(key, lat, lon, ct).ConfigureAwait(false) is not { } reply || !Wanted(settings(), key))
        {
            return; // 取っている間に、オフにした・場所を変えた・タイルを外した
        }

        var report = reply.Body is { } body ? WeatherReport.Parse(body, clock.UtcNow, lat, lon) : null;
        lock (_lock)
        {
            _report = report ?? _report;
            _failing = report is null;
        }

        if (report is not null)
        {
            _wait = FirstWait;
            _dueUs = clock.NowUs + (long)Every.TotalMicroseconds;
            _logged.Clear();
            if (!_ok)
            {
                log("weather ok");
            }
        }
        else
        {
            _dueUs = clock.NowUs + (long)_wait.TotalMicroseconds;
            _wait = _wait * 2 > MaxWait ? MaxWait : _wait * 2;
            var reason = reply.Reason ?? "bad_data";
            if (_logged.Add(reason))
            {
                log($"weather failed ({reason})");
            }
        }

        _ok = report is not null;
        changed();
    }

    /// <summary>利用者が「探す」を押した時の 1 回。使っていない間と、短すぎる文字では、外へ出ない。</summary>
    public async Task<WeatherSearch> SearchAsync(string text, string language, CancellationToken ct)
    {
        var name = text.Trim();
        if (!settings().Weather.Enabled)
        {
            return new([], "off");
        }

        if (name.Length < MinSearch)
        {
            return new([], "short");
        }

        var reply = await AskAsync(() => source.SearchAsync(name.Length > WeatherSettings.MaxName ? name[..WeatherSettings.MaxName] : name, language, ct), ct).ConfigureAwait(false);
        return reply.Body is not { } body ? new([], reply.Reason ?? "error")
            : WeatherReport.ParsePlaces(body) is { } places ? new(places)
            : new([], "bad_data");
    }

    private static (bool On, double? Lat, double? Lon) KeyOf(Settings s) => (s.Weather.Enabled, s.Weather.Lat, s.Weather.Lon);

    private static bool HasTile(Settings s) => s.Dashboard.Pages.Any(p => p.Tiles.Any(t => t.Kind == "weather"));

    /// <summary>外へ出てよいか: オンで、場所が決まっていて、天気のタイルがあり、始めた時から変わっていない。</summary>
    private static bool Wanted(Settings s, (bool On, double? Lat, double? Lon) key) => key is { On: true, Lat: not null, Lon: not null } && KeyOf(s) == key && HasTile(s);

    /// <summary>1 回取りに行く。取っている間に要らなくなったら、途中でやめて null。</summary>
    private async Task<WeatherReply?> FetchAsync((bool On, double? Lat, double? Lon) key, double lat, double lon, CancellationToken ct)
    {
        using var one = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fetch = AskAsync(() => source.ForecastAsync(lat, lon, one.Token), one.Token);
        while (!fetch.IsCompleted && !one.IsCancellationRequested)
        {
            await Task.WhenAny(fetch, delay(Poll, one.Token)).ConfigureAwait(false);
            if (!fetch.IsCompleted && !Wanted(settings(), key))
            {
                await one.CancelAsync().ConfigureAwait(false);
            }
        }

        try
        {
            return await fetch.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            await one.CancelAsync().ConfigureAwait(false); // 残った 1 秒の待ちを片付ける
        }
    }

    /// <summary>口を呼ぶ。思わぬ失敗も符号にする(例外の文には場所が入り得る)。取り消しだけは外へ出す。</summary>
    private static async Task<WeatherReply> AskAsync(Func<Task<WeatherReply>> ask, CancellationToken ct)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            return new(null, "error");
        }
    }
}
