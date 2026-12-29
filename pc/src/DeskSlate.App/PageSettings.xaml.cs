// ページの設定(パネルの編集で何も選んでいない時の右の欄): 名前・行と列・フォルダにする・「このアプリが前に来たらこのページを出す」の決まり(フォルダは自動では出さないので、足せない)。
// ここは見せて頼むだけで、パネルを直すのは PanelEditor。行き先のページが無い決まり(読み込んだファイルにあり得る)は、どのページでも見えて外せるようにする。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PageSettings : UserControl
{
    private PanelPageDef? _page;
    private bool _rendering;

    public PageSettings()
    {
        InitializeComponent();
        RowsBox.ItemsSource = Enumerable.Range(PanelLimits.MinRows, PanelLimits.MaxRows - PanelLimits.MinRows + 1).ToList();
        ColsBox.ItemsSource = Enumerable.Range(PanelLimits.MinCols, PanelLimits.MaxCols - PanelLimits.MinCols + 1).ToList();
        Rules.Wire(text => _page is { } page && Owner.AddRule(text, page.Id), exe => Owner.RemoveRule(exe), (exe, back) => Owner.SetRuleBack(exe, back), () => Owner.Host?.WindowApps() ?? [], "Rules_NotePanel");
    }

    /// <summary>この欄の持ち主。</summary>
    internal PanelEditor Owner { get; set; } = null!;

    internal void Show(PanelPageDef page, Core.Panel panel)
    {
        var (rules, pages) = (panel.PageRules, panel.Pages);
        var same = page.Id == _page?.Id;
        if (!same)
        {
            FieldKit.ShowError(SizeError, null);
        }

        _rendering = true;
        _page = page;
        FieldKit.SetText(NameBox, page.Name, same);
        (RowsBox.SelectedItem, ColsBox.SelectedItem) = (page.Rows, page.Cols);
        Rules.Show(page.Id, [.. rules.Where(r => r.PageId == page.Id).Select(r => new RuleRow(r.Exe, r.Back, idle: page.Folder)),
            .. rules.Where(r => pages.All(p => p.Id != r.PageId)).Select(r => new RuleRow(r.Exe, r.Back, lost: true, idle: true))], page.Folder);
        FolderCheck.IsChecked = page.Folder;
        FolderCheck.IsEnabled = page.Folder || pages.Any(p => !p.Folder && p.Id != page.Id);
        FolderWarn.Text = !FolderCheck.IsEnabled ? Strings.Get("Page_FolderLast") : page.Folder && !PanelEdit.Reachable(panel).Contains(page.Id) ? Strings.Get("Page_FolderLost") : "";
        FieldKit.Show(FolderWarnRow, FolderWarn.Text.Length > 0);
        _rendering = false;
    }

    /// <summary>次の Show で、打っている途中の名前も書き直す(元に戻す)。</summary>
    internal void Reset()
    {
        _page = null;
        Rules.Forget();
    }

    internal void ShowSizeError(string? text) => FieldKit.ShowError(SizeError, text);

    /// <summary>開いている一覧を閉じる(Esc)。</summary>
    internal bool CloseOpen() => Rules.CloseOpen();

    // ===== 名前・行と列 =====

    private void OnNameEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnNameLeft(sender, e);
        }
    }

    /// <summary>名前を決める(空は受けない: 元の名前に戻す)。</summary>
    private void OnNameLeft(object sender, RoutedEventArgs e)
    {
        if (_rendering || _page is not { } page)
        {
            return;
        }

        var name = NameBox.Text.Trim();
        if (name.Length > 0 && name != page.Name)
        {
            Owner.RenamePage(page.Id, name);
        }
        else if (NameBox.Text != page.Name)
        {
            FieldKit.Put(NameBox, page.Name);
        }
    }

    private void OnSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _page is { } page && RowsBox.SelectedItem is int rows && ColsBox.SelectedItem is int cols)
        {
            Owner.SetSize(page, rows, cols);
        }
    }

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        if (_page is { } page)
        {
            Owner.SetFolder(page.Id, FolderCheck.IsChecked == true);
        }
    }
}
