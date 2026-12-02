// トレイ(FR-29): 4 つの状態のアイコン(絵は Platform の TrayIcons)とツールチップ、メニュー(今の状態 / 開く / 操作を止める / 終了)。ダブルクリックで開く。
// メニューは暗い配色(TrayMenuRenderer)。メニューは NotifyIcon と別に作れるので、確かめ(Smoke の --shots)はアイコンを出さずにメニューだけ描ける。
// Show() を呼ぶまでアイコンは出ない。TabSpan の App(takosasi-dev/tab-span v0.4.0)の Tray.cs の形を写した。
using System.Runtime.InteropServices;
using DeskSlate.Platform;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DeskSlate.App;

public sealed class Tray : IDisposable
{
    // NotifyIcon.Text の上限(超えると例外)。端末の名前が長いときに切る
    private const int MaxTipLength = 63;

    private readonly Forms.NotifyIcon _icon = new();
    private readonly TrayMenu _menu;
    private readonly Dictionary<TrayState, Drawing.Icon> _icons = [];

    public Tray(Action open, Action<bool> setPanic, Action exit)
    {
        foreach (var s in Enum.GetValues<TrayState>())
        {
            _icons[s] = TrayIcons.Draw(s, Forms.SystemInformation.SmallIconSize.Width);
        }

        _menu = new TrayMenu(open, setPanic, exit);
        _icon.ContextMenuStrip = _menu.Strip;
        _icon.DoubleClick += (_, _) => open();
    }

    public void Show() => _icon.Visible = true;

    /// <summary>トレイの吹き出しで知らせる(画面設計書 §5。間引きは AppHost.Notify)。</summary>
    public void Balloon(string text) => _icon.ShowBalloonTip(5000, "DeskSlate", text, Forms.ToolTipIcon.None);

    /// <summary>ツールチップの文(確かめが窓とトレイを作らずに見る)。</summary>
    internal static string TipOf(TrayState state, string? deviceName)
    {
        var tip = state switch
        {
            TrayState.Stopped => Strings.Get("Tray_Stopped"),
            TrayState.Problem => Strings.Get("Tray_Problem"),
            TrayState.Connected => Strings.Format("Tray_Connected", deviceName ?? ""),
            _ => Strings.Get("Tray_Waiting"),
        };
        return tip.Length > MaxTipLength ? tip[..(MaxTipLength - 1)] + "…" : tip;
    }

    /// <summary>部品の状態からアイコン・ツールチップ・メニューを描き直す。</summary>
    public void Refresh(AppHost host)
    {
        var state = host.State;
        _icon.Icon = _icons[state];
        _icon.Text = TipOf(state, host.Session?.DeviceName);
        _menu.Show(state, host.Session?.DeviceName, host.Settings.Panic);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip = null;
        _icon.Dispose();
        _menu.Dispose();
        foreach (var i in _icons.Values)
        {
            i.Dispose();
        }
    }
}

/// <summary>トレイの右クリックのメニュー: いちばん上に今の状態(灯の絵と言葉、押せない)、開く / 操作を止める / 終了。</summary>
internal sealed class TrayMenu : IDisposable
{
    private readonly Forms.ToolStripLabel _status;
    private readonly Forms.ToolStripMenuItem _panic;
    private readonly Dictionary<TrayState, Drawing.Bitmap> _lamps = [];

    public TrayMenu(Action open, Action<bool> setPanic, Action exit)
    {
        foreach (var s in Enum.GetValues<TrayState>())
        {
            using var icon = TrayIcons.Draw(s, 16);
            _lamps[s] = icon.ToBitmap();
        }

        Strip = new Forms.ContextMenuStrip
        {
            Renderer = new TrayMenuRenderer(),
            Font = new Drawing.Font("Yu Gothic UI", 9f),
            ShowImageMargin = true,
            Padding = new Forms.Padding(2, 4, 2, 4),
        };
        _status = new Forms.ToolStripLabel { Margin = new Forms.Padding(0, 2, 0, 4), Padding = new Forms.Padding(2, 2, 12, 2), ImageAlign = Drawing.ContentAlignment.MiddleLeft };
        var openItem = new Forms.ToolStripMenuItem(Strings.Get("Tray_Open"), null, (_, _) => open());
        openItem.Font = new Drawing.Font(Strip.Font, Drawing.FontStyle.Bold);
        _panic = new Forms.ToolStripMenuItem(Strings.Get("Tray_Panic")) { CheckOnClick = true, Tag = TrayMenuRenderer.Danger };
        _panic.Click += (_, _) => setPanic(_panic.Checked);
        Strip.Items.AddRange([_status, new Forms.ToolStripSeparator(), openItem, _panic, new Forms.ToolStripSeparator(), new Forms.ToolStripMenuItem(Strings.Get("Tray_Exit"), null, (_, _) => exit())]);
        Strip.HandleCreated += (_, _) => TrayMenuRenderer.RoundCorners(Strip.Handle);
        Show(TrayState.Waiting, null, panic: false);
    }

    public Forms.ContextMenuStrip Strip { get; }

    internal string StatusText => _status.Text ?? "";

