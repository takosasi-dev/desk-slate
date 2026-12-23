// P2P地震情報の WebSocket と履歴の取得(仕様書 §8.5・§9.7・INV-8・INV-9)。1 回の RunAsync で 1 接続だけ。つなぎ直しと間隔は Core が決める。
// つなぐ先は QuakeEndpoints の本番とサンドボックスだけ(それ以外の Uri は例外)。1 件は 1 MiB まで、バイトでためてから UTF-8 に直す。
// RunAsync は相手が閉じたら普通に戻り、接続・受信の失敗は例外のまま投げる(Core が数えてつなぎ直す)。
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class P2PQuakeSocket : IQuakeSocket
{
    internal const int MaxMessageBytes = 1024 * 1024;

    // リダイレクトを追わない(決めたホストの外へ出ない。INV-8)
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };

    public async Task RunAsync(Uri ws, Action opened, Func<string, Task> onMessage, CancellationToken ct)
    {
        Ensure(ws == QuakeEndpoints.LiveWs || ws == QuakeEndpoints.SandboxWs, ws);
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(ws, ct).ConfigureAwait(false);
        opened();
        await PumpAsync(socket, onMessage, ct).ConfigureAwait(false);
    }

    public async Task<string> HistoryAsync(Uri rest, int limit, CancellationToken ct)
    {
        Ensure(rest == QuakeEndpoints.LiveRest || rest == QuakeEndpoints.SandboxRest, rest);
        return await Http.GetStringAsync(HistoryUri(rest, limit), ct).ConfigureAwait(false);
    }

    /// <summary>{rest}history?codes=551&amp;codes=556&amp;limit=n(limit は 1〜100 に丸める。§8.5)。</summary>
    internal static Uri HistoryUri(Uri rest, int limit) => new(rest, $"history?codes=551&codes=556&limit={Math.Clamp(limit, 1, 100)}");

    /// <summary>閉じるまで 1 件ずつ渡す。分かれて届いた 1 件は最後のかけらまでためてから文字にする。</summary>
    internal static async Task PumpAsync(WebSocket socket, Func<string, Task> onMessage, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var got = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (got.MessageType == WebSocketMessageType.Close)
            {
                if (socket.State == WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct).ConfigureAwait(false);
                }

                return;
            }

            if (message.Length + got.Count > MaxMessageBytes)
            {
                throw new InvalidDataException("1 件が 1 MiB を超えました");
            }

            message.Write(buffer, 0, got.Count);
            if (!got.EndOfMessage)
            {
                continue;
            }

            if (got.MessageType == WebSocketMessageType.Text)
            {
                await onMessage(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    // 外への通信は決めたホストだけ(INV-8)。テストで誤って外へ出ない歯止めも兼ねる
    private static void Ensure(bool allowed, Uri uri)
    {
        if (!allowed)
        {
            throw new ArgumentException("P2P地震情報の決めたアドレスではありません", nameof(uri));
        }
    }
}
