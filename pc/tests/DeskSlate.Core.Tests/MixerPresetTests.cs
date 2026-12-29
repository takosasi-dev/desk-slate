// 音量プリセット(2026-12-05): 設定の直し方、今の状態から作る、当てる(デバイスの切り替え → 全体 → アプリ)、見つからない・切り替えの失敗、
// 当て直し、MixerState に載せる形、DeskHub での門番と Reject、frames.json の例。下の口は全部偽(本物の既定のデバイスに触らない)。
using System.Text;
using System.Threading.Channels;

namespace DeskSlate.Core.Tests;

public sealed class MixerPresetTests : IDisposable
{
    /// <summary>再生デバイスを何個も持つ偽。Read は既定のデバイスの物。Arrive は、そのデバイスで Read を N 回呼ぶと現れるセッション。</summary>
    private sealed class Devices : IAudioDevice
    {
        public Dictionary<string, (string Name, List<AudioSessionInfo> Sessions)> All { get; } = [];
        public string Default { get; set; } = "";
        public bool FailSwitch { get; set; }
        public List<string> Switches { get; } = [];
        public List<(float? Volume, bool? Muted)> Masters { get; } = [];
        public List<(string Id, float? Volume, bool? Muted)> SessionSets { get; } = [];
        public (string Device, int AfterReads, AudioSessionInfo Session)? Arrive { get; set; }
        private int _reads;

        public AudioSnapshot Read()
        {
            lock (this)
            {
                _reads++;
                if (Arrive is { } a && a.Device == Default && _reads >= a.AfterReads)
                {
                    All[a.Device].Sessions.Add(a.Session);
                    Arrive = null;
                }

                return All.TryGetValue(Default, out var d) ? new AudioSnapshot(true, Default, 0.5f, false, [.. d.Sessions], d.Name) : AudioSnapshot.None;
            }
        }

        public void SetMaster(float? volume, bool? muted) => Masters.Add((volume, muted));

        public void SetSession(string id, float? volume, bool? muted)
        {
            lock (this)
            {
                SessionSets.Add((id, volume, muted));
            }
        }

        public IReadOnlyList<AudioOutput> Outputs() => All.Select(kv => new AudioOutput(kv.Key, kv.Value.Name)).ToList();

        public bool SetDefault(string deviceId)
        {
            Switches.Add(deviceId);
            if (FailSwitch || !All.ContainsKey(deviceId))
            {
                return false;
            }

            Default = deviceId;
            return true;
        }
    }

    private static AudioSessionInfo S(string id, string exe, float volume = 1f, bool muted = false) => new(id, exe, false, volume, muted, true);

    private static Devices Two()
    {
        var d = new Devices { Default = "spk" };
        d.All["spk"] = ("Speakers", [S("spk-discord", "discord.exe", 0.9f), S("spk-game", "game.exe", 0.7f)]);
        d.All["ear"] = ("ヘッドホン", [S("ear-discord", "discord.exe", 0.2f)]);
        return d;
    }

    private static MixerPreset Ear(string deviceId = "ear", string deviceName = "ヘッドホン") => new()
    {
        Id = "p-ear",
        Name = "イヤホン",
        DeviceId = deviceId,
        DeviceName = deviceName,
        MasterVolume = 30,
        MasterMuted = false,
        Apps = [new() { Key = "discord.exe", Volume = 80 }, new() { Key = "game.exe", Volume = 25, Muted = true }],
    };

    private readonly List<string> _logs = [];

    private MixerService Mixer(Devices d, Settings? s = null, IReadOnlyList<TimeSpan>? retry = null) =>
        new(d, () => s ?? new Settings(), l =>
        {
            lock (_logs)
            {
                _logs.Add(l);
            }
        }, retry ?? []);

