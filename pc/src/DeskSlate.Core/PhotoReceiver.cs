// 写真のかたまりを受けて保存する(仕様書 FR-25・D-15・INV-11・INV-16・§10・AC-30)。<名前>.part に書き、全部そろって SHA-256 が合ったら名前を変える。
// 保存先は photoDir(空なら利用者のピクチャの下の DeskSlate)、名前は DeskSlate_<yyyyMMdd_HHmmss>.jpg(重なれば _2 から)。自分で作った .part だけを消す。
// かたまりの形の崩れ(順の飛び・大きすぎ・名乗った長さを超える)は、その写真を壊れた扱いにして End で hash_mismatch を返す(仮決め)。
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace DeskSlate.Core;

public sealed class PhotoReceiver : IDisposable
{
    public const long MaxBytes = 20L * 1024 * 1024;
    public const int MaxChunk = 256 * 1024;

    private readonly Func<Settings> _settings;
    private readonly IClipboard _clipboard;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Action<string>? _saved;
    private readonly Lock _lock = new();
    private Upload? _up;

    /// <param name="saved">保存できたときにファイル名を渡す(PC 側の通知。画面設計書 §5)。</param>
    public PhotoReceiver(Func<Settings> settings, IClipboard clipboard, IClock clock, Action<string> log, Action<string>? saved = null)
    {
        _settings = settings;
        _clipboard = clipboard;
        _clock = clock;
        _log = log;
        _saved = saved;
    }

    /// <summary>PhotoBegin。受け付けたら null、断ったら PhotoResult(too_large・write_failed)。前の途中の物があれば捨てる。</summary>
    public PhotoResultMsg? Begin(PhotoBeginMsg begin)
    {
        lock (_lock)
        {
            AbortLocked();
            if (begin.Bytes is <= 0 or > MaxBytes)
            {
                _log($"photo too_large bytes={begin.Bytes.ToString(CultureInfo.InvariantCulture)}");
                return new(begin.PhotoId, false, Reasons.TooLarge);
            }

            var dir = Dir(_settings());
            var stem = "DeskSlate_" + _clock.UtcNow.ToLocalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var part = Path.Combine(dir, stem + ".part");
            try
            {
                Directory.CreateDirectory(dir);
                // CreateNew: 誰かの同じ名前のファイルを上書きしない(自分で作った .part だけを消すため)
                var stream = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                _up = new Upload(begin.PhotoId, begin.Bytes, begin.Sha256, dir, stem, part, stream);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _log($"photo write_failed {ex.GetType().Name}");
                return new(begin.PhotoId, false, Reasons.WriteFailed);
            }
        }
    }

    /// <summary>PhotoChunk のバイナリ([photoId u32][offset u32][data])。形の合わない物と、知らない photoId は捨てる。</summary>
    public void Chunk(ReadOnlySpan<byte> payload)
    {
        lock (_lock)
        {
            if (payload.Length < 8 || _up is not { } up || BinaryPrimitives.ReadUInt32BigEndian(payload) != up.PhotoId)
            {
                _log("photo 知らない、または形の合わないかたまりを捨てた");
                return;
            }

            if (up.Broken || up.WriteFailed)
            {
                return;
            }

            var offset = BinaryPrimitives.ReadUInt32BigEndian(payload[4..]);
            var data = payload[8..];
            if (data.Length is 0 or > MaxChunk || offset != up.Received || up.Received + data.Length > up.Bytes)
            {
                _log("photo かたまりの順か大きさが合わない");
                up.Broken = true;
                return;
            }

            if (up.Received == 0)
            {
                up.Head = data[..Math.Min(3, data.Length)].ToArray();
            }

            try
            {
                up.Stream.Write(data);
                up.Hash.AppendData(data);
                up.Received += data.Length;
            }
            catch (IOException ex)
            {
                _log($"photo write_failed {ex.GetType().Name}");
                up.WriteFailed = true;
            }
        }
    }

