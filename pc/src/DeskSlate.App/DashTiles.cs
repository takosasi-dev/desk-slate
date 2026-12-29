// ダッシュボードの編集の部品(画面から切り離して、窓なしで確かめる物): 種類の記号、端末と同じ書き方の値、下絵の升目の置き場所と、引いた時・矢印を押した時の行き先。
// 値の書き方は端末の DashLogic.kt の DashFormat.face、升目の置き方は Core の DashPacking(端末の DashGrid と共通の例で確かめてある)と同じ決め。
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>タイルの種類の記号(Segoe Fluent Icons と Segoe MDL2 Assets の両方にある符号位置だけ)。</summary>
internal static class DashKinds
{
    public const string ClockGlyph = "\uE823";
    public const string MemoryGlyph = "\uE964";
    public const string DiskGlyph = "\uEDA2";
    public const string NetGlyph = "\uE968";
    public const string BatteryGlyph = "\uE856";
    public const string GpuGlyph = "\uE7F4";
    public const string TempGlyph = "\uE9CA";
    public const string FanGlyph = "\uE895";
    public const string ExtGlyph = "\uEA86";
    public const string WeatherGlyph = "\uE753";
    public const string EarlierGlyph = "\uE76B";
    public const string LaterGlyph = "\uE76C";

    public static string GlyphOf(string kind) => kind switch
    {
        "clock" => ClockGlyph,
        "cpu" => Glyphs.Sensor,
        "memory" => MemoryGlyph,
        "disk" => DiskGlyph,
        "net" => NetGlyph,
        "battery" => BatteryGlyph,
        "gpu" => GpuGlyph,
        "cpuTemp" or "gpuTemp" => TempGlyph,
        "fan" => FanGlyph,
        "monitor" => Glyphs.Monitor,
        "quakeList" => Glyphs.Quake,
        "quakeBanner" => Glyphs.Warning,
        "media" => Glyphs.Media,
        "weather" => WeatherGlyph,
        _ => ExtGlyph,
    };
}

/// <summary>
/// 下絵のタイルに出す物。Big と Unit を大きく、Lines を下に小さく(Big が無ければ上から読む)、Meter は棒の長さ(0〜1。無ければ null)。
/// Weather があれば、Big と Unit のほかは WeatherTile が絵で描く(Lines は読み上げの文)。State が warn・bad なら縁を太くし、StateText(注意・異常)を添える(色だけで分けない)。
/// </summary>
public sealed record DashFace(string Title, string? Big, string? Unit, string Lines, double? Meter, string State, string StateText, DashWeather? Weather = null)
{
    public bool HasWeather => Weather is not null;

    public static readonly DashFace Empty = new("", null, null, "", null, "unknown", "");