    [Fact]
    public void 設定のプリセットは壊れた物を捨て_名前と音量と数を直す()
    {
        var long1 = new string('あ', 30);
        var raw = new List<MixerPreset>
        {
            new() { Id = "a", Name = " " + long1, DeviceId = "d", MasterVolume = 140, Apps = [new() { Key = "Game.EXE", Volume = -3 }, new() { Key = "game.exe", Volume = 9 }, new() { Key = "" }] },
            new() { Id = "a", Name = "同じ ID", DeviceId = "d" },
            new() { Id = "", Name = "ID なし", DeviceId = "d" },
            new() { Id = "b", Name = "  ", DeviceId = "d" },
            new() { Id = "c", Name = "デバイスなし" },
            null!,
        };
        raw.AddRange(Enumerable.Range(0, 12).Select(i => new MixerPreset { Id = "x" + i, Name = "n" + i, DeviceName = "名前だけ" }));

        var got = new Settings { MixerPresets = raw }.Normalize().MixerPresets;

        Assert.Equal(MixerPresetLimits.MaxPresets, got.Count);
        Assert.Equal(new string('あ', MixerPresetLimits.MaxName), got[0].Name);
        Assert.Equal(100, got[0].MasterVolume);
        Assert.Equal([("game.exe", 0)], got[0].Apps.Select(a => (a.Key, a.Volume)));
        Assert.Equal("x0", got[1].Id);
        Assert.Empty(new Settings { MixerPresets = null! }.Normalize().MixerPresets);
    }

    [Fact]
    public void 名前はサロゲートの組の間で切らない()
    {
        var name = new string('a', MixerPresetLimits.MaxName - 1) + "😀";
        Assert.Equal(new string('a', MixerPresetLimits.MaxName - 1), MixerPresetLimits.Trim(name));
    }

    [Fact]
    public void 今の状態から作ると_デバイスと全体と全部の行が入る()
    {
        var d = Two();
        var m = Mixer(d, new Settings { MixerHidden = ["game.exe"] });

        var p = m.Capture("  スピーカー  ")!;

        Assert.Equal(("スピーカー", "spk", "Speakers", 50, false), (p.Name, p.DeviceId, p.DeviceName, p.MasterVolume, p.MasterMuted));
        Assert.Equal([("discord.exe", 90), ("game.exe", 70)], p.Apps.Select(a => (a.Key, a.Volume)).OrderBy(x => x.Key)); // 隠した行も入れる
        Assert.Equal(12, p.Id.Length);
        Assert.NotEqual(p.Id, m.Capture("もう 1 つ")!.Id);

        d.Default = "none";
        Assert.Null(m.Capture("デバイスなし"));
    }

    [Fact]
    public void 当てるとデバイスを切り替えてから全体とアプリを入れる_行の無いアプリは後で()
    {
        var d = Two();
        var m = Mixer(d);

        Assert.Null(m.ApplyPreset(Ear()));

        Assert.Equal(["ear"], d.Switches);
        Assert.Equal("ear", d.Default);
        Assert.Equal([(0.3f, (bool?)false)], d.Masters);
        Assert.Equal([("ear-discord", (float?)0.8f, (bool?)false)], d.SessionSets); // game.exe はまだ ear に無い
        Assert.Equal("ヘッドホン", m.Current.Device);
    }

    [Fact]
    public void 既に既定のデバイスなら切り替えない()
    {
        var d = Two();
        d.Default = "ear";
        Assert.Null(Mixer(d).ApplyPreset(Ear()));
        Assert.Empty(d.Switches);
        Assert.Single(d.Masters);
    }

    [Fact]
    public void ID_が変わっていたら同じ名前が_1_つだけの時に名前で探す()
    {
        var d = Two();
        Assert.Null(Mixer(d).ApplyPreset(Ear(deviceId: "old-id")));
        Assert.Equal(["ear"], d.Switches);

        d.All["ear2"] = ("ヘッドホン", []); // 同じ名前が 2 つなら決められない
        d.Default = "spk";
        Assert.Equal(Reasons.NotFound, Mixer(d).ApplyPreset(Ear(deviceId: "old-id")));
    }

