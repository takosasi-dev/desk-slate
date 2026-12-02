// アプリの入口: 多重起動を防ぎ(2 つ目は先の方の窓を前に出して終わる。FR-29)、部品(AppHost)・トレイ・メインの画面を作る。
// 起動の引数に --tray(自動起動)があればトレイだけで始める(起動画面も出さない)。× はトレイにしまい、トレイの「終了」で本当に終わる。
// 入口が DeskSlate.App でないとき(Smoke が new App() したとき)は、本物の部品・トレイ・窓を作らない。TabSpan の App の形を写した。
using System.Reflection;
using System.Windows;
using DeskSlate.Platform;

namespace DeskSlate.App;

public partial class App : Application
{
    private SingleInstance? _single;
    private AppHost? _host;
    private Tray? _tray;
    private MainWindow? _main;

    // 押す部品の名前付け(Accessibility.cs)。窓を作る前に 1 回
    static App() => Accessibility.Register();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Assembly.GetEntryAssembly() != typeof(App).Assembly)
        {
            return;
        }

        _single = SingleInstance.TryAcquire(SingleInstance.DefaultName, () => Dispatcher.BeginInvoke(ShowMain));
        if (_single is null)
        {
            Shutdown(); // 先に動いている方へ合図を送った
            return;
        }

        // 起動画面: 普通に開いたときだけ(自動起動の --tray では出さない)。メインの窓が描き終えたら消す
        SplashScreen? splash = null;
        if (ShowsWindow(e.Args))
        {
            splash = new SplashScreen(typeof(App).Assembly, SplashResource);
            splash.Show(autoClose: false, topMost: false);
        }

        var host = _host = new AppHost();
        Strings.UseLanguage(host.Settings.Language); // 窓を作る前に 1 回だけ(次の起動から変わる)
        _main = new MainWindow(host);
        MainWindow = _main;
        if (splash is not null)
        {
            _main.ContentRendered += (_, _) => splash.Close(TimeSpan.FromMilliseconds(250));
        }

        var tray = _tray = new Tray(ShowMain, on => _ = host.SetPanicAsync(on), ExitFromTray);
        host.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            tray.Refresh(host);
            _main.Refresh();
        });
        host.DashboardChanged += () => Dispatcher.BeginInvoke(() => _main.RefreshDashboard()); // 1 秒ごとにも来るので、P5・P6・下の行だけ
        host.Notice += text => Dispatcher.BeginInvoke(() => tray.Balloon(text));
        tray.Refresh(host);
        tray.Show();
        if (ShowsWindow(e.Args))
        {
            _main.ShowAndActivate();
        }
    }

    /// <summary>起動画面の絵(Resource)。</summary>
    internal const string SplashResource = "Assets/splash-card.png";

    /// <summary>窓と起動画面を出すか。--tray(Windows の起動時の自動起動)ではトレイだけで始める。</summary>
    internal static bool ShowsWindow(IEnumerable<string> args) => !args.Contains(StartupRegistration.TrayArgument);

    private void ShowMain() => _main?.ShowAndActivate();

    private void ExitFromTray()
    {
        if (_main is not null)
        {
            _main.AllowClose = true;
            _main.Close();
        }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        // 端末へ Bye を送り、reverse を外すまで待つ(長くても数秒)
        _host?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(20));
        _single?.Dispose();
        base.OnExit(e);
    }
}
