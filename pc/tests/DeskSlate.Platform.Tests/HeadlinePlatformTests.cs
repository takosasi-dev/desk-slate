// 目玉の 4 機能(2026-11-29)の Platform の本物を、形だけ確かめる: 再生中の曲の口・ジャケットの縮め方・exe のアイコン・クリップボードを読む口・窓を持つアプリの場所。
// 曲の題・窓の題・クリップボードの中身は依頼者の物なので、assert の文にもログにも出さない(真偽だけを見る)。クリップボードは書き換えない。
// 窓を前へ出す口(WindowFocus)は呼ばない(前面を変えてしまう)。
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using DeskSlate.Platform;

namespace DeskSlate.Platform.Tests;

public class HeadlinePlatformTests
{
    [Fact]
    public async Task 再生中の曲の口は塞がずに覚えた値を返し_読めた物は上限の中()
    {
        var np = new WindowsNowPlaying();
        _ = np.Current; // 1 回目は裏で読み始めるだけ
        await Task.Delay(1500);
        var info = np.Current;

        // 中身は見ない。無いか、題と歌手が 200 文字まで・絵は 64 KiB までの JPEG
        var shapeOk = info is null
            || (info.Title.Length is > 0 and <= 200 && info.Artist.Length <= 200
                && (info.Art is null || (info.Art.Length <= ArtShrinker.MaxBytes && info.Art[0] == 0xFF && info.Art[1] == 0xD8))
                && (info.DurationMs is null || info.DurationMs > 0));
        Assert.True(shapeOk);
    }

    private static byte[] Image(int width, int height, ImageFormat format)
    {
        using var bmp = new Bitmap(width, height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 120, 200));
            g.FillEllipse(Brushes.Orange, 0, 0, width / 2, height / 2);
        }

        using var output = new MemoryStream();
        bmp.Save(output, format);
        return output.ToArray();
    }

    [Fact]
    public void ジャケットは長辺_256_以下_64_KiB_以下の_JPEG_に縮め_読めない物は_null()
    {
        var jpeg = ArtShrinker.ToJpeg(Image(1200, 600, ImageFormat.Png))!;
        Assert.True(jpeg.Length <= ArtShrinker.MaxBytes);
        Assert.Equal([0xFF, 0xD8, 0xFF], jpeg[..3]);
        using (var back = new Bitmap(new MemoryStream(jpeg)))
        {
            Assert.Equal((256, 128), (back.Width, back.Height));
        }

        using (var small = new Bitmap(new MemoryStream(ArtShrinker.ToJpeg(Image(40, 30, ImageFormat.Jpeg))!)))
        {
            Assert.Equal((40, 30), (small.Width, small.Height)); // 小さい絵は大きくしない
        }

        Assert.Null(ArtShrinker.ToJpeg([1, 2, 3, 4]));
    }

    [Fact]
    public void exe_のアイコンは_96_四方の_PNG_無い場所とネットワークの場所は_null()
    {
        var icons = new ExeIconSource();
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        var png = icons.PngFor(explorer)!;
        Assert.True(png.Length <= ExeIconSource.MaxBytes);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
        using (var back = new Bitmap(new MemoryStream(png)))
        {
            Assert.Equal((96, 96), (back.Width, back.Height));
        }

        Assert.Same(png, icons.PngFor(explorer.ToUpperInvariant())); // 同じ場所は覚えた物
        Assert.Null(icons.PngFor(Path.Combine(Path.GetTempPath(), "deskslate-missing-" + Guid.NewGuid().ToString("N") + ".exe")));
        Assert.Null(icons.PngFor(@"\\localhost\c$\Windows\explorer.exe"));
        Assert.Null(icons.PngFor(""));
    }

    [Fact]
    public void クリップボードを読む口は例外を出さず_null_か文字を返す()
    {
        // 中身は見ない(依頼者の物)。書き換えない
        var ok = true;
        try
        {
            var text = new WindowsClipboard().GetText();
            ok = text is null || text.Length >= 0;
        }
#pragma warning disable CA1031 // 例外が出たこと自体を失敗にする(例外の文に中身が乗らないよう、型も出さない)
        catch (Exception)
#pragma warning restore CA1031
        {
            ok = false;
        }

        Assert.True(ok);
    }

    [Fact]
    public void 窓を持つアプリは_exe_の場所も持ち_名前と場所が合う()
    {
        // 中身は依頼者の画面しだいなので見ない(空でもよい)。形だけ
        var apps = RunningApps.WindowApps();
        Assert.True(apps.All(a => a.Path is null || (Path.IsPathFullyQualified(a.Path) && Path.GetFileName(a.Path).Equals(a.Exe, StringComparison.OrdinalIgnoreCase))));
    }
}
