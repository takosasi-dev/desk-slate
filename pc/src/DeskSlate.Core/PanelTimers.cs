// タイマー・ストップウォッチ・カウンターのボタン(2026-12-24、依頼者「ストリームデックとかにある機能も欲しい」)。値はボタンの上に出る(LiveValues → ButtonLive)。
// 押すと始める・止める(カウンターは足す)、長く押すと初めに戻す。時間になっても知らせるだけで、動作は何も実行しない(INV-17)。
// タイマーとストップウォッチは PC のメモリの中だけ(起動し直すと初めから)。カウンターの数は設定(Settings.Counters)に残す。
using System.Globalization;
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

/// <summary>Kind は countdown(Seconds から減る)・stopwatch(0 から増える)・counter(押すたびに Step を足す)。</summary>
public sealed record TimerAction : ButtonAction
{
    public const int MaxSeconds = (24 * 60 * 60) - 1;
    public const int MaxStep = 100;
    public const int MaxCount = 999_999;

    public string Kind { get; init; } = "countdown";

    /// <summary>countdown の長さ(秒)。</summary>
    public int Seconds { get; init; } = 180;

    /// <summary>counter で 1 回に足す数(負なら減らす)。</summary>
    public int Step { get; init; } = 1;

    /// <summary>countdown が終わった時に鳴らす音のファイル(既定の再生デバイスへ)。無ければ鳴らさない。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sound { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonTimer;

    [JsonIgnore]
    public override bool OwnTouch => true;

    public override ButtonAction Normalize() => this with { Kind = Kind ?? "", Sound = string.IsNullOrEmpty(Sound) ? null : Sound };

    /// <summary>カウンターに足した設定(add が null なら 0 に戻す)。±999999 で止める。</summary>
    public static Settings Count(Settings s, string buttonId, int? add)
    {
        var counters = new Dictionary<string, int>(s.Counters, StringComparer.Ordinal);
        counters[buttonId] = add is { } n ? Math.Clamp(counters.GetValueOrDefault(buttonId) + n, -MaxCount, MaxCount) : 0;
        return s with { Counters = counters };
    }

    /// <summary>設定に残すカウンター: 0 でない物だけ。消したボタンの分も残す(PC の編集の「元に戻す」で、数も戻る)。</summary>
    internal static Dictionary<string, int> Normal(IReadOnlyDictionary<string, int>? counters) =>
        (counters ?? new Dictionary<string, int>()).Where(c => c.Value != 0).ToDictionary(c => c.Key, c => Math.Clamp(c.Value, -MaxCount, MaxCount), StringComparer.Ordinal);

    /// <summary>もうカウンターのボタンが無い数を片付けた設定。設定を読み込んだ時(元に戻す事ができなくなった後)だけ。</summary>
    internal static Settings DropCounters(Settings s) =>
        s with { Counters = s.Counters.Where(c => s.Panel.Find(c.Key)?.Button.Action is TimerAction { Kind: "counter" }).ToDictionary(StringComparer.Ordinal) };
}

/// <param name="Lit">点ける(走っている間と、時間になった後の点滅)。</param>
/// <param name="Next">次に Text か Lit が変わるまで。変わらないなら null。</param>
/// <param name="Percent">countdown の残りの割合 1〜100(走っている間と、途中で止めている間だけ。ほかは NoLevel)。端末はボタンの縁の線の長さにする。</param>
public readonly record struct TimerLook(string Text, bool Lit, TimeSpan? Next, int Percent = LiveValues.NoLevel);

/// <summary>走っているタイマーとストップウォッチをボタンの ID ごとに覚える。時刻は壁時計(PC がスリープしている間も進む)。</summary>
public sealed class ButtonTimers(IClock clock)
{
    /// <summary>時間になった後に点滅させる長さ。過ぎたら、押さなくても初めに戻る。</summary>
    public static readonly TimeSpan RingFor = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>
    /// countdown: 走っている間の At は終わる時刻、止めている間の Kept は残り。RangAt は、時間になったと気づいた時刻。
    /// stopwatch: 走っている間の At は 0 だった時刻、止めている間の Kept は経った時間。
    /// </summary>
    private sealed record State(string Kind, bool Running, DateTimeOffset At, TimeSpan Kept, DateTimeOffset? RangAt = null);

    /// <summary>countdown の時間になった(ボタンの ID。Tick を呼んだスレッドから 1 回だけ)。</summary>
    public event Action<string>? Finished;

    /// <summary>押さないまま RingFor が過ぎて、点滅が終わった(ボタンの ID。Tick を呼んだスレッドから 1 回だけ)。</summary>
    public event Action<string>? RingOver;

    /// <summary>時間になって点滅しているボタン。</summary>
    public IReadOnlyList<string> Ringing
    {
        get
        {
            var now = clock.UtcNow;
            lock (_lock)
            {
                return [.. _states.Where(s => now - s.Value.RangAt < RingFor).Select(s => s.Key)]; // 時間になっていない物(RangAt が null)は偽になる
            }
        }
    }

    /// <summary>押した・戻した・時間になった。</summary>
    public event Action? Changed;

