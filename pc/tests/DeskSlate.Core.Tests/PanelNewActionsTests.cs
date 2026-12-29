// 2026-12-24 に足した動作(音・タイマーとカウンター・音量を決めた値に・出力先の切り替え・押している間だけマイクを切る・どれか 1 つを実行・フォルダ)の、
// 判定と書き出し、実行(PanelRunner)、押している間(HoldKeys)、ボタンに出す値(LiveValues)、つなぎ(DeskHub)を確かめる。
// 音・マイク・出力先・時計は偽(何も鳴らさず、本物のデバイスに触らない)。SoundBoard と ButtonTimers だけの確かめは SoundBoardTests と ButtonTimersTests。
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class NewActionsRulesTests
{
    private static readonly DeviceRef Speaker = new() { Id = "dev-1", Name = "スピーカー" };

    [Theory]
    [InlineData("master", "set", 0, null)]
    [InlineData("chrome.exe", "set", 100, null)]
    [InlineData("master", "set", null, "audio_level")]
    [InlineData("master", "set", -1, "audio_level")]
    [InlineData("master", "set", 101, "audio_level")]
    [InlineData("mic", "set", 50, "audio_command")]
    [InlineData("mic", "hold", null, null)]
    [InlineData("master", "hold", null, "audio_command")]
    [InlineData("chrome.exe", "hold", null, "audio_command")]
    [InlineData("master", "output", null, "audio_device")]
    [InlineData("master", "dial", null, null)]
    [InlineData("chrome.exe", "dial", null, null)]
    [InlineData("mic", "dial", null, "audio_command")]
    public void 音量を決めた値にする_押している間だけ切る_出力先の判定(string target, string command, int? level, string? expected) =>
        Assert.Equal(expected, PanelRules.CheckAudio(new AudioAction { Target = target, Command = command, Level = level }));

    [Fact]
    public void 出力先は_1_つでも_2_つでもよく_ID_も名前も無い物は選んでいないのと同じ()
    {
        Assert.Null(PanelRules.CheckAudio(new AudioAction { Command = "output", Device = Speaker }));
        Assert.Null(PanelRules.CheckAudio(new AudioAction { Command = "output", Device = Speaker, Device2 = new DeviceRef { Id = "dev-2" } }));
        Assert.Equal("audio_device", PanelRules.CheckAudio((AudioAction)new AudioAction { Command = "output", Device = new DeviceRef() }.Normalize()));
    }

    [Fact]
    public void 新しい項目は使う時だけ書き_読み込みで戻る()
    {
        var plain = PanelFile.Export(Of(Button("a", new AudioAction()), Button("m", new MultiAction { Steps = [new() { Action = new MediaAction() }] })));
        Assert.All(["level", "device", "random", "folder"], name => Assert.DoesNotContain($"\"{name}\"", plain, StringComparison.Ordinal));

        var panel = Of(
            Button("set", new AudioAction { Command = "set", Level = 35 }),
            Button("out", new AudioAction { Command = "output", Device = Speaker }),
            Button("any", new MultiAction { Random = true, Steps = [new() { Action = new MediaAction() }] }));
        var back = PanelFile.Import(PanelFile.Export(panel));
        Assert.Equal(35, ((AudioAction)back.Find("set")!.Value.Button.Action).Level);
        Assert.Equal(Speaker, ((AudioAction)back.Find("out")!.Value.Button.Action).Device);
        Assert.True(((MultiAction)back.Find("any")!.Value.Button.Action).Random);
    }

    [Theory]
    [InlineData("discord.exe", null)]
    [InlineData("", "close_exe")]
    [InlineData("Discord.exe", "close_exe")] // 小文字にするのは Normalize
    [InlineData("discord", "close_exe")]
    [InlineData("applicationframehost.exe", "close_store")]
    [InlineData(@"C:\a\discord.exe", "close_exe")]
    public void 閉じるアプリは_exe_の名前だけ(string exe, string? expected) => Assert.Equal(expected, PanelRules.CheckAction(new CloseAction { Exe = exe }));

    [Fact]
    public void 閉じる動作は読み書きで戻り_大文字は小文字になる()
    {
        var json = PanelFile.Export(Of(Button("c", new CloseAction { Exe = "discord.exe" })));
        Assert.Contains("\"type\": \"close\"", json, StringComparison.Ordinal);
        Assert.Equal(new CloseAction { Exe = "discord.exe" }, PanelFile.Import(json.Replace("discord.exe", "Discord.EXE", StringComparison.Ordinal)).Find("c")!.Value.Button.Action);
    }

    [Fact]
    public void つまみは端末へ_dial_で知らせ_長く押す動作は一緒に使えない()
    {
        var dial = Button("d", new AudioAction { Command = "dial" });
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(Of(dial, Button("m", new AudioAction())).ToLayout()));
        Assert.Contains("\"dial\":true", json, StringComparison.Ordinal);
        Assert.Single(json.Split("\"dial\"")[1..]);

        // 手で直した設定で付いていても、長く押す側は無い物として扱う(なぞる動きと重なる)
        var both = dial with { LongAction = new MediaAction(), LongOnly = true };
        Assert.Equal("long_dial", PanelRules.CheckLong(both));
        Assert.Equal("long_dial", PanelRules.CheckLong(both with { LongOnly = false }));
        Assert.Equal("long_dial", PanelRules.CheckLong(both with { LongAction = null }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("x", new MediaAction()) with { LongAction = dial.Action }));
        Assert.Null(PanelRules.CheckLong(dial));
        Assert.False(both.NeedsLongPress);
        Assert.Null(both.ActionFor(longPress: true));
        Assert.Null(Of(both).ToLayout().Pages[0].Buttons[0].Long);
    }

    [Fact]
    public void どれか_1_つの中のスクリプトも_読み込むと承認が外れる()
    {
        var script = new ScriptAction { Path = @"C:\t\a.ps1", Sha256 = new string('a', 64), ApprovedAt = "2026-12-24T00:00:00+09:00" };
        var panel = Of(Button("any", new MultiAction { Random = true, Steps = [new() { Action = script }] })).WithoutApprovals();
        var any = (MultiAction)panel.Find("any")!.Value.Button.Action;
        Assert.True(any.Random);
        Assert.Equal("", ((ScriptAction)any.Steps[0].Action).Sha256);
    }

    [Fact]
    public void フォルダは端末へ_folder_で知らせ_普通のページには書かない()
    {
        var panel = new Panel { Pages = [Of(Button("b", new MediaAction())).Pages[0], new PanelPageDef { Id = "f", Name = "道具", Folder = true }] };
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(panel.ToLayout()));
        Assert.EndsWith("""{"id":"f","name":"道具","rows":3,"cols":5,"buttons":[],"folder":true}]}""", json, StringComparison.Ordinal);
        Assert.Single(json.Split("\"folder\"")[1..]);
        Assert.True(PanelFile.Import(PanelFile.Export(panel)).Pages[1].Folder);
    }

    [Fact]
    public void 全部がフォルダなら最初の_1_枚を普通のページに戻し_あふれて足したページはフォルダにしない()
    {
        var all = new Panel { Pages = [new() { Id = "a", Folder = true }, new() { Id = "b", Folder = true }] }.Normalize();
        Assert.Equal([false, true], all.Pages.Select(p => p.Folder));

        // 普通のページが 1 枚でもあれば、先頭がフォルダでもそのまま
        Assert.Equal([true, false], new Panel { Pages = [new() { Id = "a", Folder = true }, new() { Id = "b" }] }.Normalize().Pages.Select(p => p.Folder));

        // 5 つのボタンが同じマスにある 2×2 のフォルダ → 1 枚に 4 つまでなので、もう 1 枚できる
        var crowd = Enumerable.Range(0, 5).Select(i => Button("b" + i, new MediaAction()) with { Row = 0, Col = 0 }).ToList();
        var over = new Panel { Pages = [new() { Id = "home" }, new() { Id = "f", Rows = 2, Cols = 2, Folder = true, Buttons = crowd }] }.Normalize();
        Assert.Equal([false, true, false], over.Pages.Select(p => p.Folder));
    }
}

