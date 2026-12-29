// 端末と PC の間のメッセージの番号・理由の文字・中身の型(仕様書 §9.3 のうち DeskSlate が足す分)。
// 枠は FrameCodec.cs、接続・ペアリングのメッセージ(0x01〜0x40)の中身は LinkMessages.cs。PhotoChunk と PadInput はバイナリなので、ここに型が無い。
// 仮決め: pressId と scanId は数(JSON の number)、detail は文字、at と since は ISO 8601 の文字。仕様書に型の指定が無い。
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace DeskSlate.Core;

public enum MessageType : byte
{
    // 接続・ペアリング(TabSpan の仕様書 §9.3 と同じ番号。中身の型は LinkMessages.cs)
    Hello = 0x01,
    HelloAck = 0x02,
    PairRequest = 0x03,
    PairChallenge = 0x04,
    PairAccept = 0x05,
    PairReject = 0x06,
    Ping = 0x30,
    Pong = 0x31,
    Bye = 0x3F,
    Notice = 0x40,

    // DeskSlate が足す分
    Reject = 0x41,
    Features = 0x50,
    PanelLayout = 0x51,
    ButtonPress = 0x52,
    ButtonResult = 0x53,
    ShowPage = 0x54,
    ButtonLive = 0x55,
    ShowTab = 0x56,
    ButtonHold = 0x57,

    // 目玉の 4 機能(2026-11-29)。古い相手は知らない番号を読み飛ばす
    NowPlaying = 0x58,
    NowPlayingArt = 0x59,
    MediaCommand = 0x5A,
    ButtonArt = 0x5B,

    // タイマーの時間になった(2026-12-24)。PC → 端末
    TimerDone = 0x5C,

    // 音量のつまみを回した(2026-12-24)。端末 → PC。断った時は Reject(forType 0x5D)
    DialSet = 0x5D,

    // キーのつまみを回した(2026-12-25)。端末 → PC。断った時は Reject(forType 0x5E)
    DialTurn = 0x5E,

    // 前面のアプリに合わせて、ダッシュボードへ替わる・元の画面へ戻る(2026-12-25)。PC → 端末。古い端末は読み飛ばす(ShowTab に混ぜると、古い端末は自動がオフでも替わって戻らない)
    AutoScreen = 0x5F,
    MixerState = 0x60,
    MixerSet = 0x61,

    // 音量プリセット(2026-12-05)。端末 → PC。断った時は Reject(forType 0x62)
    MixerPreset = 0x62,

    // 元に戻す・端末から保存(2026-12-07)。端末 → PC。断った時は Reject(forType 0x63・0x64)
    MixerUndo = 0x63,
    MixerPresetSave = 0x64,

    // 音の高さ・出力先(2026-12-22)。MixerLevels は PC → 端末のバイナリ。ほかは端末 → PC(MixerOutput を断った時は Reject(forType 0x66))
    MixerLevels = 0x65,
    MixerOutput = 0x66,
    MixerWatch = 0x67,
    DashLayout = 0x70,
    DashData = 0x71,
    DashAlert = 0x72,
    ScanText = 0x80,
    ScanResult = 0x81,
    PhotoBegin = 0x82,
    PhotoChunk = 0x83,
    PhotoEnd = 0x84,
    PhotoResult = 0x85,
    TextSend = 0x86,
    TextResult = 0x87,
    ClipboardGet = 0x88,
    ClipboardText = 0x89,
    PadInput = 0x90,
    PadResult = 0x91,
}

public static class Reasons
{
    public const string Disabled = "disabled";
    public const string Panic = "panic";
    public const string BlockedApp = "blocked_app";
    public const string UnknownButton = "unknown_button";
    public const string NotFound = "not_found";
    public const string NotApproved = "not_approved";
    public const string Busy = "busy";
    public const string Timeout = "timeout";
    public const string ExitCode = "exit_code";
    public const string LaunchFailed = "launch_failed";
    public const string NotTypable = "not_typable";
    public const string TooLong = "too_long";
    public const string NotJpeg = "not_jpeg";
    public const string TooLarge = "too_large";
    public const string HashMismatch = "hash_mismatch";
    public const string WriteFailed = "write_failed";
    public const string UnknownKey = "unknown_key";
    public const string Full = "full";
    public const string Empty = "empty";

