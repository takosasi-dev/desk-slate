// Phase 3〜5 の機能が OS を呼ぶ口(仕様書 §9.10 の IAudioSessions の下側と IClipboard)。本物は DeskSlate.Platform、テストと serve は偽を渡す。
// 音量は既定の再生デバイスだけを見る(FR-13)。クリップボードは書くだけで、読まない。
namespace DeskSlate.Core;

/// <summary>音のセッション 1 つ。Id はセッションを見分ける文字(Platform が決める。次の Read まで有効)。音量は 0.0〜1.0。</summary>
/// <param name="Exe">exe 名(小文字)。取れないときは null。</param>
/// <param name="IsSystem">システムの音のセッション(pid 0)。</param>
/// <param name="Active">いま音を出している(セッションの状態が Active)。</param>
public sealed record AudioSessionInfo(string Id, string? Exe, bool IsSystem, float Volume, bool Muted, bool Active);

/// <param name="HasDevice">既定の再生デバイスがあるか。偽なら残りは既定値(§10「音のデバイスが 1 つも無い」)。</param>
/// <param name="DeviceId">既定のデバイスの ID(変わったら作り直したと分かる)。</param>
/// <param name="DeviceName">既定のデバイスの名前(2026-12-05。プリセットと端末の表示に使う)。分からなければ ""。</param>
public sealed record AudioSnapshot(bool HasDevice, string DeviceId, float MasterVolume, bool MasterMuted, IReadOnlyList<AudioSessionInfo> Sessions,
    string DeviceName = "")
{
    public static readonly AudioSnapshot None = new(false, "", 0, false, []);
}

/// <summary>使える(刺さっている)再生デバイス 1 つ。</summary>
public sealed record AudioOutput(string Id, string Name);

/// <summary>既定の再生デバイスの音量の口(D-13: NAudio の Core Audio)。呼ぶたびに既定のデバイスを引き直す。</summary>
public interface IAudioDevice
{
    AudioSnapshot Read();

    void SetMaster(float? volume, bool? muted);

    /// <summary>消えたセッションの Id なら何もしない(§10)。</summary>
    void SetSession(string id, float? volume, bool? muted);

    /// <summary>今使える再生デバイスの一覧(2026-12-05、プリセット)。読めなければ空。</summary>
    IReadOnlyList<AudioOutput> Outputs() => [];

    /// <summary>既定の再生デバイスを切り替える(全部の役割)。失敗したら偽。</summary>
    bool SetDefault(string deviceId) => false;
}

/// <summary>クリップボードに書く口(FR-24・FR-25)。失敗したら偽。</summary>
public interface IClipboard
{
    bool SetText(string text);

    /// <summary>JPEG のバイト列を画像として入れる。</summary>
    bool SetImage(byte[] jpeg);

    /// <summary>クリップボードの文(2026-11-29。allowClipboardRead の時だけ DeskHub が呼ぶ)。文が無ければ ""、読めなければ null。</summary>
    string? GetText() => null;
}

/// <summary>再生中の曲。Art は PC 側で縮めた JPEG(長辺 256 以下・64 KiB 以下。無ければ null)。題と歌手は 200 文字まで。</summary>
public sealed record NowPlayingInfo(string Title, string Artist, bool Playing, long? PositionMs = null, long? DurationMs = null, byte[]? Art = null);

/// <summary>再生の情報を読む口(Platform は Windows.Media.Control)。読むだけ。再生の情報が無ければ null。呼ぶのは 1 秒ごと(中で覚えてよい)。</summary>
public interface INowPlaying
{
    NowPlayingInfo? Current { get; }
}

/// <summary>exe のアイコンを PNG(96×96)で返す口(Platform)。取れなければ null。同じ場所は中で覚えてよい。</summary>
public interface IIconSource
{
    byte[]? PngFor(string exePath);
}

/// <summary>窓を前へ出す口(Platform)。exe 名(小文字)の窓があって前へ出せたら真。キーは送らない。</summary>
public interface IWindowFocus
{
    bool Focus(string exe);
}

/// <summary>
/// DeskHub.Attach で渡す Phase 3〜5 の部品。どれも null 可。Mic はボタンに出す値(mute:mic)だけに使う(PanelRunner.Extras.Mic と同じ物を渡す)。
/// Hold は押している間だけ押すキー(無ければ ButtonHold は disabled)。
/// </summary>
public sealed record DeskServices(MixerService? Mixer = null, PadTranslator? Pad = null, ScanService? Scan = null, PhotoReceiver? Photo = null, DashboardService? Dashboard = null,
    IMicrophone? Mic = null, HoldKeys? Hold = null,
    INowPlaying? NowPlaying = null, IIconSource? Icons = null, IClipboard? Clipboard = null, Func<IReadOnlyList<string>>? RunningExes = null);
