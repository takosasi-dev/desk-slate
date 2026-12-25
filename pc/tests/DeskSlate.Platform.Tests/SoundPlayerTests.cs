// 音を鳴らす部品(SoundPlayer.cs)の確かめ。音は出さない: 復号(SoundSource)は標本を読み切るだけ、鳴り始めから片付けまで(SoundVoice)は偽の出力の部品で見る。
// 本物の SoundPlayer.Play へ渡すのは、復号の部品に届く前に断る物(音でない中身・URL など)だけ。WASAPI で本当に鳴る所は、利用者が Probe の sound で聞いて確かめる。
using System.Runtime.InteropServices;
using DeskSlate.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DeskSlate.Platform.Tests;

public sealed class SoundPlayerTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(45); // これより長いと固まったと見る(PC が混んでいる時も回すので長め。runall の見張りの 60 秒よりは短く)

    // 無音の AAC(ADTS)の 1 枠(1024 標本)。22,050 Hz の 1 チャンネルと、44,100 Hz の 2 チャンネル
    private const string Mono22 = "FFF15C40017FFC01182007";
    private const string Stereo44 = "FFF1508001BFFC211004608C1C";

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-sound-").FullName;
    private readonly List<string> _log = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true); // 握ったままのファイルがあれば、どの試験でもここで落ちる

    // ---- 復号・音の大きさ・くり返し・残り ----

    [Theory]
    [InlineData("a.wav")]
    [InlineData("a.mp3")]
    [InlineData("a.m4a")]
    [InlineData("a.flac")]
    public Task 最後まで復号でき_長さが合い_残りが減っていく(string name) => Within(() =>
    {
        // 秒でちょうどにする: Windows の FLAC の部品は、長さの秒より下を切り捨てて言う(2.7 秒の FLAC は、残りが 0.7 秒早く 0 になる)
        using var source = Open(Tone(name, 2));
        Assert.Equal(2, source.Left.TotalSeconds, 0.1);

        var second = new float[source.WaveFormat.SampleRate * source.WaveFormat.Channels];
        Assert.Equal(second.Length, source.Read(second));
        Assert.InRange(second.Max(), 0.4f, 0.6f); // 無音や雑音でない
        Assert.Equal(1, source.Left.TotalSeconds, 0.1);

        Assert.Equal(1, (double)ReadToEnd(source).Count / second.Length, 0.1);
        Assert.Equal(0, source.Left.TotalSeconds, 0.1);
        Assert.Equal(0, source.Read(second)); // 終わり
    });

    [Fact]
    public Task 音の大きさは標本に掛ける() => Within(() =>
    {
        var path = Tone("a.wav");
        using var full = Open(path);
        using var half = Open(path, 0.5f);
        Assert.Equal(ReadToEnd(full).Select(s => s * 0.5f), ReadToEnd(half));
    });

    [Theory]
    [InlineData("a.wav", 0.15)]
    [InlineData("a.mp3", 0.15)]
    [InlineData("a.m4a", 0.15)]
    [InlineData("a.flac", 0)] // 1 秒より短い FLAC は、Windows が長さを 0 秒と言い、頭へ戻すだけでは終わりのまま
    public Task くり返しは頭へ戻って_標本を欠かさずに続く(string name, double left) => Within(() =>
    {
        var path = Tone(name);
        using var once = Open(path);
        var pass = ReadToEnd(once);

        using var loop = Open(path, loop: true);
        var buffer = new float[pass.Count * 5 / 2];
        for (var at = 0; at < buffer.Length;)
        {
            var n = loop.Read(buffer.AsSpan(at));
            Assert.NotEqual(0, n); // 0 を返すと、出力の部品は終わりと見る
            at += n;
        }

        Assert.Equal(Enumerable.Repeat(pass, 3).SelectMany(p => p).Take(buffer.Length), buffer);
        Assert.Equal(left, loop.Left.TotalSeconds, 0.05); // 残りはこの周の分
    });

    [Fact]
    public Task とても短い物をくり返しても_1_回の読み取りはすぐ返る() => Within(() =>
    {
        using var loop = Open(Tone("a.wav", 0.0001), loop: true); // 4 標本 × 2 チャンネル
        var buffer = new float[17640]; // 出力の部品が初めに求める 0.2 秒分
        Assert.Equal(8, loop.Read(buffer)); // 埋まるまで何千回も戻ると、その間は止める側が待たされる
        Assert.Equal(8, loop.Read(buffer));
    });

    [Fact]
    public Task 低い周波数の_AAC_も本当の速さで鳴る() => Within(() =>
    {
        // 復号を始めるまで 44,100 Hz の 2 チャンネルに見える。そのまま出すと 4 倍の速さ
        using var source = Open(Adts("low.aac", (Mono22, 40)));
        Assert.Equal((22050, 1), (source.WaveFormat.SampleRate, source.WaveFormat.Channels));
        Assert.Equal(40 * 1024 / 22050.0, source.Left.TotalSeconds, 0.1);
        Assert.Equal(40 * 1024 / 22050.0, ReadToEnd(source).Count / 22050.0, 0.1);
    });

    [Fact]
    public Task 途中で標本の形が変わる物は_違う速さで鳴らさずにそこで終わる() => Within(() =>
    {
        using var source = Open(Adts("two.aac", (Mono22, 40), (Stereo44, 40)));
        Assert.Throws<InvalidDataException>(() => ReadToEnd(source));
    });

    [Fact]
    public Task AAC_を何度開いても_開く所と読む所で固まらない() => Within(() =>
    {
        // 開いた直後に頭へ戻していた時は、ここで返って来なくなった(混んだ PC で数十回に 1 回)。終わりまで来てから戻すのは、くり返しで要る
        var path = Adts("low.aac", (Mono22, 40));
        for (var i = 0; i < 60; i++)
        {
            using var loop = Open(path, loop: true);
            var buffer = new float[4410];
            for (var k = 0; k < 20; k++)
            {
                Assert.NotEqual(0, loop.Read(buffer));
            }
        }
    });

    // ---- 断る物 ----

    [Theory]
    [InlineData("a.mp3", "これは音ではない文。名前だけ .mp3")]
    [InlineData("a.mp3", "#EXTM3U\nhttp://127.0.0.1:9/a.mp3\n")]
    [InlineData("a.wav", "<asx version=\"3.0\"><entry><ref href=\"http://127.0.0.1:9/a.mp3\"/></entry></asx>")]
    [InlineData("a.wav", "RIFF")]
    [InlineData("a.wav", "")]
    public Task 中身が音でないファイルは_復号の部品へ渡さずに断る(string name, string text) => Within(() =>
    {
        File.WriteAllText(At(name), text);
        Assert.Null(PlayForReal(At(name)));
        Assert.Empty(_log); // 復号の部品まで行けば、その失敗が 1 行残る
    });

    [Theory]
    [InlineData("http://127.0.0.1:9/a.mp3")]
    [InlineData("file:///C:/a.wav")]
    [InlineData(@"\\127.0.0.1\share\a.wav")]
    [InlineData(@"\\?\C:\a.wav")]
    [InlineData(@"\\.\C:\a.wav")]
    [InlineData("C:/a.wav")]
    [InlineData("a.wav")]
    [InlineData(@"C:\a.m3u8")]
    [InlineData("")]
    public Task 手元のドライブの音のファイルでない場所は_開きもせずに断る(string path) => Within(() =>
    {
        Assert.Null(PlayForReal(path));
        Assert.Empty(_log);
    });

    [Fact]
    public Task 無いファイルは開く所で断り_場所を記録しない() => Within(() =>
    {
        Assert.Null(PlayForReal(At("無い.wav")));
        Assert.Equal(["音を鳴らせない: FileNotFoundException 0x80070002"], _log); // 復号の部品(MediaFoundationException)ではない
    });

    [Fact]
    public Task 頭だけ音の形で復号できない物は断り_ファイルを放す() => Within(() =>
    {
        File.WriteAllText(At("壊れた.wav"), "RIFF0000WAVE" + new string('x', 5000));
        Assert.Null(Start(new(At("壊れた.wav"), 1f, false, null), new FakeOutput(), Fail));
        Assert.Equal(["音を鳴らせない: MediaFoundationException 0xC00D36C4"], _log);
    });

    [Fact]
    public Task 頭の数字がでたらめな物も_断るだけで例外を外へ出さない() => Within(() =>
    {
        var bytes = File.ReadAllBytes(Tone("a.wav"));
        Convert.FromHexString("0300002044AC00000000225600802000").CopyTo(bytes, 20); // 小数 32 bit の 8,192 チャンネル。1 回分の大きさが、部品の持つ short からあふれる
        File.WriteAllBytes(At("a.wav"), bytes);
        Assert.Null(Start(new(At("a.wav"), 1f, false, null), new FakeOutput(), Fail));
        Assert.Equal(["音を鳴らせない: OverflowException 0x80131516"], _log);
    });

    // ---- 鳴り始めから片付けまで(偽の出力) ----

    [Fact]
    public Task 最後まで鳴ったら_1_回だけ_鳴らしていたスレッドの外で知らせる() => Within(() =>
    {
        var path = Tone("a.wav");
        var output = new FakeOutput();
        using var ready = new ManualResetEventSlim();
        using var told = new ManualResetEventSlim();
        var (count, thread, pooled, left) = (0, 0, false, TimeSpan.MaxValue);
        ISoundVoice? voice = null;
        voice = Start(new(path, 1f, false, null), output, () =>
        {
            Interlocked.Increment(ref count);
            (thread, pooled) = (Environment.CurrentManagedThreadId, Thread.CurrentThread.IsThreadPoolThread);
            ready.Wait(Patience);
            left = voice!.Left;
            voice.Dispose(); // SoundBoard は、知らせの中で片付ける
            told.Set();
        });
        Assert.NotNull(voice);
        ready.Set();
        Assert.True(told.Wait(Patience));
        Assert.True(pooled);
        Assert.NotEqual(output.ThreadId, thread);
        Assert.Equal(TimeSpan.Zero, left);
        Assert.Equal(0.3, output.Samples / 88200.0, 0.01); // 終わりまで出力へ渡した

        voice.Dispose(); // 何度止めても
        voice.Dispose();
        Thread.Sleep(100);
        Assert.Equal(1, count);
        Assert.Equal(1, output.Disposed);
        Assert.Equal(TimeSpan.Zero, voice.Left);
        Assert.Empty(_log);
    });

    [Fact]
    public Task 途中で止めると_鳴らしているスレッドの終わりを待ってからファイルを放し_終わりは知らせない() => Within(() =>
    {
        var path = Tone("a.wav");
        var held = false;
        var output = new FakeOutput { Linger = 200, OnDispose = () => held = IsHeld(path) };
        var voice = Start(new(path, 1f, true, null), output, Fail)!;
        Assert.True(output.Started.Wait(Patience));
        Assert.True(voice.Left > TimeSpan.Zero);

        // 何か所から同時に止めても、返った時には片付いている(SoundBoard は、錠の中と別のスレッドの両方から止める)
        var done = 0;
        var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            voice.Dispose();
            if (output.Disposed == 1 && voice.Left == TimeSpan.Zero)
            {
                Interlocked.Increment(ref done);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.Equal(4, done);
        Assert.True(held); // 出力を放した時、ファイルはまだ開いていた
        Assert.False(IsHeld(path));
        Assert.Null(output.Failure); // 止めている間の読み取りも、放した物に当たっていない
        Thread.Sleep(100); // Fail が呼ばれないか
    });

    [Fact]
    public Task 復号が返って来なくなっても_止める側は待ち続けない() => Within(() =>
    {
        var path = Tone("a.wav");
        using var back = new ManualResetEventSlim();
        var output = new FakeOutput { Stuck = back };
        var voice = Start(new(path, 1f, true, null), output, Fail, TimeSpan.FromSeconds(1))!;
        Assert.True(output.Started.Wait(Patience));
        voice.Dispose(); // 鳴らしているスレッドは終わらないが、返って来る
        voice.Dispose();
        Assert.Equal(TimeSpan.Zero, voice.Left);
        Assert.Equal(0, output.Disposed);
        Assert.True(IsHeld(path)); // 使っている途中かもしれないので、放さない
        Assert.Equal(Enumerable.Repeat("音を鳴らせない: TimeoutException 0x80131505", 2), _log);

        back.Set(); // 後から返って来たら、片付ける
        Assert.True(SpinWait.SpinUntil(() => output.Disposed == 1 && !IsHeld(path), Patience));
        Assert.Null(output.Failure);
    });

    [Fact]
    public Task 途中で鳴らせなくなったら_1_回知らせて_型と番号だけを記録する() => Within(() =>
    {
        var output = new FakeOutput { Broken = new COMException("ヘッドホン", unchecked((int)0x88890004)) }; // 使っていたデバイスが抜けた
        using var told = new ManualResetEventSlim();
        using var voice = Start(new(Tone("a.wav"), 1f, true, "dev"), output, told.Set);
        Assert.NotNull(voice);
        Assert.True(told.Wait(Patience));
        told.Reset();
        output.RaiseStopped(); // まだ片付けていない間に、もう一度止まったと言ってきても
        Assert.False(told.Wait(200));
        Assert.Equal(["音を鳴らせない: COMException 0x88890004"], _log);
        Assert.Equal(TimeSpan.Zero, voice.Left);
    });

    [Theory]
    [InlineData("open")] // 選んだデバイスが無い
    [InlineData("init")]
    [InlineData("play")]
    public Task 出力が作れなければ_null_で_開いた物を全部放す(string stage) => Within(() =>
    {
        var failure = new COMException("ヘッドホン", unchecked((int)0x88890004));
        var output = new FakeOutput { FailAt = (stage, failure) };
        var device = new FakeDevice();
        var asked = "";
        var voice = SoundVoice.Start(new(Tone("a.wav"), 1f, false, "dev"), Fail, (id, opened) =>
        {
            asked = id;
            opened.Push(device);
            output.Check("open");
            opened.Push(output);
            return output;
        }, _log.Add, Patience);
        Assert.Null(voice);
        Assert.Equal("dev", asked);
        Assert.Equal(["音を鳴らせない: COMException 0x88890004"], _log);
        Assert.Equal(1, device.Disposed);
        Assert.Equal(stage == "open" ? 0 : 1, output.Disposed);
    });

    /// <summary>再生デバイスが 1 つも無い PC(どこへも書かない)。</summary>
    private sealed class NoAudio : IAudioDevice
    {
        public AudioSnapshot Read() => AudioSnapshot.None;

        public void SetMaster(float? volume, bool? muted)
        {
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
        }
    }

    [Fact]
    public Task SoundBoard_から何本ものスレッドで鳴らして止めても_全部片付く() => Within(() =>
    {
        var player = new QuietPlayer();
        var board = new SoundBoard(player, new NoAudio());
        var paths = new[] { Tone("a.wav", 0.05), Tone("b.wav", 0.4) };
        var threads = Enumerable.Range(0, 4).Select(t => new Thread(() =>
        {
            for (var i = 0; i < 40; i++)
            {
                var action = new SoundAction { Path = paths[i % 2], Mode = SoundAction.Modes[(i + t) % 4] };
                Assert.Null(board.Press($"b{i % 3}", action));
                _ = board.LeftOf($"b{i % 3}");
                if (i % 10 == 9)
                {
                    board.StopAll();
                }
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        board.StopAll();
        Assert.True(SpinWait.SpinUntil(() => player.Outputs.All(o => o.Disposed == 1), Patience)); // 自分で終わった物は、別のスレッドで片付いている途中のことがある
        Assert.All(player.Outputs, o => Assert.Null(o.Failure));
        Assert.All(Enumerable.Range(0, 3), i => Assert.Null(board.LeftOf($"b{i}")));
    });

    // ---- 道具 ----

    // 復号の部品(Media Foundation)が返って来なくなっても、試験のプロセスごと止めない
    private static Task Within(Action test) => Task.Factory.StartNew(test, TaskCreationOptions.LongRunning).WaitAsync(Limit);

    private string At(string name) => Path.Combine(_dir, name);

    /// <summary>高さ 0.5 の、だんだん高くなる音(場所がずれたら標本が合わない)。形は拡張子で選ぶ。</summary>
    private string Tone(string name, double seconds = 0.3)
    {
        var path = At(name);
        var tone = new SignalGenerator(44100, 2) { Type = SignalGeneratorType.Sweep, Frequency = 200, FrequencyEnd = 2000, SweepLengthSecs = 2, Gain = 0.5 }.Take(TimeSpan.FromSeconds(seconds)).ToWaveProvider16();
        switch (Path.GetExtension(name))
        {
            case ".mp3":
                MediaFoundationEncoder.EncodeToMp3(tone, path);
                break;
            case ".m4a":
                MediaFoundationEncoder.EncodeToAac(tone, path);
                break;
            case ".flac":
                MediaFoundationEncoder.EncodeToFlac(tone, path);
                break;
            default:
                WaveFileWriter.CreateWaveFile(path, tone);
                break;
        }

        return path;
    }

    private string Adts(string name, params (string Frame, int Count)[] parts)
    {
        File.WriteAllBytes(At(name), [.. parts.SelectMany(p => Enumerable.Repeat(Convert.FromHexString(p.Frame), p.Count)).SelectMany(b => b)]);
        return At(name);
    }

    private static SoundSource Open(string path, float gain = 1f, bool loop = false) => SoundSource.Open(path, gain, loop) ?? throw new InvalidOperationException("音のファイルと見なされなかった");

    private static List<float> ReadToEnd(SoundSource source)
    {
        var all = new List<float>();
        var buffer = new float[8820];
        for (int n; (n = source.Read(buffer)) > 0;)
        {
            all.AddRange(buffer.AsSpan(0, n));
        }

        return all;
    }

    private static bool IsHeld(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    // 本物。復号の部品に届く前に断る物だけを渡す(通る物を渡すと、本当に鳴る)
    private ISoundVoice? PlayForReal(string path) => new SoundPlayer(_log.Add).Play(new(path, 0.01f, false, null), Fail);

    // 止める側が片付けを待つ上限は長くする(3 秒のままだと、混んだ PC では正しくても落ちる)
    private ISoundVoice? Start(SoundRequest request, FakeOutput output, Action ended, TimeSpan? patience = null) => SoundVoice.Start(request, ended, (_, opened) =>
    {
        opened.Push(output);
        return output;
    }, _log.Add, patience ?? Patience);

    // 呼ばれてはいけない知らせ(別のスレッドで投げるので、呼ばれたら試験のプロセスごと落ちる)
    private static void Fail() => throw new InvalidOperationException("鳴っていない・止めた音の終わりを知らせた");

    private sealed class FakeDevice : IDisposable
    {
        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    private sealed class QuietPlayer : ISoundPlayer
    {
        private readonly List<FakeOutput> _outputs = [];

        public IReadOnlyList<FakeOutput> Outputs
        {
            get
            {
                lock (_outputs)
                {
                    return [.. _outputs];
                }
            }
        }

        public ISoundVoice? Play(SoundRequest request, Action ended) => SoundVoice.Start(request, ended, (_, opened) =>
        {
            var output = new FakeOutput();
            lock (_outputs)
            {
                _outputs.Add(output);
            }

            opened.Push(output);
            return output;
        }, null);
    }

    /// <summary>
    /// 音を出さない出力の部品。本物(NAudio 3.3.0 の WasapiPlayer)を読んだとおりの約束で動く: 自分のスレッドで標本を読み、先に Stopped になってから、そのスレッドで PlaybackStopped を出す。
    /// Stop がスレッドの終わりを待つのは、まだ鳴っている時だけ(同時に来た 2 つ目は待たずに返る)。
    /// </summary>
    private sealed class FakeOutput : IWavePlayer
    {
        private IWaveProvider? _source;
        private Thread? _thread;
        private volatile PlaybackState _state;
        private int _disposed;

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        /// <summary>止めると言われてから、スレッドが終わるまで(ms)。その間にもう 1 回読む。</summary>
        public int Linger { get; init; }

        public Exception? Broken { get; init; }

        /// <summary>読み取りが返って来なくなったまね。これが立つまで、鳴らしているスレッドは止まれない。</summary>
        public ManualResetEventSlim? Stuck { get; init; }

        public (string Stage, Exception Failure) FailAt { get; init; }

        public Action? OnDispose { get; init; }

        public ManualResetEventSlim Started { get; } = new();

        public int ThreadId { get; private set; }

        public long Samples { get; private set; }

        /// <summary>鳴らしているスレッドで出た例外。</summary>
        public Exception? Failure { get; private set; }

        public int Disposed => Volatile.Read(ref _disposed);

        public PlaybackState PlaybackState => _state;

        public WaveFormat OutputWaveFormat => _source!.WaveFormat;

        // 本物ではアプリの音量(音量ミキサーに出る)。この音の大きさのために触ってはいけない
        public float Volume
        {
            get => throw new Xunit.Sdk.XunitException("アプリの音量を読んだ");
            set => throw new Xunit.Sdk.XunitException("アプリの音量を変えた");
        }

        public void Check(string stage)
        {
            if (FailAt.Stage == stage)
            {
                throw FailAt.Failure;
            }
        }

        public void Init(IWaveProvider waveProvider)
        {
            Check("init");
            _source = waveProvider;
        }

        public void Play()
        {
            Check("play");
            _state = PlaybackState.Playing;
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
        }

        public void Pause() => throw new NotSupportedException();

        public void Stop()
        {
            if (_state != PlaybackState.Stopped)
            {
                _state = PlaybackState.Stopped;
                _thread?.Join();
            }
        }

        public void Dispose()
        {
            Stop();
            OnDispose?.Invoke();
            Interlocked.Increment(ref _disposed);
        }

        public void RaiseStopped() => PlaybackStopped?.Invoke(this, new StoppedEventArgs(Failure));

        private void Run()
        {
            ThreadId = Environment.CurrentManagedThreadId;
            try
            {
                var buffer = new byte[OutputWaveFormat.AverageBytesPerSecond / 5];
                while (_state == PlaybackState.Playing && _source!.Read(buffer) is > 0 and var n)
                {
                    Samples += n / sizeof(float);
                    Started.Set();
                    Stuck?.Wait();
                    if (Broken is { } broken)
                    {
                        throw broken;
                    }
                }

                if (Linger > 0)
                {
                    Thread.Sleep(Linger);
                    _ = _source!.Read(buffer);
                }
            }
            catch (Exception e) when (e is COMException or InvalidDataException or InvalidOperationException or NullReferenceException)
            {
                Failure = e;
            }

            _state = PlaybackState.Stopped;
            RaiseStopped();
        }
    }
}