    /// <summary>長く押した時だけ動くボタンを短く押した(何も実行していない)。</summary>
    public const string LongPress = "long_press";

    /// <summary>OBS につながっていない(2026-12-25)。後でつながっても、やり直しはしない。</summary>
    public const string ObsOffline = "obs_offline";
}

public sealed record RejectMsg(int ForType, string Reason);

/// <param name="TypeText">端末で打った文を PC に入れられる(機能「パッド」がオンで、キーの動作を許している)。真の時だけ書く。</param>
/// <param name="TypeEnter">その文に Enter(改行)を付けられる(allowRemoteEnter)。真の時だけ書く。</param>
/// <param name="ClipRead">PC のクリップボードの文を端末で見られる(allowClipboardRead)。真の時だけ書く。</param>
public sealed record FeaturesMsg(bool Panel, bool Mixer, bool Dashboard, bool Scan, bool Pad, bool Panic,
    bool? TypeText = null, bool? TypeEnter = null, bool? ClipRead = null);

// 端末へ送るのは見た目だけ。動作の種類と中身は載せない(D-12・INV-4)
/// <param name="Hold">押している間だけ押すキーのボタン。真の時だけ書く(偽は null。古い端末と同じ形のまま)。</param>
/// <param name="OnLabel">状態(ButtonLive の states)が真の間のラベル。無ければ Label のまま。</param>
/// <param name="OnColor">状態が真の間の色。無ければ Color のまま(端末は枠を点けるだけ)。</param>
/// <param name="OnIcon">状態が真の間の記号。無ければ Icon のまま。</param>
/// <param name="Art">ボタンの絵(ButtonArt で送る PNG)の印。16 桁の 16 進。ある間は記号の代わりに絵を出す。exe の場所と画像のファイル名は載せない。</param>
/// <param name="Long">長く押した時に動く物があるボタン(別の動作か、長く押した時だけ動くボタン)。真の時だけ書く。端末は、このボタンだけ長く押した時に long の付いた ButtonPress を送る。</param>
/// <param name="OnArt">状態が真の間の絵の印。無ければ、OnIcon があればその記号、無ければ Art のまま。</param>
/// <param name="Dial">音量のつまみ(2026-12-24)。上下になぞると DialSet、押すだけなら ButtonPress(消音の切り替え)。今の音量は ButtonLive の levels、消音中は states。真の時だけ書く(古い端末は、押すだけのボタンとして出す)。</param>
/// <param name="Turn">キーのつまみ(2026-12-25)。上下になぞると DialTurn、押すだけなら ButtonPress。真の時だけ書く(古い端末は、押すだけのボタンとして出す)。</param>
/// <param name="Mid">真ん中から上下へ振れるつまみ(2026-12-25。声とゲームの音)。いつも Dial と一緒に付き、levels と DialSet は 0〜100 のまま、50 が真ん中。真の時だけ書く(古い端末は、ふつうのつまみとして出す)。</param>
public sealed record PanelButton(string Id, int Row, int Col, string Label, string Color, string? Icon = null, bool? Hold = null,
    string? OnLabel = null, string? OnColor = null, string? OnIcon = null, string? Art = null, bool? Long = null, string? OnArt = null, bool? Dial = null, bool? Turn = null, bool? Mid = null);

/// <param name="Folder">フォルダのページ(2026-12-24)。端末は普段の並びに出さず、ShowPage(force)で開いた時だけ出す。真の時だけ書く(古い端末は、ほかのページと同じに並べる)。</param>
public sealed record PanelPage(string Id, string Name, int Rows, int Cols, IReadOnlyList<PanelButton> Buttons, bool? Folder = null);

public sealed record PanelLayoutMsg(IReadOnlyList<PanelPage> Pages);

/// <param name="Long">長く押した。真の時だけ書く(古い PC は知らない項目として読み飛ばすが、並びに long が無いので端末は送らない)。</param>
public sealed record ButtonPressMsg(string ButtonId, long PressId, bool? Long = null);