    /// <summary>押した(reset は長く押した = 初めに戻す)。時間になった後の 1 回は、点滅を止めて初めに戻すだけ。counter はここに来ない(DeskHub.CountAsync)。</summary>
    public void Press(string id, TimerAction t, bool reset)
    {
        var now = clock.UtcNow;
        lock (_lock)
        {
            var s = Of(id, t.Kind);
            if (reset || (s is { Kind: "countdown", Running: true } && s.At <= now))
            {
                _states.Remove(id);
            }
            else if (s is null)
            {
                _states[id] = new State(t.Kind, true, t.Kind == "countdown" ? now + TimeSpan.FromSeconds(t.Seconds) : now, default);
            }
            else
            {
                var countdown = t.Kind == "countdown";
                _states[id] = s.Running
                    ? s with { Running = false, Kept = countdown ? s.At - now : now - s.At }
                    : s with { Running = true, At = countdown ? now + s.Kept : now - s.Kept };
            }
        }

        Wake();
        Changed?.Invoke();
    }

    /// <summary>ボタンに出す文字と点く状態。</summary>
    public TimerLook Look(string id, TimerAction t)
    {
        var now = clock.UtcNow;
        lock (_lock)
        {
            var s = Of(id, t.Kind);
            if (t.Kind != "countdown")
            {
                var spent = s is null ? TimeSpan.Zero : s.Running ? now - s.At : s.Kept;
                return s is { Running: true } ? new(Text(spent), true, Second - Part(spent)) : new(Text(spent), false, null);
            }

            if (s is null || (s.RangAt is { } rang && now - rang >= RingFor))
            {
                return new(Idle(t), false, null);
            }

            var left = s.Running ? s.At - now : s.Kept;
            if (left > TimeSpan.Zero)
            {
                var (text, next) = Left(left);
                return new(text, s.Running, s.Running ? next : null, (int)Math.Min(100, Math.Ceiling(left.TotalSeconds / t.Seconds * 100)));
            }

            var since = s.RangAt is { } at ? now - at : TimeSpan.Zero;
            return new(Text(TimeSpan.Zero), (long)since.TotalSeconds % 2 == 0, Second - Part(since));
        }
    }

    /// <summary>時間になった物を Finished で知らせる(1 つにつき 1 回)。点滅の終わった物は忘れて、RingOver で知らせる。</summary>
    public void Tick()
    {
        var now = clock.UtcNow;
        List<string> done = [], over = [];
        lock (_lock)
        {
            foreach (var (id, s) in _states.Where(s => s.Value is { Kind: "countdown", Running: true } && s.Value.At <= now).ToList())
            {
                if (s.RangAt is null)
                {
                    _states[id] = s with { RangAt = now };
                    done.Add(id);
                }
                else if (now - s.RangAt >= RingFor)
                {
                    _states.Remove(id);
                    over.Add(id);
                }
            }
        }

        done.ForEach(id => Finished?.Invoke(id));
        over.ForEach(id => RingOver?.Invoke(id));

        if (done.Count > 0)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>パネルから消えたボタンと、別の動作に替わったボタンの物を忘れる(時間になっても知らせない)。</summary>
    public void Keep(Panel panel)
    {
        lock (_lock)
        {
            foreach (var id in _states.Where(s => (panel.Find(s.Key)?.Button.Action as TimerAction)?.Kind != s.Value.Kind).Select(s => s.Key).ToList())
            {
                _states.Remove(id);
            }
        }
    }

    /// <summary>アプリの寿命の間回す見回り。countdown が走っている間だけ起き、時間になったら Tick する。</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                Tick();
                await _wake.WaitAsync(NextEnd(), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 終了
        }
    }

    // 長くても 1 秒ごとに見直す(壁時計を合わせ直した時と、スリープから戻った時)
    private TimeSpan NextEnd()
    {
        var now = clock.UtcNow;
        lock (_lock)
        {
            var ends = _states.Values.Where(s => s is { Kind: "countdown", Running: true }).Select(s => (s.RangAt + RingFor ?? s.At) - now).ToList();
            return ends.Count == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(Math.Clamp(ends.Min().TotalMilliseconds, 10, 1000));
        }
    }

    // 種類を替えたボタンは、前の続きにしない
    private State? Of(string id, string kind) => _states.TryGetValue(id, out var s) && s.Kind == kind ? s : null;

    private void Wake()
    {
        lock (_lock)
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
    }

    private static TimeSpan Part(TimeSpan t) => new(t.Ticks % TimeSpan.TicksPerSecond);

    /// <summary>まだ押していない時の文字(PC の画面の見本もこれ)。</summary>
    public static string Idle(TimerAction t) => t.Kind == "counter" ? "0" : Text(TimeSpan.FromSeconds(t.Kind == "countdown" ? t.Seconds : 0));

    /// <summary>減っていく残りの文字と、次に変わるまで。切り上げで出す(0:00 は終わった時だけ)。</summary>
    internal static (string Text, TimeSpan Next) Left(TimeSpan left) =>
        Part(left) is var part && part == TimeSpan.Zero ? (Text(left), Second) : (Text(left - part + Second), part);

    /// <summary>秒までの文字(m:ss。1 時間以上は h:mm:ss で、24 時間を超えても日に直さない)。</summary>
    public static string Text(TimeSpan t) =>
        t < TimeSpan.FromHours(1) ? t.ToString(@"m\:ss", CultureInfo.InvariantCulture)
        : ((long)t.TotalHours).ToString(CultureInfo.InvariantCulture) + t.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture);
}
