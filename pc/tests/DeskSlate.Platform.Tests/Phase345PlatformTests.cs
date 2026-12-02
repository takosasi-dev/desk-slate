// Phase 3〜5 の本物(Platform)を、OS に何もさせずに確かめる: 文字・マウスの移動・スクロールの INPUT、クリップボードに渡す中身の作り方、音量の読み取り。
// SendInput を呼ぶ・音量を変える・クリップボードに書くテストは書かない(依頼者の PC の物を触らない)。CoreAudioDevice は Read だけ呼ぶ。
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using DeskSlate.Core;
using DeskSlate.Platform;
using Xunit.Abstractions;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform.Tests;

public class Phase345PlatformTests(ITestOutputHelper output)
{
    [Fact]
    public void 文字は_KEYEVENTF_UNICODE_で_wVk_は_0_wScan_に文字()
    {
        var built = SendInputKeySender.Build([new(InputKind.Unicode, 'A', true), new(InputKind.Unicode, 'A', false)]);
        Assert.All(built, i => Assert.Equal(InputKeyboard, i.type));
        Assert.All(built, i => Assert.Equal((ushort)0, i.U.ki.wVk));
        Assert.All(built, i => Assert.Equal((ushort)'A', i.U.ki.wScan));
        Assert.Equal(new[] { KeyEventUnicode, KeyEventUnicode | KeyEventKeyUp }, built.Select(i => i.U.ki.dwFlags));
    }

    [Fact]
    public void サロゲートの組は_2_単位がそのままの順で入り_拡張キーの印は付かない()
    {
        var text = "\U00020BB7"; // 𠮷(U+20BB7)= D842 DFB7
        Assert.Equal(2, text.Length);
        InputEvent[] events =
        [
            new(InputKind.Unicode, text[0], true), new(InputKind.Unicode, text[0], false),
            new(InputKind.Unicode, text[1], true), new(InputKind.Unicode, text[1], false),
        ];
        var built = SendInputKeySender.Build(events);
        Assert.Equal(new ushort[] { 0xD842, 0xD842, 0xDFB7, 0xDFB7 }, built.Select(i => i.U.ki.wScan));
        Assert.All(built, i => Assert.Equal(0u, i.U.ki.dwFlags & KeyEventExtendedKey));
        Assert.Equal(new[] { 0u, KeyEventKeyUp, 0u, KeyEventKeyUp }, built.Select(i => i.U.ki.dwFlags & KeyEventKeyUp));
    }

    [Fact]
    public void 移動は_MOUSEEVENTF_MOVE_の相対で_量はそのまま()
    {
        var built = SendInputKeySender.Build([new(InputKind.MouseMove, 0, false, 20, -8)]);
        var move = Assert.Single(built);
        Assert.Equal(InputMouse, move.type);
        Assert.Equal((20, -8, 0u, MouseMove), (move.U.mi.dx, move.U.mi.dy, move.U.mi.mouseData, move.U.mi.dwFlags));
    }

    [Fact]
    public void スクロールは縦が_WHEEL_横が_HWHEEL_で_縦が先_負の量も符号のまま()
    {
        var built = SendInputKeySender.Build([new(InputKind.Scroll, 0, false, Dx: -120, Dy: 240)]);
        Assert.Equal(2, built.Length);
        Assert.All(built, i => Assert.Equal(InputMouse, i.type));
        Assert.Equal((MouseWheel, 240u), (built[0].U.mi.dwFlags, built[0].U.mi.mouseData));
        Assert.Equal((MouseHWheel, unchecked((uint)-120)), (built[1].U.mi.dwFlags, built[1].U.mi.mouseData));
        Assert.All(built, i => Assert.Equal((0, 0), (i.U.mi.dx, i.U.mi.dy)));

        var down = Assert.Single(SendInputKeySender.Build([new(InputKind.Scroll, 0, false, Dy: -120)]));
        Assert.Equal((MouseWheel, unchecked((uint)-120)), (down.U.mi.dwFlags, down.U.mi.mouseData));
    }

