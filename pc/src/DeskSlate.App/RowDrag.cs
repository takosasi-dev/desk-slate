// 引いて動かす手触りの共通部分: 絵を滑らせる(Slide)と、一覧の行の並べ替え(RowDrag。ページの一覧とマルチアクションのステップ)。
// 行き先は、引き始めた時の置き場所で決める。ほかの行は滑って場所を空け、離すと引いた行が置き場所へ滑る。
// 行の大きさはどれも同じにしておく(行のずれが、置き場所の差だけで済む)。
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DeskSlate.App;

internal static class Slide
{
    // 滑っていく先(滑っている途中は X・Y が途中の値なので、別に覚える)
    private static readonly DependencyProperty GoalProperty = DependencyProperty.RegisterAttached("Goal", typeof(object), typeof(Slide));

    /// <summary>部品の絵を、from(無ければ今見えている所)から to(置き場所からのずれ)まで滑らせる(150 ms)。もう向かっている所なら何もしない。</summary>
    public static void To(FrameworkElement? element, Vector? from, Vector to)
    {
        if (element is null)
        {
            return;
        }

        var now = element.RenderTransform as TranslateTransform;
        if (from is null && (now?.GetValue(GoalProperty) as Vector? ?? default) == to)
        {
            return;
        }

        var start = from ?? new Vector(now?.X ?? 0, now?.Y ?? 0);
        var shift = new TranslateTransform(to.X, to.Y);
        shift.SetValue(GoalProperty, to);
        element.RenderTransform = shift;
        if (Motion.Enabled)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            void Run(DependencyProperty p, double a, double b) => shift.BeginAnimation(p, new DoubleAnimation(a, b, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            Run(TranslateTransform.XProperty, start.X, to.X);
            Run(TranslateTransform.YProperty, start.Y, to.Y);
        }
    }

    /// <summary>引き始めたと見る動き。</summary>
    public static bool IsDrag(Vector by) => Math.Abs(by.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(by.Y) >= SystemParameters.MinimumVerticalDragDistance;
}

/// <summary>行の並べ替え。host は行を全部含む部品(マウスはここが受ける)、rows は今の行、pick は押しただけの時、move は並べ替えた時、lift は引き始め(行の間に開いている物を畳む)。</summary>
internal sealed class RowDrag
{
    private readonly FrameworkElement _host;
    private readonly Func<IReadOnlyList<FrameworkElement>> _rows;
    private readonly Action<int, int> _move;
    private readonly Action? _lift;
    private Point _downAt; // 押した場所(窓の中)
    private int _from = -1, _to;
    private Vector _hold; // 行の左上から見た、つまんでいる所
    private IReadOnlyList<Rect> _homes = [];

    public RowDrag(FrameworkElement host, Func<IReadOnlyList<FrameworkElement>> rows, Action<int, bool> pick, Action<int, int> move, Action? lift = null)
    {
        (_host, _rows, _move, _lift) = (host, rows, move, lift);
        host.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _downAt = e.GetPosition(null);
            if (IndexAt(e.GetPosition(host)) is var i && i >= 0 && !OnButton(e.OriginalSource as DependencyObject, rows()[i]))
            {
                e.Handled = true;
                Press(i, e.GetPosition(host));
                rows()[i].Focus();
                host.CaptureMouse();
                if (e.ClickCount == 2)
                {
                    Cancel();
                    pick(i, true);
                }
            }
        };
        host.MouseMove += (_, e) =>
        {
            if (Moving || (_from >= 0 && Slide.IsDrag(e.GetPosition(null) - _downAt)))
            {
                DragTo(e.GetPosition(host));
            }
        };
        host.MouseLeftButtonUp += (_, _) =>
        {
            var (from, moving) = (_from, Moving);
            Drop();
            if (from >= 0 && !moving)
            {
                pick(from, false);
            }
        };
        host.LostMouseCapture += (_, _) => Cancel();
    }

    /// <summary>引いている。</summary>
    public bool Moving { get; private set; }

    /// <summary>行の中の、行そのものでないボタンか文字の欄を押した(並べ替えにしない)。</summary>
    private static bool OnButton(DependencyObject? at, FrameworkElement row) => FieldKit.Up(at).TakeWhile(x => x != row).Any(x => x is ButtonBase or TextBoxBase);

    private Rect BoundsOf(FrameworkElement row) => new(row.TranslatePoint(default, _host), row.RenderSize);

    private int IndexAt(Point at) => _rows().ToList().FindIndex(r => BoundsOf(r).Contains(at));

    internal void Press(int index, Point at) => (_from, _to, _hold) = (index, index, at - BoundsOf(_rows()[index]).TopLeft);

    internal void DragTo(Point at)
    {
        if (_from < 0)
        {
            return;
        }

        var rows = _rows();
        if (!Moving)
        {
            Moving = true;
            _lift?.Invoke();
            foreach (var row in rows)
            {
                row.RenderTransform = null;
            }

            _host.UpdateLayout();
            _homes = [.. rows.Select(BoundsOf)];
            _host.Cursor = Cursors.SizeAll;
            System.Windows.Controls.Panel.SetZIndex(rows[_from], 1);
            rows[_from].Opacity = 0.9;
        }

        var left = at - _hold - _homes[_from].TopLeft;
        rows[_from].RenderTransform = new TranslateTransform(left.X, left.Y);
        var to = TileBoard.Nearest(_homes, at);
        if (to != _to)
        {
            _to = to;
            var order = PanelEdit.Move(Enumerable.Range(0, rows.Count), _from, _to);
            for (var p = 0; p < order.Count; p++)
            {
                if (order[p] != _from)
                {
                    Slide.To(rows[order[p]], null, _homes[p].TopLeft - _homes[order[p]].TopLeft);
                }
            }
        }

        _host.BringIntoView(new Rect(at.X, at.Y - 30, 1, 60)); // 端まで引いたら、画面を送る
    }

    /// <summary>離した: 行き先が変わっていれば並べ替える。</summary>
    internal void Drop() => End(keep: true);

    /// <summary>引くのをやめて元へ戻す。引いていなければ偽。</summary>
    internal bool Cancel() => End(keep: false);

    private bool End(bool keep)
    {
        var (from, to, moving, rows) = (_from, _to, Moving, _rows());
        (_from, Moving) = (-1, false); // 先に外す(ReleaseMouseCapture が LostMouseCapture を呼ぶ)
        _host.ReleaseMouseCapture();
        if (!moving)
        {
            return false;
        }

        _host.ClearValue(FrameworkElement.CursorProperty);
        var seen = BoundsOf(rows[from]).TopLeft; // 今見えている所(引いた分も入っている)
        foreach (var row in rows)
        {
            row.RenderTransform = null;
            row.ClearValue(UIElement.OpacityProperty);
            row.ClearValue(System.Windows.Controls.Panel.ZIndexProperty);
        }

        var at = keep ? to : from;
        _move(from, at); // 動かさない時(from = at)も呼ぶ: 引き始めに畳んだ物を開き直す
        _host.UpdateLayout();
        if (_rows().ElementAtOrDefault(at) is { } moved)
        {
            Slide.To(moved, seen - BoundsOf(moved).TopLeft, default);
        }

        return true;
    }
}