    public void Show(TrayState state, string? deviceName, bool panic)
    {
        _status.Image = _lamps[state];
        var word = Strings.Get(state switch
        {
            TrayState.Stopped => "State_Stopped",
            TrayState.Problem => "State_Problem",
            TrayState.Connected => "State_Connected",
            _ => "State_Waiting",
        });
        _status.Text = deviceName is null ? word : $"{word} - {deviceName}";
        _status.Tag = TrayMenuRenderer.StateColor(state);
        _panic.Checked = panic;
    }

    public void Dispose()
    {
        Strip.Dispose();
        foreach (var b in _lamps.Values)
        {
            b.Dispose();
        }
    }
}

/// <summary>
/// 暗い配色のメニューの描き方。色は Theme.xaml のトークンの写し(WinForms は WPF の資源を引けない):
/// Surface #18222E(地)・LineHover #3C4F63(外の線)・Line #2A3746(区切り)・Hover #273647(乗った)・Pressed #2E3F52・Text #E6EDF3・TextMuted #8FA3B5・Danger #F0616D・DangerSoft #33212A。
/// 項目の Tag に色を入れると、その色で文字を描く(状態の行・操作を止める)。
/// </summary>
internal sealed class TrayMenuRenderer() : Forms.ToolStripProfessionalRenderer(new Colors())
{
    internal static readonly Drawing.Color Surface = Drawing.Color.FromArgb(0x18, 0x22, 0x2E);
    internal static readonly Drawing.Color Line = Drawing.Color.FromArgb(0x2A, 0x37, 0x46);
    internal static readonly Drawing.Color LineHover = Drawing.Color.FromArgb(0x3C, 0x4F, 0x63);
    internal static readonly Drawing.Color Hover = Drawing.Color.FromArgb(0x27, 0x36, 0x47);
    internal static readonly Drawing.Color Pressed = Drawing.Color.FromArgb(0x2E, 0x3F, 0x52);
    internal static readonly Drawing.Color Text = Drawing.Color.FromArgb(0xE6, 0xED, 0xF3);
    internal static readonly Drawing.Color TextMuted = Drawing.Color.FromArgb(0x8F, 0xA3, 0xB5);
    internal static readonly Drawing.Color Danger = Drawing.Color.FromArgb(0xF0, 0x61, 0x6D);
    internal static readonly Drawing.Color DangerSoft = Drawing.Color.FromArgb(0x33, 0x21, 0x2A);

    internal static Drawing.Color StateColor(TrayState state) => state == TrayState.Waiting ? Text : TrayIcons.ColorOf(state);

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? TextMuted : e.Item.Tag is Drawing.Color c ? c : Text;
        base.OnRenderItemText(e);
    }

    /// <summary>チェックの印: 薄い赤の角丸の地に、赤のチェック。</summary>
    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = new Drawing.RectangleF(e.ImageRectangle.X - 2, e.ImageRectangle.Y - 2, e.ImageRectangle.Width + 4, e.ImageRectangle.Height + 4);
        using (var back = new Drawing.SolidBrush(DangerSoft))
        {
            g.FillRectangle(back, r);
        }

        var color = e.Item.Tag is Drawing.Color c ? c : Text;
        using var pen = new Drawing.Pen(color, 2f) { StartCap = Drawing.Drawing2D.LineCap.Round, EndCap = Drawing.Drawing2D.LineCap.Round, LineJoin = Drawing.Drawing2D.LineJoin.Round };
        float x = r.X + (r.Width * 0.22f), y = r.Y + (r.Height * 0.52f);
        Drawing.PointF[] tick = [new(x, y), new(r.X + (r.Width * 0.42f), r.Y + (r.Height * 0.72f)), new(r.X + (r.Width * 0.8f), r.Y + (r.Height * 0.3f))];
        g.DrawLines(pen, tick);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Drawing.Pen(Line);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    /// <summary>Windows 11 ではメニューの角を小さく丸め、縁の色を合わせる(古い Windows では黙って効かない)。</summary>
    internal static void RoundCorners(IntPtr hwnd)
    {
        var round = 3; // DWMWCP_ROUNDSMALL
        _ = DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        var border = (LineHover.B << 16) | (LineHover.G << 8) | LineHover.R; // COLORREF
        _ = DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private sealed class Colors : Forms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => Surface;
        public override Drawing.Color ImageMarginGradientBegin => Surface;
        public override Drawing.Color ImageMarginGradientMiddle => Surface;
        public override Drawing.Color ImageMarginGradientEnd => Surface;
        public override Drawing.Color MenuBorder => LineHover;
        public override Drawing.Color MenuItemBorder => Hover;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color MenuItemPressedGradientBegin => Pressed;
        public override Drawing.Color MenuItemPressedGradientMiddle => Pressed;
        public override Drawing.Color MenuItemPressedGradientEnd => Pressed;
        public override Drawing.Color CheckBackground => DangerSoft;
        public override Drawing.Color CheckSelectedBackground => DangerSoft;
        public override Drawing.Color CheckPressedBackground => DangerSoft;
        public override Drawing.Color SeparatorDark => Line;
        public override Drawing.Color SeparatorLight => Surface;
    }
}
