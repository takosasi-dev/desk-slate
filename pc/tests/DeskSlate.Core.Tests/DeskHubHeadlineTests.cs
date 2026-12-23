// 目玉の 4 機能(2026-11-29)を DeskHub のセッションで確かめる: Features の新しい 3 項目、ButtonLive の状態、ButtonArt と Art の印(絵は 1 回だけ)、
// NowPlaying と NowPlayingArt、MediaCommand、TextSend(打つ・クリップボード)と TextResult、ClipboardGet と ClipboardText、門番の断り方、ログに中身を出さない事。
// 下の口は全部偽(注入しない・クリップボードに触らない・曲を読まない)。送った枠は送り口の偽で受ける。
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubHeadlineTests : IDisposable
{
    private const string Secret = "ひみつの文";

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-hub-headline-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeMic _mic = new();
    private readonly FakeClipboard _clip = new();
    private readonly FakeNowPlaying _media = new();
    private readonly FakeIcons _icons = new();
    private readonly List<string> _logs = [];
    private readonly List<string> _trace = [];
    private readonly List<(MessageType Type, byte[] Payload)> _sent = [];
    private string? _foreground = "notepad.exe";

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DeskHub Hub(Settings settings, DeskServices? services = null)
    {
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new NoRunners(), new NoRunners(), _keys, _clock,
            l =>
            {
                lock (_logs)
                {
                    _logs.Add(l);
                }
            },
            () => _foreground);
        hub.Trace += l =>
        {
            lock (_trace)
            {
                _trace.Add(l);
            }
        };
        hub.Attach(services ?? new DeskServices(Mic: _mic, NowPlaying: _media, Icons: _icons, Clipboard: _clip));
        return hub;
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, payload.ToArray()));
        }

        return ValueTask.CompletedTask;
    }

    private List<(MessageType Type, byte[] Payload)> All()
    {
        lock (_sent)
        {
            return [.. _sent];
        }
    }

    private List<byte[]> Raw(MessageType type) => All().Where(s => s.Type == type).Select(s => s.Payload).ToList();

    private List<string> Json(MessageType type) => Raw(type).Select(Encoding.UTF8.GetString).ToList();

    private (ChannelWriter<Frame> Writer, Task Run) Live(DeskHub hub)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        return (ch.Writer, hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None));
    }

    private static Frame F<T>(MessageType type, T msg) => new((byte)type, MessageJson.Serialize(msg));

    /// <param name="skip">前に来た物を何件飛ばすか(同じ形の古い物に当たらないように)。</param>
    private async Task<T> WaitFor<T>(MessageType type, Func<T, bool> match, int skip = 0, int timeoutMs = 4000)
    {
        for (var i = 0; i < timeoutMs / 10; i++)
        {
            if (Raw(type).Skip(skip).Select(p => MessageJson.Deserialize<T>(p)).FirstOrDefault(match) is { } hit)
            {
                return hit;
            }

            await Task.Delay(10);
        }

        throw new Xunit.Sdk.XunitException($"{type} が来ない");
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    private Task<TextResultMsg> TextResult(long id) => WaitFor<TextResultMsg>(MessageType.TextResult, r => r.SendId == id);

    private Task<ClipboardTextMsg> ClipText(long id) => WaitFor<ClipboardTextMsg>(MessageType.ClipboardText, r => r.RequestId == id);

    private async Task Close(ChannelWriter<Frame> writer, Task run)
    {
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task Features_は許可を変えたら送り直し_新しい項目は真の時だけ書く()
    {
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);
        await WaitFor<FeaturesMsg>(MessageType.Features, _ => true);
        Assert.Equal("""{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false}""", Json(MessageType.Features)[0]);

        await hub.UpdateAsync(s => s with { AllowKeyActions = true, AllowRemoteEnter = true, AllowClipboardRead = true });
        Assert.Equal("""{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false,"typeText":true,"typeEnter":true,"clipRead":true}""", Json(MessageType.Features)[1]);
        Assert.Contains("SENT Features panel=true mixer=true dashboard=true scan=true pad=true typeText=true typeEnter=true clipRead=true panic=false", _trace);

        await hub.UpdateAsync(s => s with { Features = s.Features with { Pad = false } }); // パッドのオフで 3 つとも消える
        Assert.Equal("""{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":false,"panic":false}""", Json(MessageType.Features)[2]);

        await hub.UpdateAsync(s => s with { ScriptTimeoutSec = 30 }); // 関係の無い設定では送らない
        Assert.Equal(3, Json(MessageType.Features).Count);
        await Close(writer, run);
    }

    [Fact]
    public async Task ButtonLive_の状態はつないだ直後に全部_変わった物だけ_やめたら偽を_1_回()
    {
        _mic.Value = false;
        _media.Info = new("Sample Song", "Sample Artist", true);
        var panel = Of(
            Button("mic", new AudioAction { Target = "mic", Command = "toggleMute" }) with { Live = "mute:mic" },
            Button("song", new MediaAction()) with { Live = "media" },
            Button("cpu", new MediaAction()) with { Live = "cpu" });
        var hub = Hub(new Settings { Panel = panel });
        var (writer, run) = Live(hub);

        var first = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, _ => true);
        Assert.Equal(new Dictionary<string, bool> { ["mic"] = false, ["song"] = true }, first.States);
        Assert.Equal("Sample Song", first.Values["song"]);

        _mic.Value = true;
        var second = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, m => m.States is { } st && st.GetValueOrDefault("mic"));
        Assert.Equal(new Dictionary<string, bool> { ["mic"] = true }, second.States);
        Assert.Equal(new Dictionary<string, string> { ["mic"] = "MUTE" }, second.Values);

        var sent = Raw(MessageType.ButtonLive).Count;
        await hub.UpdateAsync(s => s with { Panel = s.Panel with { Pages = [s.Panel.Pages[0] with { Buttons = [.. s.Panel.Pages[0].Buttons.Select(b => b.Id == "mic" ? b with { Live = "cpu" } : b)] }] } });
        var third = await WaitFor<ButtonLiveMsg>(MessageType.ButtonLive, m => m.States is { } st && st.ContainsKey("mic"), sent);
        Assert.Equal(new Dictionary<string, bool> { ["mic"] = false }, third.States);
        Assert.Contains("SENT ButtonLive values=1 states=1", _trace); // 値と状態の中身は出さない
        await Close(writer, run);

        var json = Json(MessageType.ButtonLive);
        Assert.DoesNotContain(json, j => j.Contains("\"states\":{}", StringComparison.Ordinal)); // 変わった状態が無ければ states を書かない
    }

    private static byte[] Png(byte n) => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, n];

    private static string Mark(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png))[..16];

    [Fact]
    public async Task アプリの絵は並びより先に送り_同じ絵はセッションの間_1_回だけ()
    {
        _icons.Pngs[@"C:\a\a.exe"] = Png(1);
        _icons.Pngs[@"C:\b\b.exe"] = Png(2);
        _icons.Pngs[@"C:\big\big.exe"] = new byte[DeskHub.MaxButtonArtBytes + 1];
        PanelButtonDef App(string id, string target) => Button(id, new OpenAction { Kind = "app", Target = target }) with { Icon = PanelLimits.ExeIcon };
        var hub = Hub(new Settings { Panel = Of(App("a", @"C:\a\a.exe"), App("a2", @"C:\A\A.EXE"), App("big", @"C:\big\big.exe"), App("none", @"C:\none.exe"), Button("k", Keys("F5"))) });
        var (writer, run) = Live(hub);
        await WaitFor<PanelLayoutMsg>(MessageType.PanelLayout, _ => true);

        var types = All().Select(s => s.Type).Where(t => t is MessageType.ButtonArt or MessageType.PanelLayout).ToList();
        Assert.Equal([MessageType.ButtonArt, MessageType.PanelLayout], types);
        var art = Raw(MessageType.ButtonArt).Single();
        Assert.Equal(Mark(Png(1)), Convert.ToHexStringLower(art[..8]));
        Assert.Equal(Png(1), art[8..]);
        var buttons = MessageJson.Deserialize<PanelLayoutMsg>(Raw(MessageType.PanelLayout)[0]).Pages[0].Buttons;
        Assert.Equal([Mark(Png(1)), Mark(Png(1)), null, null, null], buttons.Select(b => b.Art));
        Assert.All(buttons.Take(4), b => Assert.Null(b.Icon)); // 取れない絵は絵なし・記号なし
        Assert.DoesNotContain(Json(MessageType.PanelLayout), j => j.Contains("a.exe", StringComparison.OrdinalIgnoreCase));

        // 並びを変えて送り直しても、送った絵は送らない。新しい絵だけ送る
        await hub.UpdateAsync(s => s with { Panel = Of(App("a", @"C:\a\a.exe") with { Label = "変えた" }, App("b", @"C:\b\b.exe")) });
        Assert.Equal(2, Raw(MessageType.PanelLayout).Count);
        Assert.Equal([Mark(Png(1)), Mark(Png(2))], Raw(MessageType.ButtonArt).Select(p => Convert.ToHexStringLower(p[..8])));

        await Close(writer, run);

        // 次のセッションでは全部送り直す
        lock (_sent)
        {
            _sent.Clear();
        }

        (writer, run) = Live(hub);
        await WaitFor<PanelLayoutMsg>(MessageType.PanelLayout, _ => true);
        Assert.Equal(2, Raw(MessageType.ButtonArt).Count);
        await Close(writer, run);
    }

    [Fact]
    public async Task 再生中の曲は絵を先に送り_同じなら送らず_オフにしたら空を_1_回送って読まない()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2];
        _media.Info = new("Sample Song", "Sample Artist", true, 1000, 180_000, jpeg);
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);

        var msg = await WaitFor<NowPlayingMsg>(MessageType.NowPlaying, _ => true);
        Assert.Equal("""{"title":"Sample Song","artist":"Sample Artist","playing":true,"positionMs":1000,"durationMs":180000,"artId":1}""", Json(MessageType.NowPlaying)[0]);
        var order = All().Select(s => s.Type).Where(t => t is MessageType.NowPlaying or MessageType.NowPlayingArt).ToList();
        Assert.Equal([MessageType.NowPlayingArt, MessageType.NowPlaying], order);
        var art = Raw(MessageType.NowPlayingArt)[0];
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(art));
        Assert.Equal(jpeg, art[4..]);
        Assert.Equal(1u, msg.ArtId);

        await Task.Delay(1500); // 変わらなければ送らない(時計は止めてある)
        Assert.Single(Raw(MessageType.NowPlaying));

        await hub.UpdateAsync(s => s with { NowPlayingEnabled = false });
        await WaitFor<NowPlayingMsg>(MessageType.NowPlaying, m => m.Title.Length == 0);
        var reads = _media.Reads;
        await Task.Delay(1500);
        Assert.Equal(reads, _media.Reads);
        Assert.Equal(2, Raw(MessageType.NowPlaying).Count);
        await Close(writer, run);

        Assert.DoesNotContain(_trace.Concat(_logs), l => l.Contains("Sample", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 再生の操作はメディアのボタンと同じ門番で_断りは_Reject_で返す()
    {
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("next")));
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("shutdown")));
        var unknown = await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.UnknownKey);
        Assert.Equal(0x5A, unknown.ForType);
        Assert.Equal(0xB0, _keys.Calls.Single()[0].Code);

        _foreground = null; // 前面が分からなければ止める側に倒す。直に頼んでも受けないアプリなら断る
        _media.Takes = false;
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("prev")));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.BlockedApp);
        Assert.Equal(["prev 0"], _media.Asked);

        _foreground = "notepad.exe";
        await hub.SetPanicAsync(true);
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("prev")));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.Panic);
        Assert.Single(_keys.Calls);
        await Close(writer, run);
    }

    [Fact]
    public async Task 入力を送らないアプリが前面なら_キーを送らずに再生中のアプリへ直に頼む()
    {
        var hub = Hub(new Settings { BlockedApps = ["game.exe"] });
        var (writer, run) = Live(hub);
        _foreground = "game.exe";
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("playPause")));
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("shutdown"))); // 知らない操作は頼まない
        await WaitFor<RejectMsg>(MessageType.Reject, r => r is { ForType: 0x5A, Reason: Reasons.BlockedApp });
        await Until(() => !_media.Asked.IsEmpty);
        Assert.Equal(["playPause 0"], _media.Asked);

        _foreground = "notepad.exe"; // ふつうのアプリなら、今までどおりキー
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("next")));
        await Until(() => _keys.Calls.Count == 1);
        Assert.Single(_media.Asked);

        await hub.SetPanicAsync(true); // 非常停止と機能のオフは、直に頼む物にも効く
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", 1000)));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.Panic);
        await hub.SetPanicAsync(false);
        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", 1000)));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.Disabled);
        Assert.Single(_media.Asked);
        Assert.Single(_keys.Calls);
        await Close(writer, run);
    }

    [Fact]
    public async Task 再生中のアプリが返らなくても_次の操作を受ける()
    {
        using var gate = new ManualResetEventSlim();
        _media.OnAsk = () => gate.Wait(TimeSpan.FromSeconds(8));
        var (writer, run) = Live(Hub(new Settings()));
        try
        {
            writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", 1000)));
            writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("next")));
            await Until(() => _keys.Calls.Count == 1);
            Assert.False(gate.IsSet);
        }
        finally
        {
            gate.Set();
        }

        await Close(writer, run);
    }

    [Fact]
    public async Task 位置を移す頼みはアプリへ直に送り_実物の位置を送り直す()
    {
        _media.Info = new("Sample Song", "Sample Artist", false, 1000, 180_000, CanSeek: true); // 止めている間は、位置のずれでは送り直されない
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);
        await WaitFor<NowPlayingMsg>(MessageType.NowPlaying, m => m.CanSeek == true);

        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek"))); // 位置の無い物・負の位置は知らない操作
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", -1)));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r.Reason == Reasons.UnknownKey);
        Assert.Empty(_media.Asked);

        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", 90_000)));
        await Until(() => !_media.Asked.IsEmpty);
        Assert.Equal(["seek 90000"], _media.Asked);
        await Task.Delay(1500); // アプリが動くまでの間は送り直さない(時計は止めてある)
        Assert.Single(Raw(MessageType.NowPlaying));
        _clock.NowUs += 2_600_000;
        await Until(() => Raw(MessageType.NowPlaying).Count == 2);

        _media.Takes = false; // 受けないアプリなら、断って、すぐ元の位置を送り直す
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("seek", 60_000)));
        await WaitFor<RejectMsg>(MessageType.Reject, r => r is { ForType: 0x5A, Reason: Reasons.NotFound });
        await Until(() => Raw(MessageType.NowPlaying).Count == 3);
        Assert.Empty(_keys.Calls);
        await Close(writer, run);
    }

    [Fact]
    public async Task 端末で打つ文は門番と_Enter_の許可を見て_1_文字ずつ打つ()
    {
        var hub = Hub(new Settings { AllowKeyActions = true, ScanKeyIntervalMs = 0 });
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(1, "aあ", "type")));
        Assert.True((await TextResult(1)).Ok);
        Assert.Equal([(InputKind.Unicode, (ushort)'a'), (InputKind.Unicode, (ushort)'あ')], _keys.Calls.Select(c => (c[0].Kind, c[0].Code)));

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(2, "a\nb", "type")));
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(3, "a", "type", Enter: true)));
        Assert.Equal(Reasons.Disabled, (await TextResult(2)).Reason); // 改行は allowRemoteEnter が要る(1 文字も打たない)
        Assert.Equal(Reasons.Disabled, (await TextResult(3)).Reason);
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(20, "a\rb", "type"))); // 改行の抜け道(CR・行の区切り)も同じく断る
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(21, "a" + (char)0x2028 + "b", "type")));
        Assert.Equal(Reasons.Disabled, (await TextResult(20)).Reason);
        Assert.Equal(Reasons.Disabled, (await TextResult(21)).Reason);
        Assert.Equal(2, _keys.Calls.Count);

        await hub.UpdateAsync(s => s with { AllowRemoteEnter = true });
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(4, "a\tb", "type", Enter: true)));
        Assert.True((await TextResult(4)).Ok);
        Assert.Equal([(InputKind.Unicode, (ushort)'a'), (InputKind.Key, (ushort)0x09), (InputKind.Unicode, (ushort)'b'), (InputKind.Key, (ushort)0x0D)],
            _keys.Calls.Skip(2).Select(c => (c[0].Kind, c[0].Code)));

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(5, new string('x', TextAction.MaxLength + 1), "type")));
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(6, new string('\n', TextAction.MaxKeys + 1), "type")));
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(7, "", "type")));
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(8, "a", "shell")));
        Assert.Equal(Reasons.TooLong, (await TextResult(5)).Reason);
        Assert.Equal(Reasons.TooLong, (await TextResult(6)).Reason);
        Assert.Equal(Reasons.NotTypable, (await TextResult(7)).Reason);
        Assert.Equal(Reasons.NotTypable, (await TextResult(8)).Reason);
        Assert.Equal(6, _keys.Calls.Count);

        await hub.UpdateAsync(s => s with { AllowKeyActions = false });
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(9, "a", "type")));
        Assert.Equal(Reasons.Disabled, (await TextResult(9)).Reason);

        await hub.UpdateAsync(s => s with { AllowKeyActions = true, BlockedApps = ["notepad.exe"] });
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(10, "a", "type")));
        Assert.Equal(Reasons.BlockedApp, (await TextResult(10)).Reason);
        await Close(writer, run);
    }

    [Fact]
    public async Task 打っている途中の非常停止でそこで止め_枠が埋まっていれば_busy()
    {
        var scan = new ScanService(new FakeKeys(), _clip, () => new Settings(), _ => { });
        var hub = Hub(new Settings { AllowKeyActions = true, ScanKeyIntervalMs = 0 }, new DeskServices(Scan: scan));
        _keys.OnSend = () =>
        {
            if (_keys.Calls.Count == 2)
            {
                _ = hub.SetPanicAsync(true); // 設定は同期で変わる
            }
        };
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(1, "abcd", "type")));
        Assert.Equal(Reasons.Panic, (await TextResult(1)).Reason);
        Assert.Equal(2, _keys.Calls.Count);

        _keys.OnSend = null;
        await hub.SetPanicAsync(false);
        Assert.True(scan.Slot.TryEnter()); // 読み取り・ボタンの打ち込みの途中
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(2, "a", "type")));
        Assert.Equal(Reasons.Busy, (await TextResult(2)).Reason);
        scan.Slot.Exit();
        await Close(writer, run);
    }

    [Fact]
    public async Task クリップボードに入れるは長さと書けたかを返し_キーの動作のオフでは断らない()
    {
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(1, Secret, "clipboard")));
        Assert.True((await TextResult(1)).Ok);
        Assert.Equal([Secret], _clip.Texts);

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(2, new string('x', TypePlanner.MaxClipboardLength + 1), "clipboard")));
        Assert.Equal(Reasons.TooLong, (await TextResult(2)).Reason);
        _clip.Result = false;
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(3, "x", "clipboard")));
        Assert.Equal(Reasons.WriteFailed, (await TextResult(3)).Reason);

        await hub.UpdateAsync(s => s with { Features = s.Features with { Pad = false } });
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(4, "x", "clipboard")));
        Assert.Equal(Reasons.Disabled, (await TextResult(4)).Reason);
        await Close(writer, run);

        Assert.DoesNotContain(_trace.Concat(_logs), l => l.Contains(Secret, StringComparison.Ordinal));
        Assert.Contains("text clipboard ok chars=5", _logs);
    }

    [Fact]
    public async Task クリップボードを読むのは許した時だけで_4096_文字で切り_読めなければ_not_found()
    {
        _clip.Text = Secret;
        var hub = Hub(new Settings());
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(1)));
        await ClipText(1);
        Assert.Equal("""{"requestId":1,"ok":false,"reason":"disabled"}""", Json(MessageType.ClipboardText)[0]);
        Assert.Equal(0, _clip.Reads); // 許していなければ読まない

        await hub.UpdateAsync(s => s with { AllowClipboardRead = true });
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(2)));
        Assert.Equal(new ClipboardTextMsg(2, true, Secret), await ClipText(2));

        _clip.Text = new string('a', 4095) + "😀" + "b";
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(3)));
        Assert.Equal(4095, (await ClipText(3)).Text!.Length); // サロゲートの組の間では切らない

        _clip.Text = "";
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(4)));
        Assert.Equal(new ClipboardTextMsg(4, true, ""), await ClipText(4));

        _clip.Text = null;
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(5)));
        Assert.Equal(new ClipboardTextMsg(5, false, Reason: Reasons.NotFound), await ClipText(5));

        await hub.SetPanicAsync(true);
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(6)));
        Assert.Equal(Reasons.Panic, (await ClipText(6)).Reason);
        await Close(writer, run);

        Assert.DoesNotContain(_trace.Concat(_logs), l => l.Contains(Secret, StringComparison.Ordinal));
        Assert.Contains("SENT ClipboardText ok=true", _trace);
    }

    [Fact]
    public async Task 非常停止の間は_4_機能とも端末からの操作を断る()
    {
        var hub = Hub(new Settings { Panic = true, AllowKeyActions = true, AllowClipboardRead = true });
        var (writer, run) = Live(hub);

        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(1, "a", "type")));
        writer.TryWrite(F(MessageType.TextSend, new TextSendMsg(2, "a", "clipboard")));
        writer.TryWrite(F(MessageType.ClipboardGet, new ClipboardGetMsg(3)));
        writer.TryWrite(F(MessageType.MediaCommand, new MediaCommandMsg("next")));
        Assert.Equal(Reasons.Panic, (await TextResult(1)).Reason);
        Assert.Equal(Reasons.Panic, (await TextResult(2)).Reason);
        Assert.Equal(Reasons.Panic, (await ClipText(3)).Reason);
        await WaitFor<RejectMsg>(MessageType.Reject, r => r is { ForType: 0x5A, Reason: Reasons.Panic });
        Assert.Empty(_keys.Calls);
        Assert.Empty(_clip.Texts);
        Assert.Equal(0, _clip.Reads);
        await Close(writer, run);
    }
}
