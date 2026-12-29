// docs\test-vectors の共通ベクタ(Android の単体テストも同じ物を読む)を、Core の実装で確かめる。
// pairing の期待値は、実装とは別に SHA-256 を直接呼んで仕様の式どおりに計算した値とも比べる。
// TabSpan のテスト(takosasi-dev/tab-span b656208)から写した(仕様書 D-2・§8.9)。映像とタッチの分は除いた。
// frames.json は TabSpan の物から、Hello に app を足して decoder を除いた物。hex は JSON の文字から計算した(C# の実装を通していない)。
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public class VectorTests
{
    private static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "test-vectors", name))).RootElement;

    private static byte[] Hex(JsonElement e, string key) => Convert.FromHexString(e.GetProperty(key).GetString()!);

    [Fact]
    public async Task frames_の枠を符号化と読み取りの両方で確かめる()
    {
        var frames = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("payloadHex", out _)).ToList();
        Assert.True(frames.Count >= 8);
        foreach (var e in frames)
        {
            var type = (byte)e.GetProperty("type").GetInt32();
            var payload = Hex(e, "payloadHex");
            var encoded = Hex(e, "encodedHex");

            Assert.Equal(encoded, FrameCodec.Encode(type, payload));
            using var s = new MemoryStream(encoded);
            var f = await FrameCodec.ReadAsync(s, default);
            Assert.Equal(type, f!.Value.Type);
            Assert.Equal(payload, f.Value.Payload.ToArray());
            Assert.Null(await FrameCodec.ReadAsync(s, default));

            AssertPayloadRoundTrips(type, payload);
        }
    }

    // 中身の型で読み、書き直すとバイトまで同じになる(キーの名前と並び、null を書かないこと、エスケープ)
    private static void AssertPayloadRoundTrips(byte type, byte[] payload)
    {
        byte[]? again = (MessageType)type switch
        {
            MessageType.Hello => Messages.ToJson(Messages.FromJson<HelloMsg>(payload)),
            MessageType.HelloAck => Messages.ToJson(Messages.FromJson<HelloAckMsg>(payload)),
            MessageType.PairRequest => Messages.ToJson(Messages.FromJson<PairRequestMsg>(payload)),
            MessageType.PairChallenge => Messages.ToJson(Messages.FromJson<PairChallengeMsg>(payload)),
            MessageType.PairAccept => Messages.ToJson(Messages.FromJson<PairAcceptMsg>(payload)),
            MessageType.PairReject or MessageType.Bye => Messages.ToJson(Messages.FromJson<ReasonMsg>(payload)),
            MessageType.Notice => Messages.ToJson(Messages.FromJson<NoticeMsg>(payload)),
            MessageType.Ping => Messages.Ping(Messages.ParsePing(payload)),
            MessageType.Pong => PongAgain(payload),
            MessageType.Features => MessageJson.Serialize(MessageJson.Deserialize<FeaturesMsg>(payload)),
            MessageType.Reject => MessageJson.Serialize(MessageJson.Deserialize<RejectMsg>(payload)),
            MessageType.PanelLayout => MessageJson.Serialize(MessageJson.Deserialize<PanelLayoutMsg>(payload)),
            MessageType.ButtonPress => MessageJson.Serialize(MessageJson.Deserialize<ButtonPressMsg>(payload)),
            MessageType.ButtonResult => MessageJson.Serialize(MessageJson.Deserialize<ButtonResultMsg>(payload)),
            MessageType.ShowPage => MessageJson.Serialize(MessageJson.Deserialize<ShowPageMsg>(payload)),
            MessageType.ButtonLive => MessageJson.Serialize(MessageJson.Deserialize<ButtonLiveMsg>(payload)),
            MessageType.ShowTab => MessageJson.Serialize(MessageJson.Deserialize<ShowTabMsg>(payload)),
            MessageType.AutoScreen => MessageJson.Serialize(MessageJson.Deserialize<AutoScreenMsg>(payload)),
            MessageType.TimerDone => MessageJson.Serialize(MessageJson.Deserialize<TimerDoneMsg>(payload)),
            MessageType.DialSet => MessageJson.Serialize(MessageJson.Deserialize<DialSetMsg>(payload)),
            MessageType.DialTurn => MessageJson.Serialize(MessageJson.Deserialize<DialTurnMsg>(payload)),
            MessageType.MixerState => MessageJson.Serialize(MessageJson.Deserialize<MixerStateMsg>(payload)),
            MessageType.MixerSet => MessageJson.Serialize(MessageJson.Deserialize<MixerSetMsg>(payload)),
            MessageType.MixerPreset => MessageJson.Serialize(MessageJson.Deserialize<MixerPresetMsg>(payload)),
            MessageType.MixerUndo => MessageJson.Serialize(MessageJson.Deserialize<MixerUndoMsg>(payload)),
            MessageType.MixerPresetSave => MessageJson.Serialize(MessageJson.Deserialize<MixerPresetSaveMsg>(payload)),
            MessageType.MixerOutput => MessageJson.Serialize(MessageJson.Deserialize<MixerOutputMsg>(payload)),
            MessageType.MixerWatch => MessageJson.Serialize(MessageJson.Deserialize<MixerWatchMsg>(payload)),
            MessageType.DashData => MessageJson.Serialize(MessageJson.Deserialize<DashDataMsg>(payload)),
            MessageType.DashLayout => MessageJson.Serialize(MessageJson.Deserialize<DashLayoutMsg>(payload)),
            MessageType.ScanText => MessageJson.Serialize(MessageJson.Deserialize<ScanTextMsg>(payload)),
            MessageType.ScanResult => MessageJson.Serialize(MessageJson.Deserialize<ScanResultMsg>(payload)),
            MessageType.PhotoBegin => MessageJson.Serialize(MessageJson.Deserialize<PhotoBeginMsg>(payload)),
            MessageType.PhotoResult => MessageJson.Serialize(MessageJson.Deserialize<PhotoResultMsg>(payload)),
            MessageType.NowPlaying => MessageJson.Serialize(MessageJson.Deserialize<NowPlayingMsg>(payload)),
            MessageType.MediaCommand => MessageJson.Serialize(MessageJson.Deserialize<MediaCommandMsg>(payload)),
            MessageType.TextResult => MessageJson.Serialize(MessageJson.Deserialize<TextResultMsg>(payload)),
            MessageType.ClipboardGet => MessageJson.Serialize(MessageJson.Deserialize<ClipboardGetMsg>(payload)),
            MessageType.ClipboardText => MessageJson.Serialize(MessageJson.Deserialize<ClipboardTextMsg>(payload)),
            _ => null, // 知らない type とバイナリ(NowPlayingArt・ButtonArt・MixerLevels)は枠だけ。TextSend は enter を省いてよいので下の別のテスト
        };
        if (again is not null)
        {
            Assert.Equal(Encoding.UTF8.GetString(payload), Encoding.UTF8.GetString(again));
            Assert.Equal(payload, again);
        }

        if ((MessageType)type == MessageType.PadInput)
        {
            Assert.NotNull(PadEvent.Parse(payload)); // バイナリなので読めることだけ
        }
    }

    [Fact]
    public void frames_は目玉の_4_機能の例を持ち_PC_の型で読める()
    {
        var all = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("payloadHex", out _)).ToDictionary(e => e.GetProperty("name").GetString()!);
        byte[] P(string name) => Hex(all[name], "payloadHex");

        Assert.Equal(new FeaturesMsg(true, true, true, true, true, false, true, true, true), MessageJson.Deserialize<FeaturesMsg>(P("features_type_text")));
        Assert.Null(MessageJson.Deserialize<FeaturesMsg>(P("features")).TypeText); // 古い形は無い = 偽
        var buttons = MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_on_art")).Pages[0].Buttons;
        Assert.Equal(("消音中", "red", "mute"), (buttons[0].OnLabel, buttons[0].OnColor, buttons[0].OnIcon));
        Assert.Equal(("0123456789abcdef", null), (buttons[1].Art, buttons[1].Icon));
        Assert.Equal([true, null], MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_long")).Pages[0].Buttons.Select(b => b.Long));
        Assert.Equal([("0123456789abcdef", "fedcba9876543210"), ("0123456789abcdef", null)], MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_pictures")).Pages[0].Buttons.Select(b => (b.Art, b.OnArt)));
        Assert.Equal(P("panel_layout_pictures"), MessageJson.Serialize(MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_pictures"))));
        Assert.Equal(new ButtonPressMsg("b-long", 9, true), MessageJson.Deserialize<ButtonPressMsg>(P("button_press_long")));
        Assert.Equal(P("button_press_long"), MessageJson.Serialize(new ButtonPressMsg("b-long", 9, true)));
        Assert.Equal(new Dictionary<string, bool> { ["b-song"] = true, ["b-app"] = false }, MessageJson.Deserialize<ButtonLiveMsg>(P("button_live_states")).States);
        Assert.Null(MessageJson.Deserialize<ButtonLiveMsg>(Hex(all["button_live"], "payloadHex")).States);
        Assert.Equal(new Dictionary<string, int> { ["b-dial"] = 45, ["b-gone"] = -1 }, MessageJson.Deserialize<ButtonLiveMsg>(P("button_live_levels")).Levels);
        Assert.Equal(new DialSetMsg("b-dial", 45), MessageJson.Deserialize<DialSetMsg>(P("dial_set")));
        Assert.Equal(new DialTurnMsg("b-turn", -3), MessageJson.Deserialize<DialTurnMsg>(P("dial_turn")));
        Assert.Equal([true, null], MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_turn")).Pages[0].Buttons.Select(b => b.Turn));
        Assert.Equal([(true, true), (true, null)], MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_mid")).Pages[0].Buttons.Select(b => (b.Dial, b.Mid)));
        var w = MessageJson.Deserialize<DashDataMsg>(P("dash_data_weather")).Tiles["t-sky"];
        Assert.Equal(("ok", 7.6, "rain", 11, 40), (w.State, w.Value, w.Weather!.Now, w.Weather.Hi, w.Weather.Pop));
        Assert.Equal([new DashWeatherHour("15:00", "rain", 8, 60), new DashWeatherHour("18:00", "cloudy", 6)], w.Weather.Hours);
        Assert.Equal([new DashWeatherDay("2026-12-26", "clear", 12, 1, 0)], w.Weather.Days);
        Assert.Equal(new RejectMsg(0x5E, Reasons.BlockedApp), MessageJson.Deserialize<RejectMsg>(P("reject_dial_turn_blocked")));
        Assert.Equal(new ButtonResultMsg(12, false, Reasons.ObsOffline), MessageJson.Deserialize<ButtonResultMsg>(P("button_result_obs_offline")));
        Assert.Equal(new TimerDoneMsg("b-timer"), MessageJson.Deserialize<TimerDoneMsg>(P("timer_done")));
        var pages = MessageJson.Deserialize<PanelLayoutMsg>(P("panel_layout_folder_dial")).Pages;
        Assert.Equal((null, true, true), (pages[0].Folder, pages[1].Folder, pages[0].Buttons[0].Dial));
        Assert.Equal(1u, MessageJson.Deserialize<NowPlayingMsg>(P("now_playing")).ArtId);
        Assert.Equal(NowPlayingTracker.Empty, MessageJson.Deserialize<NowPlayingMsg>(P("now_playing_empty")));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(P("now_playing_art")));
        Assert.Equal("0123456789abcdef", Convert.ToHexStringLower(P("button_art")[..8]));
        Assert.Equal(new TextSendMsg(1, "こんにちは", "type", true), MessageJson.Deserialize<TextSendMsg>(P("text_send_type_enter")));
        Assert.Equal(new TextSendMsg(2, "abc", "clipboard"), MessageJson.Deserialize<TextSendMsg>(P("text_send_clipboard_no_enter"))); // enter は省いてよい
        Assert.Equal(new RejectMsg(0x5A, Reasons.Panic), MessageJson.Deserialize<RejectMsg>(P("reject_media_command_panic")));
        Assert.Equal(new ClipboardTextMsg(6, false, Reason: Reasons.NotFound), MessageJson.Deserialize<ClipboardTextMsg>(P("clipboard_text_not_found")));
        Assert.Equal((int)MessageType.ClipboardText, all["clipboard_text"].GetProperty("type").GetInt32());
    }

    [Fact]
    public void frames_はパネルの_4_つの枠の例を持つ()
    {
        var types = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("type", out _)).Select(e => (MessageType)e.GetProperty("type").GetInt32()).ToHashSet();
        Assert.Superset(new HashSet<MessageType> { MessageType.PanelLayout, MessageType.ButtonPress, MessageType.ButtonResult, MessageType.ShowPage }, types);
    }

    [Fact]
    public void frames_は_ButtonLive_ShowTab_ShowPage_force_の例を持ち_空の値は消す印()
    {
        var all = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("payloadHex", out _)).ToDictionary(e => e.GetProperty("name").GetString()!);
        Assert.Equal(new ShowPageMsg("p2", true), MessageJson.Deserialize<ShowPageMsg>(Hex(all["show_page_force"], "payloadHex")));
        Assert.Null(MessageJson.Deserialize<ShowPageMsg>(Hex(all["show_page"], "payloadHex")).Force); // 前からの形は force を持たない
        Assert.Equal("mixer", MessageJson.Deserialize<ShowTabMsg>(Hex(all["show_tab"], "payloadHex")).Tab);
        // 前面のアプリに合わせて替わって戻る(2026-12-25)。前からの形は back を持たない
        Assert.Equal(new ShowPageMsg("p2", Back: true), MessageJson.Deserialize<ShowPageMsg>(Hex(all["show_page_back"], "payloadHex")));
        Assert.Null(MessageJson.Deserialize<ShowPageMsg>(Hex(all["show_page_force"], "payloadHex")).Back);
        Assert.Equal(new AutoScreenMsg("d2", Back: true), MessageJson.Deserialize<AutoScreenMsg>(Hex(all["auto_screen"], "payloadHex")));
        Assert.Equal(new AutoScreenMsg(Restore: true), MessageJson.Deserialize<AutoScreenMsg>(Hex(all["auto_screen_restore"], "payloadHex")));
        Assert.Equal((int)MessageType.AutoScreen, all["auto_screen"].GetProperty("type").GetInt32());
        var live = MessageJson.Deserialize<ButtonLiveMsg>(Hex(all["button_live"], "payloadHex")).Values;
        Assert.Equal("", live["b-old"]);
        Assert.Equal("37%", live["b-cpu"]);
        Assert.Equal((int)MessageType.ButtonLive, all["button_live"].GetProperty("type").GetInt32());
        Assert.Equal((int)MessageType.ShowTab, all["show_tab"].GetProperty("type").GetInt32());
    }

    [Fact]
    public void frames_はミキサー_読み取り_写真_パッドの例を持ち_パッドは_5_種()
    {
        var all = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("type", out _)).ToList();
        var types = all.Select(e => (MessageType)e.GetProperty("type").GetInt32()).ToHashSet();
        Assert.Superset(new HashSet<MessageType>
        {
            MessageType.MixerState, MessageType.MixerSet, MessageType.ScanText, MessageType.ScanResult,
            MessageType.PhotoBegin, MessageType.PhotoResult, MessageType.PadInput,
        }, types);
        var pads = all.Where(e => e.GetProperty("type").GetInt32() == (int)MessageType.PadInput).Select(e => PadEvent.Parse(Hex(e, "payloadHex"))!).ToList();
        Assert.Equal(
            [new PadEvent.Move(10, -4), new PadEvent.Scroll(0, 40), new PadEvent.Button(1, true), new PadEvent.Click(2), new PadEvent.NumpadKey("Num7")],
            pads);
    }

    private static byte[] PongAgain(byte[] p)
    {
        var (t1, t2) = Messages.ParsePong(p);
        return Messages.Pong(t1, t2);
    }

    [Fact]
    public async Task frames_の長さの上限ちょうどは読めて_超えは中身を読まずに例外()
    {
        var cases = Load("frames.json").EnumerateArray().Where(e => e.TryGetProperty("headerHex", out _)).ToList();
        Assert.Contains(cases, e => !e.GetProperty("tooLarge").GetBoolean());
        Assert.Contains(cases, e => e.GetProperty("tooLarge").GetBoolean());
        foreach (var e in cases)
        {
            var header = Hex(e, "headerHex");
            if (e.GetProperty("tooLarge").GetBoolean())
            {
                using var s = new MemoryStream([.. header, 1, 2, 3]);
                await Assert.ThrowsAsync<FrameTooLargeException>(async () => await FrameCodec.ReadAsync(s, default));
                Assert.Equal(FrameCodec.HeaderSize, s.Position); // ヘッダーの後ろは 1 バイトも読んでいない
            }
            else
            {
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
                using var s = new MemoryStream([.. header, .. new byte[length]]);
                var f = await FrameCodec.ReadAsync(s, default);
                Assert.Equal(FrameCodec.MaxPayload, f!.Value.Payload.Length);
            }
        }
    }

    [Fact]
    public void pairing_の_6_桁が実装とも_仕様の式の直接の計算とも合う()
    {
        var cases = Load("pairing.json").EnumerateArray().ToList();
        Assert.True(cases.Count >= 3);
        Assert.Contains(cases, e => e.GetProperty("code").GetString()!.StartsWith('0'));
        foreach (var e in cases)
        {
            var cert = Hex(e, "certDerHex");
            var deviceId = e.GetProperty("deviceId").GetString()!;
            var cn = Hex(e, "clientNonceHex");
            var sn = Hex(e, "serverNonceHex");
            var expected = e.GetProperty("code").GetString()!;

            var hash = SHA256.HashData([.. cert, .. Encoding.UTF8.GetBytes(deviceId), .. cn, .. sn]);
            var direct = (BinaryPrimitives.ReadUInt32BigEndian(hash) % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal(expected, direct);
            Assert.Equal(expected, PairingCode.Compute(cert, deviceId, cn, sn));
        }
    }
}
