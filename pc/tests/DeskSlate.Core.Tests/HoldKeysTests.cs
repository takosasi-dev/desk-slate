// 押している間だけ押すキー(docs/protocol.md の ButtonHold): 判定(hold_steps・hold_nested)、書き出しと読み込み、端末へ送る並びの hold、
// ButtonHold(0x57)の押す・延ばす・離す・1 秒の見張り・すぐ離す場面・断り、hold のボタンへの ButtonPress(押して 120 ms 後に離す)。
// 注入の口・時計・待ちは偽。送った枠は送り口の偽で受ける。
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class HoldKeysRulesTests
{
    private static KeysAction Hold(params string[] combos) => Keys(combos) with { Hold = true };

    [Fact]
    public void hold_はステップがちょうど_1_つ_でなければ_hold_steps()
    {
        Assert.Equal("hold_steps", PanelRules.CheckKeys(Hold()));
        Assert.Equal("hold_steps", PanelRules.CheckKeys(Hold("F13", "F14")));
        Assert.Null(PanelRules.CheckKeys(Hold("Ctrl+F13")));
        Assert.Null(PanelRules.CheckKeys(Keys("F13", "F14"))); // hold でなければ今までどおり
        Assert.Equal("unknown_key", PanelRules.CheckKeys(Hold("Nope")));
    }

    [Fact]
    public void hold_はトグルの_A_B_とマルチのステップに入れられない_hold_nested()
    {
        Assert.Equal("hold_nested", PanelRules.CheckToggle(new ToggleAction { A = Hold("F13"), B = new MediaAction() }));
        Assert.Equal("hold_nested", PanelRules.CheckToggle(new ToggleAction { A = new MediaAction(), B = Hold("F13") }));
        Assert.Equal("hold_nested", PanelRules.CheckMulti(new MultiAction { Steps = [new() { Action = new MediaAction() }, new() { Action = Hold("F13") }] }));
        Assert.Null(PanelRules.CheckToggle(new ToggleAction { A = Keys("F13"), B = new MediaAction() }));

        var panel = Of(Button("t", new ToggleAction { A = Hold("F13"), B = new MediaAction() }), Button("h", Hold("F13", "F14")));
        Assert.Equal([new PanelIssue("hold_nested", "p1", "t"), new PanelIssue("hold_steps", "p1", "h")], PanelRules.CheckPanel(panel));
    }

    [Fact]
    public void 書き出しは_hold_が偽なら項目を書かず_真なら_type_の次に書き_読み込みで戻る()
    {
        var plain = PanelFile.Export(Of(Button("k", Keys("F5"))));
        Assert.DoesNotContain("hold", plain, StringComparison.Ordinal);

        var json = PanelFile.Export(Of(Button("h", Hold("Ctrl+F13"))));
        var action = json[json.IndexOf("\"action\"", StringComparison.Ordinal)..];
        Assert.True(action.IndexOf("\"type\": \"keys\"", StringComparison.Ordinal) < action.IndexOf("\"hold\": true", StringComparison.Ordinal)
            && action.IndexOf("\"hold\": true", StringComparison.Ordinal) < action.IndexOf("\"steps\"", StringComparison.Ordinal), action);

        Assert.True(Assert.IsType<KeysAction>(PanelFile.Import(json).Find("h")!.Value.Button.Action).Hold);
        Assert.False(Assert.IsType<KeysAction>(PanelFile.Import(plain).Find("k")!.Value.Button.Action).Hold); // 項目の無い古いファイルは偽
    }

    [Fact]
    public void 端末へ送る並びは_hold_が真の時だけ_icon_の後に書く()
    {
        var layout = Encoding.UTF8.GetString(MessageJson.Serialize(Of(Button("h", Hold("F13"), "押して話す"), Button("k", Keys("F13"))).ToLayout()));
        Assert.Contains("""{"id":"h","row":0,"col":0,"label":"押して話す","color":"blue","icon":"play","hold":true}""", layout, StringComparison.Ordinal);
        Assert.Contains("""{"id":"k","row":0,"col":1,"label":"ボタン","color":"blue","icon":"play"}""", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("F13", layout, StringComparison.Ordinal); // キーの中身は載せない
    }

    [Fact]
    public void ButtonHold_の_JSON_は_buttonId_pressId_down()
    {
        Assert.Equal("""{"buttonId":"b1","pressId":7,"down":true}""", Encoding.UTF8.GetString(MessageJson.Serialize(new ButtonHoldMsg("b1", 7, true))));
        Assert.Equal(new ButtonHoldMsg("b1", 7, false), MessageJson.Deserialize<ButtonHoldMsg>("""{"buttonId":"b1","pressId":7,"down":false}"""u8));
        Assert.Throws<JsonException>(() => MessageJson.Deserialize<ButtonHoldMsg>("""{"buttonId":"b1","pressId":7}"""u8));
    }
}

public sealed class HoldKeysTests : IDisposable
{
    private static readonly InputEvent[] Down = [new(InputKind.Key, 0x11, true), new(InputKind.Key, 0x7C, true)]; // Ctrl → F13
    private static readonly InputEvent[] Up = [new(InputKind.Key, 0x7C, false), new(InputKind.Key, 0x11, false)];   // F13 → Ctrl

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hold-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly List<string> _log = [];
    private readonly List<TimeSpan> _waits = [];
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private string? _foreground = "notepad.exe";
    private PanelRunner? _runner;
    private long _sync = 1000;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Panel Sample() => Of(
        Button("ptt", Keys("Ctrl+F13") with { Hold = true }, "押して話す"),
        Button("ptt2", Keys("F14") with { Hold = true }),
        Button("f5", Keys("F5")),
        Button("text", new TextAction { Text = "ab" }),
        Button("media", new MediaAction { Command = "next" }));

    private static Settings Base => new() { AllowKeyActions = true, BlockedApps = ["game.exe"], Panel = Sample() };

    private (DeskHub Hub, HoldKeys Hold) Make(Settings settings)
    {
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), new NoRunners(), _keys, _clock,
            Log, () => _foreground);
        _runner = new PanelRunner(() => hub.Settings, new FakeOpener(), hub.Keys, new FakeScripts(), () => _foreground, _clock, Log, Wait);
        var hold = new HoldKeys(hub.Keys, () => hub.Settings, () => _foreground, _clock, Log, _runner.Slot);
        hub.Attach(new DeskServices(Hold: hold));
        return (hub, hold);
    }

    private void Log(string line)
    {
        lock (_log)
        {
            _log.Add(line);
        }
    }

    private Task Wait(TimeSpan t, CancellationToken ct)
    {
        lock (_waits)
        {
            _waits.Add(t);
        }

        return Task.CompletedTask;
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, Encoding.UTF8.GetString(payload.Span)));
        }

        return ValueTask.CompletedTask;
    }

    private List<ButtonResultMsg> Results()
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == MessageType.ButtonResult).Select(s => JsonSerializer.Deserialize<ButtonResultMsg>(s.Json, JsonSerializerOptions.Web)!).ToList();
        }
    }

    private List<IReadOnlyList<InputEvent>> Calls()
    {
        lock (_keys.Calls)
        {
            return [.. _keys.Calls];
        }
    }

    private (ChannelWriter<Frame> Writer, Task Run) Live(DeskHub hub)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        return (ch.Writer, hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None));
    }

    private static Frame HoldFrame(string id, long pressId, bool down) => new((byte)MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg(id, pressId, down)));

    private static Frame Press(string id, long pressId) => new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId)));

    /// <summary>枠を送ってから、知らないボタンの押下の結果を待つ(枠は届いた順に扱うので、前の枠は全部済んでいる)。</summary>
    private async Task Send(ChannelWriter<Frame> writer, params Frame[] frames)
    {
        foreach (var f in frames)
        {
            writer.TryWrite(f);
        }

        var id = ++_sync;
        writer.TryWrite(Press("sync", id));
        for (var i = 0; i < 300 && Results().All(r => r.PressId != id); i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains(Results(), r => r.PressId == id);
    }

    private ButtonResultMsg? ResultOf(long pressId) => Results().SingleOrDefault(r => r.PressId == pressId);

    [Fact]
    public async Task 押す_延ばす_離すで注入は押す_1_回と離す_1_回_結果は最初の_1_回だけ()
    {
        var (hub, hold) = Make(Base);
        var (writer, run) = Live(hub);

        await Send(writer, HoldFrame("ptt", 7, true), HoldFrame("ptt", 7, true), HoldFrame("ptt", 7, true));
        Assert.Equal(new ButtonResultMsg(7, true), ResultOf(7));
        Assert.Equal([Down], Calls());
        Assert.Equal("ptt", hold.HeldButton);

        await Send(writer, HoldFrame("ptt", 7, false), HoldFrame("ptt", 7, false), HoldFrame("ptt", 7, true));
        Assert.Equal([Down, Up], Calls()); // 2 回目の離すと、離した後の送り直しでは何もしない
        Assert.Null(hold.HeldButton);
        Assert.Single(Results(), r => r.PressId == 7);
        Assert.Single(_log, l => l.StartsWith("button hold", StringComparison.Ordinal));
        Assert.Contains("button hold ok", _log);

        await Send(writer, Press("f5", 8)); // 枠を返したので、キーの動作がまた動く
        Assert.True(ResultOf(8)!.Ok);

        writer.Complete();
        await run;
    }

    [Fact]
    public void 押したまま_1_秒来なければ離し_その押下の送り直しでは押し直さない()
    {
        var (_, hold) = Make(Base);
        Assert.True(hold.Handle(new("ptt", 7, true))!.Ok);
        _clock.NowUs += 999_999;
        hold.Tick();
        Assert.Null(hold.Handle(new("ptt", 7, true))); // 延ばす
        _clock.NowUs += 999_999;
        hold.Tick();
        Assert.Equal([Down], Calls());

        _clock.NowUs += 1;
        hold.Tick();
        Assert.Equal([Down, Up], Calls());
        Assert.Contains("button hold released (timeout)", _log);
        Assert.Null(hold.HeldButton);

        Assert.Null(hold.Handle(new("ptt", 7, true))); // 遅れて届いた送り直し
        Assert.Equal(2, Calls().Count);
        Assert.True(hold.Handle(new("ptt", 8, true))!.Ok); // 押し直しは新しい pressId
    }

    [Fact]
    public async Task 断る時は何も押さない()
    {
        var (hub, _) = Make(Base with { AllowKeyActions = false });
        var (writer, run) = Live(hub);

        await Send(writer, HoldFrame("ptt", 1, true));
        await hub.UpdateAsync(s => s with { AllowKeyActions = true, Features = s.Features with { Panel = false } });
        await Send(writer, HoldFrame("ptt", 2, true));
        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = true }, Panic = true });
        await Send(writer, HoldFrame("ptt", 3, true));
        await hub.UpdateAsync(s => s with { Panic = false });
        _foreground = "game.exe";
        await Send(writer, HoldFrame("ptt", 4, true));
        _foreground = null; // 前面が分からない
        await Send(writer, HoldFrame("ptt", 5, true));

        Assert.Equal(
            [Reasons.Disabled, Reasons.Disabled, Reasons.Panic, Reasons.BlockedApp, Reasons.BlockedApp],
            Enumerable.Range(1, 5).Select(i => ResultOf(i)!.Reason));
        Assert.Empty(Calls());
        Assert.Contains("button hold disabled", _log);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 打ち込みの途中と_手で直した読めないキーは_押さずに断る()
    {
        var (hub, hold) = Make(Base with { Panel = Of(Button("ptt", Keys("Ctrl+F13") with { Hold = true }), Button("bad", Keys("Nope") with { Hold = true })) });
        var (writer, run) = Live(hub);
        Assert.True(_runner!.Slot.TryEnter()); // ほかのボタンが打っている途中
        await Send(writer, HoldFrame("ptt", 1, true), HoldFrame("bad", 2, true));
        Assert.Equal((Reasons.Busy, Reasons.UnknownKey), (ResultOf(1)!.Reason, ResultOf(2)!.Reason));
        Assert.Null(hold.HeldButton);
        Assert.Empty(Calls());
        _runner.Slot.Exit();
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task hold_でないボタンへの_ButtonHold_は_unknown_button_で何も実行しない()
    {
        var (hub, _) = Make(Base);
        var (writer, run) = Live(hub);

        await Send(writer, HoldFrame("f5", 1, true), HoldFrame("nope", 2, true), HoldFrame("f5", 3, false));
        Assert.Equal(new ButtonResultMsg(1, false, Reasons.UnknownButton), ResultOf(1));
        Assert.Equal(new ButtonResultMsg(2, false, Reasons.UnknownButton), ResultOf(2));
        Assert.Null(ResultOf(3)); // down=false には何も返さない
        Assert.Empty(Calls());

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 押している間は別の_hold_と_キー_文字の押下が_busy_で_メディアは動く()
    {
        var (hub, _) = Make(Base);
        var (writer, run) = Live(hub);

        await Send(writer, HoldFrame("ptt", 1, true), HoldFrame("ptt2", 2, true), HoldFrame("ptt", 1, true), Press("f5", 3), Press("text", 4), Press("ptt", 5), Press("media", 6));
        Assert.True(ResultOf(1)!.Ok);
        Assert.Equal([Reasons.Busy, Reasons.Busy, Reasons.Busy, Reasons.Busy], new long[] { 2, 3, 4, 5 }.Select(i => ResultOf(i)!.Reason));
        Assert.True(ResultOf(6)!.Ok);
        Assert.Equal(2, Calls().Count); // 押す と メディア

        await Send(writer, HoldFrame("ptt", 1, false), HoldFrame("ptt2", 7, true), HoldFrame("ptt2", 7, false));
        Assert.True(ResultOf(7)!.Ok);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task hold_のボタンへの_ButtonPress_と_試すは押して_120ms_後に離す()
    {
        var (hub, _) = Make(Base);
        var (writer, run) = Live(hub);

        await Send(writer, Press("ptt", 1));
        Assert.Equal(new ButtonResultMsg(1, true), ResultOf(1));
        Assert.Equal([Down, Up], Calls());
        Assert.Contains(PanelRunner.TapHold, _waits);
        Assert.Equal(TimeSpan.FromMilliseconds(120), PanelRunner.TapHold);

        Assert.True((await _runner!.TryAsync("ptt", CancellationToken.None)).Ok);
        Assert.Equal([Down, Up, Down, Up], Calls());

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task パネルの他の所の書き換えでは離さない()
    {
        // 押している間に押したトグルの反転の保存などで、押して話すが切れないように(押しているボタン自身が変わった時だけ離す)
        var (hub, hold) = Make(Base);
        var (writer, run) = Live(hub);
        await Send(writer, HoldFrame("ptt", 1, true));
        await hub.UpdateAsync(s => s with { Panel = s.Panel with { Pages = [s.Panel.Pages[0] with { Name = "書き換え" }] } });
        Assert.Equal([Down], Calls());
        Assert.Equal("ptt", hold.HeldButton);
        await Send(writer, HoldFrame("ptt", 1, false));
        Assert.Equal([Down, Up], Calls());
        writer.Complete();
        await run;
    }

    public static TheoryData<string> Releases => ["panic", "blocked_app", "disconnect", "keys_off", "panel_off", "panel_rewrite", "other_key", "other_mods"];

    [Theory]
    [MemberData(nameof(Releases))]
    public async Task すぐ離す場面で離し_押したままの覚えも枠も残らない(string why)
    {
        var (hub, hold) = Make(Base);
        var (writer, run) = Live(hub);
        await Send(writer, HoldFrame("ptt", 1, true));
        Assert.Equal([Down], Calls());

        switch (why)
        {
            case "panic":
                await hub.SetPanicAsync(true);
                break;
            case "blocked_app":
                _foreground = "game.exe";
                await hub.ForegroundChangedAsync("game.exe");
                break;
            case "disconnect":
                writer.Complete();
                await run;
                break;
            case "keys_off":
                await hub.UpdateAsync(s => s with { AllowKeyActions = false });
                break;
            case "panel_off":
                await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
                break;
            case "panel_rewrite":
                await hub.UpdateAsync(s => s with { Panel = s.Panel with { Pages = [s.Panel.Pages[0] with { Buttons = [] }] } }); // 押しているボタンが消えた
                break;
            case "other_key":
                await hub.UpdateAsync(s => s with { Panel = Of(Button("ptt", Keys("Ctrl+F14") with { Hold = true })) });
                break;
            case "other_mods":
                await hub.UpdateAsync(s => s with { Panel = Of(Button("ptt", Keys("Shift+F13") with { Hold = true })) });
                break;
        }

        Assert.Equal([Down, Up], Calls());
        Assert.Null(hold.HeldButton);
        Assert.True(_runner!.Slot.TryEnter(), "打ち込みの枠を返している");
        _runner.Slot.Exit();

        if (why != "disconnect")
        {
            await Send(writer, HoldFrame("ptt", 1, true), HoldFrame("ptt", 1, false)); // 離した押下の送り直しでは押し直さない
            Assert.Equal(2, Calls().Count);
            writer.Complete();
            await run;
        }

        hold.Tick(); // 見張りも何も離さない(2 回離さない)
        _clock.NowUs += 5_000_000;
        hold.Tick();
        Assert.Equal(2, Calls().Count);
    }

    [Fact]
    public async Task 切断の後は_pressId_の覚えを消す()
    {
        var (hub, hold) = Make(Base);
        var (writer, run) = Live(hub);
        await Send(writer, HoldFrame("ptt", 1, true));
        writer.Complete();
        await run;

        Assert.True(hold.Handle(new("ptt", 1, true))!.Ok); // 次の接続は 1 から数え直すことがある
    }
}