    /// <summary>端末の書き方で、今の値を文字にする。時計だけは PC の今の時刻(端末は自分の時計で出す)。</summary>
    internal static DashFace Of(DashTile tile, DashTileData? data, DateTime now)
    {
        var state = data?.State ?? "unknown";
        var text = string.Join('\n', (data?.Text ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        // 監視は 1 行目が「正常」「異常」、曲は止めている間も unknown、帯は文そのものが知らせなので、札を重ねない
        var mark = state is "warn" or "bad" && tile.Kind is not ("monitor" or "media" or "quakeBanner") ? Strings.Get("Dash_State_" + state) : "";
        DashFace Make(string? big, string? unit, string lines, double? meter = null) =>
            new(tile.Title.Length > 0 ? tile.Title : DashboardView.KindName(tile.Kind), big, big is null ? null : unit, lines, meter, state, mark);

        if (tile.Kind == "clock")
        {
            return Make(now.ToString("HH:mm", CultureInfo.InvariantCulture), null, now.ToString("M'/'d ddd", Strings.Culture));
        }

        if (tile.Kind == "quakeBanner")
        {
            return Make(null, null, text.Length > 0 ? text : Strings.Get("KindLine_quakeBanner"));
        }

        if (state is "unknown" or "unavailable" && text.Length == 0 && data?.Value is null)
        {
            return Make(null, null, Strings.Get("Dash_Checking"));
        }

        if (state == "unavailable")
        {
            return Make(null, null, text);
        }

        var whole = data?.Value is { } v ? Math.Floor(v + 0.5).ToString("0", CultureInfo.InvariantCulture) : "—"; // 端末(roundToLong)と同じ丸め。-0.4 は「0」
        switch (tile.Kind)
        {
            case "cpu" or "gpu" or "memory" or "battery" or "disk":
                return Make(whole, tile.Unit ?? "%", text, data?.Value is { } p ? Math.Clamp(p / 100, 0, 1) : null);
            case "cpuTemp" or "gpuTemp":
                return Make(whole, tile.Unit ?? "\u2103", text);
            case "fan":
                return Make(whole, tile.Unit ?? "rpm", text);
            case "net":
                var down = text.IndexOf('↓', StringComparison.Ordinal); // 「↑ 1.2 MB/s ↓ 3.4 MB/s」を 2 行に
                return Make(null, null, down > 0 ? text[..down].TrimEnd() + "\n" + text[down..] : text);
            case "monitor": // 1 行目は「正常」「異常」「不明」の言葉。残りは理由
                var cut = text.IndexOf('\n', StringComparison.Ordinal);
                return Make(cut < 0 ? text : text[..cut], null, cut < 0 ? "" : text[(cut + 1)..]);
            case "quakeList" or "media":
                return Make(null, null, text);
            case "weather":
                return Make(whole, tile.Unit ?? "°C", Spoken(text, data?.Weather)) with { Weather = data?.Weather };
            default: // 外部タイル: 値があれば大きく、文は下に。整数はそのまま、ほかは小数 1 桁
                var number = data?.Value is { } n ? n.ToString(n == Math.Floor(n) ? "0" : "0.0", CultureInfo.InvariantCulture) : text.Length == 0 ? "—" : null;
                return Make(number, data?.Value is null ? null : tile.Unit, text);
        }
    }

    /// <summary>天気を読み上げる文: 空のようす、場所、今日の最高と最低、数時間先、明日からの日。</summary>
    private static string Spoken(string sky, DashWeather? w)
    {
        if (w is null)
        {
            return sky;
        }

        var english = Strings.Culture.TwoLetterISOLanguageName == "en";
        string Pop(int? pop) => pop is { } p ? " " + Strings.Format("Weather_Pop", p) : "";
        return string.Join('\n', new[] { sky, w.Place, w is { Hi: { } hi, Lo: { } lo } ? Strings.Format("Weather_SayRange", hi, lo) + Pop(w.Pop) : Pop(w.Pop).Trim() }
            .Concat((w.Hours ?? []).Select(h => $"{h.At} {WeatherSky.Text(h.Sky, english)} {h.Temp}°{Pop(h.Pop)}"))
            .Concat((w.Days ?? []).Select(d => $"{WeatherTile.DayName(d.Date)} {WeatherSky.Text(d.Sky, english)} {Strings.Format("Weather_SayRange", d.Hi, d.Lo)}{Pop(d.Pop)}"))
            .Where(x => !string.IsNullOrEmpty(x)));
    }
}

/// <summary>
/// 下絵のタイル 1 つ。並べ替えても値が変わっても同じ物を使い、変わった所だけを知らせる(作り直すと、押している最中の部品とフォーカスが外れる)。
/// </summary>
public sealed class DashTileCell(string id, string kind) : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs All = new("");
    private DashFace _v = DashFace.Empty;
    private Rect _box;
    private bool _dragging;
    private int _number, _count;
    private string? _size;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => id;

    public string Kind => kind;

    public string Glyph => DashKinds.GlyphOf(kind);

    /// <summary>緊急地震速報の帯(升目に入らず、上に出る)。</summary>
    public bool Strip => kind == "quakeBanner";

    /// <summary>端末へ送る ID(値を引く鍵。外部タイルは選び直すと変わる)。</summary>
    internal string WireId { get; set; } = "";

    /// <summary>設定の大きさ(small・wide・large。null は種類に任せる)。</summary>
    public string? Size
    {
        get => _size;
        set => Set(ref _size, value);
    }

    public DashFace V
    {
        get => _v;
        set => Set(ref _v, value);
    }

    /// <summary>下絵の中の置き場所。</summary>
    public Rect Box
    {
        get => _box;
        set => Set(ref _box, value);
    }

    /// <summary>引いている(ポインターに付いて動く)。</summary>
    public bool Dragging
    {
        get => _dragging;
        set => Set(ref _dragging, value);
    }

    /// <summary>並びの何番目か(1 から)と、全部の数。読み上げに使う。</summary>
    public int Number
    {
        get => _number;
        set => Set(ref _number, value);
    }

    public int Count
    {
        get => _count;
        set => Set(ref _count, value);
    }

    // 字の大きさは升の高さから(端末は升に合わせて大きくする)
    public double BigSize => Math.Clamp(_box.Height * 0.24, 17, 64);

    public double UnitSize => Math.Max(10, BigSize * 0.5);

    public double NoteSize => _box.Height switch { >= 200 => 16, >= 120 => 12.5, _ => 11 };

    public double TitleSize => _box.Height >= 200 ? 13 : 11;

    /// <summary>読み上げの名前(題と種類)と、状態(値・文・注意)。</summary>
    public string Name => _v.Title == DashboardView.KindName(kind) ? _v.Title : $"{_v.Title}, {DashboardView.KindName(kind)}";

    public string Status => string.Join(' ', new[] { _v.StateText, _v.Big + _v.Unit, _v.Lines.Replace('\n', ' ') }.Where(x => x.Length > 0));

    private void Set<T>(ref T field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, All);
        }
    }
}

