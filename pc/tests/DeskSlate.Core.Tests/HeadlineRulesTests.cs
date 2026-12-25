// 目玉の 4 機能(2026-11-29)の Core の純粋な決まり: 並びの On*・記号の exe、PanelRules の running: と exe、ボタンの値と状態、
// トグルの次の側を実際の状態で決めること、開く・app の FocusIfRunning、再生中の曲の「変わった時だけ」、タイル media、古い形のまま書かない項目。
// 曲の題・クリップボードの文は偽の物だけを使う。
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

/// <summary>偽の再生中の曲(読んだ回数を数える)。</summary>
internal sealed class FakeNowPlaying : INowPlaying
{
    private int _reads;

    public NowPlayingInfo? Info { get; set; }

    /// <summary>直に頼まれた物と、その返事。</summary>
    public ConcurrentQueue<string> Asked { get; } = new();

    public bool Takes { get; set; } = true;

    /// <summary>頼まれるたびに呼ぶ(返ってこないアプリのまね)。</summary>
    public Action? OnAsk { get; set; }

    public Task<bool> ControlAsync(string command, long positionMs)
    {
        Asked.Enqueue(command + " " + positionMs);
        OnAsk?.Invoke();
        return Task.FromResult(Takes);
    }

    public int Reads => Volatile.Read(ref _reads);

    public NowPlayingInfo? Current
    {
        get
        {
            Interlocked.Increment(ref _reads);
            return Info;
        }
    }
}

/// <summary>偽のアイコン(場所 → PNG。無い場所は null)。読んだ場所を覚える。</summary>
internal sealed class FakeIcons : IIconSource
{
    public Dictionary<string, byte[]> Pngs { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Asked { get; } = [];

    public byte[]? PngFor(string exePath)
    {
        lock (Asked)
        {
            Asked.Add(exePath);
        }

        return Pngs.GetValueOrDefault(exePath);
    }
}

/// <summary>偽の窓を前へ出す口(前面を変えない)。</summary>
internal sealed class FakeFocus : IWindowFocus
{
    public bool Result { get; set; }

    public List<string> Calls { get; } = [];

    /// <summary>閉じる口の答え(null は窓が無い)。</summary>
    public bool? CloseResult { get; set; } = true;

    public List<string> Closed { get; } = [];

    public bool Focus(string exe)
    {
        Calls.Add(exe);
        return Result;
    }

