// 本物のキー・文字・マウスの注入(FR-7・FR-8・FR-24・FR-26・FR-27): Core から来た入力の並びを INPUT[] にして、SendInput を 1 回だけ呼ぶ。
// 並びを作る所(Build)は何も注入しない(OS に聞くのは、仮想キーから走査コードを引く MapVirtualKey だけ)。届かなかった数(管理者の窓が前面など)は分からないので成功として扱う(§10)。
// 拡張キーの印は Microsoft Learn「Keyboard Input Overview」の Extended-Key Flag と、走査コードの表で 0xE0 で始まるキーに付ける。
using System.Runtime.InteropServices;
using DeskSlate.Core;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform;

public sealed class SendInputKeySender : IKeySender
{
    /// <summary>
    /// KEYEVENTF_EXTENDEDKEY を付ける仮想キー。右の Ctrl と Alt、Insert・Delete・Home・End・PageUp・PageDown・矢印、
    /// Break(VK_CANCEL)、PrintScreen、テンキーの /、Windows キーとアプリケーション キー、メディアとブラウザーと起動のキー(走査コードが 0xE0 で始まる)。
    /// NumLock は資料のとおり拡張キーにしない。テンキーの Enter は VK_RETURN で Enter と区別できない(InputEvent に印が無い)。
    /// </summary>
    internal static readonly IReadOnlySet<ushort> ExtendedKeys = new HashSet<ushort>
    {
        0x03, // VK_CANCEL(Break)
        0x21, 0x22, 0x23, 0x24, // PageUp・PageDown・End・Home
        0x25, 0x26, 0x27, 0x28, // 左・上・右・下
        0x2C, 0x2D, 0x2E, // PrintScreen・Insert・Delete
        0x5B, 0x5C, 0x5D, // 左 Win・右 Win・アプリケーション
        0x6F, // テンキーの /
        0xA3, 0xA5, // 右 Ctrl・右 Alt
        0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, // ブラウザーの戻る・進む・更新・停止・検索・お気に入り・ホーム
        0xAD, 0xAE, 0xAF, // ミュート・音量を下げる・上げる
        0xB0, 0xB1, 0xB2, 0xB3, // 次・前・停止・再生と一時停止
        0xB4, 0xB5, 0xB6, 0xB7, // メール・メディアの選択・起動 1・起動 2
    };

    public void Send(IReadOnlyList<InputEvent> inputs)
    {
        var built = Build(inputs);
        if (built.Length > 0)
        {
            SendInput((uint)built.Length, built, Marshal.SizeOf<INPUT>());
        }
    }

    /// <summary>
    /// 入力の並びを、同じ順の INPUT にする。1 つの入力は 1 つの INPUT になるが、Scroll だけは縦(Dy)・横(Dx)の 0 でない方ごとに 1 つ
    /// (縦が先。両方 0 なら何も出さない)。量の符号はそのまま渡す(向きの反転は Core)。
    /// マウスのボタンは 1 = 左・2 = 右だけで、ほかは ArgumentOutOfRangeException(何も送らない)。
    /// </summary>
    internal static INPUT[] Build(IReadOnlyList<InputEvent> inputs)
    {
        var result = new List<INPUT>(inputs.Count);
        foreach (var e in inputs)
        {
            if (e.Kind == InputKind.Scroll)
            {
                if (e.Dy != 0)
                {
                    result.Add(Mouse(MouseWheel, data: unchecked((uint)e.Dy)));
                }

                if (e.Dx != 0)
                {
                    result.Add(Mouse(MouseHWheel, data: unchecked((uint)e.Dx)));
                }

                continue;
            }

            result.Add(e.Kind switch
            {
                InputKind.Key => new INPUT
                {
                    type = InputKeyboard,
                    U = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = e.Code,
                            // 本物のキーボードと同じく走査コードも入れる。0 のままだと、Raw Input で読むアプリ(Discord のキー割り当てなど)に
                            // 走査コード 0 のキーとして届く。KEYEVENTF_SCANCODE は付けないので、どのキーかを決めるのは今までどおり wVk
                            wScan = (ushort)MapVirtualKeyW(e.Code, 0),
                            dwFlags = (ExtendedKeys.Contains(e.Code) ? KeyEventExtendedKey : 0) | (e.Down ? 0 : KeyEventKeyUp),
                        },
                    },
                },
                // KEYEVENTF_UNICODE: wVk は 0、wScan に UTF-16 の 1 単位。サロゲートの組は 2 つの入力として順に来る
                InputKind.Unicode => new INPUT
                {
                    type = InputKeyboard,
                    U = new InputUnion { ki = new KEYBDINPUT { wScan = e.Code, dwFlags = KeyEventUnicode | (e.Down ? 0 : KeyEventKeyUp) } },
                },
                InputKind.MouseButton => Mouse(MouseFlags(e)),
                InputKind.MouseMove => Mouse(MouseMove, e.Dx, e.Dy),
                _ => throw new ArgumentOutOfRangeException(nameof(inputs), e.Kind, "知らない入力の種類"),
            });
        }

        return [.. result];
    }

    private static INPUT Mouse(uint flags, int dx = 0, int dy = 0, uint data = 0) => new()
    {
        type = InputMouse,
        U = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } },
    };

    private static uint MouseFlags(InputEvent e) => (e.Code, e.Down) switch
    {
        (1, true) => MouseLeftDown,
        (1, false) => MouseLeftUp,
        (2, true) => MouseRightDown,
        (2, false) => MouseRightUp,
        _ => throw new ArgumentOutOfRangeException(nameof(e), e.Code, "マウスのボタンは 1(左)か 2(右)"),
    };
}
