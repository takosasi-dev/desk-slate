// DeskHub の Phase 3〜5 の振り分け(Attach の部品へ回す・機能オフ・非常停止・blocked_app・部品が null)と、ミキサーの見回り・切れたときの後始末を確かめる。
// 部品は本物(MixerService・PadTranslator・ScanService・PhotoReceiver)に偽の音・注入・クリップボードを渡す。本物の OS には触らない。
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubP345Tests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hub345-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe", 0.5f, active: true), FakeAudio.S("b", "chrome.exe")) };
    private readonly FakeClipboard _clipboard = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _trace = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private MixerService? _mixer;
    private Func<TimeSpan, CancellationToken, Task> _scanDelay = (_, _) => Task.CompletedTask;

    private string PhotoDir => Path.Combine(_dir, "photos");

    private DeskHub Hub(Settings settings, bool attach = true, string? foreground = "notepad.exe")
    {
        var none = new NoRunners();
        var hub = new DeskHub(settings with { PhotoDir = PhotoDir, MixerPollMs = 200 }, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), none, none, _keys, _clock, _ => { }, () => foreground);
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        if (attach)
        {
            _mixer = new MixerService(_audio, () => hub.Settings, _ => { });
            hub.Attach(new DeskServices(
                _mixer,
                new PadTranslator(hub.Keys, () => hub.Settings, _clock),
                new ScanService(hub.Keys, _clipboard, () => hub.Settings, _ => { }, (t, c) => _scanDelay(t, c)),
                new PhotoReceiver(() => hub.Settings, _clipboard, _clock, _ => { })));
        }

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

    private static Frame Pad(params byte[] payload) => new((byte)MessageType.PadInput, payload);

    private List<string> Sent(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).Select(s => s.Json).ToList();
        }
    }

    private static Frame[] Photo(uint id, byte[] photo, string? sha = null)
    {
        var chunk = new byte[8 + photo.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, id);
        photo.CopyTo(chunk, 8);
        return
        [
            Json(MessageType.PhotoBegin, new PhotoBeginMsg(id, photo.Length, sha ?? Convert.ToHexStringLower(SHA256.HashData(photo)))),
            new Frame((byte)MessageType.PhotoChunk, chunk),
            Json(MessageType.PhotoEnd, new PhotoEndMsg(id)),
        ];
    }

    private static readonly byte[] SmallJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    [Fact]
    public async Task つないだ直後に_MixerState_を_1_回送り_MixerSet_は_exe_の全部のセッションに入る()
    {
        await Session(Hub(new Settings()), Json(MessageType.MixerSet, new MixerSetMsg("chrome.exe", Volume: 40)));

        var state = Assert.Single(Sent(MessageType.MixerState));
        Assert.Equal("""{"master":{"volume":88,"muted":false},"rows":[{"key":"chrome.exe","name":"chrome","volume":50,"muted":false,"active":true}],"noDevice":false}""", state);
        Assert.Equal([("a", 0.4f, (bool?)null), ("b", 0.4f, null)], _audio.SessionSets);
        Assert.Contains("SENT MixerState rows=1 noDevice=false", _trace);
    }

    [Fact]
    public async Task 見回りで変わったときだけ_MixerState_を送る()
    {
        var hub = Hub(new Settings());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await WaitUntil(() => Sent(MessageType.MixerState).Count == 1);
        await Task.Delay(500); // 200 ms の見回りが 2 回は回る
        Assert.Single(Sent(MessageType.MixerState));

        _audio.Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe", 0.9f, active: true));
        _mixer!.Refresh(); // 画面が先に読み直しても、送った物と比べるので送る
        await WaitUntil(() => Sent(MessageType.MixerState).Count == 2);
        Assert.Contains("\"volume\":90", Sent(MessageType.MixerState)[1], StringComparison.Ordinal);
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task ミキサーがオフの間は読まず送らず_オンに戻すと変わっていなくても送る()
    {
        var hub = Hub(new Settings { Features = new Features { Mixer = false } });
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Task.Delay(400);
        Assert.Empty(Sent(MessageType.MixerState));
        Assert.Equal(0, _audio.Reads);

        await hub.UpdateAsync(s => s with { Features = s.Features with { Mixer = true } });
        await WaitUntil(() => Sent(MessageType.MixerState).Count == 1);
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 部品が無ければ_MixerState_を送らず_MixerSet_は_ctor_の口へ()
    {
        await Session(Hub(new Settings(), attach: false), Json(MessageType.MixerSet, new MixerSetMsg("chrome.exe", Volume: 40)));

        Assert.Empty(Sent(MessageType.MixerState));
        Assert.Empty(_audio.SessionSets);
    }

    [Fact]
    public async Task 読み取りは_ScanService_の結果を返す()
    {
        await Session(Hub(new Settings()),
            Json(MessageType.ScanText, new ScanTextMsg(1, "EAN_13", "4901234567894")),
            Json(MessageType.ScanText, new ScanTextMsg(2, "QR_CODE", "日本語")));

        Assert.Equal(["""{"scanId":1,"ok":true}""", """{"scanId":2,"ok":false,"reason":"not_typable"}"""], Sent(MessageType.ScanResult));
        Assert.Equal(14, _keys.Calls.Count);
    }

    [Fact]
    public async Task バーコードを打つ間も受け取りを止めず_非常停止でそこで止まる()
    {
        using var step = new SemaphoreSlim(0);
        _scanDelay = (_, ct) => step.WaitAsync(ct);
        var hub = Hub(new Settings());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        try
        {
            ch.Writer.TryWrite(Json(MessageType.ScanText, new ScanTextMsg(1, "EAN_13", "12345")));
            await WaitUntil(() => _keys.Calls.Count == 1); // 1 文字目の後の待ち
            ch.Writer.TryWrite(Json(MessageType.MixerSet, new MixerSetMsg("chrome.exe", Volume: 40)));
            await WaitUntil(() => _audio.SessionSets.Count == 2); // 受け取りは進む
            await hub.SetPanicAsync(true);
        }
        finally
        {
            step.Release(20);
        }

        await WaitUntil(() => Sent(MessageType.ScanResult).Count == 1);
        Assert.Equal(["""{"scanId":1,"ok":false,"reason":"panic"}"""], Sent(MessageType.ScanResult));
        Assert.Single(_keys.Calls);
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 続けて届いたバーコードは前の物を打ち終えてから順に打つ()
    {
        using var step = new SemaphoreSlim(0);
        _scanDelay = (_, ct) => step.WaitAsync(ct);
        var ch = Channel.CreateUnbounded<Frame>();
        var run = Hub(new Settings()).RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        ch.Writer.TryWrite(Json(MessageType.ScanText, new ScanTextMsg(1, "EAN_13", "12")));
        ch.Writer.TryWrite(Json(MessageType.ScanText, new ScanTextMsg(2, "EAN_13", "34")));
        await WaitUntil(() => _keys.Calls.Count == 1);
        step.Release(20);
        await WaitUntil(() => Sent(MessageType.ScanResult).Count == 2);

        Assert.Equal(["""{"scanId":1,"ok":true}""", """{"scanId":2,"ok":true}"""], Sent(MessageType.ScanResult));
        Assert.Equal([0x31, 0x32, 0x0D, 0x33, 0x34, 0x0D], _keys.Calls.Select(c => (int)c[0].Code));
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 読み取りの_clipboard_は前面が入力を送らないアプリでも通る()
    {
        await Session(Hub(new Settings { ScanMode = "clipboard", BlockedApps = ["notepad.exe"] }),
            Json(MessageType.ScanText, new ScanTextMsg(1, "QR_CODE", "hello")));
        await Session(Hub(new Settings { ScanMode = "type", BlockedApps = ["notepad.exe"] }),
            Json(MessageType.ScanText, new ScanTextMsg(2, "QR_CODE", "hello")));

        Assert.Equal(["""{"scanId":1,"ok":true}""", """{"scanId":2,"ok":false,"reason":"blocked_app"}"""], Sent(MessageType.ScanResult));
        Assert.Equal(["hello"], _clipboard.Texts);
        Assert.Empty(_keys.Calls);
    }

    [Theory]
    [InlineData(false, "disabled")]
    [InlineData(true, "panic")]
    public async Task 機能オフと非常停止では部品を呼ばない(bool on, string reason)
    {
        var settings = new Settings { Panic = reason == "panic", Features = new Features { Mixer = on, Scan = on, Pad = on } };
        await Session(Hub(settings), [
            Json(MessageType.MixerSet, new MixerSetMsg("chrome.exe", Volume: 40)),
            Json(MessageType.ScanText, new ScanTextMsg(1, "EAN_13", "1")),
            .. Photo(2, SmallJpeg),
            Pad(1, 0, 1, 0, 1),
        ]);

        Assert.Empty(_audio.SessionSets);
        Assert.Empty(_keys.Calls);
        Assert.Empty(_clipboard.Texts);
        Assert.False(Directory.Exists(PhotoDir) && Directory.EnumerateFiles(PhotoDir).Any());
        Assert.Equal([$$"""{"scanId":1,"ok":false,"reason":"{{reason}}"}"""], Sent(MessageType.ScanResult));
        Assert.All(Sent(MessageType.PhotoResult), j => Assert.Contains(reason, j, StringComparison.Ordinal));
        Assert.Equal([$$"""{"ok":false,"reason":"{{reason}}"}"""], Sent(MessageType.PadResult));
    }

    [Fact]
    public async Task 写真を受けて保存し_ファイル名を返す()
    {
        await Session(Hub(new Settings()), Photo(3, SmallJpeg));

        var result = JsonSerializer.Deserialize<JsonElement>(Assert.Single(Sent(MessageType.PhotoResult)));
        Assert.True(result.GetProperty("ok").GetBoolean());
        var name = result.GetProperty("fileName").GetString()!;
        Assert.Equal(SmallJpeg, File.ReadAllBytes(Path.Combine(PhotoDir, name)));
    }

    [Fact]
    public async Task 写真の途中で切れたら_part_を消す()
    {
        var frames = Photo(4, SmallJpeg);
        await Session(Hub(new Settings()), frames[0], frames[1]);

        Assert.Empty(Directory.EnumerateFiles(PhotoDir));
        Assert.Empty(Sent(MessageType.PhotoResult));
    }

    [Fact]
    public async Task 写真の途中で非常停止なら途中の物を捨てる()
    {
        var hub = Hub(new Settings());
        var frames = Photo(5, SmallJpeg);
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        ch.Writer.TryWrite(frames[0]);
        await WaitUntil(() => Directory.Exists(PhotoDir) && Directory.EnumerateFiles(PhotoDir).Any());
        await hub.SetPanicAsync(true);
        ch.Writer.TryWrite(frames[1]);
        await WaitUntil(() => !Directory.EnumerateFiles(PhotoDir).Any());
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task パッドは注入し_表に無いテンキーは_unknown_key_を_1_秒に_1_回まで()
    {
        await Session(Hub(new Settings()),
            Pad(1, 0, 10, 0xFF, 0xFC),
            Pad(5, 3, (byte)'F', (byte)'2', (byte)'5'),
            Pad(5, 0),
            Pad(5, 4, (byte)'N', (byte)'u', (byte)'m', (byte)'7'));

        Assert.Equal([new InputEvent(InputKind.MouseMove, 0, false, 10, -4)], _keys.Calls[0]);
        Assert.Equal((ushort)0x67, _keys.Calls[1][0].Code);
        Assert.Equal(2, _keys.Calls.Count);
        Assert.Equal(["""{"ok":false,"reason":"unknown_key"}"""], Sent(MessageType.PadResult));
        Assert.Equal(2, _trace.Count(t => t == "RECV PadInput reject unknown_key"));
    }

    [Fact]
    public async Task パッドは前面が分からなければ_blocked_app()
    {
        await Session(Hub(new Settings(), foreground: null), Pad(4, 1));

        Assert.Empty(_keys.Calls);
        Assert.Equal(["""{"ok":false,"reason":"blocked_app"}"""], Sent(MessageType.PadResult));
    }

    [Fact]
    public async Task 切れたらパッドの押したままを離す()
    {
        await Session(Hub(new Settings()), Pad(3, 1, 1));

        Assert.Equal([new InputEvent(InputKind.MouseButton, 1, true)], _keys.Calls[0]);
        Assert.Equal([new InputEvent(InputKind.MouseButton, 1, false)], _keys.Calls[^1]);
    }

    [Fact]
    public async Task 切れたら音のデバイスが返らなくても先に離す()
    {
        using var gate = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = Hub(new Settings()).RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        try
        {
            await WaitUntil(() => Sent(MessageType.MixerState).Count == 1);
            ch.Writer.TryWrite(Pad(3, 1, 1));
            await WaitUntil(() => _keys.Calls.Count == 1);
            _audio.OnRead = () =>
            {
                reading.Set();
                gate.Wait(TimeSpan.FromSeconds(8));
            };
            await WaitUntil(() => reading.IsSet);
            ch.Writer.Complete();
            await WaitUntil(() => _keys.Calls.Count == 2);
            Assert.Equal([new InputEvent(InputKind.MouseButton, 1, false)], _keys.Calls[1]);
        }
        finally
        {
            gate.Set();
        }

        await run;
    }

    [Fact]
    public async Task 押したまま_1_秒来なければセッションの見回りが離す()
    {
        var hub = Hub(new Settings());
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        ch.Writer.TryWrite(Pad(3, 2, 1));
        await WaitUntil(() => _keys.Calls.Count == 1);
        _clock.NowUs += 1_000_000;
        await WaitUntil(() => _keys.Calls.Count == 2);
        Assert.Equal([new InputEvent(InputKind.MouseButton, 2, false)], _keys.Calls[1]);
        ch.Writer.Complete();
        await run;
        Assert.Equal(2, _keys.Calls.Count); // 切れたときに 2 回目は離さない
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(20, cts.Token);
        }
    }
}
