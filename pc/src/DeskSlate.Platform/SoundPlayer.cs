// 音のファイルを鳴らす本物(ISoundPlayer。2026-12-24): 復号は Media Foundation、出力は WASAPI の共有モード(どちらも NAudio.Wasapi 3.3.0)。
// SoundSource = 復号・音の大きさ・くり返し・残り(出力を知らないので、試験で読み切れる)、SoundVoice = 鳴り始めから片付けまで、SoundPlayer = 出力の部品を作るだけ(本当に鳴るので試験できない)。
// 復号の部品へは自分で開いたファイルだけを渡す(場所を渡すと URL も開いてしまう。INV-8)。ファイルとデバイスの名前はログに書かない(INV-11)。
using System.IO;
using System.Runtime.InteropServices;
using DeskSlate.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeskSlate.Platform;

/// <summary>音のファイルを鳴らす。作っただけでは、再生デバイスにも Media Foundation にも触らない。</summary>
/// <param name="log">鳴らせなかった時の 1 行(例外の型と番号だけ)。</param>
public sealed class SoundPlayer(Action<string>? log = null) : ISoundPlayer
{
    public ISoundVoice? Play(SoundRequest request, Action ended) => SoundVoice.Start(request, ended, OpenOutput, log);

    // 出力の部品の Volume・SessionVolume・DeviceVolume はアプリとデバイスの音量なので、触らない(大きさは標本に掛けてある)
    private static IWavePlayer OpenOutput(string? deviceId, Stack<IDisposable> opened)
    {
        var builder = new WasapiPlayerBuilder().WithSharedMode();
        WasapiPlayer output;
        if (deviceId is null)
        {
            // 既定のデバイスに付いていく物は、作る口が非同期だけ。続きを、できたと知らせてきたスレッドではなく、このスレッドでするために待つ
            output = builder.WithDefaultDeviceStreamRouting().BuildAsync().GetAwaiter().GetResult();
        }
        else
        {
            using var devices = new MMDeviceEnumerator();
            var device = devices.GetDevice(deviceId); // 無ければ例外。既定へは流さない
            opened.Push(device);
            output = builder.WithDevice(device).Build();
        }

        opened.Push(output);
        return output;
    }
}

/// <summary>鳴っている音 1 つ。終わりの知らせは 1 回だけで、Dispose の後には出さない。</summary>
internal sealed class SoundVoice : ISoundVoice
{
    // 復号の部品が返って来なくなっても(AAC で実際にあった)、止める側(非常停止・アプリの終了・次に押した音のボタン)まで止まらないように、片付けを待つのはここまで
    private static readonly TimeSpan StopPatience = TimeSpan.FromSeconds(3);

    private readonly SoundSource _source;
    private readonly Action<string>? _log;
    private readonly TimeSpan _patience;
    private readonly Stack<IDisposable> _opened = new(); // 放すのは開いた逆の順: 出力 → デバイス → 復号とファイル
    private readonly Lazy<Task> _release; // 何か所から止めても、片付けるのは 1 回(出力の部品は、止めている途中にもう一度止めると、鳴らしているスレッドを待たずに自分を放す)
    private Action? _ended; // 知らせた・止めた後は null
    private volatile bool _over;

    private SoundVoice(SoundSource source, Action ended, Action<string>? log, TimeSpan patience)
    {
        (_source, _ended, _log, _patience) = (source, ended, log, patience);
        _opened.Push(source);
        _release = new(() => Task.Factory.StartNew(Release, TaskCreationOptions.LongRunning));
    }

    public TimeSpan Left => _over ? TimeSpan.Zero : _source.Left; // 錠を取らない(SoundBoard が自分の錠の中で読む)

    /// <summary>開いて鳴らし始める。鳴らせなければ、開いた物を全部放して null。</summary>
    /// <param name="openOutput">出力の部品を作る口。片付ける物は Stack へ積む(途中で失敗しても放せるように、作った端から)。</param>
    /// <param name="patience">止める側が片付けを待つ上限(渡すのは試験だけ。既定は StopPatience)。</param>
    public static SoundVoice? Start(SoundRequest request, Action ended, Func<string?, Stack<IDisposable>, IWavePlayer> openOutput, Action<string>? log, TimeSpan? patience = null)
    {
        SoundVoice? voice = null;
        var playing = false;
        try
        {
            if (SoundSource.Open(request.Path, request.Gain, request.Loop) is not { } source)
            {
                return null;
            }

            voice = new SoundVoice(source, ended, log, patience ?? StopPatience);
            var output = openOutput(request.DeviceId, voice._opened);
            output.PlaybackStopped += voice.OnStopped;
            output.Init(source);
            output.Play();
            playing = true;
            return voice;
        }
        catch (Exception e) when (IsSoundFailure(e))
        {
            log?.Invoke(Line(e));
            return null;
        }
        finally
        {
            if (!playing)
            {
                voice?.Dispose();
            }
        }
    }

    public void Dispose()
    {
        _over = true;
        Interlocked.Exchange(ref _ended, null);
        if (!_release.Value.Wait(_patience))
        {
            _log?.Invoke(Line(new TimeoutException())); // 片付けのスレッドはそのまま待ち、返って来たら放す
        }
    }

    private void Release()
    {
        while (_opened.TryPop(out var part))
        {
            part.Dispose(); // 出力の Dispose は、鳴らしているスレッドの終わりを待ってから返る。復号とファイルを放すのはその後
        }
    }