    [Fact]
    public void デバイスが無い時と切り替えられない時は何も変えない()
    {
        var d = Two();
        Assert.Equal(Reasons.NotFound, Mixer(d).ApplyPreset(Ear(deviceId: "gone", deviceName: "無い")));
        d.FailSwitch = true;
        Assert.Equal(Reasons.WriteFailed, Mixer(d).ApplyPreset(Ear()));

        Assert.Equal("spk", d.Default);
        Assert.Empty(d.Masters);
        Assert.Empty(d.SessionSets);
        Assert.DoesNotContain(_logs, l => l.Contains("ヘッドホン", StringComparison.Ordinal) || l.Contains("イヤホン", StringComparison.Ordinal)); // 名前はログに出さない
    }

    [Fact]
    public async Task 切り替えの後から現れたアプリにも当て直す()
    {
        var d = Two();
        d.Arrive = ("ear", 4, S("ear-game", "game.exe", 0.6f));
        var m = Mixer(d, retry: [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)]);

        Assert.Null(m.ApplyPreset(Ear()));
        for (var i = 0; i < 2000 && !d.SessionSets.Any(s => s.Id == "ear-game"); i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains(("ear-game", (float?)0.25f, (bool?)true), d.SessionSets);
    }

    [Fact]
    public async Task 当て直しの前に人が別のデバイスへ切り替えたらやめる()
    {
        var d = Two();
        d.Arrive = ("ear", 1000, S("ear-game", "game.exe"));
        var m = Mixer(d, retry: [TimeSpan.FromMilliseconds(30)]);
        Assert.Null(m.ApplyPreset(Ear()));
        d.Default = "spk";
        await Task.Delay(150);
        Assert.DoesNotContain(d.SessionSets, s => s.Id.StartsWith("spk-", StringComparison.Ordinal));
    }

    [Fact]
    public void MixerState_に今のデバイスとプリセットの名前だけを載せる()
    {
        var d = Two();
        var s = new Settings { MixerPresets = [Ear()] };
        var m = Mixer(d, s);
        m.Refresh();

        var json = Encoding.UTF8.GetString(MessageJson.Serialize(m.Current));
        Assert.Contains("\"device\":\"Speakers\"", json, StringComparison.Ordinal);
        Assert.Contains("\"presets\":[{\"id\":\"p-ear\",\"name\":\"イヤホン\",\"device\":\"ヘッドホン\"}]", json, StringComparison.Ordinal);
        Assert.DoesNotContain("masterVolume", json, StringComparison.Ordinal); // 音量の中身は送らない

        var none = Encoding.UTF8.GetString(MessageJson.Serialize(Mixer(d).Current));
        Assert.DoesNotContain("presets", none, StringComparison.Ordinal); // 無ければ書かない(古い端末と同じ形)

        d.Default = "none";
        m.Refresh();
        Assert.True(m.Current.NoDevice);
        Assert.Single(m.Current.Presets!); // デバイスが無くても並びは見せる
    }

    [Fact]
    public void frames_のプリセットの例を_PC_の型で読める()
    {
        var all = VectorFile().EnumerateArray().ToDictionary(e => e.GetProperty("name").GetString()!);
        byte[] P(string name) => Convert.FromHexString(all[name].GetProperty("payloadHex").GetString()!);

        var st = MessageJson.Deserialize<MixerStateMsg>(P("mixer_state_presets"));
        Assert.Equal("ヘッドホン", st.Device);
        Assert.Equal([new MixerPresetInfo("p1", "イヤホン", "ヘッドホン"), new MixerPresetInfo("p2", "スピーカー", "Speakers")], st.Presets!);
        Assert.Equal("p1", st.CurrentPreset);
        Assert.Null(MessageJson.Deserialize<MixerStateMsg>(P("mixer_state")).Presets); // 古い形も読める
        Assert.Null(MessageJson.Deserialize<MixerStateMsg>(P("mixer_state")).CurrentPreset);
        Assert.Equal(new MixerPresetMsg("p1"), MessageJson.Deserialize<MixerPresetMsg>(P("mixer_preset")));
        Assert.Equal(0x62, all["mixer_preset"].GetProperty("type").GetInt32());
        Assert.Equal(new RejectMsg(0x62, Reasons.NotFound), MessageJson.Deserialize<RejectMsg>(P("reject_mixer_preset_not_found")));
    }

