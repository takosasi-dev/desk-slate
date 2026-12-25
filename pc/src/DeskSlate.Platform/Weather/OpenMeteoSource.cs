// 天気サービス(Open-Meteo)の本物(INV-8 の緩め 2026-12-25)。1 回の呼び出しで GET を 1 回だけ。いつ行くか・行ってよいかは Core の WeatherFeed が決める。
// 行き先は下の 2 つの定数だけ。リダイレクトを追わず、余分なヘッダー(アプリや PC の名前)もクッキーも付けない。本文は 256 KiB まで、全部で 10 秒まで。証明書の検証には触らない。
// 失敗は決まった符号だけで返す(例外の文は、場所の入った URL を含むことがある)。
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class OpenMeteoSource : IWeatherSource
{
    internal const string ForecastHost = "https://api.open-meteo.com";
    internal const string SearchHost = "https://geocoding-api.open-meteo.com";
    internal const int MaxBytes = 256 * 1024;
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    public OpenMeteoSource()
        : this(NewHandler(), Timeout)
    {
    }

    /// <param name="handler">確かめでは、外へ出ない物を渡す。</param>
    internal OpenMeteoSource(HttpMessageHandler handler, TimeSpan timeout)
    {
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan }; // 本文を読む間も数えるため、時間は自分で切る
        _timeout = timeout;
    }

    internal static SocketsHttpHandler NewHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        PreAuthenticate = false,
        ActivityHeadersPropagator = null, // 追跡の番号(traceparent)を付けない
        MaxResponseDrainSize = 0, // 読まないと決めた本文を、読み捨てもしない
    };

    public Task<WeatherReply> ForecastAsync(double lat, double lon, CancellationToken ct) => GetAsync(ForecastUri(lat, lon), ct);

    public Task<WeatherReply> SearchAsync(string name, string language, CancellationToken ct) => GetAsync(SearchUri(name, language), ct);

    /// <summary>座標はここでも小数 2 桁にする(設定で丸めてあるのと、二重の歯止め)。</summary>
    internal static Uri ForecastUri(double lat, double lon) => new($"{ForecastHost}/v1/forecast?latitude={Degrees(lat)}&longitude={Degrees(lon)}"
        + "&current=temperature_2m,weather_code,is_day"
        + "&hourly=temperature_2m,weather_code,precipitation_probability"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
        + "&timezone=auto&forecast_days=4");

    internal static Uri SearchUri(string name, string language) =>
        new($"{SearchHost}/v1/search?name={Uri.EscapeDataString(name)}&count=10&language={Uri.EscapeDataString(language)}&format=json");

    private static string Degrees(double v) => WeatherSettings.Round(v).ToString("0.00", CultureInfo.InvariantCulture);

    private async Task<WeatherReply> GetAsync(Uri uri, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is not 200 and var code)
            {
                return new(null, $"status {code.ToString(CultureInfo.InvariantCulture)}");
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                return new(null, "too_large");
            }

            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var buffer = new byte[MaxBytes + 1];
            var got = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token).ConfigureAwait(false);
            return got > MaxBytes ? new(null, "too_large") : new(Encoding.UTF8.GetString(buffer, 0, got));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(null, "timeout");
        }
        catch (HttpRequestException e)
        {
            return new(null, e.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "dns",
                HttpRequestError.ConnectionError => "refused",
                HttpRequestError.SecureConnectionError => "tls",
                _ => "error",
            });
        }
        catch (IOException)
        {
            return new(null, "error"); // 本文の途中で切れた
        }
    }
}
