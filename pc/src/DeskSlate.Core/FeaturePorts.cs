// Phase 3〜5 の機能が OS を呼ぶ口(仕様書 §9.10 の IAudioSessions の下側と IClipboard)。本物は DeskSlate.Platform、テストと serve は偽を渡す。
// 音量は既定の再生デバイスだけを見る(FR-13)。クリップボードは書くだけで、読まない。
namespace DeskSlate.Core;

/// <summary>音のセッション 1 つ。Id はセッションを見分ける文字(Platform が決める。次の Read まで有効)。音量は 0.0〜1.0。</summary>
/// <param name="Exe">exe 名(小文字)。取れないときは null。</param>
/// <param name="IsSystem">システムの音のセッション(pid 0)。</param>
/// <param name="Active">いま音を出している(セッションの状態が Active)。</param>
/// <param name="ExePath">exe の場所(行の絵を引く時に使う。端末へ送らず、ログにも設定にも書かない)。取れなければ null。</param>
/// <param name="Unit">Windows がこのセッションの音量を覚える単位(IAudioSessionControl2.GetSessionIdentifier。デバイスと、exe の場所かストアのアプリの名前と、アプリが付けたセッションの番号を並べた文字)。閉じて開き直しても同じで、1 つのアプリが 2 つ以上持つ事がある。場所が入るので、端末へ送らず、ログにも設定にもそのままは書かない。システムの音と、取れない時は null。</param>
public sealed record AudioSessionInfo(string Id, string? Exe, bool IsSystem, float Volume, bool Muted, bool Active, string? ExePath = null, string? Unit = null);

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

/// <summary>3 つの役割(コンソール・マルチメディア・通信)の既定の再生デバイスの ID。通信だけ別の人がいる。</summary>
public sealed record AudioRoles(string Console, string Multimedia, string Communications);

/// <summary>音の高さ(音量を掛ける前のピーク、0.0〜1.0)を続けて読む口。既定の再生デバイスと、開いた時にあったセッションを持ち続ける。</summary>
public interface IAudioMeter : IDisposable
{
    /// <summary>セッションの Id → 高さ("" は全体)。読めないセッションは入れない。デバイスごと読めなくなったら null(閉じて開き直す)。</summary>
    IReadOnlyDictionary<string, float>? Read();
}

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

    /// <summary>今の役割ごとの既定(2026-12-22、「元に戻す」で通信の既定も戻すため)。読めなければ null。</summary>
    AudioRoles? Roles() => null;

    /// <summary>役割ごとの既定を戻す。マルチメディアを戻せたら真(ほかの 2 つは戻せる分だけ)。</summary>
    bool SetRoles(AudioRoles roles) => false;

    /// <summary>音の高さを読む口を開く(2026-12-22)。開けなければ null。使い終えたら Dispose。</summary>
    IAudioMeter? OpenMeter() => null;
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

/// <summary>再生中の曲。Art は PC 側で縮めた JPEG(長辺 256 以下・64 KiB 以下。無ければ null)。題と歌手は 200 文字まで。CanSeek は、位置を移すのをアプリが受けるか。</summary>
public sealed record NowPlayingInfo(string Title, string Artist, bool Playing, long? PositionMs = null, long? DurationMs = null, byte[]? Art = null, bool CanSeek = false);

/// <summary>再生の情報の口(Platform は Windows.Media.Control)。Current は再生の情報が無ければ null。呼ぶのは 1 秒ごと(中で覚えてよい)。</summary>
public interface INowPlaying
{
    NowPlayingInfo? Current { get; }

    /// <summary>再生中のアプリへ直に頼む(2026-12-22。キーは送らない)。playPause・next・prev と、seek(positionMs へ移る)。曲が無い・アプリが受けないなら偽。</summary>
    Task<bool> ControlAsync(string command, long positionMs) => Task.FromResult(false);
}

/// <summary>exe のアイコンを PNG(96×96)で返す口(Platform)。取れなければ null。同じ場所は中で覚えてよい。</summary>
public interface IIconSource
{
    byte[]? PngFor(string exePath);
}

/// <summary>アプリの窓の口(Platform)。どちらもキーは送らない。</summary>
public interface IWindowFocus
{
    /// <summary>exe 名(小文字)の窓があって前へ出せたら真。</summary>
    bool Focus(string exe);

    /// <summary>exe 名(小文字)の窓すべてに「閉じる」を頼む(強制終了はしない)。1 つでも頼めたら真、窓が無ければ null、どれも受けなければ偽(管理者で動いているアプリなど)。</summary>
    bool? Close(string exe);
}

/// <summary>
/// DeskHub.Attach で渡す Phase 3〜5 の部品。どれも null 可。Mic はボタンに出す値(mute:mic)だけに使う(PanelRunner.Extras.Mic と同じ物を渡す)。
/// Hold は押している間だけの動作(無ければ ButtonHold は disabled)。Pictures は自分の画像(印 → PNG。PictureStore.Read)。
/// Sounds と Timers(2026-12-24)は PanelRunner.Extras と同じ物を渡す(DeskHub は、止める場面・ボタンに出す値・時間になった知らせに使う)。Obs(2026-12-25)も同じ物(ボタンに出す状態と時間)。
/// </summary>
public sealed record DeskServices(MixerService? Mixer = null, PadTranslator? Pad = null, ScanService? Scan = null, PhotoReceiver? Photo = null, DashboardService? Dashboard = null,
    IMicrophone? Mic = null, HoldKeys? Hold = null,
    INowPlaying? NowPlaying = null, IIconSource? Icons = null, IClipboard? Clipboard = null, Func<IReadOnlyList<string>>? RunningExes = null,
    Func<string, byte[]?>? Pictures = null, SoundBoard? Sounds = null, ButtonTimers? Timers = null, IObsControl? Obs = null);
