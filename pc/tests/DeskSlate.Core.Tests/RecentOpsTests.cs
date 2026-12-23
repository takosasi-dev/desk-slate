// 最近の操作(PC の状態の画面)を確かめる。前半は RecentOps だけ: まとめ方(10 秒・別の物が挟まる・2 本のフェーダー)、50 件、消す、名前の直し方。
// 後半は DeskHub を通して: 断った押下が理由つきで入る、名前は PC の側の物だけ、写真は 1 枚 1 回、非常停止、パッドは入れない、中身を 1 文字も持たない(INV-11)。
// 下の口は全部偽(注入しない・起動しない・音の設定とクリップボードに触らない)。
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class RecentOpsTests
{
    private readonly FixedClock _clock = new();

    /// <summary>単調の時計と壁の時計を、同じだけ進める。</summary>
    private void Wait(double seconds)
    {
        _clock.NowUs += (long)(seconds * 1_000_000);
        _clock.UtcNow += TimeSpan.FromSeconds(seconds);
    }

    private static IEnumerable<(string Kind, string? Name, string Result, int Count)> Rows(RecentOps ops) => ops.Items.Select(o => (o.Kind, o.Name, o.Result, o.Count));

    [Fact]
    public void 続けて同じ物は_1_件にまとめて_回数を増やし時刻を新しくする()
    {
        var ops = new RecentOps(_clock);
        ops.Add("a", "名前");
        Wait(9);
        ops.Add("a", "名前");
        Wait(10); // 前の 1 回から 10 秒ちょうど(最初の 1 回からは 19 秒)
        ops.Add("a", "名前");

        var one = Assert.Single(ops.Items);
        Assert.Equal(new RecentOp(1, _clock.UtcNow, "a", "名前", RecentOps.Ok, null, 3), one); // 番号は最初の物のまま

        Wait(10.001);
        ops.Add("a", "名前");
        Assert.Equal([("a", "名前", "ok", 1), ("a", "名前", "ok", 3)], Rows(ops));
        Assert.Equal([2, 1], ops.Items.Select(o => o.Id));
    }

    [Fact]
    public void まとめる間は_壁の時計が動いても変わらない()
    {
        var ops = new RecentOps(_clock);
        ops.Add("a");
        _clock.UtcNow += TimeSpan.FromHours(3); // 時刻合わせ
        ops.Add("a");
        Assert.Equal(2, Assert.Single(ops.Items).Count);
        _clock.UtcNow -= TimeSpan.FromHours(3);
        _clock.NowUs += 11_000_000;
        ops.Add("a");
        Assert.Equal(2, ops.Items.Count);
    }

    [Fact]
    public void 別の物が挟まる_名前_結果_終了コードが違うと_まとめない()
    {
        var ops = new RecentOps(_clock);
        ops.Add("a", "x");
        ops.Add("b", "x"); // 種類
        ops.Add("a", "x"); // 挟まった
        ops.Add("a", "y"); // 名前
        ops.Add("a", "y", Reasons.Busy); // 結果
        ops.Add("a", "y", Reasons.ExitCode, 1);
        ops.Add("a", "y", Reasons.ExitCode, 2); // 終了コード

        Assert.Equal(
            [("a", "y", "exit_code", 1), ("a", "y", "exit_code", 1), ("a", "y", "busy", 1), ("a", "y", "ok", 1), ("a", "x", "ok", 1), ("b", "x", "ok", 1), ("a", "x", "ok", 1)],
            Rows(ops));
        Assert.Equal([2, 1], ops.Items.Take(2).Select(o => o.ExitCode));
    }

    [Fact]
    public void 新しい順で_50_件まで_古い物から落ちる()
    {
        var ops = new RecentOps(_clock);
        for (var i = 0; i < 60; i++)
        {
            ops.Add("a", $"n{i}");
        }

        Assert.Equal(RecentOps.Max, ops.Items.Count);
        Assert.Equal("n59", ops.Items[0].Name);
        Assert.Equal("n10", ops.Items[^1].Name);
    }

    [Fact]
    public void 二本のフェーダーを同時に動かしても_2_行に収まる()
    {
        var ops = new RecentOps(_clock);
        ops.Add(RecentKinds.Scan);
        for (var i = 0; i < 100; i++)
        {
            Wait(0.05);
            ops.Add(RecentKinds.Volume, "Discord");
            ops.Add(RecentKinds.MasterVolume);
        }

        Assert.Equal([(RecentKinds.MasterVolume, null, "ok", 100), (RecentKinds.Volume, "Discord", "ok", 100), (RecentKinds.Scan, null, "ok", 1)], Rows(ops));

        // 音量のほかは、続いていなければまとめない(消音を交互に押した順が読める)
        ops.Add(RecentKinds.Mute, "Discord");
        ops.Add(RecentKinds.Unmute, "Discord");
        ops.Add(RecentKinds.Mute, "Discord");
        ops.Add(RecentKinds.Volume, "Discord"); // 消音が挟まったので新しい行
        Assert.Equal([RecentKinds.Volume, RecentKinds.Mute, RecentKinds.Unmute, RecentKinds.Mute, RecentKinds.MasterVolume], ops.Items.Take(5).Select(o => o.Kind));
    }

    [Fact]
    public void 消すと空になり_変わるたびに知らせ_名前の制御文字は空白にする()
    {
        var ops = new RecentOps(_clock);
        var changed = 0;
        ops.Changed += () => changed++;
        ops.Add("a", " 1 行目\r\n2 行目\t");
        ops.Add("a", "\n ");
        Assert.Equal([null, "1 行目  2 行目"], ops.Items.Select(o => o.Name));
        Assert.Equal(2, changed);

        ops.Clear();
        Assert.Empty(ops.Items);
        Assert.Equal(3, changed);
        ops.Add("a", new string('長', 200));
        Assert.Equal(64, ops.Items[0].Name!.Length);
    }
}

