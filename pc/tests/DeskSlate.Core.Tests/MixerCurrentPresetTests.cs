// 今のプリセット(2026-12-05): 当てた・保存した物を覚えて MixerState に載せる、音量の変化を止まってから書き戻す、
// 書き戻してはいけない場面(別のデバイス・別のプリセットへ替えた直後・当て直しの途中)、後から現れたアプリ(音量は動かさない)、設定が古い物に戻された時の直り。
// 音の口は、入れた音量が次の Read に出る偽(本物の既定のデバイスに触らない)。
using System.Text;

namespace DeskSlate.Core.Tests;

public sealed class MixerCurrentPresetTests
{
    private sealed class Live : IAudioDevice
    {
        private readonly Lock _lock = new();
        public string Default { get; set; } = "ear";
        public Dictionary<string, string> Names { get; } = new() { ["ear"] = "ヘッドホン", ["spk"] = "Speakers" };
        public Dictionary<string, float> Master { get; } = new() { ["ear"] = 0.3f, ["spk"] = 0.9f };
        public Dictionary<string, List<AudioSessionInfo>> Sessions { get; } = new()
        {
            ["ear"] = [new("ear-discord", "discord.exe", false, 0.8f, false, true)],
            ["spk"] = [new("spk-discord", "discord.exe", false, 0.1f, false, true), new("spk-game", "game.exe", false, 0.6f, false, true)],
        };

        public List<string> SessionSets { get; } = [];

        public AudioSnapshot Read()
        {
            lock (_lock)
            {
                return Names.TryGetValue(Default, out var name) ? new(true, Default, Master[Default], false, [.. Sessions[Default]], name) : AudioSnapshot.None;
            }
        }

        public void SetMaster(float? volume, bool? muted)
        {
            lock (_lock)
            {
                Master[Default] = volume ?? Master[Default];
            }
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
            lock (_lock)
            {
                SessionSets.Add(id);
                foreach (var list in Sessions.Values)
                {
                    var i = list.FindIndex(s => s.Id == id);
                    if (i >= 0)
                    {
                        list[i] = list[i] with { Volume = volume ?? list[i].Volume, Muted = muted ?? list[i].Muted };
                    }
                }
            }
        }

        /// <summary>出力先の一覧を聞かれた時に、先に 1 回だけ行う事(当てる・戻すの途中に、見回りが重なった時の代わり)。</summary>
        public Action? OnOutputs { get; set; }

        public IReadOnlyList<AudioOutput> Outputs()
        {
            var first = OnOutputs;
            OnOutputs = null;
            first?.Invoke();
            return Names.Select(kv => new AudioOutput(kv.Key, kv.Value)).ToList();
        }

        /// <summary>真なら、既定のデバイスを切り替えられない。</summary>
        public bool Stuck { get; set; }

        public bool SetDefault(string deviceId)
        {
            if (Stuck)
            {
                return false;
            }

            Default = deviceId;
            return true;
        }

        /// <summary>人が Windows の側で音量を変えた。</summary>
        public void Turn(string id, float volume) => SetSession(id, volume, null);
    }

    private static MixerPreset Preset(string id, string name, string device, int master, params (string Key, int Volume)[] apps) => new()
    {
        Id = id,
        Name = name,
        DeviceId = device,
        DeviceName = device == "ear" ? "ヘッドホン" : "Speakers",
        MasterVolume = master,
        Apps = [.. apps.Select(a => new MixerPresetApp { Key = a.Key, Volume = a.Volume })],
    };

    private static MixerPreset Ear() => Preset("p-ear", "イヤホン", "ear", 30, ("discord.exe", 80), ("game.exe", 25));

    private Settings _settings = new();
    private int _writes;
    private readonly FixedClock _clock = new();

    private MixerService Mixer(Live d, IReadOnlyList<TimeSpan>? retry = null) => new(d, () => _settings, _ => { }, retry ?? [])
    {
        Clock = _clock,
        Background = work => work(), // 自動で当てる仕事をその場で回す
        Save = change =>
        {
            _settings = change(_settings).Normalize();
            _writes++;
            return Task.CompletedTask;
        },
    };

    private MixerPreset Saved(string id = "p-ear") => _settings.MixerPresets.Single(p => p.Id == id);

    /// <summary>中身で比べる(Normalize で一覧は作り直される)。</summary>
    private static void AssertSame(MixerPreset a, MixerPreset b)
    {
        Assert.Equal(a with { Apps = [] }, b with { Apps = [] });
        Assert.Equal(a.Apps, b.Apps);
    }

    private static int VolumeOf(MixerPreset p, string key) => p.Apps.Single(a => a.Key == key).Volume;

    /// <summary>動かしている最中は書かないので、止まったと見る時間を空けて 2 回読む。</summary>
    private void Settle(MixerService m)
    {
        m.Refresh();
        _clock.NowUs += (long)MixerService.LevelSettle.TotalMicroseconds;
        m.Refresh();
    }

