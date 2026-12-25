// DeskHub(Features・非常停止・機能の枠の振り分け)を、偽の実行器と偽の送り口で確かめる(仕様書 FR-2・FR-4、AC-3・AC-5、INV-10)。
// AC-6 の「認証の前の枠で閉じる」は Link の LinkServerTests と HubOverLinkTests で確かめる(DeskHub は認証の後にしか呼ばれない)。
using System.Text.Json;
using System.Threading.Channels;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hub-").FullName;
    private readonly StepClock _clock = new();
    private readonly FakeRunners _runners = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _trace = [];

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DeskHub Hub(Settings settings, string? foreground = "notepad.exe")
    {
        var hub = new DeskHub(settings, new SettingsStore(SettingsPath, _clock), _runners, _runners, _runners, _clock, _ => { }, () => foreground);
        hub.Trace += _trace.Add;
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

    /// <summary>セッションを 1 本走らせ、frames を流して終える。</summary>
    private async Task Session(DeskHub hub, params Frame[] frames)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        foreach (var f in frames)
        {
            ch.Writer.TryWrite(f);
        }

        ch.Writer.Complete();
        await hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
    }

    private static Frame Json<T>(MessageType type, T msg) => new((byte)type, MessageJson.Serialize(msg));

    private static Frame Mixer() => Json(MessageType.MixerSet, new MixerSetMsg("discord.exe", Volume: 40));

    private static Frame Press(long id = 7) => Json(MessageType.ButtonPress, new ButtonPressMsg("b1", id));

    private List<(MessageType Type, string Json)> Sent(MessageType type) => _sent.Where(s => s.Type == type).ToList();

    [Fact]
    public async Task 認証の直後に_Features_を送る()
    {
        await Session(Hub(new Settings { Features = new Features { Scan = false } }));

        Assert.Equal(MessageType.Features, _sent[0].Type);
        Assert.Equal("""{"panel":true,"mixer":true,"dashboard":true,"scan":false,"pad":true,"panic":false}""", _sent[0].Json);
        Assert.Equal("SENT Features panel=true mixer=true dashboard=true scan=false pad=true panic=false", _trace[0]);
    }

    [Fact]
    public async Task AC3_mixer_が偽なら_Features_の_mixer_が偽で_MixerSet_に_disabled_を返し_音量に触らない()
    {
        await Session(Hub(new Settings { Features = new Features { Mixer = false } }), Mixer());

        Assert.False(JsonSerializer.Deserialize<JsonElement>(Sent(MessageType.Features)[0].Json).GetProperty("mixer").GetBoolean());
        Assert.Equal(["""{"forType":97,"reason":"disabled"}"""], Sent(MessageType.Reject).Select(s => s.Json));
        Assert.Equal(0, _runners.AudioCalls);
        Assert.Contains("RECV MixerSet reject disabled", _trace);
        Assert.Contains("SENT Reject forType=0x61 reason=disabled", _trace);
    }

    [Fact]
    public async Task 通った_MixerSet_は音量の口に渡る()
    {
        await Session(Hub(new Settings()), Mixer());

        Assert.Equal(1, _runners.AudioCalls);
        Assert.Empty(Sent(MessageType.Reject));
    }

    [Fact]
    public async Task Reject_は同じ理由を_1_秒に_1_回まで()
    {
        var hub = Hub(new Settings { Panic = true });
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        async Task Push()
        {
            await ch.Writer.WriteAsync(Mixer());
            await Task.Delay(50);
        }

        await Push();
        await Push();
        _clock.NowUs += 999_999;
        await Push();
        _clock.NowUs += 1;
        await Push();
        ch.Writer.Complete();
        await run;

        Assert.Equal(2, Sent(MessageType.Reject).Count);
        Assert.Equal(4, _trace.Count(t => t == "RECV MixerSet reject panic"));
    }

    [Fact]
    public async Task AC5_左のボタンと_Shift_を押したまま非常停止を入れると_その_2_つを離す()
    {
        var hub = Hub(new Settings());
        hub.Keys.Send([new(InputKind.MouseButton, 1, true)]);
        hub.Keys.Send([new(InputKind.Key, 0x10, true)]);
        _runners.Injected.Clear();

        await hub.SetPanicAsync(true);

        Assert.Equal([new(InputKind.Key, 0x10, false), new(InputKind.MouseButton, 1, false)], _runners.Injected);
    }

    [Fact]
    public async Task 非常停止の間は注入せず_離した物はもう一度は離さない()
    {
        var hub = Hub(new Settings());
        hub.Keys.Send([new(InputKind.Key, 0x41, true), new(InputKind.Key, 0x41, false)]);
        _runners.Injected.Clear();

        await hub.SetPanicAsync(true);
        hub.Keys.Send([new(InputKind.Key, 0x42, true)]);
        await hub.SetPanicAsync(false);
        await hub.SetPanicAsync(true);

        Assert.Empty(_runners.Injected);
    }

    [Fact]
    public async Task 非常停止は保存され_読み直しても続き_Features_の_panic_が真()
    {
        await Hub(new Settings()).SetPanicAsync(true);

        var (reloaded, _) = new SettingsStore(SettingsPath, _clock).Load();
        Assert.True(reloaded.Panic);
        await Session(Hub(reloaded));
        Assert.Contains("\"panic\":true", Sent(MessageType.Features)[0].Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task つないでいる間に非常停止を切り替えると_Features_と_Notice_を送る()
    {
        var hub = Hub(new Settings());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Task.Delay(50);

        await hub.SetPanicAsync(true);
        await hub.SetPanicAsync(true); // 変わらなければ送らない
        await hub.SetPanicAsync(false);
        ch.Writer.Complete();
        await run;

        Assert.Equal([MessageType.Features, MessageType.PanelLayout, MessageType.Features, MessageType.Notice, MessageType.Features, MessageType.Notice], _sent.Select(s => s.Type));
        Assert.Equal("""{"kind":"panic","value":true}""", _sent[3].Json);
        Assert.Equal("""{"kind":"panic","value":false}""", _sent[5].Json);
        Assert.Contains("SENT Notice panic=true", _trace);
    }

    [Fact]
    public async Task 機能を切り替えると_Features_だけを送り_つないでいなければ送らない()
    {
        var hub = Hub(new Settings());
        await hub.UpdateAsync(s => s with { Features = DeskHub.Toggle(s.Features, "pad")! });
        Assert.Empty(_sent);

        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Task.Delay(50);
        await hub.UpdateAsync(s => s with { Features = DeskHub.Toggle(s.Features, "mixer")! });
        await hub.UpdateAsync(s => s with { Port = 50000 }); // features と panic 以外は送らない
        ch.Writer.Complete();
        await run;

        Assert.Equal([MessageType.Features, MessageType.PanelLayout, MessageType.Features], _sent.Select(s => s.Type));
        Assert.Contains("\"mixer\":false", _sent[2].Json, StringComparison.Ordinal);
        Assert.Contains("\"pad\":false", _sent[2].Json, StringComparison.Ordinal);
        Assert.Null(DeskHub.Toggle(new Features(), "camera"));
        Assert.False(new SettingsStore(SettingsPath, _clock).Load().Settings.Features.Mixer);
    }

    [Theory]
    [InlineData(Operation.ButtonOpen, null)]
    [InlineData(Operation.ButtonMedia, null)]
    [InlineData(Operation.ButtonKeys, "disabled")]   // 既定の allowKeyActions は偽
    [InlineData(Operation.ButtonScript, "disabled")] // 既定の allowScriptActions は偽
    public async Task ボタンは動作の種類で判定し_通った物だけを実行器に渡す(Operation kind, string? reason)
    {
        _runners.Kind = kind;
        await Session(Hub(new Settings()), Press());

        var result = JsonSerializer.Deserialize<JsonElement>(Sent(MessageType.ButtonResult).Single().Json);
        Assert.Equal(7, result.GetProperty("pressId").GetInt64());
        Assert.Equal(reason is null ? 1 : 0, _runners.ActionCalls);
        Assert.Equal(reason, result.TryGetProperty("reason", out var r) ? r.GetString() : null);
    }

    [Fact]
    public async Task 設定に無いボタンは_unknown_button_で_非常停止と機能オフはそれより先()
    {
        _runners.Kind = null;
        await Session(Hub(new Settings()), Press(1));
        await Session(Hub(new Settings { Panic = true }), Press(2));
        await Session(Hub(new Settings { Features = new Features { Panel = false } }), Press(3));

        Assert.Equal(
            ["""{"pressId":1,"ok":false,"reason":"unknown_button"}""", """{"pressId":2,"ok":false,"reason":"panic"}""", """{"pressId":3,"ok":false,"reason":"disabled"}"""],
            Sent(MessageType.ButtonResult).Select(s => s.Json));
        Assert.Equal(0, _runners.ActionCalls);
    }

    [Fact]
    public async Task 前面が分からないとキーのボタンとパッドは_blocked_app_で_開くは通る()
    {
        var settings = new Settings { AllowKeyActions = true };
        _runners.Kind = Operation.ButtonKeys;
        await Session(Hub(settings, foreground: null), Press(1), new Frame((byte)MessageType.PadInput, new byte[] { 4, 1 }));
        _runners.Kind = Operation.ButtonOpen;
        await Session(Hub(settings, foreground: null), Press(2));

        Assert.Equal(
            ["""{"pressId":1,"ok":false,"reason":"blocked_app"}""", """{"pressId":2,"ok":true}"""],
            Sent(MessageType.ButtonResult).Select(s => s.Json));
        Assert.Equal(["""{"ok":false,"reason":"blocked_app"}"""], Sent(MessageType.PadResult).Select(s => s.Json));
    }

    [Fact]
    public async Task 読み取りは_scanMode_で操作の種類を決め_断りは_ScanResult_で返す()
    {
        var scan = Json(MessageType.ScanText, new ScanTextMsg(5, "EAN_13", "4901234567894"));
        await Session(Hub(new Settings { ScanMode = "type", BlockedApps = ["notepad.exe"] }), scan);
        await Session(Hub(new Settings { ScanMode = "clipboard", BlockedApps = ["notepad.exe"] }), scan);

        Assert.Equal(
            ["""{"scanId":5,"ok":false,"reason":"blocked_app"}""", """{"scanId":5,"ok":false,"reason":"disabled"}"""],
            Sent(MessageType.ScanResult).Select(s => s.Json));
        Assert.Contains("RECV ScanText allow ScanClipboard", _trace);
        Assert.DoesNotContain(_trace, t => t.Contains("4901234567894", StringComparison.Ordinal)); // INV-11
    }

    [Fact]
    public async Task 写真は始まりと終わりにだけ_PhotoResult_を返す()
    {
        await Session(Hub(new Settings { Panic = true }),
            Json(MessageType.PhotoBegin, new PhotoBeginMsg(3, 10, new string('0', 64))),
            new Frame((byte)MessageType.PhotoChunk, new byte[] { 0, 0, 0, 3, 0, 0, 0, 0, 0xFF }),
            Json(MessageType.PhotoEnd, new PhotoEndMsg(3)));

        Assert.Equal(2, Sent(MessageType.PhotoResult).Count);
        Assert.All(Sent(MessageType.PhotoResult), s => Assert.Equal("""{"photoId":3,"ok":false,"reason":"panic"}""", s.Json));
        Assert.Contains("RECV PhotoChunk reject panic", _trace);
    }

    [Fact]
    public async Task 読めない中身と形の合わない_PadInput_は捨ててセッションを続ける()
    {
        _runners.Kind = Operation.ButtonOpen;
        await Session(Hub(new Settings()),
            new Frame((byte)MessageType.ButtonPress, "{\"buttonId\":1}"u8.ToArray()),
            new Frame((byte)MessageType.PadInput, new byte[] { 9 }),
            new Frame((byte)MessageType.Ping, new byte[8]),
            Press());

        Assert.Contains("RECV ButtonPress drop unreadable", _trace);
        Assert.Contains("RECV PadInput drop malformed", _trace);
        Assert.Contains("RECV Ping drop unexpected", _trace);
        Assert.Single(Sent(MessageType.ButtonResult)); // 後の押下は扱われた
        Assert.Equal(1, _runners.ActionCalls);
    }

    [Fact]
    public async Task NoRunners_ではボタンは_unknown_button_で何も実行しない()
    {
        var none = new NoRunners();
        var hub = new DeskHub(new Settings(), new SettingsStore(SettingsPath, _clock), none, none, none, _clock, _ => { }, () => "notepad.exe");
        var ch = Channel.CreateUnbounded<Frame>();
        ch.Writer.TryWrite(Press());
        ch.Writer.Complete();
        await hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);

        Assert.Equal("""{"pressId":7,"ok":false,"reason":"unknown_button"}""", Sent(MessageType.ButtonResult).Single().Json);
    }

    private sealed class StepClock : IClock
    {
        public long NowUs { get; set; } = 10_000_000;

        public DateTimeOffset UtcNow => new(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class FakeRunners : IActionRunner, IAudioSessions, IKeySender
    {
        public Operation? Kind { get; set; }

        public int ActionCalls { get; private set; }

        public int AudioCalls { get; private set; }

        public List<InputEvent> Injected { get; } = [];

        public Operation? KindOf(string buttonId, bool longPress = false) => Kind;

        public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct)
        {
            ActionCalls++;
            return Task.FromResult(new ButtonResultMsg(press.PressId, true));
        }

        public string? Turn(string buttonId, int steps) => Reasons.UnknownButton;

        public void Apply(MixerSetMsg set) => AudioCalls++;

        public void Send(IReadOnlyList<InputEvent> inputs) => Injected.AddRange(inputs);
    }
}