public sealed class DeskHubRecentTests : IDisposable
{
    // 中身の印。どれも最近の操作に出てはいけない
    private const string ScanMark = "ZqScanMark", TypedMark = "ZqTypedMark", SetMark = "ZqClipSetMark", GetMark = "ZqClipGetMark",
        TitleMark = "ZqTitleMark", ArtistMark = "ZqArtistMark", OutputMark = "ZqOutputMark", ScriptMark = "ZqScriptMark.ps1", SaveMark = "ZqSaveMark", IdMark = "ZqIdMark", PhotoMark = "ZqPhotoMark";

    private sealed class Desk : IAudioDevice
    {
        public string Default { get; private set; } = "spk";
        public bool Stuck { get; set; }

        public AudioSnapshot Read() => new(true, Default, 0.5f, false, [FakeAudio.S("s1", "discord.exe", 0.4f, active: true)], Default == "spk" ? "Speakers" : "ヘッドホン");

        public void SetMaster(float? volume, bool? muted)
        {
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
        }

        public IReadOnlyList<AudioOutput> Outputs() => [new("spk", "Speakers"), new("ear", "ヘッドホン")];

        public bool SetDefault(string deviceId)
        {
            if (!Stuck)
            {
                Default = deviceId;
            }

            return !Stuck;
        }
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-recent-").FullName;
    private readonly TempScript _script = new(ScriptMark);
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeOpener _opener = new();
    private readonly FakeScripts _scripts = new() { ExitAtOnce = true, OutputHead = OutputMark };
    private readonly FakeClipboard _clipboard = new() { Text = GetMark };
    private readonly FakeMic _mic = new();
    private readonly FakeNowPlaying _media = new() { Info = new NowPlayingInfo(TitleMark, ArtistMark, true) };
    private readonly FakeDelay _delay = new(); // スクリプトの時間切れを待たせない
    private readonly Desk _desk = new();
    private readonly List<string> _log = [];
    private string? _foreground = "notepad.exe";
    private PanelRunner? _runner;

