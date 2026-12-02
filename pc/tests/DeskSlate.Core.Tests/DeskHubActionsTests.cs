// DeskHub と PanelRunner をつないで、2026-11-26 の動作の枠を確かめる: トグルの反転と保存と PanelLayout、非常停止の間の panic のボタン、
// ShowPage(force)・ShowTab、長い動作(マルチ)の間も受け取りを止めないこと、ButtonLive(つないだ直後は全部・変わった物だけ・外した物は "")。
// 実行器の下の口は偽。送った枠は送り口の偽で受ける。
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubActionsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hub-actions-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeDelay _delay = new();
    private readonly FakeMic _mic = new();
    private readonly FakeScripts _scripts = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private PanelRunner? _runner;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private static Panel Sample() => new()
    {
        Pages =
        [
            Of(
                Button("toggle", new ToggleAction { A = new MediaAction { Command = "mute" }, B = new KeysAction { Steps = [new KeyStep { Key = "F5" }] }, LabelB = "戻す", ColorB = "red" }, "消音"),
                Button("page", new PageAction { PageId = "p2" }),
                Button("tab", new AppAction { Command = "openTab", Tab = "dashboard" }),
                Button("panic", new AppAction { Command = "panic" }),
                Button("multi", new MultiAction { Steps = [new() { Action = new MediaAction { Command = "next" }, DelayMs = 1000 }, new() { Action = new MediaAction { Command = "next" } }] }),
                Button("clock", new MediaAction()) with { Live = "clock" },
                Button("mic", new AudioAction { Target = "mic", Command = "toggleMute" }) with { Live = "mute:mic" }).Pages[0],
            new PanelPageDef { Id = "p2", Name = "二", Buttons = [Button("f5", Keys("F5"))] },
        ],
    };

    private DeskHub Hub(Settings settings)
    {
        var hub = new DeskHub(settings, new SettingsStore(SettingsPath, _clock), new LateRunner(() => _runner!), new NoRunners(), _keys, _clock, _ => { }, () => "notepad.exe");
        _runner = new PanelRunner(() => hub.Settings, new FakeOpener(), hub.Keys, _scripts,() => "notepad.exe", _clock, _ => { }, _delay.Delay)
        {
            Extras = new PanelExtras(Mic: _mic, ShowPage: hub.ShowPageAsync, ShowTab: hub.ShowTabAsync, Panic: () => hub.SetPanicAsync(true)),
        };
        hub.Attach(new DeskServices(Mic: _mic));
        return hub;
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, System.Text.Encoding.UTF8.GetString(payload.Span)));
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

    private static Frame Press(string id, long pressId) => new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId)));

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;

    private async Task<T> WaitFor<T>(MessageType type, Func<T, bool> match, int timeoutMs = 3000)
    {
        for (var i = 0; i < timeoutMs / 10; i++)
        {
            if (Sent(type).Select(Read<T>).FirstOrDefault(match) is { } hit)
            {
                return hit;
            }

            await Task.Delay(10);
        }

        throw new Xunit.Sdk.XunitException($"{type} が来ない");
    }

    private Task<ButtonResultMsg> Result(long pressId) => WaitFor<ButtonResultMsg>(MessageType.ButtonResult, r => r.PressId == pressId);

    [Fact]
    public async Task トグルは成功したら_On_を反転して保存し_B_の見た目で並びを送り直す()
    {
        var hub = Hub(new Settings { AllowKeyActions = true, Panel = Sample() });
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("toggle", 1));
        Assert.True((await Result(1)).Ok);
        Assert.True(((ToggleAction)hub.Settings.Panel.Find("toggle")!.Value.Button.Action).On);
        Assert.True(((ToggleAction)new SettingsStore(SettingsPath, _clock).Load().Settings.Panel.Find("toggle")!.Value.Button.Action).On);
        var layouts = Sent(MessageType.PanelLayout);
        Assert.Equal(2, layouts.Count);
        Assert.Equal(new PanelButton("toggle", 0, 0, "戻す", "red", "play"), Read<PanelLayoutMsg>(layouts[1]).Pages[0].Buttons[0]);

        writer.TryWrite(Press("toggle", 2)); // B(F5)を実行して戻す
        Assert.True((await Result(2)).Ok);
        Assert.False(((ToggleAction)hub.Settings.Panel.Find("toggle")!.Value.Button.Action).On);
        Assert.Equal(0x74, _keys.Calls[^1][0].Code);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 同じトグルの_2_回目は反転を保存するまで_busy()
    {
        using var script = new TempScript();
        var panel = Of(Button("toggle", new ToggleAction { A = script.Approved(), B = new MediaAction(), LabelB = "B" }));
        var hub = Hub(new Settings { AllowScriptActions = true, Panel = panel });
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("toggle", 1)); // A のスクリプトは終わらない
        writer.TryWrite(Press("toggle", 2));
        Assert.Equal(Reasons.Busy, (await Result(2)).Reason);

        _scripts.Processes.Single().Exit.SetResult(0);
        Assert.True((await Result(1)).Ok);
        Assert.Single(_scripts.Started);
        Assert.True(((ToggleAction)hub.Settings.Panel.Find("toggle")!.Value.Button.Action).On);
        Assert.Equal(2, Sent(MessageType.PanelLayout).Count); // つないだ直後と反転の 1 回だけ

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task トグルの側が断られたら反転しない()
    {
        var hub = Hub(new Settings { AllowKeyActions = false, Panel = Sample() });
        await hub.UpdateAsync(s => s with { Panel = s.Panel.WithToggle("toggle", true) }); // 次は B(キー。オフ)
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("toggle", 1));
        Assert.Equal(Reasons.Disabled, (await Result(1)).Reason);
        Assert.True(((ToggleAction)hub.Settings.Panel.Find("toggle")!.Value.Button.Action).On);
        Assert.Single(Sent(MessageType.PanelLayout));

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 非常停止の間も_panic_のボタンは通り_タブと知らないボタンは_panic()
    {
        var hub = Hub(new Settings { Panic = true, Panel = Sample() });
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("panic", 1));
        writer.TryWrite(Press("tab", 2));
        writer.TryWrite(Press("gone", 3));
        writer.TryWrite(Press("toggle", 4));

        Assert.True((await Result(1)).Ok);
        Assert.Equal(Reasons.Panic, (await Result(2)).Reason);
        Assert.Equal(Reasons.Panic, (await Result(3)).Reason);
        Assert.Equal(Reasons.Panic, (await Result(4)).Reason);
        Assert.Empty(Sent(MessageType.ShowTab));

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task panic_のボタンは非常停止を入れて_Notice_を送る_ページとタブは_force_の_ShowPage_と_ShowTab()
    {
        var hub = Hub(new Settings { Panel = Sample() });
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("page", 1));
        Assert.True((await Result(1)).Ok);
        Assert.Equal("""{"pageId":"p2","force":true}""", Sent(MessageType.ShowPage).Single());

        writer.TryWrite(Press("tab", 2));
        Assert.True((await Result(2)).Ok);
        Assert.Equal("""{"tab":"dashboard"}""", Sent(MessageType.ShowTab).Single());

        writer.TryWrite(Press("panic", 3));
        Assert.True((await Result(3)).Ok);
        Assert.True(hub.Settings.Panic);
        Assert.Single(Sent(MessageType.Notice));

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task マルチの待ちの間も受け取りを止めず_途中の非常停止で次のステップを止める()
    {
        var hub = Hub(new Settings { Panel = Sample() });
        var (writer, run) = Live(hub);

        writer.TryWrite(Press("multi", 1)); // 1 つ目の後の 1000 ms で止まっている
        writer.TryWrite(Press("panic", 2));
        Assert.True((await Result(2)).Ok);
        Assert.DoesNotContain(Sent(MessageType.ButtonResult).Select(Read<ButtonResultMsg>), r => r.PressId == 1);

        _delay.Fire();
        Assert.Equal(Reasons.Panic, (await Result(1)).Reason);
        Assert.Single(_keys.Calls);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task ButtonLive_はつないだ直後に全部_その後は変わった物だけ_外した物は空の文字()
    {
        var hub = Hub(new Settings { Panel = Sample() });
        var (writer, run) = Live(hub);

        var first = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, _ => true);
        Assert.Equal(["clock", "mic"], first.Values.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("ON", first.Values["mic"]);
        Assert.Equal(_clock.UtcNow.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), first.Values["clock"]);

        _mic.Value = true;
        var second = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, m => m.Values.ContainsKey("mic") && m.Values["mic"] == "MUTE");
        Assert.Equal(["mic"], second.Values.Keys);

        await hub.UpdateAsync(s => s with
        {
            Panel = s.Panel with { Pages = [s.Panel.Pages[0] with { Buttons = s.Panel.Pages[0].Buttons.Select(b => b.Id == "clock" ? b with { Live = null } : b).ToList() }, s.Panel.Pages[1]] },
        });
        var third = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, m => m.Values.TryGetValue("clock", out var v) && v.Length == 0);
        Assert.Equal(new Dictionary<string, string> { ["clock"] = "" }, third.Values);
        Assert.Equal(3, Sent(MessageType.ButtonLive).Count);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 機能_パネル_がオフの間は_ButtonLive_を送らず_オンに戻すと全部送る()
    {
        var hub = Hub(new Settings { Features = new Features { Panel = false }, Panel = Sample() });
        var (writer, run) = Live(hub);
        await Task.Delay(300);
        Assert.Empty(Sent(MessageType.ButtonLive));

        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = true } });
        var all = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, _ => true);
        Assert.Equal(2, all.Values.Count);

        writer.Complete();
        await run;
    }
}
