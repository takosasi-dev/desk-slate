// OBS(obs-websocket)との線の本物。つなぐ先はこの PC の中(127.0.0.1)だけで、呼ぶ側はポートの番号しか選べない(INV-8 を緩めた範囲はここまで)。
// 1 回の RunAsync で 1 接続だけ。つなぎ直し・名乗り・期限は Core の ObsClient が決める。受ける 1 件は 1 MiB まで。
using System.Net.WebSockets;
using System.Text;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class ObsSocket : IObsSocket
{
    internal const string Host = "127.0.0.1";

    public async Task<int?> RunAsync(int port, Action<Func<string, CancellationToken, Task>> opened, Action<string> onMessage, CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("obswebsocket.json");
        socket.Options.Proxy = null; // PC にプロキシの設定があっても、外を回らせない
        await socket.ConnectAsync(new UriBuilder("ws", Host, port).Uri, ct).ConfigureAwait(false);
        using var one = new SemaphoreSlim(1); // 送りは同時に 1 つまで(ClientWebSocket の決まり)
        opened(async (text, stop) =>
        {
            await one.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                await socket.SendAsync(Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
            }
            finally
            {
                one.Release();
            }
        });
        await P2PQuakeSocket.PumpAsync(socket, message =>
        {
            onMessage(message);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
        return (int?)socket.CloseStatus;
    }
}
