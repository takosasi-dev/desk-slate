// 2026-11-26 に足したパネルの動作 7 種とボタンに出す値の、登録の判定(PanelRules)・設定の読み書き・端末へ送る見た目(ToLayout)・承認の戻し・値の作り方(LiveValues)を確かめる。
// 契約 INTERFACES-ACTIONS.md の誤りの符号と安全の決まりが正。OS は呼ばない(偽の音・マイク・値)。
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PanelActionsRulesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-actions-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MultiStep Step(ButtonAction a, int delayMs = 0) => new() { Action = a, DelayMs = delayMs };

    private static readonly MediaAction Mute = new() { Command = "mute" };

    [Fact]
    public void 文字は空と_1000_を超える物を断る()
    {
        Assert.Equal("text_empty", PanelRules.CheckAction(new TextAction()));
        Assert.Equal("text_too_long", PanelRules.CheckAction(new TextAction { Text = new string('a', 1001) }));
        Assert.Equal("text_too_many_keys", PanelRules.CheckAction(new TextAction { Text = new string('\n', 15) + new string('\t', 6) }));
        Assert.Null(PanelRules.CheckAction(new TextAction { Text = "a" + new string('\n', 20) }));
        Assert.Null(PanelRules.CheckAction(new TextAction { Text = new string('a', 1000) }));
    }

    [Fact]
    public void トグルは入れ子を断り_A_B_とその見た目も判定する()
    {
        Assert.Equal("toggle_nested", PanelRules.CheckAction(new ToggleAction { A = new ToggleAction(), B = Mute }));
        Assert.Equal("toggle_nested", PanelRules.CheckAction(new ToggleAction { A = Mute, B = new MultiAction { Steps = [Step(Mute)] } }));
        Assert.Equal("unknown_command", PanelRules.CheckAction(new ToggleAction { A = Mute, B = new MediaAction { Command = "stop" } }));
        Assert.Equal("label_too_long", PanelRules.CheckAction(new ToggleAction { A = Mute, B = Mute, LabelB = new string('あ', 21) }));
        Assert.Equal("bad_color", PanelRules.CheckAction(new ToggleAction { A = Mute, B = Mute, ColorB = "pink" }));
        Assert.Equal("bad_icon", PanelRules.CheckAction(new ToggleAction { A = Mute, B = Mute, IconB = "rocket" }));
        Assert.Null(PanelRules.CheckAction(new ToggleAction { A = Mute, B = new PowerAction(), LabelB = "戻す", ColorB = "red", IconB = "micOff" }));
    }

    [Fact]
    public void マルチは数_入れ子_待ち_各ステップの判定を見る()
    {
        Assert.Equal("multi_empty", PanelRules.CheckAction(new MultiAction()));
        Assert.Equal("multi_too_many", PanelRules.CheckAction(new MultiAction { Steps = Enumerable.Repeat(Step(Mute), 9).ToList() }));
        Assert.Null(PanelRules.CheckAction(new MultiAction { Steps = Enumerable.Repeat(Step(Mute, 5000), 8).ToList() }));
        Assert.Equal("multi_nested", PanelRules.CheckAction(new MultiAction { Steps = [Step(new ToggleAction { A = Mute, B = Mute })] }));
        Assert.Equal("multi_nested", PanelRules.CheckAction(new MultiAction { Steps = [Step(new MultiAction { Steps = [Step(Mute)] })] }));
        Assert.Equal("multi_delay", PanelRules.CheckAction(new MultiAction { Steps = [Step(Mute, -1)] }));
        Assert.Equal("multi_delay", PanelRules.CheckAction(new MultiAction { Steps = [Step(Mute, 5001)] }));
        Assert.Equal("no_steps", PanelRules.CheckAction(new MultiAction { Steps = [Step(Mute), Step(new KeysAction())] }));
        Assert.Equal("bad_extension", PanelRules.CheckAction(new MultiAction { Steps = [Step(new ScriptAction { Path = @"C:\s\a.txt" })] }));
    }

    [Fact]
    public void ページはパネルを渡せば行き先の有無も見る_パネル全体はステップの中も()
    {
        Assert.Equal("page_missing", PanelRules.CheckAction(new PageAction()));
        Assert.Null(PanelRules.CheckAction(new PageAction { PageId = "p9" })); // パネルを渡さなければ形だけ
        var panel = Of(
            Button("go", new PageAction { PageId = "p1" }),
            Button("gone", new PageAction { PageId = "p9" }),
            Button("multi", new MultiAction { Steps = [Step(Mute), Step(new PageAction { PageId = "p9" })] }));

        Assert.Null(PanelRules.CheckAction(new PageAction { PageId = "p1" }, panel));
        Assert.Equal([new PanelIssue("page_missing", "p1", "gone"), new PanelIssue("page_missing", "p1", "multi")], PanelRules.CheckPanel(panel));
    }

    [Theory]
    [InlineData("master", "toggleMute", 0, null)]
    [InlineData("master", "up", 1, null)]
    [InlineData("master", "down", 25, null)]
    [InlineData("chrome.exe", "down", 5, null)]
    [InlineData("mic", "toggleMute", 5, null)]
    [InlineData("mic", "up", 5, "audio_command")]
    [InlineData("master", "louder", 5, "audio_command")]
    [InlineData("master", "up", 0, "audio_step")]
    [InlineData("master", "up", 26, "audio_step")]
    [InlineData("chrome", "up", 5, "audio_target")]
    [InlineData(@"c:\x\chrome.exe", "up", 5, "audio_target")]
    [InlineData("", "toggleMute", 5, "audio_target")]
    public void 音量とマイクの対象_操作_量(string target, string command, int step, string? expect) =>
        Assert.Equal(expect, PanelRules.CheckAction(new AudioAction { Target = target, Command = command, Step = step }));

    [Fact]
    public void DeskSlate_自身と電源の操作()
    {
        Assert.All(DeskHub.FeatureNames, tab => Assert.Null(PanelRules.CheckAction(new AppAction { Command = "openTab", Tab = tab })));
        Assert.Equal("app_tab", PanelRules.CheckAction(new AppAction { Command = "openTab", Tab = "camera" }));
        Assert.Equal("app_tab", PanelRules.CheckAction(new AppAction { Command = "openTab" }));
        Assert.Null(PanelRules.CheckAction(new AppAction { Command = "panic" }));
        Assert.Equal("app_command", PanelRules.CheckAction(new AppAction { Command = "unpanic" }));

        Assert.Null(PanelRules.CheckAction(new PowerAction { Command = "lock" }));
        Assert.Null(PanelRules.CheckAction(new PowerAction { Command = "sleep" }));
        Assert.All(new[] { "shutdown", "restart", "logoff", "hibernate", "" }, c => Assert.Equal("power_command", PanelRules.CheckAction(new PowerAction { Command = c })));
    }

    [Theory]
    [InlineData("clock", null)]
    [InlineData("cpu", null)]
    [InlineData("memory", null)]
    [InlineData("monitor:m-1", null)]
    [InlineData("mute:master", null)]
    [InlineData("mute:mic", null)]
    [InlineData("mute:chrome.exe", null)]
    [InlineData("temp", "live_source")]
    [InlineData("monitor:", "live_source")]
    [InlineData("mute:", "live_source")]
    [InlineData("mute:chrome", "live_source")]
    [InlineData(@"mute:c:\a.exe", "live_source")]
    public void ボタンに出す値の名前(string live, string? expect)
    {
        Assert.Equal(expect, PanelRules.CheckLive(live));
        Assert.Equal(expect, PanelRules.CheckLooks(Button("b", Mute) with { Live = live }));
    }

    [Fact]
    public void 新しい種類は設定に書いて読み直しても同じ_空の_Live_は_null()
    {
        var panel = Of(
            Button("text", new TextAction { Text = "一行目\n二行目" }) with { Live = "clock" },
            Button("toggle", new ToggleAction { A = Mute, B = new MediaAction { Command = "next" }, LabelB = "B", ColorB = "red", On = true }),
            Button("multi", new MultiAction { Steps = [Step(Mute, 300), Step(new KeysAction { Steps = [new KeyStep { Key = "F5" }] })] }),
            Button("page", new PageAction { PageId = "p1" }),
            Button("audio", new AudioAction { Target = "Chrome.exe", Command = "down", Step = 10 }) with { Live = "mute:chrome.exe" },
            Button("app", new AppAction { Command = "openTab", Tab = "mixer" }),
            Button("power", new PowerAction { Command = "sleep" }) with { Live = "" });
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"), new FixedClock());
        store.Save(new Settings { AllowPowerActions = true, Panel = panel }.Normalize());

        var (loaded, broken) = store.Load();

        Assert.Null(broken);
        Assert.True(loaded.AllowPowerActions);
        Assert.Equal("chrome.exe", ((AudioAction)loaded.Panel.Find("audio")!.Value.Button.Action).Target);
        Assert.Null(loaded.Panel.Find("power")!.Value.Button.Live);
        Assert.Equal(SettingsStore.Serialize(new Settings { AllowPowerActions = true, Panel = panel }.Normalize()), SettingsStore.Serialize(loaded));
        Assert.Empty(PanelRules.CheckPanel(loaded.Panel));
    }

    [Fact]
    public void On_のトグルは_B_の見た目で送り_null_の項目は_A_の物()
    {
        var panel = Of(
            Button("t1", new ToggleAction { A = Mute, B = Mute, LabelB = "戻す", ColorB = "red", On = true }, "消音"),
            Button("t2", new ToggleAction { A = Mute, B = Mute, LabelB = "戻す", ColorB = "red", IconB = "micOff" }, "消音"));

        var buttons = panel.ToLayout().Pages[0].Buttons;

        Assert.Equal(new PanelButton("t1", 0, 0, "戻す", "red", "play"), buttons[0]);
        Assert.Equal(new PanelButton("t2", 0, 1, "消音", "blue", "play"), buttons[1]);
        Assert.Equal(new PanelButton("t2", 0, 1, "戻す", "red", "micOff"), panel.WithToggle("t2", true).ToLayout().Pages[0].Buttons[1]);
        Assert.Same(panel.Pages[0].Buttons[0].Action, panel.WithToggle("nothing", true).Pages[0].Buttons[0].Action);
    }

    [Fact]
    public void 読み込みの承認の戻しはトグルとマルチの中のスクリプトも戻す()
    {
        var approved = new ScriptAction { Path = @"C:\s\a.ps1", Sha256 = new string('a', 64), ApprovedAt = "2026-11-26T09:00:00+09:00" };
        var panel = Of(
            Button("t", new ToggleAction { A = approved, B = Mute }),
            Button("m", new MultiAction { Steps = [Step(Mute), Step(approved)] }));

        var cleared = panel.WithoutApprovals();

        Assert.False(((ScriptAction)((ToggleAction)cleared.Find("t")!.Value.Button.Action).A).Approved);
        Assert.False(((ScriptAction)((MultiAction)cleared.Find("m")!.Value.Button.Action).Steps[1].Action).Approved);
    }

    [Fact]
    public void 文字の並び_改行は_Enter_タブは_Tab_r_と制御文字は捨て_サロゲートは_1_回の_Send()
    {
        var steps = TypePlanner.PlanText("a😀\r\nb\t\u0007");

        Assert.Equal(5, steps.Count);
        Assert.Equal([new(InputKind.Unicode, 'a', true), new(InputKind.Unicode, 'a', false)], steps[0]);
        Assert.Equal([new(InputKind.Unicode, 0xD83D, true), new(InputKind.Unicode, 0xDE00, true), new(InputKind.Unicode, 0xD83D, false), new(InputKind.Unicode, 0xDE00, false)], steps[1]);
        Assert.Equal([new(InputKind.Key, 0x0D, true), new(InputKind.Key, 0x0D, false)], steps[2]);
        Assert.Equal([new(InputKind.Key, 0x09, true), new(InputKind.Key, 0x09, false)], steps[4]);
    }
}

