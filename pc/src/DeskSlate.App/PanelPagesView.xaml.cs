// パネルのページの一覧: 選ぶ・引いて並べ替える(Alt+矢印でも)・名前をその場で直す(F2 か 2 回押し)・右クリックと「⋯」の操作・ページを足す(空のページとひな形)。
// ここは見せて頼むだけで、パネルを直すのは PanelEditor。行は上から順の位置ごとに 1 つを使い続け、中身だけを替える(並べ替えでもフォーカスが外れない)。
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>ページの一覧の 1 行。</summary>
public sealed class PageRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; internal set; } = "";

    public string Name { get; internal set => Set(ref field, value); } = "";

    /// <summary>フォルダのページ(端末の並びに出ず、ボタンからだけ開く)。Lost は、開くボタンがどこにも無い物。</summary>
    public bool Folder { get; internal set => Set(ref field, value); }

    public bool Lost { get; internal set => Set(ref field, value); }

    public string FolderGlyph { get; } = Glyphs.PanelIcons["folder"];

    /// <summary>自動で出すアプリ(「chrome.exe ほか 2」。無ければ空)。Tip は全部。</summary>
    public string Apps { get; internal set => Set(ref field, value); } = "";

    public string Tip { get; internal set => Set(ref field, value); } = "";

    /// <summary>承認の要るスクリプトの数と、読み上げの言葉。</summary>
    public int Approvals { get; internal set => Set(ref field, value); }

    public string Status { get; internal set => Set(ref field, value); } = "";

    public PageDots? Dots { get; internal set => Set(ref field, value); }

    /// <summary>名前を直している。</summary>
    public bool Editing { get; internal set => Set(ref field, value); }

    public override string ToString() => Name;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }
    }
}

/// <summary>縦に送れない間(中の物を全部並べている時)は、車輪を外の ScrollViewer に任せる。</summary>
public sealed class FlowScroll : ScrollViewer
{
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (ScrollableHeight > 0)
        {
            base.OnMouseWheel(e);
        }
    }
}

public partial class PanelPagesView : UserControl
{
    private readonly ObservableCollection<PageRow> _rows = [];
    private readonly RowDrag _drag;
    private bool _loading;
    private int _rowsMax;

