// クリップボードに書く本物(FR-24・FR-25): 文字は CF_UNICODETEXT、写真は JPEG を System.Drawing で読んで CF_DIB(24 ビット)にして入れる。
// 書くのは使い捨ての STA のスレッドで、持ち主は見えない message-only の窓(OpenClipboard(NULL) では SetClipboardData が失敗しうると資料にある)。
// 読むのは文字だけ(GetText。端末が求め、allowClipboardRead の時だけ DeskHub が呼ぶ。2026-11-29)。
// 変換(純粋な部分)はスレッドの外で済ませ、失敗は偽。中身はログに書かない(INV-11)。
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DeskSlate.Core;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform;

public sealed class WindowsClipboard : IClipboard
{
    private const int BitmapFileHeaderSize = 14;

    public bool SetText(string text) => Write(ClipboardUnicodeText, TextBytes(text));

    public bool SetImage(byte[] jpeg) => JpegToDib(jpeg) is { } dib && Write(ClipboardDib, dib);

    /// <summary>CF_UNICODETEXT の文。文が無ければ ""、開けない・読めないなら null。書き換えない。</summary>
    public string? GetText()
    {
        string? text = null;
        var thread = new Thread(() => text = ReadTextOnThisThread()) { IsBackground = true, Name = "DeskSlate.Clipboard" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return text;
    }

    private static string? ReadTextOnThisThread()
    {
        if (!Open(IntPtr.Zero))
        {
            return null;
        }

        try
        {
            if (!IsClipboardFormatAvailable(ClipboardUnicodeText))
            {
                return "";
            }

            var memory = GetClipboardData(ClipboardUnicodeText);
            var locked = memory == IntPtr.Zero ? IntPtr.Zero : GlobalLock(memory);
            if (locked == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                // 終端の 0 を信じず、確保の大きさの中だけ読む
                var chars = (int)Math.Min((ulong)GlobalSize(memory) / 2, int.MaxValue);
                var text = Marshal.PtrToStringUni(locked, chars);
                var end = text.IndexOf('\0', StringComparison.Ordinal);
                return end >= 0 ? text[..end] : text;
            }
            finally
            {
                GlobalUnlock(memory);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>CF_UNICODETEXT の中身: UTF-16 LE と終端の 0。</summary>
    internal static byte[] TextBytes(string text) => Encoding.Unicode.GetBytes(text + '\0');

    /// <summary>
    /// JPEG を CF_DIB の中身(BITMAPINFOHEADER と下から上の 24 ビットの画素)にする。読めなければ null。
    /// BMP で保存して先頭の BITMAPFILEHEADER(14 バイト)を落とす。EXIF の向きは見ない(端末が回してから送る前提)。
    /// </summary>
    internal static byte[]? JpegToDib(byte[] jpeg)
    {
        try
        {
            using var input = new MemoryStream(jpeg, writable: false);
            using var source = new Bitmap(input);
            using var rgb = source.Clone(new Rectangle(0, 0, source.Width, source.Height), PixelFormat.Format24bppRgb);
            using var bmp = new MemoryStream();
            rgb.Save(bmp, ImageFormat.Bmp);
            return bmp.ToArray()[BitmapFileHeaderSize..];
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException)
        {
            // GDI+ は読めない画像に ArgumentException、変換の失敗に OutOfMemoryException を投げることがある
            return null;
        }
    }

    private static bool Write(uint format, byte[] data)
    {
        var ok = false;
        var thread = new Thread(() => ok = WriteOnThisThread(format, data)) { IsBackground = true, Name = "DeskSlate.Clipboard" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return ok;
    }

    private static bool WriteOnThisThread(uint format, byte[] data)
    {
        var owner = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (owner == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!Open(owner))
            {
                return false;
            }

            try
            {
                return EmptyClipboard() && Put(format, data);
            }
            finally
            {
                CloseClipboard();
            }
        }
        finally
        {
            DestroyWindow(owner);
        }
    }

    /// <summary>ほかのアプリが開いている間は失敗するので、20 ms おきに 10 回まで試す。</summary>
    private static bool Open(IntPtr owner)
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(owner))
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return false;
    }

    private static bool Put(uint format, byte[] data)
    {
        var memory = GlobalAlloc(GlobalMoveable, (UIntPtr)data.Length);
        if (memory == IntPtr.Zero)
        {
            return false;
        }

        var locked = GlobalLock(memory);
        if (locked != IntPtr.Zero)
        {
            Marshal.Copy(data, 0, locked, data.Length);
            GlobalUnlock(memory);
            if (SetClipboardData(format, memory) != IntPtr.Zero)
            {
                return true; // 成功したらメモリの持ち主はシステム。解放しない
            }
        }

        GlobalFree(memory);
        return false;
    }
}
