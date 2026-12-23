// メインの窓: MainView を入れる枠だけ。× と Esc はトレイにしまう(AllowClose が真のときだけ本当に閉じる)。
// 開く大きさは、前の大きさ(無ければ 1040×800)をその画面の作業領域に収めた物(Fit)。しまう時に window.json へ覚える。
// Esc は、確かめの重ねが出ていればそれを閉じ、文字の欄にいれば保存して離れ、キーの登録の欄が待っている間と選びの一覧が開いている間は譲る。
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>前の窓の大きさ(window.json)。場所は覚えない(画面の真ん中に開く)。</summary>
internal sealed record WindowSize(double Width, double Height, bool Maximized);

public partial class MainWindow : Window
{
    /// <summary>初めて開く大きさと、いちばん小さい大きさ。</summary>
    internal static readonly Size First = new(1040, 800), Least = new(720, 460);

    private readonly AppHost _host;
    private Rect _area; // 最後に置いた・しまった時の作業領域

    public MainWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        Theme.UseDarkTitleBar(this);
        View.Attach(host);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
            {
                e.Handled = View.Shortcut(e.Key, Keyboard.Modifiers);
                return;
            }

            // キーの登録の欄が待っている間は Esc も登録するキー。開いている選びの Esc は、一覧だけを閉じる
            if (View.CapturingKeys || e.OriginalSource is ComboBoxItem or ComboBox { IsDropDownOpen: true })
            {
                return;
            }

            if (!View.CloseOverlay() && !View.LeaveField())
            {
                Remember();
                Hide();
            }

            e.Handled = true;
        };
    }

    public bool AllowClose { get; set; }

    /// <summary>最小化を解いた時に、最大化へ戻るか(最小化の間、WindowState では分からない)。</summary>
    internal bool Maximized { get; private set; }

    public void Refresh() => View.Refresh();

    public void RefreshDashboard() => View.RefreshDashboard();

    /// <summary>トレイやほかの起動の合図で前に出す。</summary>
    public void ShowAndActivate()
    {
        if (!IsVisible && new WindowInteropHelper(this).Handle != IntPtr.Zero && WorkArea() != _area)
        {
            Place(RestoreBounds.Size, RestoreBounds.Location); // しまっている間に、画面か拡大率が変わった
        }

        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        Activate();
    }

    /// <summary>
    /// 作業領域に収めた場所と大きさ。入る向きはそのまま、入らない向きは作業領域の 96 %(縁を引いて直せるように、端から少し空ける)。最小は 720×460 で、作業領域は超えない。
    /// at は前の場所(作業領域の中へずらす)。無ければ真ん中。
    /// </summary>
    internal static Rect Fit(Rect area, Size want, Point? at = null)
    {
        static double Length(double want, double least, double room) =>
            Math.Max(want <= room ? want : Math.Floor(room * 0.96), Math.Min(least, room));

        static double Start(double? at, double length, double from, double room) =>
            Math.Max(from, Math.Min(at ?? from + Math.Floor((room - length) / 2), from + room - length));

        var (w, h) = (Length(want.Width, Least.Width, area.Width), Length(want.Height, Least.Height, area.Height));
        return new Rect(Start(at?.X, w, area.X, area.Width), Start(at?.Y, h, area.Y, area.Height), w, h);
    }

    /// <summary>前の大きさ。無い・壊れている・ほかのアプリが開いている時は null(初めての大きさで開く)。</summary>
    internal static WindowSize? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<WindowSize>(File.ReadAllText(path)) is { Width: > 0, Height: > 0 } size ? size : null; // Size は負の数で例外を出す
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>大きさを覚える。書けなくてもログに 1 行だけで、窓は動き続ける。</summary>
    internal static void Save(string path, WindowSize size, Action<string> log)
    {
        try
        {
            AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(size));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"窓の大きさを覚えられない: {ex.GetType().Name}");
        }
    }

    /// <summary>窓ができてから(どの画面かと拡大率が決まってから)、見える前に大きさを決める。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var last = Load(_host.WindowFile);
        Place(last is null ? First : new Size(last.Width, last.Height), null);
        if (last is { Maximized: true })
        {
            Maximized = true;
            WindowState = WindowState.Maximized;
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized)
        {
            Maximized = WindowState == WindowState.Maximized;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !AllowClose; // × はトレイにしまう(本当の終了はトレイの「終了」)
        Keep(() => View.LeaveField()); // 打っている途中の欄を保存してから
        Keep(Remember);
        if (!AllowClose)
        {
            Keep(Hide);
        }

        base.OnClosing(e);
    }

    /// <summary>しまう途中の思わぬ例外を、ここで受ける。外へ投げると、e.Cancel を立てていても WPF が窓を本当に閉じ、起動し直すまで開けなくなる。</summary>
    private void Keep(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (_host.Survives(ex))
        {
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        View.Detach();
        base.OnClosed(e);
    }

    private void Place(Size size, Point? at)
    {
        _area = WorkArea();
        (MinWidth, MinHeight) = (Math.Min(Least.Width, _area.Width), Math.Min(Least.Height, _area.Height));
        var r = Fit(_area, size, at);
        (Left, Top, Width, Height) = (r.X, r.Y, r.Width, r.Height);
    }

    /// <summary>窓のある画面の作業領域(この窓の拡大率での大きさ)。</summary>
    private Rect WorkArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var a = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        return new Rect(a.X / dpi.DpiScaleX, a.Y / dpi.DpiScaleY, a.Width / dpi.DpiScaleX, a.Height / dpi.DpiScaleY);
    }

    /// <summary>しまう・閉じる直前に、大きさと最大化を覚える(見えていない窓は、しまった時に覚えてある)。</summary>
    private void Remember()
    {
        if (IsVisible)
        {
            _area = WorkArea();
            Save(_host.WindowFile, new WindowSize(RestoreBounds.Width, RestoreBounds.Height, Maximized), _host.Log.Write);
        }
    }
}