    public PanelPagesView()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        _drag = new RowDrag(Host, () => [.. _rows.Select(Container).OfType<ListBoxItem>()], OnPressed, (from, to) => Owner.MovePage(from, to));
        SizeChanged += (_, _) => FitScroll();
        Scroll.SizeChanged += (_, _) => FitScroll();
    }

    /// <summary>この一覧の持ち主。</summary>
    internal PanelEditor Owner { get; set; } = null!;

    internal IReadOnlyList<PageRow> Rows => _rows;

    internal RowDrag Drag => _drag;

    /// <summary>縦の列(0)か、横並びの札(この段数まで見せて、あふれたら送る)か。</summary>
    internal void Flow(int rows)
    {
        _rowsMax = rows;
        Grid.SetRow(AddButton, rows > 0 ? 0 : 1);
        Grid.SetColumn(AddButton, rows > 0 ? 1 : 0);
        AddButton.Margin = rows > 0 ? new Thickness(8, 7, 0, 0) : new Thickness(0, 6, 0, 0);
        FitScroll();
    }

    /// <summary>札の列の数(1 つ 165px 以上)と、一覧の高さの上限。縦の列は、足すボタンがすぐ下に来るように中身の高さで止め、入り切らない分だけ送る。</summary>
    private void FitScroll()
    {
        List.Tag = _rowsMax > 0 ? Math.Max(1, (int)(Scroll.ActualWidth / 165)) : 1;
        Scroll.MaxHeight = _rowsMax > 0 ? (_rowsMax * 50) + 4 : Math.Max(100, ActualHeight - 44);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Reveal);
    }

    /// <summary>開いているページの行が隠れていれば、この一覧だけを送って見せる(外側の画面は動かさない)。</summary>
    private void Reveal()
    {
        if (Selected is { } row && Container(row) is { ActualHeight: > 0 } item)
        {
            var top = item.TranslatePoint(default, Host).Y;
            Scroll.ScrollToVerticalOffset(Math.Clamp(Scroll.VerticalOffset, Math.Min(top, top + item.ActualHeight - Scroll.ViewportHeight), top));
        }
    }

    internal void Show(Core.Panel panel, string? current, Func<PanelPageDef, int> approvals)
    {
        if (!_rows.Select(r => r.Id).SequenceEqual(panel.Pages.Select(p => p.Id)))
        {
            _drag.Cancel(); // マウスで行を押している間に、行が減ったか入れ替わった(Delete・元に戻す)
        }

        _loading = true;
        var (opened, reachable) = (current != Selected?.Id, PanelEdit.Reachable(panel));
        while (_rows.Count > panel.Pages.Count)
        {
            _rows.RemoveAt(_rows.Count - 1);
        }

        foreach (var (i, page) in panel.Pages.Index())
        {
            if (i == _rows.Count)
            {
                _rows.Add(new PageRow());
            }

            var (row, dots) = (_rows[i], PageDots.Of(page, Owner.PictureOf));
            var apps = panel.PageRules.Where(r => r.PageId == page.Id && !page.Folder).Select(r => r.Exe).ToList(); // フォルダは、アプリが前に来ても出ない
            row.Editing &= row.Id == page.Id;
            (row.Id, row.Name) = (page.Id, page.Name);
            row.Dots = dots.Same(row.Dots) ? row.Dots : dots;
            row.Apps = apps.Count switch { 0 => "", 1 => apps[0], _ => Strings.Format("Page_AppsMore", apps[0], apps.Count - 1) };
            row.Approvals = approvals(page);
            (row.Folder, row.Lost) = (page.Folder, !reachable.Contains(page.Id));
            row.Status = string.Join(", ", new[]
            {
                row.Folder ? Strings.Get("Page_FolderMark") : "", row.Lost ? Strings.Get("Page_FolderLost") : "",
                row.Approvals > 0 ? Strings.Format("Banner_Unapproved", row.Approvals) : "", apps.Count > 0 ? Strings.Format("Page_Auto", string.Join(", ", apps)) : "",
            }.Where(t => t.Length > 0));
            row.Tip = row.Status.Length > 0 ? $"{page.Name}\n{row.Status}" : page.Name;
        }

        List.SelectedItem = _rows.FirstOrDefault(r => r.Id == current);
        _loading = false;
        AddButton.IsEnabled = panel.Pages.Count < PanelLimits.MaxPages;
        AddButton.ToolTip = AddButton.IsEnabled ? Strings.Get("Panel_AddPage") : PanelEditor.ErrorText("too_many_pages");
        if (opened)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Reveal);
        }
    }

    private ListBoxItem? Container(PageRow row) => List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem;

    private PageRow? Selected => List.SelectedItem as PageRow;

    /// <summary>行を押した(引かなかった)。2 回押しは名前を直す。</summary>
    private void OnPressed(int index, bool twice)
    {
        Owner.OpenPage(_rows[index].Id);
        if (twice)
        {
            BeginRename();
        }
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Selected is { } row)
        {
            Owner.OpenPage(row.Id);
        }
    }

    // ===== キー =====

    private void OnKey(object sender, KeyEventArgs e) => e.Handled = e.OriginalSource is not TextBox && RowKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);

    /// <summary>F2 で名前、Delete で消す、Alt+矢印で並べ替え、Enter で下絵へ。使ったら真(ほかの矢印は一覧の動きのまま)。</summary>
    internal bool RowKey(Key key, ModifierKeys modifiers)
    {
        if (Selected is not { } row)
        {
            return false;
        }

        var at = _rows.IndexOf(row);
        switch (key, modifiers)
        {
            case (Key.F2, ModifierKeys.None):
                BeginRename();
                return true;
            case (Key.Delete, ModifierKeys.None):
                Remove(row);
                return true;
            case (Key.Enter, ModifierKeys.None):
                Owner.EnterBoard();
                return true;
            case (Key.Up or Key.Left or Key.Down or Key.Right, ModifierKeys.Alt):
                Owner.MovePage(at, Math.Clamp(at + (key is Key.Up or Key.Left ? -1 : 1), 0, _rows.Count - 1));
                FocusRow();
                return true;
            default:
                return false;
        }
    }

    /// <summary>選んでいるページの行にフォーカスを置く。</summary>
    internal void FocusRow()
    {
        if (Selected is { } row)
        {
            List.UpdateLayout();
            Container(row)?.Focus();
        }
        else
        {
            AddButton.Focus();
        }
    }

    // ===== 名前 =====

    /// <summary>選んでいるページの名前を、その場で直し始める。</summary>
    internal void BeginRename()
    {
        if (Selected is { } row)
        {
            row.Editing = true;
            List.UpdateLayout();
            if (Editor(row) is { } box)
            {
                FieldKit.Put(box, row.Name); // 行の部品は使い回す
                box.Focus();
                box.SelectAll();
            }
        }
    }

    internal TextBox? Editor(PageRow row) => Container(row) is { } item ? item.Template.FindName("NameEdit", item) as TextBox : null;

    /// <summary>名前を直すのを終える(Enter・欄を離れる = 決める、Esc = やめる)。空の名前は受けない(元のまま)。直していなければ偽。</summary>
    internal bool EndRename(bool keep)
    {
        if (_rows.FirstOrDefault(r => r.Editing) is not { } row)
        {
            return false;
        }

        var name = Editor(row)?.Text.Trim() ?? "";
        var focused = Editor(row)?.IsFocused == true;
        row.Editing = false; // 先に外す(欄が消えて LostFocus が来る)
        if (keep && name.Length > 0 && name != row.Name)
        {
            Owner.RenamePage(row.Id, name);
        }

        if (focused)
        {
            FocusRow();
        }

        return true;
    }

    private void OnNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            EndRename(keep: e.Key == Key.Enter);
        }
    }

    private void OnNameLeft(object sender, RoutedEventArgs e) => EndRename(keep: true);

    // ===== 右クリック・「⋯」・足す =====

    private void OnMenu(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if ((e.OriginalSource as DependencyObject) is { } at && ItemsControl.ContainerFromElement(List, at) is ListBoxItem { DataContext: PageRow row })
        {
            Owner.OpenPage(row.Id);
            FocusRow();
            var menu = PageMenu();
            menu.PlacementTarget = List;
            menu.IsOpen = true;
        }
    }

    /// <summary>メニューのキー(Shift+F10)。マウスの分は OnMenu が受ける。</summary>
    private void OnMenuKey(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (e.CursorLeft < 0 && Selected is { } row && Container(row) is { } item)
        {
            MixerDesk.Open(PageMenu(), item);
        }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageRow row } button)
        {
            Owner.OpenPage(row.Id);
            MixerDesk.Open(PageMenu(), button);
        }
    }

    /// <summary>選んでいるページの操作。</summary>
    internal ContextMenu PageMenu()
    {
        var (row, at) = (Selected!, List.SelectedIndex);
        return MixerDesk.Menu(
            (Glyphs.Rename, Strings.Get("Panel_Rename"), true, BeginRename),
            (Glyphs.Copy, Strings.Get("Btn_Copy"), AddButton.IsEnabled, () => Owner.CopyPage(row.Id)),
            (Glyphs.Up, Strings.Get("Dash_MoveUp"), at > 0, () => Owner.MovePage(at, at - 1)),
            (Glyphs.Down, Strings.Get("Dash_MoveDown"), at < _rows.Count - 1, () => Owner.MovePage(at, at + 1)),
            (Glyphs.Delete, Strings.Get("Panel_DeletePage"), true, () => Remove(row)));
    }

    private void Remove(PageRow row)
    {
        Owner.RemovePage(row.Id);
        FocusRow(); // 消えた行の代わりに、開いたページの行へ
    }

    private void OnAdd(object sender, RoutedEventArgs e) => MixerDesk.Open(AddMenu(), AddButton);

    /// <summary>「ページを足す」の中身: 空のページと、ひな形。</summary>
    internal ContextMenu AddMenu() => MixerDesk.Menu(
        [(Glyphs.Page, Strings.Get("Page_Blank"), true, () => Owner.AddPage()),
            .. PanelEditor.Templates.Select(t => (Glyphs.Layers, Strings.Get("Template_" + t), true, (Action)(() => Owner.AddTemplatePage(t))))]);
}
