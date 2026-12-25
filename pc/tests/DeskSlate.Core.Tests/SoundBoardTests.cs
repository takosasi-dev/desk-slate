// 音を鳴らす動作(サウンドボード): 登録の判定(CheckSound)、もう一度押した時の扱い、出す先、止める場面、鳴っている間の残り。
// 音の口は偽で、音は鳴らない。ファイルは一時フォルダの空のファイル(中身を見るのは Platform)。
using System.Text;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

/// <summary>鳴らした物を覚えるだけの口。End で「最後まで鳴った」を知らせる。</summary>
internal sealed class FakeSounds : ISoundPlayer
{
    internal sealed class Voice(SoundRequest request, Action ended) : ISoundVoice
    {
        public SoundRequest Request { get; } = request;

        public TimeSpan Left { get; set; } = TimeSpan.FromSeconds(3);

        public bool Stopped { get; private set; }

        public void End() => ended();

        public void Dispose() => Stopped = true;
    }

    public List<Voice> Voices { get; } = [];

    /// <summary>鳴らせない出力先(null の代わりに "既定")。</summary>
    public HashSet<string> Broken { get; } = [];

    /// <summary>開いている途中に呼ぶ(開いている間に止められた時のまね)。</summary>
    public Action? OnOpening { get; set; }

    public IEnumerable<Voice> Playing => Voices.Where(v => !v.Stopped);

    public ISoundVoice? Play(SoundRequest request, Action ended)
    {
        OnOpening?.Invoke();
        if (Broken.Contains(request.DeviceId ?? "既定"))
        {
            return null;
        }

        var v = new Voice(request, ended);
        lock (Voices)
        {
            Voices.Add(v);
        }

        return v;
    }
}

internal sealed class TempSound : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-sound-").FullName;

    public TempSound() => File.WriteAllBytes(Path, [0]);

    public string Path => System.IO.Path.Combine(_dir, "a.wav");

    public string Other(string name)
    {
        var path = System.IO.Path.Combine(_dir, name);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}

public sealed class SoundRulesTests
{
    private static SoundAction At(string path) => new() { Path = path };

    [Theory]
    [InlineData(@"C:\音\a.wav", null)]
    [InlineData(@"C:\音\A.MP3", null)]
    [InlineData("", "sound_path")]
    [InlineData("a.wav", "sound_path")]
    [InlineData("http://example.com/a.mp3", "sound_path")] // 音の部品は URL も開けてしまう(INV-8)
    [InlineData("file:///C:/a.wav", "sound_path")]
    [InlineData("C:/a.wav", "sound_path")]
    [InlineData(@"\\server\share\a.wav", "network_path")]
    [InlineData("//server/share/a.wav", "network_path")]
    [InlineData(@"C:\音\a.wma", "sound_type")] // 中に URL を持てる形
    [InlineData(@"C:\音\a.ogg", "sound_type")] // Windows の復号の部品が開けない(選べても鳴らない)
    [InlineData(@"C:\音\a.m3u8", "sound_type")]
    [InlineData(@"C:\音\a", "sound_type")]
    public void 鳴らせるのは手元のドライブの決まった形のファイルだけ(string path, string? code) => Assert.Equal(code, PanelRules.CheckSound(At(path)));

    [Fact]
    public void 押した時の扱いと音量の範囲も見る()
    {
        var ok = At(@"C:\a.wav");
        Assert.All(SoundAction.Modes, m => Assert.Null(PanelRules.CheckSound(ok with { Mode = m })));
        Assert.Equal("sound_mode", PanelRules.CheckSound(ok with { Mode = "twice" }));
        Assert.Null(PanelRules.CheckSound(ok with { Volume = 1 }));
        Assert.Null(PanelRules.CheckSound(ok with { Volume = 100 }));
        Assert.Equal("sound_volume", PanelRules.CheckSound(ok with { Volume = 0 }));
        Assert.Equal("sound_volume", PanelRules.CheckSound(ok with { Volume = 101 }));
        Assert.Equal("sound_command", PanelRules.CheckSound(ok with { Command = "pause" }));
        Assert.Null(PanelRules.CheckSound(new SoundAction { Command = "stopAll" })); // 全部止めるのに、ファイルは要らない
        Assert.Equal("sound_path", PanelRules.CheckAction(new MultiAction { Steps = [new() { Action = At("a.wav") }] })); // まとめての中でも見る
    }

