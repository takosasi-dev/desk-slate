// 2026-11-26 に足したパネルの動作 7 種の実行(PanelRunner)を偽の口で確かめる: 文字・トグルの側・マルチの順と止まり方と待ち・ページ・音量とマイク・DeskSlate 自身・電源。
// 何も開かず、注入せず、ロックもスリープもせず、本物の音量とマイクに触らない。
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PanelActionsRunnerTests
{
    private readonly FakeOpener _opener = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeScripts _scripts = new() { ExitAtOnce = true };
    private readonly FakeDelay _delay = new();
    private readonly FixedClock _clock = new();
    private readonly FakePower _power = new();
    private readonly FakeMic _mic = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of(FakeAudio.S("s1", "chrome.exe", 0.5f), FakeAudio.S("s2", "chrome.exe", 0.5f)) };
    private readonly List<string> _pages = [];
    private readonly List<string> _tabs = [];
    private readonly List<string> _logs = [];
    private int _panics;
    private Settings _settings;
    private string? _foreground = "notepad.exe";

    private static readonly MediaAction Mute = new() { Command = "mute" };
    private static readonly OpenAction Url = new() { Kind = "url", Target = "https://example.com/" };

    public PanelActionsRunnerTests()
    {
        _settings = new Settings
        {
            AllowKeyActions = true,
            AllowScriptActions = true,
            AllowPowerActions = true,
            BlockedApps = ["game.exe"],
            ScanKeyIntervalMs = 0,
            Panel = Of(
                Button("text", new TextAction { Text = "秘密のあいさつ\n" }),
                Button("toggle", new ToggleAction { A = Mute, B = Keys("F5") }),
                Button("multi", new MultiAction
                {
                    Steps = [new() { Action = Keys("ctrl+S"), DelayMs = 100 }, new() { Action = new MediaAction { Command = "next" }, DelayMs = 200 }, new() { Action = Url, DelayMs = 300 }],
                }),
                Button("page", new PageAction { PageId = "p1" }),
                Button("page-gone", new PageAction { PageId = "p9" }),
                Button("master-mute", new AudioAction { Target = "master", Command = "toggleMute" }),
                Button("master-up", new AudioAction { Target = "master", Command = "up", Step = 25 }),
                Button("chrome-down", new AudioAction { Target = "chrome.exe", Command = "down", Step = 20 }),
                Button("missing-down", new AudioAction { Target = "missing.exe", Command = "down", Step = 20 }),
                Button("mic", new AudioAction { Target = "mic", Command = "toggleMute" }),
                Button("tab", new AppAction { Command = "openTab", Tab = "mixer" }),
                Button("panic", new AppAction { Command = "panic" }),
                Button("lock", new PowerAction { Command = "lock" }),
                Button("sleep", new PowerAction { Command = "sleep" })),
        };
    }

    private PanelRunner Runner(bool extras = true)
    {
        var r = new PanelRunner(() => _settings, _opener, _keys, _scripts, () => _foreground, _clock, _logs.Add, _delay.Delay);
        if (extras)
        {
            r.Extras = new PanelExtras(_power, _mic, new MixerService(_audio, () => _settings, _ => { }),
                p =>
                {
                    _pages.Add(p);
                    return Task.CompletedTask;
                },
                t =>
                {
                    _tabs.Add(t);
                    return Task.CompletedTask;
                },
                () =>
                {
                    _panics++;
                    _settings = _settings with { Panic = true };
                    return Task.CompletedTask;
                });
        }

        return r;
    }

    private void Put(string id, ButtonAction action) => _settings = _settings with { Panel = _settings.Panel with
    {
        Pages = [_settings.Panel.Pages[0] with { Buttons = [.. _settings.Panel.Pages[0].Buttons.Where(b => b.Id != id), Button(id, action)] }],
    } };

    private static ButtonPressMsg Press(string id, long pressId = 1) => new(id, pressId);

    private static ushort Vk(string media) => MediaKeys.TryVk(media, out var vk) ? vk : throw new ArgumentException(media);

    [Fact]
    public void 種類は新しい_7_種も引ける()
    {
        var r = Runner();
        Assert.Equal(Operation.ButtonText, r.KindOf("text"));
        Assert.Equal(Operation.ButtonToggle, r.KindOf("toggle"));
        Assert.Equal(Operation.ButtonMulti, r.KindOf("multi"));
        Assert.Equal(Operation.ButtonPage, r.KindOf("page"));
        Assert.Equal(Operation.ButtonAudio, r.KindOf("mic"));
        Assert.Equal(Operation.ButtonApp, r.KindOf("panic"));
        Assert.Equal(Operation.ButtonPower, r.KindOf("lock"));
    }

    [Fact]
    public async Task 文字は_1_文字ずつ打ち_ログに文字を出さない()
    {
        Assert.Equal(new ButtonResultMsg(5, true), await Runner().RunAsync(Press("text", 5), default));

        Assert.Equal(8, _keys.Calls.Count); // 7 文字 + Enter
        Assert.Equal(new InputEvent(InputKind.Unicode, '秘', true), _keys.Calls[0][0]);
        Assert.Equal(new InputEvent(InputKind.Key, 0x0D, true), _keys.Calls[^1][0]);
        Assert.Equal(["button text ok"], _logs);
    }

    [Fact]
    public async Task 文字は打つ間隔を待ち_途中の非常停止で止まる()
    {
        _settings = _settings with { ScanKeyIntervalMs = 3 };
        _delay.Fire();
        _keys.OnSend = () =>
        {
            if (_keys.Calls.Count == 2)
            {
                _settings = _settings with { Panic = true };
            }
        };

        var result = await Runner().RunAsync(Press("text"), default);

        Assert.Equal(Reasons.Panic, result.Reason);
        Assert.Equal(2, _keys.Calls.Count);
        Assert.All(_delay.Asked, t => Assert.Equal(TimeSpan.FromMilliseconds(3), t));
    }

    [Fact]
    public async Task 文字は_1_文字ごとに門番を見直し_途中で前に来た入力を送らないアプリで止まる()
    {
        _keys.OnSend = () =>
        {
            if (_keys.Calls.Count == 3)
            {
                _foreground = "game.exe";
            }
        };

        var result = await Runner().RunAsync(Press("text"), default);

        Assert.Equal(Reasons.BlockedApp, result.Reason);
        Assert.Equal(3, _keys.Calls.Count);
    }

    [Fact]
    public async Task 端末の押下は途中でパネルをオフにすると止まり_試すはパネルのオフでも最後まで動く()
    {
        _delay.Fire();
        _keys.OnSend = () => _settings = _settings with { Features = _settings.Features with { Panel = false } };

        var device = await Runner().RunAsync(Press("multi"), default);
        Assert.Equal(Reasons.Disabled, device.Reason);
        Assert.Single(_keys.Calls);

        var tried = await Runner().TryAsync("multi", default);
        Assert.True(tried.Ok);
        Assert.Single(_opener.Opened);
    }

    [Fact]
    public async Task マルチは端末が切れたら待ち_0_の後のステップも走らせない()
    {
        using var cut = new CancellationTokenSource();
        Put("multi", new MultiAction { Steps = [new() { Action = Mute }, new() { Action = Url }] });
        _keys.OnSend = cut.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().RunAsync(Press("multi"), cut.Token));
        Assert.Empty(_opener.Opened);
    }

    [Fact]
    public async Task マルチはスリープの後のステップを実行しない()
    {
        Put("multi", new MultiAction { Steps = [new() { Action = new PowerAction { Command = "sleep" } }, new() { Action = Mute }] });

        Assert.True((await Runner().RunAsync(Press("multi"), default)).Ok);
        Assert.Equal(["sleep"], _power.Calls);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task キーの動作と読み取りの打ち込みは_後ろで打っている文字と同じ枠で_busy()
    {
        _settings = _settings with { ScanKeyIntervalMs = 3 };
        Put("keys", Keys("ctrl+S"));
        var r = Runner();
        var text = r.RunAsync(Press("text", 1), default); // 打つ間隔の待ちで止まっている
        Assert.False(text.IsCompleted);

        Assert.Equal(Reasons.Busy, (await r.RunAsync(Press("keys", 2), default)).Reason);
        var scan = new ScanService(_keys, new FakeClipboard(), () => _settings, _ => { }, _delay.Delay) { Slot = r.Slot };
        Assert.Equal(Reasons.Busy, (await scan.HandleAsync(new ScanTextMsg(7, "EAN_13", "123"), default)).Reason);

        _delay.Fire();
        Assert.True((await text).Ok);
        Assert.True((await r.RunAsync(Press("keys", 3), default)).Ok);
    }

    [Fact]
    public async Task 文字はキーの動作のオフ_入力を送らないアプリ_長すぎで打たない()
    {
        _foreground = "game.exe";
        Assert.Equal(Reasons.BlockedApp, (await Runner().TryAsync("text", default)).Reason);
        _foreground = "notepad.exe";
        _settings = _settings with { AllowKeyActions = false };
        Assert.Equal(Reasons.Disabled, (await Runner().TryAsync("text", default)).Reason);
        _settings = _settings with { AllowKeyActions = true };
        Put("text", new TextAction { Text = new string('a', 1001) }); // 手で直した設定
        Assert.Equal(Reasons.NotTypable, (await Runner().RunAsync(Press("text"), default)).Reason);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task トグルは_On_の向きで_A_か_B_を実行し_反転は実行器ではしない()
    {
        var r = Runner();
        Assert.True((await r.RunAsync(Press("toggle"), default)).Ok);
        Assert.Equal(Vk("mute"), _keys.Calls.Single()[0].Code);
        Assert.False(((ToggleAction)_settings.Panel.Find("toggle")!.Value.Button.Action).On);

        _settings = _settings with { Panel = _settings.Panel.WithToggle("toggle", true) };
        Assert.True((await r.RunAsync(Press("toggle"), default)).Ok);
        Assert.Equal(0x74, _keys.Calls[^1][0].Code); // F5
        Assert.Equal(["button media ok", "button toggle ok", "button keys ok", "button toggle ok"], _logs);
    }

    [Fact]
    public async Task トグルの側はその種類の門番を通す()
    {
        _settings = _settings with { AllowKeyActions = false, Panel = _settings.Panel.WithToggle("toggle", true) };
        Assert.Equal(Reasons.Disabled, (await Runner().RunAsync(Press("toggle"), default)).Reason);

        _settings = _settings with { AllowKeyActions = true, Panel = _settings.Panel.WithToggle("toggle", false) };
        _foreground = "game.exe";
        Assert.Equal(Reasons.BlockedApp, (await Runner().RunAsync(Press("toggle"), default)).Reason);
        Assert.Empty(_keys.Calls);

        Put("toggle", new ToggleAction { A = new ToggleAction(), B = Mute }); // 手で直した入れ子
        Assert.Equal(Reasons.NotFound, (await Runner().RunAsync(Press("toggle"), default)).Reason);
    }

    [Fact]
    public async Task マルチは順に_1_回ずつ実行し_待ちは最後の後に入れない()
    {
        _delay.Fire();

        Assert.Equal(new ButtonResultMsg(2, true), await Runner().RunAsync(Press("multi", 2), default));

        Assert.Equal(2, _keys.Calls.Count);
        Assert.Equal(Vk("next"), _keys.Calls[1][0].Code);
        Assert.Single(_opener.Opened);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], _delay.Asked.Where(t => t != TimeSpan.FromMilliseconds(30)));
        Assert.Equal("button multi ok", _logs[^1]);
    }

    [Fact]
    public async Task マルチは各ステップの前に門番を見直し_断られたらそこで止める()
    {
        _delay.Fire();
        _keys.OnSend = () => _foreground = "game.exe"; // 最初のキーの後で入力を送らないアプリが前に来た

        var result = await Runner().RunAsync(Press("multi"), default);

        Assert.Equal(Reasons.BlockedApp, result.Reason);
        Assert.Single(_keys.Calls); // メディアのステップは送らない
        Assert.Empty(_opener.Opened);
    }

    [Fact]
    public async Task マルチは失敗したステップで止まり_スクリプトのステップも承認を見る()
    {
        Put("multi", new MultiAction { Steps = [new() { Action = new OpenAction { Kind = "app", Target = @"C:\missing.exe" } }, new() { Action = Mute }] });
        _opener.ExistsResult = false;
        Assert.Equal(Reasons.NotFound, (await Runner().RunAsync(Press("multi"), default)).Reason);
        Assert.Empty(_keys.Calls);

        using var script = new TempScript();
        Put("multi", new MultiAction { Steps = [new() { Action = Mute }, new() { Action = script.Approved() }] });
        Assert.True((await Runner().RunAsync(Press("multi"), default)).Ok);
        Assert.Single(_scripts.Started);

        script.AppendByte(); // 承認の後に中身が変わった
        Assert.Equal(Reasons.NotApproved, (await Runner().RunAsync(Press("multi"), default)).Reason);
        Assert.Single(_scripts.Started);
    }

    [Fact]
    public async Task マルチと文字は同時に_1_本で_2_本目は_busy()
    {
        var r = Runner();
        var first = r.RunAsync(Press("multi", 1), default); // 100 ms の待ちで止まっている(FakeDelay は Fire まで返さない)
        Assert.False(first.IsCompleted);

        Assert.Equal(new ButtonResultMsg(2, false, Reasons.Busy), await r.RunAsync(Press("multi", 2), default));
        Assert.Equal(new ButtonResultMsg(3, false, Reasons.Busy), await r.RunAsync(Press("text", 3), default));

        _delay.Fire();
        Assert.True((await first).Ok);
        Assert.True((await r.RunAsync(Press("text", 4), default)).Ok);
    }

    [Fact]
    public async Task ページは_ShowPage_の口を呼び_無いページは_not_found_口が無ければ_launch_failed()
    {
        Assert.True((await Runner().RunAsync(Press("page"), default)).Ok);
        Assert.Equal(["p1"], _pages);
        Assert.Equal(Reasons.NotFound, (await Runner().RunAsync(Press("page-gone"), default)).Reason);
        Assert.Equal(Reasons.LaunchFailed, (await Runner(extras: false).RunAsync(Press("page"), default)).Reason);
        Assert.Equal(["p1"], _pages);
    }

    [Fact]
    public async Task 音量は今の値から変えて_0_から_100_に丸め_無いアプリは_not_found()
    {
        var r = Runner();
        Assert.True((await r.RunAsync(Press("master-mute"), default)).Ok);
        Assert.True((await r.RunAsync(Press("master-up"), default)).Ok); // 88 + 25 → 100
        Assert.Equal([((float?)null, (bool?)true), (1f, null)], _audio.MasterSets);

        Assert.True((await r.RunAsync(Press("chrome-down"), default)).Ok); // 50 - 20 → 30、同じ exe の全部のセッション
        Assert.Equal([("s1", (float?)0.3f, (bool?)null), ("s2", 0.3f, null)], _audio.SessionSets);

        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("missing-down"), default)).Reason);
        _audio.Snapshot = AudioSnapshot.None;
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("master-mute"), default)).Reason);
        Assert.Equal(Reasons.LaunchFailed, (await Runner(extras: false).RunAsync(Press("master-mute"), default)).Reason);
    }

    [Fact]
    public async Task マイクは消音を切り替え_入力を送らないアプリでも効く()
    {
        _foreground = "game.exe";
        var r = Runner();
        Assert.True((await r.TryAsync("mic", default)).Ok);
        Assert.True((await r.TryAsync("mic", default)).Ok);
        Assert.Equal([true, false], _mic.Sets);

        _mic.Value = null; // 録音デバイスが無い
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("mic"), default)).Reason);
        _mic.Value = false;
        _mic.Result = false;
        Assert.Equal(Reasons.LaunchFailed, (await r.RunAsync(Press("mic"), default)).Reason);
    }

    [Fact]
    public async Task DeskSlate_自身_タブを開き_非常停止を入れ_非常停止の間はタブを断る()
    {
        var r = Runner();
        Assert.True((await r.RunAsync(Press("tab"), default)).Ok);
        Assert.Equal(["mixer"], _tabs);

        Assert.True((await r.TryAsync("panic", default)).Ok);
        Assert.Equal(1, _panics);
        Assert.True((await r.TryAsync("panic", default)).Ok); // 非常停止の間も押せる
        Assert.Equal(2, _panics);
        Assert.Equal(Reasons.Panic, (await r.TryAsync("tab", default)).Reason);
        Assert.Equal(["mixer"], _tabs);
    }

    [Fact]
    public async Task 電源はロックとスリープを呼び_allowPowerActions_を実行の直前に見直す()
    {
        var r = Runner();
        Assert.True((await r.RunAsync(Press("lock"), default)).Ok);
        Assert.True((await r.RunAsync(Press("sleep"), default)).Ok);
        Assert.Equal(["lock", "sleep"], _power.Calls);

        // 戻った直後 5 秒は、眠っている間に届いた押し直しを捨てる。非常停止だけは待たせない
        Assert.Equal(Reasons.Busy, (await r.RunAsync(Press("sleep"), default)).Reason);
        Assert.True((await r.RunAsync(Press("panic"), default)).Ok);
        Assert.Equal(1, _panics);
        _settings = _settings with { Panic = false };
        _clock.UtcNow += TimeSpan.FromSeconds(5);

        _settings = _settings with { AllowPowerActions = false };
        Assert.Equal(Reasons.Disabled, (await r.RunAsync(Press("lock"), default)).Reason);
        _settings = _settings with { AllowPowerActions = true, Panic = true };
        Assert.Equal(Reasons.Panic, (await r.TryAsync("lock", default)).Reason);
        _settings = _settings with { Panic = false };
        _power.Result = false;
        Assert.Equal(Reasons.LaunchFailed, (await r.RunAsync(Press("lock"), default)).Reason);
        Assert.Equal(Reasons.LaunchFailed, (await Runner(extras: false).RunAsync(Press("sleep"), default)).Reason);
        Assert.Equal(["lock", "sleep", "lock"], _power.Calls);
        Assert.Contains("button power disabled", _logs);
    }
}