    public bool? Close(string exe)
    {
        Closed.Add(exe);
        return CloseResult;
    }
}

public class HeadlineRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 3, 4, 0, TimeSpan.Zero);

    private static PanelButtonDef ExeButton(string id, string target) =>
        Button(id, new OpenAction { Kind = "app", Target = target }) with { Icon = PanelLimits.ExeIcon };

    private static ToggleAction Toggle(string? labelB = "B", string? colorB = "red", string? iconB = "mute", bool on = false) =>
        new() { A = new MediaAction { Command = "next" }, B = new MediaAction { Command = "prev" }, LabelB = labelB, ColorB = colorB, IconB = iconB, On = on };

    [Fact]
    public void 状態を持つ_Live_の付いたトグルは_A_の見た目と_On_の見た目を並べ_On_を見ない()
    {
        var panel = Of(
            Button("t", Toggle(on: true), "A") with { Live = "mute:mic" },
            Button("half", Toggle(labelB: null, colorB: "green", iconB: null), "A") with { Live = "running:code.exe" },
            Button("plain", Toggle(on: true), "A"),
            Button("media", new MediaAction(), "曲") with { Live = "media" });

        var b = panel.ToLayout().Pages[0].Buttons;

        Assert.Equal(new PanelButton("t", 0, 0, "A", "blue", "play", OnLabel: "B", OnColor: "red", OnIcon: "mute"), b[0]);
        Assert.Equal(new PanelButton("half", 0, 1, "A", "blue", "play", OnColor: "green"), b[1]); // B の項目が null なら On* も書かない
        Assert.Equal(new PanelButton("plain", 0, 2, "B", "red", "mute"), b[2]); // 状態の無いトグルは今までどおり On で B の見た目
        Assert.Equal(new PanelButton("media", 0, 3, "曲", "blue", "play"), b[3]); // トグルでないボタンは On* を書かない
    }

    [Fact]
    public void 記号の_exe_は並びに載せず_古い形のボタンは新しい項目を書かない()
    {
        var panel = Of(ExeButton("app", @"C:\Tools\x.exe"), Button("k", Keys("F5")));

        var json = JsonNode.Parse(Encoding.UTF8.GetString(MessageJson.Serialize(panel.ToLayout())))!;
        var buttons = json["pages"]![0]!["buttons"]!.AsArray();

        Assert.Null(buttons[0]!["icon"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"id":"k","row":0,"col":1,"label":"ボタン","color":"blue","icon":"play"}"""), buttons[1]));
        Assert.DoesNotContain("x.exe", json.ToJsonString(), StringComparison.Ordinal); // exe の場所は送らない
    }

    [Fact]
    public void FocusIfRunning_は偽なら設定に書かない()
    {
        var json = SettingsStore.Serialize(new Settings { Panel = Of(Button("o", new OpenAction { Kind = "app", Target = @"C:\x.exe" })) });
        Assert.DoesNotContain("focusIfRunning", json, StringComparison.Ordinal);

        var on = SettingsStore.Serialize(new Settings { Panel = Of(Button("o", new OpenAction { Kind = "app", Target = @"C:\x.exe", FocusIfRunning = true })) });
        Assert.True(JsonNode.Parse(on)!["panel"]!["pages"]![0]!["buttons"]![0]!["action"]!["focusIfRunning"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("running:code.exe", null)]
    [InlineData("running:Code.exe", "live_source")]
    [InlineData("running:", "live_source")]
    [InlineData(@"running:C:\x\code.exe", "live_source")]
    [InlineData("running:code", "live_source")]
    [InlineData("media", null)]
    [InlineData("medias", "live_source")]
    public void ボタンに出す値の_running_は_exe_名の形_media_は決まった名前(string live, string? expected)
    {
        Assert.Equal(expected, PanelRules.CheckLive(live));
    }

    [Fact]
    public void 記号の_exe_は開く_app_のボタンだけ()
    {
        Assert.Null(PanelRules.CheckLooks(ExeButton("a", @"C:\x.exe")));
        Assert.Equal("exe_icon", PanelRules.CheckLooks(Button("u", new OpenAction { Kind = "url", Target = "https://example.com/" }) with { Icon = PanelLimits.ExeIcon }));
        Assert.Equal("exe_icon", PanelRules.CheckLooks(Button("m", new MediaAction()) with { Icon = PanelLimits.ExeIcon }));
        Assert.Equal("label_too_long", PanelRules.CheckLooks(ExeButton("a", @"C:\x.exe") with { Label = new string('あ', 21) }));
        Assert.Equal("bad_icon", PanelRules.CheckToggle(Toggle(iconB: PanelLimits.ExeIcon))); // トグルの B の記号には使えない
        Assert.Empty(PanelRules.CheckPanel(Of(ExeButton("a", @"C:\x.exe") with { Live = "running:x.exe" })));
    }

    [Fact]
    public void 値と状態は元ごとに作り_running_は状態だけ_分からない状態は偽()
    {
        var media = new FakeNowPlaying { Info = new("一二三四五六七八九十一二三四五六七八九十超える", "歌手", true) };
        var s = new Settings
        {
            Panel = Of(
                Button("song", new MediaAction()) with { Live = "media" },
                Button("code", new MediaAction()) with { Live = "running:code.exe" },
                Button("game", new MediaAction()) with { Live = "running:game.exe" },
                Button("mic", new MediaAction()) with { Live = "mute:mic" },
                Button("clock", new MediaAction()) with { Live = "clock" }),
        };
        var x = new DeskServices(Mic: new FakeMic { Value = null }, NowPlaying: media, RunningExes: () => ["Code.exe", "explorer.exe"]);

        var snap = LiveValues.Snapshot(s, Now, x);

        Assert.Equal(["clock", "mic", "song"], snap.Values.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("一二三四五六七八九十一二三四五六七八九十", snap.Values["song"]);
        Assert.Equal(LiveValues.Missing, snap.Values["mic"]);
        Assert.Equal(new Dictionary<string, bool> { ["song"] = true, ["code"] = true, ["game"] = false, ["mic"] = false }, snap.States);
        Assert.Null(LiveValues.StateOf("mute:mic", s, x)); // トグルには「分からない」を渡す
        Assert.Null(LiveValues.StateOf("clock", s, x));
        Assert.True(LiveValues.StateOf("running:code.exe", s, x));
    }

    [Fact]
    public void 再生中の曲は_nowPlayingEnabled_が偽なら読まない_題が空なら値は無し()
    {
        var media = new FakeNowPlaying { Info = new("曲", "歌手", true) };
        var s = new Settings { NowPlayingEnabled = false, Panel = Of(Button("song", new MediaAction()) with { Live = "media" }) };

        var off = LiveValues.Snapshot(s, Now, new DeskServices(NowPlaying: media));
        Assert.Equal(0, media.Reads);
        Assert.Equal(LiveValues.Missing, off.Values["song"]);
        Assert.False(off.States["song"]);

        media.Info = new("", "", true);
        var empty = LiveValues.Snapshot(s with { NowPlayingEnabled = true }, Now, new DeskServices(NowPlaying: media));
        Assert.Equal(LiveValues.Missing, empty.Values["song"]);
        Assert.True(empty.States["song"]);
    }

    private static (PanelRunner Runner, FakeKeys Keys) Runner(Settings s, PanelExtras extras, FakeOpener? opener = null)
    {
        var keys = new FakeKeys();
        var runner = new PanelRunner(() => s, opener ?? new FakeOpener(), keys, new FakeScripts(), () => "notepad.exe", new FixedClock(), _ => { }) { Extras = extras };
        return (runner, keys);
    }

    [Fact]
    public async Task 状態を持つ_Live_の付いたトグルは実際の状態で側を決め_分からなければ_On()
    {
        var mic = new FakeMic { Value = true };
        var s = new Settings { Panel = Of(Button("t", Toggle()) with { Live = "mute:mic" }) };
        var (runner, keys) = Runner(s, new PanelExtras(LiveState: live => LiveValues.StateOf(live, s, new DeskServices(Mic: mic))));

        Assert.True((await runner.RunAsync(new ButtonPressMsg("t", 1), default)).Ok);
        Assert.Equal(0xB1, keys.Calls[^1][0].Code); // ミュート中 = On と同じ側 = B(prev)

        mic.Value = false;
        await runner.RunAsync(new ButtonPressMsg("t", 2), default);
        Assert.Equal(0xB0, keys.Calls[^1][0].Code); // A(next)

        mic.Value = null; // 分からない: On(偽)で A
        await runner.RunAsync(new ButtonPressMsg("t", 3), default);
        Assert.Equal(0xB0, keys.Calls[^1][0].Code);

        var button = s.Panel.Find("t")!.Value.Button;
        Assert.False(PanelRunner.IsOn(button, null));
        Assert.True(PanelRunner.IsOn(button with { Action = Toggle(on: true) }, _ => null));
        Assert.True(PanelRunner.IsOn(button, _ => true));
        Assert.False(PanelRunner.IsOn(button with { Live = "clock" }, _ => true)); // 状態を持たない元は見ない
    }

    [Fact]
    public async Task FocusIfRunning_は窓を前へ出せたら起動せず_出せなければ起動する()
    {
        var opener = new FakeOpener();
        var focus = new FakeFocus { Result = true };
        var s = new Settings
        {
            Panel = Of(
                Button("f", new OpenAction { Kind = "app", Target = @"C:\Windows\Notepad.EXE", FocusIfRunning = true }),
                Button("plain", new OpenAction { Kind = "app", Target = @"C:\Windows\notepad.exe" })),
        };
        var (runner, _) = Runner(s, new PanelExtras(Focus: focus), opener);

        Assert.True((await runner.RunAsync(new ButtonPressMsg("f", 1), default)).Ok);
        Assert.Equal(["notepad.exe"], focus.Calls);
        Assert.Empty(opener.Opened);

        focus.Result = false;
        Assert.True((await runner.RunAsync(new ButtonPressMsg("f", 2), default)).Ok);
        Assert.Single(opener.Opened);

        await runner.RunAsync(new ButtonPressMsg("plain", 3), default); // FocusIfRunning が偽なら口を呼ばない
        Assert.Equal(2, focus.Calls.Count);
        Assert.Equal(2, opener.Opened.Count);

        var (noFocus, _) = Runner(s, new PanelExtras(), opener); // 口が無ければ今までどおり起動する
        Assert.True((await noFocus.RunAsync(new ButtonPressMsg("f", 4), default)).Ok);
        Assert.Equal(3, opener.Opened.Count);
    }

    private static void None((byte[]? Art, NowPlayingMsg? Message) r)
    {
        Assert.Null(r.Art);
        Assert.Null(r.Message);
    }

    private static readonly byte[] Art1 = [0xFF, 0xD8, 0xFF, 1];
    private static readonly byte[] Art2 = [0xFF, 0xD8, 0xFF, 2];

    [Fact]
    public void 再生中の曲はつないだ直後に送り_変わった時だけ送り直す()
    {
        var t = new NowPlayingTracker();
        var info = new NowPlayingInfo("曲", "歌手", true, 10_000, 180_000, Art1);

        var (art, msg) = t.Next(info, 0);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(art!));
        Assert.Equal(Art1, art![4..]);
        Assert.Equal(new NowPlayingMsg("曲", "歌手", true, 10_000, 180_000, 1), msg);

        None(t.Next(info with { PositionMs = 11_000 }, 1_000_000)); // 時計どおりの進みでは送らない
        None(t.Next(info with { PositionMs = 13_900 }, 2_000_000)); // 見込み 12 秒から 1.9 秒のずれ
        var seek = t.Next(info with { PositionMs = 60_000 }, 3_000_000).Message; // シーク
        Assert.Equal(60_000, seek!.PositionMs);

        var paused = t.Next(info with { Playing = false, PositionMs = 61_000 }, 4_000_000).Message;
        Assert.False(paused!.Playing);
        None(t.Next(info with { Playing = false, PositionMs = 61_000 }, 9_000_000)); // 止まっている間は進めない
        t.Again(); // 端末が位置を動かした後: 変わっていなくても 1 回だけ送る
        Assert.Equal(61_000, t.Next(info with { Playing = false, PositionMs = 61_000 }, 9_100_000).Message!.PositionMs);
        None(t.Next(info with { Playing = false, PositionMs = 61_000 }, 9_200_000));

        var (art2, next) = t.Next(new NowPlayingInfo("次の曲", "歌手", true, 0, 200_000, Art2), 10_000_000);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(art2!));
        Assert.Equal(2u, next!.ArtId);
    }

    [Fact]
    public void 絵は_64_KiB_まで_無い時は_artId_を書かず_情報が無ければ空の題()
    {
        var t = new NowPlayingTracker();
        var (art, msg) = t.Next(new NowPlayingInfo("曲", "歌手", true, Art: new byte[NowPlayingTracker.MaxArtBytes + 1]), 0);
        Assert.Null(art);
        Assert.Null(msg!.ArtId);
        Assert.DoesNotContain("artId", Encoding.UTF8.GetString(MessageJson.Serialize(msg)), StringComparison.Ordinal);

        Assert.Equal(NowPlayingTracker.Empty, t.Next(null, 1).Message);
        Assert.Equal("""{"title":"","artist":"","playing":false}""", Encoding.UTF8.GetString(MessageJson.Serialize(NowPlayingTracker.Empty)));
        None(t.Next(null, 2));

        var longTitle = new string('a', 300);
        Assert.Equal(NowPlayingTracker.MaxText, t.Next(new NowPlayingInfo(longTitle, "", false), 3).Message!.Title.Length);
    }

    [Fact]
    public void 止めたら曲を送っていた時だけ空を_1_回_戻すと絵から送り直し番号は続ける()
    {
        var t = new NowPlayingTracker();
        Assert.Null(t.Stop());
        t.Next(new NowPlayingInfo("曲", "", true, Art: Art1), 0);
        Assert.Equal(NowPlayingTracker.Empty, t.Stop());
        Assert.Null(t.Stop());

        var (art, msg) = t.Next(new NowPlayingInfo("曲", "", true, Art: Art1), 1);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(art!));
        Assert.Equal(2u, msg!.ArtId);
    }

    private static DashInputs Inputs(NowPlayingInfo? media, bool enabled = true) =>
        new(null, new Dictionary<string, DiskSample>(), new SensorStatus("disabled", new Dictionary<string, double>()), false, [], new QuakeStatus(false, false, [], null), media, enabled);

    [Fact]
    public void タイル_media_は文字だけで_再生中は_ok_止めていれば_unknown()
    {
        var b = new TileBuilder();
        var tile = new DashTileDef { Id = "m", Kind = "media", Title = "曲" };
        Assert.Contains("media", DashLimits.Kinds);
        Assert.Null(DashRules.CheckTile(tile));
        Assert.Equal(new DashTileData("ok", Text: "曲 — 歌手"), b.Build(tile, Inputs(new("曲", "歌手", true))));
        Assert.Equal(new DashTileData("unknown", Text: "曲"), b.Build(tile, Inputs(new("曲", "", false))));
        Assert.Equal("unavailable", b.Build(tile, Inputs(null)).State);
        Assert.Equal(new DashTileData("unavailable", Text: "無効"), b.Build(tile, Inputs(new("曲", "歌手", true), enabled: false)));
    }

    [Fact]
    public void 新しい項目は無い時に書かず_古い端末と同じ形のまま()
    {
        Assert.Equal("""{"values":{}}""", Encoding.UTF8.GetString(MessageJson.Serialize(new ButtonLiveMsg(new Dictionary<string, string>()))));
        Assert.Equal("""{"panel":true,"mixer":true,"dashboard":true,"scan":true,"pad":true,"panic":false}""", Encoding.UTF8.GetString(MessageJson.Serialize(DeskHub.FeaturesOf(new Settings()))));
        Assert.Null(DeskHub.FeaturesOf(new Settings { AllowRemoteEnter = true, AllowClipboardRead = true, Features = new Features { Pad = false } }).TypeEnter);
        Assert.Null(DeskHub.FeaturesOf(new Settings { AllowRemoteEnter = true }).TypeEnter); // キーの動作も要る
        Assert.Equal(new FeaturesMsg(true, true, true, true, true, false, true, true, true),
            DeskHub.FeaturesOf(new Settings { AllowKeyActions = true, AllowRemoteEnter = true, AllowClipboardRead = true }));
    }
}