/// <summary>下絵の置き方。Boxes は渡した並びの順、Height は全体の高さ、Fold は端末の 1 画面に入り切る段と、流さないと見えない段の間(入り切る時は無し)。</summary>
internal sealed record BoardPlan(IReadOnlyList<Rect> Boxes, double Height, double? Fold);

internal static class TileBoard
{
    /// <summary>下絵にする端末の画面の広さ(dp)。10 型の横向きから、左のレールと上の 1 行を除いた所。</summary>
    public const int ScreenWidth = 916, ScreenHeight = 560;

    /// <summary>緊急地震速報の帯の高さと、その下の間(画面の px)。</summary>
    public const double StripHeight = 30, StripGap = 6;

    /// <summary>端末と同じ詰め方で、width に縮めて置く。帯は升目に入れず、その上に並べる。</summary>
    public static BoardPlan Arrange(IReadOnlyList<(string Kind, string? Size)> tiles, double width)
    {
        var scale = width / ScreenWidth;
        var cols = DashPacking.Columns(tiles, ScreenWidth, ScreenHeight);
        var (cells, rows) = DashPacking.Place(tiles, cols);
        const double gap = DashPacking.Gap;
        var w = (ScreenWidth - (gap * (cols - 1))) / cols;
        var h = Math.Max(DashPacking.MinHeight, (ScreenHeight - (gap * (rows - 1))) / Math.Max(1, rows));
        var top = cells.Count(c => c is null) * (StripHeight + StripGap);
        double Px(double dp) => Math.Round(dp * scale); // 端を画素にそろえる(線がにじまない)
        var strips = 0;
        var boxes = cells.Select(c => c is { } p
            ? new Rect(new Point(Px(p.X * (w + gap)), top + Px(p.Y * (h + gap))), new Point(Px(((p.X + p.W) * (w + gap)) - gap), top + Px(((p.Y + p.H) * (h + gap)) - gap)))
            : new Rect(0, strips++ * (StripHeight + StripGap), width, StripHeight)).ToList();
        var used = (rows * (h + gap)) - gap;
        var fit = Math.Floor((ScreenHeight + gap) / (h + gap)); // 線は段の間に引く(画面の下の端そのものに引くと、途中まで見える段の文字にかかる)
        return new(boxes, top + Px(Math.Max(ScreenHeight, used)), used > ScreenHeight + 1 ? top + Px((fit * (h + gap)) - (gap / 2)) : null);
    }

