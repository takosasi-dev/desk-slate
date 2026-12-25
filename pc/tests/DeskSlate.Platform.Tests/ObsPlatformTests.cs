// OBS の Platform 側: 本物のソケットを、127.0.0.1 の空きポートに立てた偽の OBS だけで確かめる(既定の 4455 には 1 回もつながない)。
// パスワードの守り(DPAPI)、Obs のフォルダの住所の見張りも。
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.Platform.Tests;

public sealed partial class ObsPlatformTests
{
    private const string Secret = "ZqSecretMark";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // ---- ソケット

    [Fact]
    public async Task サブプロトコルを付け_送りは順に_かけらはまとめて_閉じた番号を返す()
    {
        var asked = "";
        var got = new List<string>();
        using var server = new LoopbackObs(async (ws, protocol) =>
        {
            asked = protocol;
            for (var i = 0; i < 50; i++)
            {
                got.Add(await LoopbackObs.ReadAsync(ws));
            }

            var bytes = Encoding.UTF8.GetBytes("場面");
            await ws.SendAsync(bytes.AsMemory(0, 4), WebSocketMessageType.Text, false, CancellationToken.None); // 2 文字目の途中で切る
            await ws.SendAsync(bytes.AsMemory(4), WebSocketMessageType.Text, true, CancellationToken.None);
            await ws.CloseOutputAsync((WebSocketCloseStatus)4009, "x", CancellationToken.None);
        });
        var received = new List<string>();
        Task sent = Task.CompletedTask;
        var code = await new ObsSocket().RunAsync(server.Port, send => sent = Task.WhenAll(Enumerable.Range(0, 50).Select(i => send($"{i}", CancellationToken.None))),
            received.Add, CancellationToken.None).WaitAsync(Limit);
        await sent;
        Assert.Equal((4009, "obswebsocket.json"), (code, asked));
        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"{i}"), got);
        Assert.Equal(["場面"], received);
    }

    [Fact]
    public async Task 一件が_1_MiB_を超えたら切り_相手がいなければ例外_取り消しで終わる()
    {
        using (var server = new LoopbackObs(async (ws, _) =>
        {
            await ws.SendAsync(new byte[P2PQuakeSocket.MaxMessageBytes + 1], WebSocketMessageType.Text, true, CancellationToken.None);
            await Task.Delay(Timeout.Infinite); // すぐ切ると、読み残しごと消えて別の例外になる
        }))
        {
            var big = 0;
            await Assert.ThrowsAsync<InvalidDataException>(() => new ObsSocket().RunAsync(server.Port, _ => { }, _ => big++, CancellationToken.None).WaitAsync(Limit));
            Assert.Equal(0, big);
        }

        await Assert.ThrowsAsync<WebSocketException>(() => new ObsSocket().RunAsync(LoopbackObs.FreePort(), _ => { }, _ => { }, CancellationToken.None).WaitAsync(Limit));

        using var quiet = new LoopbackObs((_, _) => Task.Delay(Timeout.Infinite));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ObsSocket().RunAsync(quiet.Port, _ => stop.Cancel(), _ => { }, stop.Token).WaitAsync(Limit));
    }

    [Fact]
    public async Task ObsClient_と本物のソケットの通し_名乗って押して_切れたら消える()
    {
        const string salt = "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", challenge = "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=";
        JsonObject? identify = null;
        var commands = new List<string>();
        using var close = new SemaphoreSlim(0);
        using var server = new LoopbackObs(async (ws, _) =>
        {
            Task Send(string json) => ws.SendAsync(Encoding.UTF8.GetBytes(json).AsMemory(), WebSocketMessageType.Text, true, CancellationToken.None).AsTask();
            await Send("""{"op":0,"d":{"rpcVersion":1,"authentication":{"challenge":"CH","salt":"SA"}}}""".Replace("CH", challenge, StringComparison.Ordinal).Replace("SA", salt, StringComparison.Ordinal));
            identify = JsonNode.Parse(await LoopbackObs.ReadAsync(ws))!["d"]!.AsObject();
            await Send("""{"op":2,"d":{"negotiatedRpcVersion":1}}""");
            while (true)
            {
                var d = JsonNode.Parse(await LoopbackObs.ReadAsync(ws))!["d"]!;
                var type = (string)d["requestType"]!;
                await Send("""{"op":7,"d":{"requestId":"ID","requestStatus":{"result":true,"code":100},"responseData":{"outputActive":false,"currentProgramSceneName":"Game","scenes":[{"sceneName":"Game"}],"inputs":[]}}}""".Replace("ID", (string)d["requestId"]!, StringComparison.Ordinal));
                if (type.StartsWith("Get", StringComparison.Ordinal))
                {
                    continue;
                }

                commands.Add(type);
                await close.WaitAsync();
                return; // OBS が落ちた(閉じる挨拶なしで切れる)
            }
        });
        var settings = new ObsSettings { Enabled = true, Port = server.Port, Password = ObsPassword.Protect("supersecretpassword") };
        using var stop = new CancellationTokenSource();
        var client = new ObsClient(new ObsSocket(), () => settings, ObsPassword.Unprotect, SystemClock.Instance, _ => { });
        var run = client.RunAsync(stop.Token);
        await Until(() => client.Status.Link == ObsLink.Connected);
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=", (string?)identify!["authentication"]);
        Assert.True(client.Look(new ObsAction { Command = "scene", Name = "Game" }).Lit);
        Assert.Null(await client.PressAsync(new ObsAction()).WaitAsync(Limit));
        Assert.Equal(["StartStream"], commands);
        close.Release();
        await Until(() => client.Status.Link == ObsLink.Waiting);
        Assert.False(client.Look(new ObsAction { Command = "scene", Name = "Game" }).Lit);
        await stop.CancelAsync();
        await run.WaitAsync(Limit);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    // ---- パスワード

    [Fact]
    public void パスワードは守って戻せ_中身に平文が無い()
    {
        var stored = ObsPassword.Protect(Secret + "日本");
        Assert.Equal(Secret + "日本", ObsPassword.Unprotect(stored));
        Assert.DoesNotContain(Secret, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, Encoding.Latin1.GetString(Convert.FromBase64String(stored)), StringComparison.Ordinal);
        Assert.Equal("", ObsPassword.Protect(""));
    }

    [Theory]
    [InlineData(Secret)] // 平文を手で書いた
    [InlineData("eA==")]
    [InlineData("")]
    public void 戻せない物は_例外にせず_null(string stored) => Assert.Null(ObsPassword.Unprotect(stored));

    // ---- 住所の見張り

    [GeneratedRegex(@"\b(HttpClient|WebClient|HttpWebRequest|TcpClient|Dns)\b")]
    private static partial Regex OtherClients();

    [GeneratedRegex(@"\d+\.\d+\.\d+\.\d+|localhost|://|new Uri\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [Fact]
    public void INV8_Obs_のフォルダに_HTTP_のクライアントと_127_0_0_1_のほかの住所が無い()
    {
        Assert.Equal("127.0.0.1", ObsSocket.Host);
        var files = Directory.GetFiles(Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Obs"), "*.cs", SearchOption.AllDirectories);
        Assert.True(files.Length >= 2);
        var code = string.Join('\n', files.SelectMany(File.ReadAllLines).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        Assert.DoesNotMatch(OtherClients(), code);
        Assert.Equal(["127.0.0.1"], Address().Matches(code).Select(m => m.Value));
        Assert.Contains("""new UriBuilder("ws", Host, port)""", code, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(code, "ConnectAsync")); // つなぐ所は 1 つだけ
    }

    [Fact]
    public void 試験のソースは_本物の口を_4455_で呼ばない()
    {
        // 依頼者の本物の OBS につながらないように: ObsSocket を使う試験はこのファイルだけで、番号は空きポートからしか取らない
        var tests = Directory.EnumerateFiles(Path.Combine(Repo.Pc, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && Regex.IsMatch(File.ReadAllText(f), @"new ObsSocket\b"))
            .Select(Path.GetFileName);
        Assert.Equal(["ObsPlatformTests.cs"], tests);
        Assert.NotEqual(ObsSettings.DefaultPort, LoopbackObs.FreePort());
    }
}

/// <summary>127.0.0.1 の空きポートに立てる偽の OBS。つながった 1 本ごとに、渡した手順を流す(終われば線を切る)。</summary>
internal sealed class LoopbackObs : IDisposable
{
    private readonly HttpListener _listener = new();

    public LoopbackObs(Func<WebSocket, string, Task> serve)
    {
        Port = FreePort();
        _listener.Prefixes.Add($"http://{IPAddress.Loopback}:{Port}/");
        _listener.Start();
        _ = Task.Run(() => ServeAsync(serve));
    }

    public int Port { get; }

    public static int FreePort()
    {
        while (true)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            if (port != ObsSettings.DefaultPort)
            {
                return port;
            }
        }
    }

    public static async Task<string> ReadAsync(WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        var got = await ws.ReceiveAsync(buffer, CancellationToken.None);
        return Encoding.UTF8.GetString(buffer, 0, got.Count);
    }

    public void Dispose() => _listener.Close();

    private async Task ServeAsync(Func<WebSocket, string, Task> serve)
    {
        while (true)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                var protocol = context.Request.Headers["Sec-WebSocket-Protocol"] ?? "";
                var ws = (await context.AcceptWebSocketAsync(protocol.Length > 0 ? protocol : null)).WebSocket;
                await serve(ws, protocol);
                if (ws.State == WebSocketState.Open)
                {
                    ws.Abort();
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return; // 片付けた
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException)
            {
                // 相手が先に切った
            }
        }
    }
}
