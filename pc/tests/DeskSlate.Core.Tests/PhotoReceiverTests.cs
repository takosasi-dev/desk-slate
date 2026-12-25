// PhotoReceiver(仕様書 FR-25・D-15・§10・AC-30)を一時フォルダで確かめる: 組み立て・SHA-256・JPEG の印・上限・順・.part の後始末・名前の重なり。
// クリップボードは偽(本物に書かない)。
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace DeskSlate.Core.Tests;

public sealed class PhotoReceiverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Directory.CreateTempSubdirectory("deskslate-photo-").FullName, "photos"); // まだ無い(作られる)
    private readonly FixedClock _clock = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly List<string> _log = [];
    private readonly List<string> _saved = [];
    private Settings _settings;

    public PhotoReceiverTests() => _settings = new Settings { PhotoDir = _dir };

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_dir)!, recursive: true);

    private PhotoReceiver Receiver() => new(() => _settings, _clipboard, _clock, _log.Add, _saved.Add);

    private string Stem => "DeskSlate_" + _clock.UtcNow.ToLocalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

    private static byte[] Jpeg(int length)
    {
        var b = new byte[length];
        new Random(length).NextBytes(b);
        b[0] = 0xFF;
        b[1] = 0xD8;
        b[2] = 0xFF;
        return b;
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static byte[] Chunk(uint id, uint offset, ReadOnlySpan<byte> data)
    {
        var p = new byte[8 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(p, id);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(4), offset);
        data.CopyTo(p.AsSpan(8));
        return p;
    }

    /// <summary>Begin・かたまり(256 KiB ごと)・End を順に通す。</summary>
    private static PhotoResultMsg Send(PhotoReceiver r, uint id, byte[] photo, string? sha = null)
    {
        Assert.Null(r.Begin(new PhotoBeginMsg(id, photo.Length, sha ?? Sha(photo))));
        for (var off = 0; off < photo.Length; off += PhotoReceiver.MaxChunk)
        {
            r.Chunk(Chunk(id, (uint)off, photo.AsSpan(off, Math.Min(PhotoReceiver.MaxChunk, photo.Length - off))));
        }

        return r.End(new PhotoEndMsg(id));
    }

    private string[] Files() => Directory.Exists(_dir) ? [.. Directory.GetFiles(_dir).Select(Path.GetFileName).Order()!] : [];

    [Fact]
    public void AC30_順に届いたかたまりから元のバイト列を作り_SHA256_が合えば保存する()
    {
        var photo = Jpeg(600_000); // 3 かたまり
        using var r = Receiver();
        var result = Send(r, 1, photo);

        Assert.Equal(new PhotoResultMsg(1, true, FileName: Stem + ".jpg"), result);
        Assert.Equal([Stem + ".jpg"], Files()); // .part は残らない
        Assert.Equal(photo, File.ReadAllBytes(Path.Combine(_dir, Stem + ".jpg")));
        Assert.Equal([Stem + ".jpg"], _saved);
        Assert.Empty(_clipboard.Images);
    }

    [Fact]
    public void 保存した後に読み直せなくても例外にせず_保存できたと返す()
    {
        // 保存した直後にウイルス対策などがファイルを取り上げたまね(PhotoToClipboard の読み直しの前に設定を読む所で消す)
        var receiver = new PhotoReceiver(() =>
        {
            foreach (var f in Files().Where(f => f.EndsWith(".jpg", StringComparison.Ordinal)))
            {
                File.Delete(Path.Combine(_dir, f));
            }

            return _settings with { PhotoToClipboard = true };
        }, _clipboard, _clock, _log.Add, _saved.Add);
        using (receiver)
        {
            Assert.True(Send(receiver, 1, Jpeg(10)).Ok);
        }

        Assert.Empty(_clipboard.Images);
        Assert.Contains("photo クリップボードに入れられなかった(保存はできた)", _log);
    }

    [Fact]
    public void 名前が重なれば__2_から()
    {
        using var r = Receiver();
        Send(r, 1, Jpeg(10));
        Send(r, 2, Jpeg(11));
        var third = Send(r, 3, Jpeg(12));

        Assert.Equal(Stem + "_3.jpg", third.FileName);
        Assert.Equal(new[] { Stem + ".jpg", Stem + "_2.jpg", Stem + "_3.jpg" }.Order(), Files());
    }

    [Fact]
    public void photoToClipboard_なら保存の後に画像として入れる()
    {
        _settings = _settings with { PhotoToClipboard = true };
        var photo = Jpeg(100);
        using var r = Receiver();
        Send(r, 1, photo);

        Assert.Equal(photo, Assert.Single(_clipboard.Images));
    }

    [Fact]
    public void AC30_SHA256_が合わなければ_hash_mismatch_で_part_を消す()
    {
        using var r = Receiver();
        var result = Send(r, 4, Jpeg(1000), sha: new string('0', 64));

        Assert.Equal(new PhotoResultMsg(4, false, Reasons.HashMismatch), result);
        Assert.Empty(Files());
        Assert.Empty(_saved);
    }

    [Fact]
    public void AC30_20_MiB_を超えると名乗る物は_too_large()
    {
        using var r = Receiver();

        Assert.Equal(new PhotoResultMsg(5, false, Reasons.TooLarge), r.Begin(new PhotoBeginMsg(5, (20 * 1024 * 1024) + 1, new string('0', 64))));
        Assert.Empty(Files());
        Assert.Null(r.Begin(new PhotoBeginMsg(6, 20 * 1024 * 1024, new string('0', 64)))); // ちょうどは受ける
    }

    [Fact]
    public void AC30_JPEG_でない中身は_not_jpeg()
    {
        var png = Jpeg(100);
        png[0] = 0x89;
        using var r = Receiver();

        Assert.Equal(new PhotoResultMsg(6, false, Reasons.NotJpeg), Send(r, 6, png));
        Assert.Empty(Files());
    }

    [Fact]
    public void 順の飛んだかたまり_大きすぎるかたまり_足りない長さは_hash_mismatch()
    {
        var photo = Jpeg(300);
        using var r = Receiver();

        r.Begin(new PhotoBeginMsg(7, photo.Length, Sha(photo)));
        r.Chunk(Chunk(7, 100, photo.AsSpan(100)));
        r.Chunk(Chunk(7, 0, photo.AsSpan(0, 100)));
        Assert.Equal(Reasons.HashMismatch, r.End(new PhotoEndMsg(7)).Reason);

        r.Begin(new PhotoBeginMsg(8, PhotoReceiver.MaxChunk + 1, new string('0', 64)));
        r.Chunk(Chunk(8, 0, new byte[PhotoReceiver.MaxChunk + 1]));
        Assert.Equal(Reasons.HashMismatch, r.End(new PhotoEndMsg(8)).Reason);

        r.Begin(new PhotoBeginMsg(9, photo.Length, Sha(photo)));
        r.Chunk(Chunk(9, 0, photo.AsSpan(0, 200)));
        Assert.Equal(Reasons.HashMismatch, r.End(new PhotoEndMsg(9)).Reason);
        Assert.Empty(Files());
    }

    [Fact]
    public void 知らない_photoId_のかたまりと終わりは捨てる()
    {
        var photo = Jpeg(50);
        using var r = Receiver();
        r.Begin(new PhotoBeginMsg(10, photo.Length, Sha(photo)));
        r.Chunk(Chunk(99, 0, photo));
        r.Chunk([1, 2, 3]);
        Assert.Equal(new PhotoResultMsg(99, false, Reasons.HashMismatch), r.End(new PhotoEndMsg(99)));

        r.Chunk(Chunk(10, 0, photo));
        Assert.True(r.End(new PhotoEndMsg(10)).Ok); // 途中の物は続く
    }

    [Fact]
    public void 切れたら途中の_part_を消し_新しい_Begin_は前の物を捨てる()
    {
        var photo = Jpeg(500);
        using var r = Receiver();
        r.Begin(new PhotoBeginMsg(11, photo.Length, Sha(photo)));
        r.Chunk(Chunk(11, 0, photo.AsSpan(0, 100)));
        Assert.Equal([Stem + ".part"], Files());

        r.Abort();
        Assert.Empty(Files());

        r.Begin(new PhotoBeginMsg(12, photo.Length, Sha(photo)));
        _clock.UtcNow += TimeSpan.FromSeconds(1);
        r.Begin(new PhotoBeginMsg(13, photo.Length, Sha(photo)));
        Assert.Equal([Stem + ".part"], Files()); // 12 の物は消え、13 の物だけ
    }

    [Fact]
    public void 他人の同じ名前の_part_は消さず_write_failed()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Stem + ".part"), "x");
        using var r = Receiver();

        Assert.Equal(Reasons.WriteFailed, r.Begin(new PhotoBeginMsg(14, 10, new string('0', 64)))!.Reason);
        r.Abort();
        Assert.Equal([Stem + ".part"], Files());
    }

    [Fact]
    public void INV11_ログに中身と名前を書かない()
    {
        using var r = Receiver();
        Send(r, 1, Jpeg(100));

        Assert.DoesNotContain(_log, l => l.Contains("DeskSlate_", StringComparison.Ordinal) || l.Contains(_dir, StringComparison.Ordinal));
        Assert.Contains("photo saved bytes=100", _log);
    }
}
