// ボタンの記号の選び。並びと名前は PanelLimits.Icons から作る(記号が増えたら、ここは直さなくてよい)。
// ボタンの側は先頭に「なし」と「アプリのアイコン」、トグルの B の側は先頭に「A と同じ」。選んでも開いたまま(見比べて選び直せる)。
// 自分の画像は、選ぶ・落とす・外すを頼むだけで、読むのは PanelEditor.Pictures.cs。
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>記号の格子の 1 つ。Key は空が「なし」か「A と同じ」。絵は端末と同じ線(Symbol)で、記号でない物(なし・アプリのアイコン)だけ字形(Glyph)。</summary>
public sealed class IconChoice(string key, string name, string glyph, Geometry? symbol = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key => key;

    public string Name => name;

    public string Glyph => glyph;

    public Geometry? Symbol => symbol;

    public bool Selected { get; internal set => Set(ref field, value); }

    public bool CanUse { get; internal set => Set(ref field, value); } = true;

    public override string ToString() => Name;

    private void Set(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        if (field != value)
        {
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }
    }
}

public partial class IconPicker : UserControl
{
    private IReadOnlyList<IconChoice> _all = [];

    public IconPicker()
    {
        InitializeComponent();
        Fill();
        DropMark.Take(NowRow, PictureMark, path => Dropped?.Invoke(path));
    }

    /// <summary>トグルの B の側(先頭が「A と同じ」で、アプリのアイコンは無い)。</summary>
    public bool ForB
    {
        get;
        set
        {
            field = value;
            Fill();
        }
    }

    /// <summary>選んだ(null は「なし」か「A と同じ」)。</summary>
    internal event Action<string?>? Picked;

    /// <summary>「画像を選ぶ…」を押した。</summary>
    internal event Action? PictureAsked;

    /// <summary>画像のファイルを落とした。</summary>
    internal event Action<string>? Dropped;

    internal IReadOnlyList<IconChoice> Choices => _all;

    internal bool IsOpen => Grid.Visibility == Visibility.Visible;

    private void Fill()
    {
        _all =
        [
            new("", Strings.Get(ForB ? "Toggle_SameAsA" : "Icon_None"), Glyphs.Remove),
            .. ForB ? Array.Empty<IconChoice>() : [new(PanelLimits.ExeIcon, Strings.Get("Icon_exe"), Glyphs.Apps)],
            .. PanelLimits.Icons.Select(n => new IconChoice(n, Strings.TryGet("Icon_" + n) ?? n, "", Glyphs.SymbolOf(n))),
        ];
        Cells.ItemsSource = _all;
    }

    /// <summary>今の記号を見せる。allowExe は「アプリのアイコン」を選べるか(アプリを開くボタンだけ。今それなら、選び直せるように残す)。art はその絵、reading は画像を読んでいる途中か。</summary>
    internal void Show(string? icon, bool allowExe, BitmapSource? art, bool reading)
    {
        foreach (var c in _all)
        {
            c.Selected = c.Key == (icon ?? "");
            c.CanUse = c.Key != PanelLimits.ExeIcon || allowExe || icon == PanelLimits.ExeIcon;
        }

        var (now, own) = (_all.FirstOrDefault(c => c.Selected), PanelLimits.PictureOf(icon) is not null);
        NowArt.Source = art;
        FieldKit.Show(NowArt, art is not null);
        NowSymbol.Data = own ? null : now?.Symbol;
        NowGlyph.Text = own ? Glyphs.Picture : now?.Glyph ?? "";
        FieldKit.Show(NowMark, art is null);
        NowName.Text = reading ? Strings.Get("Picture_Reading") : own ? Strings.Get("Picture_Own") : now?.Name ?? icon ?? "";
        if (!own)
        {
            FieldKit.LeaveFor(RemoveButton, PictureButton);
        }

        FieldKit.Show(RemoveButton, own);
    }

    private void OnPicture(object sender, RoutedEventArgs e) => PictureAsked?.Invoke();

    private void OnRemove(object sender, RoutedEventArgs e) => Picked?.Invoke(null);

    internal void Open()
    {
        FieldKit.Show(Grid, true);
        FieldKit.Put(FilterBox, "");
        Motion.Appear(Grid);
        Grid.BringIntoView();
        FilterBox.Focus();
    }

    /// <summary>閉じる。開いていなければ偽。</summary>
    internal bool Close()
    {
        var open = IsOpen;
        FieldKit.LeaveFor(Grid, ChangeButton);
        FieldKit.Show(Grid, false);
        return open;
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (!Close())
        {
            Open();
        }
    }

    private void OnFilter(object sender, TextChangedEventArgs e)
    {
        var words = FieldKit.Words(FilterBox.Text);
        var found = _all.Where(c => words.All(w => FieldKit.Has(c.Name + " " + c.Key, w))).ToList();
        Cells.ItemsSource = found;
        FieldKit.Show(FilterHint, FilterBox.Text.Length == 0);
        FieldKit.ShowError(None, found.Count == 0 ? Strings.Format("Gallery_None", FilterBox.Text.Trim()) : null);
    }

    /// <summary>絞り込みの欄: Enter で最初の 1 つを選び、下矢印で格子へ。</summary>
    private void OnFilterKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (FilterBox.Text.Trim().Length > 0 && Cells.Items.Cast<IconChoice>().FirstOrDefault(c => c.CanUse) is { } first)
            {
                Pick(first.Key);
            }
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            Cells.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: IconChoice c })
        {
            Pick(c.Key);
        }
    }

    internal void Pick(string key) => Picked?.Invoke(key.Length == 0 ? null : key);
}
