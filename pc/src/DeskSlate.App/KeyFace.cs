// 端末の鍵 1 つの絵(下絵のマスと、選んだボタンの大きな見本)と、ページの小さな升目の絵。面・縁・厚み・記号・ラベル・値・灯を、端末と同じ決め(KeyFit)と同じ単位(dp)で描いて、枠の倍率を掛ける。
// 見た目(KeyLook)が同じ間は描き直さない。色ごとのブラシとペンは 1 回だけ作って凍らせる。
// 隅の印(承認が要る・書きかけ・PC でオフ・種類)は端末に出ない物なので、縮めずに画面の大きさで描く。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>鍵の見た目の全部。Long は長く押すと動く物があるか(点 3 つ)、Marks は右上の角に並べる注意の印、Kind は右下の動作の種類の薄い印、Dial は音量のつまみ(Lit は消音)、Mid は真ん中のある物(声とゲームの音。値は真ん中からの振れ)、Turn はキーのつまみ(値は出さない)。</summary>
public sealed record KeyLook(string Label, string Color, Geometry? Symbol, BitmapSource? Art, string? Value, bool Lit, bool Hold, bool Long = false, string Marks = "", string Kind = "", bool Dial = false, bool Turn = false, bool Mid = false)
{
    /// <summary>
    /// ボタンの見た目。lit は「点いている時」: トグルは B の見た目(無い項目は A のまま)、状態を持つ物は灯も点く。
    /// 状態の無いトグルは、端末でも見た目が替わるだけで灯は点かない(Panel.ToLayout と同じ)。art は記号の値(exe・img:…)からその絵を引く口。
    /// 値と点く条件は LiveValues と同じ(タイマー類とつまみは、いつも自分の値)。
    /// </summary>
    public static KeyLook Of(PanelButtonDef b, bool lit, Func<string?, BitmapSource?> art)
    {
        var side = lit ? b.Action as ToggleAction : null;
        var icon = side?.IconB ?? b.Icon;
        return new(side?.LabelB ?? b.Label ?? "", side?.ColorB ?? b.Color, Glyphs.SymbolOf(icon), art(icon), b.Action is KeyDialAction ? null : Own(b.Action) ?? Sample(b.Live, lit) ?? (b is { Live: null, Action: ObsAction o } ? Sample(o, lit) : null),
            lit && CanLight(b), b.Action.WhileHeld, b.ActionFor(longPress: true) is not null, Dial: b.Action is AudioAction { Dial: true }, Turn: b.Action is KeyDialAction, Mid: b.Action is AudioAction { Command: "balance" });
    }

    /// <summary>動作が自分で出す値の見本。無ければ null(値の元の物を出す)。</summary>
    internal static string? Own(ButtonAction action) => action switch
    {
        TimerAction t => ButtonTimers.Idle(t),
        AudioAction { Command: "balance" } => LiveValues.Swing(50),
        AudioAction { Dial: true } => "50%",
        _ => null,
    };

    private static bool CanLight(PanelButtonDef b) => b.Action switch
    {
        TimerAction t => t.Kind != "counter",
        AudioAction { Command: "preset" or "output" or "dial" } => true,
        KeyDialAction or AudioAction { Command: "balance" } => false,
        ObsAction => true,
        SoundAction or MultiAction when b.Action.Parts().Any(a => a is SoundAction { Command: "play" }) => true, // 鳴っている間
        _ => LiveSources.HasState(b.Live),
    };

    // リプレイの保存は、残ると点いて時刻と数が出る
    private static string? Sample(ObsAction o, bool lit) => o.Timed ? "0:00" : lit && o.Command == "replaySave" ? Strings.Get("Live_SampleSaved") : null;

