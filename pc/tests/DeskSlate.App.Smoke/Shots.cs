// 画面の写真(--shots <フォルダ>): 窓を Show せず、窓の中身を外して決まった大きさで Measure/Arrange し、RenderTargetBitmap で PNG にする。
// データは確かめと同じ一時フォルダ(本物の %APPDATA%\DeskSlate に触らない)。端末・接続は作り物の値を画面に渡して写す(本物の接続は作らない)。
// 書く物: メインの各状態(日本語・英語)・狭い窓・ペアリング・トレイのアイコンとメニュー・起動画面。TabSpan の Smoke の Shots.cs の形を写した。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Platform;
using Drawing = System.Drawing;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>写真の窓の幅(MainWindow の Width と MinWidth)。</summary>
    private const int W = 1040, NarrowW = 720;

    /// <param name="only">"mixer" なら、ミキサーの卓の写真だけ。"panel" なら、パネルの編集の写真だけ。"acts" なら、その中の、新しい動作の欄だけ、"pin" なら、固定ボタンだけ(直しては見る時に、全部を待たない)。"apps" なら、このページを出すアプリの欄だけ。</param>
    private static void RunShots(string outDir, string? only)
    {
        Directory.CreateDirectory(outDir);
        var paths = DeskSlate.Link.DataPaths.Resolve();
        var app = new App();
        app.InitializeComponent();
        Pump();
        foreach (var lang in only is "panel" or "acts" or "pin" or "weather" or "apps" ? [] : new[] { "ja", "en" })
        {
            Strings.UseLanguage(lang);
            if (only is null or "mixer")
            {
                MixerDeskShots(lang, outDir);
            }

            if (only is null or "status")
            {
                StatusShots(lang, outDir);
            }

            if (only is null or "obs")
            {
                ObsShots(lang, outDir);
            }

            if (only is null or "balance")
            {
                BalanceShots(lang, outDir);
            }

            if (only is null or "templates")
            {
                TemplateShots(lang, outDir);
            }
        }

        if (only is "mixer" or "status" or "obs" or "balance" or "templates") // status = 状態の画面と、窓の収まり
        {
            Strings.UseLanguage("ja");
            return;
        }

        File.WriteAllText(paths.Settings, $$"""{ "schemaVersion": 1, "port": {{FreePort()}} }"""); // 卓の写真が書いた設定を持ち越さない
        var fakes = new Fakes();
        var host = NewHost(fakes);
        try
        {
            if (only == "weather")
            {
                WeatherShots(host, fakes, outDir);
                return;
            }

            WaitFor(() => host.AdbMissing); // 帯(adb が見つからない)が出た形を写す
            foreach (var lang in only is null or "apps" ? new[] { "ja", "en" } : [])
            {
                Strings.UseLanguage(lang);
                PageAppsShots(host, lang, outDir);
            }

            if (only == "apps")
            {
                return;
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                EditorShots(host, lang, outDir, Path.GetDirectoryName(paths.Settings)!, only);
            }

            if (only is "panel" or "acts" or "pin")
            {
                GlyphShot(outDir);
                return;
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                MainShots(host, lang, outDir);
                TrayMenuShot(lang, outDir);
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                PanelShots(host, fakes, lang, outDir, Path.GetDirectoryName(paths.Settings)!);
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                P345Shots(host, lang, outDir);
                PresetShots(host, fakes, lang, outDir);
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                P67Shots(host, lang, outDir);
                DashShots(host, lang, outDir);
                ExtShots(host, fakes, lang, outDir);
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                ActionShots(host, lang, outDir, Path.GetDirectoryName(paths.Settings)!);
            }

            foreach (var lang in new[] { "ja", "en" })
            {
                Strings.UseLanguage(lang);
                HeadlineShots(host, lang, outDir);
            }

            TrayShot(outDir);
            SplashShot(outDir);
            GlyphShot(outDir);
        }
        finally
        {
            Strings.UseLanguage("ja");
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }
    }

    private static DeviceRow[] FakeRows() =>
    [
        new("dev-a", "dtab d-01J", Strings.Format("Devices_PairedAt", "2026-11-20 21:04"), true),
        new("dev-b", "Galaxy Tab S9 FE", Strings.Format("Devices_PairedAt", "2026-11-02 08:31"), false),
    ];

    private static void MainShots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");

        // 待機中(帯 = adb が見つからない、案内)・端末なし(空の絵)
        Shot(stage, W, 760, P("main-waiting"));
        Shot(stage, W, null, P("main-waiting-full"));
        Shot(stage, NarrowW, null, P("main-narrow-full"));
        Part(view.StatusCard, P("part-status-waiting"));
        Part(view.EmptyDevices, P("part-empty"));

        // 接続中(USB)・端末 2 台
        view.ShowStatus(TrayState.Connected, "dtab d-01J", usb: true);
        view.ShowBanner(null, BannerKind.Note);
        view.ShowDevices(FakeRows());
        Shot(stage, W, 760, P("main-connected"));
        Shot(stage, W, null, P("main-connected-full"));
        Part(view.StatusCard, P("part-status-connected"));
        view.ShowStatus(TrayState.Connected, "dtab d-01J", usb: false);
        Part(view.StatusCard, P("part-status-connected-lan"));

        // 操作を止めている(きのこが沈み、斜線の帯)
        view.ShowStatus(TrayState.Stopped, "dtab d-01J", usb: true);
        view.ShowPanic(true, host.Settings.PanicHotkey, hotKeyFailed: false);
        Shot(stage, W, 760, P("main-stopped"));
        Shot(stage, NarrowW, 760, P("main-stopped-narrow"));

        // 問題あり(帯 = ポート、注意)・ホットキーを登録できない
        view.ShowStatus(TrayState.Problem, null, usb: false);
        view.ShowBanner(Strings.Format("Problem_Port", host.Settings.Port), BannerKind.Problem, Strings.Get("Banner_OpenSettings"), () => { });
        view.ShowPanic(false, host.Settings.PanicHotkey, hotKeyFailed: true);
        var footer = view.FooterText.Text;
        view.ShowFooter(false, footer);
        Shot(stage, W, 760, P("main-problem"));
        view.ShowFooter(true, footer);

        // ペアリング: 待っている(残り 1:23)・要求が来た(6 桁)・断った(理由ごと)・した・時間切れ
        view.Refresh();
        view.StartPairing();
        view.ShowRemaining(TimeSpan.FromSeconds(83));
        Shot(stage, W, null, P("main-pair-waiting-full"));
        Part(view.PairPanel, P("part-pair-waiting"));
        view.ShowRejected("usb_only");
        Part(view.PairPanel, P("part-pair-usb-only"));
        var decision = new TaskCompletionSource<bool>();
        view.ShowRequest(new DeskSlate.Link.PairingPrompt("dev-x", "dtab d-01J", "407193"), decision);
        Part(view.PairPanel, P("part-pair-request"));
        Shot(stage, NarrowW, null, P("main-pair-request-narrow-full"));
        view.ShowRejected("busy");
        Part(view.PairPanel, P("part-pair-busy"));
        view.ShowResult(true);
        Part(view.PairPanel, P("part-pair-done"));
        view.StartPairing();
        view.ShowRemaining(TimeSpan.Zero);
        Part(view.PairPanel, P("part-pair-timeout"));
        view.StartPairing();
        view.ShowRejected("full");
        Part(view.PairPanel, P("part-pair-full"));

        // 機能: 2 つをオフにした形
        foreach (var c in view.FeatureList.Children.OfType<CheckBox>())
        {
            c.IsChecked = (string)c.Tag is not ("scan" or "pad");
        }

        Part(view.FeatureList, P("part-features"));
        Shot(stage, NarrowW, 760, P("main-features-narrow"));

        view.Detach();
        main.AllowClose = true;
        main.Close();
    }

    /// <summary>画面の一部だけを写す: 幅 W で下まで描き、その部品の所(まわり 12px)を切り出す。</summary>
    private static void Part(FrameworkElement element, string path)
    {
        var root = (FrameworkElement)VisualTreeHelperRoot(element);
        root.InvalidateMeasure();
        root.UpdateLayout();
        root.Measure(new Size(W, double.PositiveInfinity));
        var h = Math.Ceiling(root.DesiredSize.Height);
        root.Arrange(new Rect(0, 0, W, h));
        root.UpdateLayout();
        Pump();
        root.UpdateLayout();
        if (Math.Ceiling(root.DesiredSize.Height) != h)
        {
            h = Math.Ceiling(root.DesiredSize.Height); // 1 回並べた後に高さが決まる所がある(Shot と同じ)
            root.Arrange(new Rect(0, 0, W, h));
            root.UpdateLayout();
        }

        var full = new RenderTargetBitmap(W, (int)h, 96, 96, PixelFormats.Pbgra32);
        full.Render(root);
        var at = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        var crop = new Int32Rect(Math.Max(0, (int)at.X - 12), Math.Max(0, (int)at.Y - 12), 0, 0);
        crop.Width = Math.Min(full.PixelWidth - crop.X, (int)Math.Ceiling(at.Width) + 24);
        crop.Height = Math.Min(full.PixelHeight - crop.Y, (int)Math.Ceiling(at.Height) + 24);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(new CroppedBitmap(full, crop)));
        using (var f = File.Create(path))
        {
            enc.Save(f);
        }

        Written(path);
    }

    private static DependencyObject VisualTreeHelperRoot(DependencyObject d)
    {
        while (VisualTreeHelper.GetParent(d) is { } p)
        {
            d = p;
        }

        return d;
    }

    /// <summary>画面で使う記号を、Fluent と MDL2(Windows 10 の代わり)の両方で並べる。豆腐(□)になっていないかを見る。</summary>
    private static void GlyphShot(string outDir)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7 };
        var dash = typeof(DashKinds).GetFields().Where(f => f.IsLiteral).Select(f => (f.Name, (string)f.GetRawConstantValue()!));
        foreach (var (name, glyph) in Glyphs.All().Concat(dash).Concat(ActionCatalog.All.Select(i => ("a:" + i.Key, i.Glyph))))
        {
            var sp = new StackPanel { Margin = new Thickness(6) };
            foreach (var font in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily(font), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) });
            }

            sp.Children.Add(new TextBlock { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            grid.Children.Add(sp);
        }

        var stage = new Border { Child = grid, Padding = new Thickness(8), Background = (Brush)Application.Current.FindResource("BgBrush") };
        TextElement.SetForeground(stage, (Brush)Application.Current.FindResource("TextBrush"));
        Shot(stage, 560, null, Path.Combine(outDir, "glyphs.png"));
    }

    /// <summary>窓の中身を外し、窓と同じ地・文字の色・字体の入れ物に入れる(窓は出さない)。</summary>
    private static Border Stage(Window window)
    {
        var content = (UIElement)window.Content;
        window.Content = null;
        var stage = new Border { Background = window.Background, Child = content, UseLayoutRounding = true };
        TextElement.SetForeground(stage, window.Foreground);
        TextElement.SetFontFamily(stage, window.FontFamily);
        TextElement.SetFontSize(stage, window.FontSize);
        TextOptions.SetTextFormattingMode(stage, TextOptions.GetTextFormattingMode(window));
        return stage;
    }

    private static void Shot(FrameworkElement stage, double width, double? height, string path)
    {
        stage.InvalidateMeasure(); // 同じ大きさで測り直すと前の高さのままになる(中身の出し入れを拾う)
        stage.UpdateLayout();
        stage.Measure(new Size(width, height ?? double.PositiveInfinity));
        var h = height ?? Math.Ceiling(stage.DesiredSize.Height);
        stage.Arrange(new Rect(0, 0, width, h));
        stage.UpdateLayout();
        Pump();
        stage.UpdateLayout();
        if (height is null && Math.Ceiling(stage.DesiredSize.Height) != h)
        {
            h = Math.Ceiling(stage.DesiredSize.Height); // 幅で形の変わる所(ミキサーの棚)は、1 回並べた後に高さが決まる
            stage.Arrange(new Rect(0, 0, width, h));
            stage.UpdateLayout();
        }

        var bmp = new RenderTargetBitmap((int)width, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(stage);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(path))
        {
            enc.Save(f);
        }

        Written(path);
    }

    private static void Written(string path)
    {
        Check(true, path);
        Console.WriteLine("書いた: " + path);
    }

    /// <summary>トレイのアイコン 4 状態 x 16/20/24/32px を 8 倍(ぼかさず)で、暗いタスクバーと明るいタスクバーの上に並べる。右に実寸も添える。</summary>
    private static void TrayShot(string outDir)
    {
        var states = Enum.GetValues<TrayState>();
        int[] sizes = [16, 20, 24, 32];
        const int Zoom = 8, Cell = 32 * Zoom + 24;
        Drawing.Color[] backs = [Drawing.Color.FromArgb(0x20, 0x20, 0x20), Drawing.Color.FromArgb(0xF3, 0xF3, 0xF3)];
        using var sheet = new Drawing.Bitmap(Cell * states.Length + Cell / 2, Cell * sizes.Length * backs.Length);
        using (var g = Drawing.Graphics.FromImage(sheet))
        {
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            for (var b = 0; b < backs.Length; b++)
            {
                for (var r = 0; r < sizes.Length; r++)
                {
                    var y = (b * sizes.Length + r) * Cell;
                    using (var back = new Drawing.SolidBrush(backs[b]))
                    {
                        g.FillRectangle(back, 0, y, sheet.Width, Cell);
                    }

                    for (var c = 0; c < states.Length; c++)
                    {
                        using var icon = TrayIcons.Draw(states[c], sizes[r]);
                        using var bmp = icon.ToBitmap();
                        var px = sizes[r] * Zoom;
                        g.DrawImage(bmp, new Drawing.Rectangle(c * Cell + 12, y + 12, px, px));
                        g.DrawImage(bmp, new Drawing.Rectangle(states.Length * Cell + c * (Cell / 8), y + 12, sizes[r], sizes[r]));
                    }
                }
            }
        }

        var path = Path.Combine(outDir, "tray-icons.png");
        sheet.Save(path, Drawing.Imaging.ImageFormat.Png);
        Written(path);
    }

    /// <summary>
    /// トレイのメニューを、出さずに描く(DrawToBitmap は見えないハンドルを作るだけで、画面には出ない)。待機中 / 接続中 / 止めている の 3 つを横に並べる。
    /// 乗ったときの色はここでは写らない。
    /// </summary>
    private static void TrayMenuShot(string lang, string outDir)
    {
        (TrayState State, string? Device, bool Panic)[] cases = [(TrayState.Waiting, null, false), (TrayState.Connected, "dtab d-01J", false), (TrayState.Stopped, "dtab d-01J", true)];
        var shots = new List<Drawing.Bitmap>();
        try
        {
            foreach (var (state, device, panic) in cases)
            {
                using var menu = new TrayMenu(() => { }, _ => { }, () => { });
                menu.Show(state, device, panic);
                var strip = menu.Strip;
                strip.PerformLayout();
                var bmp = new Drawing.Bitmap(strip.Width, strip.Height);
                strip.DrawToBitmap(bmp, new Drawing.Rectangle(0, 0, strip.Width, strip.Height));
                Check(!strip.Visible, "トレイのメニューは描くだけで出さない");
                shots.Add(bmp);
            }

            const int Gap = 24;
            using var sheet = new Drawing.Bitmap(shots.Sum(b => b.Width + Gap) + Gap, shots.Max(b => b.Height) + (Gap * 2));
            using (var g = Drawing.Graphics.FromImage(sheet))
            {
                g.Clear(Drawing.Color.FromArgb(0x3A, 0x6E, 0xA5)); // デスクトップに見立てた地
                var x = Gap;
                foreach (var b in shots)
                {
                    g.DrawImage(b, x, Gap, b.Width, b.Height);
                    x += b.Width + Gap;
                }
            }

            var path = Path.Combine(outDir, $"tray-menu-{lang}.png");
            sheet.Save(path, Drawing.Imaging.ImageFormat.Png);
            Written(path);
        }
        finally
        {
            foreach (var b in shots)
            {
                b.Dispose();
            }
        }
    }

    /// <summary>起動画面の絵を、デスクトップに見立てた地の上に置く(角の透明が生きているか見る)。</summary>
    private static void SplashShot(string outDir)
    {
        var asm = typeof(App).Assembly;
        using var stream = new System.Resources.ResourceManager(asm.GetName().Name + ".g", asm).GetStream("assets/splash-card.png");
        if (stream is null)
        {
            Check(false, "起動画面の絵(Assets/splash-card.png)が Resource に入っている");
            return;
        }

        using var card = new Drawing.Bitmap(stream);
        using var sheet = new Drawing.Bitmap(card.Width + 80, card.Height + 80);
        using (var g = Drawing.Graphics.FromImage(sheet))
        {
            g.Clear(Drawing.Color.FromArgb(0x3A, 0x6E, 0xA5));
            g.DrawImage(card, 40, 40, card.Width, card.Height);
        }

        var path = Path.Combine(outDir, "splash.png");
        sheet.Save(path, Drawing.Imaging.ImageFormat.Png);
        Written(path);
    }
}
