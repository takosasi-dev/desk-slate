// PC 側の設定(仕様書 §9.2)。既定値と、範囲の外の値を既定に直す決まりを持つ。
// panel は PanelModel.cs、dashboard と monitors は DashboardModel.cs の型。
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

public sealed record Features
{
    public bool Panel { get; init; } = true;
    public bool Mixer { get; init; } = true;
    public bool Dashboard { get; init; } = true;
    public bool Scan { get; init; } = true;
    public bool Pad { get; init; } = true;

    /// <summary>外部タイル(追補1 FR-1)。PC の中だけの機能なので、端末へは知らせない(DeskHub.FeaturesOf に無い)。</summary>
    public bool Ext { get; init; } = true;
}

/// <summary>天気の設定。場所は約 1 km の粗さ(小数 2 桁)でだけ持つ(家の場所を細かく外へ出さない)。Name は表示だけに使い、外へ送らない。</summary>
public sealed record WeatherSettings
{
    public const int MaxName = 100;

    public bool Enabled { get; init; }
    public string Name { get; init; } = "";
    public double? Lat { get; init; }
    public double? Lon { get; init; }

    /// <summary>範囲の外・片方だけの場所は、両方を無しにする。</summary>
    public WeatherSettings Normalize()
    {
        var name = (Name ?? "").Trim();
        var placed = Lat is >= -90 and <= 90 && Lon is >= -180 and <= 180;
        return this with
        {
            Name = name.Length > MaxName ? name[..MaxName] : name,
            Lat = placed ? Round(Lat!.Value) : null,
            Lon = placed ? Round(Lon!.Value) : null,
        };
    }

    /// <summary>小数 2 桁。足す 0 は「-0」を 0 にそろえるため。</summary>
    public static double Round(double degrees) => Math.Round(degrees, 2, MidpointRounding.AwayFromZero) + 0.0;
}

public sealed record Settings
{

    public int SchemaVersion { get; init; } = 1;
    public int Port { get; init; } = 47816;
    public bool UsbEnabled { get; init; } = true;
    public bool LanEnabled { get; init; }
    public bool AutoLaunchAndroidApp { get; init; } = true;
    public string AdbPath { get; init; } = "";
    public Features Features { get; init; } = new();
    public bool AllowKeyActions { get; init; }
    public bool AllowScriptActions { get; init; }

    /// <summary>電源の動作(ロック・スリープ)を使うか(2026-11-26 に足した。既定 偽)。</summary>
    public bool AllowPowerActions { get; init; }

    /// <summary>端末で打った文に Enter(改行)を付けて打てるか(2026-11-29。既定 偽。allowKeyActions も要る)。</summary>
    public bool AllowRemoteEnter { get; init; }

    /// <summary>PC のクリップボードの文を、端末が求めた時に送るか(2026-11-29。既定 偽)。</summary>
    public bool AllowClipboardRead { get; init; }

    /// <summary>再生中の曲(題・歌手・ジャケットの絵)を端末へ送るか(2026-11-29。既定 真。ミキサーのアプリ名と同じ扱い)。</summary>
    public bool NowPlayingEnabled { get; init; } = true;
    public bool Panic { get; init; }
    public string PanicHotkey { get; init; } = "Ctrl+Alt+P";
    public IReadOnlyList<string> BlockedApps { get; init; } = [];
    public Panel Panel { get; init; } = new();

    /// <summary>カウンターのボタンの今の数(ボタンの ID → 数。2026-12-24)。起動し直しても続く。ボタンが無くなったら消す。</summary>
    public IReadOnlyDictionary<string, int> Counters { get; init; } = new Dictionary<string, int>();
    public int ScriptTimeoutSec { get; init; } = 60;
    public int MixerPollMs { get; init; } = 500;
    public IReadOnlyList<string> MixerPinned { get; init; } = [];
    public IReadOnlyList<string> MixerHidden { get; init; } = [];

    /// <summary>音量プリセット(2026-12-05。MixerPresets.cs)。</summary>
    public IReadOnlyList<MixerPreset> MixerPresets { get; init; } = [];

    /// <summary>今のプリセットの ID(最後に当てた・保存した物。無ければ "")。音量を変えるとこのプリセットに自動で保存する(MixerService)。</summary>
    public string MixerCurrentPreset { get; init; } = "";

    /// <summary>既定の再生デバイスが替わったら、そのデバイスのプリセットを自動で当てる(2026-12-07、依頼者の判断。既定 偽)。MixerService。</summary>
    public bool MixerAutoPreset { get; init; }

    /// <summary>声とゲームの音のつまみで下げて、まだ返していない音量(2026-12-26。無ければ書かない)。落ちた後の起動で返すために残す。MixerService.Balance.cs。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OwedVolume>? MixerOwed { get; init; }
    public Dashboard Dashboard { get; init; } = new();
    public IReadOnlyList<MonitorDef> Monitors { get; init; } = [];
    public bool SensorHostEnabled { get; init; }
    public bool QuakeEnabled { get; init; }
    public int QuakeBannerSec { get; init; } = 180;