    private static System.Text.Json.JsonElement VectorFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "test-vectors", "frames.json")))
        {
            dir = dir.Parent;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "docs", "test-vectors", "frames.json")));
        return doc.RootElement.Clone();
    }

    // ---- パネルのボタン(音量とマイク の preset) ----

    [Fact]
    public async Task パネルのボタンからプリセットを当てる_消したプリセットは_not_found()
    {
        var d = Two();
        var settings = new Settings
        {
            MixerPresets = [Ear()],
            Panel = PanelSamples.Of(
                PanelSamples.Button("ear", new AudioAction { Command = "preset", Preset = "p-ear" }),
                PanelSamples.Button("gone", new AudioAction { Command = "preset", Preset = "p-gone" })),
        };
        var r = new PanelRunner(() => settings, new FakeOpener(), new FakeKeys(), new FakeScripts { ExitAtOnce = true }, () => "notepad.exe", new FixedClock(), _ => { },
            new FakeDelay().Delay)
        {
            Extras = new PanelExtras(Mixer: Mixer(d, settings)),
        };

        Assert.Equal(new ButtonResultMsg(1, true), await r.RunAsync(new ButtonPressMsg("ear", 1), default));
        Assert.Equal("ear", d.Default);
        Assert.Equal(new ButtonResultMsg(2, false, Reasons.NotFound), await r.RunAsync(new ButtonPressMsg("gone", 2), default));

        d.All.Remove("ear");
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(new ButtonPressMsg("ear", 3), default)).Reason); // デバイスが抜けている
    }

    [Fact]
    public void ボタンのプリセットは_ID_が要り_対象と量は見ない()
    {
        Assert.Equal("audio_preset", PanelRules.CheckAudio(new AudioAction { Command = "preset" }));
        Assert.Null(PanelRules.CheckAudio(new AudioAction { Command = "preset", Preset = "p1", Target = "", Step = 0 }));
        var json = System.Text.Encoding.UTF8.GetString(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes<ButtonAction>(new AudioAction(), SettingsStore.Options));
        Assert.DoesNotContain("preset", json, StringComparison.Ordinal); // ほかの音量の動作には書かない
    }

    // ---- DeskHub ----

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-preset-").FullName;
    private readonly List<(MessageType Type, byte[] Payload)> _sent = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, payload.ToArray()));
        }

        return ValueTask.CompletedTask;
    }

    private async Task<RejectMsg> Reject(string reason)
    {
        for (var i = 0; i < 2000; i++)
        {
            lock (_sent)
            {
                if (_sent.Where(s => s.Type == MessageType.Reject).Select(s => MessageJson.Deserialize<RejectMsg>(s.Payload)).FirstOrDefault(r => r.Reason == reason) is { } hit)
                {
                    return hit;
                }
            }

            await Task.Delay(10);
        }

        throw new Xunit.Sdk.XunitException($"Reject {reason} が来ない");
    }

    [Fact]
    public async Task 端末から当てる_門番は_MixerSet_と同じ_断りは_Reject_0x62()
    {
        var d = Two();
        var settings = new Settings { MixerPresets = [Ear(), Ear(deviceId: "gone", deviceName: "無い") with { Id = "p-gone" }] };
        var clock = new FixedClock();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), clock), new NoRunners(), new NoRunners(), new FakeKeys(), clock,
            _ => { }, () => "notepad.exe");
        hub.Attach(new DeskServices(Mixer: new MixerService(d, () => hub.Settings, _ => { }, [])));
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        Frame F(string id) => new((byte)MessageType.MixerPreset, MessageJson.Serialize(new MixerPresetMsg(id)));

        ch.Writer.TryWrite(F("p-ear"));
        for (var i = 0; i < 2000 && d.Default != "ear"; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal("ear", d.Default);

        ch.Writer.TryWrite(F("unknown"));
        Assert.Equal(0x62, (await Reject(Reasons.NotFound)).ForType);

        await hub.SetPanicAsync(true);
        ch.Writer.TryWrite(F("p-ear"));
        await Reject(Reasons.Panic);
        Assert.Single(d.Switches); // 非常停止の間は当てない

        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 端末から戻す_戻せる物が無ければ_Reject_0x63_の_not_found()
    {
        var d = Two();
        var clock = new FixedClock();
        var hub = new DeskHub(new Settings { MixerPresets = [Ear()] }, new SettingsStore(Path.Combine(_dir, "settings.json"), clock), new NoRunners(), new NoRunners(), new FakeKeys(), clock,
            _ => { }, () => "notepad.exe");
        hub.Attach(new DeskServices(Mixer: new MixerService(d, () => hub.Settings, _ => { }, []) { Clock = clock }));
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        var undo = new Frame((byte)MessageType.MixerUndo, MessageJson.Serialize(new MixerUndoMsg()));
        Assert.Equal("{}", System.Text.Encoding.UTF8.GetString(undo.Payload.Span));

        ch.Writer.TryWrite(undo);
        Assert.Equal(0x63, (await Reject(Reasons.NotFound)).ForType);

        var before = d.Default;
        ch.Writer.TryWrite(new Frame((byte)MessageType.MixerPreset, MessageJson.Serialize(new MixerPresetMsg("p-ear"))));
        ch.Writer.TryWrite(undo);
        for (var i = 0; i < 2000 && d.Switches.Count < 2; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(before, d.Default); // 当てて、戻した
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 端末から保存する_設定に足して今のプリセットにする_断りは_Reject_0x64()
    {
        var d = Two();
        var clock = new FixedClock();
        var traces = new List<string>();
        var hub = new DeskHub(new Settings(), new SettingsStore(Path.Combine(_dir, "settings.json"), clock), new NoRunners(), new NoRunners(), new FakeKeys(), clock,
            _ => { }, () => "notepad.exe");
        hub.Trace += t =>
        {
            lock (traces)
            {
                traces.Add(t);
            }
        };
        var mixer = new MixerService(d, () => hub.Settings, _ => { }, []) { Save = hub.UpdateAsync };
        hub.Attach(new DeskServices(Mixer: mixer));
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        Frame F(string name) => new((byte)MessageType.MixerPresetSave, MessageJson.Serialize(new MixerPresetSaveMsg(name)));
        Assert.Equal("""{"name":"机"}""", System.Text.Encoding.UTF8.GetString(F("机").Payload.Span));

        ch.Writer.TryWrite(F("ひみつの名前"));
        for (var i = 0; i < 2000 && hub.Settings.MixerPresets.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        var p = Assert.Single(hub.Settings.MixerPresets);
        Assert.Equal(("ひみつの名前", "spk"), (p.Name, p.DeviceId));
        Assert.Equal(p.Id, hub.Settings.MixerCurrentPreset);

        ch.Writer.TryWrite(F("   "));
        Assert.Equal(0x64, (await Reject(Reasons.Empty)).ForType);
        lock (traces)
        {
            Assert.DoesNotContain(traces, t => t.Contains("ひみつ", StringComparison.Ordinal)); // 名前はログに出さない
        }

        await hub.SetPanicAsync(true);
        ch.Writer.TryWrite(F("止めている間"));
        await Reject(Reasons.Panic);
        Assert.Single(hub.Settings.MixerPresets);

        ch.Writer.Complete();
        await run;
    }
}
