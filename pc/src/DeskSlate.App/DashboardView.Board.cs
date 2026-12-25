// ダッシュボードの下絵(端末と同じ見え方の升目): 置き場所と今の値を入れ、押して選ぶ・引いて並べ替える・キーボードで選んで動かす。
// 引いている間は仮の並びで置き直し、落ちる所を点線の枠で見せる。設定に書くのは落とした時だけで、書くのは並びの順だけ(置き場所は詰め方が決める)。
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class DashboardView
{
    private readonly ObservableCollection<DashTileCell> _cells = []; // 作った順のまま。並べ替えで動かすと、部品が作り直されてフォーカスが外れる
    private List<DashTileCell> _order = [];                          // タイルの並びの順
    private string? _boardPage;
    private Grab? _grab;
    private Point _downAt; // 押した場所(窓の中)

    /// <summary>押しているタイル。homes は押した時の置き場所(帯は Empty)、To は今落とした時の行き先。</summary>
    private sealed class Grab(DashTileCell cell, int from, Point at, IReadOnlyList<Rect> homes)
    {
        public DashTileCell Cell => cell;

        public int From { get; } = from;

        public Point At => at;

        public IReadOnlyList<Rect> Homes => homes;

        public int To { get; set; } = from;

        /// <summary>引き始めた(押しただけの間は偽)。</summary>
        public bool Moving { get; set; }
    }

    /// <summary>下絵のタイル(並びの順)。確かめ用。</summary>
    internal IReadOnlyList<DashTileCell> Tiles => _order;

    internal string? SelectedId => _tileId;

    private void ShowBoard(DashPageDef? page)
    {
        var tiles = (page?.Tiles ?? []).DistinctBy(t => t.WireId).ToList(); // 端末へ送る並びと同じ数え方(手で直した設定の、同じ ID の 2 つ目は出ない)
        var same = page?.Id == _boardPage && tiles.Select(t => (t.Id, t.WireId, t.Kind, t.Size)).SequenceEqual(_order.Select(c => (c.Id, c.WireId, c.Kind, c.Size)));
        if (!same)
        {
            EndDrag(); // 引いている間に並びが変わった
            var slide = page?.Id == _boardPage; // ページを替えた時は、動かさずに出す
            _boardPage = page?.Id;
            foreach (var gone in _cells.Where(c => !tiles.Any(t => t.Id == c.Id && t.Kind == c.Kind)).ToList())
            {
                _cells.Remove(gone);
            }

            _order = [];
            foreach (var t in tiles)
            {
                if (_cells.FirstOrDefault(c => c.Id == t.Id) is not { } cell)
                {
                    _cells.Add(cell = new DashTileCell(t.Id, t.Kind));
                }

                (cell.WireId, cell.Size) = (t.WireId, t.Size);
                cell.Number = _order.Count + 1;
                cell.Count = tiles.Count;
                _order.Add(cell);
            }

            LayoutBoard(slide);
        }

        Board.SelectedItem = _order.Find(c => c.Id == _tileId);
        TileCount.Text = $"{page?.Tiles.Count ?? 0} / {DashLimits.MaxTiles}";
        NoTiles.Visibility = Show(_order.Count == 0);
        WeatherCredit.Visibility = Show(_order.Exists(c => c.Kind == "weather"));
        BoardHint.Visibility = Show(_order.Count > 0);
    }

    private void OnBoardSize(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            LayoutBoard(slide: false);
        }
    }

    /// <summary>並び(引いている間は仮の並び)を、端末と同じ詰め方で置く。</summary>
    private void LayoutBoard(bool slide)
    {
        var order = _order;
        if (_grab is { Moving: true } g)
        {
            order = _order.Where(c => c != g.Cell).ToList();
            order.Insert(g.To, g.Cell);
        }

        var width = BoardHost.ActualWidth > 0 ? BoardHost.ActualWidth : 460; // まだ並べていない間の仮の幅
        var plan = TileBoard.Arrange(order.Select(c => (c.Kind, c.Size)).ToList(), width);
        foreach (var (cell, box) in order.Zip(plan.Boxes))
        {
            if (cell.Dragging)
            {
                Canvas.SetLeft(LandFrame, box.X);
                Canvas.SetTop(LandFrame, box.Y);
                (LandFrame.Width, LandFrame.Height) = (box.Width, box.Height);
                continue;
            }

            var from = cell.Box;
            cell.Box = box;
            if (slide && from.Width > 0 && from.TopLeft != box.TopLeft)
            {
                Slide(cell, from.TopLeft);
            }
        }

        BoardHost.Height = plan.Height;
        FoldLine.Visibility = FoldNote.Visibility = Show(plan.Fold is not null);
        (FoldLine.X2, FoldLine.Y1, FoldLine.Y2) = (width, plan.Fold ?? 0, plan.Fold ?? 0);
    }

    /// <summary>置き場所の変わったタイルを、前の場所から滑らせる(150 ms)。滑っている途中なら、今見えている所から。</summary>
    private void Slide(DashTileCell cell, Point from)
    {
        if (!Motion.Enabled || Container(cell) is not { } item)
        {
            return;
        }

        if (item.RenderTransform is TranslateTransform now)
        {
            from.Offset(now.X, now.Y);
        }

        var shift = new TranslateTransform();
        item.RenderTransform = shift;
        void Run(DependencyProperty p, double by) => shift.BeginAnimation(p, new DoubleAnimation(by, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = Motion.Out });
        Run(TranslateTransform.XProperty, from.X - cell.Box.X);
        Run(TranslateTransform.YProperty, from.Y - cell.Box.Y);
    }

    private ListBoxItem? Container(DashTileCell cell) => Board.ItemContainerGenerator.ContainerFromItem(cell) as ListBoxItem;

    /// <summary>今の値を、端末へ送る物と同じ材料(DashLayout の題と単位、DashData の値と状態)から入れる。</summary>
    private void ShowValues()
    {
        if (_host is not { } host || _order.Count == 0)
        {
            return;
        }

        var data = host.Dashboard.Snapshot().Tiles;
        var layout = host.Dashboard.Layout.Pages.FirstOrDefault(p => p.Id == _boardPage)?.Tiles ?? [];
        foreach (var cell in _order)
        {
            if (layout.FirstOrDefault(t => t.Id == cell.WireId) is { } tile)
            {
                cell.V = DashFace.Of(tile, data.GetValueOrDefault(tile.Id), DateTime.Now);
            }
        }

        // 外部タイルのファイルは外で変わる。選んでいる間は、候補と出せない理由も値と一緒に見直す
        if (Selected is { Kind: "ext" } own && CurrentPage is { } page)
        {
            _loading = true;
            try
            {
                ShowTargets(host, host.Settings, page, own);
            }
            finally
            {
                _loading = false;
            }

            ExtError.Text = data.GetValueOrDefault(own.WireId) is { State: "unavailable", Text: { } why } ? why : "";
            ExtError.Visibility = Show(ExtError.Text.Length > 0);
        }
    }

    // ===== 押す・引く =====

    private void OnBoardDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 一覧(ListBox)に任せると、引いた時に選びが動く
        _downAt = e.GetPosition(null);
        if (Press(e.GetPosition(BoardHost)))
        {
            BoardHost.CaptureMouse();
        }

        FocusTile();
    }

    private void OnBoardMove(object sender, MouseEventArgs e)
    {
        // 押した拍子に横の欄が入れ替わると、中身の高さが変わって下絵の方が動くことがある。ポインターが窓の中で動いていなければ、引いた事にしない
        if (_grab is { Moving: true } || IsDrag(e.GetPosition(null) - _downAt))
        {
            DragTo(e.GetPosition(BoardHost));
        }
    }

    private static bool IsDrag(Vector by) => Math.Abs(by.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(by.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private void OnBoardUp(object sender, MouseButtonEventArgs e) => DropTile();

    private void OnBoardLost(object sender, MouseEventArgs e) => CancelDrag();

    /// <summary>押した時のフォーカスで画面を送らない(押している所が動いて、引いた事になる)。</summary>
    private void OnBringTile(object sender, RequestBringIntoViewEventArgs e) => e.Handled = _grab is not null && !ReferenceEquals(e.TargetObject, BoardHost);

    /// <summary>下絵を押した: そのタイルを選ぶ(空いている所なら選びを外す)。引けるタイルなら真。</summary>
    internal bool Press(Point at)
    {
        var i = _order.FindIndex(c => c.Box.Contains(at));
        SelectTile(i < 0 ? null : _order[i].Id);
        if (i < 0 || _order[i].Strip)
        {
            return false; // 帯はいつも上に出るので、並べ替えない
        }

        _grab = new Grab(_order[i], i, at, _order.Select(c => c.Strip ? Rect.Empty : c.Box).ToList());
        return true;
    }

    internal void DragTo(Point at)
    {
        if (_grab is not { } g)
        {
            return;
        }

        var by = at - g.At;
        if (!g.Moving)
        {
            if (!IsDrag(by))
            {
                return;
            }

            g.Moving = g.Cell.Dragging = true;
            BoardHost.Cursor = Cursors.SizeAll;
            if (Container(g.Cell) is { } item)
            {
                item.RenderTransform = null; // 滑っている途中で掴んだ
            }

            LandFrame.Visibility = Visibility.Visible;
            LayoutBoard(slide: false);
        }

        g.Cell.Box = Rect.Offset(g.Homes[g.From], by);
        if (TileBoard.Nearest(g.Homes, at) is var to && to != g.To)
        {
            g.To = to;
            LayoutBoard(slide: true);
        }

        BoardHost.BringIntoView(new Rect(at.X, at.Y - 40, 1, 80)); // 窓の端まで引いたら、画面を送る
    }

    /// <summary>離した: 行き先が変わっていれば、並びの順を書く。</summary>
    internal void DropTile()
    {
        var g = _grab;
        EndDrag();
        if (g is not { Moving: true })
        {
            return;
        }

        if (g.To != g.From && CurrentPage is { } page)
        {
            MoveTile(g.Cell.Id, page.Tiles.ToList().FindIndex(t => t.Id == _order[g.To].Id));
        }
        else
        {
            LayoutBoard(slide: true);
        }
    }

    /// <summary>引くのをやめて、元の所へ戻す(Esc・ほかの物がマウスを取った)。引いていなければ偽。</summary>
    internal bool CancelDrag()
    {
        var moving = _grab is { Moving: true };
        EndDrag();
        if (moving)
        {
            LayoutBoard(slide: true);
        }

        return moving;
    }

    private void EndDrag()
    {
        if (_grab is { } g)
        {
            _grab = null; // 先に外す(ReleaseMouseCapture が OnBoardLost を呼ぶ)
            g.Cell.Dragging = false;
            LandFrame.Visibility = Visibility.Hidden;
            BoardHost.ClearValue(CursorProperty);
            BoardHost.ReleaseMouseCapture();
        }
    }

    // ===== キーボード =====

    private void OnBoardKey(object sender, KeyEventArgs e) => e.Handled = BoardKey(e.Key, Keyboard.Modifiers);

    /// <summary>矢印・Home・End で選び替え、Ctrl+矢印で前後へ、Delete で外す、Enter で横の欄へ。使ったら真。</summary>
    internal bool BoardKey(Key key, ModifierKeys modifiers)
    {
        if (_order.Count == 0 || _grab is { Moving: true })
        {
            return false;
        }

        var at = _order.FindIndex(c => c.Id == _tileId);
        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
        {
            if (modifiers == ModifierKeys.None)
            {
                SelectTile(_order[at < 0 ? 0 : TileBoard.Toward(_order.Select(c => c.Box).ToList(), at, key)].Id);
            }
            else if (modifiers == ModifierKeys.Control && key is not (Key.Home or Key.End))
            {
                MoveSelected(key is Key.Left or Key.Up ? -1 : 1);
            }

            FocusTile();
            return true; // 一覧(ListBox)の動きには渡さない
        }

        if (modifiers != ModifierKeys.None || at < 0)
        {
            return false;
        }

        switch (key)
        {
            case Key.Delete:
                // 続けて外せるように、同じ番号に来るタイルを選ぶ(最後なら 1 つ前)
                RemoveTile(_order[at].Id, _order.ElementAtOrDefault(at + 1 < _order.Count ? at + 1 : at - 1)?.Id);
                FocusSide();
                return true;
            case Key.Enter:
                TitleBox.Focus();
                TitleBox.SelectAll();
                return true;
            default:
                return false;
        }
    }

    /// <summary>選んでいるタイルにフォーカスを置く(矢印・Delete がそのまま効くように)。</summary>
    private void FocusTile()
    {
        if (_order.Find(c => c.Id == _tileId) is { } cell)
        {
            if (Container(cell) is null)
            {
                Board.UpdateLayout(); // 足したばかりで、部品がまだ無い
            }

            Container(cell)?.Focus();
        }
    }

    /// <summary>外した・選びを外した後のフォーカス: 選んでいる物があればそのタイル、無ければ種類の一覧(押した部品が消えて、どこにも無くなるのを防ぐ)。</summary>
    private void FocusSide()
    {
        if (_tileId is null)
        {
            Palette.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
        else
        {
            FocusTile();
        }
    }

    /// <summary>Space と、読み上げソフトの「選ぶ」。</summary>
    private void OnBoardSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Board.SelectedItem is DashTileCell cell)
        {
            SelectTile(cell.Id);
        }
    }
}