    /// <summary>この PC の中の OBS とつなぐ(2026-12-25。ObsClient)。</summary>
    public ObsSettings Obs { get; init; } = new();

    /// <summary>天気のタイル(2026-12-25。既定はオフで、場所は入れない)。</summary>
    public WeatherSettings Weather { get; init; } = new();
    public string ScanMode { get; init; } = "type";
    public string ScanSuffix { get; init; } = "enter";
    public int ScanKeyIntervalMs { get; init; } = 2;
    public string PhotoDir { get; init; } = "";
    public bool PhotoToClipboard { get; init; }
    public double PadSpeed { get; init; } = 1.0;
    public bool PadScrollInvert { get; init; }
    public bool StartWithWindows { get; init; }
    public string Language { get; init; } = "auto";

    /// <summary>範囲の外の値を §9.2 の表の値に直し、JSON に null と書かれていた項目を既定に戻す。</summary>
    public Settings Normalize()
    {
        var d = new Settings();
        var presets = MixerPresetLimits.Sanitize(MixerPresets);
        return this with
        {
            Port = Port is >= 1024 and <= 65535 ? Port : d.Port,
            ScriptTimeoutSec = ScriptTimeoutSec is >= 5 and <= 600 ? ScriptTimeoutSec : d.ScriptTimeoutSec,
            MixerPollMs = MixerPollMs is >= 200 and <= 2000 ? MixerPollMs : d.MixerPollMs,
            QuakeBannerSec = QuakeBannerSec is >= 30 and <= 600 ? QuakeBannerSec : d.QuakeBannerSec,
            Weather = (Weather ?? d.Weather).Normalize(),
            ScanMode = ScanMode is "type" or "clipboard" ? ScanMode : d.ScanMode,
            ScanSuffix = ScanSuffix is "enter" or "tab" or "none" ? ScanSuffix : d.ScanSuffix,
            ScanKeyIntervalMs = ScanKeyIntervalMs is >= 0 and <= 50 ? ScanKeyIntervalMs : d.ScanKeyIntervalMs,
            PadSpeed = PadSpeed is >= 0.5 and <= 3.0 ? PadSpeed : d.PadSpeed,
            Obs = (Obs ?? d.Obs).Normalize(),
            AdbPath = AdbPath ?? d.AdbPath,
            Features = Features ?? d.Features,
            PanicHotkey = PanicHotkey ?? d.PanicHotkey,
            BlockedApps = Texts(BlockedApps),
            MixerPinned = Texts(MixerPinned),
            MixerHidden = Texts(MixerHidden),
            MixerPresets = presets,
            MixerCurrentPreset = presets.Any(p => p.Id == MixerCurrentPreset) ? MixerCurrentPreset! : "", // 消したプリセットは指さない
            MixerOwed = OwedVolume.Clean(MixerOwed),
            Panel = (Panel ?? d.Panel).Normalize(),
            Counters = TimerAction.Normal(Counters),
            Dashboard = (Dashboard ?? d.Dashboard).Normalize(),
            Monitors = NormalizeMonitors((Monitors ?? []).Where(m => m is not null).ToList()),
            PhotoDir = PhotoDir ?? d.PhotoDir,
            Language = Language ?? d.Language,
        };
    }

    private static List<string> Texts(IReadOnlyList<string>? list) => (list ?? []).Where(x => x is not null).ToList();

    private static List<MonitorDef> NormalizeMonitors(List<MonitorDef> monitors)
    {
        var ids = new OwnIds(monitors.Select(m => m.Id));
        return monitors.Select(m => m with { Id = ids.Of(m.Id), Name = m.Name ?? "", Type = m.Type ?? "" }).ToList();
    }
}

/// <summary>
/// 手で書いた設定の ID を直す: 空の物と、前に出た物と同じ物に、どこにも無い新しい ID(「<ID>-2」…)を付ける。正しい ID は変えない。
/// パネル・ダッシュボード・監視は、押下も編集も見回りも ID だけで引く。
/// </summary>
internal sealed class OwnIds(IEnumerable<string?> all)
{
    private readonly HashSet<string?> _taken = [.. all], _seen = [];
    private int _next = 2;

    public string Of(string? id)
    {
        if (!string.IsNullOrEmpty(id) && _seen.Add(id))
        {
            return id;
        }

        string made;
        do
        {
            made = $"{id}-{_next++}"; // 番号は通しで進める(毎回 2 から探すと、ID の無い物が多いファイルで個数の 2 乗の時間がかかる)
        }
        while (!_taken.Add(made));
        return made;
    }
}