    public void Dispose()
    {
        _script.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Settings Sample() => new()
    {
        AllowKeyActions = true,
        AllowScriptActions = true,
        AllowClipboardRead = true,
        PhotoDir = Path.Combine(_dir, "photos"),
        MixerPresets = [new MixerPreset { Id = "p1", Name = "夜", DeviceId = "ear", DeviceName = "ヘッドホン", MasterVolume = 20 }],
        Panel = Of(
            Button("open", new OpenAction { Kind = "app", Target = @"C:\Secret\tool.exe" }, "開く物"),
            Button("keys", Keys("F5"), "更新"),
            Button("blank", new MediaAction { Command = "next" }, ""),
            Button("script", _script.Approved(), "片付け"),
            Button("toggle", new ToggleAction { A = new MediaAction { Command = "mute" }, B = new MediaAction { Command = "mute" } }, "消す"),
            Button("hold", new KeysAction { Hold = true, Steps = [new KeyStep { Key = "F9" }] }, "話す")),
    };

    private DeskHub Hub(Settings settings)
    {
        void Log(string l)
        {
            lock (_log)
            {
                _log.Add(l);
            }
        }

        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), new NoRunners(), _keys, _clock, Log, () => _foreground);
        _runner = new PanelRunner(() => hub.Settings, _opener, hub.Keys, _scripts, () => _foreground, _clock, Log, _delay.Delay);
        hub.Attach(new DeskServices(
            Mixer: new MixerService(_desk, () => hub.Settings, Log, []) { Save = hub.UpdateAsync, Mic = _mic },
            Pad: new PadTranslator(hub.Keys, () => hub.Settings, _clock),
            Scan: new ScanService(hub.Keys, _clipboard, () => hub.Settings, Log, (_, _) => Task.CompletedTask),
            Photo: new PhotoReceiver(() => hub.Settings, _clipboard, _clock, Log),
            Mic: _mic,
            Hold: new HoldKeys(hub.Keys, () => hub.Settings, () => _foreground, _clock, Log, _runner.Slot),
            NowPlaying: _media,
            Clipboard: _clipboard));
        return hub;
    }

    private static Frame F<T>(MessageType type, T msg) => new((byte)type, MessageJson.Serialize(msg));

    private static Frame Press(string id, long pressId = 1) => F(MessageType.ButtonPress, new ButtonPressMsg(id, pressId));

    private async Task Session(DeskHub hub, params Frame[] frames)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        foreach (var f in frames)
        {
            ch.Writer.TryWrite(f);
        }

