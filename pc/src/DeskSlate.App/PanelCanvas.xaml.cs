// パネルの下絵: 端末のパネルの広さ(916×472 dp)の枠を、使える幅と高さに収まる一番大きい大きさで置く。押して選ぶ・引いて動かす(ボタンの上なら入れ替え)・Ctrl を押しながら引いて写す・
// 一覧の動作とエクスプローラーの物を落とす(画像をボタンの上に落とせば、その記号に)・キーで選んで動かす。ここは見せて頼むだけで、パネルを直すのは PanelEditor。
// マスは行と列ごとに 1 つを使い続ける(作り直すと、フォーカスが外れ、押している最中のマスが消える)。行き先は押した時の置き場所で決める(動いた後の升で決めると、入れ替わるたびに揺れる)。
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PanelCanvas : UserControl
{
    private const double Frame = 22; // 枠の余白と縁(左右・上下とも)
    private readonly ObservableCollection<PanelCell> _cells = [];
    private (string Page, int Rows, int Cols) _shape;
    private double _scale;
    private Grab? _grab;
    private Point _downAt; // 押した場所(窓の中)
    private bool _loading;

    /// <summary>引いている物。From は下絵の鍵、Item は一覧の動作。To は今落とした時の行き先のマス(無ければ -1)。</summary>
    private sealed class Grab(PanelCell? from, ActionItem? item, Point at, Vector hold, IReadOnlyList<Rect> homes)
    {
        public PanelCell? From => from;

        public string? Id { get; } = from?.Id; // 押したボタン(押している間に、マスの中身が替わることがある)

        public ActionItem? Item => item;

        public Point At { get; } = at;

        /// <summary>鍵の左上から見た、つまんでいる所。</summary>
        public Vector Hold => hold;

        public IReadOnlyList<Rect> Homes => homes;

        public int To { get; set; } = -1;

        /// <summary>今のポインターの所(Ctrl を押した・離した時に、動かさなくても決め直す)。</summary>
        public Point Last { get; set; } = at;

        public bool Copy { get; set; }

        /// <summary>空きが無くて、置く所が無い。</summary>
        public bool Full { get; set; }

        /// <summary>引き始めた(押しただけの間は偽)。</summary>
        public bool Moving { get; set; }
    }

    public PanelCanvas()
    {
        InitializeComponent();
        Cells.ItemsSource = _cells;
        Keys.ItemsSource = new[]
        {
            new KeyTip(Strings.Get("Tip_Enter"), "Enter"), new KeyTip(Strings.Get("Tip_Move"), "Ctrl", Strings.Get("Tip_Arrows")), new KeyTip(Strings.Get("Tip_CopyDrag"), "Ctrl", Strings.Get("Tip_Drag")),
            new KeyTip(Strings.Get("Tip_Copy"), "Ctrl", "C"), new KeyTip(Strings.Get("Tip_Cut"), "Ctrl", "X"), new KeyTip(Strings.Get("Tip_Paste"), "Ctrl", "V"),
            new KeyTip(Strings.Get("Btn_Copy"), "Ctrl", "D"), new KeyTip(Strings.Get("Confirm_DeleteOk"), "Delete"), new KeyTip(Strings.Get("Tip_Pages"), "Ctrl", "PgUp/PgDn"),
        };
    }

    /// <summary>この下絵の持ち主。</summary>
    internal PanelEditor Owner { get; set; } = null!;

    internal IReadOnlyList<PanelCell> Items => _cells;

    /// <summary>「点いている時」を見ている。</summary>
    internal bool Lit => LitView.IsChecked == true;

    internal bool IsMoving => _grab is { Moving: true };

    private PanelCell? Selected => Cells.SelectedItem as PanelCell;

    // ===== 見せる =====

    /// <summary>ページの中身を入れる。行と列が同じなら、変わったマスだけが描き直される。</summary>
    internal void Show(PanelPageDef page, IReadOnlyDictionary<(int Row, int Col), CellInfo> buttons, (int Row, int Col)? selected)
    {
        var shape = (page.Id, page.Rows, page.Cols);
        if (shape != _shape)
        {
            EndDrag(); // 引いている間にページか行と列が替わった
            if ((page.Rows, page.Cols) != (_shape.Rows, _shape.Cols))
            {
                _loading = true;
                _cells.Clear();
                for (var i = 0; i < page.Rows * page.Cols; i++)
                {
                    _cells.Add(new PanelCell(i / page.Cols, i % page.Cols));
                }

                _loading = false;
            }

            _shape = shape;
            Place();
        }

        foreach (var cell in _cells)
        {
            var info = buttons.GetValueOrDefault((cell.Row, cell.Col));
            var own = info?.Id is not null;
            (cell.Id, cell.Look, cell.Faint, cell.Pinned) = (info?.Id, own ? info!.Look : null, own ? null : info?.Look, info?.Pinned == true); // マスは使い回すので、無い物も毎回空に戻す
            var at = Strings.Format("Cell_At", cell.Row + 1, cell.Col + 1);
            cell.Name = $"{info?.Label ?? Strings.Get("Cell_Empty")}, {at}{(info is { How.Length: > 0 } ? ", " + info.How : "")}";
            cell.Status = info?.Status ?? "";
            cell.Tip = info is null ? Strings.Get("Cell_EmptyTip") : string.Join('\n', new[] { info.Label, info.What, info.How, info.Status }.Where(t => t.Length > 0).Distinct());
        }

        if (_grab is { From: { } held } g && held.Id != g.Id)
        {
            EndDrag(); // マウスを押している間に、そのボタンが消えた(切った・元に戻した)
        }

        _loading = true;
        Cells.SelectedItem = selected is { } s ? At(s.Row, s.Col) : null;
        _loading = false;
    }

    private PanelCell? At(int row, int col) => _cells.FirstOrDefault(c => c.Row == row && c.Col == col);

    /// <summary>下から重なる物(知らせの札)の高さ。キーの案内に半分かかる時は、案内を畳む(下絵は動かない)。</summary>
    internal double Covered
    {
        get;
        set
        {
            if (value != field)
            {
                field = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>使える広さから枠の大きさを決める。高さに限りの無い時(縦に流す形)は幅だけで決まる。低くて枠が縮む時は、キーの案内を畳んで場所を空ける。</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        var width = double.IsInfinity(constraint.Width) ? KeyFit.PanelWidth : constraint.Width;
        double Tall(bool keys)
        {
            FieldKit.Show(Keys, keys);
            Foot.Measure(new Size(width, double.PositiveInfinity));
            return (constraint.Height - (keys ? Covered : 0) - Foot.DesiredSize.Height - Frame) / KeyFit.PanelHeight;
        }

        var scale = (width - Frame) / KeyFit.PanelWidth;
        if (Tall(keys: true) < scale)
        {
            scale = Math.Min(scale, Tall(keys: false));
        }

        scale = Math.Clamp(scale, 0.2, 1.3);
        if (scale != _scale)
        {
            _scale = scale;
            Place();
        }

        return base.MeasureOverride(constraint);
    }

    /// <summary>升を端末と同じ割り方で置く(端は画素にそろえる)。</summary>
    private void Place()
    {
        if (_scale <= 0 || _cells.Count == 0)
        {
            return;
        }

        double Px(double dp) => Math.Round(dp * _scale);
        (Host.Width, Host.Height) = (Px(KeyFit.PanelWidth), Px(KeyFit.PanelHeight));
        var (w, h) = KeyFit.Cell(_shape.Rows, _shape.Cols);
        foreach (var cell in _cells)
        {
            var (x, y) = (cell.Col * (w + KeyFit.CellGap), cell.Row * (h + KeyFit.CellGap));
            cell.Dp = new Size(w, h);
            cell.Box = new Rect(new Point(Px(x), Px(y)), new Point(Px(x + w), Px(y + h)));
        }
    }

    private void OnLitView(object sender, RoutedEventArgs e) => Owner?.RefreshLooks();

    // ===== 押す・引く =====

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 一覧(ListBox)に任せると、引いた時に選びが動く
        _downAt = e.GetPosition(null);
        if (Press(e.GetPosition(Host)))
        {
            Host.CaptureMouse();
        }

        FocusCell();
        if (e.ClickCount == 2)
        {
            CancelDrag();
            Owner.EnterSide();
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        // 押した拍子に横の欄が入れ替わると、下絵の方が動くことがある。ポインターが窓の中で動いていなければ、引いた事にしない
        if (_grab is { Moving: true } || (_grab is not null && Slide.IsDrag(e.GetPosition(null) - _downAt)))
        {
            DragTo(e.GetPosition(Host), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e) => Land();

    private void OnLost(object sender, MouseEventArgs e) => CancelDrag();

    /// <summary>押した時のフォーカスで画面を送らない(押している所が動いて、引いた事になる)。</summary>
    private void OnBring(object sender, RequestBringIntoViewEventArgs e) => e.Handled = _grab is not null && !ReferenceEquals(e.TargetObject, Host);

    /// <summary>押した: そのマスを選ぶ(マスの間なら選びをやめる)。引ける物(ボタン)なら真。</summary>
    internal bool Press(Point at)
    {
        if (_cells.FirstOrDefault(c => c.Box.Contains(at)) is not { } cell)
        {
            Owner.SelectNothing();
            return false;
        }

        Owner.PickCell(cell.Row, cell.Col);
        if (cell.Id is null)
        {
            return false;
        }

        cell.Pressed = true;
        _grab = new Grab(cell, null, at, at - cell.Box.TopLeft, [.. _cells.Select(c => c.Box)]);
        return true;
    }

    /// <summary>動作の一覧の行を引き始めた: ここから先のマウスは下絵が受ける。</summary>
    internal void BeginPlace(ActionItem item, Point at)
    {
        EndDrag();
        var size = _cells[0].Box.Size;
        _grab = new Grab(null, item, at, new Vector(size.Width / 2, size.Height / 2), [.. _cells.Select(c => c.Box)]);
        Host.CaptureMouse();
        DragTo(at);
    }

    /// <summary>引いている。copy は写しを置く(Ctrl を押している間)。</summary>
    internal void DragTo(Point at, bool copy = false)
    {
        if (_grab is not { } g)
        {
            return;
        }

        if (!g.Moving)
        {
            if (g.From is not null && !Slide.IsDrag(at - g.At))
            {
                return;
            }

            Lift(g);
        }

        var before = (g.To, g.Copy);
        (g.Last, g.Copy) = (at, copy && g.From is not null);
        Canvas.SetLeft(Ghost, at.X - g.Hold.X);
        Canvas.SetTop(Ghost, at.Y - g.Hold.Y);
        g.To = Landing(g, at);
        if (before != (g.To, g.Copy))
        {
            ShowLanding(g);
        }

        Host.BringIntoView(new Rect(at.X, at.Y - 40, 1, 80)); // 窓の端まで引いたら、画面を送る
    }

    /// <summary>引き始め: 鍵を持ち上げる(Ghost に移す)。</summary>
    private void Lift(Grab g)
    {
        g.Moving = true;
        var size = g.From?.Box.Size ?? _cells[0].Box.Size;
        (Ghost.Width, Ghost.Height) = (size.Width, size.Height);
        GhostFace.Cell = _cells[0].Dp;
        GhostFace.Look = g.From?.Look ?? new KeyLook(g.Item!.Name, g.Item.Color, Glyphs.SymbolOf(g.Item.Icon), null, null, Lit: false, Hold: false);
        Ghost.Visibility = Visibility.Visible;
        Host.Cursor = Cursors.SizeAll;
        if (g.From is { } from)
        {
            from.Pressed = false;
            if (Container(from) is { } item)
            {
                item.RenderTransform = null; // 滑っている途中で掴んだ
            }
        }

        ShowLanding(g);
    }

    /// <summary>行き先: 動かす時は一番近いマス(ボタンの上なら入れ替え)。写し・一覧の動作は、塞がっていれば次の空のマス。一覧から下絵の外に居る間は無し。</summary>
    private int Landing(Grab g, Point at)
    {
        g.Full = false;
        if (g.From is null && !Rect.Inflate(new Rect(Host.RenderSize), 24, 24).Contains(at))
        {
            return -1;
        }

        var over = TileBoard.Nearest(g.Homes, at);
        if (g.From is not null && !g.Copy)
        {
            return over;
        }

        var free = FreeFrom(over);
        g.Full = free < 0;
        return free;
    }

    private int FreeFrom(int at) => Owner.FreeSlot((_cells[at].Row, _cells[at].Col)) is { } slot ? _cells.IndexOf(At(slot.Row, slot.Col)!) : -1;

    /// <summary>落ちる所の点線の枠と、入れ替わる相手の下見(元の場所へ滑る)。</summary>
    private void ShowLanding(Grab g)
    {
        CopyMark.Visibility = g.Copy ? Visibility.Visible : Visibility.Collapsed;
        LandFrame.Visibility = g.To >= 0 ? Visibility.Visible : Visibility.Hidden;
        if (g.To >= 0)
        {
            var box = g.Homes[g.To];
            Canvas.SetLeft(LandFrame, box.X);
            Canvas.SetTop(LandFrame, box.Y);
            (LandFrame.Width, LandFrame.Height) = (box.Width, box.Height);
        }

        if (g.From is not { } from)
        {
            return;
        }

        from.Dragging = !g.Copy;
        var home = g.Homes[_cells.IndexOf(from)].TopLeft;
        for (var i = 0; i < _cells.Count; i++)
        {
            if (_cells[i] != from && _cells[i].Id is not null)
            {
                Slide.To(Container(_cells[i]), null, i == g.To && !g.Copy ? home - g.Homes[i].TopLeft : default);
            }
        }
    }

    /// <summary>離した: 行き先に置く。動かしたつもりのない小さな動きは、押しただけと同じ。</summary>
    internal void Land()
    {
        var g = _grab;
        var ghost = new Point(Canvas.GetLeft(Ghost), Canvas.GetTop(Ghost));
        EndDrag();
        if (g is not { Moving: true })
        {
            return;
        }

        if (g.To < 0)
        {
            if (g.Full)
            {
                Owner.Say(Strings.Get("Paste_Full"));
            }

            return;
        }

        var to = _cells[g.To];
        if (g.Item is { } item)
        {
            Owner.CreateAt(to.Row, to.Col, item);
        }
        else if (g.Copy)
        {
            Owner.CopyButton(g.From!.Id!, to.Row, to.Col);
        }
        else if (to != g.From)
        {
            Owner.MoveButton(g.From!.Id!, to.Row, to.Col);
        }

        Slide.To(Container(to), ghost - to.Box.TopLeft, default); // 離した所から、置いた所まで滑る
        if (g.Item is null)
        {
            FocusCell(); // 作った時は、右の欄の最初に決める所にフォーカスがある
        }
    }

    /// <summary>引くのをやめて、元の所へ戻す(Esc・ほかの物がマウスを取った)。引いていなければ偽。</summary>
    internal bool CancelDrag()
    {
        var g = _grab;
        var ghost = new Point(Canvas.GetLeft(Ghost), Canvas.GetTop(Ghost));
        EndDrag();
        if (g is { Moving: true, From: { } from, Copy: false })
        {
            Slide.To(Container(from), ghost - from.Box.TopLeft, default);
        }

        return g is { Moving: true };
    }

    private void EndDrag()
    {
        if (_grab is not { } g)
        {
            return;
        }

        _grab = null; // 先に外す(ReleaseMouseCapture が OnLost を呼ぶ)
        foreach (var cell in _cells)
        {
            cell.Pressed = cell.Dragging = false;
            if (g.Moving && Container(cell) is { } item)
            {
                item.RenderTransform = null; // 入れ替えの下見をやめる(置いた後は、中身の方が入れ替わる)
            }
        }

        Ghost.Visibility = LandFrame.Visibility = Visibility.Hidden;
        Host.ClearValue(CursorProperty);
        Host.ReleaseMouseCapture();
    }

    private ListBoxItem? Container(PanelCell cell) => Cells.ItemContainerGenerator.ContainerFromItem(cell) as ListBoxItem;

    // ===== 右クリック =====

    private void OnMenu(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_grab is null && _cells.FirstOrDefault(c => c.Box.Contains(e.GetPosition(Host))) is { } cell)
        {
            Owner.PickCell(cell.Row, cell.Col);
            FocusCell();
            var menu = Owner.CellMenu();
            menu.PlacementTarget = Host;
            menu.IsOpen = true; // マウスの所に出る
        }
    }

    // ===== エクスプローラーから落とす =====

    private void OnFileOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var (to, picture) = DropOf(e.Data, e.GetPosition(Host));
        e.Effects = to < 0 ? DragDropEffects.None : DropMark.EffectOf(e);
        LandFrame.Visibility = to < 0 ? Visibility.Hidden : Visibility.Visible;
        FieldKit.Show(LandMark, to >= 0);
        if (to >= 0)
        {
            var box = _cells[to].Box;
            Canvas.SetLeft(LandFrame, box.X);
            Canvas.SetTop(LandFrame, box.Y);
            (LandFrame.Width, LandFrame.Height) = (box.Width, box.Height);
            LandMark.Text = Strings.Get(picture ? "Drop_AsSymbol" : "Drop_AsButton");
            LandMark.Tag = box;
            PlaceMark();
        }
    }

    private void OnMarkSize(object sender, SizeChangedEventArgs e) => PlaceMark();

    /// <summary>落とすとどうなるかの札を、落ちるマスの真ん中に(枠からはみ出さないように)置く。</summary>
    private void PlaceMark()
    {
        if (LandMark.Tag is Rect box)
        {
            Canvas.SetLeft(LandMark, Math.Clamp(box.X + ((box.Width - LandMark.ActualWidth) / 2), 0, Math.Max(0, Host.Width - LandMark.ActualWidth)));
            Canvas.SetTop(LandMark, Math.Clamp(box.Y + ((box.Height - LandMark.ActualHeight) / 2), 0, Math.Max(0, Host.Height - LandMark.ActualHeight)));
        }
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        OnFileLeave(sender, e);
        DropData(e.Data, e.GetPosition(Host));
    }

    private void OnFileLeave(object sender, DragEventArgs e)
    {
        LandFrame.Visibility = Visibility.Hidden;
        FieldKit.Show(LandMark, false);
    }

    /// <summary>落とす先のマス(置けなければ -1)。画像 1 つがボタンの上にあれば、そのボタンの記号にする(Picture)。ほかは、そこから順に空いているマスにボタンを作る。</summary>
    private (int To, bool Picture) DropOf(IDataObject data, Point at)
    {
        var over = TileBoard.Nearest([.. _cells.Select(c => c.Box)], at);
        return _cells[over].Id is not null && PanelEditor.PictureIn(data) is not null ? (over, true)
            : (data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText) ? FreeFrom(over) : -1, false);
    }

    /// <summary>落とした: ボタンの上の画像は、そのボタンの記号に。ほかはボタンを作る(ファイル・フォルダ、または http か https のアドレスの文字)。</summary>
    internal void DropData(IDataObject data, Point at)
    {
        if (DropOf(data, at) is (var to, true))
        {
            Owner.DropPicture(_cells[to].Row, _cells[to].Col, PanelEditor.PictureIn(data)!);
            return;
        }

        var texts = data.GetData(DataFormats.FileDrop) as string[]
            ?? (data.GetData(DataFormats.UnicodeText) is string s && PanelRules.IsHttpUrl(s.Trim()) ? [s.Trim().Split('\n', '\r')[0]] : []);
        var cell = _cells[TileBoard.Nearest([.. _cells.Select(c => c.Box)], at)];
        Owner.AddDropped([.. texts.Select(PanelEdit.ActionOf).OfType<ButtonAction>()], cell.Row, cell.Col);
    }

    // ===== キー =====

    private void OnKey(object sender, KeyEventArgs e) => e.Handled = CtrlWhileDragging(e.Key, down: true) || BoardKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);

    private void OnKeyUp(object sender, KeyEventArgs e) => e.Handled = CtrlWhileDragging(e.Key, down: false);

    private bool CtrlWhileDragging(Key key, bool down)
    {
        if (key is not (Key.LeftCtrl or Key.RightCtrl) || _grab is not { Moving: true } g)
        {
            return false;
        }

        DragTo(g.Last, copy: down);
        return true;
    }

    /// <summary>矢印・Home・End で選び替え、Ctrl+矢印でボタンを動かす。ほかのキー(Enter・Delete・Ctrl+C…)は持ち主へ。使ったら真。</summary>
    internal bool BoardKey(Key key, ModifierKeys modifiers)
    {
        if (_cells.Count == 0 || IsMoving)
        {
            return false;
        }

        // 選びをやめた後(Esc)は、フォーカスの残っているマスから続ける
        var at = (Selected ?? _cells.FirstOrDefault(c => Container(c)?.IsFocused == true)) is { } s ? _cells.IndexOf(s) : -1;
        if (key == Key.Enter && Selected is null && at >= 0)
        {
            Owner.PickCell(_cells[at].Row, _cells[at].Col);
        }

        if (key == Key.Apps || (key == Key.F10 && modifiers == ModifierKeys.Shift))
        {
            MixerDesk.Open(Owner.CellMenu(), Container(_cells[Math.Max(0, at)])!);
            return true;
        }

        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End))
        {
            return Owner.BoardCommand(key, modifiers);
        }

        if (modifiers == ModifierKeys.None || (modifiers == ModifierKeys.Control && at >= 0 && _cells[at].Id is not null && key is not (Key.Home or Key.End)))
        {
            var to = _cells[at < 0 ? 0 : TileBoard.Toward([.. _cells.Select(c => c.Box)], at, key)];
            if (modifiers == ModifierKeys.None)
            {
                Owner.PickCell(to.Row, to.Col);
            }
            else if (to.Row == _cells[at].Row || key is Key.Up or Key.Down)
            {
                Owner.MoveButton(_cells[at].Id!, to.Row, to.Col); // 左右の端で次の行へは回さない
            }
        }

        FocusCell();
        return true; // 一覧(ListBox)の動きには渡さない
    }

    /// <summary>選んでいるマス(無ければ最初のマス)にフォーカスを置く。</summary>
    internal void FocusCell()
    {
        if ((Selected ?? _cells.FirstOrDefault()) is { } cell)
        {
            if (Container(cell) is null)
            {
                Cells.UpdateLayout(); // 作ったばかりで、部品がまだ無い
            }

            Container(cell)?.Focus();
        }
    }

    /// <summary>Space と、読み上げソフトの「選ぶ」。</summary>
    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Selected is { } cell)
        {
            Owner.PickCell(cell.Row, cell.Col);
        }
    }
}