    /// <summary>値を出すボタンに入れる見本(本物の値は端末にだけ、1 秒ごとに送る)。</summary>
    internal static string? Sample(string? live, bool lit) => live?.Split(':')[0] switch
    {
        "clock" => "12:34",
        "cpu" => "12%",
        "memory" => "48%",
        "media" => Strings.Get("Live_SampleSong"),
        "output" => Strings.Get("Live_SampleOutput"),
        "monitor" => lit ? "NG" : "OK",
        "mute" => lit ? "MUTE" : "ON",
        _ => null, // なし・アプリが動いている(値の文字を出さない)
    };
}

/// <summary>鍵 1 つを描く部品。Cell は端末での升の広さ(dp)で、部品の幅との比が倍率になる。</summary>
public sealed class KeyFace : FrameworkElement
{
    public static readonly DependencyProperty LookProperty = Register(nameof(Look), typeof(KeyLook), null);
    public static readonly DependencyProperty CellProperty = Register(nameof(Cell), typeof(Size), Size.Empty);
    public static readonly DependencyProperty PressedProperty = Register(nameof(Pressed), typeof(bool), false);

    private const double Corner = 12, Side = 4, Lamp = 5, LampAt = 16;
    private const double MarkSize = 16; // 画面の px
    private const float MidNumber = 0.85f, MidUnits = 2.4f; // 真ん中のあるつまみの数字: 輪の中での大きさの割合と、いちばん長い「-100」の幅(端末の DialFit.MID・MidDial.UNITS)

