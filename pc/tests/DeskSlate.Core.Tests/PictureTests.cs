// ボタンに出す自分の画像(2026-12-22): しまう・読む時の突き合わせ、受けない PNG、並びに名前を載せないこと、トグルの 2 つの側、書き出しと読み込み。
// PNG は頭(大きさ)だけ本物の形の偽。画像を直す所(画面)と、端末での見え方はここでは見ない。
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PictureTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-pictures-").FullName;
    private readonly PictureStore _store;

    public PictureTests() => _store = new PictureStore(Icons);

    private string Icons => Path.Combine(_dir, "icons");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static byte[] Png(byte n, uint w = 144, uint h = 144, int length = 60)
    {
        var p = new byte[length];
        byte[] head = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
        head.CopyTo(p, 0);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(16), w);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(20), h);
        p[^1] = n;
        return p;
    }

    private static PanelButtonDef B(string id, string? icon, ButtonAction? action = null) => Button(id, action ?? Keys("F5")) with { Icon = icon };

    [Fact]
    public void しまった画像は_印の名前のファイルになり_同じ物は_1_つだけ()
    {
        var icon = _store.Save(Png(1));
        Assert.Equal("img:" + PictureStore.MarkOf(Png(1)), icon);
        Assert.Equal(icon, _store.Save(Png(1)));
        Assert.Equal([PictureStore.MarkOf(Png(1)) + ".png"], Directory.GetFiles(Icons).Select(Path.GetFileName));
        Assert.Equal(Png(1), new PictureStore(Icons).Read(PanelLimits.PictureOf(icon)!)); // 起動し直しても読める
    }

    [Theory]
    [InlineData(257, 10, 60)]
    [InlineData(10, 257, 60)]
    [InlineData(0, 10, 60)]
    [InlineData(65535, 65535, 60)] // 小さなファイルに巨大な絵
    [InlineData(144, 144, 64 * 1024 + 1)]
    [InlineData(144, 144, 24)]
    public void 端末へ送れない_PNG_は受けない(uint w, uint h, int length)
    {
        Assert.False(PictureStore.IsUsable(Png(1, w, h, length)));
        Assert.Throws<ArgumentException>(() => _store.Save(Png(1, w, h, length)));
        Assert.False(Directory.Exists(Icons));
    }

    [Fact]
    public void PNG_でない物は受けず_上限ちょうどは受ける()
    {
        Assert.False(PictureStore.IsUsable(new byte[100]));
        var other = Png(1);
        other[12] = (byte)'X'; // 最初の塊が IHDR でない
        Assert.False(PictureStore.IsUsable(other));
        Assert.True(PictureStore.IsUsable(Png(1, 256, 256, 64 * 1024)));
    }

    [Fact]
    public void 中身を変えられた物_無い物_場所を指す印は_読まない()
    {
        var mark = PictureStore.MarkOf(Png(1));
        Directory.CreateDirectory(Icons);
        File.WriteAllBytes(Path.Combine(Icons, mark + ".png"), Png(2)); // 印と中身が違う
        File.WriteAllBytes(Path.Combine(_dir, "x.png"), Png(3));
        Assert.Null(_store.Read(mark));
        Assert.Null(_store.Read(PictureStore.MarkOf(Png(9))));
        Assert.Null(_store.Read(@"..\x"));
        File.WriteAllBytes(Path.Combine(Icons, mark + ".png"), Png(1)); // 後から正しい物が置かれたら読む
        Assert.Equal(Png(1), _store.Read(mark));
    }

    [Fact]
    public void 記号の値は_img_と_16_桁だけ()
    {
        Assert.Equal("0123456789abcdef", PanelLimits.PictureOf("img:0123456789abcdef"));
        Assert.All(new[] { null, "exe", "play", "img:", "img:0123456789ABCDEF", "img:0123456789abcde", "img:0123456789abcdef0", "img:../../secrets.png", "img:0123456789abcdef\n", " img:0123456789abcdef" }, v => Assert.Null(PanelLimits.PictureOf(v)));
        Assert.Null(PanelRules.CheckLooks(B("a", "img:0123456789abcdef")));
        Assert.Equal("bad_icon", PanelRules.CheckLooks(B("a", "img:0123456789abcdef\n")));
        Assert.Equal("bad_icon", PanelRules.CheckLooks(B("a", "img:x")));
        var toggle = new ToggleAction { A = Keys("F5"), B = Keys("F6"), IconB = "img:0123456789abcdef" };
        Assert.Null(PanelRules.CheckToggle(toggle));
    }

    [Fact]
    public async Task 端末へは_絵を先に送り_名前は送らず_トグルは今の側の絵を出す()
    {
        var (a, b, lit) = (Png(1), Png(2), Png(3));
        var (ia, ib, il) = (_store.Save(a), _store.Save(b), _store.Save(lit));
        ToggleAction Toggle(bool on, string? icon) => new() { A = Keys("F5"), B = Keys("F6"), On = on, IconB = icon };
        var panel = Of(
            B("plain", ia),
            B("off", ia, Toggle(false, ib)),
            B("on", ia, Toggle(true, ib)),
            B("on-name", ia, Toggle(true, "mic")),
            B("on-none", ia, Toggle(true, null)),
            B("live", ia, Toggle(true, il)) with { Live = "mute:mic" },
            B("live-name", ia, Toggle(true, "micOff")) with { Live = "mute:mic" },
            B("lost", "img:0123456789abcdef"),
            B("name", "play"));
        Assert.All(panel.ToLayout().Pages[0].Buttons, x => Assert.False(x.Icon?.StartsWith("img", StringComparison.Ordinal) == true || x.OnIcon?.StartsWith("img", StringComparison.Ordinal) == true));

        var (sent, trace) = await Session(panel);
        var layout = MessageJson.Deserialize<PanelLayoutMsg>(sent.Last(s => s.Type == MessageType.PanelLayout).Payload).Pages[0].Buttons.ToDictionary(x => x.Id, x => (x.Icon, x.Art, x.OnIcon, x.OnArt));
        var (ma, mb, ml) = (PictureStore.MarkOf(a), PictureStore.MarkOf(b), PictureStore.MarkOf(lit));
        Assert.Equal((null, ma, null, null), layout["plain"]);
        Assert.Equal((null, ma, null, null), layout["off"]);
        Assert.Equal((null, mb, null, null), layout["on"]);
        Assert.Equal(("mic", null, null, null), layout["on-name"]);
        Assert.Equal((null, ma, null, null), layout["on-none"]);
        Assert.Equal((null, ma, null, ml), layout["live"]);
        Assert.Equal((null, ma, "micOff", null), layout["live-name"]);
        Assert.Equal((null, null, null, null), layout["lost"]); // ファイルの無い画像は、絵も記号も無し
        Assert.Equal(("play", null, null, null), layout["name"]);
        var arts = sent.Where(s => s.Type == MessageType.ButtonArt).Select(s => Convert.ToHexStringLower(s.Payload[..8])).ToList();
        Assert.Equal([ma, mb, ml], arts); // 同じ絵は 1 回
        Assert.True(sent.FindIndex(s => s.Type == MessageType.PanelLayout) > sent.FindLastIndex(s => s.Type == MessageType.ButtonArt));
        Assert.DoesNotContain(trace, l => l.Contains(ma, StringComparison.Ordinal));
    }

    private async Task<(List<(MessageType Type, byte[] Payload)> Sent, List<string> Trace)> Session(Panel panel)
    {
        var sent = new List<(MessageType Type, byte[] Payload)>();
        var trace = new List<string>();
        var hub = new DeskHub(new Settings { Panel = panel }, new SettingsStore(Path.Combine(_dir, "settings.json"), new FixedClock()), new NoRunners(), new NoRunners(), new FakeKeys(), new FixedClock(), _ => { }, () => "notepad.exe");
        hub.Trace += l =>
        {
            lock (trace)
            {
                trace.Add(l);
            }
        };
        hub.Attach(new DeskServices(Pictures: _store.Read));
        var frames = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync((type, payload, _) =>
        {
            lock (sent)
            {
                sent.Add((type, payload.ToArray()));
            }

            return ValueTask.CompletedTask;
        }, frames.Reader, CancellationToken.None);
        frames.Writer.Complete();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        return (sent, trace);
    }

    [Fact]
    public void 書き出しに画像の中身が入り_ほかの_PC_でも出せる()
    {
        var (a, b) = (Png(1), Png(2));
        var panel = Of(B("1", _store.Save(a)), B("2", _store.Save(a)), B("3", "play", new ToggleAction { A = Keys("F5"), B = Keys("F6"), IconB = _store.Save(b) }), B("4", "img:0123456789abcdef"));
        Assert.DoesNotContain("pictures", PanelFile.Export(panel), StringComparison.Ordinal);
        Assert.Equal(PanelFile.Export(Of(B("1", "play"))), PanelFile.Export(Of(B("1", "play")), _store.Read)); // 画像が無ければ今までと同じ形
        var json = PanelFile.Export(panel, _store.Read);

        var there = new PictureStore(Path.Combine(_dir, "there"));
        var loaded = PanelFile.Import(json);
        Assert.Equal(PanelFile.Export(panel), PanelFile.Export(loaded));
        var pictures = PanelFile.PicturesIn(json, loaded);
        Assert.Equal([a, b], pictures);
        Assert.Equal([loaded.Pages[0].Buttons[0].Icon, ((ToggleAction)loaded.Pages[0].Buttons[2].Action).IconB], pictures.Select(there.Save));
        Assert.Equal(a, there.Read(PictureStore.MarkOf(a)));
    }

    [Fact]
    public void 読み込みでは_印と合わない中身_使っていない物_送れない物を捨てる()
    {
        var (a, b) = (Png(1), Png(2));
        var panel = Of(B("1", _store.Save(a)), B("2", _store.Save(b)), B("3", "img:" + PictureStore.MarkOf(Png(3, 9999, 9999))), B("4", "img:" + PictureStore.MarkOf(Png(4))), B("5", "img:" + PictureStore.MarkOf(Png(5))));
        var json = JsonNode.Parse(PanelFile.Export(panel, _store.Read))!.AsObject();
        json["pictures"] = new JsonObject
        {
            [PictureStore.MarkOf(a)] = Convert.ToBase64String(a),
            [PictureStore.MarkOf(b)] = Convert.ToBase64String(a), // 中身が違う
            [PictureStore.MarkOf(Png(3, 9999, 9999))] = Convert.ToBase64String(Png(3, 9999, 9999)), // 大きすぎる
            [PictureStore.MarkOf(Png(4))] = "これは Base64 ではない",
            [PictureStore.MarkOf(Png(5))] = 5,
            [PictureStore.MarkOf(Png(6))] = Convert.ToBase64String(Png(6)), // 使っていない
        };
        Assert.Equal([a], PanelFile.PicturesIn(json.ToJsonString(), panel));
        json["pictures"] = "x";
        Assert.Empty(PanelFile.PicturesIn(json.ToJsonString(), panel));
        Assert.Empty(PanelFile.PicturesIn(PanelFile.Export(panel), panel));
        Assert.Throws<JsonException>(() => PanelFile.Import("[]"));
    }

    [Fact]
    public void 同じ名前が_2_つある書き出しは_壊れたファイルとして断る()
    {
        var a = Png(1);
        var panel = Of(B("1", _store.Save(a)));
        var json = PanelFile.Export(panel, _store.Read);
        var entry = $"\"{PictureStore.MarkOf(a)}\": ";
        Assert.Single(PanelFile.PicturesIn(json, panel));
        Assert.Equal(2, json.Split(entry).Length);
        foreach (var bad in new[] { "{ \"pages\": []," + json[1..], json.Replace(entry, entry + "\"\", " + entry, StringComparison.Ordinal) })
        {
            Assert.Throws<JsonException>(() => PanelFile.PicturesIn(bad, panel)); // 読み込みの画面が受けるのは JsonException だけ
        }
    }
}
