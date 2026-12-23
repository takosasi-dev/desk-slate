// 選んだ画像を小さな PNG に直す所(PictureFile)の確かめ: 写真は真ん中を四角く切る、ロゴと細長い絵は全体を入れる、スマホの写真の向き、
// ico の一番大きい絵、64 KiB に収める、読めない物は断る。画像は全部ここで作った物(依頼者のファイルは読まない)。
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckPictures()
    {
        var dir = Directory.CreateTempSubdirectory("deskslate-picture-").FullName;
        try
        {
            string At(string name) => Path.Combine(dir, name);

            // 横長の写真(左 1/4 赤・真ん中 緑・右 1/4 青): 四角に切ると、真ん中と両脇の一部だけが残る
            SavePicture(new PngBitmapEncoder(), At("photo.png"), DrawnPicture(400, 300, dc =>
            {
                dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 40, 300));
                dc.DrawRectangle(Brushes.Lime, null, new Rect(40, 0, 320, 300));
                dc.DrawRectangle(Brushes.Blue, null, new Rect(360, 0, 40, 300));
            }));
            var photo = DecodedPicture(PictureFile.Load(At("photo.png")));
            Check(photo.PixelWidth == 192 && photo.PixelHeight == 192 && PicturePixel(photo, 2, 96) == Colors.Lime && PicturePixel(photo, 189, 96) == Colors.Lime, "画像: 透けの無い絵は、真ん中を四角に切る(両脇の色は残らない)");
            Check(PicturePixel(photo, 1, 1).A == 0 && PicturePixel(photo, 190, 190).A == 0 && PicturePixel(photo, 96, 1).A == 255, "画像: 写真の角は丸い");

            // 透けのあるロゴ: 全体が入り、角はそのまま
            SavePicture(new PngBitmapEncoder(), At("logo.png"), DrawnPicture(300, 200, dc => dc.DrawEllipse(Brushes.Orange, null, new Point(150, 100), 150, 100)));
            var logo = DecodedPicture(PictureFile.Load(At("logo.png")));
            Check(PicturePixel(logo, 96, 10).A == 0 && PicturePixel(logo, 3, 96).A == 255 && PicturePixel(logo, 188, 96).A == 255 && PicturePixel(logo, 96, 40).A == 255, "画像: 透けのある絵は、全体が入る(上下が余る)");

            // 透けの無い細長い絵: 切らない
            SavePicture(new JpegBitmapEncoder { QualityLevel = 95 }, At("wide.jpg"), DrawnPicture(900, 200, dc =>
            {
                dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 450, 200));
                dc.DrawRectangle(Brushes.Blue, null, new Rect(450, 0, 450, 200));
            }));
            var wide = DecodedPicture(PictureFile.Load(At("wide.jpg")));
            Check(PicturePixel(wide, 4, 96) is { R: > 200, B: < 60, A: 255 } && PicturePixel(wide, 187, 96) is { B: > 200, R: < 60, A: 255 } && PicturePixel(wide, 96, 20).A == 0, "画像: 細長い絵は、切らずに全体を入れる");

            // スマホの写真: 横のまま保存して「右へ 90 度回して見る」と書いてある(上が赤になるべき物は、左が赤)
            var meta = new BitmapMetadata("jpg");
            meta.SetQuery("System.Photo.Orientation", (ushort)6);
            var sideways = DrawnPicture(300, 300, dc =>
            {
                dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 150, 300));
                dc.DrawRectangle(Brushes.Blue, null, new Rect(150, 0, 150, 300));
            });
            var jpg = new JpegBitmapEncoder { QualityLevel = 95 };
            jpg.Frames.Add(BitmapFrame.Create(sideways, null, meta, null));
            using (var f = File.Create(At("phone.jpg")))
            {
                jpg.Save(f);
            }

            var phone = DecodedPicture(PictureFile.Load(At("phone.jpg")));
            Check(PicturePixel(phone, 96, 20) is { R: > 200, B: < 60 } && PicturePixel(phone, 96, 170) is { B: > 200, R: < 60 }, "画像: 向きの書いてある写真は、起こして使う");

            // ico: 16 と 64 が入っていれば 64 の方(16 は赤、64 は緑)
            File.WriteAllBytes(At("app.ico"), Ico((16, Brushes.Red), (64, Brushes.Lime)));
            var ico = DecodedPicture(PictureFile.Load(At("app.ico")));
            Check(PicturePixel(ico, 96, 96) == Colors.Lime, "画像: ico は一番大きい絵を使う");

            // 縮まらない絵(乱れた点)でも 64 KiB に収まる
            var noise = new byte[400 * 400 * 4];
            new Random(7).NextBytes(noise);
            for (var i = 3; i < noise.Length; i += 4)
            {
                noise[i] = 255;
            }

            SavePicture(new PngBitmapEncoder(), At("noise.png"), BitmapSource.Create(400, 400, 96, 96, PixelFormats.Bgra32, null, noise, 400 * 4));
            var png = PictureFile.Load(At("noise.png"))!;
            Check(png.Length <= DeskHub.MaxButtonArtBytes && DecodedPicture(png).PixelWidth is 144 or 96, $"画像: 64 KiB に収まるまで小さくする({png.Length} バイト、一辺 {DecodedPicture(png).PixelWidth})");
            Check(new[] { "photo.png", "logo.png", "wide.jpg", "phone.jpg", "app.ico", "noise.png" }.All(n => PictureStore.IsUsable(PictureFile.Load(At(n)))), "画像: できた PNG は、どれも端末へ送ってよい形");

            // 断る物
            File.WriteAllText(At("text.png"), "これは画像ではない");
            File.WriteAllBytes(At("cut.png"), File.ReadAllBytes(At("photo.png"))[..40]);
            File.WriteAllBytes(At("empty.png"), []);
            Check(new[] { "text.png", "cut.png", "empty.png", "none.png" }.All(n => PictureFile.Load(At(n)) is null) && PictureFile.Load(dir) is null, "画像: 画像でない・途中で切れた・空・無いファイルとフォルダは、断る(落ちない)");
            using (var big = File.Create(At("big.png")))
            {
                big.SetLength(PictureFile.MaxBytes + 1);
            }

            Check(PictureFile.Load(At("big.png")) is null, "画像: 大きすぎるファイルは開かない");
            using (File.Open(At("photo.png"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Check(PictureFile.Load(At("photo.png")) is null, "画像: ほかのアプリが使っていて読めない時は、断る(落ちない)");
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static RenderTargetBitmap DrawnPicture(int w, int h, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            draw(dc);
        }

        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    private static void SavePicture(BitmapEncoder encoder, string path, BitmapSource picture)
    {
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static byte[] Ico(params (int Side, Brush Color)[] pictures)
    {
        var parts = pictures.Select(p =>
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(DrawnPicture(p.Side, p.Side, dc => dc.DrawRectangle(p.Color, null, new Rect(0, 0, p.Side, p.Side)))));
            using var s = new MemoryStream();
            encoder.Save(s);
            return (p.Side, Png: s.ToArray());
        }).ToList();
        using var ico = new MemoryStream();
        using var w = new BinaryWriter(ico);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)parts.Count);
        var at = 6 + (16 * parts.Count);
        foreach (var (side, png) in parts)
        {
            w.Write([(byte)side, (byte)side, 0, 0, 1, 0, 32, 0]);
            w.Write(png.Length);
            w.Write(at);
            at += png.Length;
        }

        parts.ForEach(p => w.Write(p.Png));
        w.Flush();
        return ico.ToArray();
    }

    private static BitmapSource DecodedPicture(byte[]? png)
    {
        using var s = new MemoryStream(png ?? throw new InvalidOperationException("画像を読めなかった"));
        return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static Color PicturePixel(BitmapSource picture, int x, int y)
    {
        var p = new byte[4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return Color.FromArgb(p[3], p[2], p[1], p[0]);
    }
}
