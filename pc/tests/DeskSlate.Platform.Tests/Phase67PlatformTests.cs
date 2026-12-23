// Phase 6〜7 の Platform(基本の値・監視・地震の口・センサーのパイプ・SensorTask・SensorHost の当て方)を、外のネットにつながずに確かめる。
// サーバーは 127.0.0.1 の 47900 番台の HttpListener と TcpListener、パイプは使い捨ての名前だけ。SensorHost・UAC・P2P地震情報には触らない。
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using DeskSlate.Core;
using DeskSlate.Platform;
using DeskSlate.SensorHost;

namespace DeskSlate.Platform.Tests;

public class Phase67PlatformTests
{
    // ---- SystemMetrics(読むだけ)

    [Fact]
    public void 基本の値は_2_回目の読みで_範囲の中に入る()
    {
        var metrics = new SystemMetrics();
        var first = metrics.Read();
        Assert.Null(first.CpuPercent); // 差が取れない
        Thread.Sleep(1100);
        var m = metrics.Read();
        Assert.InRange(m.CpuPercent!.Value, 0, 100);
        Assert.True(m.MemTotalGb > 1);
        Assert.InRange(m.MemUsedGb!.Value, 0, m.MemTotalGb!.Value);
        Assert.True(m.GpuPercent is null or (>= 0 and <= 100));
        Assert.True(m.NetSendBytesPerSec is null or >= 0);
        Assert.True(m.NetRecvBytesPerSec is null or >= 0);
        Assert.True(m.BatteryPercent is null or (>= 0 and <= 100));
    }

