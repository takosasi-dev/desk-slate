// ミキサー卓に足した物(2026-12-22): 出力先の選び・マイクの消音・アプリの絵・音の高さ・行の並びの落ち着き・戻す時の役割ごとの既定・自動のプリセットの取り違え。
// 前半は MixerService だけ、後半は DeskHub を通した時の門番・送る順・送る間隔。音の口は偽(本物の既定のデバイスに触らない)。
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace DeskSlate.Core.Tests;

public sealed class MixerConsoleTests : IDisposable
{
    /// <summary>役割ごとの既定と、音の高さの口を持つ偽。</summary>
    private sealed class Desk : IAudioDevice
    {
        public Dictionary<string, (string Name, List<AudioSessionInfo> Sessions)> All { get; } = new()
        {
            ["spk"] = ("Speakers", []),
            ["ear"] = ("ヘッドホン", []),
        };

        public AudioRoles Now { get; set; } = new("spk", "spk", "spk");
        public bool Stuck { get; set; }
        public List<string> Switches { get; } = [];

        /// <summary>切り替えの中で待たせる(音の口が遅い時の代わり)。</summary>
        public Action? Switching { get; set; }

        public int OutputReads { get; private set; }

        public AudioSnapshot Read() => All.TryGetValue(Now.Multimedia, out var d) ? new(true, Now.Multimedia, 0.5f, false, [.. d.Sessions], d.Name) : AudioSnapshot.None;

        public void SetMaster(float? volume, bool? muted)
        {
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
        }

        public IReadOnlyList<AudioOutput> Outputs()
        {
            OutputReads++;
            return All.Select(kv => new AudioOutput(kv.Key, kv.Value.Name)).ToList();
        }

        public bool SetDefault(string deviceId)
        {
            Switches.Add(deviceId);
            Switching?.Invoke();
            if (Stuck || !All.ContainsKey(deviceId))
            {
                return false;
            }

            Now = new(deviceId, deviceId, deviceId);
            return true;
        }

        public AudioRoles? Roles() => Now;

        public bool SetRoles(AudioRoles roles)
        {
            if (Stuck || !All.ContainsKey(roles.Multimedia))
            {
                return false;
            }

            Now = roles;
            return true;
        }

        // ----- 音の高さ -----
        public Dictionary<string, float> Peaks { get; } = [];
        public int Opened { get; private set; }
        public int Closed { get; private set; }
        public bool MeterBroken { get; set; }

        public IAudioMeter? OpenMeter()
        {
            Opened++;
            return new Meter(this);
        }

        private sealed class Meter(Desk desk) : IAudioMeter
        {
            private readonly HashSet<string> _ids = [.. desk.Read().Sessions.Select(s => s.Id), ""]; // 開いた時にあったセッションだけ

            public IReadOnlyDictionary<string, float>? Read() => desk.MeterBroken ? null : desk.Peaks.Where(p => _ids.Contains(p.Key)).ToDictionary();

            public void Dispose() => desk.Closed++;
        }
    }

    private sealed class Mic(bool? muted) : IMicrophone
    {
        public bool? Muted { get; private set; } = muted;
        public bool Works { get; set; } = true;

        public bool SetMuted(bool value)
        {
            if (!Works)
            {
                return false;
            }

            Muted = value;
            return true;
        }
    }

    private sealed class Icons : IIconSource
    {
        public Dictionary<string, byte[]> Png { get; } = [];
        public List<string> Asked { get; } = [];

        public byte[]? PngFor(string exePath)
        {
            Asked.Add(exePath);
            return Png.GetValueOrDefault(exePath);
        }
    }

    private static AudioSessionInfo S(string id, string exe, bool active = true, string? path = null) => new(id, exe, false, 1f, false, active, path);

