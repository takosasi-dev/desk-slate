// アプリのアイコン付きボタン(目玉の 4 機能 §3)の絵: exe のアイコンを 96×96 の PNG にする本物。PrivateExtractIconsW で大きい絵を指定の大きさで取る。
// 取れない(無い・アイコンが無い・ネットワークの場所・64 KiB を超える)なら null。取れた物は場所ごとに覚える(同じ exe を何度も読まない)。
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class ExeIconSource : IIconSource
{
    public const int Size = 96;
    public const int MaxBytes = 64 * 1024;

    private readonly ConcurrentDictionary<string, byte[]?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public byte[]? PngFor(string exePath)
    {
        // ネットワークの場所は読まない(つながらないと長く待つ)。無いファイルは覚えない(後で入れたら出す)
        if (string.IsNullOrEmpty(exePath) || exePath.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(exePath))
        {
            return null;
        }

        return _cache.GetOrAdd(exePath, Extract);
    }

    internal static byte[]? Extract(string exePath)
    {
        var icons = new IntPtr[1];
        var count = Native.PrivateExtractIconsW(exePath, 0, Size, Size, icons, null, 1, 0);
        if (count is 0 or uint.MaxValue || icons[0] == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            using var icon = Icon.FromHandle(icons[0]);
            using var source = icon.ToBitmap();
            using var canvas = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, 0, 0, Size, Size);
            }

            using var png = new MemoryStream();
            canvas.Save(png, ImageFormat.Png);
            return png.Length <= MaxBytes ? png.ToArray() : null;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException)
        {
            return null;
        }
        finally
        {
            Native.DestroyIcon(icons[0]);
        }
    }
}
