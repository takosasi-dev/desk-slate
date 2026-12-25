// 天気(2026-12-25): 空のようすの写し・返事の読み・タイルの形・設定の直し方と、「いつ外へ出てよいか」の決まり(オンの間だけ・場所とタイルがある間だけ・間の空け方・探すのは頼まれた時だけ・ログに場所を書かない)。
// 場所は作り物(「見本の町」10.00 / 20.00)。偽の口は返事を返すだけで、ネットに触らない。
using System.Text.Json;

namespace DeskSlate.Core.Tests;

/// <summary>偽の天気サービス。行った回数と場所を覚える。Gate を入れると、開けるか取り消されるまで返さない。</summary>
internal sealed class FakeWeather : IWeatherSource
{
    public List<(double Lat, double Lon)> Asked { get; } = [];
    public List<(string Name, string Language)> Searched { get; } = [];
    public Func<WeatherReply> Reply { get; set; } = () => new(WeatherSamples.Forecast());
    public WeatherReply Found { get; set; } = new("""{ "generationtime_ms": 0.5 }""");
    public TaskCompletionSource? Gate { get; set; }
    public bool Cancelled { get; private set; }

    public async Task<WeatherReply> ForecastAsync(double lat, double lon, CancellationToken ct)
    {
        Asked.Add((lat, lon));
        if (Gate is { } g)
        {
            try
            {
                await g.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
        }

        return Reply();
    }

    public Task<WeatherReply> SearchAsync(string name, string language, CancellationToken ct)
    {
        Searched.Add((name, language));
        return Task.FromResult(Found);
    }
}

internal static class WeatherSamples
{
    public const string Place = "見本の町";

    /// <summary>文書の形の予報。first の日の 0 時から 4 日分。その場所の時刻は UTC+9。気温は時刻と同じ数、降水確率は時刻の 2 倍。</summary>
    public static string Forecast(string first = "2026-11-25", double temp = 7.64, int code = 61, int day = 1, int offset = 32400)
    {
        var start = DateTime.Parse(first, System.Globalization.CultureInfo.InvariantCulture);
        var hours = Enumerable.Range(0, 96).Select(i => start.AddHours(i)).ToList();
        var days = Enumerable.Range(0, 4).Select(i => start.AddDays(i)).ToList();
        return JsonSerializer.Serialize(new
        {
            latitude = 10.0,
            longitude = 20.0,
            utc_offset_seconds = offset,
            timezone = "Etc/Sample",
            current = new { time = first + "T21:00", interval = 900, temperature_2m = temp, weather_code = code, is_day = day },
            hourly = new
            {
                time = hours.Select(h => h.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture)),
                temperature_2m = hours.Select(h => h.Hour + 0.4),
                weather_code = hours.Select(h => h.Hour < 12 ? 0 : 3),
                precipitation_probability = hours.Select(h => h.Hour * 2),
            },
            daily = new
            {
                time = days.Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                weather_code = new[] { 61, 0, 71, 95 },
                temperature_2m_max = new[] { 11.2, 12.5, -0.4, 9 },
                temperature_2m_min = new[] { 3.6, 1, -5.5, 2 },
                precipitation_probability_max = new int?[] { 40, 0, null, 100 },
            },
        });
    }

    public static Settings On(double? lat = 10, double? lon = 20, bool tile = true) =>
        (tile ? DashRig.With(DashRig.T("w", "weather")) : new Settings()) with { Weather = new() { Enabled = true, Name = Place, Lat = lat, Lon = lon } };
}

public sealed class WeatherTests
{
    private readonly FakeWeather _source = new();
    private readonly FixedClock _clock = new(); // 2026-11-25 12:00 UTC = 見本の町では 21:00
    private readonly List<string> _log = [];
    private Settings _settings = WeatherSamples.On();

    private WeatherFeed Feed() => new(_source, () => _settings, _clock, _log.Add, (_, ct) => Task.Delay(1, ct), () => { });

    /// <summary>t だけ、1 秒ずつではなく step ごとに見回る。行った回数を返す。</summary>
    private async Task<int> Pass(WeatherFeed feed, TimeSpan t, TimeSpan? step = null)
    {
        var before = _source.Asked.Count;
        var by = step ?? TimeSpan.FromSeconds(10);
        for (var at = TimeSpan.Zero; at < t; at += by)
        {
            _clock.Advance(by);
            await feed.StepAsync(CancellationToken.None);
        }

        return _source.Asked.Count - before;
    }