    private static string Mark(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png))[..16];

    private static string Json(MixerService m) => Encoding.UTF8.GetString(MessageJson.Serialize(m.Current));

    private readonly FixedClock _clock = new();
    private readonly List<string> _logs = [];
    private readonly Desk _desk = new();
    private Settings _settings = new();

    private MixerService Mixer(IMicrophone? mic = null, IIconSource? icons = null) => new(_desk, () => _settings, _logs.Add, [])
    {
        Clock = _clock,
        Background = work => work(),
        Mic = mic,
        Icons = icons,
    };

    private void Pass(double seconds) => _clock.NowUs += (long)(seconds * 1_000_000);

    // ----- 出力先 -----

    [Fact]
    public void 出力先は_ID_を印に替えて載せ_今の物が分かる()
    {
        var m = Mixer();
        m.Refresh();

        var outputs = m.Current.Outputs!;
        Assert.Equal(["Speakers", "ヘッドホン"], outputs.Select(o => o.Name));
        Assert.All(outputs, o => Assert.Matches("^[0-9a-f]{12}$", o.Id));
        Assert.Equal(outputs[0].Id, m.Current.Output);
        Assert.DoesNotContain("spk", Json(m), StringComparison.Ordinal); // 本当の ID は端末へ出さない
    }

    [Fact]
    public void 出力先の一覧は_5_秒ごとか_既定が替わった時だけ読み直す()
    {
        var m = Mixer();
        m.Refresh();
        m.Refresh();
        Assert.Equal(1, _desk.OutputReads);

        _desk.All["usb"] = ("USB DAC", []);
        Pass(4.9);
        m.Refresh();
        Assert.Equal(2, m.Current.Outputs!.Count);
        Pass(0.2);
        m.Refresh();
        Assert.Equal(3, m.Current.Outputs!.Count);

        _desk.Now = new("usb", "usb", "usb");
        m.Refresh();
        Assert.Equal(3, _desk.OutputReads);
        Assert.Equal(m.Current.Outputs!.Single(o => o.Name == "USB DAC").Id, m.Current.Output);
    }

    [Fact]
    public void 印で出力先を選ぶと切り替わる_知らない印と本当の_ID_は受けない()
    {
        var m = Mixer();
        m.Refresh();
        var ear = m.Current.Outputs!.Single(o => o.Name == "ヘッドホン").Id;

        Assert.Null(m.SetOutput(ear));
        Assert.Equal(["ear"], _desk.Switches);
        Assert.Equal(ear, m.Current.Output);
        Assert.Equal("ヘッドホン", m.Current.Device);

        Assert.Equal(Reasons.NotFound, m.SetOutput("spk")); // INV-4: 端末の文字をそのまま OS へ渡さない
        Assert.Equal(Reasons.NotFound, m.SetOutput(""));
        Assert.Equal(["ear"], _desk.Switches);

        _desk.Stuck = true;
        Assert.Equal(Reasons.WriteFailed, m.SetOutput(m.Current.Outputs!.Single(o => o.Name == "Speakers").Id));
        Assert.Equal(ear, m.Current.Output);
        Assert.DoesNotContain(_logs, l => l.Contains("ヘッドホン", StringComparison.Ordinal) || l.Contains("ear", StringComparison.Ordinal)); // 名前と ID はログに書かない
    }

    [Fact]
    public async Task 切り替えが長引いても_画面が読む物は待たずに返る()
    {
        _desk.All["spk"].Sessions.Add(S("a", "a.exe"));
        var m = Mixer();
        m.Refresh();
        using var inside = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        _desk.Switching = () =>
        {
            inside.Set();
            go.Wait(TimeSpan.FromSeconds(20));
        };

        var switching = Task.Run(() => m.SetOutput(m.Current.Outputs![1].Id));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));
        var read = Task.Run(() => (m.Current.Device, m.AllRows.Count, m.DeviceId, m.HasDevice, m.ArtPng("無い印"), m.ReadPeaks()?.Count));
        try
        {
            Assert.Equal(("Speakers", 1, "spk", true, null, 2), await read.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(switching.IsCompleted);
        }
        finally
        {
            go.Set();
        }

        Assert.Null(await switching);
        Assert.Equal("ear", m.DeviceId);
    }

    [Fact]
    public void 抜いた出力先は_一覧に残っていても選べない()
    {
        var m = Mixer();
        m.Refresh();
        var ear = m.Current.Outputs!.Single(o => o.Name == "ヘッドホン").Id;
        _desk.All.Remove("ear");

        Assert.Equal(Reasons.NotFound, m.SetOutput(ear));
        Assert.Empty(_desk.Switches);
        Assert.Single(m.Current.Outputs!); // 断った時は一覧も読み直す(端末の一覧から消える)
    }

    // ----- マイク -----

    [Fact]
    public void マイクがあれば消音の状態を載せ_行の代わりの_key_で切り替える()
    {
        var mic = new Mic(false);
        var m = Mixer(mic);
        m.Refresh();
        Assert.Contains("\"mic\":{\"muted\":false}", Json(m), StringComparison.Ordinal);

        m.Apply(new MixerSetMsg(MixerService.MicKey, Volume: 30, Muted: true)); // 音量は見ない
        m.Refresh();
        Assert.True(mic.Muted);
        Assert.True(m.Current.Mic!.Muted);
        Assert.Empty(_logs);

        mic.Works = false;
        m.Apply(new MixerSetMsg(MixerService.MicKey, Muted: false));
        Assert.Single(_logs);

        Assert.DoesNotContain("mic", Json(Refreshed(Mixer(new Mic(null)))), StringComparison.Ordinal); // 録音デバイスが無い
        Assert.DoesNotContain("mic", Json(Refreshed(Mixer())), StringComparison.Ordinal);
    }

    private static MixerService Refreshed(MixerService m)
    {
        m.Refresh();
        return m;
    }

    // ----- アプリの絵 -----

    [Fact]
    public void 行に絵の印を付け_同じ_exe_を何度も読まない()
    {
        byte[] chrome = [1, 2, 3], big = new byte[DeskHub.MaxButtonArtBytes + 1];
        var icons = new Icons { Png = { [@"C:\a\chrome.exe"] = chrome, [@"C:\a\big.exe"] = big } };
        _desk.All["spk"].Sessions.AddRange([S("1", "chrome.exe", path: @"C:\a\chrome.exe"), S("2", "chrome.exe", path: @"C:\a\chrome.exe"),
            S("3", "big.exe", path: @"C:\a\big.exe"), S("4", "gone.exe", path: @"C:\a\gone.exe"), S("5", "guarded.exe")]);
        var m = Mixer(icons: icons);
        var changed = 0;
        m.Changed += () => changed++;
        m.Refresh();

        Assert.Equal(Mark(chrome), m.Current.Rows.Single(r => r.Key == "chrome.exe").Art);
        Assert.All(m.Current.Rows.Where(r => r.Key != "chrome.exe"), r => Assert.Null(r.Art)); // 大きすぎる・取れない・場所が分からない
        Assert.Equal(Mark(chrome), m.AllRows.Single(r => r.Key == "chrome.exe").Art);
        Assert.Equal(chrome, m.ArtPng(Mark(chrome)));
        Assert.Null(m.ArtPng("0123456789abcdef"));
        Assert.DoesNotContain(@"C:\\a", Json(m), StringComparison.Ordinal); // 場所は端末へ出さない
        Assert.True(changed >= 1);

        m.Refresh();
        m.Refresh();
        Assert.Equal([@"C:\a\chrome.exe", @"C:\a\big.exe", @"C:\a\gone.exe"], icons.Asked);
    }

    // ----- 行の並び -----

    [Fact]
    public void 音が止まっても_5_分は場所を変えない()
    {
        var s = _desk.All["spk"].Sessions;
        s.AddRange([S("1", "alpha.exe", active: false), S("2", "zoom.exe")]);
        var m = Mixer();
        m.Refresh();
        Assert.Equal(["zoom.exe", "alpha.exe"], m.Current.Rows.Select(r => r.Key));

        s[1] = S("2", "zoom.exe", active: false);
        Pass(299);
        m.Refresh();
        Assert.Equal(["zoom.exe", "alpha.exe"], m.Current.Rows.Select(r => r.Key));
        Assert.False(m.Current.Rows[0].Active); // 点いているかは今の状態のまま

        Pass(2);
        m.Refresh();
        Assert.Equal(["alpha.exe", "zoom.exe"], m.Current.Rows.Select(r => r.Key));
    }

    // ----- 音の高さ -----

    [Fact]
    public void 音の高さは行ごとに一番高い物_デバイスが替わるかセッションが入れ替わると開き直す()
    {
        var s = _desk.All["spk"].Sessions;
        s.AddRange([S("a", "chrome.exe"), S("b", "chrome.exe"), S("c", "game.exe")]);
        _desk.Peaks[""] = 0.9f;
        _desk.Peaks["a"] = 0.2f;
        _desk.Peaks["b"] = 0.6f;
        _desk.Peaks["c"] = 0.1f;
        _desk.Peaks["d"] = 1f;
        var m = Mixer();
        m.Refresh();

        var peaks = m.ReadPeaks()!;
        Assert.Equal((0.9f, 0.6f, 0.1f), (peaks[MixerService.MasterKey], peaks["chrome.exe"], peaks["game.exe"]));
        m.Refresh();
        m.ReadPeaks();
        Assert.Equal((1, 0), (_desk.Opened, _desk.Closed)); // 同じ顔ぶれなら開いたまま

        s.Add(S("d", "new.exe"));
        m.Refresh();
        Assert.Equal(1f, m.ReadPeaks()!["new.exe"]);
        Assert.Equal((2, 1), (_desk.Opened, _desk.Closed));

        m.CloseMeter();
        m.CloseMeter();
        Assert.Equal((2, 2), (_desk.Opened, _desk.Closed));
        Assert.NotNull(m.ReadPeaks()); // 閉じた後も、読めばまた開く
        Assert.Equal(3, _desk.Opened);
    }

    [Fact]
    public void 音の高さが読めなくなったら_次に読み直すまで開き直さない()
    {
        _desk.All["spk"].Sessions.Add(S("a", "chrome.exe"));
        _desk.Peaks["a"] = 0.5f;
        var m = Mixer();
        m.Refresh();
        _desk.MeterBroken = true;
        Assert.Null(m.ReadPeaks());
        Assert.Null(m.ReadPeaks());
        Assert.Equal((1, 1), (_desk.Opened, _desk.Closed));

        _desk.MeterBroken = false;
        m.Refresh();
        Assert.Equal(0.5f, m.ReadPeaks()!["chrome.exe"]);

        _desk.Now = new("none", "none", "none"); // デバイスが 1 つも無い
        m.Refresh();
        Assert.Null(m.ReadPeaks());
    }

    [Fact]
    public void 送る形は_全体_行の数_行ごとの高さ()
    {
        MixerRow[] rows = [new("a.exe", "a", 50, false, true), new("b.exe", "b", 50, false, true), new("none.exe", "none", 50, false, true)];
        Assert.Equal([255, 3, 128, 0, 0], MixerService.EncodeLevels(rows, new Dictionary<string, float> { [MixerService.MasterKey] = 1.7f, ["a.exe"] = 0.5f, ["b.exe"] = -1f }));
        Assert.Equal([0, 1, 0], MixerService.EncodeLevels(rows[..1], null)); // 読めない間は 0
    }

    // ----- 戻す・自動のプリセット -----

    private static MixerPreset Ear(string id = "ear") => new() { Id = "p-ear", Name = "イヤホン", DeviceId = id, DeviceName = "ヘッドホン", MasterVolume = 30 };

    [Fact]
    public void 戻すと_通話の既定だけ別だった時も_役割ごとに戻る()
    {
        _desk.All["call"] = ("Headset", []);
        _desk.Now = new("spk", "spk", "call"); // 通話だけヘッドセット
        var m = Mixer();
        m.Refresh();

        Assert.Null(m.ApplyPreset(Ear()));
        Assert.Equal(new AudioRoles("ear", "ear", "ear"), _desk.Now);
        Assert.Null(m.Undo());
        Assert.Equal(new AudioRoles("spk", "spk", "call"), _desk.Now);
    }

    [Fact]
    public void 戻す前に人が既定だけ戻していても_通話の既定も戻る()
    {
        _desk.All["call"] = ("Headset", []);
        _desk.Now = new("spk", "spk", "call");
        var m = Mixer();
        m.Refresh();
        Assert.Null(m.ApplyPreset(Ear()));

        _desk.Now = new("spk", "spk", "ear");
        Assert.Null(m.Undo());
        Assert.Equal(new AudioRoles("spk", "spk", "call"), _desk.Now);
    }

    [Fact]
    public void 役割ごとに戻せない時は_全部の役割をそのデバイスにする()
    {
        _desk.All["old"] = ("Old", []);
        _desk.Now = new("old", "old", "old");
        var m = Mixer();
        m.Refresh();
        Assert.Null(m.ApplyPreset(Ear()));
        _desk.All.Remove("old");
        _desk.All["old2"] = ("Old", []); // 組み直して ID が変わった(同じ名前は 1 つ)

        Assert.Null(m.Undo());
        Assert.Equal(new AudioRoles("old2", "old2", "old2"), _desk.Now);
    }

    [Fact]
    public void 自動のプリセットは_同じ名前の別のデバイスを選んだ時に_元のデバイスへ引き戻さない()
    {
        _desk.All["ear2"] = ("ヘッドホン", []); // 同じ機種がもう 1 台
        _settings = new Settings { MixerAutoPreset = true, MixerPresets = [Ear()] };
        var m = Mixer();
        m.Refresh();

        _desk.Now = new("ear2", "ear2", "ear2");
        m.Refresh();
        Pass(1);
        m.Refresh();
        Assert.Equal("ear2", _desk.Now.Multimedia);
        Assert.Empty(_desk.Switches);

        // 元のデバイスが無ければ(組み直して ID が変わった)、名前で当てる
        _desk.Now = new("spk", "spk", "spk");
        m.Refresh();
        Pass(1);
        m.Refresh();
        _desk.All.Remove("ear");
        _desk.Now = new("ear2", "ear2", "ear2");
        m.Refresh();
        Pass(1);
        m.Refresh();
        Assert.Equal("p-ear", m.Current.CurrentPreset);
    }

    // ===== DeskHub を通す =====

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-console-").FullName;
    private readonly List<(MessageType Type, byte[] Payload)> _sent = [];
    private readonly List<string> _trace = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DeskHub Hub(Settings? settings = null, IMicrophone? mic = null, IIconSource? icons = null)
    {
        var none = new NoRunners();
        var hub = new DeskHub((settings ?? new Settings()) with { MixerPollMs = 200 }, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), none, none, new FakeKeys(), _clock, _ => { }, () => "notepad.exe");
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        hub.Attach(new DeskServices(new MixerService(_desk, () => hub.Settings, _ => { }, []) { Mic = mic, Icons = icons }, Mic: mic, Icons: icons));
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

    private List<byte[]> Sent(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).Select(s => s.Payload).ToList();
        }
    }

    private static Frame F<T>(MessageType type, T msg) => new((byte)type, MessageJson.Serialize(msg));

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    [Fact]
    public async Task 端末がミキサーを出している間だけ_音の高さを_変わった時に送る()
    {
        _desk.All["spk"].Sessions.Add(S("a", "chrome.exe"));
        _desk.Peaks["a"] = 0.5f;
        _desk.Peaks[""] = 1f;
        var hub = Hub();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Until(() => Sent(MessageType.MixerState).Count == 1);
        await Task.Delay(400);
        Assert.Empty(Sent(MessageType.MixerLevels)); // 頼まれるまで読まない
        Assert.Equal(0, _desk.Opened);

        ch.Writer.TryWrite(F(MessageType.MixerWatch, new MixerWatchMsg(true)));
        await Until(() => Sent(MessageType.MixerLevels).Count == 1);
        Assert.Equal([255, 1, 128], Sent(MessageType.MixerLevels)[0]);
        await Task.Delay(300);
        Assert.Single(Sent(MessageType.MixerLevels)); // 同じ高さなら送らない

        _desk.Peaks["a"] = 1f;
        await Until(() => Sent(MessageType.MixerLevels).Count == 2);
        Assert.Equal([255, 1, 255], Sent(MessageType.MixerLevels)[1]);

        ch.Writer.TryWrite(F(MessageType.MixerWatch, new MixerWatchMsg(false)));
        await Until(() => _desk.Closed == _desk.Opened);
        _desk.Peaks["a"] = 0f;
        await Task.Delay(400);
        Assert.Equal(2, Sent(MessageType.MixerLevels).Count);

        // 出したまま切れても閉じる。次の接続は頼まれるまで送らない
        ch.Writer.TryWrite(F(MessageType.MixerWatch, new MixerWatchMsg(true)));
        await Until(() => Sent(MessageType.MixerLevels).Count == 3);
        ch.Writer.Complete();
        await run;
        Assert.Equal(_desk.Opened, _desk.Closed);
        var opened = _desk.Opened;

        var next = Channel.CreateUnbounded<Frame>();
        var run2 = hub.RunSessionAsync(Send, next.Reader, CancellationToken.None);
        await Until(() => Sent(MessageType.MixerState).Count == 2);
        await Task.Delay(400);
        Assert.Equal(opened, _desk.Opened);
        next.Writer.Complete();
        await run2;
    }

    [Fact]
    public async Task 行が替わったら_音の高さも新しい並びで送り直す()
    {
        var s = _desk.All["spk"].Sessions;
        s.Add(S("b", "beta.exe"));
        _desk.Peaks["b"] = 1f;
        var hub = Hub();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        ch.Writer.TryWrite(F(MessageType.MixerWatch, new MixerWatchMsg(true)));
        await Until(() => Sent(MessageType.MixerLevels).Count == 1);

        s.Add(S("a", "alpha.exe"));
        await Until(() => Sent(MessageType.MixerLevels).Count == 2);
        Assert.Equal([0, 2, 0, 255], Sent(MessageType.MixerLevels)[1]);
        lock (_sent)
        {
            var order = _sent.Where(x => x.Type is MessageType.MixerState or MessageType.MixerLevels).Select(x => x.Type).ToList();
            Assert.Equal([MessageType.MixerState, MessageType.MixerLevels, MessageType.MixerState, MessageType.MixerLevels], order); // 並びが先
        }

        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 端末から出力先を選ぶ_断りは_Reject_0x66()
    {
        var hub = Hub();
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Until(() => Sent(MessageType.MixerState).Count == 1);
        var ear = MixerService.OutputMark("ear");

        ch.Writer.TryWrite(F(MessageType.MixerOutput, new MixerOutputMsg("ear")));
        await Until(() => Sent(MessageType.Reject).Count == 1);
        Assert.Equal("""{"forType":102,"reason":"not_found"}""", Encoding.UTF8.GetString(Sent(MessageType.Reject)[0]));

        await hub.SetPanicAsync(true);
        ch.Writer.TryWrite(F(MessageType.MixerOutput, new MixerOutputMsg(ear)));
        await Until(() => Sent(MessageType.Reject).Count == 2);
        Assert.Equal("""{"forType":102,"reason":"panic"}""", Encoding.UTF8.GetString(Sent(MessageType.Reject)[1]));
        Assert.Empty(_desk.Switches);

        await hub.SetPanicAsync(false);
        ch.Writer.TryWrite(F(MessageType.MixerOutput, new MixerOutputMsg(ear)));
        await Until(() => Sent(MessageType.MixerState).Any(j => Encoding.UTF8.GetString(j).Contains($"\"output\":\"{ear}\"", StringComparison.Ordinal)));
        Assert.Equal(["ear"], _desk.Switches);
        ch.Writer.Complete();
        await run;
    }

    [Fact]
    public async Task 非常停止と機能オフの間は_マイクも切り替えない()
    {
        var mic = new Mic(false);
        var set = F(MessageType.MixerSet, new MixerSetMsg(MixerService.MicKey, Muted: true));
        async Task One(Settings s)
        {
            var ch = Channel.CreateUnbounded<Frame>();
            ch.Writer.TryWrite(set);
            ch.Writer.Complete();
            await Hub(s, mic).RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        }

        await One(new Settings { Panic = true });
        await One(new Settings { Features = new Features { Mixer = false } });
        Assert.False(mic.Muted);
        await One(new Settings());
        Assert.True(mic.Muted);
    }

    [Fact]
    public async Task 行の絵は_状態より先に_接続ごとに_1_回だけ送る_パネルと同じ絵は_2_回送らない()
    {
        byte[] chrome = [1, 2, 3], game = [4, 5, 6];
        var icons = new Icons { Png = { [@"C:\a\chrome.exe"] = chrome, [@"C:\a\game.exe"] = game } };
        var s = _desk.All["spk"].Sessions;
        s.AddRange([S("1", "chrome.exe", path: @"C:\a\chrome.exe"), S("2", "game.exe", path: @"C:\a\game.exe")]);
        var panel = new Panel
        {
            Pages = [new PanelPageDef { Id = "p", Name = "p", Buttons = [new PanelButtonDef { Id = "b", Label = "b", Icon = PanelLimits.ExeIcon, Action = new OpenAction { Kind = "app", Target = @"C:\a\chrome.exe" } }] }],
        };
        var hub = Hub(new Settings { Panel = panel }, icons: icons);
        var ch = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
        await Until(() => Sent(MessageType.MixerState).Any(j => Encoding.UTF8.GetString(j).Contains(Mark(game), StringComparison.Ordinal)));
        s.RemoveAt(1);
        await Task.Delay(300);
        s.Add(S("2", "game.exe", path: @"C:\a\game.exe"));
        await Task.Delay(300);
        ch.Writer.Complete();
        await run;

        Assert.Equal([Mark(chrome), Mark(game)], Sent(MessageType.ButtonArt).Select(p => Convert.ToHexStringLower(p.AsSpan(0, 8))));
        Assert.Equal(game, Sent(MessageType.ButtonArt)[1][8..]);
        lock (_sent)
        {
            var art = _sent.FindIndex(x => x.Type == MessageType.ButtonArt && x.Payload[8] == 4);
            var state = _sent.FindIndex(x => x.Type == MessageType.MixerState && Encoding.UTF8.GetString(x.Payload).Contains(Mark(game), StringComparison.Ordinal));
            Assert.True(art < state);
        }
    }
}
