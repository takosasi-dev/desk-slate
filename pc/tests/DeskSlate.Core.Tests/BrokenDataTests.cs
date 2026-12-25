// 端末からの入口に、壊れた枠・でたらめな枠を続けて入れても、つながりが切れず、その後の正しい枠が今までどおり効く事を確かめる。
// あわせて、設定に無い物を開かない・音量が 0〜1 の外へ出ない・写真がフォルダの外へ出ない事も見る(INV-4・INV-5・INV-11)。
// 乱数の種は決めてある。落ちたら、どの枠で落ちたかを出す。開く・注入・音・クリップボード・再生アプリは全部偽。
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class BrokenDataTests : IDisposable
{
    private const string Target = @"C:\Secret\tool.exe";

    // 1 つの項目に入れる、困る値(JSON の字のまま)
    private static readonly string[] Nasty =
    [
        "null", "true", "false", "0", "-1", "1.5", "255", "256", "2147483648", "4294967296", "-9223372036854775808", "9223372036854775807", "9223372036854775808", "1e308", "-1e308", "1e999",
        "\"\"", "\" \"", "\"\\u0000\"", "\"\\ud800\"", "\"\\u202e\\u200b\"", "\"-1\"", "\"..\\\\..\\\\x\"", "\"C:\\\\Windows\\\\System32\\\\calc.exe\"", "\"https://example.com/\"", "\"mute:mic\"", "\"master\"",
        "\"" + new string('あ', 5000) + "\"", "[]", "{}", "[1,2,3]", "{\"id\":\"b1\"}", new string('[', 80) + new string(']', 80),
    ];

    private static readonly (MessageType Type, (string Key, string Raw)[] Fields)[] Valid =
    [
        (MessageType.ButtonPress, [("buttonId", "\"b1\""), ("pressId", "1"), ("long", "true")]),
        (MessageType.ButtonPress, [("buttonId", "\"k1\""), ("pressId", "2")]),
        (MessageType.ButtonPress, [("buttonId", "\"h1\""), ("pressId", "3")]),
        (MessageType.ButtonHold, [("buttonId", "\"h1\""), ("pressId", "4"), ("down", "true")]),
        (MessageType.ButtonHold, [("buttonId", "\"h1\""), ("pressId", "4"), ("down", "false")]),
        (MessageType.DialSet, [("buttonId", "\"d1\""), ("volume", "40")]),
        (MessageType.DialTurn, [("buttonId", "\"t1\""), ("steps", "2")]),
        (MessageType.MixerSet, [("key", "\"chrome.exe\""), ("volume", "40"), ("muted", "false")]),
        (MessageType.MixerSet, [("key", "\"master\""), ("volume", "70")]),
        (MessageType.MixerPreset, [("id", "\"p1\"")]),
        (MessageType.MixerUndo, []),
        (MessageType.MixerPresetSave, [("name", "\"夜\"")]),
        (MessageType.MixerOutput, [("id", "\"dev-1\"")]),
        (MessageType.MixerWatch, [("on", "true")]),
        (MessageType.ScanText, [("scanId", "1"), ("format", "\"EAN_13\""), ("text", "\"4901234567894\"")]),
        (MessageType.PhotoBegin, [("photoId", "1"), ("bytes", "8"), ("sha256", "\"" + new string('0', 64) + "\"")]),
        (MessageType.PhotoEnd, [("photoId", "1")]),
        (MessageType.MediaCommand, [("command", "\"seek\""), ("positionMs", "1000")]),
        (MessageType.MediaCommand, [("command", "\"next\"")]),
        (MessageType.TextSend, [("sendId", "1"), ("text", "\"abc\""), ("mode", "\"type\""), ("enter", "true")]),
        (MessageType.TextSend, [("sendId", "2"), ("text", "\"abc\""), ("mode", "\"clipboard\"")]),
        (MessageType.ClipboardGet, [("requestId", "1")]),
    ];

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-broken-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeOpener _opener = new();
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of(FakeAudio.S("a", "chrome.exe", 0.5f, active: true), FakeAudio.S("b", "chrome.exe")) };
    private readonly FakeClipboard _clipboard = new();
    private readonly AskedMedia _media = new();
    private PanelRunner? _runner;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class AskedMedia : INowPlaying
    {
        public List<(string Command, long Position)> Asked { get; } = [];

        public NowPlayingInfo? Current { get; } = new("題", "歌手", true, 1000, 60_000);

        public Task<bool> ControlAsync(string command, long positionMs)
        {
            lock (Asked)
            {
                Asked.Add((command, positionMs));
            }

            return Task.FromResult(true);
        }
    }

    private DeskHub Hub()
    {
        var panel = Of(
            Button("b1", new OpenAction { Kind = "app", Target = Target }, "開く") with { LongAction = new MediaAction { Command = "playPause" } },
            Button("k1", Keys("F5"), "キー"),
            Button("h1", Keys("F13") with { Hold = true }, "押す間"),
            Button("d1", new AudioAction { Target = "chrome.exe", Command = "dial" }, "音量"),
            Button("t1", KeyDialRulesTests.Zoom, "拡大"));
        var settings = new Settings
        {
            Panel = panel, AllowKeyActions = true, AllowRemoteEnter = true, AllowClipboardRead = true, PhotoDir = Path.Combine(_dir, "photos"), MixerPollMs = 200,
            MixerPresets = [new MixerPreset { Id = "p1", Name = "昼", DeviceId = "dev-1", Apps = [new MixerPresetApp { Key = "chrome.exe", Volume = 30 }] }],
        };
        var none = new NoRunners();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), none, _keys, _clock, _ => { }, () => "notepad.exe");
        _runner = new PanelRunner(() => hub.Settings, _opener, hub.Keys, new FakeScripts(), () => "notepad.exe", _clock, _ => { }, (_, _) => Task.CompletedTask);
        var scan = new ScanService(hub.Keys, _clipboard, () => hub.Settings, _ => { }, (_, _) => Task.CompletedTask);
        hub.Attach(new DeskServices(new MixerService(_audio, () => hub.Settings, _ => { }), new PadTranslator(hub.Keys, () => hub.Settings, _clock), scan,
            new PhotoReceiver(() => hub.Settings, _clipboard, _clock, _ => { }),
            Hold: new HoldKeys(hub.Keys, () => hub.Settings, () => "notepad.exe", _clock, _ => { }, scan.Slot), NowPlaying: _media, Clipboard: _clipboard));
        return hub;
    }

    private static byte[] Noise(Random r, int most)
    {
        var b = new byte[r.Next(most)];
        r.NextBytes(b);
        return b;
    }

    private static Frame Broken(Random r)
    {
        switch (r.Next(10))
        {
            case 0:
                return new Frame((byte)r.Next(256), Noise(r, 200));
            case 1:
                return new Frame((byte)(r.Next(2) == 0 ? MessageType.PadInput : MessageType.PhotoChunk), Noise(r, 40));
        }

        var (type, fields) = Valid[r.Next(Valid.Length)];
        var parts = fields.Select(f => $"\"{f.Key}\":{f.Raw}").ToList();
        var bad = Nasty[r.Next(Nasty.Length)];
        if (parts.Count > 0)
        {
            var at = r.Next(parts.Count);
            switch (r.Next(6))
            {
                case 0:
                    break; // 正しいまま
                case 1:
                    parts.RemoveAt(at);
                    break;
                case 2:
                    parts.Add($"\"{fields[at].Key}\":{bad}"); // 同じ名前が 2 回
                    break;
                default:
                    parts[at] = $"\"{fields[at].Key}\":{bad}";
                    break;
            }
        }

        var json = Encoding.UTF8.GetBytes("{" + string.Join(",", parts) + "}");
        switch (r.Next(12))
        {
            case 0:
                return new Frame((byte)type, json[..r.Next(json.Length)]);
            case 1:
                json[r.Next(json.Length)] = (byte)r.Next(256);
                break;
        }

        return new Frame((byte)type, json);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task 壊れた枠が続いても_つながりは切れず_後の正しい枠が効く(int seed)
    {
        var r = new Random(seed);
        var frames = Enumerable.Range(0, 3000).Select(_ => Broken(r)).ToList();
        var (hub, sent, ch) = (Hub(), new List<(MessageType Type, string Json)>(), Channel.CreateUnbounded<Frame>());
        frames.ForEach(f => ch.Writer.TryWrite(f));
        var run = hub.RunSessionAsync((type, payload, _) =>
        {
            lock (sent)
            {
                sent.Add((type, Encoding.UTF8.GetString(payload.Span)));
            }

            return ValueTask.CompletedTask;
        }, ch.Reader, CancellationToken.None);
        for (var i = 0; i < 1200 && !run.IsCompleted && ch.Reader.Count > 0; i++)
        {
            await Task.Delay(25);
        }

        if (run.IsCompleted)
        {
            var f = frames[^(ch.Reader.Count + 1)];
            var text = Encoding.UTF8.GetString(f.Payload.Span);
            Assert.Fail($"つながりが切れた。最後に読んだ枠: {(MessageType)f.Type} {text[..Math.Min(300, text.Length)]}\n{run.Exception}");
        }

        // 押したままの物を離し、打っている途中の物が終わってから、正しい枠を送る
        await Task.Delay(300);
        int Count(MessageType type, string json)
        {
            lock (sent)
            {
                return sent.Count(s => s.Type == type && s.Json == json);
            }
        }

        ch.Writer.TryWrite(new Frame((byte)MessageType.MixerSet, MessageJson.Serialize(new MixerSetMsg("chrome.exe", Volume: 77))));
        ch.Writer.TryWrite(new Frame((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg("b1", 987654321))));
        for (var i = 0; i < 200 && Count(MessageType.ButtonResult, "{\"pressId\":987654321,\"ok\":true}") == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, Count(MessageType.ButtonResult, "{\"pressId\":987654321,\"ok\":true}"));
        Assert.Equal(0.77f, _audio.SessionSets[^1].Volume!.Value, 3);
        ch.Writer.Complete();
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        // でたらめな中身に引かれて、余計な事をしていない
        Assert.All(_opener.Opened, a => Assert.Equal(Target, a.Target));
        Assert.All(_audio.SessionSets, s => Assert.True(s.Id is "a" or "b" && (s.Volume is null || s.Volume is >= 0 and <= 1), $"{s}"));
        Assert.All(_audio.MasterSets, s => Assert.True(s.Volume is null || s.Volume is >= 0 and <= 1, $"{s}"));
        Assert.All(_media.Asked, a => Assert.True(a.Command is "playPause" or "next" or "prev" or "seek" && a.Position >= 0, $"{a}"));
        var allowed = new[] { "settings.json", "settings.json.bak" };
        Assert.All(Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories), p =>
            Assert.True(allowed.Contains(Path.GetFileName(p)) || (Path.GetDirectoryName(p) == Path.Combine(_dir, "photos") && p.EndsWith(".jpg", StringComparison.Ordinal)), p));
        lock (sent)
        {
            Assert.All(sent, s => Assert.DoesNotContain("Secret", s.Json, StringComparison.Ordinal)); // 開く先を端末へ教えない
        }
    }
}
