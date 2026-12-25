// 下絵の天気のタイルの中身(題の下): 空の絵と気温、最高と最低・降水確率、数時間先、明日からの日。大きさ(small・wide・large)で出す量を変え、入り切らない物は小さい字にするより先に省く。
// 空の絵は、24×24 の中の線の絵(ここだけの小さな一覧。端末と共通の記号 Glyphs.Symbols には足さない)。晴れと一部くもりは昼と夜で分ける。
// 中身(Face)と広さが同じ間は描き直さない。文は読み上げのために DashFace.Lines にもある。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>空の絵: 名前(WeatherSky.Names)から、色ごとの線の形。</summary>
internal static class WeatherIcons
{
    private const string High = "M7,14.5H17A3.75,3.75 0 0 0 17.4,7.02A5.5,5.5 0 0 0 6.8,6.1A4.2,4.2 0 0 0 7,14.5Z"; // 下に雨などを描く雲
    private const string Low = "M7,19H17A3.75,3.75 0 0 0 17.4,11.52A5.5,5.5 0 0 0 6.8,10.6A4.2,4.2 0 0 0 7,19Z";
    private const string Front = "M6,20.5H15A3.3,3.3 0 0 0 15.4,13.92A4.8,4.8 0 0 0 6.1,13.1A3.72,3.72 0 0 0 6,20.5Z"; // 後ろに太陽か月が見える雲
    private const string Cloud = "TextMutedBrush", Light = "BtnYellowInk", Water = "BtnBlueInk";

    private static readonly Dictionary<string, (Geometry Shape, string Token)[]> All = new()
    {
        ["clear"] = [Part("M16.2,12A4.2,4.2 0 1 1 7.8,12A4.2,4.2 0 1 1 16.2,12ZM12,2.5V4.7M12,19.3V21.5M2.5,12H4.7M19.3,12H21.5M5.3,5.3L6.8,6.8M17.2,17.2L18.7,18.7M18.7,5.3L17.2,6.8M6.8,17.2L5.3,18.7", Light)],
        ["clear-night"] = [Part("M20,14.3A8.4,8.4 0 1 1 9.7,4A6.7,6.7 0 0 0 20,14.3Z", Light)],
        ["partly"] = [Part("M11.6,8A4,4 0 1 1 18.6,11.4M15.4,2V3.6M9.5,3.6L10.7,4.8M21.3,3.6L20.1,4.8M21.4,8.9H23", Light), Part(Front, Cloud)],
        ["partly-night"] = [Part("M12.2,8.2A5.6,5.6 0 0 1 15.6,2.6A4.7,4.7 0 0 0 21.6,9.4A5.6,5.6 0 0 1 18.6,12", Light), Part(Front, Cloud)],
        ["cloudy"] = [Part(Low, Cloud)],
        ["fog"] = [Part(High + "M4.5,18H16.5M8,21.3H19.5", Cloud)],
        ["drizzle"] = [Part(High, Cloud), Part("M8.5,18V19.2M12,20V21.2M15.5,18V19.2", Water)],
        ["rain"] = [Part(High, Cloud), Part("M9,17.6L7.6,21.6M13,17.6L11.6,21.6M17,17.6L15.6,21.6", Water)],
        ["showers"] = [Part(High, Cloud), Part("M9.4,17.4L8.6,19.6M13.6,17.4L11.8,22.4M17.4,17.4L16.6,19.6", Water)],
        ["snow"] = [Part(High, Cloud), Part("M8,18.2V20.6M7,18.8L9,20M9,18.8L7,20M15.9,18.2V20.6M14.9,18.8L16.9,20M16.9,18.8L14.9,20M12,20.3V22.7M11,20.9L13,22.1M13,20.9L11,22.1", "TextBrush")],
        ["thunder"] = [Part(High, Cloud), Part("M12.8,16.6L10.2,19.6H13.6L11.2,22.8", Light)],
    };

    private static (Geometry, string) Part(string path, string token) => (Glyphs.Shape(path), token);

    private static readonly Dictionary<(string Token, double Width), Pen> Pens = [];

    /// <summary>side 画素の絵の筆(24×24 の中の太さ)。小さい絵でも、線を 1 画素より細くしない。</summary>
    public static Pen PenOf(string token, double side)
    {
        var width = Math.Round(Math.Clamp(26.4 / side, 1.6, 3) * 5) / 5; // 0.2 刻み(広さが変わるたびに覚えが増え続けないように)
        if (!Pens.TryGetValue((token, width), out var pen))
        {
            pen = new Pen(Paint.Of(token), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
            Pens[(token, width)] = pen;
        }

        return pen;
    }

    /// <summary>知らない名前なら null(絵なし。端末と同じ)。</summary>
    public static IReadOnlyList<(Geometry Shape, string Token)>? Of(string sky, bool day) =>
        (!day && All.TryGetValue(sky + "-night", out var night)) || All.TryGetValue(sky, out night) ? night : null;
}

public sealed class WeatherTile : FrameworkElement
{
    public static readonly DependencyProperty FaceProperty = Register(nameof(Face), typeof(DashFace));
    public static readonly DependencyProperty SizeNameProperty = Register(nameof(SizeName), typeof(string));

