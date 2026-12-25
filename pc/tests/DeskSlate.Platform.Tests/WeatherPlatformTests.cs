// 天気サービスの本物の部品(OpenMeteoSource)を、外へ出ずに確かめる。本番と同じ SocketsHttpHandler の手前に、行き先を 127.0.0.1 の空きポートの偽のサーバーへ付け替える物を挟む。
// 行き先(2 つのホスト)・送るヘッダー・リダイレクト・大きさ・時間・失敗の符号と、Weather フォルダのソースに余分な住所や WebSocket が無いこと。
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.Platform.Tests;

public sealed partial class WeatherPlatformTests
{
    /// <summary>頼まれた行き先を覚えて、偽のサーバーへ付け替える。ほかへは出られない。</summary>
    private sealed class ToLoopback(int port) : DelegatingHandler(OpenMeteoSource.NewHandler())
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            request.RequestUri = new Uri($"http://127.0.0.1:{port}{request.RequestUri!.PathAndQuery}");
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>生の TCP の偽のサーバー。来た要求の頭をそのまま覚え、answer が返事を書く。</summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public FakeServer(Func<NetworkStream, CancellationToken, Task> answer)
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var one = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one, _stop.Token) == 1)
                    {
                        head.Append((char)one[0]);
                    }

                    Heads.Enqueue(head.ToString());
                    try
                    {
                        await answer(stream, _stop.Token);
                    }
                    catch (IOException)
                    {
                        // 相手が読むのをやめて閉じた
                    }
                }
            });
        }

        public int Port { get; }

        public ConcurrentQueue<string> Heads { get; } = new();

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }

    private static Func<NetworkStream, CancellationToken, Task> Says(string head, string body = "") =>
        async (s, ct) => await s.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {head}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}"), ct);

    private static async Task<(WeatherReply Reply, List<Uri> Asked, List<string> Heads)> AskAsync(Func<NetworkStream, CancellationToken, Task> answer,
        Func<OpenMeteoSource, Task<WeatherReply>>? ask = null, double seconds = 5)
    {
        using var server = new FakeServer(answer);
        using var handler = new ToLoopback(server.Port);
        var source = new OpenMeteoSource(handler, TimeSpan.FromSeconds(seconds));
        var reply = await (ask ?? (s => s.ForecastAsync(10, 20, CancellationToken.None)))(source);
        return (reply, handler.Asked, [.. server.Heads]);
    }

    [Fact]
    public async Task 予報は_api_open_meteo_com_へ_GET_1回_座標は小数2桁_余分なヘッダーを付けない()
    {
        var (reply, asked, heads) = await AskAsync(Says("200 OK", """{ "a": "見本" }"""), s => s.ForecastAsync(10.123456, -20.98765, CancellationToken.None));
        Assert.Equal(new WeatherReply("""{ "a": "見本" }"""), reply);
        Assert.Equal("https://api.open-meteo.com/v1/forecast?latitude=10.12&longitude=-20.99&current=temperature_2m,weather_code,is_day"
            + "&hourly=temperature_2m,weather_code,precipitation_probability&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=4",
            Assert.Single(asked).AbsoluteUri);
        var lines = Assert.Single(heads).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("GET /v1/forecast?", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Host: ", Assert.Single(lines[1..]), StringComparison.Ordinal); // 行き先のほかは、何も名乗らない
    }

    [Fact]
    public async Task 場所は_geocoding_api_open_meteo_com_で探し_打った文字は住所を変えられない()
    {
        var (reply, asked, heads) = await AskAsync(Says("200 OK", "{}"), s => s.SearchAsync("見本 の町&count=99#/../x", "ja", CancellationToken.None));
        Assert.Equal("{}", reply.Body);
        Assert.Equal("https://geocoding-api.open-meteo.com/v1/search?name=%E8%A6%8B%E6%9C%AC%20%E3%81%AE%E7%94%BA%26count%3D99%23%2F..%2Fx&count=10&language=ja&format=json", Assert.Single(asked).AbsoluteUri);
        Assert.Single(heads);
    }

    [Theory]
    [InlineData("301 Moved Permanently")]
    [InlineData("302 Found")]
    [InlineData("307 Temporary Redirect")]
    public async Task リダイレクトは追わない(string status)
    {
        var (reply, _, heads) = await AskAsync(Says(status + "\r\nLocation: /elsewhere", "x"));
        Assert.Equal(new WeatherReply(null, "status " + status[..3]), reply);
        Assert.Single(heads);
    }

    [Theory]
    [InlineData("400 Bad Request", "status 400")]
    [InlineData("429 Too Many Requests", "status 429")]
    [InlineData("503 Service Unavailable", "status 503")]
    [InlineData("204 No Content", "status 204")]
    public async Task 失敗は番号だけを返す(string status, string reason)
    {
        var (reply, _, _) = await AskAsync(Says(status, """{ "error": true, "reason": "10.00" }"""));
        Assert.Equal(new WeatherReply(null, reason), reply);
    }

    [Fact]
    public async Task 本文は_256_KiB_まで_長さを名乗らない物も途中でやめる()
    {
        Assert.Equal(256 * 1024, OpenMeteoSource.MaxBytes);
        Assert.Equal(OpenMeteoSource.MaxBytes, (await AskAsync(Says("200 OK", new string('x', OpenMeteoSource.MaxBytes)))).Reply.Body!.Length);
        Assert.Equal("too_large", (await AskAsync(Says("200 OK", new string('x', OpenMeteoSource.MaxBytes + 1)))).Reply.Reason);

        long sent = 0;
        var (reply, _, _) = await AskAsync(async (s, ct) =>
        {
            await s.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
            var block = new byte[64 * 1024];
            while (sent < 64L * 1024 * 1024)
            {
                await s.WriteAsync(block, ct);
                sent += block.Length;
            }
        });
        Assert.Equal("too_large", reply.Reason);
        Assert.InRange(sent, 1, 32L * 1024 * 1024); // 全部は受け取っていない
    }

    [Fact]
    public async Task 返事が無い時も_本文を少しずつ引き延ばされた時も_決めた時間で諦める()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), OpenMeteoSource.Timeout);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("timeout", (await AskAsync((_, ct) => Task.Delay(Timeout.Infinite, ct), seconds: 0.5)).Reply.Reason);
        Assert.Equal("timeout", (await AskAsync(async (s, ct) =>
        {
            await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\n"u8.ToArray(), ct);
            while (true)
            {
                await s.WriteAsync("x"u8.ToArray(), ct);
                await Task.Delay(50, ct);
            }
        }, seconds: 0.5)).Reply.Reason);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0.9, 20);
    }

    [Fact]
    public async Task つながらない時と_途中で切れた時は符号で返し_取り消しは外へ出す()
    {
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        using var nowhere = new ToLoopback(port);
        Assert.Equal("refused", (await new OpenMeteoSource(nowhere, TimeSpan.FromSeconds(8)).ForecastAsync(10, 20, CancellationToken.None)).Reason);

        Assert.Equal("error", (await AskAsync(async (s, ct) => await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\nConnection: close\r\n\r\nabc"u8.ToArray(), ct))).Reply.Reason);

        // HTTP でない返事: 例外の文(返事の中身を含む)は出さない
        Assert.Equal(new WeatherReply(null, "error"), (await AskAsync(async (s, ct) => await s.WriteAsync("SAMPLE 10.00\r\n\r\n"u8.ToArray(), ct))).Reply);

        using var stop = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync((_, ct) => Task.Delay(Timeout.Infinite, ct), s => s.ForecastAsync(10, 20, stop.Token)));
    }

    [Fact]
    public void 本番の部品は_リダイレクトとクッキーを使わず_証明書の検証に触らない()
    {
        using var h = OpenMeteoSource.NewHandler();
        Assert.False(h.AllowAutoRedirect);
        Assert.False(h.UseCookies);
        Assert.Null(h.Credentials);
        Assert.Null(h.SslOptions.RemoteCertificateValidationCallback);
        Assert.Null(h.ActivityHeadersPropagator);
    }

    [GeneratedRegex(@"[a-z][a-z0-9+.-]*://[^/""\s?]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\b(ClientWebSocket|WebSocket|TcpClient|UdpClient|Socket|HttpMethod\.(?!Get\b)\w+|PostAsync|PutAsync|DefaultRequestHeaders|UserAgent|ServerCertificateCustomValidationCallback|SslOptions|AllowAutoRedirect = true)\b")]
    private static partial Regex Forbidden();

    [Fact]
    public void INV8_Weather_フォルダの住所は2つだけで_WebSocket_も_GET_のほかも無い()
    {
        var files = Directory.GetFiles(Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Weather"), "*.cs", SearchOption.AllDirectories);
        var text = string.Join('\n', files.Select(File.ReadAllText));
        Assert.Equal(["https://api.open-meteo.com", "https://geocoding-api.open-meteo.com"], Address().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(Forbidden().Matches(text).Select(m => m.Value));

        // 行き先の名前は、ほかのソースのどこにも無い(出どころのリンク open-meteo.com は別の名前)
        var others = Directory.EnumerateFiles(Path.Combine(Repo.Pc, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !files.Contains(f) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        Assert.DoesNotContain(others, f => File.ReadAllText(f).Contains("api.open-meteo.com", StringComparison.Ordinal));
    }
}