public sealed class LiveValuesTests
{
    private static Settings With(params (string Id, string Live)[] lives) => new()
    {
        Panel = Of(lives.Select(l => Button(l.Id, new MediaAction()) with { Live = l.Live }).ToArray()),
    };

    [Fact]
    public void 値は時計_cpu_memory_監視_消音から作り_取れない物は横棒()
    {
        var settings = With(("clock", "clock"), ("cpu", "cpu"), ("mem", "memory"), ("mon", "monitor:m-1"), ("monx", "monitor:nothing"),
            ("master", "mute:master"), ("chrome", "mute:chrome.exe"), ("gone", "mute:gone.exe"), ("mic", "mute:mic")) with
        {
            Monitors = [DashRig.Tcp("m-1", "家のサーバー")],
        };
        using var rig = new DashRig(settings);
        rig.Service.SampleMetrics();
        var audio = new FakeAudio { Snapshot = FakeAudio.Of(FakeAudio.S("s1", "chrome.exe", muted: true)) };
        var mixer = new MixerService(audio, () => settings, _ => { });
        var now = new DateTimeOffset(2026, 11, 26, 0, 41, 0, TimeSpan.Zero);

        var v = LiveValues.Build(settings, now, rig.Service, mixer, new FakeMic { Value = true });

        Assert.Equal(now.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), v["clock"]);
        Assert.Equal("10%", v["cpu"]);
        Assert.Equal("50%", v["mem"]);
        Assert.Equal("—", v["mon"]); // まだ見ていない(unknown)
        Assert.Equal("—", v["monx"]);
        Assert.Equal("ON", v["master"]);
        Assert.Equal("MUTE", v["chrome"]);
        Assert.Equal("—", v["gone"]);
        Assert.Equal("MUTE", v["mic"]);
        Assert.Equal(1, audio.Reads); // ミキサーの値を出すので 1 回読み直した
    }

    [Fact]
    public void 部品が無ければ横棒_Live_が無ければ空でミキサーも読まない()
    {
        var v = LiveValues.Build(With(("cpu", "cpu"), ("mic", "mute:mic"), ("master", "mute:master")), DateTimeOffset.UnixEpoch, null, null, null);
        Assert.All(v.Values, x => Assert.Equal("—", x));

        var audio = new FakeAudio();
        var settings = new Settings { Panel = Of(Button("b", new MediaAction())) };
        Assert.Empty(LiveValues.Build(settings, DateTimeOffset.UnixEpoch, null, new MixerService(audio, () => settings, _ => { }), null));
        Assert.Equal(0, audio.Reads);
    }

    [Fact]
    public async Task ボタンが_cpu_を出す間は機能_ダッシュボード_がオフでも基本の値を取る()
    {
        using var rig = new DashRig(With(("cpu", "cpu")) with { Features = new Features { Dashboard = false } });
        Assert.True(LiveValues.NeedsMetrics(rig.Settings));
        Assert.False(LiveValues.NeedsMetrics(With(("c", "clock"))));
        using var cts = new CancellationTokenSource();
        var run = rig.Service.RunAsync(cts.Token);
        for (var i = 0; i < 200 && rig.Service.LastSample is null; i++)
        {
            await Task.Delay(10);
        }

        await cts.CancelAsync();
        await run;
        Assert.Equal(10, rig.Service.LastSample?.CpuPercent);
    }
}

/// <summary>偽のマイク(消音の状態を覚えるだけ。本物のマイクに触らない)。</summary>
internal sealed class FakeMic : IMicrophone
{
    public bool? Value { get; set; } = false;
    public List<bool> Sets { get; } = [];
    public bool Result { get; set; } = true;

    public bool? Muted => Value;

    public bool SetMuted(bool muted)
    {
        Sets.Add(muted);
        if (Result)
        {
            Value = muted;
        }

        return Result;
    }
}

/// <summary>偽の電源(ロックもスリープもしない。呼ばれた名前を覚える)。</summary>
internal sealed class FakePower : IPowerControl
{
    public List<string> Calls { get; } = [];
    public bool Result { get; set; } = true;

    public bool Lock()
    {
        Calls.Add("lock");
        return Result;
    }

    public bool Sleep()
    {
        Calls.Add("sleep");
        return Result;
    }
}
