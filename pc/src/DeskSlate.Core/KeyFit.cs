// 端末のパネルの鍵 1 つの中身の大きさ(記号・ラベル・値・行の数・縮め方)。端末の Sizes.kt の Fit と KeyFit を写した物で、PC の下絵が同じ所で折り返すために使う。
// 端末と同じ単精度で計算する。例は docs\test-vectors\key-fit.json(直す時は端末の方と一緒に)。
namespace DeskSlate.Core;

/// <summary>
/// 数はどれも dp。Lines は値の無い時のラベルの行の数(値のある時は 1 行)。低い升で値も出す時は記号を出さない(IconWithValue が偽)。
/// Inner は面の中の幅、Room は高さ。
/// </summary>
public readonly record struct KeyFit(float Inner, float Room, float Icon, float Label, float Value, float Gap, int Lines, bool IconWithValue)
{
    public const float MinLabel = 11f;

    /// <summary>字の大きさに対する行の高さ。</summary>
    public const float Line = 1.3f;

    /// <summary>鍵の厚みと面の上下の余白。左右の余白。</summary>
    public const float Frame = 16f, Pad = 8f;

    /// <summary>升の間。</summary>
    public const float CellGap = 12f;

    /// <summary>端末のパネルの広さ(横向きの 10 型で、下に曲と音量の台が出ている時)。</summary>
    public const float PanelWidth = 916f, PanelHeight = 472f;

    /// <summary>升 1 つの広さから決める。</summary>
    public static KeyFit Of(float w, float h)
    {
        var s = Math.Clamp(Math.Min(w / 150f, h / 140f), 0.6f, 1.25f);
        var icon = 44f * s;
        var label = Math.Max(12f, 17f * s);
        var value = Math.Max(11f, 14f * s);
        var gap = 7f * s;
        var rest = h - Frame - icon - gap;
        return new(w - (2 * Pad), h - Frame, icon, label, value, gap, Math.Clamp((int)(rest / (label * Line)), 1, 2), ((label + value) * Line) + gap <= rest);
    }

    /// <summary>行と列で割った升の広さ。</summary>
    public static (float W, float H) Cell(int rows, int cols, float width = PanelWidth, float height = PanelHeight) =>
        ((width - (CellGap * (cols - 1))) / cols, (height - (CellGap * (rows - 1))) / rows);

    /// <summary>字の大きさを 1 とした幅の見積もり: 全角は 1、ほかは 0.6。</summary>
    public static float Units(string text) => (float)text.Sum(c => c >= 0x2E80 && c is not (>= '\uFF61' and <= '\uFFDC') ? 1.0 : 0.6);

    /// <summary>ラベルの字の大きさ(MinLabel まで)。1 行に少しだけ入らない時は縮めて 1 行にする(終わりの 1 字だけが次の行に落ちないように)。</summary>
    public float LabelFor(string text, int lines)
    {
        var units = Units(text);
        var one = Size(units, Inner, Label);
        return lines == 1 || one >= Math.Max(MinLabel, Label * 0.75f)
            ? Math.Max(MinLabel, one)
            : Math.Max(MinLabel, Size(units + 1, Inner * lines, Label)); // 折り返しで 1 字ぶん余る
    }

    /// <summary>ラベルも値も無い鍵の、記号の大きさ。絵(幅 px 画素)は面いっぱいの近くまで、ただし粗く見えないよう 1 画素 0.8 dp まで。</summary>
    public float Alone(int? px = null)
    {
        var side = Math.Min(Inner, Room);
        return px is { } dots ? Math.Max(Icon, Math.Min(side * 0.94f, dots * 0.8f)) : Math.Min(side * 0.6f, 120f);
    }

    private static float Size(float units, float width, float max) => units <= 0f ? max : Math.Min(max, width * 0.98f / units);
}