    /// <summary>PhotoEnd。長さと SHA-256 と JPEG の印(FF D8 FF)を見て保存し、結果を返す(not_jpeg・hash_mismatch・write_failed)。</summary>
    public PhotoResultMsg End(PhotoEndMsg end)
    {
        string? saved = null;
        PhotoResultMsg result;
        lock (_lock)
        {
            if (_up is not { } up || up.PhotoId != end.PhotoId)
            {
                _log("photo 始まっていない写真の終わりを受けた");
                return new(end.PhotoId, false, Reasons.HashMismatch);
            }

            _up = null;
            var digest = Convert.ToHexStringLower(up.Hash.GetHashAndReset());
            var reason = Close(up);
            if (reason is null && (up.Broken || up.Received != up.Bytes || !digest.Equals(up.Sha256, StringComparison.Ordinal)))
            {
                reason = Reasons.HashMismatch;
            }

            if (reason is null && up.Head is not [0xFF, 0xD8, 0xFF])
            {
                reason = Reasons.NotJpeg;
            }

            if (reason is null)
            {
                saved = Rename(up);
                reason = saved is null ? Reasons.WriteFailed : null;
            }

            if (reason is not null)
            {
                Delete(up.Part);
                _log($"photo {reason}");
                return new(end.PhotoId, false, reason);
            }

            var name = Path.GetFileName(saved)!;
            if (_settings().PhotoToClipboard && !ToClipboard(saved!))
            {
                _log("photo クリップボードに入れられなかった(保存はできた)");
            }

            _log($"photo saved bytes={up.Bytes.ToString(CultureInfo.InvariantCulture)}");
            result = new(end.PhotoId, true, FileName: name);
        }

        _saved?.Invoke(result.FileName!);
        return result;
    }

    // 保存した直後は、ウイルス対策などが開いていて読めないことがある。保存はできているので、失敗にも切断にもしない
    private bool ToClipboard(string saved)
    {
        try
        {
            return _clipboard.SetImage(File.ReadAllBytes(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>接続が切れた: 途中の .part を閉じて消す。</summary>
    public void Abort()
    {
        lock (_lock)
        {
            AbortLocked();
        }
    }

    public void Dispose() => Abort();

    /// <summary>photoDir。空なら利用者のピクチャの下の DeskSlate。</summary>
    public static string Dir(Settings s) =>
        s.PhotoDir.Length > 0 ? s.PhotoDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DeskSlate");

    private void AbortLocked()
    {
        if (_up is not { } up)
        {
            return;
        }

        _up = null;
        Close(up);
        Delete(up.Part);
        _log("photo 途中の写真を捨てた");
    }

    /// <summary>閉じる。書けなかったら write_failed。</summary>
    private static string? Close(Upload up)
    {
        try
        {
            up.Stream.Dispose();
        }
        catch (IOException)
        {
            up.WriteFailed = true;
        }

        up.Hash.Dispose();
        return up.WriteFailed ? Reasons.WriteFailed : null;
    }

    /// <summary>.part を DeskSlate_<日時>.jpg(重なれば _2 から)にする。できなければ null。</summary>
    private string? Rename(Upload up)
    {
        for (var n = 1; n < 1000; n++)
        {
            var dest = Path.Combine(up.Dir, up.Stem + (n == 1 ? "" : "_" + n.ToString(CultureInfo.InvariantCulture)) + ".jpg");
            if (File.Exists(dest))
            {
                continue;
            }

            try
            {
                File.Move(up.Part, dest, overwrite: false);
                return dest;
            }
            catch (IOException) when (File.Exists(dest))
            {
                // 間に同じ名前ができた。次の番号へ
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log($"photo write_failed {ex.GetType().Name}");
                return null;
            }
        }

        return null;
    }

    private void Delete(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"photo .part を消せない: {ex.GetType().Name}");
        }
    }

    private sealed class Upload(uint photoId, long bytes, string sha256, string dir, string stem, string part, FileStream stream)
    {
        public uint PhotoId { get; } = photoId;
        public long Bytes { get; } = bytes;
        public string Sha256 { get; } = sha256;
        public string Dir { get; } = dir;
        public string Stem { get; } = stem;
        public string Part { get; } = part;
        public FileStream Stream { get; } = stream;
        public IncrementalHash Hash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Received { get; set; }
        public byte[] Head { get; set; } = [];
        public bool Broken { get; set; }
        public bool WriteFailed { get; set; }
    }
}
