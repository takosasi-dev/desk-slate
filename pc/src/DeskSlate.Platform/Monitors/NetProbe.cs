// 監視の 1 回分(仕様書 §9.6・INV-15)。tcp は接続だけ、http は GET だけ(認証なし・リダイレクトは自分で 3 回まで・本文を読まない・証明書の検証は既定のまま)、
// ping は System.Net.NetworkInformation.Ping、file は更新時刻(ネットワークのドライブでも 5 秒で打ち切る)。
// 失敗の理由は決まった短い文字だけ(URL や例外の文を入れない。FR-31・AC-37)。例外は外に出さない。
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class NetProbe : IProbeNet
{
    internal const int MaxRedirects = 3;
    private static readonly TimeSpan FileTimeout = TimeSpan.FromSeconds(5);

    // AllowAutoRedirect を切って自分で追う。クッキーも資格情報も持たない。証明書の検証の設定には触らない(INV-15)
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        PreAuthenticate = false,
        MaxResponseDrainSize = 0, // 本文を読まない(INV-15)。既定では、接続を使い回すために 1 MiB まで読み捨てる
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public async Task<ProbeResult> CheckAsync(MonitorDef target, CancellationToken ct)
    {
        var timeout = TimeSpan.FromMilliseconds(Math.Clamp(target.TimeoutMs, 500, 30000));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(target.Type == "file" ? FileTimeout : timeout);
        try
        {
            return target.Type switch
            {
                "tcp" => await TcpAsync(target.Host, target.Port, cts.Token).ConfigureAwait(false),
                "http" => await HttpAsync(target.Url, cts.Token).ConfigureAwait(false),
                "ping" => await PingAsync(target.Host, timeout, cts.Token).ConfigureAwait(false),
                "file" => await FileAsync(target.Path, target.MaxAgeSec ?? 180, cts.Token).ConfigureAwait(false),
                _ => new(false, "bad_type"),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, "timeout");
        }
        catch (TimeoutException)
        {
            return new(false, "timeout");
        }
        catch (SocketException e)
        {
            return new(false, Reason(e.SocketErrorCode));
        }
        catch (HttpRequestException e)
        {
            return new(false, e.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "dns",
                HttpRequestError.ConnectionError => "refused",
                HttpRequestError.SecureConnectionError => "tls",
                _ => "error",
            });
        }
        catch (PingException e)
        {
            return new(false, e.InnerException is SocketException s ? Reason(s.SocketErrorCode) : "error");
        }
        catch (OperationCanceledException)
        {
            throw; // 呼んだ側が止めた
        }
#pragma warning disable CA1031 // 監視の 1 回の失敗として数え、見回りを止めない(理由は決まった文字だけ)
        catch (Exception)
#pragma warning restore CA1031
        {
            return new(false, "error");
        }
    }

    /// <summary>http と https だけ、利用者名とパスワードを含まない物だけ(§9.6・INV-15)。リダイレクトの先にも当てる。</summary>
    internal static bool IsAllowedUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.UserInfo.Length == 0;

    private static async Task<ProbeResult> TcpAsync(string? host, int? port, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host) || port is not (>= 1 and <= 65535))
        {
            return new(false, "bad_target");
        }

        using var client = new TcpClient();
        await client.ConnectAsync(host, port.Value, ct).ConfigureAwait(false);
        return new(true); // 確立したらすぐ閉じる
    }

    private static async Task<ProbeResult> HttpAsync(string? url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowedUrl(uri))
        {
            return new(false, "bad_target");
        }

        for (var redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code is >= 300 and < 400 && redirects < MaxRedirects && response.Headers.Location is { } location
                && new Uri(uri, location) is var next && IsAllowedUrl(next))
            {
                uri = next;
                continue;
            }

            // 追わなかった 3xx(4 回目・Location なし・追えない先)も 200〜399 なので成功(§9.6)。本文は読まずに捨てる
            return code is >= 200 and < 400 ? new(true) : new(false, $"status {code}");
        }
    }

    private static async Task<ProbeResult> PingAsync(string? host, TimeSpan timeout, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new(false, "bad_target");
        }

        using var ping = new Ping();
        var reply = await ping.SendPingAsync(host, timeout, cancellationToken: ct).ConfigureAwait(false);
        return reply.Status switch
        {
            IPStatus.Success => new(true),
            IPStatus.TimedOut => new(false, "timeout"),
            _ => new(false, "unreachable"),
        };
    }

    private static async Task<ProbeResult> FileAsync(string? path, int maxAgeSec, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new(false, "bad_target");
        }

        // FileInfo はネットワークのドライブで長く止まることがあるので、別のスレッドで読んで 5 秒で見切る
        var written = await Task.Run(() =>
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.LastWriteTimeUtc : (DateTime?)null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }, CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);
        if (written is not { } at)
        {
            return new(false, "missing");
        }

        return DateTime.UtcNow - at <= TimeSpan.FromSeconds(maxAgeSec) ? new(true) : new(false, "stale");
    }

    private static string Reason(SocketError code) => code switch
    {
        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "dns",
        SocketError.TimedOut => "timeout",
        SocketError.ConnectionRefused => "refused",
        _ => "unreachable",
    };
}
