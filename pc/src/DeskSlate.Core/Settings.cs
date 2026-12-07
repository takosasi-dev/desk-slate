// PC 側の設定(仕様書 §9.2)。既定値と、範囲の外の値を既定に直す決まりを持つ。
// panel は PanelModel.cs、dashboard と monitors は DashboardModel.cs の型。
using System.Text.Json;

namespace DeskSlate.Core;

public sealed record Features
{
    public bool Panel { get; init; } = true;
    public bool Mixer { get; init; } = true;
    public bool Dashboard { get; init; } = true;
    public bool Scan { get; init; } = true;
    public bool Pad { get; init; } = true;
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
    public Dashboard Dashboard { get; init; } = new();
    public IReadOnlyList<MonitorDef> Monitors { get; init; } = [];
    public bool SensorHostEnabled { get; init; }
    public bool QuakeEnabled { get; init; }
    public int QuakeBannerSec { get; init; } = 180;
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
            ScanMode = ScanMode is "type" or "clipboard" ? ScanMode : d.ScanMode,
            ScanSuffix = ScanSuffix is "enter" or "tab" or "none" ? ScanSuffix : d.ScanSuffix,
            ScanKeyIntervalMs = ScanKeyIntervalMs is >= 0 and <= 50 ? ScanKeyIntervalMs : d.ScanKeyIntervalMs,
            PadSpeed = PadSpeed is >= 0.5 and <= 3.0 ? PadSpeed : d.PadSpeed,
            AdbPath = AdbPath ?? d.AdbPath,
            Features = Features ?? d.Features,
            PanicHotkey = PanicHotkey ?? d.PanicHotkey,
            BlockedApps = BlockedApps ?? d.BlockedApps,
            MixerPinned = MixerPinned ?? d.MixerPinned,
            MixerHidden = MixerHidden ?? d.MixerHidden,
            MixerPresets = presets,
            MixerCurrentPreset = presets.Any(p => p.Id == MixerCurrentPreset) ? MixerCurrentPreset! : "", // 消したプリセットは指さない
            Panel = (Panel ?? d.Panel).Normalize(),
            Dashboard = (Dashboard ?? d.Dashboard).Normalize(),
            Monitors = (Monitors ?? d.Monitors).Where(m => m is not null).ToList(),
            PhotoDir = PhotoDir ?? d.PhotoDir,
            Language = Language ?? d.Language,
        };
    }
}
