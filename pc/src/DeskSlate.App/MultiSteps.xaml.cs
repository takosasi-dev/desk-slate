// マルチアクション(8 ステップまで。順に全部か、どれか 1 つ)の欄: ステップの札・引いて並べ替え・足す・消す・後の待ち。開いた段の動作は ActionFields で直す。
// ここは見せて頼むだけで、ボタンを直すのは PanelEditor。札は 8 枚を使い回す(作り直すと、押している最中の札が木から外れる)。
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>ステップの 1 行(番号・記号と動作の名前・中身の短い文・後の待ち)。</summary>
public sealed class MultiRow(int index) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index => index;

    public string Number { get; } = (index + 1).ToString(CultureInfo.InvariantCulture);

    public string Glyph { get; internal set => Set(ref field, value); } = "";

    public string Kind { get; internal set => Set(ref field, value); } = "";

    public string Summary { get; internal set => Set(ref field, value); } = "";

    public string Delay { get; internal set => Set(ref field, value); } = "";

    public override string ToString() => $"{Number} {Kind} {Summary} {Delay}".TrimEnd();

    private void Set(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field != value)
        {
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }
    }
}

public partial class MultiSteps : UserControl
{
    private readonly RadioButton[] _cards = new RadioButton[MultiAction.MaxSteps];
    private readonly RowDrag _drag;
    private int _part, _count;
    private MultiAction? _multi;
    private string? _message, _id; // 待ちが数でない文
    private bool _same, _rendering;

    public MultiSteps()
    {
        InitializeComponent();
        for (var i = 0; i < _cards.Length; i++)
        {
            var card = new RadioButton { Style = (Style)Resources["StepCard"], DataContext = new MultiRow(i), Visibility = Visibility.Collapsed };
            card.Checked += OnChecked; // Space と読み上げソフトの「選ぶ」(押した分は RowDrag)
            _cards[i] = card;
            Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 開いた欄が入る行
            Grid.SetRow(card, i * 2);
            Host.Children.Insert(i, card);
        }

        _drag = new RowDrag(Host, () => _cards[.._count], (i, _) => OpenStep(i), OnMoved, () => FieldKit.Show(Open, false));
    }

    /// <summary>この欄の持ち主。</summary>
    internal PanelEditor Owner { get; set; } = null!;

    /// <summary>長く押した時の動作のマルチ。</summary>
    public bool ForLong { get; set; }

    /// <summary>今ある行。</summary>
    internal IReadOnlyList<MultiRow> Rows => [.. _cards.Take(_count).Select(c => (MultiRow)c.DataContext)];

    internal IReadOnlyList<RadioButton> Cards => _cards[.._count];

    internal RowDrag Drag => _drag;

    internal void Show(string id, MultiAction m, int part, Settings s, string? error)
    {
        _same = (id, part) == (_id, _part);
        if (!_same)
        {
            _message = null;
        }

        var count = Math.Min(m.Steps.Count, _cards.Length); // 手で書いたファイルには 9 段以上もある(動かすのは断る)。見えない段は、前の段を消すと出てくる
        if (count != _count)
        {
            _drag.Cancel(); // マウスで札を押している間に、段が減った(元に戻す)
        }

        (_id, _part, _count, _multi) = (id, part, count, m);
        _rendering = true;
        for (var i = 0; i < _cards.Length; i++)
        {
            FieldKit.Show(_cards[i], i < _count);
            if (i < _count)
            {
                var (row, step) = ((MultiRow)_cards[i].DataContext, m.Steps[i]);
                row.Glyph = ActionCatalog.Of(step.Action)?.Glyph ?? Glyphs.KindOf(step.Action);
                row.Kind = ActionCatalog.NameOf(step.Action);
                var summary = PanelEditor.Summary(step.Action, s.Panel, s.MixerPresets);
                row.Summary = summary.Equals(row.Kind, StringComparison.OrdinalIgnoreCase) ? "" : summary; // 「次の曲 次の曲」にしない(英語は「Play/pause Play/Pause」)
                row.Delay = step.DelayMs > 0 && !m.Random ? $"+{step.DelayMs} ms" : "";
            }

            _cards[i].IsChecked = _cards[i].IsTabStop = i == part && i < _count; // Tab は開いた札から、その下の欄へ(ほかの札は矢印で)
        }

        Note.Text = Strings.Get(m.Random ? "Multi_RandomNote" : "Multi_Note");
        FieldKit.Show(Open, _count > 0 && !_drag.Moving);
        Grid.SetRow(Open, (part * 2) + 1);
        PartCaption.Text = Strings.Format("Multi_Step", part + 1);
        StepUpButton.IsEnabled = part > 0;
        StepDownButton.IsEnabled = part < _count - 1;
        StepRemoveButton.IsEnabled = _count > 1; // 最後の 1 つは消さない(マルチをやめるときは動作を変える)
        AddMultiStepButton.IsEnabled = _count < MultiAction.MaxSteps;
        if (_count > 0)
        {
            Fields.Show((id, part), m.Steps[part].Action, s);
            if (_message is null)
            {
                FieldKit.SetText(DelayBox, Delay, _same); // 文を出している間は打った字を残す
            }

            var bad = IsBadDelay(m.Steps[part]);
            if (m.Random && !bad)
            {
                FieldKit.LeaveFor(DelayPart, _cards[part]); // 範囲の外の待ちを直した: 欄は畳む
            }

            FieldKit.Show(DelayPart, !m.Random || bad); // どれか 1 つを実行する時は待たない(順に実行していた時の、範囲の外の待ちは、直せるように出す)
            if (bad)
            {
                error = PanelEditor.ErrorText("multi_delay"); // 前の段の誤りに隠れないように
            }
        }

        FieldKit.ShowError(MultiError, _message ?? error);
        _rendering = false;
    }

