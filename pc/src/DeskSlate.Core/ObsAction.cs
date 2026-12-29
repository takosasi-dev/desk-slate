// OBS の操作(2026-12-25、依頼者の判断で INV-8 をこの PC の中の OBS の分だけ緩めた)の型: ボタンの動作・設定・OBS とつなぐ口。
// 状態の機械は ObsClient、本物のソケットとパスワードの守りは Platform の Obs フォルダ。つなぐ先の住所は Platform だけが持つ(ここには番号しか無い)。
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

/// <summary>
/// Command は stream・record・replay・virtualCam(始める・終える)、recordPause(一時停止・再開)、replaySave(リプレイを保存)、scene(場面を切り替える)、mute(音の入力の消音を切り替える)。
/// Name は scene の場面の名前と、mute の入力の名前。ほかの物には無い。
/// </summary>
public sealed record ObsAction : ButtonAction
{
    public const int MaxName = 200;

    public static readonly IReadOnlyList<string> Commands = ["stream", "record", "recordPause", "scene", "mute", "replay", "replaySave", "virtualCam"];

    public string Command { get; init; } = "stream";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>名前の要る動作か。</summary>
    [JsonIgnore]
    public bool Named => Command is "scene" or "mute";

    /// <summary>動いている間、経った時間を出す動作か。</summary>
    [JsonIgnore]
    public bool Timed => Command is "stream" or "record";

    [JsonIgnore]
    public override Operation Op => Operation.ButtonObs;

    public override ButtonAction Normalize() => this with { Command = Command ?? "", Name = string.IsNullOrEmpty(Name) ? null : Name };
}

/// <summary>設定の "obs"。Password は OS の守り(DPAPI、この PC のこの利用者)を通した base64。平文は設定・ログ・画面のどこにも出さない。</summary>
public sealed record ObsSettings
{
    public const int DefaultPort = 4455;

    public bool Enabled { get; init; }
    public int Port { get; init; } = DefaultPort;
    public string Password { get; init; } = "";

    public ObsSettings Normalize() => this with { Port = Port is >= 1024 and <= 65535 ? Port : DefaultPort, Password = Password ?? "" };
}

/// <summary>今の様子。AuthFailed から後ろは、設定が変わるまでつなぎ直さない。</summary>
public enum ObsLink
{
    Off,

    /// <summary>つながっていない(OBS を開いていないか、WebSocket サーバーがオフ)。5 秒おきにつなぎ直している。</summary>
    Waiting,
    Connected,

    /// <summary>パスワードが違うか、要るのに入っていない(4009)。</summary>
    AuthFailed,

    /// <summary>版が合わない(4010)。</summary>
    VersionMismatch,

    /// <summary>OBS の側から切られた(4011)。</summary>
    Kicked,

    /// <summary>入っているパスワードを読めない(別の PC から写した設定など)。入れ直してもらう。</summary>
    PasswordUnreadable,
}

/// <param name="Scenes">場面の名前(つながっていない間は空)。</param>
/// <param name="Inputs">消音のある入力の名前(つながっていない間は空)。</param>
public sealed record ObsStatus(ObsLink Link, IReadOnlyList<string> Scenes, IReadOnlyList<string> Inputs);

/// <summary>残ったリプレイ。保存先のパスは持たない。</summary>
/// <param name="At">最後に残った時刻。</param>
/// <param name="Count">リプレイが始まってから残った数。</param>
public sealed record ObsReplays(DateTimeOffset At, int Count);

/// <summary>ボタンに出す物。</summary>
/// <param name="Lit">点ける。</param>
/// <param name="Text">出す字。無ければ null。</param>
/// <param name="Next">次に Text か Lit が変わるまで。変わらないなら null。</param>
/// <param name="Saved">replaySave だけ: 残ったリプレイ(まだ 1 本も無ければ null)。字にするのは、言葉を知っている LiveValues。</param>
public readonly record struct ObsLook(bool Lit, string? Text = null, TimeSpan? Next = null, ObsReplays? Saved = null)
{
    /// <summary>つながっていない間: 点けず、時間を出す動作だけ「—」。</summary>
    public static ObsLook Offline(ObsAction a) => new(false, a.Timed ? LiveValues.Missing : null);
}

/// <summary>OBS を操作する口(ObsClient)。PanelExtras と DeskServices に同じ物を渡す。</summary>
public interface IObsControl
{
    ObsStatus Status { get; }

    ObsLook Look(ObsAction action);

    /// <summary>1 回だけ頼む。断った理由(Reasons)か、うまくいけば null。つながっていなければすぐ断る(ためない・やり直さない)。</summary>
    Task<string?> PressAsync(ObsAction action);

    /// <summary>つながり・状態・一覧のどれかが変わった(受け取りのスレッドから来る)。</summary>
    event Action? Changed;
}

/// <summary>OBS との線の口(Platform の Obs.ObsSocket)。つなぐ先はこの PC の中だけなので、渡すのはポートの番号だけ。</summary>
public interface IObsSocket
{
    /// <summary>1 回つなぎ、相手が閉じるまで待つ。閉じた番号(4009 など)を返す(分からなければ null)。つながらない・途中で切れたら例外。</summary>
    /// <param name="opened">つながった。渡すのは 1 件送る口(続けて呼んでも順に送る)。</param>
    /// <param name="onMessage">受けた 1 件。同時には呼ばない。</param>
    Task<int?> RunAsync(int port, Action<Func<string, CancellationToken, Task>> opened, Action<string> onMessage, CancellationToken ct);
}