public sealed record ButtonResultMsg(long PressId, bool Ok, string? Reason = null, string? Detail = null);

/// <summary>押している間だけ押すキーのボタン(0x57、端末 → PC)。押している間は同じ pressId の down=true を 400 ms ごとに送り直し、離したら down=false を 1 回。</summary>
public sealed record ButtonHoldMsg(string ButtonId, long PressId, bool Down);

/// <param name="Force">真ならボタン(ページへ移る)からの物で、端末の「自動で切り替える」がオフでも移る。</param>
/// <param name="Back">真なら、離れた時に戻すページ(2026-12-25)。端末は替わる前のページを覚え、AutoScreen(Restore)で戻す。真の時だけ書く(古い端末は、今までどおり替わったまま)。</param>
public sealed record ShowPageMsg(string PageId, bool? Force = null, bool? Back = null);

/// <summary>ボタンの上に出す値(0x55。ボタンの ID → 短い文字)。値のあるボタンだけ載せる。</summary>
/// <param name="States">ボタンの ID → 状態(真 = 点いている: ミュート中・監視が異常・アプリが動いている・再生中)。変わったボタンだけ。状態を出すのをやめたボタンには偽。無ければ書かない。</param>
/// <param name="Levels">つまみのボタンの ID → 今の音量 0〜100(2026-12-24)。今は動かせない(アプリが鳴っていない・再生デバイスが無い)なら -1。減っていくタイマーのボタンは残りの割合 1〜100 で、戻した・時間になったら -1。変わったボタンだけ。無ければ書かない。</param>
public sealed record ButtonLiveMsg(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, bool>? States = null, IReadOnlyDictionary<string, int>? Levels = null);

/// <summary>音量のつまみを回した(0x5D、端末 → PC、2026-12-24)。どの音量かは PC の設定から引く(D-12)。結果のメッセージは無く、断った・動かせなかった時だけ Reject。</summary>
/// <param name="Volume">入れる音量 0〜100(範囲の外は端まで)。</param>
public sealed record DialSetMsg(string ButtonId, int Volume);

/// <summary>キーのつまみを回した(0x5E、端末 → PC、2026-12-25)。どのキーかは PC の設定から引く(D-12)。結果のメッセージは無く、断った時だけ Reject。</summary>
/// <param name="Steps">前に送ってから回した段の数。上が正。</param>
public sealed record DialTurnMsg(string ButtonId, int Steps);

/// <summary>タイマーの時間になった(0x5C、PC → 端末、2026-12-24)。端末は、そのボタンのラベルを出して震える。知らないボタンなら何もしない。</summary>
public sealed record TimerDoneMsg(string ButtonId);

/// <summary>再生中の曲(0x58、PC → 端末)。変わった時だけ送る。何も再生の情報が無い時は title が空の文字。</summary>
/// <param name="PositionMs">送った時点の位置。端末は playing の間、自分の時計で進める。</param>
/// <param name="ArtId">ジャケットの絵(NowPlayingArt で先に送った物)の番号。絵が無ければ書かない。</param>
/// <param name="CanSeek">位置を移せる(MediaCommand の seek をアプリが受ける)。真の時だけ書く。</param>
public sealed record NowPlayingMsg(string Title, string Artist, bool Playing, long? PositionMs = null, long? DurationMs = null, uint? ArtId = null, bool? CanSeek = null);

/// <summary>再生の操作(0x5A、端末 → PC)。Command は playPause・next・prev・seek(PositionMs へ移る)。結果は返さない(NowPlaying が変わる)。断った時は Reject。</summary>
public sealed record MediaCommandMsg(string Command, long? PositionMs = null);

/// <summary>端末で打った文(0x86、端末 → PC)。Mode は type(前面の入力欄に打つ)か clipboard(PC のクリップボードに入れる)。Enter は type の時だけ見る。</summary>
public sealed record TextSendMsg(long SendId, string Text, string Mode, bool Enter = false);

public sealed record TextResultMsg(long SendId, bool Ok, string? Reason = null);

/// <summary>PC のクリップボードの文を求める(0x88、端末 → PC)。端末のボタンを押した時だけ送る。</summary>
public sealed record ClipboardGetMsg(long RequestId);

