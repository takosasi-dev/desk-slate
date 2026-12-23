// 選んだ画像のファイルを、ボタンに出す小さな PNG に直す(読むのは WIC: png・jpg・gif・bmp・webp・ico など、Windows が読める物)。
// 透けのある絵(ロゴ)は全体が入るように、透けの無い絵(写真)は真ん中を四角に切って角を丸める。細長い絵は切らない。
// 送れる大きさ(64 KiB)に収まるまで、一辺を 192 → 144 → 96 と下げる(96 なら必ず収まる)。
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App;

internal static class PictureFile
{
    /// <summary>ファイルの上限。超えた物は開かない。</summary>
    public const long MaxBytes = 32 * 1024 * 1024;

    /// <summary>画素の数の上限。超えた物は開かない(メモリを食い尽くさない)。</summary>
    public const long MaxPixels = 64_000_000;

    /// <summary>ファイルを選ぶ窓で見せる拡張子。</summary>
    public static readonly IReadOnlyList<string> Extensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico", ".tif", ".tiff"];

    /// <summary>ボタンに出せる PNG。画像でない・壊れている・大きすぎる・読めないファイルは null。</summary>
    public static byte[]? Load(string path)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= MaxBytes })
            {
                return null;
            }

            using var file = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var frame = decoder.Frames.MaxBy(f => (long)f.PixelWidth * f.PixelHeight); // ico は大きさ違いが並ぶ
            return frame is null || (long)frame.PixelWidth * frame.PixelHeight > MaxPixels ? null : ToPng(Upright(frame));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException
            or OverflowException or OutOfMemoryException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // スマホの写真は、横のまま保存して向きだけ書いてあることがある
    private static BitmapSource Upright(BitmapFrame frame)
    {
        ushort? way = null;
        try
        {
            way = (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") as ushort?;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or IOException)
        {
            // 向きの書けない種類の画像
        }

        var angle = way switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        return angle == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(angle));
    }

    internal static byte[] ToPng(BitmapSource picture)
    {
        double w = picture.PixelWidth, h = picture.PixelHeight;
        var photo = Math.Max(w, h) <= 2 * Math.Min(w, h) && IsOpaque(Draw(picture, 32, new Rect(0, 0, 32, 32), round: 0));
        byte[] png = [];
        foreach (var side in new[] { 192, 144, 96 })
        {
            var scale = side / (photo ? Math.Min(w, h) : Math.Max(w, h));
            var place = new Rect((side - (w * scale)) / 2, (side - (h * scale)) / 2, w * scale, h * scale);
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Draw(picture, side, place, photo ? side * 0.14 : 0)));
            encoder.Save(stream);
            png = stream.ToArray();
            if (png.Length <= DeskHub.MaxButtonArtBytes)
            {
                break;
            }
        }

        return png;
    }

    /// <summary>一辺 side の四角の place に描く(はみ出しは切る)。round は角の丸み。</summary>
    private static RenderTargetBitmap Draw(BitmapSource picture, int side, Rect place, double round)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, side, side), round, round));
            dc.DrawImage(picture, place);
        }

        var target = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    // どこも透けていないか
    private static bool IsOpaque(BitmapSource small)
    {
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        return pixels.Where((_, i) => i % 4 == 3).All(alpha => alpha > 250);
    }
}
