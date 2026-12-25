// タイマー・ストップウォッチ・カウンターのボタン: 登録の判定、押す・長く押すの進み方、出す文字と点く状態、時間になった知らせ、次に変わるまでの時間、カウンターの保存。
using System.Text;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class ButtonTimersTests
{
    private static readonly TimerAction Three = new() { Seconds = 180 };
    private static readonly TimerAction Watch = new() { Kind = "stopwatch" };

    private readonly FixedClock _clock = new();
    private readonly ButtonTimers _timers;
    private readonly List<string> _done = [];
    private int _changed;

    public ButtonTimersTests()
    {
        _timers = new ButtonTimers(_clock);
        _timers.Finished += _done.Add;
        _timers.Changed += () => _changed++;
    }

    private void Pass(double seconds) => _clock.UtcNow += TimeSpan.FromSeconds(seconds);

    private (string, bool) Look(TimerAction t, string id = "t") => _timers.Look(id, t) is var l ? (l.Text, l.Lit) : default;

    [Fact]
    public void 登録の判定()
    {
        Assert.Null(PanelRules.CheckTimer(Three));
        Assert.Null(PanelRules.CheckTimer(Watch with { Seconds = 0 })); // ストップウォッチに長さは要らない
        Assert.Equal("timer_kind", PanelRules.CheckTimer(Three with { Kind = "alarm" }));
        Assert.Equal("timer_length", PanelRules.CheckTimer(Three with { Seconds = 0 }));
        Assert.Null(PanelRules.CheckTimer(Three with { Seconds = 1 }));
        Assert.Null(PanelRules.CheckTimer(Three with { Seconds = 86399 }));
        Assert.Equal("timer_length", PanelRules.CheckTimer(Three with { Seconds = 86400 }));
        var counter = new TimerAction { Kind = "counter" };
        Assert.Null(PanelRules.CheckTimer(counter));
        Assert.Null(PanelRules.CheckTimer(counter with { Step = -100 }));
        Assert.Null(PanelRules.CheckTimer(counter with { Step = 100 }));
        Assert.Equal("timer_step", PanelRules.CheckTimer(counter with { Step = 0 }));
        Assert.Equal("timer_step", PanelRules.CheckTimer(counter with { Step = 101 }));

        // 終わりに鳴らす音は、音を鳴らす動作と同じ判定
        Assert.Null(PanelRules.CheckTimer(Three with { Sound = @"C:\a.wav" }));
        Assert.Equal("sound_path", PanelRules.CheckTimer(Three with { Sound = "http://example.com/a.wav" }));
        Assert.Equal("network_path", PanelRules.CheckTimer(Three with { Sound = @"\\server\a.wav" }));
    }

    [Fact]
    public void トグルとまとめての中と_長く押した時の動作には入れられない()
    {
        Assert.Equal("timer_nested", PanelRules.CheckToggle(new ToggleAction { B = Three }));
        Assert.Equal("timer_nested", PanelRules.CheckMulti(new MultiAction { Steps = [new() { Action = Three }] }));
        Assert.Equal("long_timer", PanelRules.CheckLong(Button("a", new MediaAction()) with { LongAction = Three }));
        Assert.Equal("long_timer", PanelRules.CheckLong(Button("a", Three) with { LongAction = new MediaAction() })); // 長く押すのは「戻す」に使っている
        Assert.Equal("long_timer", PanelRules.CheckLong(Button("a", Three) with { LongOnly = true }));
        Assert.Null(PanelRules.CheckLong(Button("a", Three)));
    }

    [Fact]
    public void 端末へは長く押せるボタンとして送る_中身は載せない()
    {
        var layout = Encoding.UTF8.GetString(MessageJson.Serialize(Of(Button("t", Three)).ToLayout()));
        Assert.Contains("\"long\":true", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("180", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("timer", layout, StringComparison.Ordinal);
    }

    [Fact]
    public void タイマーは押すと始まり_もう一度で止まり_続きから数える()
    {
        Assert.Equal(("3:00", false), Look(Three));
        _timers.Press("t", Three, reset: false);
        Assert.Equal(("3:00", true), Look(Three));
        Pass(0.4);
        Assert.Equal(("3:00", true), Look(Three)); // 0:00 が出るのは終わった時だけ(切り上げ)
        Pass(60);
        Assert.Equal(("2:00", true), Look(Three));

        _timers.Press("t", Three, reset: false);
        Pass(500);
        Assert.Equal(("2:00", false), Look(Three));
        _timers.Press("t", Three, reset: false);
        Pass(100);
        Assert.Equal(("0:20", true), Look(Three));
        Assert.Empty(_done);
    }

    [Fact]
    public void 長く押すと初めに戻る()
    {
        _timers.Press("t", Three, reset: false);
        Pass(30);
        _timers.Press("t", Three, reset: true);
        Assert.Equal(("3:00", false), Look(Three));
        Pass(1000);
        _timers.Tick();
        Assert.Empty(_done);
    }

    [Fact]
    public void 時間になったら_1_回だけ知らせ_1_分の間点いたり消えたりする()
    {
        _timers.Press("t", Three, reset: false);
        Pass(179.9);
        _timers.Tick();
        Assert.Empty(_done);
        Pass(0.1);
        _timers.Tick();
        _timers.Tick();
        Assert.Equal(["t"], _done);

        Assert.Equal(("0:00", true), Look(Three));
        Pass(1);
        Assert.Equal(("0:00", false), Look(Three));
        Pass(1);
        Assert.Equal(("0:00", true), Look(Three));
        Pass(58);
        Assert.Equal(("3:00", false), Look(Three)); // 誰も押さなくても、いつまでも点滅しない
        _timers.Tick();
        Assert.Single(_done);
    }

    [Fact]
    public void 時間になった後に押すと_点滅を止めて初めに戻るだけ()
    {
        _timers.Press("t", Three, reset: false);
        Pass(180);
        _timers.Tick();
        _timers.Press("t", Three, reset: false);
        Assert.Equal(("3:00", false), Look(Three));
        _timers.Press("t", Three, reset: false); // その次で始まる
        Pass(10);
        Assert.Equal(("2:50", true), Look(Three));
    }

    [Fact]
    public void 点滅が終わった直後に戻す方を押しても_新しく始まらない()
    {
        _timers.Press("t", Three, reset: false);
        Pass(180);
        _timers.Tick();
        Pass(60);
        _timers.Tick();
        _timers.Press("t", Three, reset: true); // 端末の帯は、消える間際に触っても始まらないよう、こちらを送る
        Assert.Equal(("3:00", false), Look(Three));
        _timers.Press("t", Three, reset: false); // ボタンを短く押したのなら始まる
        Assert.Equal(("3:00", true), Look(Three));
    }

    [Fact]
    public void スリープなどで大きく遅れて気づいても知らせ_そこから_1_分点滅する()
    {
        _timers.Press("t", Three, reset: false);
        Pass(3600);
        Assert.Equal(("0:00", true), Look(Three)); // 見回りより先に端末へ送る時
        _timers.Tick();
        Assert.Equal(["t"], _done);
        Pass(59);
        Assert.Equal("0:00", Look(Three).Item1);
    }

    [Fact]
    public void 一時間以上は時も出す()
    {
        var long1 = new TimerAction { Seconds = 3661 };
        Assert.Equal("1:01:01", Look(long1).Item1);
        Assert.Equal("59:59", Look(new TimerAction { Seconds = 3599 }, "u").Item1);
    }

    [Fact]
    public void 残りの割合は_走っている間と止めている間だけ_切り上げで出す()
    {
        Assert.Equal(LiveValues.NoLevel, _timers.Look("t", Three).Percent); // まだ押していない
        _timers.Press("t", Three, reset: false);
        Assert.Equal(100, _timers.Look("t", Three).Percent);
        Pass(60);
        Assert.Equal(67, _timers.Look("t", Three).Percent);
        _timers.Press("t", Three, reset: false);
        Pass(500);
        Assert.Equal(67, _timers.Look("t", Three).Percent); // 止めている間はそのまま
        _timers.Press("t", Three, reset: false);
        Pass(119.9);
        Assert.Equal(1, _timers.Look("t", Three).Percent); // 走っている間は 0 にしない
        Pass(0.1);
        Assert.Equal(LiveValues.NoLevel, _timers.Look("t", Three).Percent); // 時間になったら、点滅で知らせる

        _timers.Press("w", Watch, reset: false);
        Assert.Equal(LiveValues.NoLevel, _timers.Look("w", Watch).Percent); // 終わりの無い物に残りは無い

        // 走っている間に長さを短く直しても、はみ出さない
        _timers.Press("x", Three, reset: false);
        Assert.Equal(100, _timers.Look("x", Three with { Seconds = 60 }).Percent);
    }

    [Fact]
    public void まだ押していない時の文字と_ちょうど_1_時間()
    {
        Assert.Equal(["3:00", "0:00", "0"], new[] { Three, Watch, new TimerAction { Kind = "counter" } }.Select(ButtonTimers.Idle));
        Assert.Equal(("1:00:00", "59:59"), (ButtonTimers.Text(TimeSpan.FromHours(1)), ButtonTimers.Text(TimeSpan.FromSeconds(3599))));
    }

    [Fact]
    public void 終わりに鳴らす音の場所が空なら_鳴らさないのと同じ()
    {
        Assert.Null(((TimerAction)(Three with { Sound = "" }).Normalize()).Sound);
        Assert.Equal(@"C:\a.wav", ((TimerAction)(Three with { Sound = @"C:\a.wav" }).Normalize()).Sound);
    }

    [Fact]
    public void ストップウォッチは_0_から数え_長く押すと戻る()
    {
        Assert.Equal(("0:00", false), Look(Watch));
        _timers.Press("t", Watch, reset: false);
        Pass(0.9);
        Assert.Equal(("0:00", true), Look(Watch));
        Pass(64.2);
        Assert.Equal(("1:05", true), Look(Watch));
        _timers.Press("t", Watch, reset: false);
        Pass(100);
        Assert.Equal(("1:05", false), Look(Watch));
        _timers.Press("t", Watch, reset: false);
        Pass(1);
        Assert.Equal(("1:06", true), Look(Watch));
        _timers.Press("t", Watch, reset: true);
        Assert.Equal(("0:00", false), Look(Watch));
        Pass(100_000);
        _timers.Tick();
        Assert.Empty(_done); // ストップウォッチに終わりは無い
    }

    [Fact]
    public void 種類を変えたら前の続きにしない()
    {
        _timers.Press("t", Three, reset: false);
        Pass(10);
        Assert.Equal(("0:00", false), Look(Watch));
        _timers.Press("t", Watch, reset: false);
        Pass(5);
        Assert.Equal(("0:05", true), Look(Watch));
    }

    [Fact]
    public void 次に表示が変わるまでの時間()
    {
        Assert.Null(_timers.Look("t", Three).Next); // 止まっている間は変わらない
        _timers.Press("t", Three, reset: false);
        Pass(0.25);
        Assert.Equal(TimeSpan.FromSeconds(0.75), _timers.Look("t", Three).Next);
        Pass(0.75);
        Assert.Equal(TimeSpan.FromSeconds(1), _timers.Look("t", Three).Next);

        _timers.Press("w", Watch, reset: false);
        Pass(0.4);
        Assert.Equal(TimeSpan.FromSeconds(0.6), _timers.Look("w", Watch).Next);
    }

    [Fact]
    public void ほかのボタンのタイマーと混ざらない()
    {
        _timers.Press("a", Three, reset: false);
        Pass(60);
        _timers.Press("b", Three, reset: false);
        Pass(120);
        _timers.Tick();
        Assert.Equal(["a"], _done);
        Assert.Equal(("1:00", true), Look(Three, "b"));
    }

    [Fact]
    public void 無くなったボタンのタイマーは鳴らさない()
    {
        _timers.Press("t", Three, reset: false);
        _timers.Press("k", Three, reset: false);
        _timers.Keep(Of(Button("k", Three), Button("t", new MediaAction()))); // t は別の動作に替わった
        Pass(200);
        _timers.Tick();
        Assert.Equal(["k"], _done);
    }

    [Fact]
    public void 押した時と時間になった時に知らせる()
    {
        _timers.Press("t", Three, reset: false);
        Assert.Equal(1, _changed);
        Pass(180);
        _timers.Tick();
        Assert.Equal(2, _changed);
    }

    [Fact]
    public async Task 見回りは走っている物がある間だけ起き_時間になったら知らせる()
    {
        var timers = new ButtonTimers(SystemClock.Instance);
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        timers.Finished += done.SetResult;
        using var stop = new CancellationTokenSource();
        var loop = timers.RunAsync(stop.Token);
        timers.Press("t", new TimerAction { Seconds = 1 }, reset: false);
        Assert.Equal("t", await done.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await stop.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void 点滅している間だけ_Ringing_に入り_押さずに終わったら_1_回だけ知らせる()
    {
        var clock = new FixedClock();
        var timers = new ButtonTimers(clock);
        List<string> over = [];
        timers.RingOver += over.Add;
        foreach (var id in new[] { "a", "b" })
        {
            timers.Press(id, new TimerAction { Seconds = 60 }, reset: false);
        }

        timers.Press("later", new TimerAction { Seconds = 600 }, reset: false);
        Assert.Empty(timers.Ringing);
        clock.UtcNow += TimeSpan.FromSeconds(60);
        timers.Tick();
        Assert.Equal(["a", "b"], timers.Ringing.Order(StringComparer.Ordinal));

        timers.Press("b", new TimerAction { Seconds = 60 }, reset: true); // 帯に触れて止めた
        Assert.Equal(["a"], timers.Ringing);
        clock.UtcNow += ButtonTimers.RingFor - TimeSpan.FromSeconds(1);
        timers.Tick();
        Assert.Equal(["a"], timers.Ringing);
        Assert.Empty(over);

        clock.UtcNow += TimeSpan.FromSeconds(1);
        Assert.Empty(timers.Ringing); // 見回りの前でも
        timers.Tick();
        timers.Tick();
        Assert.Equal(["a"], over);
    }

    [Fact]
    public void カウンターの数は設定に残り_ボタンを消して元に戻しても_読み直すまでは残る()
    {
        var counter = new TimerAction { Kind = "counter", Step = 2 };
        var s = new Settings { Panel = Of(Button("c", counter), Button("t", Three)), Counters = new Dictionary<string, int> { ["c"] = 4, ["t"] = 1, ["x"] = 9, ["zero"] = 0 } }.Normalize();
        Assert.Equal(4, s.Counters["c"]);
        Assert.False(s.Counters.ContainsKey("zero"));

        // PC の編集でボタンを消して、「元に戻す」
        var panel = s.Panel;
        s = (s with { Panel = Of() }).Normalize();
        s = (s with { Panel = panel }).Normalize();
        Assert.Equal(4, s.Counters["c"]);

        // もう無いボタンの数は、次に起動した時に片付ける
        var dir = Directory.CreateTempSubdirectory("deskslate-count-");
        try
        {
            var store = new SettingsStore(Path.Combine(dir.FullName, "settings.json"), new FixedClock());
            store.Save(s);
            Assert.Equal(new Dictionary<string, int> { ["c"] = 4 }, store.Load().Settings.Counters);
        }
        finally
        {
            dir.Delete(recursive: true);
        }

        s = TimerAction.Count(s, "c", 2);
        Assert.Equal(6, s.Counters["c"]);
        s = TimerAction.Count(s, "c", null); // 0 に戻す
        Assert.False(s.Normalize().Counters.ContainsKey("c"));
        s = TimerAction.Count(s with { Counters = new Dictionary<string, int> { ["c"] = 999_999 } }, "c", 5);
        Assert.Equal(999_999, s.Counters["c"]); // あふれない
        Assert.Empty(new Settings { Counters = null! }.Normalize().Counters);
    }

    [Fact]
    public void 設定に書いて読み戻せる()
    {
        var t = new TimerAction { Seconds = 90, Sound = @"C:\a.wav" };
        var json = PanelFile.Export(Of(Button("t", t), Button("w", Watch)));
        Assert.Contains("\"type\": \"timer\"", json, StringComparison.Ordinal);
        var back = PanelFile.Import(json);
        Assert.Equal(t, back.Find("t")!.Value.Button.Action);
        Assert.Equal(Watch, back.Find("w")!.Value.Button.Action);
        Assert.DoesNotContain("\"sound\"", PanelFile.Export(Of(Button("w", Watch))), StringComparison.Ordinal);
    }
}
