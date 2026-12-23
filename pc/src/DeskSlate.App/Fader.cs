// 縦のフェーダー(ミキサーの卓): つまみを引く・溝を押す・キー・読み上げソフトの操作と、書く間隔の間引き。
// 人が動かした時だけ Moved を出す。外(端末・Windows)で変わった値は Follow で入れ、つまみが滑って付いて行く。
// ホイールでは動かさない(ページを流す時に音量が変わる事故を防ぐ)。
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DeskSlate.App;

/// <summary>
/// フェーダー 1 本の書きの間引き: 引いている間は 50 ms に 1 回まで、離したら必ず最後の値。時刻は引数でもらう。
/// Holding の間(引いている間と、最後に触って 1 秒)は、読み直した音量でつまみを戻さない。
/// </summary>
internal sealed class FaderThrottle
{
    public const long IntervalMs = 50, GraceMs = 1000;

    private int? _pending;
    private long _wroteAt = long.MinValue / 2;
    private long _holdUntil = long.MinValue;

    public bool Dragging { get; private set; }

    /// <summary>まだ書いていない値がある(間を置いて Flush を呼ぶ)。</summary>
    public bool Waiting => _pending is not null;

    /// <summary>引いて v にした。今書くなら v、まだなら null。</summary>
    public int? Move(int v, long t)
    {
        Dragging = true;
        _pending = v;
        return Flush(t);
    }

    /// <summary>キーや読み上げソフトで v にした(1 回ごとに離したのと同じ)。</summary>
    public int? Step(int v, long t)
    {
        _holdUntil = t + GraceMs;
        _pending = v;
        return Flush(t);
    }

    /// <summary>ためた値を書く時になっていれば、その値。</summary>
    public int? Flush(long t) => t - _wroteAt < IntervalMs ? null : Take(t);

    /// <summary>離した。まだ書いていない最後の値があれば、待たずにその値。</summary>
    public int? Release(long t)
    {
        if (!Dragging)
        {
            return null;
        }

        Dragging = false;
        _holdUntil = t + GraceMs;
        return Take(t);
    }

    public bool Holding(long t) => Dragging || t < _holdUntil;

    private int? Take(long t)
    {
        var v = _pending;
        _pending = null;
        _wroteAt = v is null ? _wroteAt : t;
        return v;
    }
}

/// <summary>0〜100 の縦のフェーダー。値は Value(整数)、描いているつまみの位置は Shown(外から来た値へ滑る間だけ Value と違う)。</summary>
internal sealed class Fader : RangeBase
{
    private const double CapWidth = 34, CapHeight = 18, Groove = 6;

    /// <summary>外で変わった音量へ、つまみが滑る時間。</summary>
    internal static readonly Duration Glide = new(TimeSpan.FromMilliseconds(180));

