// ボタンに出す値と状態(PanelButtonDef.Live)を作る 1 か所(契約 INTERFACES-ACTIONS.md と 2026-11-29 の目玉の 4 機能)。DeskHub が 1 秒ごとに呼び、変わった物だけを ButtonLive で送る。
// 値の元は時計・DashboardService(cpu・memory・監視)・MixerService と IMicrophone(消音)・INowPlaying(再生中の曲)・動いている exe の一覧。取れない値は「—」、どれも 20 文字まで。
// 状態(点く・消える)は LiveSources.HasState の元だけ: mute:*(ミュート中)・monitor:*(異常)・running:<exe>(動いている)・media(再生中)。分からなければ null(送る時は偽)。
// ほかに、音量プリセットを当てるボタンは、そのプリセットが今のプリセットの間だけ点く(2026-12-07。Live が無くてもよい)。
// 仮決め: 文字は言語によらず clock「HH:mm」、cpu・memory「12%」、監視「OK」「NG」、消音「MUTE」「ON」、media は曲の題。running: は値を出さない(状態だけ)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>Live のあるボタンの ID → 値と、状態を持つ Live のボタンの ID → 状態(分からなければ偽)。</summary>
public sealed record LiveSnapshot(Dictionary<string, string> Values, Dictionary<string, bool> States);

public static class LiveValues
{
    public const int MaxLength = 20;
    public const string Missing = "—";

    /// <summary>ボタンが cpu か memory を出しているか(機能「ダッシュボード」がオフでも基本の値を取る)。</summary>
    public static bool NeedsMetrics(Settings s) => Sources(s).Any(x => x is "cpu" or "memory");

    /// <summary>Live のあるボタンの ID → 値。ミキサーの値を出すボタンがあれば、先にミキサーを読み直す。</summary>
    public static Dictionary<string, string> Build(Settings s, DateTimeOffset now, DashboardService? dash, MixerService? mixer, IMicrophone? mic) =>
        Snapshot(s, now, new DeskServices(Mixer: mixer, Dashboard: dash, Mic: mic)).Values;

    /// <summary>値と状態をまとめて作る(元は 1 回ずつだけ読む)。再生中の曲は nowPlayingEnabled が偽なら読まない。</summary>
    public static LiveSnapshot Snapshot(Settings s, DateTimeOffset now, DeskServices x)
    {
        var all = s.Panel.Pages.SelectMany(p => p.Buttons).ToList();
        var buttons = all.Where(b => b.Live is not null).ToList();
        // 音量プリセットを当てるボタン(2026-12-07): そのプリセットが今のプリセットの間だけ点ける。状態を持つ Live のあるボタンは Live の状態を優先する
        var presets = all.Where(b => b.Action is AudioAction { Command: "preset", Preset: not null } && !LiveSources.HasState(b.Live)).ToList();
        var snap = new LiveSnapshot(new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        if (presets.Count > 0 && x.Mixer is { } mixer)
        {
            mixer.Refresh();
            var current = mixer.Current.CurrentPreset;
            foreach (var b in presets)
            {
                snap.States[b.Id] = ((AudioAction)b.Action).Preset == current;
            }
        }

        if (buttons.Count == 0)
        {
            return snap;
        }

        var src = new Reader(s, x, buttons.Select(b => b.Live!).ToList());
        foreach (var b in buttons)
        {
            var live = b.Live!;
            if (src.Value(live, now) is { } v)
            {
                snap.Values[b.Id] = v.Length > MaxLength ? v[..MaxLength] : v;
            }

            if (LiveSources.HasState(live))
            {
                snap.States[b.Id] = src.State(live) ?? false;
            }
        }

        return snap;
    }

    /// <summary>1 つの元の状態(トグルの次の側を決める)。状態を持たない元と、分からない時は null。</summary>
    public static bool? StateOf(string live, Settings s, DeskServices x) => LiveSources.HasState(live) ? new Reader(s, x, [live]).State(live) : null;

    private static IEnumerable<string> Sources(Settings s) => s.Panel.Pages.SelectMany(p => p.Buttons).Select(b => b.Live).OfType<string>();

    private static string Percent(double? v) =>
        v is { } p ? ((int)Math.Round(Math.Clamp(p, 0, 100), MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + "%" : Missing;

    private static string Muted(bool? m) => m switch
    {
        true => "MUTE",
        false => "ON",
        null => Missing,
    };

    /// <summary>元を、使うボタンがある物だけ 1 回ずつ読む。</summary>
    private sealed class Reader
    {
        private readonly MetricsSample? _sample;
        private readonly IReadOnlyList<MonitorStatus>? _monitors;
        private readonly bool? _micMuted;
        private readonly MixerService? _mixer;
        private readonly NowPlayingInfo? _media;
        private readonly HashSet<string>? _running;

        public Reader(Settings s, DeskServices x, IReadOnlyList<string> lives)
        {
            if (x.Mixer is { } mixer && lives.Any(l => l.StartsWith("mute:", StringComparison.Ordinal) && l != "mute:mic"))
            {
                mixer.Refresh();
                _mixer = mixer;
            }

            _sample = x.Dashboard?.LastSample;
            _monitors = lives.Any(l => l.StartsWith("monitor:", StringComparison.Ordinal)) ? x.Dashboard?.Monitors : null;
            _micMuted = lives.Contains("mute:mic") ? x.Mic?.Muted : null;
            _media = s.NowPlayingEnabled && lives.Contains("media") ? x.NowPlaying?.Current : null;
            _running = lives.Any(l => l.StartsWith("running:", StringComparison.Ordinal)) && x.RunningExes is { } running
                ? running().Select(e => e.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal)
                : null;
        }

        /// <summary>出す文字。値を出さない元(running:)は null。</summary>
        public string? Value(string live, DateTimeOffset now) => live switch
        {
            "clock" => now.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture),
            "cpu" => Percent(_sample?.CpuPercent),
            "memory" => Percent(_sample is { MemUsedGb: { } used, MemTotalGb: > 0 and var total } ? used / total * 100 : null),
            "media" => _media is { Title.Length: > 0 } m ? m.Title : Missing,
            _ when live.StartsWith("running:", StringComparison.Ordinal) => null,
            _ when live.StartsWith("mute:", StringComparison.Ordinal) => Muted(MuteOf(live)),
            _ when live.StartsWith("monitor:", StringComparison.Ordinal) => MonitorOf(live) switch
            {
                "ok" => "OK",
                "bad" => "NG",
                _ => Missing,
            },
            _ => Missing,
        };

        public bool? State(string live) => live switch
        {
            "media" => _media?.Playing,
            _ when live.StartsWith("running:", StringComparison.Ordinal) => _running?.Contains(live[8..].ToLowerInvariant()),
            _ when live.StartsWith("mute:", StringComparison.Ordinal) => MuteOf(live),
            _ when live.StartsWith("monitor:", StringComparison.Ordinal) => MonitorOf(live) switch
            {
                "ok" => false,
                "bad" => true,
                _ => null,
            },
            _ => null,
        };

        private bool? MuteOf(string live) => live switch
        {
            "mute:mic" => _micMuted,
            "mute:master" => _mixer is { HasDevice: true } ? _mixer.Current.Master.Muted : null,
            _ => _mixer?.AllRows.FirstOrDefault(r => r.Key == live[5..])?.Muted,
        };

        private string? MonitorOf(string live) => _monitors?.FirstOrDefault(m => m.Id == live[8..])?.State;
    }
}