    // 最後まで鳴った・途中で鳴らせなくなった・止めた。鳴らしているスレッドで呼ばれるので、知らせは別のスレッドへ渡す(受けた側が中で Dispose する)
    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        _over = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (Interlocked.Exchange(ref _ended, null) is not { } ended)
            {
                return;
            }

            if (e.Exception is { } failure)
            {
                _log?.Invoke(Line(failure));
            }

            ended();
        });
    }

    private static string Line(Exception e) => $"音を鳴らせない: {e.GetType().Name} 0x{e.HResult:X8}";

    // 開けない・握られている・壊れている・復号できない形・頭の数字がでたらめ(部品の計算があふれる)・デバイスが無い・Media Foundation の無い Windows(N)
    private static bool IsSoundFailure(Exception e) =>
        e is COMException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
            or NotSupportedException or ArgumentException or ArithmeticException or InvalidCastException or DllNotFoundException;
}

/// <summary>音のファイル 1 つを、出力へ渡す標本にする: 復号・この音の大きさ・くり返し・残り。</summary>
internal sealed class SoundSource : ISampleProvider, IDisposable
{
    private readonly FileStream _file;
    private readonly TimeSpan _length;
    private readonly float _gain;
    private readonly bool _loop;
    private StreamMediaFoundationReader _reader;
    private ReadOnlyMemory<byte> _first; // 開く時に先に読んだ分
    private long _done; // この周で渡した標本の数

    private SoundSource(FileStream file, StreamMediaFoundationReader reader, float gain, bool loop)
    {
        (_file, _reader, _gain, _loop) = (file, reader, gain, loop);
        _length = reader.TotalTime; // 長さは初めの形で数えてあるので、先に控える

        // 低い周波数の AAC は、復号を始めるまで倍の周波数の 2 チャンネルに見え、そのまま出すと 4 倍の速さで鳴る。1 つ読んで本当の形を知り、読んだ分は初めの Read で渡す。
        // 頭へ戻して読み直さない: 復号の途中で戻すと、AAC(ADTS)では Media Foundation の中の待ち合わせが食い違い、返って来ないことがある(実測で数千回に 1 回、PC が混んでいると数十回に 1 回。終わりまで来てから戻すのは、何万回でも返る)
        var first = new byte[reader.WaveFormat.BlockAlign];
        _first = first.AsMemory(0, reader.Read(first));
        WaveFormat = reader.WaveFormat;
    }

    public WaveFormat WaveFormat { get; }

    /// <summary>この周の残り(どのスレッドから読んでもよい)。出力へ渡した分を引くので、耳に届く所より少し先(出力の溜めの分)。FLAC は Windows が長さの秒より下を切り捨てて言うので、1 秒まで早く 0 になる。</summary>
    public TimeSpan Left
    {
        get
        {
            var left = _length - TimeSpan.FromSeconds((double)Volatile.Read(ref _done) / WaveFormat.SampleRate / WaveFormat.Channels);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>鳴らせる場所と中身でなければ null(復号の部品には渡さない)。開けない・復号できない時は例外。</summary>
    public static SoundSource? Open(string path, float gain, bool loop)
    {
        if (PanelRules.CheckSoundFile(path) is not null)
        {
            return null;
        }

        var file = File.OpenRead(path);
        StreamMediaFoundationReader? reader = null;
        SoundSource? source = null;
        try
        {
            Span<byte> head = stackalloc byte[12];
            if (!SoundAction.LooksLikeSound(head[..file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)]))
            {
                return null;
            }

            reader = Decoder(file);
            source = new SoundSource(file, reader, gain, loop);
            return source;
        }
        finally
        {
            if (source is null)
            {
                reader?.Dispose();
                file.Dispose();
            }
        }
    }

    // 名前は拡張子の手がかりだけ(無いと、部品がファイル全体から MP3 の枠を探して、形を決め間違えることがある)。標本は小数でもらう
    private static StreamMediaFoundationReader Decoder(FileStream file)
    {
        file.Position = 0;
        return new(file, new() { SingleReaderObject = true, RequestFloatOutput = true }, originName: "sound" + Path.GetExtension(file.Name));
    }

    public int Read(Span<float> buffer)
    {
        var count = Decode(buffer);
        if (count == 0 && _loop)
        {
            // 頭へ戻る。1 回の Read で戻るのは 1 回だけ(標本が 2 つしか無いような物で、埋まるまで何千回も戻り続けて、止める側を待たせない)
            _reader.Position = 0;
            Volatile.Write(ref _done, 0);
            count = Decode(buffer);
            if (count == 0)
            {
                // Windows が長さを 0 秒と言う物(1 秒より短い FLAC)は、戻しても終わりのまま。この時だけは、復号の部品を作り直す
                _reader.Dispose();
                _reader = Decoder(_file);
                count = Decode(buffer);
            }
        }

        foreach (ref var sample in buffer[..count])
        {
            sample *= _gain;
        }

        Volatile.Write(ref _done, _done + count);
        return count;
    }

    private int Decode(Span<float> buffer)
    {
        var bytes = MemoryMarshal.AsBytes(buffer);
        var kept = Math.Min(_first.Length, bytes.Length);
        _first.Span[..kept].CopyTo(bytes);
        _first = _first[kept..];
        var count = kept + _reader.Read(bytes[kept..]);
        return _reader.WaveFormat.Equals(WaveFormat)
            ? count / sizeof(float)
            : throw new InvalidDataException("途中で標本の形が変わった"); // 形の違う AAC をつないだ物。続けると違う速さで鳴る
    }

    public void Dispose()
    {
        _reader.Dispose(); // ストリームは閉じない
        _file.Dispose();
    }
}