    private const double LineHeight = 1.32, MinFont = 8.5;

    public DashFace? Face
    {
        get => (DashFace?)GetValue(FaceProperty);
        set => SetValue(FaceProperty, value);
    }

    /// <summary>設定の大きさ(small・wide・large。null は種類に任せる = small と同じ)。</summary>
    public string? SizeName
    {
        get => (string?)GetValue(SizeNameProperty);
        set => SetValue(SizeNameProperty, value);
    }

    /// <summary>時間ごと・日ごとの 1 列。</summary>
    private sealed record Column(string Head, string Sky, bool Day, string Main, string? Pop);

    private static DependencyProperty Register(string name, Type type) =>
        DependencyProperty.Register(name, type, typeof(WeatherTile), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(0, 3, ActualWidth, Math.Max(0, ActualHeight - 3));
        if (Face is not { Weather: { } w } face || area.Width < 24 || area.Height < 16)
        {
            return;
        }

        var now = area;
        if (SizeName == "large" && w.Days is { Count: > 0 } days && area.Height >= 70)
        {
            var below = Math.Min(area.Height * 0.44, 130);
            now.Height = area.Height - below - 8;
            dc.DrawRectangle(Paint.Of("LineBrush"), null, new Rect(area.X, now.Bottom + 4, area.Width, 1));
            Columns(dc, new Rect(area.X, now.Bottom + 9, area.Width, below - 1), 5, [.. days.Select(d => new Column(DayName(d.Date), d.Sky, true, $"{d.Hi}° / {d.Lo}°", Percent(d.Pop)))]);
        }

        if (SizeName is "wide" or "large" && w.Hours is { Count: > 0 } hours && area.Width >= 150)
        {
            var beside = area.Width * 0.54;
            Columns(dc, new Rect(area.Right - beside, area.Y, beside, now.Height), 3, [.. hours.Select(h => new Column(h.At, h.Sky, Daytime(h.At), $"{h.Temp}°", Percent(h.Pop)))]);
            dc.DrawRectangle(Paint.Of("LineBrush"), null, new Rect(area.Right - beside - 1, area.Y + 2, 1, Math.Max(0, now.Height - 4)));
            now.Width = area.Width - beside - 8;
        }

        Now(dc, now, face, w);
    }

    /// <summary>今: 空の絵と気温。その下に、入るだけ「空のようす」「最高 / 最低 降水確率」「場所」(先に残すのは最高と最低)。</summary>
    private static void Now(DrawingContext dc, Rect at, DashFace face, DashWeather w)
    {
        var font = Math.Clamp(Math.Min(at.Height * 0.125, at.Width * 0.095), 9.5, 17);
        var span = w is { Hi: { } hi, Lo: { } lo } ? $"{hi}° / {lo}°" : null;
        string Range(string? pop) => string.Join("  ", new[] { span, pop }.Where(x => x is not null));
        var range = Range(w.Pop is { } p ? Strings.Format("Weather_Pop", p) : null);
        if (Text(range, "UiFont", FontWeights.Normal, font, "TextBrush").Width > at.Width)
        {
            range = Range(Percent(w.Pop)); // 「降水」の字を省いて、数を全部見せる
        }

        var line = font * LineHeight;
        var room = (int)Math.Floor((at.Height - 28) / line); // 絵と気温に、少なくとも 28
        string?[] lines = [room >= 2 ? WeatherSky.Text(w.Now, Strings.Culture.TwoLetterISOLanguageName == "en") : null, room >= 1 ? range : null, room >= 3 ? w.Place : null];
        var shown = lines.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
        var top = Math.Min(at.Height - (shown.Count * line), 84);
        var icon = WeatherIcons.Of(w.Now, w.Day);
        var side = icon is null ? 0 : Math.Min(top, at.Width * 0.4);
        var y = at.Y + ((at.Height - top - (shown.Count * line)) / 2); // 広い升では真ん中に
        Draw(dc, icon, new Rect(at.X, y + ((top - side) / 2), side, side));

        var left = at.X + side + (side > 0 ? 5 : 0);
        var number = Text(face.Big ?? "", "MonoFont", FontWeights.SemiBold, Math.Clamp(top * 0.72, 14, 58), "TextBrush");
        var unit = Text(face.Unit ?? "", "UiFont", FontWeights.Normal, Math.Clamp(top * 0.32, 9.5, 26), "TextMutedBrush");
        var by = Math.Min(1, (at.Right - left) / (number.Width + 2 + unit.Width));
        dc.PushTransform(new MatrixTransform(by, 0, 0, by, left, y + ((top - (number.Height * by)) / 2)));
        dc.DrawText(number, new Point(0, 0));
        dc.DrawText(unit, new Point(number.Width + 2, number.Baseline - unit.Baseline));
        dc.Pop();

        y += top;
        foreach (var text in shown)
        {
            Fit(dc, text, font, text == range ? "TextBrush" : "TextMutedBrush", new Rect(at.X, y, at.Width, line), center: false);
            y += line;
        }
    }

