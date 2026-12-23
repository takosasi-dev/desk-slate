// ダッシュボードの升目の置き方(2026-12-22): 列の数の決め方と、穴を残さない詰め方。端末の DashGrid.kt と同じ決めで、PC の画面の下見に使う。
// 共通の例は docs\test-vectors\dash-packing.json(どちらの実装とも別に書いた物で作った)。変える時は両方と例を一緒に直す。
namespace DeskSlate.Core;

/// <summary>タイルの置き場所(升目の数)。</summary>
public readonly record struct DashCell(int X, int Y, int W, int H);

public static class DashPacking
{
    /// <summary>升目の間・1 升の最小の幅と高さ(dp)。</summary>
    public const int Gap = 12;

    public const int MinWidth = 200;
    public const int MinHeight = 148;

    public static readonly IReadOnlyList<string?> Sizes = ["small", "wide", "large"];

    /// <summary>何升使うか。size が無ければ種類で決める(1 行が長い地震の一覧と再生中の曲は横長)。</summary>
    public static (int W, int H) Span(string kind, string? size) => size switch
    {
        "small" => (1, 1),
        "wide" => (2, 1),
        "large" => (2, 2),
        _ => kind is "quakeList" or "media" ? (2, 1) : (1, 1),
    };

    /// <summary>
    /// 並びの順に、上の行の左から空いている所へ置き、余った空きは左の物を右へ、次に上の物を下へ伸ばして埋める(4 列までなら穴は残らない)。
    /// 帯(quakeBanner)は升目に置かない(null)。
    /// </summary>
    public static (IReadOnlyList<DashCell?> Cells, int Rows) Place(IReadOnlyList<(string Kind, string? Size)> tiles, int cols)
    {
        var used = new HashSet<(int X, int Y)>();
        bool Free(int x, int y, int w, int h)
        {
            for (var j = y; j < y + h; j++)
            {
                for (var i = x; i < x + w; i++)
                {
                    if (i >= cols || used.Contains((i, j)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        void Take(int x, int y, int w, int h)
        {
            for (var j = y; j < y + h; j++)
            {
                for (var i = x; i < x + w; i++)
                {
                    used.Add((i, j));
                }
            }
        }

        var cells = new DashCell?[tiles.Count];
        for (var k = 0; k < tiles.Count; k++)
        {
            if (tiles[k].Kind == "quakeBanner")
            {
                continue;
            }

            var (w, h) = Span(tiles[k].Kind, tiles[k].Size);
            w = Math.Min(w, cols);
            var at = 0;
            while (!Free(at % cols, at / cols, w, h))
            {
                at++;
            }

            Take(at % cols, at / cols, w, h);
            cells[k] = new(at % cols, at / cols, w, h);
        }

        var rows = cells.Max(c => c?.Y + c?.H) ?? 0;
        for (var k = 0; k < cells.Length; k++)
        {
            while (cells[k] is { } c && c.X + c.W < cols && Free(c.X + c.W, c.Y, 1, c.H))
            {
                Take(c.X + c.W, c.Y, 1, c.H);
                cells[k] = c with { W = c.W + 1 };
            }
        }

        for (var k = 0; k < cells.Length; k++)
        {
            while (cells[k] is { } c && c.Y + c.H < rows && Free(c.X, c.Y + c.H, c.W, 1))
            {
                Take(c.X, c.Y + c.H, c.W, 1);
                cells[k] = c with { H = c.H + 1 };
            }
        }

        return (cells, rows);
    }

    /// <summary>
    /// 列の数: 1 画面に収まる中で、1 升が 4:3 に近く、伸ばして埋める升の少ない物(1 升余るごとに 300 と数える。同じなら列の多い方)。
    /// どう並べても収まらなければ、入るだけの列(縦に流れる)。
    /// </summary>
    public static int Columns(IReadOnlyList<(string Kind, string? Size)> tiles, int widthDp, int heightDp)
    {
        var most = Math.Max(1, (widthDp + Gap) / (MinWidth + Gap));
        var fit = Math.Max(1, (heightDp + Gap) / (MinHeight + Gap));
        var spans = tiles.Where(t => t.Kind != "quakeBanner").Select(t => Span(t.Kind, t.Size)).ToList();
        var (best, bestScore) = (most, int.MaxValue);
        for (var cols = 1; cols <= most; cols++)
        {
            var rows = Place(tiles, cols).Rows;
            if (rows > fit)
            {
                continue;
            }

            var w = (widthDp - (Gap * (cols - 1))) / cols;
            var h = (heightDp - (Gap * (rows - 1))) / Math.Max(1, rows);
            var spare = (cols * rows) - spans.Sum(s => Math.Min(s.W, cols) * s.H);
            var score = Math.Abs((3 * w) - (4 * h)) + (300 * spare);
            if (score <= bestScore)
            {
                (best, bestScore) = (cols, score);
            }
        }

        return best;
    }
}
