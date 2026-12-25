// 読み上げソフト・UI オートメーションのための部品(本物の実行の確かめ 2026-11-27 で見つけた分)。
// 1. スイッチ: UI オートメーションの「切り替え」は OnToggle だけを呼び、Click を出さない。この本体はスイッチを Click で受けて
//    設定の値で描き直すので、そのままだと見た目だけ変わって設定に入らない。OnToggle から Click を出す部品に替える。
// 2. 名前: 記号と字を並べたボタンやスイッチは、中身が文字列でないので名前が空になる。最初の字(記号でない TextBlock)か ToolTip を名前にする。
// 3. 選び(ComboBox): 閉じたまま車輪・矢印・文字で中身が変わらないようにする。選んだ瞬間に保存する欄が多く、触れただけで 8 ステップの動作が空になる。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskSlate.App;

/// <summary>Click で受けるスイッチ。UI オートメーションの切り替えでも Click が 1 回出る。</summary>
public class ClickCheckBox : CheckBox
{
    private bool _clicking;

    protected override void OnClick()
    {
        var before = IsChecked;
        _clicking = true;
        try
        {
            base.OnClick(); // 中で OnToggle → Click
        }
        finally
        {
            _clicking = false;
        }

        if (IsChecked != before) // 確かめを出すスイッチは、Click の中で元に戻る(押してもまだオフのまま)
        {
            Motion.Flip(this);
        }
    }

    protected override void OnToggle()
    {
        base.OnToggle();
        if (!_clicking)
        {
            RaiseEvent(new RoutedEventArgs(ClickEvent, this));
        }
    }
}

/// <summary>Click で受ける切り替えボタン(非常停止)。<see cref="ClickCheckBox"/> と同じ。</summary>
public class ClickToggle : ToggleButton
{
    private bool _clicking;

    protected override void OnClick()
    {
        _clicking = true;
        try
        {
            base.OnClick();
        }
        finally
        {
            _clicking = false;
        }
    }

    protected override void OnToggle()
    {
        base.OnToggle();
        if (!_clicking)
        {
            RaiseEvent(new RoutedEventArgs(ClickEvent, this));
        }
    }
}

internal static class Accessibility
{
    // 自分で付けた名前の覚え(中の字が変わったら付け直す。XAML で付けた名前には触らない)
    private static readonly DependencyProperty AutoNameProperty =
        DependencyProperty.RegisterAttached("AutoName", typeof(string), typeof(Accessibility), new PropertyMetadata(""));

    private static bool _registered;

    /// <summary>押す部品(ボタン・スイッチ)が並べられるたびに、名前が空なら中の字から付ける。App の始めに 1 回。</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        // Loaded は窓に載った時しか来ない(窓なしの確かめで見られない)。SizeChanged は並べた時に来る
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => NameFromContent((ButtonBase)s)));
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnComboWheel));
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnComboKey));
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewTextInputEvent, new TextCompositionEventHandler(OnComboText));
    }

    /// <summary>閉じている間の車輪は、選びを変えずに、下のページの巻きへ回す。</summary>
    private static void OnComboWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: false } box)
        {
            e.Handled = true;
            (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = box });
        }
    }

    /// <summary>閉じている間の矢印は、選びを変えずに一覧を開く(中で矢印、Enter で決まり、Esc でやめる)。</summary>
    private static void OnComboKey(object sender, KeyEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: false } box && Keyboard.Modifiers == ModifierKeys.None
            && e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            e.Handled = true;
            box.IsDropDownOpen = true;
        }
    }

    private static void OnComboText(object sender, TextCompositionEventArgs e)
    {
        if (sender is ComboBox { IsDropDownOpen: false } box && !string.IsNullOrWhiteSpace(e.Text))
        {
            e.Handled = true;
            box.IsDropDownOpen = true;
        }
    }

    internal static void NameFromContent(ButtonBase b)
    {
        var current = AutomationProperties.GetName(b);
        if (b.Content is string || (current.Length > 0 && current != (string)b.GetValue(AutoNameProperty)))
        {
            return; // 文字列の中身は WPF が名前にする。XAML で付けた名前はそのまま
        }

        var name = FirstText(b) ?? b.ToolTip as string ?? "";
        if (name != current)
        {
            b.SetValue(AutoNameProperty, name);
            AutomationProperties.SetName(b, name);
        }
    }

    // 記号の字体(私用領域 U+E000〜U+F8FF)だけの TextBlock は飛ばす
    private static string? FirstText(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock { Text: { Length: > 0 } text, Visibility: Visibility.Visible } && !text.All(c => c is >= '' and <= '' || char.IsWhiteSpace(c)))
            {
                return text;
            }

            if (FirstText(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
