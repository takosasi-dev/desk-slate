// トレイのアイコンの絵(FR-29): 横長の板(手元の端末)を、4 つの状態で形と色の両方で分ける。色が見分けられなくても形で分かる。
// 待機 = 輪郭だけ、接続中 = 中にボタン 3x2(アプリのアイコンと同じ並び)、操作を止めている = 中に止めの四角 1 つ、問題あり = 右下に警告の三角。
// 16px で潰れないよう、まっすぐな縁は画素の境目に合わせて塗る(ぼかすのは角と斜めだけ)。色は Theme.xaml の状態の色。
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace DeskSlate.Platform;

public enum TrayState
{
    Waiting,
    Connected,
    Stopped,
    Problem,
}

public static class TrayIcons
{
    /// <summary>形の目印(16 を 1 辺とした目盛り)。確かめが同じ所の画素を見る。接続中の左上のボタンの中と、止めの四角の中(ほかの状態では空いている所)。</summary>
    public static readonly PointF ButtonMark = new(5.5f, 6.5f);
    public static readonly PointF StopMark = new(8f, 8f);

    public static Color ColorOf(TrayState state) => state switch
    {
        TrayState.Waiting => Color.FromArgb(0x8F, 0xA3, 0xB5),
        TrayState.Connected => Color.FromArgb(0x5B, 0x9B, 0xF0), // つながった状態の青(Theme.xaml の StateConnected。3 本でそろえる)
        TrayState.Stopped => Color.FromArgb(0xF0, 0x61, 0x6D),
        _ => Color.FromArgb(0xF5, 0xA5, 0x24),
    };

    /// <summary>size × size のアイコンを描く。呼ぶ側が Dispose する。</summary>
    public static Icon Draw(TrayState state, int size)
    {
        var color = ColorOf(state);
        var u = size / 16f;
        int P(float v) => (int)Math.Floor(v * u); // 16 の目盛りを画素の境目へ(左上に寄せる)
        Rectangle Box(float l, float t, float r, float b) => Rectangle.FromLTRB(P(l), P(t), P(r), P(b));
        var stroke = Math.Max(2, (int)Math.Round(1.5f * u, MidpointRounding.AwayFromZero)); // 16 と 24 は 2px、32 は 3px
        var radius = Math.Max(2, (int)Math.Round(2 * u));

        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half; // 整数の座標 = 画素の境目(まっすぐな縁がにじまない)
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            using var clear = new SolidBrush(Color.Transparent);

            // 板(x 1〜15、y 2〜14)の輪郭: 外を塗って内をくり抜く
            var outer = Box(1, 2, 15, 14);
            using (var o = RoundRect(outer, radius))
            {
                g.FillPath(brush, o);
            }

            g.CompositingMode = CompositingMode.SourceCopy;
            var inner = Rectangle.Inflate(outer, -stroke, -stroke);
            using (var i = RoundRect(inner, Math.Max(0, radius - stroke)))
            {
                g.FillPath(clear, i);
            }

            g.CompositingMode = CompositingMode.SourceOver;
            if (state == TrayState.Connected)
            {
                // ボタンは同じ幅の画素でそろえ、余りは外側に回す(125% の 20px でも幅が不ぞろいにならない)
                var bw = Math.Max(2, (int)Math.Round(2 * u, MidpointRounding.AwayFromZero));
                var gap = Math.Max(1, (int)u);
                var rowGap = Math.Max(2, (int)Math.Round(2 * u, MidpointRounding.AwayFromZero));
                var left = inner.X + ((inner.Width - (3 * bw) - (2 * gap)) / 2);
                var top = inner.Y + ((inner.Height - (2 * bw) - rowGap) / 2);
                for (var c = 0; c < 3; c++)
                {
                    for (var r = 0; r < 2; r++)
                    {
                        g.FillRectangle(brush, left + (c * (bw + gap)), top + (r * (bw + rowGap)), bw, bw);
                    }
                }
            }
            else if (state == TrayState.Stopped)
            {
                g.FillRectangle(brush, Box(6, 6, 10, 10));
            }
            else if (state == TrayState.Problem)
            {
                // 右下の警告の三角。板と重なる所は透明の隙間で切り離す。「!」は地の色(暗いタスクバーでも明るいタスクバーでも読める)
                PointF[] tri = [new(10.5f * u, 6.8f * u), new(16 * u, 16 * u), new(5 * u, 16 * u)];
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var gap = new GraphicsPath())
                {
                    gap.AddPolygon(tri);
                    using var widen = new Pen(Color.Black, 2.4f * u) { LineJoin = LineJoin.Round };
                    gap.Widen(widen);
                    g.FillPath(clear, gap);
                }

                g.CompositingMode = CompositingMode.SourceOver;
                g.FillPolygon(brush, tri);
                using var ink = new SolidBrush(Color.FromArgb(0x0F, 0x17, 0x20));
                var w = Math.Max(1, (int)Math.Round(u));
                g.FillRectangle(ink, P(10), P(10), w, P(13.4f) - P(10));
                g.FillRectangle(ink, P(10), P(14.2f), w, Math.Max(1, P(15.2f) - P(14.2f)));
            }
        }

        var handle = bmp.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone(); // 写しを持ち、元のハンドルはすぐ返す
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (radius <= 0)
        {
            p.AddRectangle(r);
            return p;
        }

        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
