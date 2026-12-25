// キーのつまみ(2026-12-25、依頼者の了承で INV-17 をこの分だけ緩めた): なぞった分だけ、決めた 1 打鍵を続けて送る。
// 確かめるのは、指が動いた時に届いたメッセージの中だけで送り、後から何も送らないこと・1 回と 1 秒の上限・1 打鍵ごとの門番。注入は偽の口。
using System.Text;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class KeyDialRulesTests
{
    private static KeyStep K(string key, params string[] mods) => new() { Key = key, Mods = mods };

    public static KeyDialAction Zoom => new() { Up = K("NumAdd", "ctrl"), Down = K("NumSubtract", "ctrl"), Press = K("0", "ctrl") };

    [Fact]
    public void 上と下の両方のキーが要り_押した時のキーは無くてもよい()
    {
        Assert.Null(PanelRules.CheckAction(Zoom));
        Assert.Null(PanelRules.CheckAction(Zoom with { Press = null }));
        Assert.Equal("dial_empty", PanelRules.CheckAction(new KeyDialAction()));
        Assert.Equal("dial_empty", PanelRules.CheckAction(Zoom with { Up = new KeyStep() }));
        Assert.Equal("dial_empty", PanelRules.CheckAction(Zoom with { Down = new KeyStep() }));
    }

    [Theory]
    [InlineData("Delete", "ctrl,alt", "forbidden_combo")]
    [InlineData("L", "win", "forbidden_combo")]
    [InlineData("Nope", "", "unknown_key")]
    [InlineData("A", "hyper", "unknown_mod")]
    public void 三つのキーのどれも_キーの動作と同じ判定を通す(string key, string mods, string expected)
    {
        var bad = K(key, mods.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(expected, PanelRules.CheckAction(Zoom with { Up = bad }));
        Assert.Equal(expected, PanelRules.CheckAction(Zoom with { Down = bad }));
        Assert.Equal(expected, PanelRules.CheckAction(Zoom with { Press = bad }));
    }

    [Fact]
    public void トグルとマルチの中に入れられず_長く押す動作とも一緒に使えない()
    {
        Assert.Equal("dial_nested", PanelRules.CheckAction(new ToggleAction { A = Zoom }));
        Assert.Equal("dial_nested", PanelRules.CheckAction(new ToggleAction { B = Zoom }));
        Assert.Equal("dial_nested", PanelRules.CheckAction(new MultiAction { Steps = [new() { Action = Zoom }] }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("d", Zoom) with { LongAction = new MediaAction() }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("d", new MediaAction()) with { LongAction = Zoom }));
        Assert.Equal("long_dial", PanelRules.CheckLong(Button("d", Zoom) with { LongOnly = true }));
    }

    [Fact]
    public void 読み書きで戻り_壊れた所は既定に直る()
    {
        var json = PanelFile.Export(Of(Button("d", Zoom)));
        Assert.Contains("\"type\": \"keyDial\"", json, StringComparison.Ordinal);
        var back = (KeyDialAction)PanelFile.Import(json).Find("d")!.Value.Button.Action;
        Assert.Equal(("NumAdd", "NumSubtract", "0"), (back.Up.Key, back.Down.Key, back.Press!.Key));
        Assert.Equal(["ctrl"], back.Up.Mods);
        Assert.DoesNotContain("\"press\"", PanelFile.Export(Of(Button("d", Zoom with { Press = null }))), StringComparison.Ordinal);

        var broken = (KeyDialAction)new KeyDialAction { Up = null!, Down = new KeyStep { Mods = ["CTRL", null!], Key = null! }, Press = new KeyStep() }.Normalize();
        Assert.Equal(("", "", null), (broken.Up.Key, broken.Down.Key, broken.Press));
        Assert.Equal(["ctrl"], broken.Down.Mods);
    }

    [Fact]
    public void 端末へは_turn_だけを知らせ_キーの名前は送らない()
    {
        var json = Encoding.UTF8.GetString(MessageJson.Serialize(Of(Button("d", Zoom), Button("m", new MediaAction())).ToLayout()));
        Assert.Single(json.Split("\"turn\":true")[1..]);
        Assert.All(["\"dial\"", "\"long\"", "NumAdd", "ctrl", "keyDial"], x => Assert.DoesNotContain(x, json, StringComparison.Ordinal));
    }
}

public sealed class KeyDialRunnerTests
{
    private readonly FakeKeys _keys = new();
    private readonly FixedClock _clock = new();
    private readonly FakeDelay _delay = new();
    private readonly List<string> _logs = [];
    private string? _foreground = "notepad.exe";
    private Settings _settings = new()
    {
        AllowKeyActions = true,
        BlockedApps = ["game.exe"],
        Panel = Of(
            Button("zoom", KeyDialRulesTests.Zoom),
            Button("plain", KeyDialRulesTests.Zoom with { Press = null }),
            Button("bad", new KeyDialAction { Up = new KeyStep { Key = "Delete", Mods = ["ctrl", "alt"] }, Down = new KeyStep { Key = "A" } }),
            Button("keys", Keys("ctrl+A"))),
    };

    private PanelRunner Runner(IKeySender? keys = null) =>
        new(() => _settings, new FakeOpener(), keys ?? _keys, new FakeScripts(), () => _foreground, _clock, _logs.Add, _delay.Delay);

    private int Sent(ushort vk) => _keys.Calls.Count(c => c.Contains(new InputEvent(InputKind.Key, vk, true)));

    [Fact]
    public void 回した段の数だけ_向きに合うキーを_1_打鍵ずつ送る()
    {
        var r = Runner();
        Assert.Null(r.Turn("zoom", 3));
        Assert.Equal((3, 0), (Sent(0x6B), Sent(0x6D)));
        Assert.Null(r.Turn("zoom", -2));
        Assert.Equal((3, 2), (Sent(0x6B), Sent(0x6D)));
        Assert.All(_keys.Calls, c => Assert.Equal(4, c.Count)); // Ctrl と主キーの、押すと離す。押したままにしない
        Assert.Null(r.Turn("zoom", 0));
        Assert.Equal(5, _keys.Calls.Count);
        Assert.Empty(_logs); // 回すたびにログを書かない
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    [InlineData(1000)]
    public void 一つのメッセージで送るのは上限まで_残りは捨てて_後から何も送らない(int steps)
    {
        var r = Runner();
        Assert.Null(r.Turn("zoom", steps));
        Assert.Equal(PanelRunner.MaxTurn, _keys.Calls.Count);
        _clock.NowUs += 60_000_000; // 指が止まれば、いくら待っても増えない
        Assert.Equal(PanelRunner.MaxTurn, _keys.Calls.Count);
        Assert.Empty(_delay.Asked); // 待ちも予約もしない
        Assert.Null(r.Turn("zoom", 1));
        Assert.Equal(PanelRunner.MaxTurn + 1, _keys.Calls.Count); // 捨てた分は戻って来ない
    }

    [Fact]
    public void 一秒に送る数にも上限があり_つまみを替えても増えない()
    {
        var r = Runner();
        for (var i = 0; i < 200; i++) // 5 ms ごとに 1 秒
        {
            Assert.Null(r.Turn(i % 2 == 0 ? "zoom" : "plain", 6));
            _clock.NowUs += 5_000;
        }

        Assert.InRange(_keys.Calls.Count, PanelRunner.TurnsPerSec - 1, PanelRunner.TurnsPerSec + PanelRunner.MaxTurn);
    }

    [Theory]
    [InlineData("panic", "panic")]
    [InlineData("off", "disabled")]
    [InlineData("panel", "disabled")]
    [InlineData("game", "blocked_app")]
    public void 途中で止める条件が入ったら_そこで止める(string what, string reason)
    {
        _keys.OnSend = () =>
        {
            if (_keys.Calls.Count == 2)
            {
                _settings = what switch
                {
                    "panic" => _settings with { Panic = true },
                    "off" => _settings with { AllowKeyActions = false },
                    "panel" => _settings with { Features = _settings.Features with { Panel = false } },
                    _ => _settings,
                };
                _foreground = what == "game" ? "game.exe" : _foreground;
            }
        };
        Assert.Equal(reason, Runner().Turn("zoom", 5));
        Assert.Equal(2, _keys.Calls.Count);
        Assert.Equal([$"button keys {reason}"], _logs);
    }

    [Theory]
    [InlineData("keys")]
    [InlineData("nothing")]
    public void つまみでないボタンは回せない(string id)
    {
        Assert.Equal(Reasons.UnknownButton, Runner().Turn(id, 1));
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public void 手で直した設定の登録できないキーは送らない()
    {
        Assert.Equal(Reasons.UnknownKey, Runner().Turn("bad", -1)); // 下は良くても、上が悪ければ全体を断る
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public void ほかの打ち込みの間は_交互に入らない()
    {
        var r = Runner();
        Assert.True(r.Slot.TryEnter());
        Assert.Equal(Reasons.Busy, r.Turn("zoom", 1));
        Assert.Empty(_keys.Calls);
        r.Slot.Exit();
        Assert.Null(r.Turn("zoom", 1));
        Assert.True(r.Slot.TryEnter()); // 送り終わったら枠を返す
    }

    [Fact]
    public async Task スリープから戻った直後は回しても送らない()
    {
        _settings = _settings with { AllowPowerActions = true, Panel = Of([.. _settings.Panel.Pages[0].Buttons, Button("sleep", new PowerAction { Command = "sleep" })]) };
        var r = Runner();
        r.Extras = new PanelExtras(Power: new FakePower());
        await r.RunAsync(new ButtonPressMsg("sleep", 1), default);
        Assert.Equal(Reasons.Busy, r.Turn("zoom", 1));
        _clock.UtcNow += TimeSpan.FromSeconds(6);
        Assert.Null(r.Turn("zoom", 1));
        Assert.Single(_keys.Calls);
    }

    [Fact]
    public async Task 押すと_決めたキーを_1_回だけ送り_無ければ何も送らずに成功する()
    {
        var r = Runner();
        Assert.Equal(Operation.ButtonKeys, r.KindOf("zoom"));
        Assert.Equal(new ButtonResultMsg(1, true), await r.RunAsync(new ButtonPressMsg("zoom", 1), default));
        Assert.Single(_keys.Calls);
        Assert.Equal(1, Sent('0'));
        Assert.Equal(new ButtonResultMsg(2, true), await r.RunAsync(new ButtonPressMsg("plain", 2), default));
        Assert.Single(_keys.Calls);
        Assert.Equal(Reasons.UnknownKey, (await r.RunAsync(new ButtonPressMsg("bad", 3), default)).Reason);
    }

    private sealed class FakePower : IPowerControl
    {
        public bool Lock() => true;

        public bool Sleep() => true;
    }
}

public sealed class KeyDialHubTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-keydial-").FullName;
    private readonly FakeKeys _keys = new();
    private readonly FixedClock _clock = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private string? _foreground = "notepad.exe";
    private PanelRunner? _runner;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Settings Base => new()
    {
        AllowKeyActions = true,
        BlockedApps = ["game.exe"],
        Panel = Of(Button("zoom", KeyDialRulesTests.Zoom, "拡大"), Button("vol", new AudioAction { Command = "dial" })),
    };

    private DeskHub Hub(Settings settings)
    {
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), new NoRunners(), _keys, _clock, _ => { }, () => _foreground);
        _runner = new PanelRunner(() => hub.Settings, new FakeOpener(), hub.Keys, new FakeScripts(), () => _foreground, _clock, _ => { });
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

    // 送った枠を全部扱い終わるまで待つ(書き終えて閉じると、受け取りは残りを扱ってから終わる)
    private async Task<DeskHub> Play(Settings settings, params (string Id, int Steps)[] turns)
    {
        var hub = Hub(settings);
        var ch = Channel.CreateUnbounded<Frame>();
        foreach (var (id, steps) in turns)
        {
            ch.Writer.TryWrite(new Frame((byte)MessageType.DialTurn, MessageJson.Serialize(new DialTurnMsg(id, steps))));
        }

        ch.Writer.Complete();
        await hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        return hub;
    }

    [Fact]
    public async Task 回すとキーが送られ_最近の操作は_1_行にまとまる()
    {
        var hub = await Play(Base, ("zoom", 2), ("zoom", -1));
        Assert.Equal(3, _keys.Calls.Count);
        Assert.Empty(Sent(MessageType.Reject));
        var op = Assert.Single(hub.Recent.Items, i => i.Kind == RecentKinds.Button + "keys");
        Assert.Equal(("拡大", RecentOps.Ok, 2), (op.Name, op.Result, op.Count));
    }

    [Theory]
    [InlineData("vol", "unknown_button")] // 音量のつまみは DialSet
    [InlineData("nothing", "unknown_button")]
    [InlineData("zoom", "panic")]
    [InlineData("zoom", "disabled")]
    [InlineData("zoom", "blocked_app")]
    public async Task 断る時は_Reject_を_1_秒に_1_回だけ返す(string id, string reason)
    {
        var s = reason switch { "panic" => Base with { Panic = true }, "disabled" => Base with { AllowKeyActions = false }, _ => Base };
        _foreground = reason == "blocked_app" ? "game.exe" : _foreground;
        await Play(s, (id, 1), (id, 1), (id, 1));
        Assert.Equal([$$"""{"forType":94,"reason":"{{reason}}"}"""], Sent(MessageType.Reject));
        Assert.Empty(_keys.Calls);
        Assert.Equal(reason == "unknown_button" ? 2 : 1, Sent(MessageType.PanelLayout).Count); // 並びが古い端末には、今の物を送り直す
    }
}