    // 英数字は Segoe UI、和文は字の幅が全角 1 つぶんの Yu Gothic(UI 用の Yu Gothic UI はかなが詰まっていて、端末と折り返しが変わる)
    private static readonly Typeface LabelFont = new(new FontFamily("Segoe UI, Yu Gothic"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Dictionary<(string Color, bool Lit), Coat> Coats = [];

    // 右上の、押し方の印(端末の Glyphs と同じ形を 24×24 の中に描く): 点 3 つ = 長く押すと動く物がある、下向き = 押している間だけ押す
    private static readonly Geometry Dots = Glyphs.Shape("M4.4,12H5.6M11.4,12H12.6M18.4,12H19.6"), Arrow = Glyphs.Shape("M5,9L12,16L19,9"), Rise = Glyphs.Shape("M5,16L12,9L19,16");
    private static readonly Brush Under = Frozen(Color.FromRgb(0x08, 0x0D, 0x13)), Spot = Frozen(Color.FromArgb(0x61, 0xE6, 0xED, 0xF3)), Faint = Frozen(Color.FromArgb(0xD1, 0xE6, 0xED, 0xF3)),
        Edge = Frozen(Color.FromRgb(0x3A, 0x4D, 0x62)), TickOff = Frozen(Color.FromArgb(0x24, 0xE6, 0xED, 0xF3));

    /// <summary>色 1 つぶんの塗り(端末と同じ混ぜ方)。Pen は記号と押し方の印の筆。</summary>
    private sealed record Coat(Brush Top, Brush Face, Pen Frame, Pen Pen, Brush Glow);

    public KeyFace() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); // 192 px の絵を、下絵では 1/10 ほどに縮める

    public KeyLook? Look
    {
        get => (KeyLook?)GetValue(LookProperty);
        set => SetValue(LookProperty, value);
    }

    public Size Cell
    {
        get => (Size)GetValue(CellProperty);
        set => SetValue(CellProperty, value);
    }

    public bool Pressed
    {
        get => (bool)GetValue(PressedProperty);
        set => SetValue(PressedProperty, value);
    }

    /// <summary>描いた回数(確かめ用: 見た目が同じ間は増えない)。</summary>
    internal int Drawn { get; private set; }

    /// <summary>記号・ラベル・値を描いた所(端末の dp。確かめ用)。</summary>
    internal Rect Inside { get; private set; }

    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(KeyFace), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        Drawn++;
        if (Look is not { } look || Cell.IsEmpty || Cell.Width <= 0 || ActualWidth <= 0)
        {
            return;
        }

        var scale = ActualWidth / Cell.Width;
        var (w, h) = (Cell.Width, ActualHeight / scale); // 端を画素にそろえた分だけ、高さは升と少し違う
        var lit = look.Lit && !look.Dial; // つまみは点かない(消音は、灰色と記号で見せる)
        var coat = CoatOf(look.Color, lit);
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawRoundedRectangle(Under, null, new Rect(0, Side, w, h - Side), Corner, Corner);
        dc.PushTransform(new TranslateTransform(0, Pressed ? Side - 1 : 0));
        dc.DrawRoundedRectangle(coat.Top, null, new Rect(0, 0, w, h - Side), Corner, Corner);
        dc.DrawRoundedRectangle(coat.Face, null, new Rect(0, 1.5, w, h - Side - 1.5), Corner, Corner);
        var line = coat.Frame.Thickness;
        dc.DrawRoundedRectangle(null, coat.Frame, new Rect(line / 2, line / 2, w - line, h - Side - line), Corner - (line / 2), Corner - (line / 2));
        var busy = Inside = DrawInside(dc, look, coat, h - Side);

        // 押し方の印。注意の印に半分隠れる小さな鍵では出さない(ToolTip と読み上げの名前にも書いてある)
        if ((look.Hold || look.Long) && (look.Marks.Length == 0 || 12 * scale > MarkSize - 5))
        {
            var size = look.Hold ? 14.0 : 22;
            dc.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, w - KeyFit.Pad - size, 13 - (size / 2)));
            dc.DrawGeometry(null, coat.Pen, look.Hold ? Arrow : Dots);
            dc.Pop();
        }

        if (lit)
        {
            var at = new Point(LampAt, LampAt);
            dc.DrawEllipse(coat.Glow, null, at, Lamp * 1.55, Lamp * 1.55);
            dc.DrawEllipse(Under, null, at, Lamp, Lamp);
            dc.DrawEllipse(Paint.Of(InkToken(look.Color)), null, at, Lamp * 0.86, Lamp * 0.86);
            dc.DrawEllipse(Spot, null, new Point(at.X - (Lamp * 0.32), at.Y - (Lamp * 0.34)), Lamp * 0.26, Lamp * 0.26);
        }

        dc.Pop();
        dc.Pop();
        busy.Scale(scale, scale);
        DrawMarks(dc, look, busy);
    }

    /// <summary>記号(か絵)とラベルを、面の真ん中に縦に並べて、描いた所を返す。ラベルが無ければ、記号を大きく出す。値のある鍵とつまみは、それぞれの形。</summary>
    private Rect DrawInside(DrawingContext dc, KeyLook look, Coat coat, double height)
    {
        var fit = KeyFit.Of((float)Cell.Width, (float)Cell.Height);
        var named = !string.IsNullOrWhiteSpace(look.Label); // 空白だけのラベルは、端末でも無いのと同じ
        if ((look.Dial || look.Turn) && DialFit.Of(fit, named) is { } dial)
        {
            return DrawDial(dc, look, fit, dial, named, height);
        }

        if (look.Value is not null)
        {
            return DrawValue(dc, look, coat, fit, named, height);
        }

        var parts = new List<(double Width, double Height, Action<double> Draw)>();
        var middle = Cell.Width / 2;
        if (look.Symbol is not null || look.Art is not null)
        {
            double size = named ? fit.Icon : fit.Alone(look.Art?.PixelWidth);
            parts.Add((size, size, y => DrawMark(dc, look, coat.Pen, new Rect(middle - (size / 2), y, size, size))));
        }

        if (named)
        {
            var text = LabelText(look.Label, fit, fit.Lines);
            parts.Add((text.Width, text.Height, y => dc.DrawText(text, new Point(KeyFit.Pad, y))));
        }

        var top = (height - parts.Sum(p => p.Height) - (fit.Gap * Math.Max(0, parts.Count - 1))) / 2 - (look.Turn ? 4 : 0); // 下の刻みの分だけ上へ
        var busy = Rect.Empty;
        foreach (var (partWidth, partHeight, draw) in parts)
        {
            draw(top);
            busy.Union(new Rect(middle - (partWidth / 2), top, partWidth, partHeight));
            top += partHeight + fit.Gap;
        }

        if (look.Turn) // 輪の入らない低い升のキーのつまみ: 下の縁に、回すつまみの刻み(端末の TurnTicks と同じ寸法)
        {
            var room = Cell.Width - 24;
            dc.PushOpacity(0.55);
            for (var x = 0.0; x <= room; x += 8)
            {
                dc.DrawRoundedRectangle(Paint.Of("TextMutedBrush"), null, new Rect(12 + ((room % 8) / 2) + x - 1, height - 8, 2, 4), 1, 1);
            }

            dc.Pop();
        }

        return busy;
    }

    /// <summary>ボタンの記号か絵を at に描く。四角でない絵(読み込んだ物)は、比を保って真ん中に。</summary>
    private static void DrawMark(DrawingContext dc, KeyLook look, Pen pen, Rect at)
    {
        if (look.Art is { } art)
        {
            var by = at.Width / Math.Max(art.PixelWidth, art.PixelHeight);
            var (across, down) = (art.PixelWidth * by, art.PixelHeight * by);
            dc.DrawImage(art, new Rect(at.X + ((at.Width - across) / 2), at.Y + ((at.Height - down) / 2), across, down));
        }
        else if (look.Symbol is { } symbol)
        {
            DrawSymbol(dc, symbol, pen, at);
        }
    }

    private static void DrawSymbol(DrawingContext dc, Geometry symbol, Pen pen, Rect at)
    {
        dc.PushTransform(new MatrixTransform(at.Width / 24, 0, 0, at.Height / 24, at.X, at.Y));
        dc.DrawGeometry(null, pen, symbol);
        dc.Pop();
    }

    /// <summary>値を主役にした面(端末の ValueFace と同じ): 小さい記号、大きい値、小さいラベル。輪の入らない低い升のつまみもこの形。</summary>
    private Rect DrawValue(DrawingContext dc, KeyLook look, Coat coat, KeyFit fit, bool named, double height)
    {
        var muted = look.Dial && look.Lit;
        var value = look.Dial ? look.Value!.TrimEnd('%') : look.Value!;
        var v = ValueFit.Of(fit, look.Mid ? MidUnits : look.Dial ? 1.8f : KeyFit.Units(value), named, muted || look.Symbol is not null || look.Art is not null);
        var ink = Paint.Of(muted ? "TextMutedBrush" : "TextBrush");

        // 数字は等幅(端末で 1 秒ごとに変わっても揺れない)、言葉は普通の字
        var number = Text(value, value.Any(char.IsLetter) ? LabelFont : NumberFont(), v.Value, ink);
        var room = fit.Inner - (v.Beside ? v.Icon * 1.0 + (v.Value * 0.3) : 0);
        (number.MaxTextWidth, number.MaxLineCount, number.Trimming) = (room, 1, TextTrimming.CharacterEllipsis);
        var name = named ? SmallLabel(look.Label, fit, v.Label, muted ? ink : Faint) : null;
        var (above, row) = (v.Icon > 0 && !v.Beside ? v.Icon + (fit.Gap / 2.0) : 0, Math.Max(v.Value * ValueFit.Line, v.Beside ? v.Icon : 0.0));
        var (middle, wide) = (Cell.Width / 2, number.Width + (v.Beside ? v.Icon + (v.Value * 0.3) : 0));
        var top = (height - above - row - (name?.Height ?? 0)) / 2;
        var busy = new Rect(middle - (wide / 2), top, wide, above + row + (name?.Height ?? 0));
        if (v.Icon > 0)
        {
            var at = v.Beside ? new Rect(busy.X, top + ((row - v.Icon) / 2), v.Icon, v.Icon) : new Rect(middle - (v.Icon / 2), top, v.Icon, v.Icon);
            if (muted)
            {
                DrawSymbol(dc, Glyphs.SymbolOf("mute")!, MutePen, at);
            }
            else
            {
                DrawMark(dc, look, coat.Pen, at);
            }

            busy.Union(at);
        }

        dc.DrawText(number, new Point(busy.Right - Math.Max(0, (busy.Width - wide) / 2) - number.Width, top + above + ((row - number.Height) / 2)));
        if (name is not null)
        {
            dc.DrawText(name, new Point(KeyFit.Pad, top + above + row));
            busy.Union(new Rect(middle - (name.Width / 2), top + above + row, name.Width, name.Height));
        }

        if (look.Dial) // 輪の入らない低い升のつまみは、下の縁の線で音量を見せる(端末の LevelLine と同じ寸法)
        {
            var (line, share, from) = (Cell.Width - 24, ShareOf(look), look.Mid ? 0.5 : 0);
            dc.DrawRoundedRectangle(Under, null, new Rect(12, height - 8, line, 3), 1.5, 1.5);
            dc.DrawRoundedRectangle(Paint.Of(muted ? "TextMutedBrush" : InkToken(look.Color)), null, new Rect(12 + (line * Math.Min(from, share)), height - 8, Math.Max(3, line * Math.Abs(share - from)), 3), 1.5, 1.5);
        }

        return busy;
    }

    /// <summary>
    /// つまみ(端末の DialKey と同じ形): 目盛りの輪・つまみ・中の物・下のラベル。
    /// 音量は、下の開いた輪と、中に数字と記号(見本の値で描く)。真ん中のある物は、輪が真ん中から動かした側へ点き、数字は符号の分だけ小さい。
    /// キーのつまみは終わりが無いので、1 周つながった輪と、中に記号、その上下になぞる向き。
    /// </summary>
    private Rect DrawDial(DrawingContext dc, KeyLook look, KeyFit fit, DialFit dial, bool named, double height)
    {
        var ticks = look.Turn ? 30 : 25;
        var muted = look.Lit;
        var ink = Paint.Of(muted ? "TextMutedBrush" : InkToken(look.Color));
        var name = named ? LabelText(look.Label, fit, 1) : null;
        name?.SetForegroundBrush(Paint.Of(muted ? "TextMutedBrush" : "TextBrush"));
        double ring = dial.Radius * (1 + DialFit.Foot), r = look.Turn ? ring / 2 : dial.Radius; // キーのつまみは下も閉じた輪なので、同じ高さに収まる半径にする
        var top = (height - ring - (name?.Height ?? 0)) / 2;
        var c = new Point(Cell.Width / 2, top + r);
        var wide = Math.Max(2 * r, name?.Width ?? 0); // 長いラベルは輪より広い(右下の印を重ねない)
        var busy = new Rect(c.X - (wide / 2), top, wide, ring + (name?.Height ?? 0));
        var w = Math.Max(2, r * 0.055);
        Pen Line(Brush b) => FrozenPen(b, w);
        var (on, off) = (Line(ink), Line(TickOff));
        var value = look.Turn ? 0.5 : ShareOf(look);
        for (var i = 0; i < ticks; i++)
        {
            var d = look.Turn ? Around(i / (double)ticks) : Towards(i / (ticks - 1.0));
            dc.DrawLine(!look.Turn && TickLit(look.Mid, value, i, ticks) ? on : off, c + (d * (r * 0.81)), c + (d * (r - (w / 2))));
        }

        var knob = r * DialFit.Knob; // フェーダーのつまみと同じ作り: 下に影、上の縁が明るい面
        dc.DrawEllipse(Under, null, c + new Vector(0, 3), knob, knob);
        dc.DrawEllipse(Edge, null, c, knob, knob);
        dc.DrawEllipse(Paint.Of("SurfaceAltBrush"), null, c + new Vector(0, 0.75), knob - 0.75, knob - 0.75);
        dc.DrawLine(on, c + (Towards(value) * (knob * 0.8)), c + (Towards(value) * (knob * 0.95)));

        if (look.Turn)
        {
            var (glyph, chevron, arrow) = (r * 0.5, r * 0.24, FrozenPen(Paint.Of("TextMutedBrush"), 2.6));
            DrawMark(dc, look, FrozenPen(Paint.Of("TextBrush"), 1.8), new Rect(c.X - (glyph / 2), c.Y - (glyph / 2), glyph, glyph));
            DrawSymbol(dc, Rise, arrow, new Rect(c.X - (chevron / 2), c.Y - (r * 0.4) - (chevron / 2), chevron, chevron));
            DrawSymbol(dc, Arrow, arrow, new Rect(c.X - (chevron / 2), c.Y + (r * 0.4) - (chevron / 2), chevron, chevron));
            Label();
            return busy;
        }

        var size = look.Mid ? dial.Number * MidNumber : dial.Number;
        var number = Text(look.Value!.TrimEnd('%'), NumberFont(), size, Paint.Of(muted ? "TextMutedBrush" : "TextBrush"));
        var (line, at) = (size * (double)ValueFit.Line, c.Y - (dial.Middle / 2));
        dc.DrawText(number, new Point(c.X - (number.Width / 2), at + ((line - number.Height) / 2)));
        var box = new Rect(c.X - (dial.Glyph / 2), at + line, dial.Glyph, dial.Glyph);
        if (muted)
        {
            DrawSymbol(dc, Glyphs.SymbolOf("mute")!, MutePen, box);
        }
        else
        {
            DrawMark(dc, look, FrozenPen(Paint.Of("TextMutedBrush"), 1.8), box);
        }

        Label();
        return busy;

        void Label()
        {
            if (name is not null)
            {
                dc.DrawText(name, new Point(KeyFit.Pad, top + ring));
            }
        }
    }

    /// <summary>音量のつまみの、今の所(0 が左下、1 が右下)。真ん中のある物の値は、真ん中からの振れ(-100〜+100)。</summary>
    private static double ShareOf(KeyLook look)
    {
        var value = int.Parse(look.Value!.TrimEnd('%'), CultureInfo.InvariantCulture);
        return (look.Mid ? 50 + (value / 2.0) : value) / 100;
    }

    /// <summary>輪の i 番目の目盛りが点くか。真ん中のある物は、真ん中の目盛りがいつも点き、そこから今の所まで(端末の MidDial.lit と同じ)。</summary>
    internal static bool TickLit(bool mid, double share, int i, int ticks)
    {
        var (at, center) = (share * (ticks - 1), ticks / 2);
        return !mid ? (share * ticks) - i >= 0.5 : i == center || (i > center ? at - i : i - at) >= -0.5;
    }

    /// <summary>真上(0)から時計回りに 1 周(1)の向き。</summary>
    private static Vector Around(double f)
    {
        var a = ((360 * f) - 90) * Math.PI / 180;
        return new(Math.Cos(a), Math.Sin(a));
    }

    /// <summary>左下(0)から時計回りに右下(1)までの向き。</summary>
    private static Vector Towards(double f)
    {
        var a = (135 + (270 * f)) * Math.PI / 180;
        return new(Math.Cos(a), Math.Sin(a));
    }

    private static Pen MutePen => FrozenPen(Paint.Of("WarningBrush"), 1.8);

    private static Pen FrozenPen(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    private static Typeface NumberFont() => new((FontFamily)Application.Current.FindResource("MonoFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>値の下の、小さいラベル(1 行)。</summary>
    private static FormattedText SmallLabel(string label, KeyFit fit, float max, Brush ink)
    {
        var size = Math.Max(KeyFit.MinLabel, KeyFit.Size(KeyFit.Units(label), fit.Inner, max));
        var t = Text(label, LabelFont, size, ink);
        (t.MaxTextWidth, t.MaxLineCount, t.Trimming, t.LineHeight, t.TextAlignment) = (fit.Inner, 1, TextTrimming.CharacterEllipsis, size * KeyFit.Line, TextAlignment.Center);
        return t;
    }

    /// <summary>ラベルの字。端末と同じ大きさ・行の数・行の高さで、入り切らない分は「…」。</summary>
    internal static FormattedText LabelText(string label, KeyFit fit, int lines)
    {
        var size = fit.LabelFor(label, lines);

        // 1 行に入らない長い語(英単語)は、端末と同じくどこでも折る。WPF は語の途中で折らないので、折ってよい印(幅の無い空白)を挟む
        var text = string.Join(' ', label.Split(' ').Select(word => KeyFit.Units(word) * size > fit.Inner && word.Any(char.IsAscii) ? string.Join('\u200B', Elements(word)) : word));
        var t = Text(text, LabelFont, size, Paint.Of("TextBrush"));
        (t.MaxTextWidth, t.MaxLineCount, t.Trimming, t.LineHeight, t.TextAlignment) = (fit.Inner, lines, TextTrimming.CharacterEllipsis, size * KeyFit.Line, TextAlignment.Center);
        return t;
    }

    private static IEnumerable<string> Elements(string text)
    {
        for (var e = StringInfo.GetTextElementEnumerator(text); e.MoveNext();)
        {
            yield return e.GetTextElement();
        }
    }

    /// <summary>隅の印: 注意の印は右上の角に掛けて並べる(中身に重ねない)。無ければ、動作の種類を右下にごく薄く(中身 busy に掛かる小さな鍵では出さない)。</summary>
    private void DrawMarks(DrawingContext dc, KeyLook look, Rect busy)
    {
        var (x, y) = (ActualWidth - MarkSize + 5, -5.0);
        foreach (var mark in look.Marks)
        {
            var box = new Rect(x, y, MarkSize, MarkSize);
            dc.DrawRoundedRectangle(Paint.Of("WarningSoftBrush"), Paint.Line("WarningBrush", 1), box, 4, 4);
            var text = Glyph(mark.ToString(), 9, Paint.Of("WarningBrush"));
            dc.DrawText(text, new Point(box.X + ((MarkSize - text.Width) / 2), box.Y + ((MarkSize - text.Height) / 2)));
            x -= MarkSize + 3;
        }

        if (look.Marks.Length == 0 && look.Kind.Length > 0)
        {
            var text = Glyph(look.Kind, 9, Paint.Of("TextMutedBrush"));
            var at = new Point(ActualWidth - text.Width - 7, ActualHeight - text.Height - 9);
            if (!busy.IntersectsWith(new Rect(at.X - 3, at.Y, text.Width + 3, text.Height)))
            {
                dc.PushOpacity(0.55);
                dc.DrawText(text, at);
                dc.Pop();
            }
        }
    }

    private static FormattedText Text(string text, Typeface font, double size, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, size, brush, 1.0);

    private static FormattedText Glyph(string glyph, double size, Brush brush) =>
        Text(glyph, new Typeface((FontFamily)Application.Current.FindResource("IconFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush);

    private static string InkToken(string color) => "Btn" + PanelEditor.Cap(color) + "Ink";

    private static Coat CoatOf(string color, bool lit)
    {
        if (!Coats.TryGetValue((color, lit), out var coat))
        {
            var ink = ((SolidColorBrush)Paint.Of(InkToken(color))).Color;
            var under = ((SolidColorBrush)Paint.Of("SurfaceAltBrush")).Color;
            var frame = new Pen(Frozen(Fade(ink, lit ? 1 : 0.55)), lit ? 3 : 1);
            frame.Freeze();
            var pen = FrozenPen(lit ? Paint.Of("TextBrush") : Paint.Of(InkToken(color)), 1.8);
            Coats[(color, lit)] = coat = new(Frozen(Fade(ink, lit ? 0.9 : 0.5)), Frozen(Mix(under, ink, lit ? 0.36f : 0.14f)), frame, pen, Frozen(Fade(ink, 0.22)));
        }

        return coat;
    }

    private static Color Fade(Color c, double alpha) => Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B);

    private static Color Mix(Color under, Color over, float share)
    {
        byte M(byte a, byte b) => (byte)Math.Round(a + ((b - a) * share));
        return Color.FromRgb(M(under.R, over.R), M(under.G, over.G), M(under.B, over.B));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>ページの一覧に出す小さな升目の絵: ボタンのある所を、その色の点で描く。自分の画像のあるボタンは、その絵も重ねる。</summary>
public sealed class PageThumb : FrameworkElement
{
    public static readonly DependencyProperty DotsProperty = DependencyProperty.Register(nameof(Dots), typeof(PageDots), typeof(PageThumb),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public PageThumb() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    public PageDots? Dots
    {
        get => (PageDots?)GetValue(DotsProperty);
        set => SetValue(DotsProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(Paint.Of("BgBrush"), Paint.Line("LineBrush", 1), new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1), 3, 3);
        if (Dots is not { } dots)
        {
            return;
        }

        const double pad = 3, gap = 1.5;
        var w = (ActualWidth - (pad * 2) - (gap * (dots.Cols - 1))) / dots.Cols;
        var h = (ActualHeight - (pad * 2) - (gap * (dots.Rows - 1))) / dots.Rows;
        for (var i = 0; i < dots.Rows * dots.Cols; i++)
        {
            var box = new Rect(pad + ((i % dots.Cols) * (w + gap)), pad + ((i / dots.Cols) * (h + gap)), w, h);
            dc.DrawRoundedRectangle(Paint.Of(dots.Colors[i] is { Length: > 0 } c ? "Btn" + PanelEditor.Cap(c) + "Ink" : "SurfaceAltBrush"), null, box, 1, 1);
            if (dots.Arts[i] is { } art)
            {
                var side = Math.Min(w, h);
                dc.DrawImage(art, new Rect(box.X + ((w - side) / 2), box.Y + ((h - side) / 2), side, side));
            }
        }
    }
}

/// <summary>小さな升目の中身。Colors は左上から順の色(空きは空の文字)、Arts は自分の画像(無ければ null)。</summary>
public sealed class PageDots(int rows, int cols, string[] colors, BitmapSource?[] arts)
{
    public int Rows => rows;

    public int Cols => cols;

    public IReadOnlyList<string> Colors => colors;

    public IReadOnlyList<BitmapSource?> Arts => arts;

    /// <summary>art は、記号の値から自分の画像を引く口(アプリのアイコンは出さない。全部のページの exe を読みに行く事になる)。</summary>
    public static PageDots Of(PanelPageDef page, Func<string?, BitmapSource?>? art = null)
    {
        var (colors, arts) = (Enumerable.Repeat("", page.Rows * page.Cols).ToArray(), new BitmapSource?[page.Rows * page.Cols]);
        foreach (var b in page.Buttons.Where(b => b.Row >= 0 && b.Row < page.Rows && b.Col >= 0 && b.Col < page.Cols))
        {
            var at = (b.Row * page.Cols) + b.Col;
            (colors[at], arts[at]) = (b.Color, art?.Invoke(b.Icon));
        }

        return new(page.Rows, page.Cols, colors, arts);
    }

    /// <summary>同じ絵か(同じなら入れ替えない = 描き直さない)。</summary>
    public bool Same(PageDots? other) => other is not null && other.Rows == Rows && other.Cols == Cols && other.Colors.SequenceEqual(Colors) && other.Arts.SequenceEqual(Arts);
}