    private string Delay => _multi!.Steps[_part].DelayMs.ToString(CultureInfo.InvariantCulture);

    internal void Reset()
    {
        _id = null;
        Fields.Reset();
    }

    internal void ClearMessage()
    {
        _message = null;
        Fields.ClearMessage();
    }

    private void OnChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is FrameworkElement { DataContext: MultiRow row } && row.Index != _part)
        {
            OpenStep(row.Index);
        }
    }

    /// <summary>段を開く。前に開いていた欄が上で畳まれても、押した札は同じ高さに残す(ポインターの下から逃げない)。</summary>
    private void OpenStep(int i)
    {
        var (card, root) = (_cards[i], FieldKit.Up(this).OfType<UIElement>().Last());
        double Y() => card.TranslatePoint(default, root).Y;
        var was = Y();
        Owner.SelectPart(i, ForLong);
        UpdateLayout();
        if (FieldKit.Up(this).OfType<ScrollViewer>().FirstOrDefault(s => s.ScrollableHeight > 0) is { } scroll)
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + Y() - was);
        }

        Reveal();
    }

    /// <summary>開いた欄が下に隠れるなら、札ごと見える所まで送る。</summary>
    private void Reveal()
    {
        UpdateLayout();
        var card = _cards[_part];
        card.BringIntoView(new Rect(0, 0, card.ActualWidth, Open.TranslatePoint(new Point(0, Open.ActualHeight), card).Y));
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        Owner.AddMultiStep(ForLong);
        Reveal();
        Fields.ChangeButton.Focus(); // 足した段の動作を選ぶ所
    }

    private void OnRemove(object sender, RoutedEventArgs e) => Owner.RemoveMultiStep(ForLong);

    private void OnMoveUp(object sender, RoutedEventArgs e) => Owner.MoveMultiStep(_part, _part - 1, ForLong);

    private void OnMoveDown(object sender, RoutedEventArgs e) => Owner.MoveMultiStep(_part, _part + 1, ForLong);

    /// <summary>引き終わった: 並べ替えて、引いた段を開く(動かさなくても、畳んだ欄を開き直す)。</summary>
    private void OnMoved(int from, int to)
    {
        if (from != to)
        {
            Owner.MoveMultiStep(from, to, ForLong);
        }
        else
        {
            Owner.SelectPart(from, ForLong);
        }

        Reveal();
    }

    private void OnKey(object sender, KeyEventArgs e) => e.Handled = StepKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, e.OriginalSource);

    /// <summary>Alt+上下で、開いている段を動かす。札の上では矢印で隣の段を開く。使ったら真。</summary>
    internal bool StepKey(Key key, ModifierKeys modifiers, object source)
    {
        var by = key switch { Key.Up => -1, Key.Down => 1, _ => 0 };
        var onCard = source is RadioButton { DataContext: MultiRow };
        if (by == 0 || !(modifiers == ModifierKeys.Alt || (modifiers == ModifierKeys.None && onCard)))
        {
            return false;
        }

        var to = Math.Clamp(_part + by, 0, _count - 1);
        if (to != _part)
        {
            if (modifiers == ModifierKeys.Alt)
            {
                Owner.MoveMultiStep(_part, to, ForLong);
            }
            else
            {
                OpenStep(to);
            }

            if (onCard)
            {
                _cards[to].Focus();
            }
        }

        return true;
    }

    private void OnDelayEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnDelayLeft(sender, e);
        }
    }

    private void OnDelayLeft(object sender, RoutedEventArgs e)
    {
        if (_rendering || _multi is null || _part >= _count)
        {
            return;
        }

        if (DelayBox.Text.Trim() != Delay)
        {
            SetDelay(DelayBox.Text);
        }
        else if (_message is not null)
        {
            _message = null; // 断った字を、元の値に打ち直した
            Owner.RefreshLooks();
        }
    }

    /// <summary>その段の後の待ちが、範囲(0〜5000 ms)の外。</summary>
    internal static bool IsBadDelay(MultiStep step) => step.DelayMs is < 0 or > MultiAction.MaxDelayMs;

    /// <summary>開いた段の後の待ち。数として読めない物は、入れる所が無いので文だけを出す。</summary>
    internal void SetDelay(string text)
    {
        if (!FieldKit.TryNumber(text, out var ms))
        {
            _message = PanelEditor.ErrorText("multi_delay");
            FieldKit.ShowError(MultiError, _message);
            return;
        }

        Owner.SetStepDelay(_part, ms, ForLong);
    }
}
