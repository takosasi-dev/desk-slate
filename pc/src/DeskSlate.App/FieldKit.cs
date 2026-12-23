// パネルの編集の欄の小物: 選び(ComboBox)の項目・文の出し入れ・フォーカスの戻し・長い場所の見せ方・絞り込みの当たり方・「開いているアプリ」の行。
// 選びの項目の中身は文字のまま(部品にすると、閉じた欄には部品の写しが出て、一度も開いていない間は空に見える)。
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.App;

internal static class FieldKit
{
    public static ComboBoxItem Item(string tag, string text)
    {
        var item = new ComboBoxItem { Tag = tag, Content = text };
        AutomationProperties.SetName(item, text);
        return item;
    }

    /// <summary>選びの項目を入れる。並びが同じなら作り直さない(選んだ直後の描き直しで消すと、開いた一覧がちらつき、選んだ物の実体も替わる)。</summary>
    public static void SetItems(ComboBox box, IEnumerable<(string Tag, string Text)> items)
    {
        var list = items.ToList();
        if (!list.SequenceEqual(box.Items.OfType<ComboBoxItem>().Select(i => ((string)i.Tag, (string)i.Content))))
        {
            box.Items.Clear();
            list.ForEach(i => box.Items.Add(Item(i.Tag, i.Text)));
        }
    }

