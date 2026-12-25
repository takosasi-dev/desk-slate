// 動作の一覧の画面(中身は ActionCatalog)。押すと Picked、引き始めると DragStarted を出すだけで、ボタンを作るのは PanelEditor。
// 行は、絞り込みの語か「PC でオフ」の種類が変わった時だけ作り直す(毎秒の描き直しで、押している最中の行を木から外さない)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>塊の見出し。</summary>
public sealed class GalleryHead(string name)
{
    public string Name => name;
}

/// <summary>動作 1 つの行。</summary>
public sealed class GalleryRow
{
    internal GalleryRow(ActionItem item, bool off) => (Item, Off) = (item, off);

    internal ActionItem Item { get; }

    public string Name => Item.Name;

    public string Line => Item.Line;

    public string Glyph => Item.Glyph;

    public Brush Ink => PanelEditor.InkOf(Item.Color);

    public Brush Face => PanelEditor.FaceOf(Item.Color);

    /// <summary>この種類は PC の「安全」の画面で切ってある(置けるが、入れ直すまで動かない)。</summary>
    public bool Off { get; }

    public string Help => Off ? $"{Line} ({Strings.Get("Gallery_Off")})" : Line;

    public override string ToString() => Name;
}

public partial class ActionGallery : UserControl
{
    private Settings? _settings;
    private string? _shown;
    private Point? _downAt;

    public ActionGallery() => InitializeComponent();

    /// <summary>トグルの側とマルチのステップに入れられる物だけを並べる。</summary>
    public bool ForInner { get; set; }

    /// <summary>長く押した時の動作に選べる物だけを並べ、選べない物を 1 行で断る。</summary>
    public bool ForLong
    {
        get;
        set
        {
            field = value;
            FieldKit.Show(LongNote, value);
        }
    }

    internal event Action<ActionItem>? Picked;

    /// <summary>行を引き始めた(下絵が受ける)。無ければ引けない。</summary>
    internal event Action<ActionItem, MouseEventArgs>? DragStarted;

    /// <summary>今並んでいる動作。</summary>
    internal IEnumerable<GalleryRow> Rows => List.Items.OfType<GalleryRow>();

    internal void Show(Settings s)
    {
        _settings = s;
        Fill();
    }

    private void Fill()
    {
        if (_settings is not { } s)
        {
            return;
        }

        var text = FilterBox.Text.Trim();
        var key = $"{text}\n{s.AllowKeyActions}{s.AllowScriptActions}{s.AllowPowerActions}{s.Obs.Enabled}";
        if (key == _shown)
        {
            return;
        }

        _shown = key;
        var found = ActionCatalog.Search(ForInner ? ActionCatalog.Inner : ForLong ? ActionCatalog.Long : ActionCatalog.All, text).ToList();
        List.ItemsSource = found.GroupBy(i => i.Group)
            .SelectMany(g => g.Select(object (i) => new GalleryRow(i, ActionCatalog.IsOff(i.Kind, s))).Prepend(new GalleryHead(Strings.Get("ActGroup_" + g.Key)))).ToList();
        FieldKit.ShowError(None, found.Count == 0 ? Strings.Format("Gallery_None", text) : null);
    }

    /// <summary>絞り込みを空にして、欄にフォーカスを置く。</summary>
    internal void FocusFilter()
    {
        FieldKit.Put(FilterBox, "");
        FilterBox.Focus();
    }

    private void OnFilter(object sender, TextChangedEventArgs e)
    {
        FieldKit.Show(FilterHint, FilterBox.Text.Length == 0);
        Fill();
    }

    /// <summary>Enter で最初の 1 つを選び(絞り込んでいる時だけ)、下矢印で一覧へ。</summary>
    private void OnFilterKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (FilterBox.Text.Trim().Length > 0 && Rows.FirstOrDefault() is { } first)
            {
                Choose(first.Item);
            }
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            List.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GalleryRow row })
        {
            Choose(row.Item);
        }
    }

    internal void Choose(ActionItem item)
    {
        FieldKit.Put(FilterBox, ""); // 次に開いた時は全部から
        Picked?.Invoke(item);
    }

    private void OnDown(object sender, MouseButtonEventArgs e) => _downAt = e.GetPosition(null);

    /// <summary>離したら忘れる(残すと、次に、ほかの所を押したまま行の上を通っただけで引き始める)。</summary>
    private void OnUp(object sender, MouseButtonEventArgs e) => _downAt = null;

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_downAt is { } at && DragStarted is { } start && e.LeftButton == MouseButtonState.Pressed && sender is Button { DataContext: GalleryRow row } button && Slide.IsDrag(e.GetPosition(null) - at))
        {
            _downAt = null;
            button.ReleaseMouseCapture(); // 離した時に、押した事にしない
            start(row.Item, e);
        }
    }
}
