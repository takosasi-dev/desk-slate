// ボタンに出す値と状態(PanelButtonDef.Live)を作る 1 か所(契約 INTERFACES-ACTIONS.md と 2026-11-29 の目玉の 4 機能)。DeskHub が 1 秒ごとに呼び、変わった物だけを ButtonLive で送る。
// 値の元は時計・DashboardService(cpu・memory・監視)・MixerService と IMicrophone(消音)・INowPlaying(再生中の曲)・動いている exe の一覧。取れない値は「—」、どれも 20 文字まで。
// 状態(点く・消える)は LiveSources.HasState の元だけ: mute:*(ミュート中)・monitor:*(異常)・running:<exe>(動いている)・media(再生中)。分からなければ null(送る時は偽)。
// ほかに、Live が無くても点く・値を出すボタン: 音量プリセットを当てるボタンは、そのプリセットが今のプリセットの間だけ点く(2026-12-07)。
// タイマー・ストップウォッチ・カウンターはいつも自分の値を出し(Live より先)、走っている間は点く。減っていくタイマーは、残りの割合も数(Levels)で送る。音は鳴っている間だけ点いて残りを出す。出力先を切り替えるボタンは、行き来する 2 つ目(1 つだけならそこ)の間だけ点く(どれも 2026-12-24)。
// 音量のつまみはいつも今の音量を出し(Live より先)、数(Levels)も送り、消音の間だけ点く。声とゲームの音のつまみ(2026-12-26)は、真ん中からの振れ(+50・0・-50)と位置を出し、点かない。
// OBS のボタン(2026-12-25)は、その物が動いている・選ばれている間だけ点き、配信と録画は経った時間を出す。つながっていない間は点けず、時間は「—」。
// 「リプレイを保存」は、残ってから 5 秒だけ点き、最後に残った時刻と数を出す(つながっていなくても、値は残る)。
// 仮決め: 文字は言語によらず clock「HH:mm」、cpu・memory「12%」、監視「OK」「NG」、消音「MUTE」「ON」、media は曲の題、output は出力先の名前。running: は値を出さない(状態だけ)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>Live のあるボタンの ID → 値と、状態を持つ Live のボタンの ID → 状態(分からなければ偽)。</summary>
public sealed record LiveSnapshot(Dictionary<string, string> Values, Dictionary<string, bool> States)
{
    /// <summary>音量のつまみのボタンの ID → 今の音量 0〜100(今は動かせないなら NoLevel)。走っているタイマーのボタンの ID → 残りの割合 1〜100。</summary>
    public Dictionary<string, int> Levels { get; } = new(StringComparer.Ordinal);

    /// <summary>次に値か状態が変わる時までの長さ(タイマーと鳴っている音の分だけ。無ければ null)。</summary>
    public TimeSpan? Next { get; internal set; }
}

public static class LiveValues
{
    public const int MaxLength = 20;
    public const string Missing = "—";

    /// <summary>つまみの相手が今は無い(アプリが鳴っていない・再生デバイスが無い)。</summary>
    public const int NoLevel = -1;

    /// <summary>ボタンが cpu か memory を出しているか(機能「ダッシュボード」がオフでも基本の値を取る)。</summary>
    public static bool NeedsMetrics(Settings s) => Sources(s).Any(x => x is "cpu" or "memory");

    /// <summary>Live のあるボタンの ID → 値。</summary>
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
        if (all.Exists(b => FromMixer(b.Live) || b.Action is AudioAction { Command: "preset" or "output" or "dial" or "balance" }))
        {
            x.Mixer?.Refresh();
        }

        if (x.Mixer is { } mixer)
        {
            presets.ForEach(b => snap.States[b.Id] = ((AudioAction)b.Action).Preset == mixer.Current.CurrentPreset);
        }

        var src = buttons.Count == 0 ? null : new Reader(s, x, buttons.Select(b => b.Live!).ToList());
        foreach (var b in buttons)
        {
            var live = b.Live!;
            if (src!.Value(live, now) is { } v)
            {
                snap.Values[b.Id] = v.Length > MaxLength ? v[..MaxLength] : v;
            }

            if (LiveSources.HasState(live))
            {
                snap.States[b.Id] = src.State(live) ?? false;
            }
        }

        if (x.Mixer is { } outputs && all.Where(b => b.Action is AudioAction { Command: "output" } && !LiveSources.HasState(b.Live)).ToList() is { Count: > 0 } switches)
        {
            foreach (var b in switches)
            {
                snap.States[b.Id] = b.Action is AudioAction { Device: { } to } a && outputs.IsOutput(a.Device2 ?? to);
            }
        }

