// 端末からの操作を通すか断るかを決める門番(仕様書 FR-2・FR-3・FR-4、INV-5・INV-10)。
// OS は呼ばず、渡された状態だけで決める。判定の表は docs/test-vectors/gate.json。
namespace DeskSlate.Core;

public enum Operation
{
    ButtonOpen,
    ButtonKeys,
    ButtonMedia,
    ButtonScript,
    MixerSet,
    ScanType,
    ScanClipboard,
    Photo,
    Pad,

    // 動作の種類の追加(2026-11-26、依頼者の「Stream Deck みたいに」)。判定は Core 担当が足す
    ButtonText,
    ButtonToggle,
    ButtonMulti,
    ButtonPage,
    ButtonAudio,
    ButtonApp,
    ButtonPower,

    // 端末で打った文(2026-11-29)。どれも機能「パッド」。打つは allowKeyActions と入力を送らないアプリ、読むは allowClipboardRead
    RemoteType,
    RemoteClipboardSet,
    RemoteClipboardGet,

    // 音を鳴らす・タイマーとカウンター(2026-12-24)。どちらも入力の注入ではない(ゲームが前面でも使える)
    ButtonSound,
    ButtonTimer,

    // 動いているアプリを閉じる(2026-12-24)。窓に頼むだけで、入力の注入ではない
    ButtonClose,

    // この PC の中の OBS(2026-12-25)。入力の注入ではない
    ButtonObs,
}

public enum GateVerdict
{
    Allow,

    /// <summary>認証の前。何も実行せず、接続を閉じる(INV-5)。</summary>
    Unauthenticated,
    Disabled,
    Panic,
    BlockedApp,
}

/// <param name="ForegroundExe">前面のアプリの exe 名。取れないときは null。</param>
public sealed record GateState(bool Authenticated, Settings Settings, string? ForegroundExe);

public static class InputGate
{
    public static GateVerdict Decide(Operation op, GateState state)
    {
        var s = state.Settings;
        if (!state.Authenticated)
        {
            return GateVerdict.Unauthenticated;
        }

        // 仮決め: 理由が重なったときの順は仕様書に無い。機能オフ → 非常停止 → 動作の種類オフ → 入力を送らないアプリ、の順にした
        if (!FeatureOn(op, s.Features))
        {
            return GateVerdict.Disabled;
        }

        // DeskSlate 自身の動作は非常停止の間も通す(panic のボタンは止める側。openTab は PanelRunner が panic で断る)
        if (s.Panic && op != Operation.ButtonApp)
        {
            return GateVerdict.Panic;
        }

        // 文字を打つはキーと同じ扱い。トグルとマルチは中の動作を PanelRunner がその種類で見直す
        // 端末で打った文もキーと同じ扱い。クリップボードを読むのは allowClipboardRead、入れるのは読み取りの clipboard と同じく設定なし
        if ((op is Operation.ButtonKeys or Operation.ButtonText or Operation.RemoteType && !s.AllowKeyActions) || (op == Operation.ButtonScript && !s.AllowScriptActions)
            || (op == Operation.ButtonPower && !s.AllowPowerActions) || (op == Operation.RemoteClipboardGet && !s.AllowClipboardRead))
        {
            return GateVerdict.Disabled;
        }

        return InjectsInput(op) && IsBlocked(state.ForegroundExe, s.BlockedApps) ? GateVerdict.BlockedApp : GateVerdict.Allow;
    }

    /// <summary>端末に返す理由の文字(仕様書 §9.3)。Allow と Unauthenticated には理由が無い。</summary>
    public static string? ToReason(GateVerdict verdict) => verdict switch
    {
        GateVerdict.Disabled => Reasons.Disabled,
        GateVerdict.Panic => Reasons.Panic,
        GateVerdict.BlockedApp => Reasons.BlockedApp,
        _ => null,
    };

    private static bool FeatureOn(Operation op, Features f) => op switch
    {
        Operation.ButtonOpen or Operation.ButtonKeys or Operation.ButtonMedia or Operation.ButtonScript or Operation.ButtonText or Operation.ButtonToggle
            or Operation.ButtonMulti or Operation.ButtonPage or Operation.ButtonAudio or Operation.ButtonApp or Operation.ButtonPower
            or Operation.ButtonSound or Operation.ButtonTimer or Operation.ButtonClose or Operation.ButtonObs => f.Panel,
        Operation.MixerSet => f.Mixer,
        Operation.ScanType or Operation.ScanClipboard or Operation.Photo => f.Scan,
        Operation.Pad or Operation.RemoteType or Operation.RemoteClipboardSet or Operation.RemoteClipboardGet => f.Pad,
        _ => false,
    };

    // キー・文字・マウスを注入する操作だけが、入力を送らないアプリの対象(FR-3)。音量とマイク・電源・クリップボード・音・タイマー・アプリを閉じる・OBS は注入ではない
    private static bool InjectsInput(Operation op) =>
        op is Operation.ButtonKeys or Operation.ButtonMedia or Operation.ButtonText or Operation.ScanType or Operation.Pad or Operation.RemoteType;

    // 前面の exe 名が取れないときは、登録が空でも止める側に倒す(D-17)
    private static bool IsBlocked(string? foregroundExe, IReadOnlyList<string> blockedApps) =>
        foregroundExe is null || blockedApps.Contains(foregroundExe, StringComparer.OrdinalIgnoreCase);
}
