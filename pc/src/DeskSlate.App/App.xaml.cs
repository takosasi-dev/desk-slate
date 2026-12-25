// アプリの入口: 多重起動を防ぎ(2 つ目は先の方の窓を前に出して終わる。FR-29)、部品(AppHost)・トレイ・メインの画面を作る。
// 起動の引数に --tray(自動起動)があればトレイだけで始める(起動画面も出さない)。× はトレイにしまい、トレイの「終了」で本当に終わる。
// 入口が DeskSlate.App でないとき(Smoke が new App() したとき)は、本物の部品・トレイ・窓を作らない。TabSpan の App の形を写した。
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using DeskSlate.Core;
using DeskSlate.Link;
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

        FileLog Log() => _host?.Log ?? new FileLog(DataPaths.Resolve().LogDir, SystemClock.Instance); // AppHost を作る途中で落ちた時も残す
        LogCrashes(Log);
        if (TryCreateHost(() => new AppHost(), Log, text => MessageBox.Show(text, "DeskSlate", MessageBoxButton.OK, MessageBoxImage.Error)) is not { } host)
        {
            Shutdown(1);
            return;
        }

        _host = host;
        Strings.UseLanguage(host.Settings.Language); // 窓を作る前に 1 回だけ(次の起動から変わる)
        _main = new MainWindow(host);
        MainWindow = _main;
        if (splash is not null)
        {
            EndSplash(splash, _main);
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

        Guard(host); // ここより前で失敗したら、窓もトレイも無いまま残さず、ふつうに落ちる
        if (ShowsWindow(e.Args))
        {
            _main.ShowAndActivate();
        }
    }

    /// <summary>思わぬ例外で落ちる前に、理由をログに残す(ここまで来たら止められない)。だれも待っていない処理の失敗も残す。</summary>
    internal static void LogCrashes(Func<FileLog> log)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, x) => log().Write($"落ちた: {(x.ExceptionObject is Exception ex ? Loops.Describe(ex) : "不明")}");
        TaskScheduler.UnobservedTaskException += (_, x) => log().Write($"待っていない処理が失敗していた: {Loops.Describe(x.Exception)}");
    }

    /// <summary>起動画面を、メインの窓が描き終えたら消す。開く途中で思わぬ例外が出ると、描き終えた知らせは来ないので、その時も消す。</summary>
    internal void EndSplash(SplashScreen splash, Window main)
    {
        main.ContentRendered += (_, _) => splash.Close(TimeSpan.FromMilliseconds(250));
        DispatcherUnhandledException += (_, _) => splash.Close(TimeSpan.Zero);
    }

    /// <summary>
    /// 画面の処理の思わぬ例外で、端末とのつながりまで落とさない(AppHost.Survives)。
    /// トレイの部品(WinForms)の中の例外は、ここへ来ずに WinForms の「.NET」の窓になるので、画面の処理の例外として投げ直して同じ扱いにする。
    /// </summary>
    internal void Guard(AppHost host)
    {
        DispatcherUnhandledException += (_, x) => x.Handled = host.Survives(x.Exception);
        System.Windows.Forms.Application.ThreadException += (_, x) => Dispatcher.BeginInvoke(() => ExceptionDispatchInfo.Throw(x.Exception));
    }

    /// <summary>起動画面の絵(Resource)。</summary>
    internal const string SplashResource = "Assets/splash-card.png";

    /// <summary>窓と起動画面を出すか。--tray(Windows の起動時の自動起動)ではトレイだけで始める。</summary>
    internal static bool ShowsWindow(IEnumerable<string> args) => !args.Contains(StartupRegistration.TrayArgument);

    /// <summary>
    /// 部品を作る。データのファイルを読めなければ(ほかのアプリが 3 秒より長く握っている・権限が無い)、理由をログに残し、知らせて null。
    /// 既定値で始めると次の保存で元の設定を消してしまうので、始めない。
    /// </summary>
    internal static AppHost? TryCreateHost(Func<AppHost> create, Func<FileLog> log, Action<string> tell)
    {
        try
        {
            return create();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log().Write($"始められない: {Loops.Describe(ex)}");
            tell(Strings.Get("Start_Failed"));
            return null;
        }
    }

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