    [Fact]
    public void スクロールの_0_の方は出さず_両方_0_なら何も出さない_前後の並びは崩れない()
    {
        Assert.Empty(SendInputKeySender.Build([new(InputKind.Scroll, 0, false)]));
        var onlyX = Assert.Single(SendInputKeySender.Build([new(InputKind.Scroll, 0, false, Dx: 40)]));
        Assert.Equal((MouseHWheel, 40u), (onlyX.U.mi.dwFlags, onlyX.U.mi.mouseData));

        var built = SendInputKeySender.Build(
        [
            new(InputKind.MouseButton, 1, true), new(InputKind.Scroll, 0, false), new(InputKind.MouseMove, 0, false, 1, 1),
            new(InputKind.Scroll, 0, false, Dy: 120), new(InputKind.MouseButton, 1, false),
        ]);
        Assert.Equal(new[] { MouseLeftDown, MouseMove, MouseWheel, MouseLeftUp }, built.Select(i => i.U.mi.dwFlags));
    }

    [Fact]
    public void クリップボードの文字は_UTF16_LE_と終端の_0()
    {
        Assert.Equal(new byte[] { 0x34, 0, 0x39, 0, 0x2D, 0, 0xE5, 0x65, 0, 0 }, WindowsClipboard.TextBytes("49-日"));
        Assert.Equal(new byte[] { 0, 0 }, WindowsClipboard.TextBytes(""));
    }

    [Fact]
    public void JPEG_は_BITMAPINFOHEADER_と_24_ビットの画素の_DIB_になる()
    {
        using var image = new Bitmap(3, 2);
        image.SetPixel(0, 0, Color.Red);
        using var jpeg = new MemoryStream();
        image.Save(jpeg, ImageFormat.Jpeg);

        var dib = WindowsClipboard.JpegToDib(jpeg.ToArray());

        Assert.NotNull(dib);
        Assert.Equal(40, BitConverter.ToInt32(dib, 0)); // biSize
        Assert.Equal(3, BitConverter.ToInt32(dib, 4)); // biWidth
        Assert.Equal(2, BitConverter.ToInt32(dib, 8)); // biHeight(正 = 下から上)
        Assert.Equal(24, BitConverter.ToInt16(dib, 14)); // biBitCount
        Assert.Equal(0, BitConverter.ToInt32(dib, 16)); // BI_RGB
        Assert.Equal(40 + (12 * 2), dib.Length); // 1 行 9 バイトを 4 の倍数の 12 に詰める
    }

    [Fact]
    public void JPEG_でない中身は_DIB_にしない()
    {
        Assert.Null(WindowsClipboard.JpegToDib([]));
        Assert.Null(WindowsClipboard.JpegToDib([0xFF, 0xD8, 0xFF, 0x00, 0x01, 0x02]));
        Assert.Null(WindowsClipboard.JpegToDib("not a jpeg"u8.ToArray()));
    }

    [Fact]
    public void 音量は読むだけ_デバイスが無ければ_None_あれば値の範囲と_Id()
    {
        var snapshot = new CoreAudioDevice().Read();
        // 件数だけ出す(exe 名は出さない)。Probe の audio の一覧と数が合うかを人が見るため
        output.WriteLine($"device={snapshot.HasDevice} sessions={snapshot.Sessions.Count} system={snapshot.Sessions.Count(s => s.IsSystem)} active={snapshot.Sessions.Count(s => s.Active)} noExe={snapshot.Sessions.Count(s => s.Exe is null)}");
        if (!snapshot.HasDevice)
        {
            Assert.Same(AudioSnapshot.None, snapshot);
            return;
        }

        Assert.NotEmpty(snapshot.DeviceId);
        Assert.InRange(snapshot.MasterVolume, 0f, 1f);
        Assert.All(snapshot.Sessions, s =>
        {
            Assert.NotEmpty(s.Id);
            Assert.InRange(s.Volume, 0f, 1f);
            Assert.True(s.IsSystem ? s.Exe is null : s.Exe is null || s.Exe == s.Exe.ToLowerInvariant());
        });
        Assert.Equal(snapshot.Sessions.Count, snapshot.Sessions.Select(s => s.Id).Distinct().Count());
    }
}
