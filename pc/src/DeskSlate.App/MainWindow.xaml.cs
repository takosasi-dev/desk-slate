// メインの窓: MainView を入れる枠だけ。× と Esc はトレイにしまう(AllowClose が真のときだけ本当に閉じる)。
// Esc は、確かめの重ねが出ていればそれを閉じ、キーの登録の欄が待っている間は欄に譲る。
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace DeskSlate.App;

public partial class MainWindow : Window
{
    public MainWindow(AppHost host)
    {
        InitializeComponent();
        Theme.UseDarkTitleBar(this);
        View.Attach(host);
        PreviewKeyDown += (_, e) =>
        {
            // キーの登録の欄が待っている間は Esc も登録するキー。確かめの重ねが出ていれば、まずそれを閉じる
            if (e.Key == Key.Escape && !View.CapturingKeys)
            {
                if (!View.CloseOverlay())
                {
                    Hide();
                }

                e.Handled = true;
            }
        };
    }

    public bool AllowClose { get; set; }

    public void Refresh() => View.Refresh();

    public void RefreshDashboard() => View.RefreshDashboard();

    /// <summary>トレイやほかの起動の合図で前に出す。</summary>
    public void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true; // × はトレイにしまう(本当の終了はトレイの「終了」)
            Hide();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        View.Detach();
        base.OnClosed(e);
    }
}