    private static readonly DependencyProperty ShownProperty =
        DependencyProperty.Register(nameof(Shown), typeof(double), typeof(Fader), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>消音中・動いていないアプリ: 溝の塗りを色なしにする。</summary>
    public static readonly DependencyProperty DimProperty =
        DependencyProperty.Register(nameof(Dim), typeof(bool), typeof(Fader), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _outside; // Follow の最中(人の操作と取り違えない)
    private double _grip;  // つかんだ所と、つまみの真ん中のずれ

    static Fader() => ValueProperty.OverrideMetadata(typeof(Fader), new FrameworkPropertyMetadata(0.0, null, (_, v) => Math.Clamp(Math.Round((double)v), 0, 100)));

    public Fader()
    {
        Maximum = 100;
        SmallChange = 2;
        LargeChange = 10;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>人が動かした(引いた・溝を押した・キー・読み上げソフト)。</summary>
    internal event Action? Moved;

    /// <summary>引いていた手を離した。</summary>
    internal event Action? Dropped;

    internal bool Dragging { get; private set; }

    public bool Dim
    {
        get => (bool)GetValue(DimProperty);
        set => SetValue(DimProperty, value);
    }

    internal double Shown
    {
        get => (double)GetValue(ShownProperty);
        private set => SetValue(ShownProperty, value);
    }

    /// <summary>外で変わった値へ付いて行く。glide なら、つまみが滑る。</summary>
    internal void Follow(double value, bool glide = false)
    {
        var from = Value;
        _outside = true;
        Value = value;
        _outside = false;
        if (Value == from)
        {
            return;
        }

        if (glide)
        {
            BeginAnimation(ShownProperty, new DoubleAnimation(Value, Glide) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        else
        {
            Put();
        }
    }

    /// <summary>つまみを今の値の所に置く(滑っている途中でも)。</summary>
    private void Put()
    {
        BeginAnimation(ShownProperty, null);
        Shown = Value;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (!_outside)
        {
            Put();
            Moved?.Invoke();
        }
    }

    // ----- つまみを引く・溝を押す(窓なしの確かめは Grab・DragTo・LetGo を直に呼ぶ) -----

    /// <summary>値のある所の、上からの高さ(つまみの真ん中)。</summary>
    internal double CenterOf(double value) => Top + ((100 - value) / 100 * Length);

    private const double Top = (CapHeight / 2) + 1;

    private double Length => Math.Max(1, ActualHeight - (2 * Top));

    /// <summary>y を押した。つまみの上ならその場でつかみ(跳ばない)、溝ならそこへ動かす。</summary>
    internal void Grab(double y)
    {
        Put();
        Dragging = true;
        var off = y - CenterOf(Value);
        _grip = Math.Abs(off) <= CapHeight / 2 ? off : 0;
        DragTo(y);
        InvalidateVisual();
    }

    internal void DragTo(double y) => Value = 100 - ((y - _grip - Top) / Length * 100);

    internal void LetGo()
    {
        if (Dragging)
        {
            Dragging = false;
            InvalidateVisual();
            Dropped?.Invoke();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Grab(e.GetPosition(this).Y);
        Focus();
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Dragging)
        {
            DragTo(e.GetPosition(this).Y);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        LetGo();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        LetGo(); // 別の窓に取られた・引いている間にアプリが終わって押せなくなった
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double? to = e.Key switch
        {
            Key.Up or Key.Right => Value + SmallChange,
            Key.Down or Key.Left => Value - SmallChange,
            Key.PageUp => Value + LargeChange,
            Key.PageDown => Value - LargeChange,
            Key.Home => 0,
            Key.End => 100,
            _ => null,
        };
        if (to is { } v)
        {
            Value = v;
            e.Handled = true; // 端に着いていても、ページを流さない
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>読み上げソフトには縦のスライダーとして見せる。</summary>
    private sealed class Peer(Fader owner) : RangeBaseAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.Vertical;

        protected override string GetClassNameCore() => nameof(Fader);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        var dpi = VisualTreeHelper.GetDpi(this);
        double X(double v) => Math.Round(v * dpi.DpiScaleX) / dpi.DpiScaleX;
        double Y(double v) => Math.Round(v * dpi.DpiScaleY) / dpi.DpiScaleY;
        var mid = ActualWidth / 2;

        // 全面で押せるように、透明の地を敷く
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        // 目盛り(10 ごと。0・50・100 は長い)
        for (var v = 0; v <= 100; v += 10)
        {
            var length = v % 50 == 0 ? 10 : 6;
            var brush = Paint.Of(v % 50 == 0 ? "LineHoverBrush" : "LineBrush");
            dc.DrawRectangle(brush, null, new Rect(X(mid - 9 - length), Y(CenterOf(v)), length, 1));
            dc.DrawRectangle(brush, null, new Rect(X(mid + 9), Y(CenterOf(v)), length, 1));
        }

        // 溝と、下からつまみまでの塗り
        var y = Y(CenterOf(Shown));
        dc.DrawRoundedRectangle(Paint.Of("KeyCapEdgeBrush"), null, new Rect(X(mid - (Groove / 2)), Y(Top - (Groove / 2)), Groove, Length + Groove), Groove / 2, Groove / 2);
        dc.DrawRoundedRectangle(Paint.Of(Dim || !IsEnabled ? "LineHoverBrush" : "AccentBrush"), null,
            new Rect(X(mid - (Groove / 2)) + 1, y, Groove - 2, Math.Max(0, Y(Top + Length + (Groove / 2)) - 1 - y)), 2, 2);

        // つまみ: 上の縁に光、真ん中に印の線、下に影
        var cap = new Rect(X(mid - (CapWidth / 2)), Y(y - (CapHeight / 2)), CapWidth, CapHeight);
        dc.DrawRoundedRectangle(Paint.Of("EdgeShadowBrush"), null, new Rect(cap.X, cap.Y + 2, cap.Width, cap.Height), 4, 4);
        dc.DrawRoundedRectangle(Paint.Of(Dragging || IsMouseOver ? "PressedBrush" : "KeyCapBrush"), Paint.Line(Dragging || IsMouseOver ? "AccentBrush" : "LineHoverBrush", 1),
            new Rect(cap.X + 0.5, cap.Y + 0.5, cap.Width - 1, cap.Height - 1), 4, 4);
        dc.DrawRectangle(Paint.Of("EdgeHighlightBrush"), null, new Rect(cap.X + 4, cap.Y + 1, cap.Width - 8, 1));
        dc.DrawRectangle(Paint.Of(Dim || !IsEnabled ? "TextMutedBrush" : "TextBrush"), null, new Rect(cap.X + 5, cap.Y + (CapHeight / 2) - 1, cap.Width - 10, 2));
    }
}