/// <summary>0x89、PC → 端末。文が無い(絵など)時は ok = 真で text = ""。</summary>
public sealed record ClipboardTextMsg(long RequestId, bool Ok, string? Text = null, string? Reason = null);

/// <summary>端末にタブを開かせる(0x56。Tab は panel・mixer・dashboard・scan・pad)。</summary>
public sealed record ShowTabMsg(string Tab);

/// <summary>
/// 前面のアプリに合わせた画面の切り替え(0x5F、PC → 端末、2026-12-25)。端末の「自動」がオフなら何も起きない。
/// DashPageId があれば、ダッシュボードのそのページへ替わる。Restore が真なら、Back の付いた切り替え(これと ShowPage)で替わった画面を、まだその画面のままの時だけ、替わる前へ戻す。
/// </summary>
/// <param name="Back">真なら、替わる前の画面を覚える(離れた時に Restore を送る)。真の時だけ書く。</param>
public sealed record AutoScreenMsg(string? DashPageId = null, bool? Back = null, bool? Restore = null);

public sealed record MixerMaster(int Volume, bool Muted);

/// <param name="Art">アプリの絵の印(2026-12-22。先に ButtonArt で送った物の先頭 8 バイトの 16 進)。取れなければ書かない。</param>
public sealed record MixerRow(string Key, string Name, int Volume, bool Muted, bool Active, string? Art = null);

/// <summary>選べる再生デバイス(2026-12-22)。Id は本当の ID のハッシュ(端末から来た文字を、そのまま OS へ渡さないため)。</summary>
public sealed record MixerOutputInfo(string Id, string Name);

/// <summary>既定の録音デバイスの消音(2026-12-22)。切り替えは MixerSet の key "mic"。</summary>
public sealed record MixerMic(bool Muted);

/// <summary>端末に見せるプリセット(名前と、当てた時に切り替える再生デバイスの名前だけ。音量の中身は載せない)。</summary>
public sealed record MixerPresetInfo(string Id, string Name, string Device);

/// <param name="NoDevice">既定の再生デバイスが無い(rows は空。端末は「再生デバイスがありません」。契約で足した)。</param>
/// <param name="Device">今の既定の再生デバイスの名前(2026-12-05)。分からなければ書かない。</param>
/// <param name="Presets">音量プリセット(2026-12-05)。1 つも無ければ書かない。</param>
/// <param name="CurrentPreset">今のプリセットの ID(2026-12-05)。最後に当てた・保存した物で、今の既定の再生デバイスがそのプリセットの物の時だけ書く。</param>
/// <param name="CanUndo">直前に当てたプリセットの前へ MixerUndo で戻せる(2026-12-07。当ててから 60 秒の間)。真の時だけ書く。</param>
/// <param name="CanSave">MixerPresetSave で今の音量を保存できる(2026-12-07。保存の口があって、既定の再生デバイスがある)。真の時だけ書く。</param>
/// <param name="Outputs">使える再生デバイス(2026-12-22)。分からなければ書かない。</param>
/// <param name="Output">今の既定の再生デバイスの Id(Outputs の中の物)。</param>
/// <param name="Mic">マイクの消音(2026-12-22)。録音デバイスが無ければ書かない。</param>
public sealed record MixerStateMsg(MixerMaster Master, IReadOnlyList<MixerRow> Rows, bool NoDevice = false,
    string? Device = null, IReadOnlyList<MixerPresetInfo>? Presets = null, string? CurrentPreset = null,
    bool? CanUndo = null, bool? CanSave = null,
    IReadOnlyList<MixerOutputInfo>? Outputs = null, string? Output = null, MixerMic? Mic = null);

public sealed record MixerSetMsg(string Key, int? Volume = null, bool? Muted = null);

/// <summary>プリセットを当てる(0x62、端末 → PC)。門番は MixerSet と同じ。うまくいけば MixerState が変わるだけで、結果のメッセージは無い。
/// 知らない ID・デバイスが見つからない時は not_found、切り替えに失敗した時は write_failed を Reject で返す。</summary>
public sealed record MixerPresetMsg(string Id);

