// 音の高さの柱(ミキサーの卓): 高さの計算・見せている高さの動き(上がりはすぐ、下がりはゆっくり)・24 段の灯を描く部品。
// 決めは端末(MixerPadLogic.kt の Meter と MeterBoard)と同じ。時刻は引数でもらう。
// 毎秒何十回も描くので、凍らせたブラシだけを使い、点く段の数が変わった時だけ描き直す。
using System.Windows;
using System.Windows.Media;

namespace DeskSlate.App;

/// <summary>音の高さの目盛り: ピーク(音量を掛ける前)× 音量を dB に直す。</summary>
internal static class Meter
{
    /// <summary>見せる幅(dB)。これより小さい音は底。</summary>
    public const float RangeDb = 48f;

    /// <summary>1 ms に下がる量(いっぱいの高さを 1 として。約 0.8 秒で底まで)。</summary>
    public const float FallPerMs = 0.0012f;

    /// <summary>1 回に進める時間の上限(描き手が止まっていた後に、一気に落とさない)。</summary>
    public const long MaxStepMs = 100;

    /// <summary>0〜1 の高さ。peak は 0〜1、volume は 0〜100。</summary>
    public static float Height(float peak, int volume)
    {
        var v = Math.Clamp(peak, 0f, 1f) * Math.Clamp(volume, 0, 100) / 100f;
        return v > 0f ? Math.Clamp(1f + (20f * MathF.Log10(v) / RangeDb), 0f, 1f) : 0f; // 数でない値(NaN)も底
    }
}

/// <summary>見せている音の高さ(行の Key → 0〜1)。届いたら Push、描く側が Advance で進めて Shown を読む。</summary>
internal sealed class MeterBoard
{
    private readonly Dictionary<string, float> _target = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _now = new(StringComparer.OrdinalIgnoreCase);
    private long _at;

    /// <summary>動いている高さが無い(次に届くまで描き直さなくてよい)。</summary>
    public bool Still => _target.All(t => Shown(t.Key) == t.Value);

    public float Shown(string key) => _now.GetValueOrDefault(key);

    /// <summary>届いた高さ。無い行の高さは捨てる。</summary>
    public void Push(IReadOnlyDictionary<string, float> heights)
    {
        _target.Clear();
        foreach (var (key, height) in heights)
        {
            _target[key] = height;
        }

        foreach (var gone in _now.Keys.Where(k => !_target.ContainsKey(k)).ToList())
        {
            _now.Remove(gone);
        }
    }

    /// <summary>t ms まで進める。</summary>
    public void Advance(long t)
    {
        var fall = Math.Clamp(t - _at, 0, Meter.MaxStepMs) * Meter.FallPerMs;
        _at = t;
        foreach (var (key, target) in _target)
        {
            _now[key] = Math.Max(target, Shown(key) - fall);
        }
    }

    /// <summary>届いた高さをそのまま見せる(動きを切っている時)。</summary>
    public void Snap()
    {
        foreach (var (key, target) in _target)
        {
            _now[key] = target;
        }
    }
}

/// <summary>24 段の灯の柱(1 段 2 dB)。点いていない段も暗い段として見える。</summary>
internal sealed class LevelMeter : FrameworkElement
{
    public const int Segments = 24;

    /// <summary>1 段の送り(灯 5px + すき間 2px)。</summary>
    private const double Pitch = 7, Gap = 2;

    public LevelMeter()
    {
        Width = 10;
        Height = (Segments * Pitch) - Gap;
        IsHitTestVisible = false;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); // 拡大率 125 % などでも段の縁をぼかさない
    }

    /// <summary>点いている段の数。</summary>
    public int Lit { get; private set; }

    public static int LitOf(float height) => (int)Math.Round(height * Segments, MidpointRounding.AwayFromZero);

    /// <summary>下から i 番目(0 から)の段の色: 75 % まで Accent、94 % まで Warning、その上は Danger。</summary>
    public static string TokenOf(int i) => ((i + 1.0) / Segments) switch { <= 0.75 => "AccentBrush", <= 0.94 => "WarningBrush", _ => "DangerBrush" };

    public void Show(float height)
    {
        var lit = LitOf(height);
        if (lit != Lit)
        {
            Lit = lit;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        for (var i = 0; i < Segments; i++)
        {
            var seg = new Rect(0, ((Segments - 1 - i) * Pitch), ActualWidth, Pitch - Gap);
            drawingContext.DrawRectangle(Paint.Of(i < Lit ? TokenOf(i) : "LineBrush"), null, seg);
        }
    }
}

/// <summary>Theme.xaml の色を凍らせた形で引く。凍らせていないブラシを毎コマ使うと、WPF の内側の一覧が伸び続けて重くなる。</summary>
internal static class Paint
{
    private static readonly Dictionary<string, Brush> Brushes = [];
    private static readonly Dictionary<(string Token, double Thickness), Pen> Pens = [];

    public static Brush Of(string token)
    {
        if (!Brushes.TryGetValue(token, out var brush))
        {
            Brushes[token] = brush = (Brush)((Brush)Application.Current.FindResource(token)).GetAsFrozen();
        }

        return brush;
    }

    public static Pen Line(string token, double thickness)
    {
        if (!Pens.TryGetValue((token, thickness), out var pen))
        {
            Pens[(token, thickness)] = pen = (Pen)new Pen(Of(token), thickness).GetAsFrozen();
        }

        return pen;
    }
}