    [Fact]
    public void 動かしている最中は_見回りが重なって同じ値を続けて読んでも書かない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var before = _writes;
        foreach (var v in new[] { 0.5f, 0.4f, 0.3f })
        {
            d.Turn("ear-discord", v); // 端末のつまみは 80 ミリ秒ごとに送る。ミキサーの見回りとボタンの値の見回りが、その間に続けて読む
            m.Refresh();
            m.Refresh();
            _clock.NowUs += 80_000;
            m.Refresh();
        }

        Assert.Equal(before, _writes);
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe"));
        Settle(m);
        Assert.Equal(30, VolumeOf(Saved(), "discord.exe"));
        Assert.Equal(before + 1, _writes);
    }

    [Fact]
    public void 当てたプリセットが今のプリセットになり_MixerState_と設定に載る()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        m.Refresh();
        Assert.Null(m.Current.CurrentPreset);
        Assert.DoesNotContain("currentPreset", Encoding.UTF8.GetString(MessageJson.Serialize(m.Current)), StringComparison.Ordinal); // 無ければ書かない

        Assert.Null(m.ApplyPreset(Ear()));
        Assert.Equal("p-ear", m.Current.CurrentPreset);
        Assert.Equal("p-ear", _settings.MixerCurrentPreset);
        Assert.Contains("\"currentPreset\":\"p-ear\"", Encoding.UTF8.GetString(MessageJson.Serialize(m.Current)), StringComparison.Ordinal);

        // 人が別のデバイスへ切り替えている間は出さず、戻ったらまた出す
        d.Default = "spk";
        m.Refresh();
        Assert.Null(m.Current.CurrentPreset);
        d.Default = "ear";
        m.Refresh();
        Assert.Equal("p-ear", m.Current.CurrentPreset);
    }

    [Fact]
    public void 音量を変えると_止まってから今のプリセットに書き戻す_変わらなければ書かない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe"));
        var before = _writes;
        Settle(m);
        Settle(m);
        Assert.Equal(before, _writes); // 同じ状態では 1 回も書かない(設定のファイルを書き続けない)

        d.Turn("ear-discord", 0.55f);
        m.Refresh();
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe")); // 動かしている最中はまだ
        _clock.NowUs += (long)MixerService.LevelSettle.TotalMicroseconds;
        m.Refresh();
        Assert.Equal(55, VolumeOf(Saved(), "discord.exe"));
        Assert.Equal(before + 1, _writes);

        m.Apply(new MixerSetMsg(MixerService.MasterKey, Volume: 42)); // 端末のフェーダー
        Settle(m);
        Assert.Equal(42, Saved().MasterVolume);
        Assert.Equal(25, VolumeOf(Saved(), "game.exe")); // 今は行の無いアプリの保存は残す
        Assert.Equal("イヤホン", Saved().Name);
    }

    [Fact]
    public void 保存に無かったアプリは足す()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        d.Sessions["ear"].Add(new("ear-vlc", "vlc.exe", false, 0.4f, true, true));
        Settle(m);
        Assert.Equal(new MixerPresetApp { Key = "vlc.exe", Volume = 40, Muted = true }, Saved().Apps.Single(a => a.Key == "vlc.exe"));
    }

    [Fact]
    public void 別のデバイスへ切り替わっている間は書き戻さない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var saved = Saved();

        d.Default = "spk"; // イヤホンを抜いて、Windows がスピーカーへ切り替えた
        Settle(m);
        d.Turn("spk-discord", 0.33f);
        Settle(m);
        Assert.Equal(saved.Apps, Saved().Apps);
        Assert.Equal((saved.DeviceId, saved.MasterVolume), (Saved().DeviceId, Saved().MasterVolume));
        Assert.Equal("p-ear", _settings.MixerCurrentPreset); // 戻ればまた今のプリセット

        d.Default = "none"; // デバイスが 1 つも無い
        Settle(m);
        Assert.Equal(saved.Apps, Saved().Apps);
    }

    [Fact]
    public void 同じデバイスの別のプリセットへ替えても_前のプリセットは変わらない()
    {
        var call = Preset("p-call", "通話", "ear", 60, ("discord.exe", 100));
        _settings = new Settings { MixerPresets = [Ear(), call] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();

        Assert.Null(m.ApplyPreset(call));
        Settle(m);
        Assert.Equal("p-call", m.Current.CurrentPreset);
        Assert.Equal(ear, Saved() with { Apps = ear.Apps });
        Assert.Equal(ear.Apps, Saved().Apps);
        Assert.Equal(100, VolumeOf(Saved("p-call"), "discord.exe"));

        d.Turn("ear-discord", 0.9f);
        Settle(m);
        Assert.Equal(90, VolumeOf(Saved("p-call"), "discord.exe"));
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe"));
    }

    [Fact]
    public void 後から現れたアプリの音量は動かさず_現れた時の音量を保存する()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        d.SessionSets.Clear();

        d.Sessions["ear"].Add(new("ear-game", "game.exe", false, 0.4f, false, true)); // 後からゲームを起動した(当てるのは手でだけなので、音量は入れない)
        Settle(m);
        Settle(m);
        Assert.Empty(d.SessionSets);
        Assert.Equal(0.4f, d.Sessions["ear"].Single(s => s.Id == "ear-game").Volume);
        Assert.Equal(40, VolumeOf(Saved(), "game.exe"));
    }

    [Fact]
    public async Task 当て直しの途中は書き戻さない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d, retry: [TimeSpan.FromMilliseconds(150)]);
        Assert.Null(m.ApplyPreset(Ear())); // game.exe の行がまだ無い → 当て直しを待つ
        d.Turn("ear-discord", 0.1f);
        Settle(m);
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe"));

        for (var i = 0; i < 100 && VolumeOf(Saved(), "discord.exe") != 10; i++)
        {
            await Task.Delay(20);
            _clock.NowUs += 20_000;
            m.Refresh();
        }

        Assert.Equal(10, VolumeOf(Saved(), "discord.exe")); // 終わったら書き戻す
    }

    [Fact]
    public void 起動の時は前の今のプリセットを続け_その時の音量は当て直さずに書き戻す()
    {
        _settings = new Settings { MixerPresets = [Ear()], MixerCurrentPreset = "p-ear" }.Normalize();
        var d = new Live();
        d.Sessions["ear"].Add(new("ear-game", "game.exe", false, 0.7f, false, true));
        var m = Mixer(d);
        Settle(m);
        Assert.Equal("p-ear", m.Current.CurrentPreset);
        Assert.Empty(d.SessionSets); // 起動しただけで音量を動かさない
        Assert.Equal(70, VolumeOf(Saved(), "game.exe"));
    }

    [Fact]
    public void プリセットを消すと今のプリセットも無くなる_設定が古い物に戻されても次の読み直しで直る()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        d.Turn("ear-discord", 0.2f);
        Settle(m);
        Assert.Equal(20, VolumeOf(Saved(), "discord.exe"));

        _settings = new Settings { MixerPresets = [Ear()] }; // 画面が古い写しで設定を丸ごと置き換えた
        Settle(m);
        Assert.Equal(20, VolumeOf(Saved(), "discord.exe"));
        Assert.Equal("p-ear", _settings.MixerCurrentPreset);

        _settings = (_settings with { MixerPresets = [] }).Normalize();
        Assert.Equal("", _settings.MixerCurrentPreset); // 消したプリセットは指さない
        var writes = _writes;
        Settle(m);
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal(writes, _writes);
    }

    [Fact]
    public void PC_の画面で保存した物を今のプリセットにする()
    {
        var d = new Live();
        var m = Mixer(d);
        var p = m.Capture("今の")!;
        _settings = _settings with { MixerPresets = [p], MixerCurrentPreset = p.Id };
        m.SetCurrent(p);
        Assert.Equal(p.Id, m.Current.CurrentPreset);
        d.Turn("ear-discord", 0.15f);
        Settle(m);
        Assert.Equal(15, VolumeOf(Saved(p.Id), "discord.exe"));
        Assert.DoesNotContain(d.SessionSets, s => s != "ear-discord");
    }

    [Fact]
    public void プリセットを当てるボタンは_今のプリセットの間だけ点く()
    {
        var call = Preset("p-call", "通話", "ear", 60, ("discord.exe", 100));
        _settings = new Settings
        {
            MixerPresets = [Ear(), call],
            Panel = PanelSamples.Of(
                PanelSamples.Button("ear", new AudioAction { Command = "preset", Preset = "p-ear" }),
                PanelSamples.Button("call", new AudioAction { Command = "preset", Preset = "p-call" }),
                PanelSamples.Button("mute", new AudioAction { Command = "preset", Preset = "p-ear" }) with { Live = "mute:master" }, // 状態を持つ Live が先
                PanelSamples.Button("vol", new AudioAction { Command = "up", Target = "master" })),
        };
        var d = new Live();
        var m = Mixer(d);
        var x = new DeskServices(Mixer: m);

        Assert.Equal(new Dictionary<string, bool> { ["ear"] = false, ["call"] = false, ["mute"] = false }, LiveValues.Snapshot(_settings, DateTimeOffset.UnixEpoch, x).States);
        Assert.Null(m.ApplyPreset(Ear()));
        Assert.Equal(new Dictionary<string, bool> { ["ear"] = true, ["call"] = false, ["mute"] = false }, LiveValues.Snapshot(_settings, DateTimeOffset.UnixEpoch, x).States);
        Assert.Null(m.ApplyPreset(call));
        Assert.Equal(new Dictionary<string, bool> { ["ear"] = false, ["call"] = true, ["mute"] = false }, LiveValues.Snapshot(_settings, DateTimeOffset.UnixEpoch, x).States);
        d.Default = "spk"; // 別のデバイスの間は今のプリセットを出さない
        Assert.False(LiveValues.Snapshot(_settings, DateTimeOffset.UnixEpoch, x).States["call"]);
    }

    // ---- 元に戻す(2026-12-07) ----

    [Fact]
    public void 戻すと当てる前のデバイスと今のプリセットへ戻り_当てたプリセットには書き戻さない_1_回だけ()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        m.Refresh();
        Assert.Null(m.Current.CanUndo);
        Assert.Equal(Reasons.NotFound, m.Undo()); // まだ何も当てていない

        Assert.Null(m.ApplyPreset(Ear()));
        Assert.True(m.Current.CanUndo);
        Settle(m);
        var ear = Saved();

        Assert.Null(m.Undo());
        Assert.Equal("spk", d.Default);
        Assert.Equal(0.9f, d.Master["spk"]);
        Assert.Null(m.Current.CanUndo);
        Assert.Null(m.Current.CurrentPreset); // 当てる前は今のプリセットが無かった
        Settle(m);
        AssertSame(ear, Saved());
        Assert.Equal("", _settings.MixerCurrentPreset);
        Assert.Equal(Reasons.NotFound, m.Undo()); // 2 回目は無い
        Assert.Equal("spk", d.Default);
    }

    [Fact]
    public void 同じデバイスの別のプリセットから戻すと_前のプリセットの音量と今のプリセットに戻る()
    {
        var call = Preset("p-call", "通話", "ear", 60, ("discord.exe", 100));
        _settings = new Settings { MixerPresets = [Ear(), call] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();

        Assert.Null(m.ApplyPreset(call));
        Settle(m);
        Assert.Equal(1f, d.Sessions["ear"].Single().Volume);

        Assert.Null(m.Undo());
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3);
        Assert.Equal(0.3f, d.Master["ear"], 3);
        Assert.Equal("p-ear", m.Current.CurrentPreset);
        Settle(m);
        AssertSame(ear, Saved());
        Assert.Equal(100, VolumeOf(Saved("p-call"), "discord.exe")); // 戻した音量を、当てたプリセットに書かない
        Assert.Equal("p-ear", _settings.MixerCurrentPreset);
    }

    /// <summary>上書きは、人が選んで残した物。戻した後の音量(当てる前の物)が、そこへ書き戻されて消えてはいけない(上書きの後に音量を動かした・間に消して戻した時も)。</summary>
    [Theory]
    [InlineData("spk", false, false)]
    [InlineData("ear", false, false)]
    [InlineData("ear", true, false)]
    [InlineData("ear", false, true)]
    public void 前のプリセットを今の音量で上書きしてから戻しても_上書きした中身は変わらない(string device, bool move, bool delete)
    {
        _settings = new Settings { MixerPresets = [Ear(), Preset("p-other", "別", device, 60, ("discord.exe", 100))] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        Assert.Null(m.ApplyPreset(Saved("p-other")));
        Settle(m);
        var over = m.Capture("イヤホン")! with { Id = "p-ear" };
        _settings = _settings with { MixerPresets = [.. _settings.MixerPresets.Select(p => p.Id == "p-ear" ? over : p)] };
        m.SetCurrent(over);
        Settle(m);
        if (move)
        {
            d.Turn("ear-discord", 0.4f);
            Settle(m);
            over = Saved();
            Assert.Equal(40, VolumeOf(over, "discord.exe"));
        }

        if (delete)
        {
            _settings = _settings with { MixerPresets = [Saved("p-other")] };
            Settle(m);
        }

        Assert.Null(m.Undo());
        Settle(m);
        if (delete)
        {
            _settings = _settings with { MixerPresets = [over, Saved("p-other")] };
            Settle(m);
        }

        Assert.Equal(("ear", 0.8f), (d.Default, d.Sessions["ear"].Single().Volume));
        AssertSame(over, Saved());
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal("", _settings.MixerCurrentPreset);
    }

    /// <summary>
    /// 当てた先のデバイスから手で離れた後は、そこの音量を当てる前に戻せない(入れられるのは既定の間だけ)。
    /// 前のプリセットを今の物に戻すと、次にそのデバイスへ替えた時に、当てた音量が前のプリセットへ書き戻されて、中身が消える。
    /// </summary>
    [Theory]
    [InlineData(false, 1f)] // 音量は、当てた物のまま残る(人の操作なしに音は変えない)
    [InlineData(true, 0.8f)] // 自動で当てる設定なら、前のプリセットが当たる
    public void 当てた後に手でデバイスを替えてから戻しても_前のプリセットの中身は変わらない(bool auto, float volume)
    {
        _settings = new Settings { MixerAutoPreset = auto, MixerPresets = [Ear(), Preset("p-call", "通話", "ear", 60, ("discord.exe", 100))] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();
        Hand("spk");
        Assert.Null(m.ApplyPreset(Saved("p-call"))); // ear へ替わる
        Settle(m);
        Hand("spk");

        Assert.Null(m.Undo());
        Assert.Equal("spk", d.Default);
        Settle(m);
        Hand("ear");
        AssertSame(ear, Saved());
        Assert.Equal(volume, d.Sessions["ear"].Single().Volume, 3);
        Assert.Equal(auto ? "p-ear" : null, m.Current.CurrentPreset);

        void Hand(string device)
        {
            d.Default = device;
            Settle(m);
            _clock.NowUs += (long)MixerService.AutoSettle.TotalMicroseconds;
            Settle(m);
        }
    }

    /// <summary>控えに戻した中身も、人が選んで残した物。順は AppHost.RestoreAsync と同じ(今のプリセットを無しにしてから、設定を入れ替える)。</summary>
    [Fact]
    public void 設定を控えに戻してから元に戻しても_控えから戻したプリセットの中身は変わらない()
    {
        var other = Preset("p-other", "別", "ear", 60, ("discord.exe", 100));
        _settings = new Settings { MixerPresets = [Ear(), other] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        Assert.Null(m.ApplyPreset(other));
        Settle(m);
        var old = Preset("p-ear", "イヤホン", "ear", 44, ("discord.exe", 5));
        m.SetCurrent(new MixerPreset());
        _settings = SettingsBackup.Restore(_settings, _settings with { MixerPresets = [old, other] });
        Settle(m);

        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3); // 音量は、当てる前に戻る
        AssertSame(old, Saved());
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal("", _settings.MixerCurrentPreset);
    }

    /// <summary>上書きを取り消した中身も、人が選んで残した物。使用中の物ではない間に取り消すので、知らせは来ない: 戻す時に、当てた時の中身と比べる。</summary>
    [Fact]
    public void 上書きを取り消したプリセットは_元に戻しても_取り消した中身のまま()
    {
        var old = Preset("p-ear", "イヤホン", "ear", 44, ("discord.exe", 5));
        _settings = new Settings { MixerPresets = [old, Preset("p-call", "通話", "ear", 60, ("discord.exe", 100))] };
        var d = new Live();
        var m = Mixer(d);
        var over = m.Capture("イヤホン")! with { Id = "p-ear" };
        _settings = _settings with { MixerPresets = [over, Saved("p-call")] };
        m.SetCurrent(over);
        Settle(m);
        Assert.Null(m.ApplyPreset(Saved("p-call")));
        Settle(m);
        _settings = _settings with { MixerPresets = [old, Saved("p-call")] };
        Settle(m);

        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3); // 音量は、当てる前に戻る
        AssertSame(old, Saved());
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal("", _settings.MixerCurrentPreset);
    }

    /// <summary>使用中の物をもう一度当ててから音量を動かしても、戻せば、使用中のまま音量と中身が当てる前に戻る(人が中身を替えたのではなく、自動の保存)。</summary>
    [Fact]
    public void 使用中の物を当て直した後に音量を動かしてから戻しても_使用中のまま()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();
        Assert.Null(m.ApplyPreset(ear));
        foreach (var v in new[] { 0.5f, 0.2f })
        {
            d.Turn("ear-discord", v);
            Settle(m);
        }

        Assert.Equal(20, VolumeOf(Saved(), "discord.exe"));
        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3);
        AssertSame(ear, Saved());
        Assert.Equal("p-ear", m.Current.CurrentPreset);
    }

    /// <summary>自分で保存し直した物は、その時の中身が前と同じでも、人が残した物。戻した音量が、そこへ書き戻されて消えてはいけない。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 使用中の物を自分で保存し直したら_戻しても中身は変わらない(bool moveAfter)
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        Assert.Null(m.ApplyPreset(Saved()));
        if (moveAfter)
        {
            m.SetCurrent(Saved());
        }

        d.Turn("ear-discord", 0.4f);
        Settle(m);
        if (!moveAfter)
        {
            m.SetCurrent(Saved());
        }

        var kept = Saved();
        Assert.Equal(40, VolumeOf(kept, "discord.exe"));
        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3); // 音量は、当てる前に戻る
        AssertSame(kept, Saved());
        Assert.Null(m.Current.CurrentPreset);
    }

    /// <summary>音量を動かしてすぐ「元に戻す」を押すと、戻す途中に、動かした音量の自動の保存が重なる事がある。</summary>
    [Fact]
    public void 戻す途中に自動の保存が重なっても戻せる()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();
        Assert.Null(m.ApplyPreset(ear));
        d.Turn("ear-discord", 0.4f);
        m.Refresh();
        _clock.NowUs += (long)MixerService.LevelSettle.TotalMicroseconds;
        d.OnOutputs = () => m.Refresh();
        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3);
        AssertSame(ear, Saved());
        Assert.Equal("p-ear", m.Current.CurrentPreset);
    }

    /// <summary>消した物を札の「元に戻す」で戻す。使用中のまま消したなら、また使用中になる。その間に音量を当てる前へ戻していたら、ならない(今の音量が、中身へ書き戻される)。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 使用中の物を消して戻すと_また使用中になる_間に元に戻していたら中身を守る(bool undo)
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        d.Turn("ear-discord", 0.6f);
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();
        _settings = (_settings with { MixerPresets = [] }).Normalize();
        Settle(m);
        Assert.Null(m.Current.CurrentPreset);
        if (undo)
        {
            Assert.Null(m.Undo());
            Settle(m);
        }

        _settings = _settings with { MixerPresets = [ear] };
        Settle(m);
        AssertSame(ear, Saved());
        Assert.Equal(undo ? null : "p-ear", m.Current.CurrentPreset);
        Assert.Equal(undo ? "" : "p-ear", _settings.MixerCurrentPreset);
        Assert.Equal(undo ? 0.6f : 0.8f, d.Sessions["ear"].Single().Volume, 3);
    }

    /// <summary>戻る先のプリセットが消えていた時は、使用中の物は無しになる。覚えていると、消したのを取り消した時に使用中になり、その間に変えた音量が中身へ書き戻される。</summary>
    [Fact]
    public void 戻る先のプリセットが消えていたら_後で消したのを取り消しても_使用中にならない()
    {
        var other = Preset("p-other", "別の物", "ear", 30, ("discord.exe", 10));
        _settings = new Settings { MixerPresets = [Ear(), other] };
        var d = new Live();
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        Settle(m);
        var ear = Saved();
        Assert.Null(m.ApplyPreset(other));
        _settings = (_settings with { MixerPresets = [other] }).Normalize();
        Assert.Null(m.Undo());
        Settle(m);
        d.Turn("ear-discord", 0.25f);
        Settle(m);
        _settings = _settings with { MixerPresets = [ear, other] };
        Settle(m);
        AssertSame(ear, Saved());
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal("", _settings.MixerCurrentPreset);
    }

    [Fact]
    public void 戻すと_切り替えた先のデバイスの音量も当てる前に戻る()
    {
        var ear = Preset("p-ear", "ヘッドホン用", "ear", 55, ("discord.exe", 20));
        _settings = new Settings { MixerPresets = [ear] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(ear));
        Assert.Equal(0.55f, d.Master["ear"], 3);
        Assert.Equal(0.2f, d.Sessions["ear"].Single().Volume, 3);
        Settle(m);

        Assert.Null(m.Undo());
        Settle(m);
        Assert.Equal("spk", d.Default);
        Assert.Equal(0.9f, d.Master["spk"], 3);
        Assert.Equal(0.3f, d.Master["ear"], 3);
        Assert.Equal(0.8f, d.Sessions["ear"].Single().Volume, 3);
        AssertSame(ear, Saved()); // プリセットの中身は変わらない
    }

    [Fact]
    public void 戻す時に切り替えられなければ_音量もプリセットも変えない()
    {
        var ear = Preset("p-ear", "ヘッドホン用", "ear", 55, ("discord.exe", 20));
        _settings = new Settings { MixerPresets = [ear] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(ear));
        d.Stuck = true;
        Assert.Equal(Reasons.WriteFailed, m.Undo());
        Settle(m);
        Assert.Equal("ear", d.Default);
        Assert.Equal(0.55f, d.Master["ear"], 3);
        Assert.Equal(0.2f, d.Sessions["ear"].Single().Volume, 3);
        AssertSame(ear, Saved());
    }

    [Fact]
    public void 戻せるのは当ててから_60_秒の間だけ()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live { Default = "spk" };
        var m = Mixer(d);
        Assert.Null(m.ApplyPreset(Ear()));
        _clock.NowUs += (long)MixerService.UndoWindow.TotalMicroseconds - 1;
        m.Refresh();
        Assert.True(m.Current.CanUndo);
        _clock.NowUs += 1;
        Assert.True(m.Refresh()); // canUndo が消えたので送り直す
        Assert.Null(m.Current.CanUndo);
        Assert.Equal(Reasons.NotFound, m.Undo());
        Assert.Equal("ear", d.Default);
    }

    [Fact]
    public async Task 戻した後は_前に当てた分の当て直しをしない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = Mixer(d, retry: [TimeSpan.FromMilliseconds(100)]);
        Assert.Null(m.ApplyPreset(Ear())); // game.exe の行がまだ無い → 当て直しを待つ
        Assert.Null(m.Undo());
        d.Sessions["ear"].Add(new("ear-game", "game.exe", false, 0.4f, false, true));
        await Task.Delay(400);
        Assert.Equal(0.4f, d.Sessions["ear"].Single(s => s.Id == "ear-game").Volume);
    }

    // ---- デバイスで自動切り替え(2026-12-07) ----

    private static MixerPreset Spk(string id = "p-spk", int master = 50) => Preset(id, "スピーカー", "spk", master, ("discord.exe", 20));

    /// <summary>自動切り替えの見回り: AutoSettle の間を空けて 2 回読む。</summary>
    private void Watch(MixerService m)
    {
        m.Refresh();
        _clock.NowUs += (long)MixerService.AutoSettle.TotalMicroseconds;
        m.Refresh();
    }

    [Fact]
    public void 自動切り替えがオンなら_替わったデバイスが_0_8_秒続いてから_そのデバイスのプリセットを当てる()
    {
        _settings = new Settings { MixerPresets = [Ear(), Spk()], MixerAutoPreset = true };
        var d = new Live();
        var m = Mixer(d);
        m.Refresh();

        d.Default = "spk"; // イヤホンを抜いた
        m.Refresh();
        _clock.NowUs += (long)MixerService.AutoSettle.TotalMicroseconds - 1;
        m.Refresh(); // 見回りが重なって続けて読んでも、まだ
        Assert.Equal(0.9f, d.Master["spk"]);
        Assert.Empty(d.SessionSets);
        _clock.NowUs += 1;
        m.Refresh();
        Assert.Equal(0.5f, d.Master["spk"], 3);
        Assert.Equal(0.2f, d.Sessions["spk"].Single(s => s.Id == "spk-discord").Volume, 3);
        Assert.Equal("p-spk", m.Current.CurrentPreset);
        Assert.True(m.Current.CanUndo); // 自動で当てた物も戻せる

        d.Default = "ear"; // 挿し直した
        Watch(m);
        Assert.Equal(0.3f, d.Master["ear"], 3);
        Assert.Equal("p-ear", m.Current.CurrentPreset);
        Assert.Equal("ear", d.Default); // 替わった先のデバイスのプリセットだけ当てる(別のデバイスへは切り替えない)
    }

    [Fact]
    public void 自動切り替えは_オフ_起動の最初_ばたつき_非常停止では当てない()
    {
        _settings = new Settings { MixerPresets = [Ear(), Spk()] };
        var d = new Live();
        var m = Mixer(d);
        m.Refresh();
        d.Default = "spk";
        Watch(m);
        Watch(m);
        Assert.Empty(d.SessionSets); // 設定がオフ(既定)

        _settings = _settings with { MixerAutoPreset = true };
        var started = Mixer(d); // 起動した時の既定が spk で、今のプリセットが無くても当てない
        Watch(started);
        Assert.Empty(d.SessionSets);

        d.Default = "ear"; // 一瞬だけ替わって戻った(Bluetooth のばたつき)
        started.Refresh();
        d.Default = "spk";
        Watch(started);
        Assert.Empty(d.SessionSets);

        _settings = _settings with { Panic = true };
        d.Default = "ear";
        Watch(started);
        Watch(started);
        Assert.Empty(d.SessionSets);
    }

    [Fact]
    public void 今のプリセットのデバイスへ戻っただけなら当てない_同じデバイスに何個かあれば_最後に使った物()
    {
        var call = Preset("p-call", "通話", "ear", 60, ("discord.exe", 100));
        _settings = new Settings { MixerPresets = [Ear(), call], MixerAutoPreset = true };
        var d = new Live();
        var m = Mixer(d);
        m.Refresh();
        Assert.Null(m.ApplyPreset(call));
        d.SessionSets.Clear();

        d.Default = "spk"; // スピーカーのプリセットは無い → 何もしない
        Watch(m);
        d.Default = "ear"; // 今のプリセット(通話)のデバイスへ戻っただけ
        Watch(m);
        Assert.Empty(d.SessionSets);
        Assert.Equal("p-call", m.Current.CurrentPreset);

        _settings = _settings with { MixerPresets = [Ear(), call, Spk()] };
        d.Default = "spk";
        Watch(m);
        Assert.Equal("p-spk", m.Current.CurrentPreset);
        d.Default = "ear";
        Watch(m);
        Assert.Equal("p-call", m.Current.CurrentPreset); // ear の最初(イヤホン)でなく、ear で最後に使った通話
        Assert.Equal(1f, d.Sessions["ear"].Single().Volume, 3);
    }

    [Fact]
    public void 手で当てた切り替えを_自動切り替えと取り違えない()
    {
        _settings = new Settings { MixerPresets = [Ear(), Spk("p-spk1", 50), Spk("p-spk2", 70)], MixerAutoPreset = true };
        var d = new Live();
        var m = Mixer(d);
        m.Refresh();
        Assert.Null(m.ApplyPreset(Spk("p-spk2", 70))); // 手で spk の 2 つ目を当てた(既定を spk へ切り替える)
        Watch(m);
        Watch(m);
        Assert.Equal("p-spk2", m.Current.CurrentPreset); // 自動が spk の 1 つ目で上書きしない
        Assert.Equal(0.7f, d.Master["spk"], 3);

        Assert.Null(m.Undo()); // 戻した切り替え(ear へ)でも当てない
        Watch(m);
        Watch(m);
        Assert.Null(m.Current.CurrentPreset);
        Assert.Equal("ear", d.Default);
    }

    [Fact]
    public async Task 当て直しの途中に替わったデバイスも_捨てずに_終わった後に当てる()
    {
        _settings = new Settings { MixerPresets = [Ear(), Spk()], MixerAutoPreset = true };
        var d = new Live { Default = "spk" };
        var m = Mixer(d, retry: [TimeSpan.FromMilliseconds(150)]);
        m.Refresh();
        Assert.Null(m.ApplyPreset(Ear())); // ear へ切り替え。game.exe がまだ無い → 当て直しを待つ
        d.Default = "spk"; // すぐ抜いた
        Watch(m);
        Assert.NotEqual("p-spk", m.Current.CurrentPreset); // 当て直しの途中はまだ当てない
        Assert.DoesNotContain(d.SessionSets, s => s.StartsWith("spk", StringComparison.Ordinal));

        for (var i = 0; i < 100 && m.Current.CurrentPreset != "p-spk"; i++)
        {
            await Task.Delay(20);
            m.Refresh();
        }

        Assert.Equal("p-spk", m.Current.CurrentPreset);
        Assert.Equal(0.5f, d.Master["spk"], 3);
    }

    // ---- 端末から保存(2026-12-07) ----

    [Fact]
    public async Task 端末から今の音量を保存すると_足して今のプリセットにする_音量は動かさない()
    {
        var d = new Live();
        var m = Mixer(d);
        m.Refresh();
        Assert.True(m.Current.CanSave);

        Assert.Null(await m.SaveNewAsync("  机の\n上  "));
        var p = Assert.Single(_settings.MixerPresets);
        Assert.Equal(("机の上", "ear", "ヘッドホン", 30), (p.Name, p.DeviceId, p.DeviceName, p.MasterVolume));
        Assert.Equal(80, VolumeOf(p, "discord.exe"));
        Assert.Equal(p.Id, _settings.MixerCurrentPreset);
        Assert.Equal(p.Id, m.Current.CurrentPreset);
        Assert.Empty(d.SessionSets);

        d.Turn("ear-discord", 0.25f); // この後の変化は、保存した物に自動で入る
        Settle(m);
        Assert.Equal(25, VolumeOf(Saved(p.Id), "discord.exe"));

        Assert.Null(await m.SaveNewAsync(new string('長', 30)));
        Assert.Equal(new string('長', MixerPresetLimits.MaxName), _settings.MixerPresets[^1].Name); // 20 文字で切る
    }

    [Fact]
    public async Task 端末からの保存を断る_空の名前_8_個_デバイスが無い_書く口が無い()
    {
        var d = new Live();
        var m = Mixer(d);
        Assert.Equal(Reasons.Empty, await m.SaveNewAsync(" \t\n "));

        _settings = new Settings { MixerPresets = [.. Enumerable.Range(0, MixerPresetLimits.MaxPresets).Select(i => Preset($"p{i}", $"n{i}", "ear", 10))] };
        Assert.Equal(Reasons.Full, await m.SaveNewAsync("9 個目"));
        Assert.Equal(MixerPresetLimits.MaxPresets, _settings.MixerPresets.Count);

        _settings = new Settings();
        d.Default = "none";
        m.Refresh();
        Assert.Null(m.Current.CanSave);
        Assert.Equal(Reasons.NotFound, await m.SaveNewAsync("無い"));
        Assert.Empty(_settings.MixerPresets);

        d.Default = "ear";
        var noSave = new MixerService(d, () => _settings, _ => { }, []);
        noSave.Refresh();
        Assert.Null(noSave.Current.CanSave); // 書く口が無ければ端末に保存の鍵を出させない
        Assert.Equal(Reasons.WriteFailed, await noSave.SaveNewAsync("書けない"));
    }

    [Fact]
    public void 書く口が無ければ_覚えるだけで設定には触らない()
    {
        _settings = new Settings { MixerPresets = [Ear()] };
        var d = new Live();
        var m = new MixerService(d, () => _settings, _ => { }, []);
        Assert.Null(m.ApplyPreset(Ear()));
        d.Turn("ear-discord", 0.2f);
        Settle(m);
        Assert.Equal("p-ear", m.Current.CurrentPreset);
        Assert.Equal(80, VolumeOf(Saved(), "discord.exe"));
        Assert.Equal("", _settings.MixerCurrentPreset);
    }
}