        ch.Writer.Complete();
        await hub.RunSessionAsync((_, _, _) => ValueTask.CompletedTask, ch.Reader, CancellationToken.None);
    }

    /// <summary>古い順の (種類, 名前, 結果)。</summary>
    private static List<(string Kind, string? Name, string Result)> Rows(DeskHub hub) => [.. hub.Recent.Items.Reverse().Select(o => (o.Kind, o.Name, o.Result))];

    /// <summary>枠を 1 つずつ(前の結果が入ってから)流し、入った行を返す。</summary>
    private async Task<List<(string Kind, string? Name, string Result)>> Each(DeskHub hub, params Frame[] frames)
    {
        foreach (var f in frames)
        {
            await Session(hub, f); // 終わりに、走っている押下の結果まで待つ
        }

        return Rows(hub);
    }

    private static Frame[] Photo(uint id, byte[] photo)
    {
        var chunk = new byte[8 + photo.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, id);
        photo.CopyTo(chunk, 8);
        return
        [
            F(MessageType.PhotoBegin, new PhotoBeginMsg(id, photo.Length, Convert.ToHexStringLower(SHA256.HashData(photo)))),
            new Frame((byte)MessageType.PhotoChunk, chunk),
            F(MessageType.PhotoEnd, new PhotoEndMsg(id)),
        ];
    }

    [Fact]
    public async Task 通ったボタンは_ラベルと種類で入り_ラベルが空なら名前は無い()
    {
        var hub = Hub(Sample());
        var rows = await Each(hub, Press("open"), Press("keys"), Press("blank"), Press("script"), Press("toggle"), F(MessageType.ButtonHold, new ButtonHoldMsg("hold", 9, true)));
        Assert.Equal(
        [
            ("button_open", "開く物", "ok"), ("button_keys", "更新", "ok"), ("button_media", null, "ok"),
            ("button_script", "片付け", "ok"), ("button_toggle", "消す", "ok"), ("button_keys", "話す", "ok"),
        ], rows);
        Assert.All(hub.Recent.Items, o => Assert.Equal(_clock.UtcNow, o.At));
    }

    [Fact]
    public async Task 断った押下も_理由つきで入る()
    {
        var hub = Hub(Sample() with { AllowKeyActions = false, AllowScriptActions = false });
        await Each(hub, Press("keys"), Press("script"), Press(IdMark), F(MessageType.ButtonHold, new ButtonHoldMsg("hold", 9, true)));
        await hub.UpdateAsync(s => s with { AllowKeyActions = true });
        _foreground = null; // 前面のアプリが分からない
        await Each(hub, Press("keys"), F(MessageType.ButtonHold, new ButtonHoldMsg("hold", 10, true)));
        _foreground = "notepad.exe";
        await hub.SetPanicAsync(true);
        var rows = await Each(hub, Press("open"));
        Assert.Equal(
        [
            ("button_keys", "更新", "disabled"), ("button_script", "片付け", "disabled"), ("button_unknown", null, "unknown_button"), ("button_keys", "話す", "disabled"),
            ("button_keys", "更新", "blocked_app"), ("button_keys", "話す", "blocked_app"),
            ("panic_on", null, "ok"), ("button_open", "開く物", "panic"),
        ], rows);
    }

    [Fact]
    public async Task 途中の_2_回目は_busy_スクリプトの失敗は終了コードまで入る()
    {
        using var gate = new ManualResetEventSlim();
        _opener.OnOpen = _ => gate.Wait(TimeSpan.FromSeconds(8));
        var hub = Hub(Sample());
        var run = Session(hub, Press("open", 1), Press("open", 2));
        for (var i = 0; i < 300 && hub.Recent.Items.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal([("button_open", "開く物", "busy")], Rows(hub));
        gate.Set();
        await run;
        Assert.Equal(("button_open", "開く物", "ok"), Rows(hub)[^1]);

        _scripts.ExitAtOnce = false;
        var scripts = Session(hub, Press("script", 3));
        for (var i = 0; i < 300 && _scripts.Processes.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        _scripts.Processes.Single().Exit.SetResult(3);
        await scripts;
        var last = hub.Recent.Items[0];
        Assert.Equal(("button_script", "片付け", Reasons.ExitCode, 3), (last.Kind, last.Name, last.Result, last.ExitCode));
    }

    [Fact]
    public async Task 送る前に端末が切れても_結果は残る()
    {
        var hub = Hub(Sample());
        var ch = Channel.CreateUnbounded<Frame>();
        ch.Writer.TryWrite(Press("keys"));
        ch.Writer.Complete();
        await Assert.ThrowsAsync<IOException>(() => hub.RunSessionAsync(
            (type, _, _) => type == MessageType.ButtonResult ? throw new IOException("切れた") : ValueTask.CompletedTask, ch.Reader, CancellationToken.None));
        Assert.Equal([("button_keys", "更新", "ok")], Rows(hub));
    }

    [Fact]
    public async Task ミキサーは_PC_の行と一覧の名前で入り_今は無いアプリと切り替わらないマイクも分かる()
    {
        var hub = Hub(Sample());
        var ear = MixerService.OutputMark("ear");
        await Each(hub,
            F(MessageType.MixerSet, new MixerSetMsg("discord.exe", Volume: 30)),
            F(MessageType.MixerSet, new MixerSetMsg("discord.exe", Volume: 31)),
            F(MessageType.MixerSet, new MixerSetMsg("master", Volume: 31)),
            F(MessageType.MixerSet, new MixerSetMsg("discord.exe", Muted: true)),
            F(MessageType.MixerSet, new MixerSetMsg("master", Muted: false)),
            F(MessageType.MixerSet, new MixerSetMsg(IdMark, Volume: 31)),
            F(MessageType.MixerSet, new MixerSetMsg("mic", Muted: true)),
            F(MessageType.MixerSet, new MixerSetMsg("mic", Volume: 3)), // マイクに音量は無い。何もしないので入れない
            F(MessageType.MixerSet, new MixerSetMsg("discord.exe")));
        _mic.Result = false;
        await Each(hub, F(MessageType.MixerSet, new MixerSetMsg("mic", Muted: false)));
        Assert.Equal(
        [
            ("volume", "discord", "ok"), ("master_volume", null, "ok"), ("mute", "discord", "ok"), ("master_unmute", null, "ok"), ("volume", null, "not_found"),
            ("mic_mute", null, "ok"), ("mic_unmute", null, "write_failed"),
        ], Rows(hub));
        Assert.Equal(2, hub.Recent.Items[^1].Count);

        hub.Recent.Clear();
        await Each(hub,
            F(MessageType.MixerPreset, new MixerPresetMsg("p1")), F(MessageType.MixerUndo, new MixerUndoMsg()), F(MessageType.MixerUndo, new MixerUndoMsg()),
            F(MessageType.MixerPresetSave, new MixerPresetSaveMsg(SaveMark)), F(MessageType.MixerPresetSave, new MixerPresetSaveMsg(" ")),
            F(MessageType.MixerOutput, new MixerOutputMsg(ear)), F(MessageType.MixerOutput, new MixerOutputMsg(IdMark)), F(MessageType.MixerPreset, new MixerPresetMsg(IdMark)));
        _desk.Stuck = true;
        await Each(hub, F(MessageType.MixerOutput, new MixerOutputMsg(MixerService.OutputMark("spk"))));
        await hub.UpdateAsync(s => s with { Features = s.Features with { Mixer = false } });
        await Each(hub, F(MessageType.MixerPreset, new MixerPresetMsg("p1")), F(MessageType.MixerSet, new MixerSetMsg("discord.exe", Volume: 30)));
        Assert.Equal(
        [
            ("preset", "夜", "ok"), ("preset_undo", null, "ok"), ("preset_undo", null, "not_found"), ("preset_save", null, "ok"), ("preset_save", null, "empty"),
            ("output", "ヘッドホン", "ok"), ("output", null, "not_found"), ("preset", null, "not_found"), ("output", "Speakers", "write_failed"),
            ("preset", "夜", "disabled"), ("volume", "discord", "disabled"),
        ], Rows(hub));
    }

    [Fact]
    public async Task 写真は_始まりで断っても_1_枚に_1_回だけ入る()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 1, 2, 3];
        var hub = Hub(Sample());
        await Session(hub, Photo(1, jpeg));
        await Session(hub, Photo(2, [1, 2, 3, 4]));
        await hub.UpdateAsync(s => s with { Features = s.Features with { Scan = false } });
        hub.Recent.Add("間", null); // まとめられないように
        await Session(hub, [.. Photo(3, jpeg), .. Photo(4, jpeg)]);
        Assert.Equal([("photo", null, "ok"), ("photo", null, "not_jpeg"), ("間", null, "ok"), ("photo", null, "disabled")], Rows(hub));
        Assert.Equal(2, hub.Recent.Items[0].Count); // 2 枚分
    }

    [Fact]
    public async Task 非常停止は端末からでも_PC_からでも_1_回ずつ入り_パッドは入れない()
    {
        var hub = Hub(Sample());
        await hub.SetPanicAsync(true);
        await hub.SetPanicAsync(true); // 変わっていない
        await hub.UpdateAsync(s => s with { AllowPowerActions = true }); // 非常停止と関係の無い変更
        await hub.SetPanicAsync(false);
        await Session(hub, new Frame((byte)MessageType.PadInput, (byte[])[1, 0, 1, 0, 1]), new Frame((byte)MessageType.PadInput, (byte[])[9, 9, 9]));
        await hub.SetPanicAsync(true);
        await Session(hub, new Frame((byte)MessageType.PadInput, (byte[])[1, 0, 1, 0, 1]));
        Assert.Equal([("panic_on", null, "ok"), ("panic_off", null, "ok"), ("panic_on", null, "ok")], Rows(hub));
    }

    [Fact]
    public async Task 長く押した時は_その動作の種類で入り_長押し専用の短い押下は理由つき()
    {
        var hub = Hub(Sample() with
        {
            Panel = Of(
                Button("b", new MediaAction { Command = "next" }, "次の曲") with { LongAction = new OpenAction { Kind = "app", Target = @"C:\Secret\tool.exe" } },
                Button("only", Keys("F5"), "更新") with { LongOnly = true }),
        });
        Frame Long(string id, long pressId) => F(MessageType.ButtonPress, new ButtonPressMsg(id, pressId, true));
        Assert.Equal(
        [
            ("button_media", "次の曲", "ok"), ("button_open", "次の曲", "ok"), ("button_keys", "更新", Reasons.LongPress), ("button_keys", "更新", "ok"),
        ], await Each(hub, Press("b"), Long("b", 2), Press("only", 3), Long("only", 4)));
        await hub.SetPanicAsync(true);
        Assert.Equal(("button_open", "次の曲", "panic"), (await Each(hub, Long("b", 5)))[^1]); // 門番で断った物も、長く押した時の種類で
    }

    [Fact]
    public async Task 再生中のアプリへ直に頼んだ操作も_返事のとおりに入る()
    {
        var hub = Hub(Sample() with { BlockedApps = ["notepad.exe"] });
        await Each(hub, F(MessageType.MediaCommand, new MediaCommandMsg("next")));
        _media.Takes = false;
        var rows = await Each(hub, F(MessageType.MediaCommand, new MediaCommandMsg("next")), F(MessageType.MediaCommand, new MediaCommandMsg("seek", 1000)));
        Assert.Equal([("media", null, "ok"), ("media", null, "blocked_app"), ("media", null, "not_found")], rows);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task INV11_中身を_1_文字も持たない()
    {
        var hub = Hub(Sample());
        byte[] photo = [0xFF, 0xD8, 0xFF, .. Encoding.ASCII.GetBytes(PhotoMark)];
        await Each(hub,
            Press("open"), Press("script"),
            F(MessageType.ScanText, new ScanTextMsg(1, "QR_CODE", ScanMark)), F(MessageType.ScanText, new ScanTextMsg(2, "QR_CODE", ScanMark + "打てない")),
            F(MessageType.TextSend, new TextSendMsg(3, TypedMark, "type", false)), F(MessageType.TextSend, new TextSendMsg(4, TypedMark + "\n", "type", false)),
            F(MessageType.TextSend, new TextSendMsg(5, SetMark, "clipboard", false)), F(MessageType.TextSend, new TextSendMsg(6, TypedMark, IdMark, false)),
            F(MessageType.ClipboardGet, new ClipboardGetMsg(7)),
            F(MessageType.MediaCommand, new MediaCommandMsg("next")), F(MessageType.MediaCommand, new MediaCommandMsg(IdMark)),
            F(MessageType.MixerPresetSave, new MixerPresetSaveMsg(SaveMark)), F(MessageType.MixerSet, new MixerSetMsg(IdMark, Volume: 1)), Press(IdMark));
        await Session(hub, Photo(8, photo));
        await hub.UpdateAsync(s => s with { ScanMode = "clipboard", AllowClipboardRead = false });
        await Each(hub, F(MessageType.ScanText, new ScanTextMsg(9, "QR_CODE", ScanMark)), F(MessageType.ClipboardGet, new ClipboardGetMsg(10)));

        // 中身は偽の口まで届いている(届いていなければ検査にならない)
        Assert.Contains(SetMark, _clipboard.Texts);
        Assert.Contains(ScanMark, _clipboard.Texts);
        Assert.True(_keys.Calls.Count > ScanMark.Length + TypedMark.Length);
        Assert.Contains(_runner!.Recent, r => r.OutputHead == OutputMark);
        Assert.Equal(SaveMark, hub.Settings.MixerPresets[^1].Name);

        Assert.Equal(
        [
            ("button_open", "開く物", "ok"), ("button_script", "片付け", "ok"), ("scan", null, "ok"), ("scan", null, "not_typable"),
            ("text", null, "ok"), ("text", null, "disabled"), ("clip_set", null, "ok"), ("text", null, "not_typable"), ("clip_get", null, "ok"),
            ("media", null, "ok"), ("media", null, "unknown_key"), ("preset_save", null, "ok"), ("volume", null, "not_found"), ("button_unknown", null, "unknown_button"),
            ("photo", null, "ok"), ("scan", null, "ok"), ("clip_get", null, "disabled"),
        ], Rows(hub));

        var all = JsonSerializer.Serialize(hub.Recent.Items);
        string log;
        lock (_log)
        {
            log = string.Join("\n", _log);
        }

        foreach (var mark in new[] { "Zq", "Secret", ".jpg", "DeskSlate_", _script.Path })
        {
            Assert.DoesNotContain(mark, all, StringComparison.OrdinalIgnoreCase);
        }

        // 最近の操作はログへ書かない: ログに名前(ラベル)が出ない
        Assert.DoesNotContain("片付け", log, StringComparison.Ordinal);
        Assert.DoesNotContain("開く物", log, StringComparison.Ordinal);
    }
}