/// <summary>直前に当てたプリセットの前へ戻す(0x63、端末 → PC。中身は {})。門番は MixerSet と同じ。うまくいけば MixerState が変わるだけ。戻せる物が無ければ not_found。</summary>
public sealed record MixerUndoMsg;

/// <summary>今の音量を新しいプリセットにして今のプリセットにする(0x64、端末 → PC)。門番は MixerSet と同じ。名前は 20 文字まで。
/// 名前が空は empty、8 個ある時は full、デバイスが無い時は not_found を Reject で返す。</summary>
public sealed record MixerPresetSaveMsg(string Name);

/// <summary>既定の再生デバイスを選ぶ(0x66、端末 → PC、2026-12-22)。門番は MixerSet と同じ。Id は MixerState の outputs の物。無ければ not_found、切り替えられなければ write_failed を Reject で返す。</summary>
public sealed record MixerOutputMsg(string Id);

/// <summary>端末がミキサーを出している(0x67、端末 → PC、2026-12-22)。真の間だけ MixerLevels を送る。接続のたびに偽から始める。</summary>
public sealed record MixerWatchMsg(bool On);

/// <param name="Size">升目の大きさ(2026-12-22): small・wide・large(DashPacking)。種類に任せる時は書かない。</param>
public sealed record DashTile(string Id, string Kind, string Title, string? Unit = null, string? Size = null);

public sealed record DashPage(string Id, string Name, IReadOnlyList<DashTile> Tiles);

public sealed record DashLayoutMsg(IReadOnlyList<DashPage> Pages);

/// <param name="Weather">天気のタイル(kind = weather)の中身(2026-12-25)。ほかのタイルと、まだ取れていない間は書かない。</param>
public sealed record DashTileData(string State, double? Value = null, string? Text = null, string? Since = null, DashWeather? Weather = null);

/// <summary>天気。今の気温は DashTileData.Value(摂氏)、空の名前の文は Text。空の名前は WeatherSky.Names のどれか(端末は名前で絵を選ぶ。知らない名前は絵なし)。</summary>
/// <param name="Day">今が日の出から日の入りの間か(晴れの絵を太陽と月で分ける)。</param>
/// <param name="Hi">今日の最高気温。</param>
/// <param name="Pop">今日の降水確率(0〜100)。</param>
/// <param name="Place">利用者が付けた場所の名前(空なら書かない)。</param>
public sealed record DashWeather(string Now, bool Day, int? Hi = null, int? Lo = null, int? Pop = null, string? Place = null,
    IReadOnlyList<DashWeatherHour>? Hours = null, IReadOnlyList<DashWeatherDay>? Days = null);

/// <param name="At">その場所の時刻「HH:mm」。</param>
public sealed record DashWeatherHour(string At, string Sky, int Temp, int? Pop = null);

/// <param name="Date">その場所の日付「yyyy-MM-dd」(曜日の文字は端末が自分の言語で付ける)。</param>
public sealed record DashWeatherDay(string Date, string Sky, int Hi, int Lo, int? Pop = null);

public sealed record DashDataMsg(string At, IReadOnlyDictionary<string, DashTileData> Tiles);

public sealed record DashAlertMsg(string TileId, string Kind, string Text);

public sealed record ScanTextMsg(long ScanId, string Format, string Text);

public sealed record ScanResultMsg(long ScanId, bool Ok, string? Reason = null);

public sealed record PhotoBeginMsg(uint PhotoId, long Bytes, string Sha256);

public sealed record PhotoEndMsg(uint PhotoId);

public sealed record PhotoResultMsg(uint PhotoId, bool Ok, string? Reason = null, string? FileName = null);

public sealed record PadResultMsg(bool Ok, string Reason);

public static class MessageJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 端末からの入口なので、必須の項目が無い JSON と、null を入れてきた JSON を読まずに断る
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), // ラベルとページの名前の日本語を \u にしない(PanelLayout)
    };

    public static byte[] Serialize<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message, Options);

    /// <summary>読めない payload は JsonException を投げる。呼ぶ側が捨ててログに残す。</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> payload) =>
        JsonSerializer.Deserialize<T>(payload, Options) ?? throw new JsonException("payload が null です");
}