    public static void Select(Selector box, string tag) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag);

    public static string? TagOf(Selector box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    public static void Show(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>欄の字を整数として読む(全角の数字も。範囲の外の数も通す: 良いかは PanelRules が決め、打った物は書きかけに残る)。</summary>
    public static bool TryNumber(string text, out int value) =>
        int.TryParse(text.Trim().Normalize(NormalizationForm.FormKC), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    public static void ShowError(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        Show(block, text is not null);
    }

    /// <summary>
    /// 使い回す文字の欄に文を入れる、ただ 1 つの口: 欄の中の「元に戻す」(Ctrl+Z)の記録も捨てる。
    /// 残すと、前に見ていた物の中身が戻り、欄を離れた時に今の物へ保存される。別の物を見始めた時は、文が同じでも通す(前の物の、その前の文が残っている)。
    /// </summary>
    public static void Put(TextBox box, string text)
    {
        if (box.Text != text)
        {
            box.Text = text;
        }

        box.IsUndoEnabled = false; // 切ると、記録が空になる
        box.IsUndoEnabled = true;
    }

    /// <summary>描き直しで、今の文を欄に見せる。same(前と同じ物)の間は、打っている途中の欄と、文の変わらない欄(中で打った分の「元に戻す」も)に触らない。</summary>
    public static void SetText(TextBox box, string text, bool same)
    {
        if (!same || (box.Text != text && !box.IsFocused))
        {
            Put(box, text);
        }
    }

    /// <summary>この部品と、それを入れている部品を内側から順に(画面に並べる前や、飾りの字の中からでもたどれるように、論理の親を先に見る)。</summary>
    public static IEnumerable<DependencyObject> Up(DependencyObject? at)
    {
        for (; at is not null; at = LogicalTreeHelper.GetParent(at) ?? (at is Visual ? VisualTreeHelper.GetParent(at) : null))
        {
            yield return at;
        }
    }

    /// <summary>消す所 gone の中にフォーカスがあれば、to へ移す(消える部品に残さない)。窓がほかのアプリに隠れている間も含むので、キーボードでなく論理フォーカスで見る。</summary>
    public static void LeaveFor(DependencyObject gone, UIElement? to)
    {
        var scope = FocusManager.GetFocusScope(gone);
        if (Up(FocusManager.GetFocusedElement(scope) as DependencyObject).Contains(gone))
        {
            FocusManager.SetFocusedElement(scope, null);
            to?.Focus();
        }
    }

    /// <summary>「元に戻す」「やり直す」を押せるかを見せる。使い切って押せなくなった方にフォーカスがあれば、もう片方へ(どちらも押せなければ none へ)移す。</summary>
    public static void ShowUndo(Button undo, bool canUndo, Button redo, bool canRedo, UIElement none)
    {
        (undo.IsEnabled, redo.IsEnabled) = (canUndo, canRedo);
        if (!canUndo)
        {
            LeaveFor(undo, canRedo ? redo : none);
        }

        if (!canRedo)
        {
            LeaveFor(redo, canUndo ? undo : none);
        }
    }

    /// <summary>
    /// 一覧の行を入れ替える。key の並びが同じなら触らない(押している最中のボタンが外れず、送った所も戻らない)。
    /// 中にあったフォーカスは同じ番目の行へ(減っていれば最後の行、1 つも無ければ none)。ほかのアプリを使っている間は動かさない。
    /// </summary>
    public static void Fill<T>(ItemsControl list, IReadOnlyList<T> rows, Func<T, object> key, UIElement? none = null)
    {
        if (list.ItemsSource is IEnumerable<T> before && before.Select(key).SequenceEqual(rows.Select(key)))
        {
            return;
        }

        var made = list.ItemContainerGenerator;
        var at = Up(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(list)) as DependencyObject).Select(x => made.IndexFromContainer(x)).FirstOrDefault(i => i >= 0, -1);
        list.ItemsSource = rows;
        if (at < 0 || Window.GetWindow(list) is { IsActive: false })
        {
            return;
        }

        list.UpdateLayout();
        switch (rows.Count == 0 ? null : made.ContainerFromIndex(Math.Min(at, rows.Count - 1)))
        {
            case ListBoxItem row:
                row.Focus();
                break;
            case FrameworkElement row:
                row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                break;
            default:
                none?.Focus();
                break;
        }
    }

    /// <summary>長い場所の欄: 打っていない間は末尾(ファイルの名前)を見せ、全文は ToolTip に出す。</summary>
    public static void ShowTail(TextBox box)
    {
        void Tail() => box.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
        {
            if (!box.IsFocused)
            {
                box.CaretIndex = box.Text.Length;
                box.ScrollToHorizontalOffset(double.MaxValue);
            }
        });
        box.TextChanged += (_, _) =>
        {
            box.ToolTip = box.Text.Length > 0 ? box.Text : null;
            Tail();
        };
        box.LostFocus += (_, _) => Tail();
        box.SizeChanged += (_, _) => Tail();
    }

    /// <summary>text に word があるか(大文字小文字・ひらがなカタカナ・全角半角は同じに見る)。</summary>
    public static bool Has(string text, string word) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth) >= 0;

    /// <summary>絞り込みの語(空白で区切る。全角の空白でも)。</summary>
    public static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>ラベルの残り(「あと 3 字」。多すぎれば「2 字多い」)。</summary>
    public static string LabelLeft(string label)
    {
        var left = PanelLimits.MaxLabel - new StringInfo(label).LengthInTextElements;
        return left >= 0 ? Strings.Format("Label_Left", left) : Strings.Format("Label_Over", -left);
    }

    /// <summary>色の選び(8 つ。none があれば先頭に「無し」)。選ぶと pick にその色(無しは null)を渡す。</summary>
    public static void AddSwatches(System.Windows.Controls.Panel list, string? none, Action<string?> pick)
    {
        foreach (var c in none is null ? PanelLimits.Colors : ["", .. PanelLimits.Colors])
        {
            var radio = new RadioButton { Tag = c, ToolTip = c.Length == 0 ? none : Strings.Get("Color_" + c) };
            radio.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
            radio.SetResourceReference(Control.BackgroundProperty, c.Length == 0 ? "WellBrush" : "Btn" + PanelEditor.Cap(c) + "Face");
            radio.SetResourceReference(Control.BorderBrushProperty, c.Length == 0 ? "LineHoverBrush" : "Btn" + PanelEditor.Cap(c) + "Ink");
            radio.Margin = new Thickness(0, 0, 1, 4); // 「無し」を入れた 9 個が、欄の幅の 1 行に収まる
            radio.Checked += (_, _) => pick(c.Length == 0 ? null : c);
            list.Children.Add(radio);
        }
    }

    public static void SelectSwatch(System.Windows.Controls.Panel list, string? color)
    {
        foreach (var radio in list.Children.OfType<RadioButton>())
        {
            radio.IsChecked = (string)radio.Tag == (color ?? "");
        }
    }
}

/// <summary>「開いているアプリ」の一覧の 1 行(exe 名・窓の題・exe の場所)。needPath の一覧では、場所を読めないアプリを選べない。</summary>
/// <remarks>record にしない: 並べ直しの後に、中身の同じ行の部品が UI オートメーションで古いまま残る(SafetyView の BlockedRow と同じ)。</remarks>
public sealed class WindowAppRow(string exe, string title, string? path, bool needPath = true)
{
    public string Exe { get; } = exe;

    public string Title { get; } = title;

    public string? Path { get; } = path;

    public bool CanUse => !needPath || !string.IsNullOrEmpty(Path);

    /// <summary>2 行目: 窓の題。選べないアプリは、その理由を前に付ける。</summary>
    public string Detail => CanUse ? Title : $"{Strings.Get("Open_NoPath")} - {Title}";

    public override string ToString() => Exe;

    /// <summary>窓を持つアプリの行(手前の窓から。同じ exe は手前の 1 つだけ)。</summary>
    internal static List<WindowAppRow> Of(IEnumerable<WindowApp> apps, bool needPath) =>
        [.. apps.DistinctBy(a => a.Exe, StringComparer.OrdinalIgnoreCase).Select(a => new WindowAppRow(a.Exe, a.Title, a.Path, needPath))];
}