/// <summary>実行器だけ(端末も DeskHub も無し)。</summary>
public sealed class NewActionsRunnerTests : IDisposable
{
    private readonly TempSound _sound = new();
    private readonly FakeSounds _player = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeDelay _delay = new();
    private readonly FixedClock _clock = new();
    private readonly FakeMic _mic = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of(FakeAudio.S("s1", "chrome.exe", 0.5f), FakeAudio.S("s2", "chrome.exe", 0.5f)) };
    private readonly List<string> _logs = [];
    private readonly List<(string Id, int? Add)> _counts = [];
    private readonly FakeFocus _windows = new();
    private readonly SoundBoard _board;
    private readonly ButtonTimers _timers;
    private Settings _settings = new() { AllowKeyActions = true, BlockedApps = ["game.exe"] };
    private string? _foreground = "notepad.exe";

    public NewActionsRunnerTests()
    {
        _board = new SoundBoard(_player, _audio);
        _timers = new ButtonTimers(_clock);
    }

    public void Dispose() => _sound.Dispose();

    private PanelRunner Runner(ButtonAction action, bool extras = true, Func<int, int>? pick = null, FakeOpener? opener = null)
    {
        _settings = _settings with { Panel = Of(Button("b", action)) };
        var r = new PanelRunner(() => _settings, opener ?? new FakeOpener(), _keys, new FakeScripts(), () => _foreground, _clock, _logs.Add, _delay.Delay) { Pick = pick ?? (_ => 0) };
        if (extras)
        {
            r.Extras = new PanelExtras(Mic: _mic, Mixer: new MixerService(_audio, () => _settings, _ => { }), Focus: _windows, Sounds: _board, Timers: _timers, Count: (id, add) =>
            {
                _counts.Add((id, add));
                return Task.CompletedTask;
            });
        }

        return r;
    }

    private static async Task<string?> Run(PanelRunner r, bool longPress = false)
    {
        var result = await r.RunAsync(new ButtonPressMsg("b", 1, longPress ? true : null), default);
        Assert.Equal(result.Ok, result.Reason is null);
        return result.Reason;
    }

    [Fact]
    public async Task 音はボタンの_ID_で鳴らし_もう一度で止まる_ログに場所を書かない()
    {
        var r = Runner(new SoundAction { Path = _sound.Path });
        Assert.Null(await Run(r));
        Assert.NotNull(_board.LeftOf("b"));
        Assert.Null(await Run(r));
        Assert.Null(_board.LeftOf("b"));
        Assert.Equal(["button sound ok", "button sound ok"], _logs);
    }

    [Fact]
    public async Task 音のファイルが無ければ_not_found_口が無ければ_launch_failed()
    {
        Assert.Equal(Reasons.NotFound, await Run(Runner(new SoundAction { Path = _sound.Path + ".wav" })));
        Assert.Equal(Reasons.LaunchFailed, await Run(Runner(new SoundAction { Path = _sound.Path }, extras: false)));
        Assert.Equal(["button sound not_found", "button sound launch_failed"], _logs);
        Assert.Empty(_player.Voices);
    }

    [Fact]
    public async Task 音はゲームが前面でも鳴り_非常停止の間は_試す_でも鳴らない()
    {
        _foreground = "game.exe";
        var r = Runner(new SoundAction { Path = _sound.Path });
        Assert.True((await r.TryAsync("b", default)).Ok);
        _settings = _settings with { Panic = true };
        Assert.Equal(Reasons.Panic, (await r.TryAsync("b", default)).Reason);
        Assert.Single(_player.Voices);
    }

    [Fact]
    public async Task 押してから鳴らすまでの間に_非常停止が入るか端末が切れたら鳴らさない()
    {
        var r = Runner(new SoundAction { Path = _sound.Path });
        _settings = _settings with { Panic = true }; // DeskHub の門番は通った後
        Assert.Equal(Reasons.Panic, await Run(r));
        _settings = _settings with { Panic = false };
        var gone = await r.RunAsync(new ButtonPressMsg("b", 1), new CancellationToken(canceled: true));
        Assert.False(gone.Ok);
        Assert.Empty(_player.Voices);
        Assert.Null(await Run(r));
        Assert.Single(_player.Playing);
    }

    [Theory]
    [InlineData("toggle", 0)] // もう一度押すと止まるだけ
    [InlineData("loop", 0)]
    [InlineData("restart", 1)] // 止めてから、別の 1 つ
    [InlineData("overlap", 2)]
    public async Task どれか_1_つの音は_もう一度押した時も音のボタンと同じ(string mode, int playing)
    {
        var asked = 0;
        SoundAction[] sounds = [new() { Path = _sound.Path, Mode = mode }, new() { Path = _sound.Other("b.wav"), Mode = mode }];
        var r = Runner(new MultiAction { Random = true, Steps = [.. sounds.Select(s => new MultiStep { Action = s })] }, pick: _ =>
        {
            asked++;
            return 0;
        });
        Assert.Null(await Run(r));
        Assert.Null(await Run(r));
        Assert.Equal(playing, _player.Playing.Count());
        Assert.Equal(playing == 0 ? 1 : 2, asked); // 止めるだけの時は、選びもしない(次に押した時に、同じ物が続かない)
        Assert.Equal(["button multi ok", "button multi ok"], _logs.Where(l => l.StartsWith("button multi", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task タイマーは押すと始まり_もう一度で止まり_長く押すと初めに戻る()
    {
        var t = new TimerAction { Seconds = 60 };
        var r = Runner(t);
        Assert.Null(await Run(r));
        _clock.UtcNow += TimeSpan.FromSeconds(10);
        Assert.Equal(("0:50", true), (_timers.Look("b", t).Text, _timers.Look("b", t).Lit));
        Assert.Null(await Run(r)); // 止める
        Assert.False(_timers.Look("b", t).Lit);
        Assert.Null(await Run(r, longPress: true));
        Assert.Equal("1:00", _timers.Look("b", t).Text);
        Assert.Equal(["button timer ok", "button timer ok", "button timer ok"], _logs);
        Assert.Empty(_counts);
    }

    [Fact]
    public async Task 時間になって鳴っている音は_押すと止まる()
    {
        var r = Runner(new TimerAction { Seconds = 60, Sound = _sound.Path });
        Assert.Null(_board.Press("b", new SoundAction { Path = _sound.Path, Mode = "restart" })); // 時間になった時に DeskHub が鳴らした物
        Assert.Null(await Run(r));
        Assert.Null(_board.LeftOf("b"));
    }

    [Fact]
    public async Task カウンターは押すと足す数を_長く押すと_0_を頼む()
    {
        var r = Runner(new TimerAction { Kind = "counter", Step = -3 });
        Assert.Null(await Run(r));
        Assert.Null(await Run(r, longPress: true));
        Assert.Equal([("b", -3), ("b", null)], _counts);
    }

    [Theory]
    [InlineData("nope", 60, true, Reasons.NotFound)]
    [InlineData("countdown", 0, true, Reasons.NotFound)]
    [InlineData("countdown", 60, false, Reasons.LaunchFailed)]
    [InlineData("counter", 60, false, Reasons.LaunchFailed)]
    public async Task おかしいタイマーは_not_found_口が無ければ_launch_failed(string kind, int seconds, bool extras, string expected) =>
        Assert.Equal(expected, await Run(Runner(new TimerAction { Kind = kind, Seconds = seconds }, extras)));

    [Fact]
    public async Task 音量を決めた値にする_全体もアプリも()
    {
        Assert.Null(await Run(Runner(new AudioAction { Command = "set", Level = 35 })));
        Assert.Equal((0.35f, null), _audio.MasterSets.Single());
        Assert.Null(await Run(Runner(new AudioAction { Target = "chrome.exe", Command = "set", Level = 0 })));
        Assert.Equal([("s1", 0f, null), ("s2", 0f, null)], _audio.SessionSets);
        Assert.Equal(Reasons.NotFound, await Run(Runner(new AudioAction { Target = "missing.exe", Command = "set", Level = 10 })));
    }

    [Fact]
    public async Task つまみを軽く押すと_消音を切り替える()
    {
        Assert.Null(await Run(Runner(new AudioAction { Target = "chrome.exe", Command = "dial" })));
        Assert.Equal([("s1", null, true), ("s2", null, true)], _audio.SessionSets);
        Assert.Equal("not_found", await Run(Runner(new AudioAction { Target = "gone.exe", Command = "dial" })));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(null, "not_found")] // 窓が無い
    [InlineData(false, "launch_failed")] // どの窓も受けない(管理者で動いているアプリなど)
    public async Task アプリを閉じる(bool? closed, string? expected)
    {
        _windows.CloseResult = closed;
        Assert.Equal(expected, await Run(Runner(new CloseAction { Exe = "discord.exe" })));
        Assert.Equal(["discord.exe"], _windows.Closed);
        Assert.Empty(_windows.Calls);
        Assert.Equal(["button close " + (expected ?? "ok")], _logs); // アプリの名前は書かない
    }

    [Fact]
    public async Task 閉じる口が無ければ_launch_failed_exe_の名前でなければ窓に触らない()
    {
        Assert.Equal("launch_failed", await Run(Runner(new CloseAction { Exe = "discord.exe" }, extras: false)));
        Assert.Equal("not_found", await Run(Runner(new CloseAction { Exe = @"c:\x\discord.exe" })));
        Assert.Empty(_windows.Closed);
    }

    [Fact]
    public async Task アプリを閉じるのは_ゲームが前面でもでき_非常停止の間はできない()
    {
        _foreground = "game.exe";
        var r = Runner(new CloseAction { Exe = "discord.exe" });
        Assert.True((await r.TryAsync("b", default)).Ok);
        _settings = _settings with { Panic = true };
        Assert.Equal("panic", (await r.TryAsync("b", default)).Reason);
        Assert.Single(_windows.Closed);
    }

    [Fact]
    public async Task 出力先は押すたびに_2_つを行き来し_1_つだけならいつもそこへ()
    {
        _audio.Devices.AddRange([new AudioOutput("dev-1", "スピーカー"), new AudioOutput("dev-2", "ヘッドホン"), new AudioOutput("dev-3", "テレビ")]);
        var (a, b) = (new DeviceRef { Id = "dev-2", Name = "ヘッドホン" }, new DeviceRef { Id = "dev-3" });
        var both = Runner(new AudioAction { Command = "output", Device = a, Device2 = b });
        List<string> seen = [];
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(await Run(both));
            seen.Add(_audio.Snapshot.DeviceId);
        }

        Assert.Equal(["dev-2", "dev-3", "dev-2"], seen); // どちらでもない所からは 1 つ目へ
        Assert.Empty(_audio.MasterSets); // 音量は動かさない

        var one = Runner(new AudioAction { Command = "output", Device = a });
        Assert.Null(await Run(one));
        Assert.Null(await Run(one));
        Assert.Equal("dev-2", _audio.Snapshot.DeviceId);
    }

    [Fact]
    public async Task 出力先がつながっていなければ_not_found_で動かさず_ID_が変わっていれば名前で探す()
    {
        _audio.Devices.AddRange([new AudioOutput("dev-1", "スピーカー"), new AudioOutput("dev-9", "ヘッドホン")]);
        Assert.Equal(Reasons.NotFound, await Run(Runner(new AudioAction { Command = "output", Device = new DeviceRef { Id = "dev-7", Name = "テレビ" } })));
        Assert.Equal("dev-1", _audio.Snapshot.DeviceId);

        Assert.Null(await Run(Runner(new AudioAction { Command = "output", Device = new DeviceRef { Id = "dev-2", Name = "ヘッドホン" } })));
        Assert.Equal("dev-9", _audio.Snapshot.DeviceId);
    }

    [Fact]
    public async Task 片方が抜けている時は_つながっている方へ切り替える()
    {
        _audio.Devices.AddRange([new AudioOutput("dev-1", "スピーカー"), new AudioOutput("dev-2", "ヘッドホン")]);
        var r = Runner(new AudioAction { Command = "output", Device = new DeviceRef { Id = "dev-1" }, Device2 = new DeviceRef { Id = "gone" } });
        Assert.Equal(Reasons.NotFound, await Run(r)); // 今が 1 つ目で、2 つ目は抜けている: 切り替わったふりをしない
        _audio.SetDefault("dev-2");
        Assert.Null(await Run(r));
        Assert.Equal("dev-1", _audio.Snapshot.DeviceId);
    }

    [Fact]
    public async Task 押している間だけマイクを切るボタンへの普通の押下は_切って_120ms_後に戻す()
    {
        _delay.Fire();
        _delay.OnAsk = () => Assert.True(_mic.Value);
        Assert.Null(await Run(Runner(new AudioAction { Target = "mic", Command = "hold" })));
        Assert.Equal([true, false], _mic.Sets);
        Assert.Contains(PanelRunner.TapHold, _delay.Asked);

        _mic.Sets.Clear();
        _mic.Value = true; // 初めから切ってあれば、切ったまま
        Assert.Null(await Run(Runner(new AudioAction { Target = "mic", Command = "hold" })));
        Assert.Empty(_mic.Sets);

        _mic.Value = null; // マイクが無い
        Assert.Equal(Reasons.NotFound, await Run(Runner(new AudioAction { Target = "mic", Command = "hold" })));
        Assert.Equal(Reasons.LaunchFailed, await Run(Runner(new AudioAction { Target = "mic", Command = "hold" }, extras: false)));
    }

    private static MultiAction Any(params ButtonAction[] actions) => new() { Random = true, Steps = actions.Select(a => new MultiStep { Action = a, DelayMs = 500 }).ToList() };

    [Fact]
    public async Task どれか_1_つは_1_つだけ実行し_同じ物を続けて選ばない()
    {
        MediaAction[] three = [new() { Command = "playPause" }, new() { Command = "next" }, new() { Command = "prev" }];
        List<int> asked = [];
        Queue<int> picks = new([1, 1, 0, 1]);
        var r = Runner(Any(three), pick: n =>
        {
            asked.Add(n);
            return picks.Dequeue();
        });

        for (var i = 0; i < 4; i++)
        {
            Assert.Null(await Run(r));
        }

        // 1 番 → (1 番を除いた 2 つの 2 つ目 =)2 番 → 0 番 → (0 番を除いた 2 つの 2 つ目 =)2 番
        Assert.Equal([3, 2, 2, 2], asked);
        Assert.Equal(new[] { 1, 2, 0, 2 }.Select(i => KeyPlanner.Media(three[i])[0].Code), _keys.Calls.Select(c => c[0].Code));
        Assert.Empty(_delay.Asked); // 待ちは使わない
        Assert.Equal("button multi ok", _logs[^1]);
    }

    [Fact]
    public async Task どれか_1_つが_1_つしか無ければ_いつもそれ_空なら_not_found()
    {
        var r = Runner(Any(new MediaAction { Command = "next" }), pick: n => n == 1 ? 0 : throw new InvalidOperationException("選ぶ数が違う"));
        Assert.Null(await Run(r));
        Assert.Null(await Run(r));
        Assert.Equal(2, _keys.Calls.Count);
        Assert.Equal(Reasons.NotFound, await Run(Runner(Any())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 非常停止の間は_自分で門番を見ない動作も_トグルとどれか_1_つの中で実行しない(bool random)
    {
        // 開く・閉じる・音まわり・ページは、中に入っていると RunSideAsync の門番だけが歯止め(ボタンの門番の後に、非常停止が入った時)
        var opener = new FakeOpener();
        foreach (var side in new ButtonAction[] { new OpenAction { Kind = "url", Target = "https://example.com" }, new CloseAction { Exe = "notepad.exe" }, new AudioAction { Target = "mic" }, new PageAction { PageId = "p1" } })
        {
            var r = Runner(random ? Any(side) : new ToggleAction { A = side, B = side }, opener: opener);
            _settings = _settings with { Panic = true };
            Assert.Equal(Reasons.Panic, await Run(r));
            _settings = _settings with { Panic = false };
        }

        Assert.Empty(opener.Opened);
        Assert.Empty(_windows.Closed);
        Assert.Empty(_mic.Sets);
        Assert.Null(await Run(Runner(random ? Any(new CloseAction { Exe = "notepad.exe" }) : new ToggleAction { A = new CloseAction { Exe = "notepad.exe" }, B = new MediaAction() })));
        Assert.Single(_windows.Closed); // 非常停止でなければ動く
    }

    [Fact]
    public async Task どれか_1_つは_選んだ物の種類で門番を見直し_キーは打ち込みの枠を守る()
    {
        var any = Any(Keys("F5"), new SoundAction { Path = _sound.Path });
        _foreground = "game.exe";
        Assert.Equal(Reasons.BlockedApp, await Run(Runner(any, pick: _ => 0)));
        Assert.Empty(_keys.Calls);
        Assert.Null(await Run(Runner(any, pick: _ => 1))); // 音は、ゲームが前面でも鳴る
        Assert.Single(_player.Voices);

        // キーは自分でも門番を見直すので、見直さない物でも確かめる
        Assert.Equal(Reasons.Disabled, await Run(Runner(Any(new PowerAction()))));
        var stopped = Runner(any, pick: _ => 1);
        _settings = _settings with { Panic = true };
        _board.StopAll(); // 非常停止を入れると、DeskHub が止める
        Assert.Equal(Reasons.Panic, await Run(stopped));
        Assert.Single(_player.Voices);
        _settings = _settings with { Panic = false };

        _foreground = "notepad.exe";
        var busy = Runner(any, pick: _ => 0);
        Assert.True(busy.Slot.TryEnter());
        Assert.Equal(Reasons.Busy, await Run(busy));
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task マルチの中の音は_順に実行される()
    {
        var multi = new MultiAction { Steps = [new() { Action = new SoundAction { Path = _sound.Path } }, new() { Action = new MediaAction { Command = "next" } }] };
        Assert.Null(await Run(Runner(multi)));
        Assert.NotNull(_board.LeftOf("b"));
        Assert.Single(_keys.Calls);
    }
}

/// <summary>押している間だけマイクを切る(HoldKeys)。</summary>
public sealed class MicHoldTests
{
    private readonly FakeKeys _keys = new();
    private readonly FakeMic _mic = new();
    private readonly FixedClock _clock = new();
    private readonly List<string> _log = [];
    private readonly TypingSlot _slot = new();
    private Settings _settings = new()
    {
        AllowKeyActions = true,
        BlockedApps = ["game.exe"],
        Panel = Of(Button("mic", new AudioAction { Target = "mic", Command = "hold" }), Button("ptt", Keys("F13") with { Hold = true })),
    };

    private string? _foreground = "notepad.exe";

    private HoldKeys New(bool mic = true) => new(_keys, () => _settings, () => _foreground, _clock, _log.Add, _slot, mic ? _mic : null);

    private static ButtonHoldMsg Hold(long pressId, bool down = true, string id = "mic") => new(id, pressId, down);

    [Fact]
    public void 押すと切り_離すと戻す_打ち込みの枠は取らない()
    {
        var hold = New();
        Assert.Equal(new ButtonResultMsg(1, true), hold.Handle(Hold(1)));
        Assert.Equal([true], _mic.Sets);
        Assert.True(_slot.TryEnter()); // キーと文字は、押している間も打てる
        _slot.Exit();
        Assert.Null(hold.Handle(Hold(1)));
        Assert.Null(hold.Handle(Hold(1, down: false)));
        Assert.Equal([true, false], _mic.Sets);
        Assert.Empty(_keys.Calls);
        Assert.Contains("button hold ok", _log);
    }

    [Fact]
    public void 打ち込みの途中でも切れて_ほかを押している間は_busy()
    {
        var hold = New();
        Assert.True(_slot.TryEnter());
        Assert.True(hold.Handle(Hold(1))!.Ok);
        _slot.Exit();
        Assert.Equal(Reasons.Busy, hold.Handle(Hold(2, id: "ptt"))!.Reason);
        Assert.Empty(_keys.Calls);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("release")]
    [InlineData("disconnect")]
    [InlineData("panic")]
    [InlineData("panel_off")]
    [InlineData("rewrite")]
    public void 指が離れたか分からなくなったら戻す(string why)
    {
        var hold = New();
        hold.Handle(Hold(1));
        switch (why)
        {
            case "timeout":
                _clock.NowUs += 1_000_000;
                hold.Tick();
                break;
            case "release":
                hold.Release();
                break;
            case "disconnect":
                hold.Reset();
                break;
            case "panic":
                _settings = _settings with { Panic = true };
                hold.Recheck();
                break;
            case "panel_off":
                _settings = _settings with { Features = new Features { Panel = false } };
                hold.Recheck();
                break;
            case "rewrite":
                _settings = _settings with { Panel = Of(Button("mic", new AudioAction { Target = "mic" })) };
                hold.Recheck();
                break;
        }

        Assert.Equal([true, false], _mic.Sets);
        Assert.Null(hold.HeldButton);
    }

    [Fact]
    public void キーの動作がオフでも_ゲームが前に来ても切れたまま_キーの方は断る()
    {
        _settings = _settings with { AllowKeyActions = false };
        var hold = New();
        Assert.True(hold.Handle(Hold(1))!.Ok);
        _foreground = "game.exe";
        hold.Recheck();
        Assert.Equal("mic", hold.HeldButton);
        Assert.Equal([true], _mic.Sets);
        hold.Handle(Hold(1, down: false));
        Assert.Equal(Reasons.Disabled, hold.Handle(Hold(2, id: "ptt"))!.Reason);
    }

    [Fact]
    public void 初めから切ってあれば_離しても切ったまま()
    {
        _mic.Value = true;
        var hold = New();
        Assert.True(hold.Handle(Hold(1))!.Ok);
        hold.Handle(Hold(1, down: false));
        Assert.Empty(_mic.Sets);
        Assert.True(_mic.Value);
    }

    [Fact]
    public void マイクが無ければ_not_found_口が無いか切れなければ_launch_failed()
    {
        _mic.Value = null;
        Assert.Equal(Reasons.NotFound, New().Handle(Hold(1))!.Reason);
        Assert.Equal(Reasons.LaunchFailed, New(mic: false).Handle(Hold(1))!.Reason);
        (_mic.Value, _mic.Result) = (false, false);
        var hold = New();
        Assert.Equal(Reasons.LaunchFailed, hold.Handle(Hold(1))!.Reason);
        Assert.Null(hold.HeldButton);
    }
}

/// <summary>ボタンに出す値と点く状態。</summary>
public sealed class NewLiveValuesTests : IDisposable
{
    private readonly TempSound _sound = new();
    private readonly FakeSounds _player = new();
    private readonly FixedClock _clock = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of() };
    private readonly SoundBoard _board;
    private readonly ButtonTimers _timers;

    public NewLiveValuesTests()
    {
        _audio.Devices.AddRange([new AudioOutput("dev-1", "スピーカー (とても長い名前の USB オーディオ)"), new AudioOutput("dev-2", "ヘッドホン")]);
        _board = new SoundBoard(_player, _audio);
        _timers = new ButtonTimers(_clock);
    }

    public void Dispose() => _sound.Dispose();

    private LiveSnapshot Snap(params PanelButtonDef[] buttons)
    {
        var s = new Settings { Panel = Of(buttons), Counters = new Dictionary<string, int> { ["count"] = -7 } };
        return LiveValues.Snapshot(s, _clock.UtcNow, new DeskServices(Mixer: new MixerService(_audio, () => s, _ => { }), Sounds: _board, Timers: _timers));
    }

    [Fact]
    public void タイマーは残り_ストップウォッチは経った時間_カウンターは数()
    {
        TimerAction down = new() { Seconds = 90 }, up = new() { Kind = "stopwatch" }, count = new() { Kind = "counter" };
        PanelButtonDef[] buttons = [Button("down", down), Button("up", up), Button("count", count), Button("zero", count), Button("clock", down) with { Live = "clock" }];
        var still = Snap(buttons);
        Assert.Equal(["1:30", "0:00", "-7", "0", "1:30"], new[] { "down", "up", "count", "zero", "clock" }.Select(id => still.Values[id])); // タイマーの値は、ほかの出す値より先
        Assert.All(still.States.Values, Assert.False);
        Assert.Null(still.Next);

        _timers.Press("down", down, reset: false);
        _clock.UtcNow += TimeSpan.FromMilliseconds(400);
        _timers.Press("up", up, reset: false);
        var run = Snap(buttons);
        Assert.Equal(("1:30", "0:00", true, true), (run.Values["down"], run.Values["up"], run.States["down"], run.States["up"]));
        Assert.Equal(TimeSpan.FromMilliseconds(600), run.Next); // 近い方(減る方が 0.6 秒後に 1:29)
    }

    [Fact]
    public void 走っているタイマーだけ_残りの割合を数でも出す()
    {
        TimerAction down = new() { Seconds = 90 }, up = new() { Kind = "stopwatch" };
        PanelButtonDef[] buttons = [Button("down", down), Button("up", up), Button("count", new TimerAction { Kind = "counter" })];
        Assert.Empty(Snap(buttons).Levels);
        _timers.Press("down", down, reset: false);
        _timers.Press("up", up, reset: false);
        _clock.UtcNow += TimeSpan.FromSeconds(45);
        Assert.Equal(new Dictionary<string, int> { ["down"] = 50 }, Snap(buttons).Levels);
        _clock.UtcNow += TimeSpan.FromSeconds(45);
        Assert.Empty(Snap(buttons).Levels); // 時間になった
    }

    [Fact]
    public void カウンターは_状態を持つ元を選んでも点かない() =>
        Assert.Empty(Snap(Button("count", new TimerAction { Kind = "counter" }) with { Live = "mute:master" }).States);

    [Fact]
    public void 口が無くても_タイマーは長さを_カウンターは数を出す()
    {
        var s = new Settings { Panel = Of(Button("down", new TimerAction { Seconds = 60 })) };
        Assert.Equal("1:00", LiveValues.Snapshot(s, _clock.UtcNow, new DeskServices()).Values["down"]);
    }

    [Fact]
    public void 鳴っている間は点いて残りを出し_くり返しは点くだけ_止まると消える()
    {
        PanelButtonDef[] buttons =
        [
            Button("se", new SoundAction { Path = _sound.Path }), Button("bgm", new SoundAction { Path = _sound.Path, Mode = "loop" }),
            Button("stop", new SoundAction { Command = "stopAll" }), Button("cpu", new SoundAction { Path = _sound.Path }) with { Live = "cpu" },
            Button("mic", new SoundAction { Path = _sound.Path }) with { Live = "mute:mic" },
            Button("many", new MultiAction { Steps = [new() { Action = new MediaAction() }, new() { Action = new SoundAction { Path = _sound.Path } }] }),
            Button("none", new MultiAction { Steps = [new() { Action = new MediaAction() }] }),
        ];
        var still = Snap(buttons);
        Assert.False(still.States["many"]);
        Assert.Equal([false, false, false], new[] { "se", "bgm", "cpu" }.Select(id => still.States[id]));
        Assert.False(still.Values.ContainsKey("se"));

        foreach (var b in buttons)
        {
            if (b.Action is SoundAction { Command: "play" } a)
            {
                Assert.Null(_board.Press(b.Id, a));
            }
        }

        _board.Press("many", new SoundAction { Path = _sound.Path });
        _player.Voices.ForEach(v => v.Left = TimeSpan.FromSeconds(3.2));
        var on = Snap(buttons);
        Assert.Equal(("0:04", true), (on.Values["se"], on.States["se"]));
        Assert.Equal(("0:04", true), (on.Values["many"], on.States["many"])); // まとめての中の音も
        Assert.False(on.States.ContainsKey("none"));
        Assert.True(on.States["bgm"]);
        Assert.False(on.Values.ContainsKey("bgm"));
        Assert.Equal(("—", true), (on.Values["cpu"], on.States["cpu"])); // 出す値を選んであれば、残りは出さず点くだけ
        Assert.False(on.States["mic"]); // 状態を持つ元を選んであれば、そちらが先
        Assert.False(on.States.GetValueOrDefault("stop"));
        Assert.InRange(on.Next!.Value, TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(250)); // 3.2 → 3.0 で字が変わる
    }

    [Fact]
    public void 出力先のボタンは_行き来するなら_2_つ目_1_つだけならそこの間だけ点く()
    {
        DeviceRef a = new() { Id = "dev-1" }, b = new() { Id = "dev-2" };
        PanelButtonDef[] buttons =
        [
            Button("both", new AudioAction { Command = "output", Device = a, Device2 = b }), Button("one", new AudioAction { Command = "output", Device = a }),
            Button("name", new MediaAction()) with { Live = "output" },
        ];
        var first = Snap(buttons);
        Assert.Equal((false, true), (first.States["both"], first.States["one"]));
        Assert.Equal(_audio.Devices[0].Name[..20], first.Values["name"]);
        _audio.SetDefault("dev-2");
        var second = Snap(buttons);
        Assert.Equal((true, false), (second.States["both"], second.States["one"]));
        Assert.Equal("ヘッドホン", second.Values["name"]);

        _audio.Snapshot = AudioSnapshot.None;
        Assert.Equal("—", Snap(buttons).Values["name"]);
    }

    [Fact]
    public void つまみは音量を値と数で出し_消音の間だけ点き_相手がいなければ動かせない印()
    {
        PanelButtonDef[] buttons =
        [
            Button("all", new AudioAction { Command = "dial" }), Button("app", new AudioAction { Target = "chrome.exe", Command = "dial" }) with { Live = "clock" },
            Button("gone", new AudioAction { Target = "gone.exe", Command = "dial" }), Button("plain", new AudioAction()),
        ];
        _audio.Snapshot = FakeAudio.Of(FakeAudio.S("s1", "chrome.exe", 0.42f, muted: true)) with { MasterVolume = 0.8f };
        var on = Snap(buttons);
        Assert.Equal(["80%", "42%", "—"], new[] { "all", "app", "gone" }.Select(id => on.Values[id])); // 自分の値が、出す値(時計)より先
        Assert.Equal([80, 42, -1], new[] { "all", "app", "gone" }.Select(id => on.Levels[id]));
        Assert.Equal([false, true, false], new[] { "all", "app", "gone" }.Select(id => on.States[id]));
        Assert.False(on.Levels.ContainsKey("plain"));

        _audio.Snapshot = AudioSnapshot.None;
        Assert.Equal((-1, "—"), (Snap(buttons).Levels["all"], Snap(buttons).Values["all"]));
    }

    [Fact]
    public void ミキサーは_出すボタンがいくつあっても_1_回だけ読み_無ければ読まない()
    {
        Snap(Button("plain", new AudioAction()), Button("m", new MediaAction()) with { Live = "mute:mic" });
        Assert.Equal(0, _audio.Reads);
        Snap(
            Button("preset", new AudioAction { Command = "preset", Preset = "p1" }), Button("name", new MediaAction()) with { Live = "output" },
            Button("mute", new AudioAction()) with { Live = "mute:master" }, Button("out", new AudioAction { Command = "output", Device = new DeviceRef { Id = "dev-1" } }),
            Button("all", new AudioAction { Command = "dial" }));
        Assert.Equal(1, _audio.Reads);
    }

    [Theory]
    [InlineData("preset")]
    [InlineData("output")]
    [InlineData("dial")]
    [InlineData("balance")]
    public void ミキサーの状態で点くボタンは_1_つだけでも_今の状態を読んでから点ける(string command)
    {
        Snap(Button("b", new AudioAction { Command = command, Preset = "p1", Target = "chrome.exe", Device = new DeviceRef { Id = "dev-1" } }));
        Assert.Equal(1, _audio.Reads);
    }

    [Fact]
    public void トグルの次の側は_今の消音を読み直して決める()
    {
        var x = new DeskServices(Mixer: new MixerService(_audio, () => new Settings(), _ => { }));
        _audio.Snapshot = FakeAudio.Of() with { MasterMuted = false };
        Assert.False(LiveValues.StateOf("mute:master", new Settings(), x));
        _audio.Snapshot = FakeAudio.Of() with { MasterMuted = true }; // Windows の側で消した
        Assert.True(LiveValues.StateOf("mute:master", new Settings(), x));
        Assert.Null(LiveValues.StateOf("clock", new Settings(), x));
    }

    [Fact]
    public void つまみは_ほかで動かした音量に付いていく()
    {
        var s = new Settings { Panel = Of(Button("all", new AudioAction { Command = "dial" }), Button("plain", new MediaAction())) };
        var x = new DeskServices(Mixer: new MixerService(_audio, () => s, _ => { }));
        _audio.Snapshot = FakeAudio.Of() with { MasterVolume = 0.3f };
        Assert.Equal(30, LiveValues.Snapshot(s, _clock.UtcNow, x).Levels["all"]);
        _audio.Snapshot = FakeAudio.Of() with { MasterVolume = 0.6f };
        Assert.Equal(60, LiveValues.Snapshot(s, _clock.UtcNow, x).Levels["all"]);
    }
}

/// <summary>DeskHub のつなぎ: 止める場面、時間になった知らせ、カウンターの保存、すぐ届く値。</summary>
public sealed class DeskHubSoundTimerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hub-sound-").FullName;
    private readonly TempSound _sound = new();
    private readonly FakeSounds _player = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeMic _mic = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly FixedClock _clock = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of(FakeAudio.S("s1", "chrome.exe", 0.5f)) };
    private readonly SoundBoard _board;
    private readonly ButtonTimers _timers;
    private PanelRunner? _runner;
    private string? _foreground = "notepad.exe";
    private Func<Task>? _before; // 押下を実行器へ渡す前に待つ
    private bool _asked;

    /// <summary>押下が実行器に届くのを遅らせる(混んでいる PC のまね)。</summary>
    private sealed class SlowRunner(IActionRunner inner, DeskHubSoundTimerTests test) : IActionRunner
    {
        public Operation? KindOf(string buttonId, bool longPress = false) => inner.KindOf(buttonId, longPress);

        public async Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct)
        {
            if (test._before is { } wait)
            {
                test._asked = true;
                await wait();
            }

            return await inner.RunAsync(press, ct);
        }

        public string? Turn(string buttonId, int steps) => inner.Turn(buttonId, steps);
    }

    public DeskHubSoundTimerTests()
    {
        _board = new SoundBoard(_player, _audio);
        _timers = new ButtonTimers(_clock);
    }

    public void Dispose()
    {
        _sound.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private Settings Base => new()
    {
        AllowKeyActions = true,
        BlockedApps = ["game.exe"],
        Panel = Of(
            Button("se", new SoundAction { Path = _sound.Path, Mode = "loop" }),
            Button("timer", new TimerAction { Seconds = 60, Sound = _sound.Path }, "カップ麺"),
            Button("count", new TimerAction { Kind = "counter", Step = 2 }),
            Button("mic", new AudioAction { Target = "mic", Command = "hold" }),
            Button("dial", new AudioAction { Target = "chrome.exe", Command = "dial" }),
            Button("gone", new AudioAction { Target = "gone.exe", Command = "dial" })),
    };

    private static Frame Dial(string id, int volume) => new((byte)MessageType.DialSet, MessageJson.Serialize(new DialSetMsg(id, volume)));

    private DeskHub Hub(Settings settings)
    {
        var hub = new DeskHub(settings, new SettingsStore(SettingsPath, _clock), new SlowRunner(new LateRunner(() => _runner!), this), new NoRunners(), _keys, _clock, _ => { }, () => _foreground)
        {
            LiveEvery = TimeSpan.FromMinutes(1), // 1 秒ごとの見回りに頼らず届くことを見る
        };
        _runner = new PanelRunner(() => hub.Settings, new FakeOpener(), hub.Keys, new FakeScripts(), () => _foreground, _clock, _ => { })
        {
            Extras = new PanelExtras(Mic: _mic, Sounds: _board, Timers: _timers, Count: hub.CountAsync),
        };
        hub.Attach(new DeskServices(Mixer: new MixerService(_audio, () => hub.Settings, _ => { }), Mic: _mic, Sounds: _board, Timers: _timers, Hold: new HoldKeys(hub.Keys, () => hub.Settings, () => _foreground, _clock, _ => { }, _runner.Slot, _mic)));
        return hub;
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, Encoding.UTF8.GetString(payload.Span)));
        }

        return ValueTask.CompletedTask;
    }

    private List<string> Sent(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).Select(s => s.Json).ToList();
        }
    }

    private (ChannelWriter<Frame> Writer, Task Run) Live(DeskHub hub)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        return (ch.Writer, hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None));
    }

    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 300; i++)
        {
            if (done())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail(what);
    }

    private static Frame Press(string id, long pressId, bool? longPress = null) =>
        new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId, longPress)));

    private async Task Ok(ChannelWriter<Frame> writer, string id, long pressId, bool? longPress = null)
    {
        writer.TryWrite(Press(id, pressId, longPress));
        await Until(() => Sent(MessageType.ButtonResult).Contains($$"""{"pressId":{{pressId}},"ok":true}"""), $"{id} の結果が来ない");
    }

    [Theory]
    [InlineData("panic")]
    [InlineData("panel_off")]
    [InlineData("disconnect")]
    public async Task 鳴っている音は_非常停止_パネルのオフ_切断で止まる(string why)
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "se", 1);
        Assert.False(_player.Voices.Single().Stopped);
        switch (why)
        {
            case "panic":
                await hub.SetPanicAsync(true);
                break;
            case "panel_off":
                await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
                break;
        }

        if (why != "disconnect")
        {
            Assert.True(_player.Voices.Single().Stopped);
        }

        writer.Complete();
        await run;
        Assert.True(_player.Voices.Single().Stopped);
    }

    [Fact]
    public async Task ほかの設定を変えても音は止まらず_走っているタイマーも続く()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "se", 1);
        await Ok(writer, "timer", 2);
        await hub.UpdateAsync(s => s with { PadSpeed = 2 });
        Assert.False(_player.Voices.Single().Stopped);
        Assert.True(_timers.Look("timer", new TimerAction { Seconds = 60 }).Lit);

        // ボタンが消えたら、時間になっても知らせず、鳴っている音は止める(止める物が手元に無くなる)
        await hub.UpdateAsync(s => s with { Panel = Of(Button("se", new MediaAction())) });
        Assert.False(_timers.Look("timer", new TimerAction { Seconds = 60 }).Lit);
        Assert.True(_player.Voices.Single().Stopped);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 時間になったら_TimerDone_を送り_音を鳴らす_非常停止の間は音だけ鳴らさない()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "timer", 1);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await Until(() => Sent(MessageType.TimerDone).Count > 0, "TimerDone が来ない");
        Assert.Equal("""{"buttonId":"timer"}""", Sent(MessageType.TimerDone).Single());
        await Until(() => _player.Voices.Count == 1, "音が鳴らない");
        Assert.False(_player.Voices[0].Request.Loop);

        await Ok(writer, "timer", 2); // 止めて初めに戻す
        Assert.True(_player.Voices[0].Stopped);

        await Ok(writer, "timer", 3);
        await hub.SetPanicAsync(true);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await Until(() => Sent(MessageType.TimerDone).Count == 2, "非常停止の間の知らせが来ない");
        await Task.Delay(100);
        Assert.Single(_player.Voices);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 時間になった知らせより先に止めていたら_音を鳴らし始めない()
    {
        _timers.Finished += id => _timers.Press(id, new TimerAction { Seconds = 60 }, reset: true); // hub より先に呼ばれる
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "timer", 1);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await Until(() => Sent(MessageType.TimerDone).Count == 1, "TimerDone が来ない");
        await Task.Delay(100);
        Assert.Empty(_player.Voices);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task パネルをオフにした後に時間になっても_端末へ知らせない()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "timer", 1);
        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        Assert.Equal(["timer"], _timers.Ringing); // タイマー自身は続いている
        await Task.Delay(100);
        Assert.Empty(Sent(MessageType.TimerDone));
        Assert.Empty(_player.Voices);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 押している間だけのマイクは_知らせが来ない_1_秒の間は切れたままで_過ぎたら戻す()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        writer.TryWrite(new Frame((byte)MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("mic", 1, true))));
        await Until(() => _mic.Value == true, "マイクが切れない");
        await Task.Delay(700); // 見張り(DeskHub の見回り)は何度も回るが、時計は進んでいない
        Assert.True(_mic.Value);
        _clock.NowUs += 1_000_000;
        await Until(() => _mic.Value == false, "マイクが戻らない");
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 点滅の_1_分が終わったら_長い音も止める()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "timer", 1);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await Until(() => _player.Playing.Any(), "音が鳴らない");
        _clock.UtcNow += ButtonTimers.RingFor - TimeSpan.FromSeconds(1);
        _timers.Tick();
        Assert.Single(_player.Playing);
        _clock.UtcNow += TimeSpan.FromSeconds(1); // 帯も点滅も消えた。ここで押すと、止めるのでなく新しく始まってしまう
        _timers.Tick();
        Assert.Empty(_player.Playing);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 終わりの音が開く前に止めたら_後から鳴り出さない()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        using var opened = new ManualResetEventSlim();
        _player.OnOpening = () => opened.Wait(TimeSpan.FromSeconds(30));
        await Ok(writer, "timer", 1);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await Until(() => Sent(MessageType.TimerDone).Count == 1, "TimerDone が来ない");
        await Ok(writer, "timer", 2, longPress: true); // 端末の帯に触れた
        opened.Set();
        await Task.Delay(100);
        Assert.Empty(_player.Playing);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 鳴っている_1_分の間につなぎ直したら_もう一度知らせる()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Ok(writer, "timer", 1);
        writer.Complete();
        await run;
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick(); // 端末が無い間に時間になった
        Assert.Empty(Sent(MessageType.TimerDone));

        (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.TimerDone).Count == 1, "つなぎ直しても知らせが来ない");
        lock (_sent)
        {
            Assert.True(_sent.FindIndex(s => s.Type == MessageType.TimerDone) > _sent.FindLastIndex(s => s.Type == MessageType.PanelLayout)); // 並びより後(先に送ると、知らないボタンとして捨てられる)
        }

        writer.Complete();
        await run;
        _clock.UtcNow += ButtonTimers.RingFor;
        _timers.Tick();
        var before = Sent(MessageType.ButtonLive).Count;
        (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.ButtonLive).Count > before, "値が来ない");
        Assert.Single(Sent(MessageType.TimerDone));
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 機能パネルがオフの間につないだ端末には_鳴っているタイマーも知らせない()
    {
        var hub = Hub(Base);
        _timers.Press("timer", new TimerAction { Seconds = 60 }, reset: false);
        _clock.UtcNow += TimeSpan.FromSeconds(60);
        _timers.Tick();
        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
        var (writer, run) = Live(hub);
        writer.TryWrite(Dial("dial", 1));
        await Until(() => Sent(MessageType.Reject).Count == 1, "つながらない");
        Assert.Empty(Sent(MessageType.TimerDone));
        writer.Complete();
        await run;
    }

    [Theory]
    [InlineData(false)] // 端末が閉じた
    [InlineData(true)] // 回線が切れた
    public async Task 押した音が始まる前に端末が切れたら_後から鳴り出さない(bool cancel)
    {
        var hub = Hub(Base);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _before = () => ready.Task;
        using var cts = new CancellationTokenSource();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, cts.Token);
        ch.Writer.TryWrite(Press("se", 1));
        await Until(() => _asked, "押下が届かない");
        if (cancel)
        {
            await cts.CancelAsync();
        }

        ch.Writer.Complete();
        await Task.Delay(100);
        ready.SetResult();
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
        }

        await Task.Delay(100);
        Assert.Empty(_player.Playing);
    }

    [Fact]
    public async Task つまみを回すと_設定にある相手の音量だけが動き_値と数が端末へ届く()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.ButtonLive).Count == 1, "初めの値が来ない");
        Assert.Contains("\"levels\":{\"dial\":50,\"gone\":-1}", Sent(MessageType.ButtonLive)[0], StringComparison.Ordinal);

        writer.TryWrite(Dial("dial", 73));
        writer.TryWrite(Dial("dial", 250)); // 範囲の外は端まで
        await Until(() => _audio.SessionSets.Count == 2, "音量が動かない");
        Assert.Equal([("s1", 0.73f), ("s1", 1f)], _audio.SessionSets.Select(c => (c.Id, c.Volume!.Value)));
        Assert.All(_audio.SessionSets, c => Assert.Null(c.Muted));
        Assert.Empty(_audio.MasterSets);
        Assert.Equal((RecentKinds.Volume, 2), (hub.Recent.Items[0].Kind, hub.Recent.Items[0].Count));
        Assert.Empty(Sent(MessageType.Reject));
        writer.Complete();
        await run;
    }

    [Theory]
    [InlineData("gone", "not_found")] // 今は鳴っていないアプリ
    [InlineData("count", "unknown_button")] // つまみでないボタン
    [InlineData("set", "unknown_button")] // 相手のある、つまみでない音量のボタン
    [InlineData("nothing", "unknown_button")]
    public async Task つまみの相手がいなければ_Reject_で返し_音量は動かさない(string id, string reason)
    {
        var hub = Hub(Base with { Panel = Of([.. Base.Panel.Pages[0].Buttons, Button("set", new AudioAction { Target = "master", Command = "set", Level = 30 })]) });
        var (writer, run) = Live(hub);
        writer.TryWrite(Dial(id, 10));
        await Until(() => Sent(MessageType.Reject).Count == 1, "Reject が来ない");
        Assert.Equal($$"""{"forType":93,"reason":"{{reason}}"}""", Sent(MessageType.Reject)[0]);
        Assert.Empty(_audio.SessionSets);
        Assert.Empty(_audio.MasterSets);
        writer.TryWrite(Dial(id, 11)); // なぞっている間は続けて来る。同じ断りは 1 秒に 1 回まで
        writer.TryWrite(Dial("dial", 60));
        await Until(() => _audio.SessionSets.Count == 1, "続きが届かない");
        Assert.Single(Sent(MessageType.Reject));
        await Until(() => Sent(MessageType.PanelLayout).Count == (reason == "unknown_button" ? 2 : 1), "並びの送り直しが違う"); // 並びが古い端末には、今の物を送り直す
        writer.Complete();
        await run;
    }

    [Theory]
    [InlineData("panic")]
    [InlineData("disabled")]
    public async Task つまみは_非常停止とパネルのオフの間は動かない(string why)
    {
        var hub = Hub(why == "panic" ? Base with { Panic = true } : Base with { Features = new Features { Panel = false } });
        var (writer, run) = Live(hub);
        writer.TryWrite(Dial("dial", 10));
        await Until(() => Sent(MessageType.Reject).Count == 1, "Reject が来ない");
        Assert.Contains(why, Sent(MessageType.Reject)[0], StringComparison.Ordinal);
        Assert.Empty(_audio.SessionSets);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task カウンターは設定に残り_端末へすぐ届き_並びは送り直さない()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.ButtonLive).Count > 0, "最初の値が来ない");
        await Ok(writer, "count", 1);
        await Until(() => Sent(MessageType.ButtonLive).Any(j => j.Contains("\"count\":\"2\"", StringComparison.Ordinal)), "数が届かない");
        Assert.Equal(2, new SettingsStore(SettingsPath, _clock).Load().Settings.Counters["count"]);
        await Ok(writer, "count", 2, longPress: true);
        Assert.Empty(hub.Settings.Counters); // 0 は書かない
        Assert.Single(Sent(MessageType.PanelLayout));
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 走っているタイマーの字は_変わる時刻に届く()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.ButtonLive).Any(j => j.Contains("\"timer\":\"1:00\"", StringComparison.Ordinal)), "最初の値が来ない");
        await Ok(writer, "timer", 1);
        await Until(() => Sent(MessageType.ButtonLive).Any(j => j.Contains("\"timer\":true", StringComparison.Ordinal)), "点かない");
        _clock.UtcNow += TimeSpan.FromSeconds(1); // 次の見回りは 1 分後だが、字が変わる 1 秒後に起きて見る
        await Until(() => Sent(MessageType.ButtonLive).Any(j => j.Contains("\"timer\":\"0:59\"", StringComparison.Ordinal)), "字が変わらない");
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 消音の切り替えも_すぐ届く()
    {
        var hub = Hub(Base with { Panel = Of(Button("m", new AudioAction { Target = "mic" }) with { Live = "mute:mic" }) });
        var (writer, run) = Live(hub);
        await Until(() => Sent(MessageType.ButtonLive).Count > 0, "最初の値が来ない");
        await Ok(writer, "m", 1);
        await Until(() => Sent(MessageType.ButtonLive).Any(j => j.Contains("\"m\":true", StringComparison.Ordinal)), "点かない");
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 押している間だけマイクを切っている時に_ゲームが前に来ても切れたまま_キーは離す()
    {
        var hub = Hub(Base);
        var (writer, run) = Live(hub);
        writer.TryWrite(new Frame((byte)MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("mic", 1, true))));
        await Until(() => _mic.Value == true, "マイクが切れない");
        _foreground = "game.exe";
        await hub.ForegroundChangedAsync("game.exe");
        Assert.True(_mic.Value);

        writer.Complete(); // 端末が切れたら戻す
        await run;
        Assert.False(_mic.Value);
    }
}