    // ---- 空のようす

    [Fact]
    public void WMO_の番号を空の名前に写す()
    {
        (string Sky, int[] Codes)[] table =
        [
            ("clear", [0]), ("partly", [1, 2]), ("cloudy", [3]), ("fog", [45, 48]), ("drizzle", [51, 53, 55, 56, 57]), ("rain", [61, 63, 65, 66, 67]),
            ("snow", [71, 73, 75, 77, 85, 86]), ("showers", [80, 81, 82]), ("thunder", [95, 96, 97, 99]), ("cloudy", [-1, 4, 44, 58, 60, 68, 78, 83, 87, 94, 100]),
        ];
        Assert.All(table, row => Assert.All(row.Codes, c => Assert.Equal(row.Sky, WeatherSky.Of(c))));
        Assert.Equal("cloudy", WeatherSky.Of(null));
        Assert.Equal(WeatherSky.Names.Order(), table.Select(r => r.Sky).Distinct().Order());
        Assert.Equal(9, WeatherSky.Names.Select(n => WeatherSky.Text(n, false)).Distinct().Count());
        Assert.Equal(9, WeatherSky.Names.Select(n => WeatherSky.Text(n, true)).Distinct().Count());
    }

    // ---- 設定

    [Theory]
    [InlineData(35.681236, 139.767125, 35.68, 139.77)]
    [InlineData(-0.004, 0.004, 0.0, 0.0)]
    [InlineData(-90.0, 180.0, -90.0, 180.0)]
    [InlineData(90.001, 0.0, null, null)]
    [InlineData(0.0, -180.5, null, null)]
    [InlineData(10.0, null, null, null)]
    [InlineData(null, 20.0, null, null)]
    [InlineData(double.NaN, 20.0, null, null)]
    public void 場所は小数2桁に丸め_範囲の外と片方だけは両方無しにする(double? lat, double? lon, double? wantLat, double? wantLon)
    {
        var w = (new Settings { Weather = new() { Lat = lat, Lon = lon, Name = "  見本の町 " } }).Normalize().Weather;
        Assert.Equal((wantLat, wantLon, WeatherSamples.Place), (w.Lat, w.Lon, w.Name));
        Assert.False(w.Lat is { } z && double.IsNegative(z) && z == 0); // 「-0」を外へ送らない
    }

    [Fact]
    public void 既定はオフで場所が無く_null_の設定も読める()
    {
        Assert.Equal(new WeatherSettings { Enabled = false, Name = "", Lat = null, Lon = null }, new Settings().Weather);
        Assert.Equal(new WeatherSettings(), (new Settings { Weather = null! }).Normalize().Weather);
        Assert.Equal("", (new Settings { Weather = new() { Name = null! } }).Normalize().Weather.Name);
        Assert.Equal(WeatherSettings.MaxName, (new Settings { Weather = new() { Name = new string('x', 300) } }).Normalize().Weather.Name.Length);
    }

    // ---- 返事の読みとタイル