    [Theory]
    [InlineData("RIFF\0\0\0\0WAVE", true)]
    [InlineData("ID3\u0004\0\0\0\0\0\0\0\0", true)]
    [InlineData("\0\0\0\u0020ftypM4A ", true)]
    [InlineData("fLaC\0\0\0\u0022\0\0\0\0", true)]
    [InlineData("OggS\0\0\0\0\0\0\0\0", false)]
    [InlineData("#EXTM3U\n#EXT", false)] // 名前だけ .mp3 の、URL の一覧
    [InlineData("<asx version", false)]
    [InlineData("RIFF\0\0\0\0AVI ", false)]
    [InlineData("RIF", false)]
    [InlineData("", false)]
    public void 中身の頭で音のファイルか見分ける(string head, bool known) => Assert.Equal(known, SoundAction.LooksLikeSound(Encoding.Latin1.GetBytes(head)));

    [Fact]
    public void 頭の札の無い_MP3_と_AAC_も音のファイル()
    {
        Assert.True(SoundAction.LooksLikeSound([0xFF, 0xFB, 0x90, 0x64, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.True(SoundAction.LooksLikeSound([0xFF, 0xF1, 0x50, 0x80, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.False(SoundAction.LooksLikeSound([0xFF, 0x00, 0x90, 0x64, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.False(SoundAction.LooksLikeSound([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0])); // JPEG
    }

    [Fact]
    public void 設定に書いて読み戻せる_使わない項目は書かない()
    {
        var sound = new SoundAction { Path = @"C:\a.wav", Mode = "loop", Volume = 40, Output2 = new DeviceRef { Id = "cable", Name = "ケーブル" } };
        var json = PanelFile.Export(Of(Button("s", sound), Button("stop", new SoundAction { Command = "stopAll" })));
        Assert.Contains("\"type\": \"sound\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"output\":", json, StringComparison.Ordinal);
        Assert.Equal(sound, PanelFile.Import(json).Find("s")!.Value.Button.Action);

        // 手で書いた null と、名前も ID も無い出力先は、無い物として読む
        var hand = PanelFile.Import("""{"pages":[{"id":"p","name":"","buttons":[{"id":"s","label":"","action":{"type":"sound","command":null,"path":null,"mode":null,"output":{"id":null,"name":null}}}]}]}""");
        Assert.Equal(new SoundAction { Command = "", Mode = "" }, hand.Find("s")!.Value.Button.Action);

        // 名前か ID の片方だけでも、選んだ物として残す
        var half = (SoundAction)new SoundAction { Output = new DeviceRef { Id = "spk", Name = null! }, Output2 = new DeviceRef { Name = "ケーブル" } }.Normalize();
        Assert.Equal((new DeviceRef { Id = "spk" }, new DeviceRef { Name = "ケーブル" }), (half.Output, half.Output2));
    }

    [Fact]
    public void 端末へ送る並びにファイルの場所と出力先は載らない()
    {
        var layout = Encoding.UTF8.GetString(MessageJson.Serialize(Of(Button("s", new SoundAction { Path = @"C:\秘密\a.wav", Output = new DeviceRef { Id = "dev", Name = "名前" } }, "拍手")).ToLayout()));
        Assert.Contains("拍手", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("秘密", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("sound", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("名前", layout, StringComparison.Ordinal);
    }
}

public sealed class SoundBoardTests : IDisposable
{
    private readonly TempSound _file = new();
    private readonly FakeSounds _player = new();
    private readonly SoundBoard _board;
    private readonly FakeAudio _audio = new() { Snapshot = FakeAudio.Of() };
    private int _changed;

    public SoundBoardTests()
    {
        Outputs(new("spk", "スピーカー"), new("cable", "ケーブル"));
        _board = new SoundBoard(_player, _audio);
        _board.Changed += () => _changed++;
    }

    public void Dispose() => _file.Dispose();

    private void Outputs(params AudioOutput[] list)
    {
        _audio.Devices.Clear();
        _audio.Devices.AddRange(list);
    }

    private SoundAction Sound(string mode = "toggle", string? path = null) => new() { Path = path ?? _file.Path, Mode = mode };

    [Fact]
    public void 押すと鳴り_もう一度押すと止まる()
    {
        Assert.Null(_board.Press("a", Sound()));
        var v = Assert.Single(_player.Voices);
        Assert.Equal(new SoundRequest(_file.Path, 1f, false, null), v.Request);
        Assert.Equal(TimeSpan.FromSeconds(3), _board.LeftOf("a"));

        Assert.Null(_board.Press("a", Sound()));
        Assert.True(v.Stopped);
        Assert.Single(_player.Voices); // 2 回目は鳴らさない
        Assert.Null(_board.LeftOf("a"));
    }

    [Fact]
    public void 最初からと重ねるとくり返し()
    {
        _board.Press("a", Sound("restart"));
        _board.Press("a", Sound("restart"));
        Assert.Equal([true, false], _player.Voices.Select(v => v.Stopped));

        _board.Press("b", Sound("overlap"));
        _board.Press("b", Sound("overlap"));
        Assert.Equal(3, _player.Playing.Count());

        _board.Press("c", Sound("loop"));
        Assert.True(_player.Voices[^1].Request.Loop);
        Assert.Equal(Timeout.InfiniteTimeSpan, _board.LeftOf("c")); // 終わりが無い
        _board.Press("c", Sound("loop"));
        Assert.Null(_board.LeftOf("c"));
        Assert.False(_player.Voices[0].Request.Loop);
    }

    [Fact]
    public void 同じファイルでも別のボタンは別に数える()
    {
        _board.Press("a", Sound());
        _board.Press("b", Sound());
        Assert.Equal(2, _player.Playing.Count());
        _board.Press("a", Sound());
        Assert.Null(_board.LeftOf("a"));
        Assert.NotNull(_board.LeftOf("b"));
    }

    [Fact]
    public void 音量はその音だけに掛ける()
    {
        _board.Press("a", Sound() with { Volume = 25 });
        Assert.Equal(0.25f, Assert.Single(_player.Voices).Request.Gain);
    }

    [Fact]
    public void 出す先を_2_つまで選べる()
    {
        var speaker = new DeviceRef { Id = "spk", Name = "スピーカー" };
        var cable = new DeviceRef { Id = "cable", Name = "ケーブル" };
        _board.Press("a", Sound() with { Output = speaker, Output2 = cable });
        Assert.Equal(["spk", "cable"], _player.Voices.Select(v => v.Request.DeviceId));

        // 片方が終わっても、もう片方が鳴っている間は鳴っている扱い
        _player.Voices[0].End();
        Assert.NotNull(_board.LeftOf("a"));
        _player.Voices[1].End();
        Assert.Null(_board.LeftOf("a"));

        _player.Voices.Clear();
        _board.Press("b", Sound() with { Output2 = cable }); // 1 つ目は既定のまま、ケーブルにも
        Assert.Equal([null, "cable"], _player.Voices.Select(v => v.Request.DeviceId));

        _player.Voices.Clear();
        _board.Press("c", Sound() with { Output = cable, Output2 = cable }); // 同じ物を 2 つ選んでも 1 回
        Assert.Single(_player.Voices);

        _player.Voices.Clear();
        _audio.Snapshot = FakeAudio.Of() with { DeviceId = "cable" };
        _board.Press("d", Sound() with { Output2 = cable }); // 既定が、2 つ目に選んだ物と同じ時も 1 回(二重に鳴ると、ずれて大きく聞こえる)
        Assert.Null(Assert.Single(_player.Voices).Request.DeviceId);
    }

    [Fact]
    public void 出力先の_ID_が変わっていたら名前で探し_無ければ鳴らさず断る()
    {
        _board.Press("a", Sound() with { Output = new DeviceRef { Id = "前の ID", Name = "ケーブル" } });
        Assert.Equal("cable", Assert.Single(_player.Voices).Request.DeviceId);

        Outputs(new AudioOutput("spk", "スピーカー"));
        Assert.Equal(Reasons.NotFound, _board.Press("b", Sound() with { Output2 = new DeviceRef { Id = "cable", Name = "ケーブル" } }));
        Assert.Single(_player.Voices); // 既定へ勝手に鳴らさない(1 つ目の出す先にも)

        Outputs(new("x", "同じ名前"), new("y", "同じ名前"));
        Assert.Equal(Reasons.NotFound, _board.Press("c", Sound() with { Output = new DeviceRef { Id = "z", Name = "同じ名前" } })); // どちらか分からない
    }

    [Fact]
    public void ファイルが無い時と鳴らせない時は断り_半分だけ鳴らさない()
    {
        Assert.Equal(Reasons.NotFound, _board.Press("a", Sound(path: @"C:\無い\a.wav")));
        Assert.Equal(Reasons.NotFound, _board.Press("a", Sound(path: "a.wav"))); // 判定に通らない物(手で直した設定)
        Assert.Equal(Reasons.NotFound, _board.Press("a", Sound(path: _file.Other("a.wma")))); // 在っても、選べない形なら音の部品へ渡さない
        Assert.Empty(_player.Voices);

        _player.Broken.Add("cable");
        Assert.Equal(Reasons.LaunchFailed, _board.Press("a", Sound() with { Output2 = new DeviceRef { Id = "cable" } }));
        Assert.True(Assert.Single(_player.Voices).Stopped);
        Assert.Null(_board.LeftOf("a"));
    }

    [Fact]
    public void 全部止める動作と_StopAll_は全部止める()
    {
        _board.Press("a", Sound());
        _board.Press("b", Sound("loop"));
        Assert.Null(_board.Press("stop", new SoundAction { Command = "stopAll" }));
        Assert.Empty(_player.Playing);
        Assert.Null(_board.LeftOf("b"));

        _board.Press("a", Sound());
        _board.StopAll();
        Assert.Empty(_player.Playing);
    }

    [Fact]
    public void ボタン_1_つの音だけを止められる()
    {
        _board.Press("a", Sound());
        _board.Press("b", Sound());
        _board.Stop("a");
        Assert.Null(_board.LeftOf("a"));
        Assert.NotNull(_board.LeftOf("b"));
    }

    [Fact]
    public void 開いている間に止められた音は鳴らさない()
    {
        _player.OnOpening = _board.StopAll; // 大きいファイルを開いている間に非常停止
        _board.Press("a", Sound());
        Assert.Empty(_player.Playing);
        Assert.Null(_board.LeftOf("a"));
    }

    /// <summary>別々のスレッドから順に押し、全部がファイルを開いている途中(か、押し終わった所)で during をして、それから開き終わらせる。</summary>
    private void WhileOpening(Action during, params (string Id, SoundAction Sound)[] presses)
    {
        using var opened = new ManualResetEventSlim();
        var opening = 0;
        _player.OnOpening = () =>
        {
            Interlocked.Increment(ref opening);
            opened.Wait(TimeSpan.FromSeconds(30));
        };
        List<Thread> threads = [];
        foreach (var (id, sound) in presses)
        {
            var before = Volatile.Read(ref opening);
            var t = new Thread(() => _board.Press(id, sound)) { IsBackground = true };
            threads.Add(t);
            t.Start();
            SpinWait.SpinUntil(() => Volatile.Read(ref opening) > before || !t.IsAlive, TimeSpan.FromSeconds(5));
        }

        during();
        opened.Set();
        Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromSeconds(30))));
        _player.OnOpening = null;
    }

    [Fact]
    public void ほかの音を開いている間に押した音も_全部止めたら鳴らさない()
    {
        WhileOpening(_board.StopAll, ("a", Sound()), ("b", Sound("loop"))); // 眠っていたディスクの音を 2 つ続けて押して、非常停止
        Assert.Empty(_player.Playing);
        Assert.Null(_board.LeftOf("a"));
        Assert.Null(_board.LeftOf("b"));
    }

    [Fact]
    public void 開いている間に止めたボタンの音だけ鳴らさない()
    {
        WhileOpening(() => _board.Stop("a"), ("a", Sound()), ("b", Sound())); // 時間になった音が開く前に、帯に触れて止めた
        Assert.Null(_board.LeftOf("a"));
        Assert.NotNull(_board.LeftOf("b"));
        Assert.Single(_player.Playing);
    }

    [Fact]
    public void 開いている間にボタンが消えたら鳴らさない()
    {
        WhileOpening(() => _board.Keep(Of(Button("b", Sound()))), ("a", Sound("loop")), ("b", Sound()));
        Assert.Null(_board.LeftOf("a"));
        Assert.NotNull(_board.LeftOf("b"));
    }

    [Fact]
    public void 開いている間にもう一度押したら_止めるだけ_最初からなら後の方だけ鳴る()
    {
        WhileOpening(() => { }, ("a", Sound()), ("a", Sound()));
        Assert.Empty(_player.Playing);
        Assert.Single(_player.Voices);

        _player.Voices.Clear();
        WhileOpening(() => { }, ("b", Sound("restart")), ("b", Sound("restart")));
        Assert.Single(_player.Playing);
        Assert.NotNull(_board.LeftOf("b"));
    }

    [Fact]
    public void 出す先の_2_つ目を開いている間に止めたら_1_つ目もすぐ止まる()
    {
        var first = false;
        _player.OnOpening = () =>
        {
            if (_player.Voices.Count == 1)
            {
                _board.StopAll();
                first = _player.Voices[0].Stopped;
            }
        };
        Assert.Null(_board.Press("a", Sound() with { Output2 = new DeviceRef { Id = "cable" } }));
        Assert.True(first);
        Assert.Empty(_player.Playing);
    }

    [Fact]
    public void 門番は名乗った後に見る_断られたらその理由で_見ている間に止められても鳴らさない()
    {
        Assert.Equal(Reasons.Panic, _board.Press("a", Sound(), () => Reasons.Panic));
        Assert.Empty(_player.Voices);
        Assert.Null(_board.LeftOf("a"));

        Assert.Null(_board.Press("a", Sound(), () =>
        {
            _board.StopAll();
            return null;
        }));
        Assert.Empty(_player.Playing);

        _board.Press("a", Sound());
        Assert.Null(_board.Press("a", Sound(), () => Reasons.Panic)); // 止めるだけの 2 回目は、断られない
        Assert.Empty(_player.Playing);
    }

    [Fact]
    public void 設定が変わっても_同じ音のままなら続け_押した時の扱いが変わったら止める()
    {
        _board.Press("a", Sound("loop"));
        _board.Keep(Of(Button("a", Sound("loop") with { Volume = 10 }, "別の名前")));
        Assert.NotNull(_board.LeftOf("a"));
        _board.Keep(Of(Button("a", new MediaAction()) with { LongAction = Sound("loop") })); // 長く押した時の方へ移しても、押して止められる
        Assert.NotNull(_board.LeftOf("a"));
        _board.Keep(Of(Button("a", Sound("overlap")))); // このままだと、押しても重なるだけで止められない
        Assert.Null(_board.LeftOf("a"));

        _board.Press("t", Sound("restart")); // タイマーの終わりの音
        _board.Keep(Of(Button("t", new TimerAction { Sound = _file.Path })));
        Assert.NotNull(_board.LeftOf("t"));
        _board.Keep(Of(Button("t", new TimerAction { Sound = _file.Other("b.wav") })));
        Assert.Null(_board.LeftOf("t"));
    }

    [Fact]
    public void どれか_1_つで鳴らした音をもう一度押した時は_重ねる物のほかは止める()
    {
        var other = _file.Other("b.wav");
        MultiAction Any(string mode) => new() { Random = true, Steps = [new() { Action = new MediaAction() }, new() { Action = Sound(mode) }, new() { Action = Sound(mode, other) }] };
        foreach (var (mode, only) in new[] { ("toggle", true), ("loop", true), ("restart", false) }) // 「最初から」は、止めてから選び直す
        {
            _board.Press("a", Sound(mode, other));
            Assert.Equal(only, _board.Again("a", Any(mode)));
            Assert.Empty(_player.Playing);
            Assert.False(_board.Again("a", Any(mode))); // 鳴っていなければ、選んで鳴らす
        }

        _board.Press("a", Sound("overlap"));
        Assert.False(_board.Again("a", Any("overlap")));
        _board.Press("b", Sound()); // ほかのボタンの音
        _board.Press("a", Sound(path: _file.Other("c.wav"))); // 同じボタンでも、選ぶ物に無い音
        Assert.False(_board.Again("a", Any("toggle") with { Steps = [new() { Action = Sound(path: other) }] }));
        Assert.Equal(3, _player.Playing.Count());
    }

    [Fact]
    public void 同時に鳴らすのは_8_つまでで_古い物から止める()
    {
        for (var i = 0; i < SoundBoard.MaxSounds + 1; i++)
        {
            _board.Press("a", Sound("overlap"));
        }

        Assert.Equal(SoundBoard.MaxSounds, _player.Playing.Count());
        Assert.True(_player.Voices[0].Stopped);
        Assert.False(_player.Voices[1].Stopped);

        _player.Voices[1].Left = TimeSpan.FromSeconds(9);
        _board.Press("b", Sound());
        Assert.Equal(TimeSpan.FromSeconds(3), _board.LeftOf("a")); // 押し出した物は、残りにも数えない
    }

    [Fact]
    public void 残りはいちばん長い物を返す()
    {
        _board.Press("a", Sound("overlap"));
        _board.Press("a", Sound("overlap"));
        _player.Voices[0].Left = TimeSpan.FromSeconds(1);
        _player.Voices[1].Left = TimeSpan.FromSeconds(7);
        Assert.Equal(TimeSpan.FromSeconds(7), _board.LeftOf("a"));
    }

    [Fact]
    public void 鳴り始めと終わりと止めた時に知らせる()
    {
        _board.Press("a", Sound());
        Assert.Equal(1, _changed);
        _player.Voices[0].End();
        Assert.Equal(2, _changed);
        Assert.True(_player.Voices[0].Stopped); // 鳴り終わった物の部品も放す
        _player.Voices[0].End(); // 2 回知らせて来ても
        Assert.Equal(2, _changed);
        _board.Press("a", Sound());
        _board.StopAll();
        Assert.Equal(4, _changed);
        _board.StopAll(); // 何も鳴っていなければ知らせない
        Assert.Equal(4, _changed);
    }

    [Fact]
    public void 鳴り終わりの知らせが始めより先に来ても残らない()
    {
        var player = new EndsAtOnce();
        var board = new SoundBoard(player, _audio);
        Assert.Null(board.Press("a", Sound()));
        Assert.Null(board.LeftOf("a"));
    }

    private sealed class EndsAtOnce : ISoundPlayer
    {
        public ISoundVoice? Play(SoundRequest request, Action ended)
        {
            ended();
            return new FakeSounds.Voice(request, ended);
        }
    }
}