    /// <summary>列を並べる: 見出し・絵・気温・降水確率。低ければ降水確率から、狭ければ後ろの列から省く。unit は 1 列に要る幅(字の大きさの倍)。</summary>
    private static void Columns(DrawingContext dc, Rect at, double unit, IReadOnlyList<Column> columns)
    {
        const double sky = 1.75;
        var tall = (3 * LineHeight) + sky;
        var pops = at.Height / tall >= MinFont && columns.Any(c => c.Pop is not null);
        var font = Math.Clamp(Math.Min(at.Height / (pops ? tall : tall - LineHeight), at.Width / columns.Count / unit), MinFont, 15);
        var count = Math.Clamp((int)(at.Width / (font * unit)), 1, columns.Count);
        var (wide, line) = (at.Width / count, font * LineHeight);
        var top = at.Y + Math.Max(0, (at.Height - (line * (pops ? 3 : 2)) - (font * sky)) / 2);
        for (var i = 0; i < count; i++)
        {
            var c = columns[i];
            var x = at.X + (i * wide);
            Fit(dc, c.Head, font * 0.92, "TextMutedBrush", new Rect(x, top, wide, line), center: true);
            Draw(dc, WeatherIcons.Of(c.Sky, c.Day), new Rect(x + ((wide - (font * sky)) / 2), top + line, font * sky, font * sky));
            Fit(dc, c.Main, font, "TextBrush", new Rect(x, top + line + (font * sky), wide, line), center: true);
            if (pops && c.Pop is { } pop)
            {
                Fit(dc, pop, font * 0.92, "BtnBlueInk", new Rect(x, top + (2 * line) + (font * sky), wide, line), center: true);
            }
        }
    }

    private static void Draw(DrawingContext dc, IReadOnlyList<(Geometry Shape, string Token)>? icon, Rect at)
    {
        if (icon is null || at.Width <= 0)
        {
            return;
        }

        var scale = at.Width / 24;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, at.X, at.Y));
        foreach (var (shape, token) in icon)
        {
            dc.DrawGeometry(null, WeatherIcons.PenOf(token, at.Width), shape);
        }

        dc.Pop();
    }

    /// <summary>1 行。入らなければ 8 割まで小さくし、それでも入らなければ「…」。</summary>
    private static void Fit(DrawingContext dc, string text, double size, string token, Rect at, bool center)
    {
        var t = Text(text, "UiFont", FontWeights.Normal, size, token);
        if (t.Width > at.Width)
        {
            t = Text(text, "UiFont", FontWeights.Normal, Math.Max(MinFont, size * Math.Max(0.8, at.Width / t.Width)), token);
            (t.MaxTextWidth, t.MaxLineCount, t.Trimming) = (Math.Max(1, at.Width), 1, TextTrimming.CharacterEllipsis);
        }

        dc.DrawText(t, new Point(center ? at.X + Math.Max(0, (at.Width - t.Width) / 2) : at.X, at.Y + ((at.Height - t.Height) / 2)));
    }

    private static FormattedText Text(string text, string font, FontWeight weight, double size, string token) =>
        new(text, Strings.Culture, FlowDirection.LeftToRight, new Typeface((FontFamily)Application.Current.FindResource(font), FontStyles.Normal, weight, FontStretches.Normal), size, Paint.Of(token), 1.0);

    internal static string? Percent(int? pop) => pop is { } p ? p.ToString(CultureInfo.InvariantCulture) + "%" : null;

    /// <summary>曜日(その場所の日付「yyyy-MM-dd」から)。</summary>
    internal static string DayName(string date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("ddd", Strings.Culture) : date;

    /// <summary>時間ごとの絵の昼と夜(仮決め: 6 時から 17 時台が昼。予報の時間ごとには、昼夜の印が無い)。</summary>
    internal static bool Daytime(string at) => !int.TryParse(at.Split(':')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h) || h is >= 6 and < 18;
}