    /// <summary>
    /// 落とす先: 点に一番近い升の番号。引いている間は、引き始めの置き場所を渡す(動いた後の升で決めると、入れ替わるたびに行き先が変わって揺れる)。
    /// 帯は Rect.Empty にして渡す(行き先にしない)。
    /// </summary>
    public static int Nearest(IReadOnlyList<Rect> homes, Point p)
    {
        var (best, bestFar) = (-1, double.MaxValue);
        for (var i = 0; i < homes.Count; i++)
        {
            if (homes[i].IsEmpty)
            {
                continue;
            }

            var dx = Math.Max(Math.Max(homes[i].Left - p.X, p.X - homes[i].Right), 0);
            var dy = Math.Max(Math.Max(homes[i].Top - p.Y, p.Y - homes[i].Bottom), 0);
            if ((dx * dx) + (dy * dy) is var far && far < bestFar)
            {
                (best, bestFar) = (i, far);
            }
        }

        return best;
    }

    /// <summary>
    /// 矢印・Home・End で選び替える先。左右は見えている順(上の行の左から)の前後、上下は一番近い行で横の重なりが一番大きい物。無ければ今のまま。
    /// </summary>
    public static int Toward(IReadOnlyList<Rect> boxes, int from, Key key)
    {
        if (key is Key.Left or Key.Right or Key.Home or Key.End)
        {
            var seen = Enumerable.Range(0, boxes.Count).OrderBy(i => boxes[i].Top).ThenBy(i => boxes[i].Left).ToList();
            var at = key switch { Key.Home => 0, Key.End => seen.Count - 1, Key.Left => seen.IndexOf(from) - 1, _ => seen.IndexOf(from) + 1 };
            return seen[Math.Clamp(at, 0, seen.Count - 1)];
        }

        var a = boxes[from];
        return Enumerable.Range(0, boxes.Count)
            .Select(i => (Index: i, Far: key == Key.Down ? boxes[i].Top - a.Bottom : a.Top - boxes[i].Bottom, Shared: Math.Min(a.Right, boxes[i].Right) - Math.Max(a.Left, boxes[i].Left)))
            .Where(x => x.Index != from && x.Far >= 0 && x.Shared > 0)
            .OrderBy(x => x.Far).ThenByDescending(x => x.Shared).Select(x => x.Index).DefaultIfEmpty(from).First();
    }
}

/// <summary>種類の一覧の 1 行。Off = 元になる物がまだ使えない(Line がその文)。足すことはできる。</summary>
public sealed class DashKindRow(string kind, string line, bool off)
{
    public string Kind => kind;

    public string Glyph => DashKinds.GlyphOf(kind);

    public string Name { get; } = DashboardView.KindName(kind);

    public string Line => line;

    public bool Off => off;
}

/// <summary>ページの札 1 枚。</summary>
public sealed class DashPageTab(string id) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => id;

    public string Name { get; set => Set(ref field, value); } = "";

    public bool Selected { get; set => Set(ref field, value); }

    /// <summary>前に来たらこのページを出すアプリ(無ければ空)。Tip は、札に入り切らない名前と合わせた物。</summary>
    public string Status { get; set => Set(ref field, value); } = "";

    public string Tip { get; set => Set(ref field, value); } = "";

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }
    }
}

/// <summary>外部タイルの選び 1 つ(ファイルの題 / タイルの題)。</summary>
public sealed class DashExtPick(string source, string id, string text)
{
    public string Source => source;

    public string Id => id;

    public string Text => text;
}
