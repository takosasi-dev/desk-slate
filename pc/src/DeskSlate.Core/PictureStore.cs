// ボタンに出す自分の画像(2026-12-22)。記号の値は「img:<印>」で、中身は icons\<印>.png に置く。印は PNG の SHA-256 の先頭 16 桁。
// 画像を小さな PNG に直すのは画面の仕事で、ここは受けてよい PNG か(バイト数と一辺)を見て、しまって、中身と印を突き合わせて読む。
// 使わなくなった画像は消さない(「元に戻す」と設定の控えが指していることがある。1 枚 64 KiB まで)。
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DeskSlate.Core;

public sealed class PictureStore(string folder)
{
    /// <summary>一辺の上限(端末が受ける絵の上限と同じ)。</summary>
    public const int MaxSide = 256;

    private readonly ConcurrentDictionary<string, byte[]> _read = new();

    /// <summary>絵の印: PNG の SHA-256 の先頭 16 桁(小文字の 16 進)。</summary>
    public static string MarkOf(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png))[..16];

    /// <summary>端末へ送ってよい PNG か。開く前に画素の数を見る(小さなファイルに巨大な絵を詰めた物を、PC でも端末でも開かない)。</summary>
    public static bool IsUsable(ReadOnlySpan<byte> png) =>
        png.Length is > 24 and <= DeskHub.MaxButtonArtBytes
        && png.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) && png[12..16].SequenceEqual("IHDR"u8)
        && BinaryPrimitives.ReadUInt32BigEndian(png[16..]) is > 0 and <= MaxSide && BinaryPrimitives.ReadUInt32BigEndian(png[20..]) is > 0 and <= MaxSide;

    /// <summary>しまって、記号の値(img:&lt;印&gt;)を返す。送れない PNG は ArgumentException、書けなければファイルの例外。</summary>
    public string Save(byte[] png)
    {
        if (!IsUsable(png))
        {
            throw new ArgumentException("ボタンに出せない PNG です", nameof(png));
        }

        var mark = MarkOf(png);
        if (Read(mark) is null)
        {
            AtomicFile.Write(PathOf(mark), png);
            _read[mark] = png;
        }

        return PanelLimits.PicturePrefix + mark;
    }

    /// <summary>印の PNG。無い・読めない・中身が印と違う物は null(記号なしで出す)。</summary>
    public byte[]? Read(string mark)
    {
        if (_read.TryGetValue(mark, out var known))
        {
            return known;
        }

        if (PanelLimits.PictureOf(PanelLimits.PicturePrefix + mark) is null)
        {
            return null;
        }

        try
        {
            var file = new FileInfo(PathOf(mark));
            if (!file.Exists || file.Length > DeskHub.MaxButtonArtBytes || File.ReadAllBytes(file.FullName) is not { } png || !IsUsable(png) || MarkOf(png) != mark)
            {
                return null;
            }

            return _read.GetOrAdd(mark, png);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string PathOf(string mark) => Path.Combine(folder, mark + ".png");
}
