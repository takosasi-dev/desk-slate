// 開いているアプリ(窓を持つ物。手前の窓から)から 1 つ選ぶ一覧。アプリを開くボタン・「アプリが動いている」の値・ページの切り替えの決まり・空のマスで使い回す。
// 窓の題は画面に出すだけで、どこにも残さない。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Platform;

namespace DeskSlate.App;

public partial class AppPicker : UserControl
{
    private UIElement? _from; // この一覧を出したボタン

    public AppPicker() => InitializeComponent();

    /// <summary>選んだ(一覧は閉じてから)。</summary>
    internal event Action<WindowAppRow>? Picked;

    internal bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>一覧を出す。needPath は、場所を読めないアプリを選べなくする。</summary>
    internal void Open(IEnumerable<WindowApp> apps, string note, bool needPath)
    {
        _from = FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) as UIElement;
        var rows = WindowAppRow.Of(apps, needPath);
        List.ItemsSource = rows;
        FieldKit.Show(None, rows.Count == 0);
        Note.Text = Strings.Get(note);
        Visibility = Visibility.Visible;
        Motion.Appear(this);
        BringIntoView();
        CloseButton.Focus(); // Tab で最初のアプリ、Esc で閉じる
    }

    /// <summary>閉じる。出ていなければ偽。中にあったフォーカスは、この一覧を出したボタンへ返す。</summary>
    internal bool Close()
    {
        var open = IsOpen;
        FieldKit.LeaveFor(this, _from);
        Visibility = Visibility.Collapsed;
        List.ItemsSource = null; // 窓の題を残さない
        return open;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WindowAppRow row })
        {
            Choose(row);
        }
    }

    internal void Choose(WindowAppRow row)
    {
        Close();
        Picked?.Invoke(row);
    }
}