    [Fact]
    public void ディスクは空きと全体を_GB_で返し_読めない名前は_null()
    {
        var metrics = new SystemMetrics();
        var system = Path.GetPathRoot(Environment.SystemDirectory)![..2];
        var c = metrics.ReadDisk(system);
        Assert.Equal(system, c.Drive);
        Assert.True(c.TotalGb > 1);
        Assert.InRange(c.FreeGb!.Value, 0, c.TotalGb!.Value);
        Assert.Equal(new DiskSample("?:", null, null), metrics.ReadDisk("?:"));
    }

    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "Intel(R) Ethernet Connection (14) I219-V", true)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6E AX211 160MHz", true)]
    [InlineData(NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter #2", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "VirtualBox Host-Only Ethernet Adapter", false)]
    [InlineData(NetworkInterfaceType.Unknown, "WireGuard Tunnel", false)]
    [InlineData(NetworkInterfaceType.Ethernet, "WAN Miniport (IP)", false)]
    [InlineData(NetworkInterfaceType.Loopback, "Software Loopback Interface 1", false)]
    [InlineData(NetworkInterfaceType.Tunnel, "Teredo Tunneling Pseudo-Interface", false)]
    public void 仮想のインターフェースはネットの合計に入れない(NetworkInterfaceType type, string description, bool counted) =>
        Assert.Equal(counted, SystemMetrics.IsPhysical(type, description));

    [Fact]
    public void この_PC_のアドレスは_使っている口の_IPv4_だけを出す()
    {
        static IPAddress Ip(string s) => IPAddress.Parse(s);
        Assert.Equal(["192.168.1.10", "10.0.0.5"], LanAddresses.Pick([
            (NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter", true, Ip("172.20.0.1")), // 仮想の口
            (NetworkInterfaceType.Ethernet, "Intel(R) Ethernet Controller", false, Ip("10.0.0.5")),
            (NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6", true, Ip("fe80::1")),
            (NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6", true, Ip("192.168.1.10")),
            (NetworkInterfaceType.Ethernet, "USB Ethernet", false, Ip("169.254.10.20")), // つながっていない
            (NetworkInterfaceType.Loopback, "Software Loopback Interface 1", false, Ip("127.0.0.1")),
        ]));
        Assert.DoesNotContain("127.0.0.1", LanAddresses.Read());

        // Hyper-V の外部スイッチを作った PC: アドレスは仮想の口に移り、本物の口には無い。ゲートウェイのある仮想の口だけを代わりに出す
        Assert.Equal(["192.168.1.20"], LanAddresses.Pick([
            (NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter", false, Ip("172.20.0.1")),
            (NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter #2", true, Ip("192.168.1.20")),
            (NetworkInterfaceType.Ethernet, "Intel(R) Ethernet Controller", false, Ip("169.254.1.2")),
            (NetworkInterfaceType.Loopback, "Software Loopback Interface 1", true, Ip("127.0.0.1")),
        ]));
    }

    // ---- NetProbe(AC-23 ほか)

    [Fact]
    public async Task AC23_http_は_GET_だけで_4_回目のリダイレクトを追わず_302_で成功()
    {
        using var server = new LoopbackHttp();
        var result = await new NetProbe().CheckAsync(Http(server.Prefix + "loop/0"), CancellationToken.None);
        Assert.Equal(new ProbeResult(true), result);
        Assert.Equal(["/loop/0", "/loop/1", "/loop/2", "/loop/3"], server.Requests.Select(r => r.Path));
        Assert.All(server.Requests, r => Assert.Equal("GET", r.Method));
        Assert.All(server.Requests, r => Assert.False(r.HasAuthOrCookie));
    }

    [Fact]
    public async Task AC23_http_は_404_で失敗_302_と_200_で成功()
    {
        using var server = new LoopbackHttp();
        var probe = new NetProbe();
        Assert.Equal(new ProbeResult(false, "status 404"), await probe.CheckAsync(Http(server.Prefix + "404"), CancellationToken.None));
        Assert.Equal(new ProbeResult(true), await probe.CheckAsync(Http(server.Prefix + "302"), CancellationToken.None));
        Assert.Equal(new ProbeResult(true), await probe.CheckAsync(Http(server.Prefix + "ok"), CancellationToken.None));
    }

    [Fact]
    public async Task http_の理由に_URL_の問い合わせの部分が入らない()
    {
        using var server = new LoopbackHttp();
        var result = await new NetProbe().CheckAsync(Http(server.Prefix + "404?token=abc"), CancellationToken.None);
        Assert.Equal(new ProbeResult(false, "status 404"), result);
    }

    [Theory]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("ftp://example.com/")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("example.com")]
    public async Task AC23_利用者名つき_http_でない_URL_は送らずに失敗(string url)
    {
        Assert.False(NetProbe.IsAllowedUrl(Uri.TryCreate(url, UriKind.Absolute, out var u) ? u : null));
        Assert.Equal(new ProbeResult(false, "bad_target"), await new NetProbe().CheckAsync(Http(url), CancellationToken.None));
    }

    [Fact]
    public async Task tcp_は開いたポートで成功し_閉じたポートで_refused()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var probe = new NetProbe();
        var target = new MonitorDef { Type = "tcp", Host = "127.0.0.1", Port = port, TimeoutMs = 5000 };
        Assert.Equal(new ProbeResult(true), await probe.CheckAsync(target, CancellationToken.None));
        listener.Stop();
        Assert.Equal(new ProbeResult(false, "refused"), await probe.CheckAsync(target, CancellationToken.None));
    }

    [Fact]
    public async Task ping_は_127_0_0_1_に届く() =>
        Assert.Equal(new ProbeResult(true), await new NetProbe().CheckAsync(new MonitorDef { Type = "ping", Host = "127.0.0.1", TimeoutMs = 2000 }, CancellationToken.None));

    [Fact]
    public async Task file_は新しければ成功_古ければ_stale_無ければ_missing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"deskslate-test-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "x");
        try
        {
            var probe = new NetProbe();
            var target = new MonitorDef { Type = "file", Path = path, MaxAgeSec = 180 };
            Assert.Equal(new ProbeResult(true), await probe.CheckAsync(target, CancellationToken.None));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10));
            Assert.Equal(new ProbeResult(false, "stale"), await probe.CheckAsync(target, CancellationToken.None));
            Assert.Equal(new ProbeResult(false, "missing"), await probe.CheckAsync(target with { Path = path + ".none" }, CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task 知らない種類は_bad_type() =>
        Assert.Equal(new ProbeResult(false, "bad_type"), await new NetProbe().CheckAsync(new MonitorDef { Type = "ssh" }, CancellationToken.None));

    // ---- P2PQuakeSocket(JSON の文字の受け渡しだけ。P2P地震情報にはつながない)

    [Fact]
    public void 履歴の_URL_は_551_と_556_で_limit_は_1_から_100()
    {
        Assert.Equal("https://api-v2-sandbox.p2pquake.net/v2/history?codes=551&codes=556&limit=5",
            P2PQuakeSocket.HistoryUri(QuakeEndpoints.SandboxRest, 5).AbsoluteUri);
        Assert.EndsWith("limit=100", P2PQuakeSocket.HistoryUri(QuakeEndpoints.SandboxRest, 1000).AbsoluteUri, StringComparison.Ordinal);
        Assert.EndsWith("limit=1", P2PQuakeSocket.HistoryUri(QuakeEndpoints.SandboxRest, 0).AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 決めたアドレスのほかには_つなぐ前に例外()
    {
        var socket = new P2PQuakeSocket();
        await Assert.ThrowsAsync<ArgumentException>(() => socket.RunAsync(new Uri("ws://127.0.0.1:47999/"), () => { }, _ => Task.CompletedTask, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => socket.RunAsync(new Uri("wss://example.com/v2/ws"), () => { }, _ => Task.CompletedTask, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => socket.HistoryAsync(new Uri("https://example.com/v2/"), 5, CancellationToken.None));
    }

    [Fact]
    public async Task 分かれて届いた_1_件を文字が割れずに_1_件で渡し_閉じたら戻る()
    {
        const string first = """{"code":551,"id":"a1","earthquake":{"hypocenter":{"name":"宮古島近海","magnitude":4.0},"maxScale":10}}""";
        const string second = """{"code":556,"id":"b2","cancelled":true}""";
        var bytes = Encoding.UTF8.GetBytes(first);
        var split = Encoding.UTF8.GetByteCount(first[..first.IndexOf('宮', StringComparison.Ordinal)]) + 1; // 「宮」の 3 バイトの途中で切る
        using var server = new LoopbackHttp(async ws =>
        {
            await ws.SendAsync(bytes.AsMemory(0, split), WebSocketMessageType.Text, false, CancellationToken.None);
            await ws.SendAsync(bytes.AsMemory(split), WebSocketMessageType.Text, true, CancellationToken.None);
            await ws.SendAsync(Encoding.UTF8.GetBytes(second), WebSocketMessageType.Text, true, CancellationToken.None);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        });
        using var client = new ClientWebSocket();
        await client.ConnectAsync(new Uri(server.Prefix.Replace("http://", "ws://", StringComparison.Ordinal)), CancellationToken.None);
        var got = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await P2PQuakeSocket.PumpAsync(client, m => { got.Add(m); return Task.CompletedTask; }, cts.Token);
        Assert.Equal([first, second], got);
    }

    [Fact]
    public async Task 一件が_1_MiB_を超えたら例外()
    {
        using var server = new LoopbackHttp(async ws =>
            await ws.SendAsync(new byte[P2PQuakeSocket.MaxMessageBytes + 1], WebSocketMessageType.Text, true, CancellationToken.None));
        using var client = new ClientWebSocket();
        await client.ConnectAsync(new Uri(server.Prefix.Replace("http://", "ws://", StringComparison.Ordinal)), CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidDataException>(() => P2PQuakeSocket.PumpAsync(client, _ => Task.CompletedTask, cts.Token));
    }

    // ---- SensorPipeClient と SensorHost の当て方(AC-20 の Platform 側)

    [Fact]
    public async Task AC20_パイプの_1_行を読み_壊れた行は捨て_切れたらつなぎ直す()
    {
        var name = "DeskSlate.Test." + Guid.NewGuid().ToString("N");
        var client = new SensorPipeClient(name, TimeSpan.FromMilliseconds(100));
        using var got = new BlockingCollection<SensorLine>();
        client.Line += got.Add;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var run = client.RunAsync(cts.Token);
        for (var round = 0; round < 2; round++)
        {
            using var server = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync(cts.Token);
            var text = "これは JSON ではない\n" + SensorMap.Line(DateTimeOffset.Now, "ok", [("cpuTemp", 52.0 + round), ("fan:1", 820)]) + "\n";
            await server.WriteAsync(Encoding.UTF8.GetBytes(text), cts.Token);
            await server.FlushAsync(cts.Token);
            Assert.True(got.TryTake(out var line, 5000));
            Assert.Equal("ok", line.Driver);
            Assert.Equal(52.0 + round, line.Values["cpuTemp"]);
            Assert.Equal(820, line.Values["fan:1"]);
        }

        await cts.CancelAsync();
        await run; // 止めたら例外なしで戻る
        Assert.Empty(got);
    }

    [Fact]
    public void パイプの行の読み_仕様書の例と崩れた形()
    {
        var line = SensorPipeClient.Parse("""{ "at": "2026-11-24T10:00:00+09:00", "driver": "missing", "sensors": [ { "id": "cpuTemp", "value": 52.0 }, { "id": "gpuTemp", "value": 48.0 }, { "id": "fan:1", "value": 820 } ] }""");
        Assert.NotNull(line);
        Assert.Equal(DateTimeOffset.Parse("2026-11-24T10:00:00+09:00", System.Globalization.CultureInfo.InvariantCulture), line.At);
        Assert.Equal("missing", line.Driver);
        Assert.Equal(3, line.Values.Count);

        var odd = SensorPipeClient.Parse("""{ "driver": 5, "sensors": [ { "id": 1, "value": 2 }, { "id": "x", "value": "hot" }, 7, { "id": "fan:2", "value": 900 } ] }""");
        Assert.Equal("unknown", odd!.Driver);
        Assert.Equal(["fan:2"], odd.Values.Keys);

        Assert.Null(SensorPipeClient.Parse("[1,2]"));
        Assert.Null(SensorPipeClient.Parse("{"));
    }

    [Fact]
    public void 当て方_cpu_は_Package_か_Tctl_gpu_は_GPU_Core_を先に()
    {
        Reading[] readings =
        [
            new("cpu", "Temperature", "CPU Core #1", 40f),
            new("cpu", "Temperature", "CPU Package", 55.04f),
            new("cpu", "Load", "CPU Total", 12f),
            new("gpu", "Temperature", "GPU Hot Spot", 60f),
            new("gpu", "Temperature", "GPU Core", 48f),
            new("gpu", "Fan", "GPU Fan 1", 1500f),
        ];
        Assert.Equal([("cpuTemp", 55.0), ("gpuTemp", 48.0)], SensorMap.Pick(readings));

        Reading[] amd = [new("cpu", "Temperature", "Core (Tctl/Tdie)", 61f), new("cpu", "Temperature", "CCD1 (Tdie)", 58f)];
        Assert.Equal([("cpuTemp", 61.0)], SensorMap.Pick(amd));
    }

    [Fact]
    public void 当て方_決めた名前が無ければ最初の温度_値の無い物は送らない()
    {
        Reading[] readings =
        [
            new("cpu", "Temperature", "Core Max", null),
            new("cpu", "Temperature", "Core Average", 45f),
            new("gpu", "Temperature", "GPU Memory", 50f),
        ];
        Assert.Equal([("cpuTemp", 45.0), ("gpuTemp", 50.0)], SensorMap.Pick(readings));
        Assert.Empty(SensorMap.Pick([]));
    }

    [Fact]
    public void 当て方_fan_はマザーボードとその下を見つけた順に_1_から()
    {
        Reading[] readings =
        [
            new("board", "Fan", "Fan #1", 820f),
            new("board", "Fan", "Fan #2", null),
            new("board", "Temperature", "System", 30f),
            new("board", "Fan", "Fan #3", 1200.4f),
            new("gpu", "Fan", "GPU Fan", 1500f),
        ];
        Assert.Equal([("fan:1", 820.0), ("fan:3", 1200.0)], SensorMap.Pick(readings));
    }

    [Fact]
    public void SensorHost_の行は本体の読みでそのまま読める()
    {
        var at = new DateTimeOffset(2026, 11, 24, 10, 0, 0, 123, TimeSpan.FromHours(9));
        var text = SensorMap.Line(at, "ok", [("cpuTemp", 52.0), ("fan:1", 820)]);
        Assert.DoesNotContain('\n', text);
        var line = SensorPipeClient.Parse(text)!;
        Assert.Equal(at.AddMilliseconds(-123), line.At);
        Assert.Equal(new Dictionary<string, double> { ["cpuTemp"] = 52.0, ["fan:1"] = 820 }, line.Values);
    }

    // ---- SensorTask(起動の形だけ。Start は呼ばない)

    [Fact]
    public void SensorTask_は昇格の動詞で窓を出さずに起動する形()
    {
        var info = SensorTask.StartInfo(@"C:\x\DeskSlate.SensorHost.exe", "--install-task S-1-5-21-1-2-3-1001");
        Assert.True(info.UseShellExecute);
        Assert.Equal("runas", info.Verb);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, info.WindowStyle);
        Assert.Equal("--install-task S-1-5-21-1-2-3-1001", info.Arguments);
    }

    [Fact]
    public void SensorTask_の名前は_SensorHost_が登録する名前と同じ()
    {
        var source = File.ReadAllText(Path.Combine(Repo.Pc, "src", "DeskSlate.SensorHost", "TaskInstaller.cs"));
        Assert.Contains($"TaskName = \"{SensorTask.TaskName}\"", source, StringComparison.Ordinal);
        Assert.Equal("DeskSlate.Sensors.S-1-5-21-1-2-3-1001", SensorPipeClient.PipeNameFor("S-1-5-21-1-2-3-1001"));
    }

    private static MonitorDef Http(string url) => new() { Type = "http", Url = url, TimeoutMs = 5000 };
}

/// <summary>127.0.0.1 の 47900 番台に立てる HttpListener。http は決まった応答、WebSocket は渡した手順を流す。</summary>
internal sealed class LoopbackHttp : IDisposable
{
    private readonly HttpListener _listener;

    public LoopbackHttp(Func<WebSocket, Task>? webSocket = null)
    {
        (_listener, Prefix) = Start();
        _ = Task.Run(() => ServeAsync(webSocket));
    }

    public string Prefix { get; }

    public ConcurrentQueue<(string Method, string Path, bool HasAuthOrCookie)> Requests { get; } = new();

    public void Dispose() => _listener.Close();

    // ほかの担当のテストと同時に回るので、塞がっていたら次の番号を試す(0.0.0.0 にしない)
    private static (HttpListener, string) Start()
    {
        for (var port = 47900; port < 48000; port++)
        {
            var listener = new HttpListener();
            var prefix = $"http://127.0.0.1:{port}/";
            listener.Prefixes.Add(prefix);
            try
            {
                listener.Start();
                return (listener, prefix);
            }
            catch (HttpListenerException)
            {
                listener.Close();
            }
        }

        throw new InvalidOperationException("47900 番台に空きがありません");
    }

    private async Task ServeAsync(Func<WebSocket, Task>? webSocket)
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            if (webSocket is not null && context.Request.IsWebSocketRequest)
            {
                var ws = await context.AcceptWebSocketAsync(null);
                await webSocket(ws.WebSocket);
                continue;
            }

            var path = context.Request.Url!.AbsolutePath;
            Requests.Enqueue((context.Request.HttpMethod, path, context.Request.Headers["Authorization"] is not null || context.Request.Headers["Cookie"] is not null));
            var response = context.Response;
            response.Headers.Add("Set-Cookie", "s=1"); // 次の要求(リダイレクトの先)に Cookie が付かないことを見る
            if (path.StartsWith("/loop/", StringComparison.Ordinal))
            {
                response.StatusCode = 302;
                response.RedirectLocation = $"/loop/{int.Parse(path[6..], System.Globalization.CultureInfo.InvariantCulture) + 1}";
            }
            else
            {
                response.StatusCode = path switch { "/404" => 404, "/302" => 302, _ => 200 };
            }

            response.Close();
        }
    }
}

internal static class Repo
{
    /// <summary>pc\ のフォルダ(DeskSlate.sln のある所)。</summary>
    public static string Pc { get; } = Find();

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DeskSlate.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("DeskSlate.sln が見つかりません");
    }
}
