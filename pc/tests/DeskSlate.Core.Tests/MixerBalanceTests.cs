// 声とゲームの音のつまみ(2026-12-26)の、MixerService の側: 下げるだけ・必ず元の音量を返す・書いてから下げる・書き過ぎない。
// 音の口は、Windows と同じ振る舞いの偽(音量はデバイスごと・AudioSessionInfo.Unit ごとに最後の物を覚え、開き直したアプリはその音量で現れる。入れられるのは既定のデバイスだけ)。
using System.Text.Json;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class MixerBalanceTests
{
    private const string Voice = "discord.exe";
    private const string Game = "game.exe";
    private const string Browser = "browser.exe";

    /// <summary>偽の PC。アプリの呼び名は exe 名。「a\same.exe」のように場所を付けると、名前が同じ別の物、「same.exe#通話」のように番号を付けると、1 つのアプリが分けている別の音になる。</summary>
    internal sealed class Pc : IAudioDevice
    {
        private const string Root = @"C:\Users\someone\";

        private readonly Lock _lock = new();
        private readonly Dictionary<(string Device, string Exe), float> _kept = [];
        private readonly Dictionary<string, List<AudioSessionInfo>> _sessions = new() { ["spk"] = [], ["ear"] = [] };
        private int _next;

        public string Default { get; set; } = "spk";
        public List<(string Exe, float Volume)> Sets { get; } = [];
        public int Reads { get; private set; }
        public int MasterSets { get; private set; }
        public int MuteSets { get; private set; }

        /// <summary>入れても入らない間(音の口が忙しい・切り替えの途中)。</summary>
        public bool Deaf { get; set; }

        /// <summary>音の口が音量を覚える刻み(0 なら、入れたとおりに覚える)。</summary>
        public float Step { get; init; }

        /// <summary>次に読まれる直前に 1 回だけ呼ぶ(ほかのスレッドが、その間に来た時)。</summary>
        public Action? Reading { get; set; }

        /// <summary>次の 1 回の読みで、一覧から抜ける物(本物は、読めなかったセッションを 1 つずつ飛ばす)。</summary>
        public Index? Missed { get; set; }

        /// <summary>閉じて開き直しても同じ Id で現れる(アプリが動いたまま、音だけを止めてまた鳴らした)。</summary>
        public bool SameIds { get; init; }

        /// <summary>音量を入れる直前に呼ぶ(アプリと、入れる音量)。</summary>
        public Action<string, float>? Setting { get; set; }

        /// <summary>既定のデバイスを切り替える直前に呼ぶ(その時の音量を見る)。</summary>
        public Action? Switching { get; set; }

        /// <summary>既定のデバイスを切り替えられない間。</summary>
        public bool Stuck { get; set; }

        private static string? NameOf(AudioSessionInfo x) => x.Unit?[Root.Length..] ?? x.Exe;

        public AudioSnapshot Read()
        {
            var reading = Reading;
            Reading = null;
            reading?.Invoke();
            lock (_lock)
            {
                Reads++;
                if (!_sessions.TryGetValue(Default, out var now))
                {
                    return AudioSnapshot.None;
                }

                List<AudioSessionInfo> list = [.. now];
                if (Missed is { } i)
                {
                    list.RemoveAt(i.GetOffset(list.Count));
                    Missed = null;
                }

                return new(true, Default, 0.7f, false, list, Default + " の名前");
            }
        }

        public void SetMaster(float? volume, bool? muted) => MasterSets++;

        public void SetSession(string id, float? volume, bool? muted)
        {
            lock (_lock)
            {
                if (!_sessions.TryGetValue(Default, out var now) || now.FindIndex(x => x.Id == id) is not (>= 0 and var i))
                {
                    return;
                }

                MuteSets += muted is null ? 0 : 1;
                if (volume is { } v)
                {
                    Assert.InRange(v, 0f, 1f); // 本物は、範囲の外を断る
                    Setting?.Invoke(NameOf(now[i]) ?? "", v);
                    Sets.Add((NameOf(now[i]) ?? "", v));
                }

                if (!Deaf)
                {
                    now[i] = now[i] with { Volume = volume is not { } to ? now[i].Volume : Step > 0 ? MathF.Round(to / Step) * Step : to, Muted = muted ?? now[i].Muted };
                    if (NameOf(now[i]) is { } exe)
                    {
                        _kept[(Default, exe)] = now[i].Volume;
                    }
                }
            }
        }

        public IReadOnlyList<AudioOutput> Outputs() => [.. _sessions.Keys.Select(d => new AudioOutput(d, d + " の名前"))];

        public bool SetDefault(string deviceId)
        {
            Switching?.Invoke();
            Default = Stuck ? Default : deviceId;
            return !Stuck;
        }

        /// <summary>アプリが音を出し始める。音量は、このデバイスでこのアプリに最後に入れられた物(volume は、人が前から決めてあった音量)。</summary>
        public void Open(string? exe, float? volume = null, string? device = null)
        {
            lock (_lock)
            {
                var at = device ?? Default;
                if (exe is not null && volume is { } v)
                {
                    _kept[(at, exe)] = v;
                }

                var path = exe?.IndexOfAny(['\\', '#']) >= 0 ? Root + exe.Split('#')[0] : null;
                var id = SameIds ? Enumerable.Range(0, 9).Select(i => $"{at}|{exe}|{i}").First(id => _sessions[at].All(x => x.Id != id)) : $"{at}|{exe}|{++_next}";
                _sessions[at].Add(new(id, path is null ? exe : Path.GetFileName(path), false, volume ?? _kept.GetValueOrDefault((at, exe!), 1f), false, true, path, path is null ? null : Root + exe));
            }
        }

        public void OpenSystem(float volume) => _sessions[Default].Add(new($"{Default}|system", null, true, volume, false, false));

        public void Close(string exe, string? device = null)
        {
            lock (_lock)
            {
                _sessions[device ?? Default].RemoveAll(x => NameOf(x) == exe);
            }
        }

        /// <summary>同じアプリの 2 つのうち、後に開いた方(first なら先に開いた方)だけを閉じる。</summary>
        public void CloseOne(string exe, bool first = false)
        {
            lock (_lock)
            {
                var now = _sessions[Default];
                now.RemoveAt(first ? now.FindIndex(x => NameOf(x) == exe) : now.FindLastIndex(x => NameOf(x) == exe));
            }
        }

        /// <summary>人が Windows の側で音量を変えた(閉じているアプリなら、次に開いた時の音量)。only は、同じアプリの 2 つのうちの、一覧のその 1 つだけ。</summary>
        public void Turn(string exe, float volume, Index? only = null)
        {
            lock (_lock)
            {
                var now = _sessions[Default];
                for (var i = 0; i < now.Count; i++)
                {
                    now[i] = NameOf(now[i]) == exe && (only?.GetOffset(now.Count) ?? i) == i ? now[i] with { Volume = volume } : now[i];
                }

                _kept[(Default, exe)] = volume;
            }
        }

        public float[] Of(string? exe, string? device = null)
        {
            lock (_lock)
            {
                return [.. _sessions[device ?? Default].Where(x => NameOf(x) == exe).Select(x => x.Volume)];
            }
        }

        public bool Has(string exe, string? device = null) => Of(exe, device).Length > 0;
    }

    private Pc _pc = new();
    private readonly FixedClock _clock = new();
    private readonly List<string> _logs = [];
    private int _writes;
    private Action? _whileSaving; // 設定を書いている最中(メモリの設定は替わり、ファイルはまだの時)に呼ぶ
    private Settings? _disk; // ファイルに書き終えた設定
    private bool _full; // ファイルに書けない(ディスクがいっぱい・ほかのアプリが開いている)
    private bool _unsaved; // 今の設定をファイルに書けていない(DeskHub.SaveFailed の代わり)

    private Settings _settings = new()
    {
        Panel = Of(Knob("b", Voice)),
        MixerHidden = [Browser],
    };

    public MixerBalanceTests() => Fill();

    private void Fill()
    {
        _pc.Open(Voice, 0.8f);
        _pc.Open(Game, 0.6f);
        _pc.Open(Browser, 0.335f);
        _pc.OpenSystem(0.5f);
        _pc.Open(null, 0.9f); // exe 名の取れない物(行にならない)
    }

    private static PanelButtonDef Knob(string id, string voice) => Button(id, new AudioAction { Command = "balance", Target = voice });

    private MixerService Mixer(params TimeSpan[] retry)
    {
        var m = new MixerService(_pc, () => _settings, _logs.Add, retry)
        {
            Clock = _clock,
            Background = work => work(),
            Save = change =>
            {
                _settings = change(_settings).Normalize();
                _whileSaving?.Invoke();
                Write();
                _writes++;
                return Task.CompletedTask;
            },
            Unsaved = () => _unsaved,
        };
        m.Refresh();
        return m;
    }

    /// <summary>今の設定をファイルへ書く。書けない間は、書けていない印だけ(DeskHub と同じく、例外は出さない)。</summary>
    private void Write()
    {
        _unsaved = _full;
        _disk = _full ? _disk : _settings;
    }

    /// <summary>つまみが止まって、見回りが来た。</summary>
    private void Rest(MixerService m)
    {
        _clock.NowUs += (long)MixerService.LevelSettle.TotalMicroseconds;
        m.Refresh();
    }

    private void Pass(int ms) => _clock.NowUs += ms * 1000L;

    /// <summary>落ちて、起動し直す(残っているのは設定のファイルだけ)。</summary>
    private MixerService Restart()
    {
        _settings = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(_disk ?? _settings, SettingsStore.Options), SettingsStore.Options)!.Normalize();
        return Mixer();
    }

    private void AssertOriginal(MixerService m)
    {
        Assert.Equal([0.8f], _pc.Of(Voice));
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Equal([0.335f], _pc.Of(Browser));
        AssertPaid(m);
    }

    /// <summary>返し終えて、設定にもメモリにも残っていない。見回りが続いても、もう書かない・入れない。</summary>
    private void AssertPaid(MixerService m)
    {
        Rest(m);
        Rest(m);
        Assert.Null(_settings.MixerOwed);
        Assert.False(m.Owes);
        Assert.False(m.Leaning);
        AssertQuiet(m);
    }

    private void AssertQuiet(MixerService m)
    {
        var (writes, sets) = (_writes, _pc.Sets.Count);
        Rest(m);
        Rest(m);
        Assert.Equal((writes, sets), (_writes, _pc.Sets.Count));
    }

    private static void Near(float expected, float actual) => Assert.InRange(actual, expected - 0.0001f, expected + 0.0001f);

    [Theory]
    [InlineData(0, 0, 1)] // ほかの音だけ
    [InlineData(25, 0.5, 1)]
    [InlineData(50, 1, 1)]
    [InlineData(75, 1, 0.5)]
    [InlineData(100, 1, 0)] // 声だけ
    [InlineData(250, 1, 0)] // 範囲の外は端まで
    public void 反対の側だけを割合で下げ_全体と消音と行にならない物には触らない(int pos, float voice, float others)
    {
        var m = Mixer();
        Assert.Null(m.Balance(Voice, pos));
        Near(0.8f * voice, _pc.Of(Voice)[0]);
        Near(0.6f * others, _pc.Of(Game)[0]);
        Near(0.335f * others, _pc.Of(Browser)[0]); // 隠した行も
        Assert.Equal(0.9f, _pc.Of(null).Last());
        Near(0.5f * others, _pc.Of(null)[0]); // システム音
        Assert.Equal((0, 0), (_pc.MasterSets, _pc.MuteSets));
        Assert.Equal(Math.Clamp(pos, 0, 100), m.BalanceOf(Voice));
        Assert.Equal(pos != 50, m.Leaning);

        Assert.Null(m.Balance(Voice, 50));
        AssertOriginal(m);
        Assert.Equal([0.5f, 0.9f], _pc.Of(null));
    }

    [Fact]
    public void どう動かしても_真ん中に戻すと_端数まで元の音量に戻る()
    {
        var m = Mixer();
        foreach (var pos in new[] { 51, 100, 3, 50, 49, 0, 77, 52, 98, 1, 51 })
        {
            m.Balance(Voice, pos);
            _clock.NowUs += 80_000;
            m.Refresh();
        }

        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 音量を入れるのは_値が変わるセッションだけ()
    {
        var m = Mixer();
        m.Balance(Voice, 60);
        _pc.Sets.Clear();
        m.Balance(Voice, 70);
        Assert.Equal([Game, Browser, ""], _pc.Sets.Select(s => s.Exe)); // 声の側は動かない("" はシステム音)
        _pc.Sets.Clear();
        m.Balance(Voice, 70);
        m.Refresh();
        Assert.Empty(_pc.Sets);
    }

    [Fact]
    public void 元の音量を設定に書き終えてから下げ_動かしている間は書かない()
    {
        var m = Mixer();
        float[] during = [];
        _whileSaving = () =>
        {
            m.Refresh(); // 書いている最中に、ほかのスレッドの見回りが来た
            during = [_pc.Of(Voice)[0], _pc.Of(Game)[0], _pc.Of(Browser)[0]];
        };
        m.Balance(Voice, 90);
        _whileSaving = null;
        Assert.Equal([0.8f, 0.6f, 0.335f], during);
        Near(0.12f, _pc.Of(Game)[0]);
        Assert.Equal(1, _writes);
        Assert.Equal([(Game, 0.6f), (Browser, 0.335f), ("system", 0.5f)], _settings.MixerOwed!.Select(o => (o.Key, o.Volume))); // 下げる側だけ
        Assert.All(_settings.MixerOwed!, o => Assert.Equal("spk", o.DeviceId));

        for (var pos = 10; pos <= 90; pos++) // 声の側も、真ん中も通る
        {
            m.Balance(Voice, pos);
            _clock.NowUs += 80_000;
            m.Refresh();
        }

        Assert.Equal(2, _writes); // 声の側を下げ始めた時の 1 回だけ
        Assert.Contains(_settings.MixerOwed!, o => o.Key == Voice);
        Rest(m);
        Assert.Equal(3, _writes); // 止まったら、返し終えた声の行を消す
        Assert.Equal([Game, Browser, "system"], _settings.MixerOwed!.Select(o => o.Key));
        AssertQuiet(m); // 寄せたままなら、もう書く事は無い
        m.Balance(Voice, 50);
        AssertOriginal(m);
        Assert.Equal(4, _writes);
    }

    [Fact]
    public void 寄せたまま閉じて開き直したアプリは_何度くり返しても小さくならない()
    {
        var m = Mixer();
        m.Balance(Voice, 80);
        for (var i = 0; i < 3; i++)
        {
            Near(0.24f, _pc.Of(Game)[0]);
            _pc.Close(Game);
            m.Refresh();
            _pc.Open(Game);
            m.Refresh();
        }

        Near(0.24f, _pc.Of(Game)[0]); // 0.6 × 0.4 のまま
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 真ん中に戻してから、落ちて起動し直した
    public void 寄せている間に閉じたアプリは_真ん中に戻した後に開いても_元の音量になる(bool crash)
    {
        var m = Mixer();
        m.Balance(Voice, 100);
        _pc.Close(Game);
        m.Refresh();
        m.Balance(Voice, 50);
        Rest(m);
        Rest(m);
        Assert.Equal([(Game, 0.6f)], _settings.MixerOwed!.Select(o => (o.Key, o.Volume))); // 居ない物の分だけ残る
        Assert.True(m.Owes);
        AssertQuiet(m);
        m = crash ? Restart() : m;

        _pc.Open(Game);
        Assert.Equal([0f], _pc.Of(Game)); // Windows は、下げた後の音量で出してくる
        m.Refresh();
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(Voice, 75, false)] // 声へ寄せている間の、声のアプリ
    [InlineData(Voice, 75, true)] // 閉じた後に、DeskSlate も終えて起動し直した
    [InlineData(Game, 20, false)] // 声を下げている間の、ほかの音
    [InlineData(Game, 20, true)]
    public void 下げていないまま閉じたアプリは覚えず_見ていない間に人が小さくした音量を上げない(string app, int pos, bool restart)
    {
        var m = Mixer();
        m.Balance(Voice, pos);
        m.Refresh();
        _pc.Close(app);
        m.Refresh();
        if (restart)
        {
            m.Close();
            m = Restart();
        }

        _pc.Open(app, 0.1f);
        m.Refresh();
        Assert.Equal([0.1f], _pc.Of(app));
        m.Balance(Voice, 50);
        m.Refresh();
        Assert.Equal([0.1f], _pc.Of(app));
        Assert.Equal([app == Voice ? 0.6f : 0.8f], _pc.Of(app == Voice ? Game : Voice)); // 下げていた方は、元の音量へ
        AssertPaid(m);
    }

    /// <summary>Windows が覚えているのは、最後に入れた音量。返したつもりの音量が入らないまま閉じた物は、下げたままの音量で現れる。</summary>
    [Fact]
    public void 返した音量が入らないまま閉じたアプリも_次に現れたら返す()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Deaf = true;
        m.Balance(Voice, 25); // ほかの音は、下げない側になった
        _pc.Close(Game);
        m.Refresh();
        _pc.Deaf = false;
        _pc.Open(Game);
        Assert.Equal([0.3f], _pc.Of(Game));
        m.Refresh();
        Assert.Equal([0.6f], _pc.Of(Game));
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    /// <summary>設定に書けない間に現れた物は下げないので、同じアプリに、下げた物と下げていない物が並ぶ。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 下げた方が先に閉じ、下げていない方が後で閉じた
    public void 同じアプリの_2_つが閉じた時_Windows_の覚えが下がったままなら覚えておく(bool apart)
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _full = true;
        Write();
        _pc.Open(Game);
        m.Refresh();
        m.Balance(Voice, 80);
        Assert.Equal([0.24f, 0.6f], _pc.Of(Game).Select(v => MathF.Round(v, 3)));
        if (apart)
        {
            _pc.CloseOne(Game, first: true);
            m.Refresh();
        }

        _pc.Close(Game);
        m.Refresh();
        _full = false;
        Write();
        _pc.Open(Game);
        Near(0.24f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 同じアプリの片方だけが戻って閉じても_もう片方を返すのを忘れない()
    {
        _pc.Open(Game, 0.6f);
        var m = Mixer();
        m.Balance(Voice, 75);
        var sets = 0;
        _pc.Setting = (exe, _) => _pc.Deaf = exe == Game && sets++ != 1; // 先の方だけ、何度入れても入らない
        m.Balance(Voice, 50);
        Assert.Equal([0.3f, 0.6f], _pc.Of(Game));
        _pc.Setting = null;
        _pc.CloseOne(Game);
        m.Refresh();
        _pc.Deaf = false;
        m.Refresh();
        Assert.Equal([0.6f], _pc.Of(Game));
        AssertOriginal(m);
    }

    /// <summary>寄せている間に閉じたアプリを、人が大きくしてから開いた。つまみを回し続けている途中で落ちても、大きくした方の音量に戻る。</summary>
    [Fact]
    public void 閉じている間に上げたアプリは_その音量を書いてから下げる()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Close(Game);
        m.Refresh();
        _pc.Open(Game, 0.9f);
        for (var pos = 76; pos <= 95; pos++)
        {
            m.Balance(Voice, pos);
            _clock.NowUs += 80_000;
        }

        Near(0.09f, _pc.Of(Game)[0]);
        m = Restart();
        Assert.Equal([0.9f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(20)]
    public void 落ちた後の起動で返す(int pos)
    {
        Mixer().Balance(Voice, pos);
        Assert.NotEqual(0.6f + 0.8f, _pc.Of(Game)[0] + _pc.Of(Voice)[0]);
        var m = Restart();
        AssertOriginal(m);
    }

    [Fact]
    public void 落ちている間に開き直したアプリと_人が上げたアプリ()
    {
        Mixer().Balance(Voice, 80);
        _pc.Close(Game);
        _pc.Open(Game);
        _pc.Turn(Browser, 0.4f); // 返す値(0.335)より上: 人が上げた物なので触らない
        var m = Restart();
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Equal([0.4f], _pc.Of(Browser));
        AssertPaid(m);
    }

    [Fact]
    public void 外でデバイスが替わったら真ん中の扱いにして_元のデバイスに戻った時に返す()
    {
        _pc.Open(Voice, 0.5f, "ear");
        var m = Mixer();
        m.Balance(Voice, 90);
        _pc.Default = "ear"; // 人が Windows で替えた(もう spk には入れられない)
        m.Refresh();
        Assert.False(m.Leaning);
        Assert.Equal(50, m.BalanceOf(Voice));
        Assert.Equal([0.5f], _pc.Of(Voice));
        Rest(m);
        Assert.True(m.Owes);
        AssertQuiet(m);

        m.Balance(Voice, 0); // 新しいデバイスで寄せて、戻す
        Assert.Equal([0f], _pc.Of(Voice));
        m.Balance(Voice, 50);
        Assert.Equal([0.5f], _pc.Of(Voice));
        Rest(m);
        Assert.All(_settings.MixerOwed!, o => Assert.Equal("spk", o.DeviceId));

        _pc.Default = "spk";
        m.Refresh();
        AssertOriginal(m);
    }

    [Fact]
    public void 出力先を替える時は_先に真ん中へ戻す_同じ物を選び直しただけなら寄せたまま()
    {
        var m = Mixer();
        m.Balance(Voice, 90);
        Assert.Null(m.SetOutput(MixerService.OutputMark("spk")));
        Assert.Equal(90, m.BalanceOf(Voice));

        var atSwitch = 0f;
        _pc.Switching = () => atSwitch = _pc.Of(Game, "spk")[0];
        Assert.Null(m.SwitchOutput(new DeviceRef { Id = "ear" }, null));
        Assert.Equal(0.6f, atSwitch);
        Assert.Equal("ear", _pc.Default);
        AssertPaid(m);
    }

    [Fact]
    public void 自分の鳴らす音は下げない()
    {
        var own = Path.GetFileName(Environment.ProcessPath)!; // タイマーの終わりの音と、音のボタン
        _pc.Open(own, 0.7f);
        var m = Mixer();
        m.Balance(Voice, 100);
        m.Refresh();
        Assert.Equal([0f], _pc.Of(Game));
        Assert.Equal([0.7f], _pc.Of(own));
        Assert.DoesNotContain(_settings.MixerOwed!, o => o.Volume == 0.7f);
        m.Apply(new MixerSetMsg(own.ToLowerInvariant(), Volume: 40)); // ミキサーでは、今までどおり動かせる
        m.Refresh();
        Near(0.4f, _pc.Of(own)[0]);
        m.Balance(Voice, 50);
        Near(0.4f, _pc.Of(own)[0]);
        AssertOriginal(m);
    }

    [Fact]
    public void PC_の画面から真ん中に戻した時は_待たずに_設定からも消す()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        m.Center();
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Null(_settings.MixerOwed); // 残っている間に人が下げて落ちると、起動した時に上げてしまう
        AssertPaid(m);
    }

    [Fact]
    public void つまみで真ん中に戻した後は_設定から消えるまでだけ_見回りを急ぐ()
    {
        var m = Mixer();
        Assert.False(m.Restless);
        m.Balance(Voice, 75);
        Assert.True(m.Restless);
        _pc.Close(Browser);
        m.Balance(Voice, 50);
        Assert.NotNull(_settings.MixerOwed); // つまみが止まるまでは残す(真ん中を通るたびに書かない)
        Assert.True(m.Restless);
        Rest(m);
        Assert.Equal([Browser], _settings.MixerOwed!.Select(o => o.Key));
        Assert.False(m.Restless); // 閉じているアプリを待つだけなら、急がない
        Assert.True(m.Owes);

        m.Balance(Voice, 75);
        _pc.Default = "ear"; // 元のデバイスが戻るのを待つだけの時も、急がない
        m.Refresh();
        Assert.False(m.Restless);
        Assert.True(m.Owes);
    }

    /// <summary>本物の読みは、読めなかったセッションを 1 つずつ飛ばす。音の口が丸ごと読めない事もある。1 回だけで真ん中に戻すと、下げていた音がいきなり元の大きさで鳴り、つまみも寄せ直しになる。</summary>
    [Theory]
    [InlineData(90, false)]
    [InlineData(10, false)]
    [InlineData(90, true)]
    [InlineData(10, true)]
    public void 声のアプリが_1_回だけ読めなくても_寄せたままで_つまみも動かせる(int pos, bool all)
    {
        var m = Mixer();
        m.Balance(Voice, pos);
        Rest(m);
        var kept = (_pc.Of(Voice)[0], _pc.Of(Game)[0]);
        _pc.Default = all ? "none" : "spk";
        _pc.Missed = all ? null : 0; // 声は、最初に開いてある
        Pass(1000);
        m.Refresh();
        Assert.Equal((pos, true), (m.BalanceOf(Voice), m.Leaning));
        Assert.Equal(kept, (_pc.Of(Voice, "spk")[0], _pc.Of(Game, "spk")[0]));
        Assert.Null(m.Balance(Voice, pos)); // 指が載ったまま
        _pc.Default = "spk";
        for (var i = 0; i < 5; i++) // 1 秒ごとの見回り
        {
            Pass(1000);
            m.Refresh();
        }

        Assert.Equal((pos, kept), (m.BalanceOf(Voice), (_pc.Of(Voice)[0], _pc.Of(Game)[0])));
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    /// <summary>通話の部屋を移る時など、声のアプリが音を閉じてすぐ開き直しても、寄せ直さなくてよい。</summary>
    [Theory]
    [InlineData(90)]
    [InlineData(10)]
    public void 声のアプリが音を閉じて_すぐ鳴らし直したら_寄せたまま(int pos)
    {
        var m = Mixer();
        m.Balance(Voice, pos);
        Rest(m);
        var kept = (_pc.Of(Voice)[0], _pc.Of(Game)[0]);
        _pc.Close(Voice);
        m.Refresh();
        Pass(2000);
        m.Refresh();
        _pc.Open(Voice);
        m.Refresh();
        Rest(m);
        Assert.Equal((pos, kept), (m.BalanceOf(Voice), (_pc.Of(Voice)[0], _pc.Of(Game)[0])));
        Pass(2000);
        _pc.Close(Voice); // 前に居なかった時間は、足さない
        m.Refresh();
        Assert.Equal(pos, m.BalanceOf(Voice));
        _pc.Open(Voice);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(10)]
    public void 声のアプリが居なくなったら真ん中に戻し_動かせない印にする(int pos)
    {
        var m = Mixer();
        m.Balance(Voice, pos);
        _pc.Close(Voice);
        m.Refresh();
        Pass((int)MixerService.VoiceGrace.TotalMilliseconds);
        m.Refresh();
        Assert.False(m.Leaning);
        Assert.Null(m.BalanceOf(Voice));
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Equal(Reasons.NotFound, m.Balance(Voice, 70));
        Assert.Equal([0.6f], _pc.Of(Game));

        _pc.Open(Voice);
        m.Refresh();
        Assert.Equal(50, m.BalanceOf(Voice));
        AssertOriginal(m);
    }

    [Theory]
    [InlineData("feature")]
    [InlineData("button")]
    [InlineData("voice")]
    public void 端末から動かせなくなったら真ん中に戻し_もう寄せられない(string why)
    {
        var m = Mixer();
        m.Balance(Voice, 90);
        _settings = why switch
        {
            "feature" => _settings with { Features = new Features { Panel = false } },
            "button" => _settings with { Panel = Of() },
            _ => _settings with { Panel = Of(Knob("b", Browser)) },
        };
        m.Refresh();
        AssertOriginal(m);
        Assert.Equal(Reasons.NotFound, m.Balance(Voice, 90));
        AssertOriginal(m);
        Assert.Null(m.Balance(Voice, 50)); // 真ん中へは、いつでも(機能がオフの間の「試す」)
        AssertOriginal(m);
    }

    [Fact]
    public void 非常停止と機能ミキサーのオフでは_位置も音量もそのまま()
    {
        var m = Mixer();
        m.Balance(Voice, 90);
        _settings = _settings with { Panic = true, Features = new Features { Mixer = false } };
        m.Refresh();
        Assert.Equal(90, m.BalanceOf(Voice));
        Near(0.12f, _pc.Of(Game)[0]);
    }

    [Fact]
    public void 人が変えた音量は_真ん中に戻しても残る()
    {
        var m = Mixer();
        m.Balance(Voice, 75); // ほかは半分: 0.3
        _pc.Turn(Game, 0.2f); // 端末のミキサーや Windows で下げた
        m.Refresh();
        Assert.Equal([0.2f], _pc.Of(Game)); // 取り合わない
        m.Apply(new MixerSetMsg(Browser, Volume: 80)); // 半分のまま 80% まで上げた(割合で戻すと 1 を超える。人が決めた 80% より上げない)
        m.Refresh();
        Assert.Equal([0.8f], _pc.Of(Browser));
        _pc.Turn(Voice, 0.7f); // 下げていない側
        m.Refresh();
        Rest(m);
        AssertQuiet(m);
        Near(0.4f, _settings.MixerOwed!.Single(o => o.Key == Game).Volume); // 落ちても、変えた分が残る
        Assert.Equal(0.8f, _settings.MixerOwed!.Single(o => o.Key == Browser).Volume);

        m.Balance(Voice, 50);
        Near(0.4f, _pc.Of(Game)[0]);
        Assert.Equal([0.8f], _pc.Of(Browser));
        Assert.Equal([0.7f], _pc.Of(Voice));
        AssertPaid(m);
    }

    [Fact]
    public void 人が音量を動かしている間は書かず_止まってから_1_回だけ書く()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        for (var i = 1; i <= 10; i++)
        {
            _clock.NowUs += 80_000;
            _pc.Turn(Game, 0.3f - (i * 0.02f));
            m.Refresh();
        }

        Assert.Equal(1, _writes);
        Rest(m);
        Assert.Equal(2, _writes);
        Near(0.2f, _settings.MixerOwed!.Single(o => o.Key == Game).Volume); // 半分にしている間の 0.1
        AssertQuiet(m);
    }

    [Theory]
    [InlineData(98, 0.1f, 0.6f)] // 2% まで下がっている時に 10% へ上げた: 割合で戻すと 100% になってしまう
    [InlineData(75, 0.4f, 0.6f)] // 半分の時に、元より小さい所まで上げた
    [InlineData(75, 0.7f, 0.7f)] // 半分の時に、元より大きくした
    [InlineData(75, 0.2f, 0.4f)] // 下げた分は、割合のまま
    public void 寄せている間に人が上げた物は_真ん中に戻しても_元の音量と人が決めた音量の大きい方まで(int pos, float turned, float back)
    {
        var m = Mixer();
        m.Balance(Voice, pos);
        _pc.Turn(Game, turned);
        m.Refresh();
        Rest(m);
        Assert.Equal([turned], _pc.Of(Game)); // 人が決めた所からは動かさない
        Near(back, _settings.MixerOwed!.Single(o => o.Key == Game).Volume); // 落ちた時も同じ
        m.Balance(Voice, 50);
        Near(back, _pc.Of(Game)[0]);
        AssertPaid(m);
    }

    [Fact]
    public void 開き直した物を人が上げても_真ん中で元の音量まで戻る()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Close(Game);
        m.Refresh();
        _pc.Open(Game); // 下げた後の 0.3 で現れる
        m.Refresh();
        _pc.Turn(Game, 0.4f);
        m.Refresh();
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 自分の音量を入れ直すアプリや_一時的に下げて戻すアプリがあっても_真ん中で元より大きくならない()
    {
        _pc.Open("player.exe", 0.5f);
        var m = Mixer();
        m.Balance(Voice, 75);
        for (var pos = 76; pos < 80; pos++)
        {
            _pc.Turn("player.exe", 0.5f); // 曲が替わるたびに、アプリが自分の音量を入れ直す
            var ducked = _pc.Of(Game)[0];
            _pc.Turn(Game, ducked * 0.7f); // 通話のアプリが、話している間だけほかの音を下げる
            m.Refresh();
            m.Balance(Voice, pos); // その間につまみが動いた
            _pc.Turn(Game, ducked); // 話し終えて、下げる前に見た音量へ戻す
            m.Refresh();
        }

        m.Balance(Voice, 50);
        Assert.Equal([0.5f], _pc.Of("player.exe"));
        Assert.Equal([0.6f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public void 設定を書いている最中に現れたアプリも_次の読み直しで下がる()
    {
        var m = Mixer();
        _whileSaving = () =>
        {
            _whileSaving = null; // 1 回目の書き込みがファイルに届く前に、別のスレッドの見回りが新しいアプリを見つけて、先に書き終える
            _pc.Open("new.exe", 0.9f);
            m.Refresh();
        };
        m.Balance(Voice, 75);
        m.Refresh();
        Near(0.45f, _pc.Of("new.exe")[0]);
        Near(0.3f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        Assert.Equal([0.9f], _pc.Of("new.exe"));
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(50, 0.6f)] // 真ん中へ
    [InlineData(75, 0.6f)] // つまみを少し戻しただけ(割合を掛けると 100% を超える)
    [InlineData(98, 0.1f)] // 動かさなければ、最後に決めた所のまま
    public void 寄せている間に上げ過ぎて下げ直した物は_途中の大きい音量までは戻らない(int pos, float back)
    {
        var m = Mixer(); // 元は 0.6
        m.Balance(Voice, 98);
        _pc.Turn(Game, 0.8f);
        m.Refresh();
        _pc.Turn(Game, 0.1f);
        m.Refresh();
        Rest(m);
        Near(0.6f, _settings.MixerOwed!.Single(o => o.Key == Game).Volume); // 落ちた時も同じ
        m.Balance(Voice, pos);
        Rest(m);
        Near(back, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        Near(0.6f, _pc.Of(Game)[0]);
    }

    [Fact]
    public void 割合が_0_の間に人が上げた物は_取り合わず_その音量が元になる()
    {
        var m = Mixer();
        m.Balance(Voice, 100);
        _pc.Turn(Game, 0.3f);
        m.Refresh();
        m.Refresh();
        Assert.Equal([0.3f], _pc.Of(Game));
        m.Balance(Voice, 75);
        Near(0.15f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        Assert.Equal([0.3f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public void 寄せている間に初めて現れたアプリも下げ_真ん中で現れた時の音量に戻す()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Open("new.exe", 0.9f);
        float during = 0;
        _whileSaving = () => during = _pc.Of("new.exe")[0];
        m.Refresh();
        _whileSaving = null;
        Assert.Equal(0.9f, during); // 書いてから下げる
        m.Refresh();
        Near(0.45f, _pc.Of("new.exe")[0]);
        Assert.Equal(2, _writes);
        AssertQuiet(m);
        m.Balance(Voice, 50);
        Assert.Equal([0.9f], _pc.Of("new.exe"));
        AssertOriginal(m);
    }

    [Fact]
    public void 同じアプリの_2_つで元の音量が違っても_それぞれに戻る()
    {
        _pc.Close(Game);
        _pc.Open(Game, 1f);
        _pc.Open(Game, 0.4f);
        var m = Mixer();
        m.Balance(Voice, 75);
        Assert.Equal([0.5f, 0.2f], _pc.Of(Game));
        m.Refresh();
        m.Balance(Voice, 50);
        Assert.Equal([1f, 0.4f], _pc.Of(Game));
        AssertPaid(m);
    }

    public static TheoryData<float, float> Twins => new() { { 0.2f, 0.8f }, { 0.8f, 0.2f }, { 0f, 0.6f }, { 0.6f, 0f } };

    /// <summary>同じ exe を 2 つ、違う音量で鳴らす。Windows の覚えは 1 つ(最後に入れた音量)で、開き直した物は、どちらだったかに関わらずそれで現れる。</summary>
    private MixerService Twin(float first, float second, int pos = 75)
    {
        _pc.Close(Game);
        _pc.Open(Game, first);
        _pc.Open(Game, second);
        var m = Mixer();
        m.Balance(Voice, pos);
        Near(first * (100 - pos) / 50, _pc.Of(Game)[0]);
        Near(second * (100 - pos) / 50, _pc.Of(Game)[1]);
        return m;
    }

    /// <summary>うちが下げた途中の音量を、元と思わない。人が決めた 2 つのどちらかになる(どちらだったかは、Windows も覚えていない)。</summary>
    [Theory]
    [MemberData(nameof(Twins))]
    public void 同じアプリの_2_つが違う音量の時_閉じて開き直しても_どちらかの元の音量になる(float first, float second)
    {
        var m = Twin(first, second);
        for (var i = 0; i < 3; i++)
        {
            _pc.CloseOne(Game);
            m.Refresh();
            _pc.Open(Game);
            m.Refresh();
        }

        _pc.Close(Game); // 2 つとも閉じて、1 つだけ開く
        m.Refresh();
        _pc.Open(Game);
        m.Refresh();
        m.Balance(Voice, 50);
        Assert.Contains(_pc.Of(Game)[0], new[] { first, second });
        AssertPaid(m);
    }

    [Theory]
    [MemberData(nameof(Twins))]
    public void 同じアプリの片方を閉じたまま真ん中に戻しても_鳴っている方は元の音量_閉じた方は開いた時にどちらかの元の音量になる(float first, float second)
    {
        var m = Twin(first, second);
        _pc.CloseOne(Game);
        m.Refresh();
        m.Balance(Voice, 50);
        Rest(m);
        Rest(m);
        Assert.Equal([first], _pc.Of(Game));
        AssertQuiet(m);
        _pc.Open(Game);
        m.Refresh();
        Assert.Equal(first, _pc.Of(Game)[0]);
        Assert.Contains(_pc.Of(Game)[1], new[] { first, second });
        AssertPaid(m);
    }

    [Theory]
    [MemberData(nameof(Twins))]
    public void 同じアプリの_2_つが違う音量のまま落ちても_次の起動で_それぞれの元の音量に戻る(float first, float second)
    {
        foreach (var pos in new[] { 75, 95, 100 }) // 95 は 2 つとも、どちらの元よりも小さい。100 は 2 つとも 0。音量の大小では見分けられない
        {
            Twin(first, second, pos);
            var m = Restart();
            Assert.Equal([first, second], _pc.Of(Game));
            AssertPaid(m);
        }
    }

    /// <summary>鳴っている方の元が 0 だと、戻す時に何も入れないので、Windows の覚えは、閉じた方の下がった音量のまま。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 同じアプリの片方が下がったまま閉じたら_DeskSlate_を起動し直しても_次に開いた時に元の音量になる(bool crash)
    {
        var m = Twin(0f, 0.6f);
        _pc.CloseOne(Game);
        m.Refresh();
        if (!crash)
        {
            m.Close();
        }

        m = Restart();
        Rest(m);
        Rest(m);
        _pc.Open(Game);
        Near(0.3f, _pc.Of(Game)[1]);
        m.Refresh();
        Assert.Equal([0f, 0.6f], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>開き直した物の元が今の音量のままなら、入れる物が無く、次に確かめる機会も無い。閉じた方の覚えが、設定に残り続ける。</summary>
    [Fact]
    public void 同じアプリの片方を閉じて開き直した直後に落ちても_閉じた方の覚えは残らない()
    {
        var m = Twin(0f, 0.6f, 100);
        _pc.CloseOne(Game);
        Rest(m);
        _pc.Open(Game); // 0 で現れ、元が 0 の方と見分けが付かない
        Rest(m);
        m = Restart();
        Assert.Equal([0f, 0f], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>入れても入らなかった音量は、Windows の覚えにならない。覚えは、閉じた方の下がった音量のまま。</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(74)] // 入れる音量と、入れる前の音量が、ほとんど同じ
    public void 同じアプリの片方が下がったまま閉じた後_もう片方に入れた音量が入らなくても_次に開いた時に元の音量になる(int pos)
    {
        var m = Twin(0.2f, 0.8f);
        _pc.CloseOne(Game);
        _pc.Deaf = true;
        m.Balance(Voice, pos);
        Rest(m);
        Rest(m);
        _pc.CloseOne(Game);
        Rest(m);
        Rest(m);
        _pc.Deaf = false;
        _pc.Open(Game);
        Near(0.4f, _pc.Of(Game)[0]);
        m.Refresh();
        m.Balance(Voice, 50);
        Assert.Equal([0.8f], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>入ったかを確かめる前に閉じた物の音量も、Windows の覚えになっている。</summary>
    [Fact]
    public void 同じアプリの片方が_入れた直後に閉じても_次に開いた時に元の音量になる()
    {
        var m = Twin(0.6f, 0f);
        _pc.CloseOne(Game);
        _pc.Open(Game, 0f); // 覚えは、この 0 になった
        m.Refresh();
        _pc.Setting = (_, _) =>
        {
            _pc.Setting = null;
            _pc.Reading = () => _pc.CloseOne(Game, first: true);
        };
        m.Balance(Voice, 90);
        Assert.Equal([0f], _pc.Of(Game));
        Rest(m);
        Rest(m);
        _pc.Open(Game);
        Near(0.12f, _pc.Of(Game)[1]);
        m.Refresh();
        m.Balance(Voice, 50);
        Assert.Equal([0f, 0.6f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public void 寄せている間に同じアプリの_2_つ目が違う音量で現れたら_その元の音量も書いてから下げる()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        Rest(m);
        _pc.Open(Game, 0.9f);
        _pc.Setting = (_, _) => Assert.Contains(_disk!.MixerOwed!, o => o.Volume == 0.9f);
        m.Refresh();
        m.Refresh();
        _pc.Setting = null;
        Near(0.3f, _pc.Of(Game)[0]);
        Near(0.45f, _pc.Of(Game)[1]);
        m.Balance(Voice, 50);
        Assert.Equal([0.6f, 0.9f], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>Windows の覚えは、人が決めた音量になっている。閉じた方の覚えを残すと、いつまでも返し終えず、DeskSlate の居ない間に人が小さくした音量を、次の起動で上げてしまう。</summary>
    [Fact]
    public void 同じアプリの片方が下がったまま閉じた後_人がもう片方の音量を変えたら_閉じた方は忘れる()
    {
        var m = Twin(0.2f, 0.8f, 100);
        _pc.CloseOne(Game);
        m.Refresh();
        _pc.Turn(Game, 0.5f); // 割合が 0 なので、これが元になる。戻す時に入れる物は無い
        m.Refresh();
        m.Balance(Voice, 50);
        Assert.Equal([0.5f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Theory]
    [MemberData(nameof(Twins))]
    public void 一覧から_1_回だけ抜けた物も_自分の元の音量に戻る(float first, float second)
    {
        var m = Twin(first, second);
        foreach (var missed in new[] { ^2, ^1 }) // 2 つは、最後に開いてある
        {
            _pc.Missed = missed;
            m.Refresh();
            m.Refresh();
        }

        m.Balance(Voice, 50);
        Assert.Equal([first, second], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>抜けたのが、もう片方の音量が Windows の覚えになったと分かる読み(うちが入れた直後・人が変えた直後)でも、閉じたとは見ない。</summary>
    [Theory]
    [MemberData(nameof(Twins))]
    public void もう片方の音量が替わった時の読みで_1_回だけ抜けた物も_自分の元の音量に戻る(float first, float second)
    {
        foreach (var (missed, other, kept) in new[] { (^2, ^1, first), (^1, ^2, second) })
        {
            var m = Twin(first, second);
            _pc.Setting = (exe, _) => _pc.Missed = exe == Game ? missed : _pc.Missed;
            m.Balance(Voice, 80);
            _pc.Setting = null;
            Rest(m);
            m.Balance(Voice, 50);
            Assert.Equal([first, second], _pc.Of(Game));
            AssertPaid(m);

            m = Twin(first, second);
            _pc.Turn(Game, 0.55f, other);
            _pc.Missed = missed;
            m.Refresh();
            Rest(m);
            m.Balance(Voice, 50);
            Assert.Contains(kept, _pc.Of(Game));
            Assert.Equal(first == kept ? 0 : 1, Array.IndexOf(_pc.Of(Game), kept));
            AssertPaid(m);
        }
    }

    /// <summary>1 回だけ抜けた直後に、外で出力先が替わる。行った先の一覧には、元のデバイスの物は 1 つも無い。</summary>
    [Theory]
    [MemberData(nameof(Twins))]
    public void 一覧から抜けた直後に外で出力先が替わっても_戻った時に自分の元の音量になる(float first, float second)
    {
        foreach (var missed in new[] { ^2, ^1 })
        {
            var m = Twin(first, second);
            _pc.Missed = missed;
            m.Refresh();
            _pc.Default = "ear";
            Rest(m);
            Rest(m);
            _pc.Default = "spk";
            m.Refresh();
            Assert.Equal([first, second], _pc.Of(Game));
            AssertPaid(m);
        }
    }

    /// <summary>同じ Id で現れても、音量は Windows の覚え(最後に入れた物。もう片方の物かもしれない)で、閉じている間につまみが動いている事もある。</summary>
    [Theory]
    [MemberData(nameof(Twins))]
    public void アプリが動いたまま音を止めてまた鳴らしても_どちらかの元の音量になる(float first, float second)
    {
        foreach (var known in new[] { true, false }) // 閉じたと分かってから鳴り直す・分かる前に鳴り直す
        {
            _pc = new() { SameIds = true };
            Fill();
            var m = Twin(first, second);
            foreach (var pos in new[] { 75, 90, 60 })
            {
                foreach (var one in new[] { true, false })
                {
                    _pc.CloseOne(Game, one);
                    m.Refresh();
                    if (known)
                    {
                        Rest(m);
                    }

                    m.Balance(Voice, pos);
                    _pc.Open(Game);
                    m.Refresh();
                }
            }

            m.Balance(Voice, 50);
            Assert.All(_pc.Of(Game), v => Assert.Contains(v, new[] { first, second }));
            AssertPaid(m);
        }
    }

    /// <summary>音を止めて鳴らし直しただけなら、続けて鳴っていたのと同じ。元を決め直すと、人が決めた音量から勝手に下がる。</summary>
    [Fact]
    public void 寄せている間に人が上げた物が_同じ音量で鳴り直しても_人が決めた所から動かさない()
    {
        _pc = new() { SameIds = true };
        Fill();
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Turn(Game, 0.4f);
        m.Refresh();
        _pc.Close(Game);
        m.Refresh();
        _pc.Open(Game);
        m.Refresh();
        Assert.Equal([0.4f], _pc.Of(Game));
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    /// <summary>入れた音量が入らないうちに閉じて、入れる前の音量で鳴り直した物も、続けて鳴っていたのと同じ(人が決めた割合のまま、入れ直す)。</summary>
    [Fact]
    public void 音量が入らないうちに鳴り直した物は_人が決めた割合のまま入れ直す()
    {
        _pc = new() { SameIds = true };
        Fill();
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Turn(Game, 0.4f); // 半分の時に 0.4
        m.Refresh();
        _pc.Deaf = true;
        m.Balance(Voice, 90); // 割合 0.2。入らない
        Assert.Equal([0.4f], _pc.Of(Game));
        _pc.Close(Game);
        m.Refresh();
        _pc.Open(Game);
        _pc.Deaf = false;
        m.Refresh();
        m.Refresh();
        Near(0.16f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    /// <summary>鳴り直した物は、もう片方に入れた音量(Windows の覚え)で現れる。元は自分の覚えから返す(もう片方の元にしない)。</summary>
    [Fact]
    public void もう片方の音量で鳴り直した物も_自分の元の音量に戻る()
    {
        _pc = new() { SameIds = true };
        Fill();
        var m = Twin(0.4f, 0.8f);
        m.Balance(Voice, 75);
        _pc.CloseOne(Game);
        m.Refresh();
        m.Balance(Voice, 60); // もう片方へ 0.32
        _pc.Open(Game);
        m.Refresh();
        m.Balance(Voice, 50);
        Near(0.4f, _pc.Of(Game)[0]);
        Near(0.8f, _pc.Of(Game)[1]);
        AssertPaid(m);
    }

    /// <summary>前の起動の覚えでも、どれの物か分かっていれば、もう片方の元の音量まで上げない。</summary>
    [Fact]
    public void 落ちている間に片方の音量を人が上げたら_起動し直しても_もう片方の音量まで上げない()
    {
        _pc = new() { SameIds = true };
        Fill();
        var m = Twin(0.3f, 0.8f);
        m.Balance(Voice, 75);
        Rest(m);
        _pc.Close(Game);
        m = Restart();
        _pc.Open(Game, 0.5f); // 先の物(元は 0.3)
        m.Refresh();
        Rest(m);
        Assert.Equal([0.5f], _pc.Of(Game));
    }

    /// <summary>
    /// 端末のつまみの値は、約 80 ミリ秒ごとに来る。その合間に片方が音を止めて鳴り直すと、もう片方に入れたばかりの音量(Windows の覚え)で現れる。
    /// 閉じたと分かる前なので同じ物に見えるが、人が小さくしたのではない。そう見ると、真ん中に戻してもその片方だけ小さいまま(端まで寄せていたら無音のまま)残る。
    /// </summary>
    [Theory]
    [InlineData(Game, 75, 90, true)]
    [InlineData(Game, 75, 90, false)]
    [InlineData(Game, 75, 100, true)]
    [InlineData(Game, 75, 100, false)]
    [InlineData(Game, 60, 75, true)]
    [InlineData(Voice, 30, 10, true)]
    [InlineData(Voice, 30, 0, false)]
    public void つまみを動かしている間に同じアプリの片方が鳴り直しても_真ん中で元の音量に戻る(string app, int from, int to, bool one)
    {
        _pc = new() { SameIds = true };
        Fill();
        _pc.Open(app);
        var volume = _pc.Of(app)[0];
        var m = Mixer();
        m.Balance(Voice, from);
        Pass(80);
        _pc.CloseOne(app, one);
        m.Balance(Voice, to);
        Pass(80);
        _pc.Open(app);
        m.Balance(Voice, to);
        Rest(m);
        m.Balance(Voice, 50);
        Assert.Equal([volume, volume], _pc.Of(app));
        AssertPaid(m);
    }

    [Fact]
    public void 同じ音量の_2_つ目が開いたり閉じたりしても_設定には書かない()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        Rest(m);
        var writes = _writes;
        for (var i = 0; i < 3; i++)
        {
            _pc.Open(Game);
            Rest(m);
            _pc.CloseOne(Game, first: true);
            Rest(m);
        }

        Assert.Equal(writes, _writes);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(0.2f, 0.8f, true)]
    [InlineData(0.2f, 0.8f, false)]
    [InlineData(0.8f, 0.2f, true)]
    [InlineData(0.8f, 0.2f, false)]
    public void 落ちている間に片方が閉じていても_残った方は自分の元の音量に戻る(float first, float second, bool closeFirst)
    {
        Twin(first, second);
        _pc.CloseOne(Game, closeFirst);
        var m = Restart();
        Assert.Equal([closeFirst ? second : first], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>下げていない側を設定に書いておくと、落ちてから次の起動までに人が小さくした音量を、上げてしまう。外で出力先が替わると、ふつうに終えても同じ。</summary>
    [Theory]
    [InlineData(false)] // 落ちた(電源が切れた)
    [InlineData(true)] // 外で出力先が替わってから、ふつうに終えた
    public void 下げていない側は覚えず_DeskSlate_の居ない間に人が小さくした音量を_次の起動で上げない(bool switched)
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        Rest(m);
        Assert.DoesNotContain(_settings.MixerOwed!, o => o.Key == Voice);
        if (switched)
        {
            _pc.Default = "ear";
            Rest(m);
            m.Close();
            _pc.Default = "spk";
        }

        _pc.Turn(Voice, 0.3f);
        m = Restart();
        Assert.Equal([0.3f], _pc.Of(Voice));
        Assert.Equal([0.6f], _pc.Of(Game)); // 下げていた方は返る
        AssertPaid(m);
    }

    [Fact]
    public void 返し終えた直後に外で出力先が替わったら_その行も忘れる()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        m.Balance(Voice, 50);
        Assert.NotNull(_settings.MixerOwed); // つまみが止まるのを待っている
        _pc.Default = "ear";
        Rest(m);
        Assert.Null(_settings.MixerOwed);
        Assert.False(m.Owes);
    }

    [Theory]
    [InlineData(@"a\same.exe", @"b\same.exe", false)] // 別のゲームの、同じ名前の exe
    [InlineData(@"a\same.exe", @"b\same.exe", true)] // 真ん中に戻してから、落ちて起動し直した
    [InlineData("same.exe#通話", "same.exe#知らせ", false)] // 1 つのアプリが分けている 2 つの音
    [InlineData("same.exe#通話", "same.exe#知らせ", true)]
    public void 名前が同じ別の物は_返していない音量を使い切らず_自分の音量のままで_本人が現れたら返す(string first, string second, bool crash)
    {
        _pc.Open(first, 0.6f);
        var m = Mixer();
        m.Balance(Voice, 100);
        _pc.Close(first);
        m.Refresh();
        m.Balance(Voice, 50);
        Rest(m);
        m = crash ? Restart() : m;

        _pc.Open(second, 0.3f); // 下げていない
        m.Refresh();
        Rest(m);
        Rest(m);
        Assert.Equal([0.3f], _pc.Of(second));
        _pc.Open(first);
        Assert.Equal([0f], _pc.Of(first));
        m.Refresh();
        Assert.Equal([0.6f], _pc.Of(first));
        AssertOriginal(m);
        Assert.Equal([0.3f], _pc.Of(second));
    }

    [Fact]
    public void 場所の大文字と小文字だけが違う物は_同じ物と見る()
    {
        _pc.Open(@"a\same.exe", 0.6f);
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Close(@"a\same.exe");
        m.Refresh();
        _pc.Open(@"A\Same.exe", 0.3f); // Windows も同じ場所と見て、下げた後の音量で出す
        m.Refresh();
        m.Balance(Voice, 50);
        Near(0.6f, _pc.Of(@"A\Same.exe")[0]);
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(@"a\same.exe", @"b\same.exe")]
    [InlineData("same.exe#通話", "same.exe#知らせ")]
    public void 名前が同じ_2_つの片方だけを閉じて開き直しても_何度くり返しても小さくならない(string first, string second)
    {
        _pc.Open(first, 0.8f);
        _pc.Open(second, 0.4f);
        var m = Mixer();
        for (var i = 0; i < 3; i++)
        {
            m.Balance(Voice, 75);
            _pc.Close(first);
            m.Refresh();
            m.Balance(Voice, 50);
            Rest(m);
            _pc.Open(first);
            m.Refresh();
            Rest(m);
        }

        Assert.Equal((0.8f, 0.4f), (_pc.Of(first)[0], _pc.Of(second)[0]));
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(@"a\same.exe", @"b\same.exe", 0.8f, 0.3f)] // 寄せている間に、名前が同じ別の物が初めて現れた(先の物の音量まで上げない)
    [InlineData(@"a\same.exe", @"b\same.exe", 0.4f, 1f)]
    [InlineData("same.exe#通話", "same.exe#知らせ", 0.8f, 0.3f)] // 同じアプリの、別の音が鳴り始めた
    [InlineData("same.exe#通話", "same.exe#知らせ", 0.4f, 1f)]
    public void 寄せている間に名前が同じ別の物が現れて_先の物が開き直しても_それぞれの音量に戻る(string a, string b, float first, float second)
    {
        _pc.Open(a, first);
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Open(b, second);
        m.Refresh();
        m.Refresh();
        Near(first / 2, _pc.Of(a)[0]);
        Near(second / 2, _pc.Of(b)[0]);
        foreach (var app in new[] { a, b })
        {
            _pc.Close(app);
            m.Refresh();
            _pc.Open(app);
            m.Refresh();
        }

        m.Balance(Voice, 50);
        Assert.Equal((first, second), (_pc.Of(a)[0], _pc.Of(b)[0]));
        AssertOriginal(m);
    }

    [Theory]
    [InlineData(@"a\" + Voice, @"b\" + Voice)]
    [InlineData(Voice + "#通話", Voice + "#知らせ")]
    public void 声のアプリの名前が同じ物は_どれも声の側(string first, string second)
    {
        _pc.Close(Voice);
        _pc.Open(first, 0.8f);
        _pc.Open(second, 0.5f);
        var m = Mixer();
        m.Balance(Voice, 100);
        Assert.Equal((0.8f, 0.5f, 0f), (_pc.Of(first)[0], _pc.Of(second)[0], _pc.Of(Game)[0]));
        m.Balance(Voice, 0);
        Assert.Equal((0f, 0f, 0.6f), (_pc.Of(first)[0], _pc.Of(second)[0], _pc.Of(Game)[0]));
        m.Balance(Voice, 50);
        Assert.Equal((0.8f, 0.5f), (_pc.Of(first)[0], _pc.Of(second)[0]));
        AssertPaid(m);
    }

    [Fact]
    public void 設定には_exe_の場所をそのまま書かない()
    {
        _pc.Open(@"a\same.exe", 0.6f);
        _pc.Open(@"a\same.exe", 0.9f);
        Mixer().Balance(Voice, 75);
        Assert.Equal(2, _settings.MixerOwed!.Count(o => o.Key.StartsWith("same.exe", StringComparison.Ordinal) && o.Session is { Length: > 0 })); // 音量が違うので、どちらの物かの印も付く
        var json = SettingsStore.Serialize(_settings with { Panel = Of() });
        Assert.DoesNotContain("someone", json, StringComparison.OrdinalIgnoreCase); // 利用者のフォルダの名前が入りうる
        Assert.DoesNotContain(@"\\", json, StringComparison.Ordinal);
    }

    [Fact]
    public void 開き直したら元より大きい音量で現れたアプリは_それを元にする()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Close(Game);
        m.Refresh();
        _pc.Open(Game, 1f); // アプリが自分で音量を決めた
        m.Refresh(); // 新しい元の音量を書く
        m.Refresh();
        Near(0.5f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        Assert.Equal([1f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public void つまみが_2_つあっても寄せるのは_1_つだけで_どちらの声も元に戻る()
    {
        _settings = _settings with { Panel = Of(Knob("b", Voice), Knob("c", Game)) };
        var m = Mixer();
        m.Balance(Voice, 90);
        m.Balance(Game, 100);
        Assert.Equal((50, 100), (m.BalanceOf(Voice), m.BalanceOf(Game)));
        Assert.Equal([0f], _pc.Of(Voice));
        Assert.Equal([0.6f], _pc.Of(Game));
        m.Balance(Voice, 50); // もう片方を真ん中へ(軽く押すのも同じ)
        Assert.Equal((50, 50), (m.BalanceOf(Voice), m.BalanceOf(Game)));
        AssertOriginal(m);
    }

    [Fact]
    public void 設定が画面の保存で丸ごと置き換わっても_書き直し_音量は動かさない()
    {
        var m = Mixer();
        var old = _settings;
        m.Balance(Voice, 90);
        _pc.Sets.Clear();
        _settings = old; // 返していない分が、設定から消えた
        m.Refresh();
        Assert.Equal(3, _settings.MixerOwed!.Count);
        Assert.Empty(_pc.Sets);
        AssertQuiet(m);
        var leaning = _settings;

        m.Balance(Voice, 50);
        AssertOriginal(m);
        _settings = leaning; // 返し終えた分が、設定に戻って来た
        Assert.True(m.Owes); // 消しに来る見回りが要る
        m.Refresh();
        Assert.Null(_settings.MixerOwed);
        AssertOriginal(m);
        _settings = leaning;
        m.Close();
        Assert.Null(_settings.MixerOwed);
    }

    [Theory]
    [InlineData(0.6f)] // 今と同じ
    [InlineData(0.9f)]
    public void 設定に前の時の行が戻って来ていても_すぐ下がり_その時には今の元の音量が書いてある(float stale)
    {
        var m = Mixer();
        _disk = _settings = _settings with { MixerOwed = [new("spk", Voice, 0.8f), new("spk", Game, stale), new("spk", Browser, 0.335f), new("spk", MixerService.SystemKey, 0.5f)] };
        _pc.Setting = (exe, _) => Assert.True(exe != Game || _disk!.MixerOwed!.Contains(new("spk", Game, 0.6f)));
        m.Balance(Voice, 75);
        _pc.Setting = null;
        Near(0.3f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 入らなかった時は返し直し_返ったと確かめるまで忘れない()
    {
        var m = Mixer();
        m.Balance(Voice, 100);
        _pc.Deaf = true;
        m.Balance(Voice, 50);
        Rest(m);
        Rest(m);
        Assert.Equal([0f], _pc.Of(Game));
        Assert.Contains(_settings.MixerOwed!, o => o.Key == Game && o.Volume == 0.6f);
        _pc.Deaf = false;
        m.Refresh();
        AssertOriginal(m);
    }

    [Fact]
    public void 音の口が音量を丸めて覚えても_入れ直し続けず_真ん中を行き来しても元の音量を読み直さず_返し終えたと分かる()
    {
        var pc = new Pc { Step = 1 / 256f };
        pc.Open(Voice, 0.8f);
        pc.Open(Game, 0.6f);
        var m = new MixerService(pc, () => _settings, _logs.Add, [])
        {
            Clock = _clock,
            Save = change =>
            {
                _settings = change(_settings).Normalize();
                _writes++;
                return Task.CompletedTask;
            },
        };
        m.Refresh();
        foreach (var pos in Enumerable.Range(0, 201).Select(i => i <= 100 ? i : 200 - i).Append(50)) // 端から端まで 1 往復
        {
            m.Balance(Voice, pos);
            var sets = pc.Sets.Count;
            m.Refresh();
            Assert.Equal(sets, pc.Sets.Count);
        }

        Assert.Equal(2, _writes); // どちらの側も、下げ始めた時の 1 回だけ。真ん中を通るたびに忘れると、丸めた後の音量を元と思って書き直す
        Rest(m);
        Assert.False(m.Owes);
        Assert.InRange(pc.Of(Voice)[0], 0.798f, 0.802f);
        Assert.InRange(pc.Of(Game)[0], 0.598f, 0.602f);
    }

    [Fact]
    public void 終える時は元の音量に戻して設定も片付け_以後は寄せない()
    {
        var m = Mixer();
        m.Balance(Voice, 95);
        m.Close();
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Null(_settings.MixerOwed); // 止まるのを待たない
        Assert.Equal(Reasons.NotFound, m.Balance(Voice, 95));
        AssertOriginal(m);
    }

    [Fact]
    public void 音の口を読むのは_入れた物が無ければ_1_回だけ_つまみを使っていなければ終える時には読まない()
    {
        var m = Mixer();
        var reads = _pc.Reads;
        m.Close();
        Assert.Equal(reads, _pc.Reads);

        m = Mixer();
        m.Balance(Voice, 75);
        reads = _pc.Reads;
        m.Refresh();
        Assert.Equal(reads + 1, _pc.Reads);
    }

    [Fact]
    public void 終えるのとつまみが重なっても_下げたまま終わらない()
    {
        var m = Mixer();
        _pc.Reading = m.Close; // つまみの位置を覚えた後、音量を入れる前に、終わる
        m.Balance(Voice, 100);
        AssertOriginal(m);
        Assert.Empty(_pc.Sets);
    }

    [Fact]
    public void 設定をファイルに書けない間は_新しく下げず_書き直し続けもせず_書けたら下げる()
    {
        var m = Mixer();
        _full = true;
        m.Balance(Voice, 90);
        Assert.Equal([0.6f], _pc.Of(Game)); // 下げてから落ちると、返せない
        var writes = _writes;
        for (var pos = 80; pos <= 100; pos++)
        {
            m.Balance(Voice, pos);
            _clock.NowUs += 80_000;
            m.Refresh();
        }

        AssertQuiet(m);
        Assert.Equal((writes, 0), (_writes, _pc.Sets.Count)); // 書き直すのは、設定を書く側の仕事
        _full = false;
        Write();
        m.Refresh();
        Assert.Equal([0f], _pc.Of(Game));
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void もう下げている物は_書けなくなっても_つまみに付いて動き_落ちても戻る()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _full = true;
        _settings = _settings with { Language = "en" };
        Write(); // ほかの設定を変えて、書けなかった
        m.Balance(Voice, 90);
        Near(0.12f, _pc.Of(Game)[0]);
        m = Restart();
        Assert.Equal([0.6f], _pc.Of(Game));

        m.Balance(Voice, 50);
        _full = false;
        Write();
        AssertOriginal(m);
    }

    [Fact]
    public void 書く口が例外を投げても_次に書けたら下げる()
    {
        var m = Mixer();
        _whileSaving = () => throw new InvalidOperationException();
        Assert.Throws<InvalidOperationException>(() => m.Balance(Voice, 75));
        _whileSaving = null;
        Assert.Equal([0.6f], _pc.Of(Game));
        _settings = _settings with { MixerOwed = null }; // 書けていない
        m.Balance(Voice, 75);
        Near(0.3f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 書く口が無くても_動いて戻る()
    {
        var m = new MixerService(_pc, () => _settings, _logs.Add, []) { Clock = _clock };
        m.Refresh();
        m.Balance(Voice, 100);
        Assert.Equal([0f], _pc.Of(Game));
        m.Balance(Voice, 50);
        AssertOriginal(m);
    }

    [Fact]
    public void 返していない分が_128_行まで埋まったら_今は鳴っていない古い行から忘れて_新しい行を下げる()
    {
        // 更新のたびに場所が替わるアプリの行は、二度と返す時が来ない。古い順に、別のデバイスの物・今のデバイスで閉じている物・別のデバイスの、鳴っている物と同じ名前の物
        List<OwedVolume> old = [new("gone", "a.exe", 0.5f), new("spk", "b.exe", 0.5f), new("gone", Game, 0.5f), new("gone", "c.exe", 0.5f)];
        _settings = _settings with { MixerOwed = [.. old, .. Enumerable.Range(old.Count, OwedVolume.Max - old.Count).Select(i => new OwedVolume("gone", $"a{i}.exe", 0.5f))] };
        var m = Mixer();
        m.Balance(Voice, 75); // もう 128 行。ゲーム・ブラウザー・システム音の 3 行が入らない
        Near(0.3f, _pc.Of(Game)[0]);
        var rows = _settings.MixerOwed!;
        Assert.Equal(OwedVolume.Max, rows.Count);
        Assert.Equal([new("gone", "c.exe", 0.5f), new("gone", "a4.exe", 0.5f)], rows.Take(2));
        Assert.Equal([Game, Browser, MixerService.SystemKey], rows.TakeLast(3).Select(o => o.Key));
        Assert.Equal(3, _logs.Count(l => l.Contains("忘れ", StringComparison.Ordinal)));
        AssertQuiet(m);
        m.Balance(Voice, 50);
        Rest(m);
        Assert.Equal([0.6f], _pc.Of(Game));
        Assert.Equal(OwedVolume.Max - 3, _settings.MixerOwed!.Count);
    }

    [Fact]
    public void 埋まっている時に_初めての物と同時に現れ直した物は忘れない()
    {
        var m = Mixer();
        m.Balance(Voice, 75);
        _pc.Close(Game);
        for (var i = 3; i < OwedVolume.Max; i++)
        {
            _pc.Open($"a{i}.exe", 0.5f);
        }

        m.Refresh();
        Rest(m); // これで 128 行。閉じているのはゲームだけ
        _pc.Open("new.exe", 0.5f);
        _pc.Open(Game); // 下げた後の 0.3 で現れる
        m.Refresh();
        m.Refresh();
        m.Balance(Voice, 50);
        AssertOriginal(m);
        Assert.Equal([0.5f], _pc.Of("new.exe"));
    }

    [Fact]
    public void 埋まっている時に_下げている行に違う音量の_2_つ目が現れたら_鳴っている物でなく古い行を忘れる()
    {
        _settings = _settings with { MixerOwed = [.. Enumerable.Range(3, OwedVolume.Max - 3).Select(i => new OwedVolume("gone", $"a{i}.exe", 0.5f))] };
        var m = Mixer();
        m.Balance(Voice, 75); // これで 128 行
        Assert.Equal((OwedVolume.Max, "a3.exe"), (_disk!.MixerOwed!.Count, _disk.MixerOwed[0].Key));
        _pc.Open(Game, 0.9f);
        m.Refresh();
        m.Refresh();
        Assert.Equal((OwedVolume.Max, "a4.exe"), (_disk.MixerOwed!.Count, _disk.MixerOwed[0].Key));
        m = Restart();
        Assert.Equal([0.6f, 0.9f], _pc.Of(Game));
        Assert.Equal((0.335f, 0.5f), (_pc.Of(Browser)[0], _pc.Of(null)[0]));
    }

    [Fact]
    public void 埋まっても_別のデバイスで下げたまま鳴っている物は忘れない()
    {
        var m = Mixer();
        m.Balance(Voice, 75); // spk で 3 行
        _pc.Default = "ear";
        _pc.Open(Voice, 0.5f);
        for (var i = 1; i <= OwedVolume.Max; i++)
        {
            _pc.Open($"a{i}.exe", 0.5f);
        }

        m.Refresh();
        Rest(m); // 一覧に居ないまま時間がたっても、閉じたとは見ない
        m.Balance(Voice, 100); // ear だけで 128 行
        Assert.Equal([0f], _pc.Of("a1.exe"));
        m.Balance(Voice, 50);
        Rest(m);
        Assert.All(Enumerable.Range(1, OwedVolume.Max), i => Assert.Equal([0.5f], _pc.Of($"a{i}.exe")));
        _pc.Default = "spk";
        m.Refresh();
        AssertOriginal(m);
    }

    [Fact]
    public void 鳴っている物だけで埋まっている時に_下げている行の_2_つ目が現れても_先の物は真ん中で戻る()
    {
        for (var i = 3; i < OwedVolume.Max; i++)
        {
            _pc.Open($"a{i}.exe", 0.5f);
        }

        var m = Mixer();
        m.Balance(Voice, 75); // これで 128 行
        _pc.Open(Game); // 下げた後の 0.3 で現れる
        m.Refresh();
        Assert.Equal([0.3f, 0.3f], _pc.Of(Game));
        m.Balance(Voice, 50);
        Assert.Equal([0.6f, 0.6f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // 書く口が無くても
    public void 鳴っている物だけで埋まったら_覚えられない行は下げない(bool save)
    {
        for (var i = 0; i < OwedVolume.Max; i++)
        {
            _pc.Open($"a{i}.exe", 0.5f);
        }

        var m = save ? Mixer() : new MixerService(_pc, () => _settings, _logs.Add, []) { Clock = _clock };
        m.Refresh();
        m.Balance(Voice, 100);
        m.Refresh();
        Assert.Equal([0f], _pc.Of("a0.exe"));
        Assert.Equal([0.5f], _pc.Of($"a{OwedVolume.Max - 1}.exe")); // 下げると、返せなくなる
        AssertQuiet(m);
        m.Balance(Voice, 50);
        AssertOriginal(m);
        Assert.All(Enumerable.Range(0, OwedVolume.Max), i => Assert.Equal([0.5f], _pc.Of($"a{i}.exe")));
    }

    [Fact]
    public void 設定から読む時は_壊れた物と重なりを捨て_範囲に収め_空なら書かない()
    {
        List<OwedVolume> raw = [new("d", "a.exe", 1.5f), new("d", "a.exe", 0.2f), new("d", "a.exe", 2f), new("", "b.exe", 0.2f), new("d", "", 0.2f), new("d", null!, 0.2f), null!, new("d", "c.exe", float.NaN), new("e", "a.exe", -1f)];
        List<OwedVolume> want = [new("d", "a.exe", 1f), new("d", "a.exe", 0.2f), new("e", "a.exe", 0f)]; // 同じアプリの 2 つで、元の音量が違う事がある
        Assert.Equal(want, new Settings { MixerOwed = raw }.Normalize().MixerOwed);
        Assert.Null(new Settings { MixerOwed = [] }.Normalize().MixerOwed);
        Assert.DoesNotContain("mixerOwed", JsonSerializer.Serialize(new Settings().Normalize(), SettingsStore.Options), StringComparison.Ordinal);
    }

    // ----- プリセットとの組み合わせ -----

    private static MixerPreset Preset(string id, string device, params (string Key, int Volume)[] apps) => new()
    {
        Id = id,
        Name = id,
        DeviceId = device,
        DeviceName = device + " の名前",
        MasterVolume = 70,
        Apps = [.. apps.Select(a => new MixerPresetApp { Key = a.Key, Volume = a.Volume })],
    };

    private MixerPreset Saved(string id) => _settings.MixerPresets.Single(p => p.Id == id);

    private static int VolumeOf(MixerPreset p, string key) => p.Apps.Single(a => a.Key == key).Volume;

    [Fact]
    public void プリセットを当てると先に真ん中へ戻り_元に戻すと下げる前の音量になる()
    {
        var p = Preset("p", "spk", (Game, 25));
        _settings = _settings with { MixerPresets = [p] };
        var m = Mixer();
        m.Balance(Voice, 90);
        Assert.Null(m.ApplyPreset(p));
        Assert.Equal((false, 0.25f, 0.335f), (m.Leaning, _pc.Of(Game)[0], _pc.Of(Browser)[0]));
        Assert.Null(_settings.MixerOwed); // つまみを動かした直後でも、すぐ消す。残したまま落ちると、次の起動で、当てた 0.25 を 0.6 に上げてしまう
        Rest(m);
        Assert.Equal([0.25f], _pc.Of(Game)); // 返す仕事が、当てた音量を上書きしない
        AssertPaid(m);

        m.Balance(Voice, 100);
        Assert.Null(m.Undo());
        Assert.Equal((false, 0.6f), (m.Leaning, _pc.Of(Game)[0]));
        AssertPaid(m);
    }

    [Theory]
    [InlineData(60)] // 下げる前と同じ
    [InlineData(40)]
    public void プリセットを当てた直後に寄せ直しても_すぐ下がり_その時には今の元の音量が書いてある(int game)
    {
        var p = Preset("p", "spk", (Game, game));
        _settings = _settings with { MixerPresets = [p] };
        var m = Mixer();
        m.Balance(Voice, 75);
        Assert.Null(m.ApplyPreset(p));
        Assert.Equal([game / 100f], _pc.Of(Game));

        _pc.Setting = (exe, _) => Assert.True(exe != Game || _disk!.MixerOwed!.Contains(new("spk", Game, game / 100f)));
        m.Balance(Voice, 75);
        _pc.Setting = null;
        Near(game / 200f, _pc.Of(Game)[0]);
        m.Balance(Voice, 50);
        Assert.Equal([game / 100f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public void 別のデバイスのプリセットは_離れるデバイスを戻してから替え_行った先の返していない分も先に返す()
    {
        _pc.Open(Voice, 0.5f, "ear");
        _pc.Open(Game, 0.9f, "ear");
        var p = Preset("p", "ear", (Voice, 40));
        _settings = _settings with { MixerPresets = [p] };
        var m = Mixer();
        _pc.Default = "ear";
        m.Refresh();
        m.Balance(Voice, 100); // ear の game を 0 に
        _pc.Default = "spk";
        m.Refresh();
        m.Balance(Voice, 100); // spk の game も 0 に
        Assert.Equal((0f, 0f), (_pc.Of(Game, "ear")[0], _pc.Of(Game, "spk")[0]));

        var leaving = 0f;
        _pc.Switching = () => leaving = _pc.Of(Game, "spk")[0];
        Assert.Null(m.ApplyPreset(p));
        Assert.Equal((0.6f, 0.4f, 0.9f), (leaving, _pc.Of(Voice)[0], _pc.Of(Game)[0]));
        AssertPaid(m);

        Assert.Null(m.Undo()); // 行った先も、当てる前(下げる前)の音量に戻してから離れる
        Assert.Equal((0.5f, 0.9f), (_pc.Of(Voice, "ear")[0], _pc.Of(Game, "ear")[0]));
        Assert.Equal((0.8f, 0.6f, 0.34f), (_pc.Of(Voice)[0], _pc.Of(Game)[0], _pc.Of(Browser)[0])); // 戻す音量は 1% きざみ(前からの決まり)
        AssertPaid(m);
    }

    /// <summary>離れると、入ったかを確かめられない。確かめずに離れると、返し終えた物が設定に残り続け、DeskSlate の居ない間に人が小さくした音量を、次の起動で上げてしまう。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 端末のフェーダーで動かした直後
    public void 別のデバイスのプリセットを当てて寄せた直後に元に戻しても_離れたデバイスの行は残らない(bool fader)
    {
        _pc.Open(Voice, 0.5f, "ear");
        _pc.Open(Game, 0.9f, "ear");
        var p = Preset("p", "ear", (Game, 40));
        _settings = _settings with { MixerPresets = [p] };
        var m = Mixer();
        Assert.Null(m.ApplyPreset(p));
        m.Balance(Voice, 75);
        if (fader)
        {
            Rest(m);
            m.Apply(new MixerSetMsg(Game, Volume: 15));
        }

        Assert.Null(m.Undo());
        Assert.Equal((0.9f, 0.6f), (_pc.Of(Game, "ear")[0], _pc.Of(Game)[0]));
        AssertPaid(m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 音の口が忙しくて、音量も入らない
    public void 元に戻す時に出力先を替えられなければ_押す前の音量のまま(bool deaf)
    {
        _pc.Open(Voice, 0.5f, "ear");
        _pc.Open(Game, 0.9f, "ear");
        var p = Preset("p", "ear", (Game, 40));
        _settings = _settings with { MixerPresets = [p] };
        var m = Mixer();
        Assert.Null(m.ApplyPreset(p));
        m.Balance(Voice, 75);
        (_pc.Stuck, _pc.Deaf) = (true, deaf);
        Assert.Equal(Reasons.WriteFailed, m.Undo());
        _pc.Deaf = false;
        m.Refresh();
        Assert.Equal((0.5f, 0.4f), (_pc.Of(Voice)[0], _pc.Of(Game)[0])); // 寄せる前
        AssertPaid(m);
    }

    [Fact]
    public void 自動で当てるプリセットも_寄せた音量に左右されない()
    {
        _pc.Open(Voice, 0.5f, "ear");
        _settings = _settings with { MixerAutoPreset = true, MixerPresets = [Preset("p", "ear", (Voice, 40))] };
        var m = Mixer();
        m.Balance(Voice, 100);
        _pc.Default = "ear";
        m.Refresh();
        _clock.NowUs += (long)MixerService.AutoSettle.TotalMicroseconds;
        m.Refresh();
        Assert.Equal([0.4f], _pc.Of(Voice));
        Assert.Null(m.Undo());
        Assert.Equal([0.5f], _pc.Of(Voice));
        _pc.Default = "spk";
        m.Refresh();
        AssertOriginal(m);
    }

    [Fact]
    public void 今の音量を保存すると_下げる前の音量が入る()
    {
        var m = Mixer();
        m.Balance(Voice, 100);
        var p = m.Capture("今")!;
        Assert.Equal((80, 60, 34, 50), (VolumeOf(p, Voice), VolumeOf(p, Game), VolumeOf(p, Browser), VolumeOf(p, "system")));
        Assert.Equal(100, m.BalanceOf(Voice)); // 保存しただけでは動かない
        Assert.Equal([0f], _pc.Of(Game));
    }

    /// <summary>寄せたまま閉じたアプリは、下げた後の音量で現れる。それが、続けて 2 回入れ直した後の、最後の読みに間に合った時。</summary>
    [Fact]
    public void 保存のために読み直している最中に開いたアプリも_下げる前の音量で入る()
    {
        var m = Mixer();
        _pc.Open("late.exe", 0.4f);
        m.Refresh();
        m.Balance(Voice, 75);
        Rest(m);
        _pc.Close(Game);
        _pc.Close(Browser);
        _pc.Close("late.exe");
        m.Balance(Voice, 90);
        Rest(m);
        _pc.Open(Game); // 0.3 で現れるので、0.12 に入れ直す
        _pc.Reading = () => _pc.Reading = () =>
        {
            _pc.Open(Browser);
            _pc.Reading = () => _pc.Open("late.exe");
        };
        var p = m.Capture("今")!;
        Assert.Equal((60, 34, 40), (VolumeOf(p, Game), VolumeOf(p, Browser), VolumeOf(p, "late.exe")));
    }

    /// <summary>読み直してから控えるまでの間に、別のスレッドが、出力先を替えるために元の音量へ返し終えた。</summary>
    [Fact]
    public async Task 保存の途中でほかが返し終えても_下げた音量は入らない()
    {
        using ManualResetEventSlim returned = new(), captured = new();
        var m = new MixerService(_pc, () => _settings, line =>
        {
            if (line.StartsWith("出力先", StringComparison.Ordinal))
            {
                returned.Set(); // 返し終えて、錠を放した所
                captured.Wait(TimeSpan.FromSeconds(10));
            }
        }, []) { Clock = _clock };
        m.Refresh();
        m.Balance(Voice, 75);
        Rest(m);
        Task? switching = null;
        m.Changed += () =>
        {
            switching ??= Task.Run(() => m.SetOutput(MixerService.OutputMark("ear")));
            returned.Wait(TimeSpan.FromSeconds(10));
        };
        _pc.Open("new.exe", 0.7f); // 読み直しで一覧が替わる
        var p = m.Capture("今")!;
        captured.Set();
        await switching!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((60, 34), (VolumeOf(p, Game), VolumeOf(p, Browser)));
    }

    [Fact]
    public void 寄せている間は今のプリセットに書き戻さず_真ん中に戻ると続ける()
    {
        var m = Mixer();
        _settings = _settings with { MixerPresets = [m.Capture("今")! with { Id = "p" }] };
        m.SetCurrent(Saved("p"));
        Rest(m);
        var before = Saved("p");
        m.Balance(Voice, 90);
        Rest(m);
        Rest(m);
        Rest(m);
        Assert.Equal(before.Apps, Saved("p").Apps);

        _pc.Deaf = true; // 真ん中に戻したが、まだ戻っていない
        m.Balance(Voice, 50);
        Rest(m);
        Rest(m);
        Rest(m);
        Assert.Equal(before.Apps, Saved("p").Apps);
        _pc.Deaf = false;
        m.Refresh();
        AssertOriginal(m);
        Assert.Equal(before.Apps, Saved("p").Apps);

        _pc.Turn(Game, 0.45f); // 戻った後は、いつもどおり書き戻す
        m.Refresh();
        Rest(m);
        Assert.Equal(45, VolumeOf(Saved("p"), Game));
    }

    [Fact]
    public void 同じアプリの片方が下がったまま閉じていても_真ん中に戻れば_今のプリセットに書き戻す()
    {
        var m = Twin(0f, 0.6f);
        _settings = _settings with { MixerPresets = [m.Capture("今")! with { Id = "p" }] };
        m.SetCurrent(Saved("p"));
        _pc.CloseOne(Game);
        m.Refresh();
        m.Balance(Voice, 50);
        Rest(m);
        Rest(m);
        Assert.True(m.Owes); // 閉じた方は、次に開いた時に返す
        _pc.Turn(Browser, 0.45f);
        m.Refresh();
        Rest(m);
        Assert.Equal(45, VolumeOf(Saved("p"), Browser));
    }

    [Fact]
    public void 同じアプリの片方が下がったまま閉じた後_プリセットの音量がもう片方に入ったら_閉じた方は忘れる()
    {
        var p = Preset("p", "spk", (Game, 50));
        _settings = _settings with { MixerPresets = [p] };
        var m = Twin(0f, 0.6f);
        _pc.CloseOne(Game);
        m.Refresh();
        Assert.Null(m.ApplyPreset(p));
        Assert.Equal([0.5f], _pc.Of(Game));
        AssertPaid(m);
    }

    /// <summary>起動し直した直後に、読み損ねと入れ損ねが重なって、返す前の物がまだ残っている時。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // プリセットの音量も、1 回目は入らない
    public void まだ突き合わせていない物にも_プリセットの音量がそのまま入る(bool deaf)
    {
        var p = Preset("p", "spk", (Game, 50));
        _settings = _settings with { MixerPresets = [p] };
        Twin(0.2f, 0.8f);
        _pc.Default = ""; // デバイスがまだ無い
        var m = Restart();
        _pc.Default = "spk";
        _pc.Deaf = true;
        _pc.Reading = () =>
        {
            _pc.Missed = ^2;
            _pc.Reading = () =>
            {
                _pc.Missed = ^2;
                _pc.Reading = () => _pc.Deaf = deaf;
            };
        };
        Assert.Null(m.ApplyPreset(p));
        _pc.Deaf = false;
        m.Refresh();
        Assert.Equal([0.5f, 0.5f], _pc.Of(Game));
        AssertPaid(m);
    }

    [Fact]
    public async Task 当て直しが寄せている間に来たら_当てた音量を元にして割合を掛ける()
    {
        var p = Preset("p", "spk", ("late.exe", 80), ("back.exe", 60));
        _settings = _settings with { MixerPresets = [p] };
        _pc.Open("back.exe", 0.3f);
        var m = Mixer(TimeSpan.FromMilliseconds(150));
        m.Balance(Voice, 75);
        _pc.Close("back.exe"); // 0.15 で閉じた
        m.Refresh();
        Assert.Null(m.ApplyPreset(p)); // 真ん中へ戻る。2 つとも、まだ居ない
        m.Balance(Voice, 75);
        _pc.Open("late.exe", 1f);
        _pc.Open("back.exe");
        for (var i = 0; i < 300 && _pc.Sets.All(s => s.Exe != "back.exe" || s.Volume < 0.2f); i++)
        {
            await Task.Delay(10); // 当て直しが来るまで(見回りは先に来ない)
        }

        await Task.Delay(50);
        m.Refresh();
        m.Refresh();
        Near(0.4f, _pc.Of("late.exe")[0]);
        Near(0.3f, _pc.Of("back.exe")[0]);
        _pc.Turn("late.exe", 0.45f); // 人が少し上げた。割り戻すと 90% だが、当てた 80% は越えない
        m.Refresh();
        m.Balance(Voice, 50);
        Near(0.8f, _pc.Of("late.exe")[0]);
        Near(0.6f, _pc.Of("back.exe")[0]);
        AssertOriginal(m);
    }

    /// <summary>
    /// 何がどの順で起きても、下げ始める時には元の音量が設定のファイルにあり、寄せている間は位置のとおりに下がり、最後に全部の元の音量が端数まで戻り、
    /// 下げた音量がプリセットに入らない。人も音量を変える時は、変えた分だけ元の音量がずれ、プリセットは当てない(元と違う音量になる)。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void でたらめな順でも_最後は全部が元の音量に戻る(bool human)
    {
        for (var seed = 0; seed < 100; seed++)
        {
            var random = new Random(seed);
            var t = new MixerBalanceTests();
            t.Shuffle(random, human, $"seed {seed}");
        }
    }

    private void Shuffle(Random random, bool human, string seed)
    {
        string[] apps = [Voice, Game, Browser, "x.exe"];
        if (human) // 1 つのアプリが、音を 2 つに分けている。プリセットは exe 名ごとに 1 つの音量なので、当てると同じ音量になる → 当てない方だけで見る
        {
            apps = [.. apps, "y.exe#1", "y.exe#2"];
            _pc.Open("y.exe#1", 0.95f);
            _pc.Open("y.exe#2", 0.21f);
            _pc.Open("y.exe#1", 0.33f, "ear");
            _pc.Open("y.exe#2", 0.77f, "ear");
        }

        _pc.Open("x.exe", 0.123f);
        _pc.Open(Voice, 0.55f, "ear");
        _pc.Open(Game, 0.91f, "ear");
        _pc.Open(Browser, 0.07f, "ear");
        _pc.Open("x.exe", 1f, "ear");
        string[] devices = ["spk", "ear"];
        var original = devices.ToDictionary(d => d, d => apps.ToDictionary(a => a, a => _pc.Of(a, d)[0]));
        MixerPreset[] presets = [Preset("p", "spk", (Voice, 80), (Game, 60)), Preset("q", "ear", (Voice, 55), (Game, 91))]; // 中身は元の音量と同じ
        _settings = _settings with { Panel = Of(Knob("b", Voice), Knob("c", Game)), MixerPresets = presets };
        var stale = _settings;
        var lowered = new HashSet<OwedVolume>(); // 下げ始めて、まだ返していない物(Volume は元の音量)
        _pc.Setting = (exe, to) =>
        {
            if (!original[_pc.Default].TryGetValue(exe, out var from))
            {
                return; // システム音
            }

            var row = new OwedVolume(_pc.Default, exe, from);
            if (to >= from)
            {
                lowered.Remove(row);
            }
            else if (lowered.Add(row))
            {
                Assert.True(_disk?.MixerOwed?.Any(o => o.DeviceId == row.DeviceId && o.Key.StartsWith(exe.Split('#')[0], StringComparison.Ordinal) && o.Volume == from) == true, $"{seed}: {exe} の元の音量を書く前に下げた");
            }
        };
        var m = Mixer();
        for (var i = 0; i < 60; i++)
        {
            var app = apps[random.Next(apps.Length)];
            switch (random.Next(13))
            {
                case <= 3:
                    m.Balance(random.Next(4) == 0 ? Game : Voice, random.Next(4) == 0 ? 50 : random.Next(101));
                    break;
                case 4 or 5:
                    if (_pc.Has(app))
                    {
                        _pc.Close(app);
                    }
                    else
                    {
                        _pc.Open(app);
                    }

                    break;
                case 6:
                    _pc.Default = devices[random.Next(2)];
                    break;
                case 7:
                    m.SetOutput(MixerService.OutputMark(devices[random.Next(2)]));
                    break;
                case 8:
                    _pc.Deaf = !_pc.Deaf;
                    break;
                case 9:
                    _settings = stale; // 画面が、前に開いた時の設定で保存した
                    Write();
                    m.Refresh();
                    break;
                case 10:
                    stale = _settings;
                    if (random.Next(2) == 0)
                    {
                        m.Close(); // ふつうに終えた(そうでなければ落ちた)
                    }

                    m = Restart();
                    break;
                case 11 when human:
                    _pc.Deaf = false;
                    Rest(m);
                    Rest(m); // 寄せた分が入り終わってから
                    if (_pc.Has(app))
                    {
                        var share = m.Leaning ? Share(app) : 1;
                        var to = MathF.Round(random.NextSingle() * share * original[_pc.Default][app], 2);
                        if (Math.Abs(to - _pc.Of(app)[0]) > 0.006f)
                        {
                            _pc.Turn(app, to);
                            original[_pc.Default][app] = to / share; // 割合が 0 なら、上の幅に入らない
                            Rest(m);
                            Rest(m);
                        }
                    }
                    else if (_settings.MixerOwed?.Any(o => o.DeviceId == _pc.Default && o.Key.StartsWith(app.Split('#')[0], StringComparison.Ordinal)) != true)
                    {
                        var to = MathF.Round(random.NextSingle(), 2); // 閉じている間に変えた。下げたまま閉じた物は、下げた音量と見分けられない(大きい方に戻す)ので除く
                        _pc.Turn(app, to);
                        original[_pc.Default][app] = to;
                    }

                    break;
                case 11:
                    m.ApplyPreset(presets[random.Next(2)]);
                    break;
                case 12 when random.Next(3) == 0:
                    m.Center();
                    break;
                default:
                    Rest(m);
                    break;
            }

            _clock.NowUs += random.Next(3) * 80_000;
            if (random.Next(2) == 0)
            {
                m.Refresh();
            }

            if (!_pc.Deaf && m.Leaning && random.Next(3) == 0)
            {
                m.Refresh();
                m.Refresh(); // 書いてから下げるので、2 回目には必ず効いている
                foreach (var a in m.Leaning ? apps.Where(a => _pc.Has(a)) : [])
                {
                    var want = original[_pc.Default][a] * Share(a);
                    Assert.True(Math.Abs(_pc.Of(a)[0] - want) < 0.0001f, $"{seed} の {i} 手目: 声 {m.BalanceOf(Voice)}・ゲーム {m.BalanceOf(Game)} で {a} が {_pc.Of(a)[0]}(下げた後は {want} のはず)");
                }
            }
        }

        _pc.Deaf = false;
        foreach (var device in devices.Concat(devices))
        {
            _pc.Default = device;
            foreach (var app in apps.Where(a => !_pc.Has(a)))
            {
                _pc.Open(app);
            }

            m.Refresh();
            m.Balance(Voice, 50);
            Rest(m);
            Rest(m);
            foreach (var app in apps)
            {
                Assert.True(_pc.Of(app) is [var now] && now == original[device][app], $"{seed}: {device} の {app} が {_pc.Of(app)[0]}(元は {original[device][app]})");
            }
        }

        foreach (var (p, a) in _settings.MixerPresets.SelectMany(p => p.Apps.Select(a => (p, a))).Where(x => !human && x.a.Key != MixerService.SystemKey))
        {
            Assert.True(a.Volume == (int)Math.Round(original[p.DeviceId][a.Key] * 100, MidpointRounding.AwayFromZero), $"{seed}: プリセット {p.Id} の {a.Key} に {a.Volume} が書き戻った");
        }

        AssertPaid(m);

        float Share(string app)
        {
            var (voice, pos) = m.BalanceOf(Voice) is { } v and not 50 ? (Voice, v) : (Game, m.BalanceOf(Game) ?? 50);
            return Math.Min(1f, (app == voice ? pos : 100 - pos) / 50f);
        }
    }
}