    [Fact]
    public async Task タイルは今の気温と空のようす_3時間おきに4つ_明日から3日()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        var tile = new TileBuilder().Build(DashRig.T("w", "weather"), In(feed.Status));
        Assert.Equal(("ok", 7.6, "雨"), (tile.State, tile.Value, tile.Text));
        var w = tile.Weather!;
        Assert.Equal(("rain", true, 11, 4, 40, WeatherSamples.Place), (w.Now, w.Day, w.Hi, w.Lo, w.Pop, w.Place));
        // 見本の町の今は 21:00 ちょうど。21:00 は「今より後」ではない
        Assert.Equal([new("00:00", "clear", 0, 0), new("03:00", "clear", 3, 6), new("06:00", "clear", 6, 12), new("09:00", "clear", 9, 18)], w.Hours!);
        Assert.Equal([new("2026-11-26", "clear", 13, 1, 0), new("2026-11-27", "snow", 0, -5), new("2026-11-28", "thunder", 9, 2, 100)], w.Days!);
    }

    [Fact]
    public async Task 日付が変わると_今日と明日もその場所の日付で進む()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        _source.Reply = () => new(null, "timeout");
        await Pass(feed, TimeSpan.FromMinutes(170), TimeSpan.FromMinutes(10)); // UTC ではまだ 25 日の 14:50
        Assert.Equal("2026-11-26", new TileBuilder().Build(DashRig.T("w", "weather"), In(feed.Status)).Weather!.Days![0].Date);
        _clock.Advance(TimeSpan.FromMinutes(10)); // 見本の町は 26 日の 0:00(取れてからちょうど 3 時間)
        var w = new TileBuilder().Build(DashRig.T("w", "weather"), In(feed.Status)).Weather!;
        Assert.Equal((13, "2026-11-27", "03:00"), (w.Hi, w.Days![0].Date, w.Hours![0].At));
    }

    [Fact]
    public async Task 中身が変わらない間は同じ物を返し_言葉と場所の名前と時が変わると作り直す()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        var b = new TileBuilder();
        var t = DashRig.T("w", "weather");
        var first = b.Build(t, In(feed.Status));
        _clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Same(first.Weather, b.Build(t, In(feed.Status)).Weather);
        Assert.Equal("Rain", b.Build(t, In(feed.Status) with { English = true }).Text);
        _settings = _settings with { Weather = _settings.Weather with { Name = "" } };
        Assert.Null(b.Build(t, In(feed.Status)).Weather!.Place);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.NotSame(first.Weather, b.Build(t, In(feed.Status)).Weather);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "error": true, "reason": "x" }""")]
    [InlineData("""{ "utc_offset_seconds": 0, "current": { "weather_code": 1 } }""")]
    [InlineData("""{ "utc_offset_seconds": 0, "current": { "temperature_2m": "7" } }""")]
    [InlineData("""{ "utc_offset_seconds": 0, "current": { "temperature_2m": 1e300 } }""")]
    [InlineData("""{ "utc_offset_seconds": 0, "current": [ 1 ] }""")]
    [InlineData("""{ "current": { "temperature_2m": 7 } }""")]
    [InlineData("""{ "utc_offset_seconds": 1e9, "current": { "temperature_2m": 7 } }""")]
    [InlineData("""{ "utc_offset_seconds": 30, "current": { "temperature_2m": 7 } }""")]
    public void 形の違う返事は読まない(string json) => Assert.Null(WeatherReport.Parse(json, _clock.UtcNow, 10, 20));

    [Fact]
    public void 欠けた所は飛ばして_ある物だけ読む()
    {
        var r = WeatherReport.Parse("""
            { "utc_offset_seconds": -12600, "current": { "temperature_2m": -3 },
              "hourly": { "time": ["2026-11-25T09:00", "x", 3, "2026-11-25T12:00", "2026-11-25T15:00", "2026-11-25T18:00"], "temperature_2m": [1, 2, 3, null, 5], "weather_code": [0], "precipitation_probability": [500, 1, 1, 1, -4] },
              "daily": { "time": ["2026-11-25", "2026-11-26"], "temperature_2m_max": [null, 4], "temperature_2m_min": [1, 2] } }
            """, _clock.UtcNow, 10, 20)!;
        Assert.Equal([(9, 1, null), (15, 5, null)], r.Hours.Select(h => (h.Time.Hour, h.Temp, h.Pop)));
        Assert.Equal([26], r.Days.Select(d => d.Date.Day));
        var w = r.ToTile(r.LocalTime(_clock.UtcNow), ""); // その場所の今は 8:30
        Assert.Equal(("cloudy", null, null, null, null), (w.Now, w.Hi, w.Lo, w.Pop, w.Place));
        Assert.Equal(["09:00", "15:00"], w.Hours!.Select(h => h.At));

        var bare = WeatherReport.Parse("""{ "utc_offset_seconds": 0, "current": { "temperature_2m": 7 }, "hourly": 1, "daily": { "time": 5 } }""", _clock.UtcNow, 10, 20)!.ToTile(default, "");
        Assert.Equal((null, null), (bare.Hours, bare.Days)); // 空の一覧は書かない
    }

    [Fact]
    public void 出せない時は理由の文で_状態は注意にしない()
    {
        var b = new TileBuilder();
        DashTileData Of(WeatherStatus? w, bool en = false) => b.Build(DashRig.T("w", "weather"), In(w) with { English = en });
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), Of(null));
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), Of(WeatherStatus.Off));
        Assert.Equal(new DashTileData("unavailable", Text: "場所が決まっていません"), Of(new("no_place", null, "")));
        Assert.Equal(new DashTileData("unavailable", Text: "まだ取れていません"), Of(new("waiting", null, "")));
        Assert.Equal(new DashTileData("unavailable", Text: "天気を取れていません"), Of(new("failed", null, "")));
        Assert.Equal("No place is set", Of(new("no_place", null, ""), en: true).Text);
    }

    // ---- いつ外へ出てよいか

    [Fact]
    public async Task オンで_場所が決まっていて_タイルがある間だけ取りに行く()
    {
        var on = WeatherSamples.On();
        (string What, Settings S, string State)[] never =
        [
            ("既定", new Settings(), "off"),
            ("オフ", on with { Weather = on.Weather with { Enabled = false } }, "off"),
            ("場所が無い", WeatherSamples.On(null, null), "no_place"),
            ("タイルが無い", WeatherSamples.On(tile: false), "no_tile"),
        ];
        foreach (var (what, s, state) in never)
        {
            _settings = s;
            var feed = Feed();
            Assert.True(await Pass(feed, TimeSpan.FromHours(2), TimeSpan.FromMinutes(1)) == 0, what);
            Assert.Equal(state, feed.Status.State);
        }

        _settings = on;
        var ok = Feed();
        await ok.StepAsync(CancellationToken.None);
        Assert.Equal([(10.0, 20.0)], _source.Asked);
        Assert.Equal("ok", ok.Status.State);
    }

    [Fact]
    public async Task 取れている間は30分おき()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        Assert.Equal(0, await Pass(feed, TimeSpan.FromMinutes(29.5)));
        Assert.Equal(1, await Pass(feed, TimeSpan.FromSeconds(30)));
        Assert.Equal(4, await Pass(feed, TimeSpan.FromHours(2)));
        Assert.Equal(["weather ok"], _log); // 取れるたびには書かない
    }

    [Fact]
    public async Task 失敗したら_1分から倍に30分まで空け_取れたら30分おきに戻る()
    {
        _source.Reply = () => new(null, "dns");
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        Assert.Equal("failed", feed.Status.State);
        foreach (var minutes in new[] { 1, 2, 4, 8, 16, 30, 30 })
        {
            Assert.Equal(0, await Pass(feed, TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(10)));
            Assert.Equal(1, await Pass(feed, TimeSpan.FromSeconds(10)));
        }

        _source.Reply = () => new(WeatherSamples.Forecast());
        Assert.Equal(1, await Pass(feed, TimeSpan.FromMinutes(30)));
        Assert.Equal("ok", feed.Status.State);
        _source.Reply = () => new(null, "dns");
        Assert.Equal(1, await Pass(feed, TimeSpan.FromMinutes(30)));
        Assert.Equal(1, await Pass(feed, TimeSpan.FromMinutes(1))); // また 1 分から
    }

    [Fact]
    public async Task 同じ失敗はログに並べず_理由の符号だけを書く()
    {
        var replies = new Queue<WeatherReply>([new(null, "dns"), new(null, "timeout"), new(null, "dns"), new("{}"), new("""{ "error": true, "reason": "10.00 20.00" }"""), new(null, "status 503"), new(WeatherSamples.Forecast()), new(null, "dns")]);
        _source.Reply = replies.Dequeue;
        var feed = Feed();
        while (replies.Count > 0)
        {
            _clock.Advance(TimeSpan.FromMinutes(30));
            await feed.StepAsync(CancellationToken.None);
        }

        Assert.Equal(["weather failed (dns)", "weather failed (timeout)", "weather failed (bad_data)", "weather failed (status 503)", "weather ok", "weather failed (dns)"], _log);
    }

    [Fact]
    public async Task 場所の名前と座標と打った文字は_どのログにも出ない()
    {
        _settings = WeatherSamples.On(12.34, 56.78);
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        _source.Reply = () => throw new InvalidOperationException("12.34 56.78 見本の町"); // 例外の文に入っていても
        await Pass(feed, TimeSpan.FromMinutes(31));
        _source.Found = new(null, "dns");
        await feed.SearchAsync(WeatherSamples.Place, "ja", CancellationToken.None);
        Assert.Equal(["weather ok", "weather failed (error)"], _log);
    }

    [Fact]
    public async Task 前に取れた物は3時間まで出し_過ぎたら理由の文にする()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        _source.Reply = () => new(null, "timeout");
        await Pass(feed, WeatherFeed.Keep, TimeSpan.FromMinutes(1));
        Assert.Equal("ok", feed.Status.State);
        await Pass(feed, TimeSpan.FromSeconds(10));
        Assert.Equal(("failed", null), (feed.Status.State, feed.Status.Report));
    }

    [Fact]
    public async Task 場所を変えたらすぐに1回_続けて変えても1分に1回まで_前の場所の天気は出さない()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        await Pass(feed, TimeSpan.FromMinutes(5));
        _settings = WeatherSamples.On(11, 21);
        Assert.Equal("waiting", feed.Status.State);
        Assert.Equal(1, await Pass(feed, TimeSpan.FromSeconds(10)));
        for (var i = 0; i < 5; i++)
        {
            _settings = WeatherSamples.On(12 + i, 21);
            Assert.Equal(0, await Pass(feed, TimeSpan.FromSeconds(10)));
        }

        Assert.Equal(1, await Pass(feed, TimeSpan.FromSeconds(10)));
        Assert.Equal((16.0, 21.0), _source.Asked[^1]);
        Assert.Equal("ok", feed.Status.State);
        Assert.Equal(0, await Pass(feed, TimeSpan.FromMinutes(29)));
    }

    [Fact]
    public async Task 名前だけを変えても取りに行かず_失敗で待っている間に場所を変えたら待たない()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        _settings = _settings with { Weather = _settings.Weather with { Name = "家" } };
        Assert.Equal(0, await Pass(feed, TimeSpan.FromMinutes(20)));
        Assert.Equal("家", feed.Status.Place);

        _source.Reply = () => new(null, "dns");
        await Pass(feed, TimeSpan.FromHours(2));
        _settings = WeatherSamples.On(11, 21);
        await Pass(feed, TimeSpan.FromMinutes(1));
        Assert.Equal((11.0, 21.0), _source.Asked[^1]);
    }

    [Fact]
    public async Task オフにしたら取った物を捨て_オンに戻しても1分は空ける()
    {
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        var on = _settings;
        _settings = on with { Weather = on.Weather with { Enabled = false } };
        Assert.Equal(0, await Pass(feed, TimeSpan.FromSeconds(10)));
        _settings = on;
        Assert.Equal(0, await Pass(feed, TimeSpan.FromSeconds(40)));
        Assert.Equal("waiting", feed.Status.State);
        Assert.Equal(1, await Pass(feed, TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("place")]
    [InlineData("tile")]
    public async Task 取っている途中で要らなくなったら_やめて結果も使わない(string change)
    {
        _source.Gate = new();
        var feed = Feed();
        var step = feed.StepAsync(CancellationToken.None);
        await Task.Delay(20);
        Assert.False(step.IsCompleted);
        _settings = change switch
        {
            "off" => _settings with { Weather = _settings.Weather with { Enabled = false } },
            "place" => WeatherSamples.On(11, 21),
            _ => WeatherSamples.On(tile: false),
        };
        await step.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_source.Cancelled);
        Assert.Null(feed.Status.Report);
        Assert.Empty(_log); // 自分でやめたのは失敗ではない
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 返事と同時に要らなくなった時も_結果を使わない(bool ok)
    {
        _source.Reply = () =>
        {
            _settings = WeatherSamples.On(11, 21); // 取り消しが間に合わず、前の場所の返事が届いた
            return ok ? new(WeatherSamples.Forecast()) : new(null, "error");
        };
        var feed = Feed();
        await feed.StepAsync(CancellationToken.None);
        Assert.Single(_source.Asked);
        Assert.Null(feed.Status.Report);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task 終わる時は取っている途中でも止まる()
    {
        _source.Gate = new();
        using var stop = new CancellationTokenSource();
        var run = Feed().RunAsync(stop.Token);
        await Task.Delay(20);
        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_source.Cancelled);
        Assert.Empty(_log);
    }

    // ---- 場所を探す

    [Fact]
    public async Task 探すのは頼んだ時の1回だけで_オフの間と1文字では外へ出ない()
    {
        var feed = Feed();
        await Pass(feed, TimeSpan.FromHours(3), TimeSpan.FromMinutes(1));
        Assert.Empty(_source.Searched); // 見回りは探さない

        Assert.Equal("short", (await feed.SearchAsync(" 見 ", "ja", CancellationToken.None)).Reason);
        var on = _settings;
        _settings = on with { Weather = on.Weather with { Enabled = false } };
        Assert.Equal("off", (await feed.SearchAsync(WeatherSamples.Place, "ja", CancellationToken.None)).Reason);
        Assert.Empty(_source.Searched);

        _settings = WeatherSamples.On(null, null, tile: false); // 場所がまだ無くても、オンなら探せる
        Assert.Equal((0, null), await Count(feed.SearchAsync(" 見本の町 ", "ja", CancellationToken.None))); // results が無い = 見つからない
        Assert.Equal([(WeatherSamples.Place, "ja")], _source.Searched);
        await feed.SearchAsync(new string('x', 300), "en", CancellationToken.None);
        Assert.Equal(WeatherSettings.MaxName, _source.Searched[^1].Name.Length);
    }

    private static async Task<(int, string?)> Count(Task<WeatherSearch> search) => ((await search).Places.Count, (await search).Reason);

    [Fact]
    public async Task 見つかった場所は小数2桁に丸め_形の違う物は飛ばす()
    {
        var feed = Feed();
        _source.Found = new("""
            { "results": [ { "name": "見本の町", "latitude": 10.12345, "longitude": 20.98765, "admin1": "見本県", "country": "見本国" }, { "name": "場所なし" }, 5,
              { "name": "変", "latitude": 95, "longitude": 0 }, { "latitude": 1, "longitude": 2 }, { "name": "Sample", "latitude": -1, "longitude": 2, "country": 3 } ] }
            """);
        var found = await feed.SearchAsync("見本", "ja", CancellationToken.None);
        Assert.Equal([new WeatherPlace("見本の町", "見本県", "見本国", 10.12, 20.99), new("Sample", "", "", -1, 2)], found.Places);

        _source.Found = new("<html>");
        Assert.Equal("bad_data", (await feed.SearchAsync("見本", "ja", CancellationToken.None)).Reason);
        _source.Found = new(null, "timeout");
        Assert.Equal("timeout", (await feed.SearchAsync("見本", "ja", CancellationToken.None)).Reason);
    }

    // ---- まとめ役を通した時

    [Fact]
    public async Task まとめ役が回し_端末へ送る形に載り_知らせは出さない()
    {
        using var rig = new DashRig(WeatherSamples.On());
        using var svc = new DashboardService(() => rig.Settings, rig.Metrics, rig.Probes, rig.Sensors, rig.Quake, rig.Clock, _ => { }, quakeSandbox: true,
            delay: (_, ct) => Task.Delay(1, ct), weather: _source);
        var alerts = 0;
        svc.Alert += _ => alerts++;
        Assert.Equal("unavailable", svc.Snapshot().Tiles["w"].State);
        using var stop = new CancellationTokenSource();
        var run = svc.RunAsync(stop.Token);
        for (var i = 0; i < 500 && svc.Weather.State != "ok"; i++)
        {
            await Task.Delay(10);
        }

        var tile = svc.Snapshot().Tiles["w"];
        await stop.CancelAsync();
        await run;
        Assert.Equal(("ok", 7.6), (tile.State, tile.Value));
        Assert.Contains("\"weather\":{\"now\":\"rain\",\"day\":true,\"hi\":11,\"lo\":4,\"pop\":40,\"place\":\"見本の町\"", System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(svc.Snapshot())), StringComparison.Ordinal);
        Assert.Equal(0, alerts);
        Assert.Equal("off", (await new DashRig(WeatherSamples.On()).Service.SearchWeatherAsync("見本", "ja")).Reason); // 口が無ければ、オンでも出ない
    }

    private DashInputs In(WeatherStatus? w) =>
        new(null, new Dictionary<string, DiskSample>(), new("disabled", new Dictionary<string, double>()), false, [], new(false, false, [], null), Now: _clock.UtcNow, Weather: w);
}
