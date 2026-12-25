// 端末のパネルの鍵 1 つの中身の大きさ(記号・ラベル・値・行の数・縮め方)。端末の Sizes.kt の Fit と KeyFit を写した物で、PC の下絵が同じ所で折り返すために使う。
// 端末と同じ単精度で計算する。例は docs\test-vectors の key-fit.json と value-fit.json(直す時は端末の方と一緒に)。
namespace DeskSlate.Core;

/// <summary>
/// 数はどれも dp。Lines はラベルの行の数。Value は小さい字(値のある鍵のラベル。値そのものは、ここから ValueFit で大きくする)。
/// Inner は面の中の幅、Room は高さ。
/// </summary>
public readonly record struct KeyFit(float Inner, float Room, float Icon, float Label, float Value, float Gap, int Lines)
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
        return new(w - (2 * Pad), h - Frame, icon, label, value, gap, Math.Clamp((int)(rest / (label * Line)), 1, 2));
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

    /// <summary>幅 width に入る字の大きさ(max まで)。</summary>
    public static float Size(float units, float width, float max) => units <= 0f ? max : Math.Min(max, width * 0.98f / units);
}

/// <summary>
/// 値(時計・残り時間・使用率など)のある鍵の中身(dp): 値が主役で、ラベル(Label。無ければ 0)はその下に小さく。
/// 記号(Icon。0 なら出さない)は値の上に、低い升では左に置く(Beside)。
/// </summary>
public readonly record struct ValueFit(float Value, float Label, float Icon, bool Beside)
{
    /// <summary>値の字の大きさに対する行の高さ。下の縁の線のために空ける高さ。</summary>
    public const float Line = 1.1f, Foot = 8f;

    private const float MinIcon = 18f;
    private const float MinUnits = 2.4f; // これより短い値は、同じ大きさに出す(「9%」と「100%」で字が跳ねないように)

    /// <summary>units は値の幅(KeyFit.Units)。</summary>
    public static ValueFit Of(KeyFit k, float units, bool label, bool icon)
    {
        var u = Math.Max(units, MinUnits);
        var name = label ? k.Value : 0f;
        var room = k.Room - (name * KeyFit.Line) - Foot;
        var most = k.Value * (icon ? 2.5f : 3.2f);
        var free = Math.Max(k.Value, KeyFit.Size(u, k.Inner, Math.Min(most, room / Line)));
        if (!icon)
        {
            return new(free, name, 0f, false);
        }

        var glyph = Math.Max(MinIcon, k.Icon * 0.6f);
        var under = (room - glyph - (k.Gap / 2)) / Line;
        var above = under >= k.Value ? Math.Max(k.Value, KeyFit.Size(u, k.Inner, Math.Min(most, under))) : 0f;
        var side = KeyFit.Size(u + 1.3f, k.Inner, Math.Min(most, room / Line));
        return above > 0f && above >= side ? new(above, name, glyph, false)
            : side >= k.Value ? new(side, name, side * 0.95f, true)
            : new(free, name, 0f, false);
    }
}

/// <summary>音量のつまみの鍵の中身(dp)。Radius は目盛りの輪の外の半径、Number は中の数字、Glyph はその下の記号。</summary>
public readonly record struct DialFit(float Radius, float Number, float Glyph)
{
    /// <summary>輪の中心から、その下のラベルまで(輪の半径に対する割合)と、つまみの半径。</summary>
    public const float Foot = 0.8f, Knob = 0.7f;

    private const float Min = 34f, Max = 98f;
    private const float Air = 0.94f; // 輪と鍵の縁の間を空ける

    /// <summary>輪の中の、数字と記号を合わせた高さ。</summary>
    public float Middle => (Number * ValueFit.Line) + Glyph;

    /// <summary>輪が入らない低い升と細い升では null(値の鍵と同じ形にする)。</summary>
    public static DialFit? Of(KeyFit k, bool label)
    {
        var r = Math.Min(Math.Min(k.Inner / 2, (k.Room - (label ? k.Label * KeyFit.Line : 0f)) / (1 + Foot)), Max);
        return r < Min ? null : new(r * Air, r * Air * 0.5f, r * Air * 0.36f);
    }
}