        all.ForEach(b => Own(b, snap, s, x));
        return snap;
    }

    /// <summary>ボタン自身が持つ値と状態: タイマーと、音量のつまみと、鳴っている音と、OBS。</summary>
    private static void Own(PanelButtonDef b, LiveSnapshot snap, Settings s, DeskServices x)
    {
        void Within(TimeSpan? next) => snap.Next = next is { } n && !(snap.Next < n) ? n : snap.Next;

        if (b.Action is TimerAction { Kind: "counter" })
        {
            snap.Values[b.Id] = s.Counters.GetValueOrDefault(b.Id).ToString(CultureInfo.InvariantCulture);
            snap.States.Remove(b.Id);
        }
        else if (b.Action is TimerAction t)
        {
            var look = x.Timers?.Look(b.Id, t) ?? new TimerLook(ButtonTimers.Idle(t), false, null);
            (snap.Values[b.Id], snap.States[b.Id]) = (look.Text, look.Lit);
            if (look.Percent != NoLevel)
            {
                snap.Levels[b.Id] = look.Percent;
            }

            Within(look.Next);
        }
        else if (b.Action is AudioAction { Command: "balance" } mid)
        {
            var pos = x.Mixer?.BalanceOf(mid.Target);
            (snap.Values[b.Id], snap.Levels[b.Id], snap.States[b.Id]) = (pos is { } p ? Swing(p) : Missing, pos ?? NoLevel, false);
        }
        else if (b.Action is AudioAction { Dial: true } d)
        {
            var level = x.Mixer?.LevelOf(d.Target);
            (snap.Values[b.Id], snap.Levels[b.Id], snap.States[b.Id]) = (Percent(level?.Volume), level?.Volume ?? NoLevel, level?.Muted ?? false);
        }
        else if (b.Action is SoundAction { Command: "play" } || (b.Action is MultiAction m && m.Steps.Any(st => st.Action is SoundAction { Command: "play" })))
        {
            var left = x.Sounds?.LeftOf(b.Id);
            if (!LiveSources.HasState(b.Live))
            {
                snap.States[b.Id] = left is not null;
            }

            if (b.Live is null && left > TimeSpan.Zero) // くり返しの間(負の値)と、長さの分からない音は、点くだけ
            {
                var (text, next) = ButtonTimers.Left(left.Value);
                snap.Values[b.Id] = text;
                Within(next);
            }
        }
        else if (b.Action is ObsAction o)
        {
            var look = x.Obs?.Look(o) ?? ObsLook.Offline(o);
            Within(look.Next); // 残った印は、値に別の物を選んであっても消える
            if (!LiveSources.HasState(b.Live))
            {
                snap.States[b.Id] = look.Lit;
            }

            if (b.Live is null && (look.Saved is { } saved ? Text(saved, s.Language) : look.Text) is { } text)
            {
                snap.Values[b.Id] = text;
            }
        }
    }

    /// <summary>1 つの元の状態(トグルの次の側を決める)。状態を持たない元と、分からない時は null。</summary>
    public static bool? StateOf(string live, Settings s, DeskServices x)
    {
        if (!LiveSources.HasState(live))
        {
            return null;
        }

        if (FromMixer(live))
        {
            x.Mixer?.Refresh();
        }

        return new Reader(s, x, [live]).State(live);
    }

    // ミキサーを先に読み直す元
    private static bool FromMixer(string? live) => live == "output" || (live is not null && live.StartsWith("mute:", StringComparison.Ordinal) && live != "mute:mic");

    private static IEnumerable<string> Sources(Settings s) => s.Panel.Pages.SelectMany(p => p.Buttons).Select(b => b.Live).OfType<string>();

    private static string Text(ObsReplays saved, string language)
    {
        var at = saved.At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        var count = saved.Count.ToString(CultureInfo.InvariantCulture);
        return MixerService.Japanese(language) ? $"{at} 保存・{count} 本" : $"{at} · {count} saved";
    }

    /// <summary>真ん中のあるつまみの位置(0〜100)の出し方: 真ん中からの振れ。上へ +100、下へ -100 まで(端末も同じ形で出す)。</summary>
    public static string Swing(int pos) => ((pos - 50) * 2).ToString("+0;-0;0", CultureInfo.InvariantCulture);

    private static string Percent(double? v) =>
        v is { } p ? ((int)Math.Round(Math.Clamp(p, 0, 100), MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + "%" : Missing;

    private static string Muted(bool? m) => m switch
    {
        true => "MUTE",
        false => "ON",
        null => Missing,
    };

    /// <summary>元を、使うボタンがある物だけ 1 回ずつ読む(ミキサーは、呼ぶ側が読み直した後の物を見るだけ)。</summary>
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
            _mixer = x.Mixer;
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
            "output" => _mixer?.OutputName is { Length: > 0 } name ? name : Missing,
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
