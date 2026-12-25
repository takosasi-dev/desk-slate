// Phase 6〜7 のダッシュボードが OS とネットを呼ぶ口(仕様書 §9.10 の IMetricsSource・IProbeNet・ISensorClient・IQuakeSocket)と、天気の口。本物は DeskSlate.Platform。
// HTTP と WebSocket のクライアントを使ってよいのは Platform の Monitors と Quake と Weather のフォルダだけ(INV-8・AC-38)。
namespace DeskSlate.Core;

/// <summary>1 回分の基本の値(D-4・§8.1)。取れない値は null(タイルは「—」)。</summary>
public sealed record MetricsSample(
    double? CpuPercent, double? MemUsedGb, double? MemTotalGb, double? GpuPercent,
    double? NetSendBytesPerSec, double? NetRecvBytesPerSec, double? BatteryPercent, bool? BatteryCharging);

/// <param name="Drive">"C:" の形。</param>
public sealed record DiskSample(string Drive, double? FreeGb, double? TotalGb);

public interface IMetricsSource
{
    MetricsSample Read();

    DiskSample ReadDisk(string drive);
}

/// <param name="Reason">失敗の理由: timeout・refused・dns・"status 503"・missing・stale ほか(§9.6)。成功なら null。</param>
public sealed record ProbeResult(bool Ok, string? Reason = null);

/// <summary>監視の 1 回分(§9.6・INV-15)。種類は MonitorDef.Type。</summary>
public interface IProbeNet
{
    Task<ProbeResult> CheckAsync(MonitorDef target, CancellationToken ct);
}

/// <summary>SensorHost のパイプの 1 行(§9.9)。Driver は ok・missing・unknown。</summary>
public sealed record SensorLine(DateTimeOffset At, string Driver, IReadOnlyDictionary<string, double> Values);

/// <summary>SensorHost のパイプを読む口(書かない。INV-2)。1 行読めたら Line を出す。つながらない・切れたら Line は来ない。</summary>
public interface ISensorClient
{
    event Action<SensorLine>? Line;

    /// <summary>sensorHostEnabled の間だけ回す。5 秒来なければ呼ぶ側が「起動していない」とみなす(§9.9)。</summary>
    Task RunAsync(CancellationToken ct);
}

/// <summary>SensorHost のタスクの登録と削除(D-6)。昇格の動詞で SensorHost.exe --install-task / --remove-task を起動する。UAC で断られたら偽。</summary>
public interface ISensorTask
{
    bool IsInstalled();

    Task<bool> InstallAsync();

    Task<bool> RemoveAsync();
}

/// <summary>P2P地震情報の口(§8.5・§9.7・INV-9)。WebSocket を 1 本と、接続のたびに 1 回の履歴。</summary>
public interface IQuakeSocket
{
    /// <summary>つなぎ、つながったら opened を 1 回呼び、閉じるまで 1 件ずつ JSON の文字を渡す。閉じたら戻る(例外も戻る)。</summary>
    Task RunAsync(Uri ws, Action opened, Func<string, Task> onMessage, CancellationToken ct);

    /// <summary>GET {rest}/history?codes=551&amp;codes=556&amp;limit=n の JSON の配列の文字。</summary>
    Task<string> HistoryAsync(Uri rest, int limit, CancellationToken ct);
}

/// <summary>天気サービスの返事: 本文(JSON の文字)か、失敗の理由の符号(timeout・dns・refused・tls・too_large・"status 400"・error)のどちらか。</summary>
public sealed record WeatherReply(string? Body, string? Reason = null);

/// <summary>天気サービスの口(2026-12-25)。頼まれた時に 1 回だけ取りに行く。いつ行くか・行ってよいかは WeatherFeed が決める。</summary>
public interface IWeatherSource
{
    /// <summary>この場所の予報。</summary>
    Task<WeatherReply> ForecastAsync(double lat, double lon, CancellationToken ct);

    /// <summary>地名から場所を探す。language は ja か en。</summary>
    Task<WeatherReply> SearchAsync(string name, string language, CancellationToken ct);
}

public static class QuakeEndpoints
{
    public static readonly Uri LiveWs = new("wss://api.p2pquake.net/v2/ws");
    public static readonly Uri LiveRest = new("https://api.p2pquake.net/v2/");
    public static readonly Uri SandboxWs = new("wss://api-realtime-sandbox.p2pquake.net/v2/ws");
    public static readonly Uri SandboxRest = new("https://api-v2-sandbox.p2pquake.net/v2/");

    /// <summary>開発とテストはサンドボックスだけ(INV-9)。環境変数 DESKSLATE_QUAKE_SANDBOX=1 で切り替える。serve はいつもサンドボックス。</summary>
    public static (Uri Ws, Uri Api) Pick(bool sandbox) => sandbox ? (SandboxWs, SandboxRest) : (LiveWs, LiveRest);
}
