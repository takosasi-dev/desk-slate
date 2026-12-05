// パネルの動作の種類の追加(2026-11-26、依頼者の「Stream Deck みたいに」): 文字を打つ・トグル・マルチアクション・ページへ移る・音量とマイク・
// DeskSlate 自身の操作・電源。と、ボタンの上に値を出す口。判定と実行は PanelRules・PanelRunner(Core 担当)、OS は IPowerControl・IMicrophone(Platform)。
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

/// <summary>登録した文字を前面のアプリに打つ(Unicode。改行は Enter)。キーの動作と同じく allowKeyActions と入力を送らないアプリが効く。</summary>
public sealed record TextAction : ButtonAction
{
    public const int MaxLength = 1000;

    /// <summary>改行(Enter)とタブ(Tab)は合わせてこの数まで(1 回の押下で Enter を何百回も押さない。INV-17、依頼者の判断 2026-11-26)。</summary>
    public const int MaxKeys = 20;

    public string Text { get; init; } = "";

    [JsonIgnore]
    public override Operation Op => Operation.ButtonText;

    public override ButtonAction Normalize() => this with { Text = Text ?? "" };
}

/// <summary>押すたびに A と B を交互に実行する。On の間はボタンの見た目を B の物にする(PanelLayout で送る)。A・B にトグルとマルチを入れない。</summary>
public sealed record ToggleAction : ButtonAction
{
    public ButtonAction A { get; init; } = new MediaAction();
    public ButtonAction B { get; init; } = new MediaAction();

    /// <summary>B の側の見た目(null なら A と同じ)。</summary>
    public string? LabelB { get; init; }
    public string? ColorB { get; init; }
    public string? IconB { get; init; }

    /// <summary>今の側(真 = 次に押すと B を実行した後の状態 = B の見た目)。設定に保存して、起動し直しても続く。</summary>
    public bool On { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonToggle;

    public override ButtonAction Normalize() => this with { A = (A ?? new MediaAction()).Normalize(), B = (B ?? new MediaAction()).Normalize() };
}

/// <summary>1 つの動作と、その後の待ち(0〜5000 ms)。</summary>
public sealed record MultiStep
{
    public ButtonAction Action { get; init; } = new MediaAction();
    public int DelayMs { get; init; }
}

/// <summary>登録した動作を順に 1 回ずつ実行する(最大 8 つ。入れ子とくり返しなし。INV-17 をこの形の分だけ緩めた)。各ステップの前に門番を見直す。</summary>
public sealed record MultiAction : ButtonAction
{
    public const int MaxSteps = 8;
    public const int MaxDelayMs = 5000;

    public IReadOnlyList<MultiStep> Steps { get; init; } = [];

    [JsonIgnore]
    public override Operation Op => Operation.ButtonMulti;

    public override ButtonAction Normalize() => this with
    {
        Steps = (Steps ?? []).Where(s => s is not null).Select(s => s with { Action = (s.Action ?? new MediaAction()).Normalize() }).ToList(),
    };
}

/// <summary>端末のパネルの別のページへ移る(PC では何も実行しない。ShowPage を force で送る)。</summary>
public sealed record PageAction : ButtonAction
{
    public string PageId { get; init; } = "";

    [JsonIgnore]
    public override Operation Op => Operation.ButtonPage;

    public override ButtonAction Normalize() => this with { PageId = PageId ?? "" };
}

/// <summary>
/// 音量とマイク。Target は master・mic・exe 名(小文字)。Command は toggleMute・up・down(mic は toggleMute だけ)。Step は 1〜25。
/// Command が preset(2026-12-05)なら、Preset の ID の音量プリセットを当てる(Target と Step は見ない)。
/// </summary>
public sealed record AudioAction : ButtonAction
{
    public string Target { get; init; } = "master";
    public string Command { get; init; } = "toggleMute";
    public int Step { get; init; } = 5;

    /// <summary>当てる音量プリセットの ID(Command が preset の時だけ書く)。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Preset { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonAudio;

    public override ButtonAction Normalize() => this with { Target = (Target ?? "").ToLowerInvariant(), Command = Command ?? "" };
}

/// <summary>DeskSlate 自身: Command は openTab(Tab に panel・mixer・dashboard・scan・pad)か panic(非常停止を入れる。解くのは PC だけ。D-11)。</summary>
public sealed record AppAction : ButtonAction
{
    public string Command { get; init; } = "openTab";
    public string? Tab { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonApp;

    public override ButtonAction Normalize() => this with { Command = Command ?? "" };
}

/// <summary>電源: lock(画面のロック)と sleep(スリープ)だけ。allowPowerActions(既定 偽)の間だけ実行する。</summary>
public sealed record PowerAction : ButtonAction
{
    public string Command { get; init; } = "lock";

    [JsonIgnore]
    public override Operation Op => Operation.ButtonPower;

    public override ButtonAction Normalize() => this with { Command = Command ?? "" };
}

public static class LiveSources
{
    /// <summary>決まった名前。ほかに monitor:&lt;監視の ID&gt;・mute:&lt;master|mic|exe 名&gt;・running:&lt;exe 名&gt;。</summary>
    public static readonly IReadOnlyList<string> Fixed = ["clock", "cpu", "memory", "media"];

    /// <summary>状態(点く・消える)も持つ元: mute:*(ミュート中)・monitor:*(異常)・running:&lt;exe 名&gt;(動いている)・media(再生中)。</summary>
    public static bool HasState(string? live) =>
        live is "media" || (live is not null && (live.StartsWith("mute:", StringComparison.Ordinal) || live.StartsWith("monitor:", StringComparison.Ordinal) || live.StartsWith("running:", StringComparison.Ordinal)));
}

/// <summary>電源の口(Platform)。失敗したら偽。</summary>
public interface IPowerControl
{
    bool Lock();

    bool Sleep();
}

/// <summary>既定の録音デバイスのミュート(Platform)。デバイスが無ければ Muted は null・SetMuted は偽。</summary>
public interface IMicrophone
{
    bool? Muted { get; }

    bool SetMuted(bool muted);
}

/// <summary>PanelRunner が作った後に足す口(作る順の都合。AppHost と serve が入れる)。null の口の動作は launch_failed。</summary>
/// <param name="Focus">開く・app の FocusIfRunning で窓を前へ出す口。無ければいつも起動する。</param>
/// <param name="LiveState">ボタンの Live の今の状態(DeskHub.LiveStateOf を渡す)。状態を持つ Live の付いたトグルの次の側を決める。無ければ On で決める。</param>
public sealed record PanelExtras(
    IPowerControl? Power = null,
    IMicrophone? Mic = null,
    MixerService? Mixer = null,
    Func<string, Task>? ShowPage = null,
    Func<string, Task>? ShowTab = null,
    Func<Task>? Panic = null,
    IWindowFocus? Focus = null,
    Func<string, bool?>? LiveState = null);
