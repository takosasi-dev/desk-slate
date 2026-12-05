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

        public IReadOnlyList<AudioOutput> Outputs() => Names.Select(kv => new AudioOutput(kv.Key, kv.Value)).ToList();

        public bool SetDefault(string deviceId)
        {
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

    private MixerService Mixer(Live d, IReadOnlyList<TimeSpan>? retry = null) => new(d, () => _settings, _ => { }, retry ?? [])
    {
        Save = change =>
        {
            _settings = change(_settings).Normalize();
            _writes++;
            return Task.CompletedTask;
        },
    };

    private MixerPreset Saved(string id = "p-ear") => _settings.MixerPresets.Single(p => p.Id == id);

    private static int VolumeOf(MixerPreset p, string key) => p.Apps.Single(a => a.Key == key).Volume;

    /// <summary>動かしている最中は書かないので、同じ値で 2 回読む。</summary>
    private static void Settle(MixerService m)
    {
        m.Refresh();
        m.Refresh();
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
