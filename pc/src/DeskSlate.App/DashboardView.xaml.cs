// P5 ダッシュボードの編集(画面設計書 §3.5・FR-16〜FR-20・追補1): ページ(10 まで)とタイル(1 ページ 24 まで)の並びを settings.dashboard に書く。値は端末へ DeskHub が送る。
// 選んだタイルの欄は、離れた時・Enter・選び替えた時に書き込む(Commit)。変更は「元に戻す」に積む(この画面の中だけ)。下絵と引いて並べ替えるのは DashboardView.Board.cs。
// センサーの取得のスイッチは ISensorTask(UAC)を通してから sensorHostEnabled を書き、地震のスイッチは確かめてから quakeEnabled を書く。
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class DashboardView : UserControl
{
    /// <summary>温度の「注意」の範囲(仮決め。§9.8 は既定 85 ℃ だけを決めている)。</summary>
    internal const double MinWarnAt = 20, MaxWarnAt = 120, DefaultWarnAt = 85;

    /// <summary>中身がこの幅より狭いと、横の欄を下絵の下へ回す(窓の最小幅 820 で、下絵のタイルの字が読める大きさに残るように)。</summary>
    internal const double NarrowBelow = 640;

    private const int MaxUndo = 50;

    public static readonly DependencyProperty PaletteColumnsProperty =
        DependencyProperty.Register(nameof(PaletteColumns), typeof(int), typeof(DashboardView), new PropertyMetadata(1));

    private readonly List<Dashboard> _undo = [];
    private readonly List<Dashboard> _redo = [];
    private readonly ObservableCollection<DashPageTab> _tabs = [];
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private Action _openMonitors = () => { };
    private Action? _messageGo;
    private Dashboard? _known;     // この画面が最後に見た並び(ほかの画面が変えたかを見る)
    private string? _pageId;
    private string? _tileId;       // 選んでいるタイル(無ければ種類の一覧を出す)
    private DashTileDef? _fields;  // 欄に入れてあるタイル。設定のタイルがこれと同じ間は、打ちかけの欄を触らない
    private bool _loading;         // 画面の側で欄・選び・札を入れている間(人の操作として受けない)
    private bool _narrow;
    private bool _sensorBusy;
    private string? _sensorMessage;
    private string? _drawn;
    private string? _paletteDrawn;

    public DashboardView()
    {
        InitializeComponent();
        Board.ItemsSource = _cells;
        PageTabs.ItemsSource = _tabs;
        Rules.Wire(AddApp, RemoveApp, SetAppBack, () => _host?.WindowApps() ?? []);
        _poll.Tick += (_, _) => Live();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Live();
                _poll.Start();
            }
            else
            {
                _poll.Stop();
            }
        };
    }

    /// <summary>種類の一覧の列の数(狭い時は 2 列)。</summary>
    public int PaletteColumns
    {
        get => (int)GetValue(PaletteColumnsProperty);
        set => SetValue(PaletteColumnsProperty, value);
    }

    /// <param name="openMonitors">「監視」の画面へ移る(監視の対象がまだ無い時の行き先)。</param>
    internal void Attach(AppHost host, Action<Confirmation> ask, Action openMonitors)
    {
        _host = host;
        _ask = ask;
        _openMonitors = openMonitors;
        ExtPage.Attach(host);
        WeatherBox.Attach(host, ask);
        WeatherBox.Changed += () => Refresh();
        Refresh(force: true);
    }

    /// <summary>上の切り替え(ページとタイル / 外部タイル)。</summary>
    internal void ShowTab(bool ext) => (ext ? ExtTab : PagesTab).IsChecked = true;

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (ExtPage is null || PagesArea is null)
        {
            return; // XAML を読んでいる途中
        }

        Commit();
        var ext = ExtTab.IsChecked == true;
        PagesArea.Visibility = ext ? Visibility.Collapsed : Visibility.Visible;
        ExtPage.Visibility = ext ? Visibility.Visible : Visibility.Collapsed;
        Live();
    }

    /// <summary>1 秒ごとに変わる文字(下絵の値・外部タイルの残りの時間)。部品は作り直さず、欄も触らない。</summary>
    private void Live()
    {
        if (ExtTab.IsChecked == true)
        {
            ExtPage.Refresh();
        }
        else
        {
            ShowValues();
            WeatherBox.Refresh();
        }
    }

    // ===== 状態の読み(下の行と同じ物) =====

    /// <summary>センサーの状態: disabled・not_running・driver_missing・ok。</summary>
    internal static string SensorStateOf(AppHost host) => host.Dashboard.Sensors.State;

    /// <summary>地震の受信の状態: off・on(受信中)・lost(受信できていません)。</summary>
    internal static string QuakeStateOf(AppHost host) =>
        !host.Settings.QuakeEnabled ? "off" : host.Dashboard.Quake.Connected ? "on" : "lost";

    /// <summary>タイルの種類の名前。Tile_ があればそれ(media は動作の「メディア」と分ける)、無ければ Kind_。</summary>
    internal static string KindName(string kind) => Strings.TryGet("Tile_" + kind) ?? Strings.TryGet("Kind_" + kind) ?? kind;

    /// <summary>DashRules の誤りの符号(too_many_pages・too_many_tiles・unknown_kind)から文言(無い符号は総称の文)。</summary>
    internal static string ErrorText(string code) =>
        Strings.TryGet("DashErr_" + code) is { } t ? string.Format(Strings.Culture, t, DashLimits.MaxPages, DashLimits.MaxTiles) : Strings.Get("Err_Generic");

    // ===== 描き直し =====

    private Dashboard Dash => _host!.Settings.Dashboard;

    private DashPageDef? CurrentPage => Dash.Pages.FirstOrDefault(p => p.Id == _pageId) ?? Dash.Pages.FirstOrDefault();

    private DashTileDef? Selected => _tileId is null ? null : CurrentPage?.Tiles.FirstOrDefault(t => t.Id == _tileId);

    /// <summary>部品の今の値で描き直す。設定も状態も前回と同じなら、値の文字だけを替える(1 秒ごとに来るため。打ちかけの欄は触らない)。</summary>
    internal void Refresh(bool force = false)
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        if (!ReferenceEquals(s.Dashboard, _known))
        {
            // ほかの画面(監視の対象を消した ほか)が並びを変えた。戻すと、そこで消した物が生き返る(関係の無い設定の保存でも物は作り直されるので、中身で見る)
            if (Json(s.Dashboard) != Json(_known))
            {
                _undo.Clear();
                _redo.Clear();
                ShowPageMessage(null); // 前の並びの話
            }

            _known = s.Dashboard;
        }

        var sensor = SensorStateOf(host);
        var quake = QuakeStateOf(host);
        var key = string.Join('|', Ref(s.Dashboard), Ref(s.Monitors), s.Features.Dashboard, s.Features.Ext, s.NowPlayingEnabled, _pageId, _tileId, s.SensorHostEnabled, s.QuakeEnabled, WeatherOff(s),
            sensor, quake, _sensorBusy, _sensorMessage, Strings.Culture.Name);
        if (force || key != _drawn)
        {
            _drawn = key;
            Draw(host, s);
            SensorCheck.IsChecked = s.SensorHostEnabled;
            SensorCheck.IsEnabled = !_sensorBusy;
            ShowSensorState(sensor);
            SensorMessage.Visibility = _sensorMessage is null ? Visibility.Collapsed : Visibility.Visible;
            SensorMessageText.Text = _sensorMessage ?? "";
            QuakeCheck.IsChecked = s.QuakeEnabled;
            ShowQuakeState(quake, host.QuakeSandbox);
        }

        Live();
    }

    /// <summary>参照が変わったかだけを見る印(設定は記録で、保存のたびに作り直される)。</summary>
    private static int Ref(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

    private void Draw(AppHost host, Settings s)
    {
        var pages = s.Dashboard.Pages;
        var page = CurrentPage;
        _pageId = page?.Id;
        if (Selected is null)
        {
            _tileId = null; // 選んでいたタイルが消えた
        }

        _loading = true;
        try
        {
            FeatureOff.Visibility = Show(!s.Features.Dashboard);
            NoPagesPanel.Visibility = Show(page is null);
            PageArea.Visibility = PageTools.Visibility = Show(page is not null);
            FieldKit.ShowUndo(UndoButton, CanUndo, RedoButton, CanRedo, PagesTab);
            PageBar.Visibility = Show(page is not null || CanUndo || CanRedo); // 最後のページを消した後も、戻せる
            ShowTabs(pages);
            ShowBoard(page);
            ShowSide(host, s, page);
            PlaceCards();
        }
        finally
        {
            _loading = false;
        }
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private void ShowTabs(IReadOnlyList<DashPageDef> pages)
    {
        for (var i = 0; i < pages.Count; i++)
        {
            if (i >= _tabs.Count || _tabs[i].Id != pages[i].Id)
            {
                while (_tabs.Count > i)
                {
                    _tabs.RemoveAt(i);
                }

                _tabs.Add(new DashPageTab(pages[i].Id));
            }

            var (tab, page) = (_tabs[i], pages[i]);
            tab.Name = page.Name;
            tab.Selected = page.Id == _pageId;
            tab.Status = page.Apps is { } apps ? Strings.Format("Page_Auto", string.Join(", ", apps.Select(a => a.Exe))) : "";
            tab.Tip = tab.Status.Length > 0 ? $"{page.Name}\n{tab.Status}" : page.Name;
        }

        while (_tabs.Count > pages.Count)
        {
            _tabs.RemoveAt(pages.Count);
        }
    }

    private void OnAreaSize(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < NarrowBelow != _narrow)
        {
            _narrow = !_narrow;
            PageArea.ColumnDefinitions[1].Width = new GridLength(_narrow ? 0 : 16);
            PageArea.ColumnDefinitions[2].Width = new GridLength(_narrow ? 0 : 280);
            Grid.SetRow(Side, _narrow ? 1 : 0);
            Grid.SetColumn(Side, _narrow ? 0 : 2);
            PaletteColumns = _narrow ? 2 : 1;
            PlaceCards();
        }
    }

    /// <summary>センサーと地震の札の置き場所: 横の欄が右にある時は下絵の下(空いている所)、狭い時とページの無い時は一番下。</summary>
    private void PlaceCards()
    {
        var to = _narrow || PageArea.Visibility != Visibility.Visible ? CardsBelow : CardsBeside;
        if (!ReferenceEquals(Cards.Parent, to))
        {
            ((StackPanel)Cards.Parent).Children.Remove(Cards);
            to.Children.Add(Cards);
        }
    }

    /// <summary>センサーの状態の灯と文: 取得中 = 点いた丸、無効 = 消えた輪、起動していない・ドライバが無い = 注意の色の丸(文でも分ける)。</summary>
    internal void ShowSensorState(string state)
    {
        SensorStateText.Text = Strings.TryGet("Sensor_State_" + state) ?? state;
        Lamp(SensorLamp, state switch { "ok" => "on", "disabled" => "off", _ => "warn" });
        SensorStateText.Foreground = (Brush)FindResource(state is "not_running" or "driver_missing" ? "WarningBrush" : "TextBrush");
    }

    /// <summary>地震の受信の灯と文(off・on・lost)。サンドボックスにつないでいる間は札を出す。</summary>
    internal void ShowQuakeState(string state, bool sandbox)
    {
        QuakeStateText.Text = Strings.Get("Quake_State_" + state);
        Lamp(QuakeLamp, state switch { "on" => "on", "off" => "off", _ => "warn" });
        QuakeStateText.Foreground = (Brush)FindResource(state == "lost" ? "WarningBrush" : "TextBrush");
        SandboxChip.Visibility = sandbox && state != "off" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Lamp(Ellipse lamp, string look)
    {
        lamp.Fill = look switch { "on" => (Brush)FindResource("AccentBrush"), "warn" => (Brush)FindResource("WarningBrush"), _ => null };
        lamp.Stroke = look == "off" ? (Brush)FindResource("TextMutedBrush") : null;
        lamp.StrokeThickness = 1.5;
    }

    /// <param name="go">行き先のボタンの字と、押した時にする事(無ければ出さない)。</param>
    private void ShowPageMessage(string? text, (string Label, Action Open)? go = null)
    {
        AppMoved.Visibility = Visibility.Collapsed;
        PageMessage.Visibility = Show(text is not null);
        PageMessageText.Text = text ?? "";
        PageMessageGo.Visibility = Show(go is not null);
        PageMessageGo.Content = go?.Label;
        _messageGo = go?.Open;
        if (text is not null)
        {
            PageMessage.BringIntoView(); // 下の方の種類を押した時も、理由が見えるように
        }
    }

    private void OnMessageGo(object sender, RoutedEventArgs e)
    {
        var go = _messageGo;
        ShowPageMessage(null);
        go?.Invoke();
    }

    // ===== 保存と、元に戻す =====

    /// <summary>並びを書き、前の並びを「元に戻す」に積む。何も変わらなければ、保存も積むこともしない。</summary>
    private void Save(Func<Dashboard, Dashboard> change)
    {
        if (_host is not { } host)
        {
            return;
        }

        var before = host.Settings.Dashboard;
        if (Json(change(before)) != Json(before))
        {
            _ = host.ApplySettingsAsync(s => s with { Dashboard = change(before = s.Dashboard) }); // 設定はこの呼び出しの中で入れ替わる(送るのは後)
            _known = host.Settings.Dashboard;
            _undo.Add(before);
            if (_undo.Count > MaxUndo)
            {
                _undo.RemoveAt(0);
            }

            _redo.Clear();
        }

        Refresh(force: true);
    }

    private static string Json(object? o) => JsonSerializer.Serialize(o, SettingsStore.Options);

    private static Dashboard ReplacePage(Dashboard d, string pageId, Func<DashPageDef, DashPageDef> change) =>
        d with { Pages = d.Pages.Select(p => p.Id == pageId ? change(p) : p).ToList() };

    private static Dashboard ReplaceTile(Dashboard d, DashTileDef tile) =>
        d with { Pages = d.Pages.Select(p => p.Tiles.Any(t => t.Id == tile.Id) ? p with { Tiles = p.Tiles.Select(t => t.Id == tile.Id ? tile : t).ToList() } : p).ToList() };

    /// <summary>「ページとタイル」を出している(窓の Ctrl+Z・Ctrl+Y を受ける)。</summary>
    internal bool Editing => PagesTab.IsChecked == true;

    internal bool CanUndo => _undo.Count > 0;

    internal bool CanRedo => _redo.Count > 0;

    internal void Undo() => Step(_undo, _redo);

    internal void Redo() => Step(_redo, _undo);

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private void OnRedo(object sender, RoutedEventArgs e) => Redo();

    /// <summary>from の末尾の並びにし、今の並びを to に積む。変わったページを開き、戻ってきたタイル・変わったタイルを選ぶ。</summary>
    private void Step(List<Dashboard> from, List<Dashboard> to)
    {
        CancelDrag();
        Commit(); // 打ちかけの欄は、先に 1 回分の変更にする(「元に戻す」ならそれが戻る。「やり直す」は、変えた後には無い)
        if (_host is not { } host || from.Count == 0)
        {
            return;
        }

        var back = from[^1];
        from.RemoveAt(from.Count - 1);
        var now = host.Settings.Dashboard;
        _ = host.ApplySettingsAsync(s => s with { Dashboard = back });
        _known = host.Settings.Dashboard;
        to.Add(now);
        _fields = null; // 欄も、戻した中身にする
        var changed = back.Pages.Where(p => Json(p) != Json(now.Pages.FirstOrDefault(x => x.Id == p.Id))).ToList();
        if ((changed.Find(p => p.Id == _pageId) ?? changed.FirstOrDefault()) is { } page) // アプリを移すと 2 ページ変わる。開いている方のまま
        {
            _pageId = page.Id;
            var was = now.Pages.FirstOrDefault(p => p.Id == page.Id);
            _tileId = was is null || Json(was.Apps) != Json(page.Apps) ? null : page.Tiles.FirstOrDefault(t => !was.Tiles.Contains(t))?.Id ?? _tileId; // アプリが変わったら、その一覧を見せる
        }

        ShowPageMessage(null);
        Refresh(force: true);
    }

    // ===== ページ =====

    private void OnPageTab(object sender, RoutedEventArgs e)
    {
        if (!_loading && sender is RadioButton { Tag: string id })
        {
            OpenPage(id);
        }
    }

    internal void OpenPage(string id)
    {
        if (id != _pageId)
        {
            Commit();
            _pageId = id;
            _tileId = null;
            ShowPageMessage(null);
            Refresh(force: true);
        }
    }

    /// <summary>ページを足す(10 まで。超えるなら文を出して足さない)。</summary>
    internal void AddPage()
    {
        if (_host is not { } host)
        {
            return;
        }

        Commit();
        if (!DashRules.CanAddPage(host.Settings.Dashboard))
        {
            ShowPageMessage(ErrorText("too_many_pages"));
            return;
        }

        var page = new DashPageDef { Id = Guid.NewGuid().ToString(), Name = Strings.Format("Page_New", host.Settings.Dashboard.Pages.Count + 1) };
        _pageId = page.Id;
        _tileId = null;
        ShowPageMessage(null);
        Save(d => d with { Pages = [.. d.Pages, page] });
    }

    private void OnAddPage(object sender, RoutedEventArgs e) => AddPage();

    private void OnRenamePage(object sender, RoutedEventArgs e)
    {
        Commit();
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Rename, Strings.Get("Rename_Title"), "", Strings.Get("Rename_Ok"), name =>
        {
            name = name.Trim();
            if (name.Length > 0)
            {
                Save(d => ReplacePage(d, page.Id, p => p with { Name = name }));
            }
        }, Input: page.Name));
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        Commit();
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", page.Name), Strings.Format("Dash_DeletePageBody", page.Tiles.Count),
            Strings.Get("Confirm_DeleteOk"), _ => DeletePage(page.Id), Danger: true));
    }

    /// <summary>ページを消し、隣のページを開く。</summary>
    internal void DeletePage(string pageId)
    {
        var pages = Dash.Pages.ToList();
        var at = pages.FindIndex(p => p.Id == pageId);
        pages.RemoveAll(p => p.Id == pageId);
        _pageId = pages.ElementAtOrDefault(Math.Clamp(at, 0, Math.Max(0, pages.Count - 1)))?.Id;
        _tileId = null;
        ShowPageMessage(null);
        Save(d => d with { Pages = d.Pages.Where(p => p.Id != pageId).ToList() });
    }

    // ===== このページを出すアプリ =====

    /// <summary>そのアプリが前に来たら、開いているページを出す(初めは、離れたら戻す)。ほかのページにあれば「戻す」の設定ごと移して、そう知らせる(1 つの exe は 1 つのページ)。</summary>
    internal bool AddApp(string text)
    {
        var exe = PanelEditor.NormalizeExe(text);
        if (exe.Length == 0 || _host is null || CurrentPage is not { } page)
        {
            return false;
        }

        ShowPageMessage(null);
        var from = Dash.Pages.FirstOrDefault(p => p.Apps?.Any(a => a.Exe == exe) == true);
        if (from?.Id == page.Id)
        {
            return true; // もう、このページにある
        }

        var app = from?.Apps?.First(a => a.Exe == exe) ?? new DashApp { Exe = exe, Back = true };
        Save(d => ReplacePage(EachApp(d, a => a.Exe == exe ? null : a), page.Id, p => p with { Apps = [.. p.Apps ?? [], app] }));
        if (from is not null)
        {
            AppMovedText.Text = Strings.Format("Rule_Moved", exe, from.Name);
            AppMoved.Visibility = Visibility.Visible;
            AppMoved.BringIntoView();
            Motion.Appear(AppMoved);
            UIElementAutomationPeer.CreatePeerForElement(AppMovedText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        return true;
    }

    internal void RemoveApp(string exe)
    {
        ShowPageMessage(null);
        Save(d => EachApp(d, a => a.Exe == exe ? null : a));
    }

    /// <summary>そのアプリから離れた時に、前の画面へ戻すか。</summary>
    internal void SetAppBack(string exe, bool back)
    {
        ShowPageMessage(null);
        Save(d => EachApp(d, a => a.Exe == exe ? a with { Back = back } : a));
    }

    /// <param name="change">null にした物は外れる。</param>
    private static Dashboard EachApp(Dashboard d, Func<DashApp, DashApp?> change) =>
        d with { Pages = [.. d.Pages.Select(p => p.Apps is null ? p : p with { Apps = [.. p.Apps.Select(change).OfType<DashApp>()] })] };

    /// <summary>開いているアプリの一覧を閉じる(Esc)。出ていなければ偽。</summary>
    internal bool CloseApps() => Editing && Rules.CloseOpen();

    // ===== タイルを足す・並べる・外す =====

    /// <summary>天気をまだ出せない理由(Dash_Off_ の続き)。出せるなら null。</summary>
    private static string? WeatherOff(Settings s) => !s.Weather.Enabled ? "weather" : s.Weather.Lat is null ? "weatherPlace" : null;

    /// <summary>天気の札を見える所へ出して、次に触る所にフォーカスを移す。</summary>
    private void GoWeather()
    {
        WeatherBox.BringIntoView();
        (_host?.Settings.Weather.Enabled == true ? WeatherBox.SearchBox : (UIElement)WeatherBox.WeatherCheck).Focus();
    }

    private void OnWeatherCredit(object sender, RoutedEventArgs e) => _host?.OpenWeatherSite();

    /// <summary>種類の一覧: 記号・名前・何が出るか。元になる物がまだ使えない種類は、代わりにその事を書く(足すことはできる)。</summary>
    private void ShowPalette(Settings s)
    {
        string? Off(string kind) => kind switch
        {
            "cpuTemp" or "gpuTemp" or "fan" when !s.SensorHostEnabled => "sensor",
            "quakeList" or "quakeBanner" when !s.QuakeEnabled => "quake",
            "media" when !s.NowPlayingEnabled => "media",
            "ext" when !s.Features.Ext => "ext",
            "monitor" when s.Monitors.Count == 0 => "monitor",
            "weather" => WeatherOff(s),
            _ => null,
        };
        var rows = DashLimits.Kinds.Select(k => new DashKindRow(k, Strings.Get(Off(k) is { } off ? "Dash_Off_" + off : "KindLine_" + k), Off(k) is not null)).ToList();
        var key = string.Join('|', rows.Select(r => r.Line));
        if (key != _paletteDrawn)
        {
            _paletteDrawn = key;
            Palette.ItemsSource = rows;
        }
    }

    private void OnAddKind(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string kind })
        {
            AddTile(kind);
        }
    }

    /// <summary>タイルを足して選ぶ(24 まで)。対象の要る種類は、このページにまだ無い物を仮に選んでおく。選べる物が無ければ、理由と行き先を出す。</summary>
    internal void AddTile(string kind)
    {
        Commit();
        if (_host is not { } host || CurrentPage is not { } page)
        {
            return;
        }

        if (!DashRules.CanAddTile(page))
        {
            ShowPageMessage(ErrorText("too_many_tiles"));
            return;
        }

        // 仮決め: 単位は種類で決める(端末はそのまま出す)。cpu・gpu・memory・battery・disk は %、温度は ℃、fan は rpm
        var tile = new DashTileDef
        {
            Id = Guid.NewGuid().ToString(),
            Kind = kind,
            Unit = kind switch { "cpu" or "gpu" or "memory" or "battery" or "disk" => "%", "cpuTemp" or "gpuTemp" => "\u2103", "fan" => "rpm", "weather" => "°C", _ => null },
            Size = kind == "weather" ? "wide" : null,
            Drive = kind == "disk" ? "C:" : null,
            Fan = kind == "fan" ? "fan:1" : null,
            WarnAt = kind is "cpuTemp" or "gpuTemp" ? DefaultWarnAt : null,
        };
        if (kind == "monitor")
        {
            var monitors = host.Settings.Monitors;
            if ((monitors.FirstOrDefault(m => page.Tiles.All(t => t.MonitorId != m.Id)) ?? monitors.FirstOrDefault()) is not { } monitor)
            {
                ShowPageMessage(Strings.Get("Dash_MonitorNone"), (Strings.Get("Dash_GoMonitors"), _openMonitors));
                return;
            }

            tile = tile with { MonitorId = monitor.Id };
        }
        else if (kind == "ext")
        {
            if (ExtPicks(host, page, null).FirstOrDefault() is not { } pick)
            {
                var why = !host.Settings.Features.Ext ? "Dash_Off_ext" : host.Ext.Choices.Count == 0 ? "Dash_NoExt" : "Dash_ExtUsed";
                ShowPageMessage(Strings.Get(why), (Strings.Get("Dash_GoExt"), () => ShowTab(ext: true)));
                return;
            }

            tile = tile with { Source = pick.Source, ExtId = pick.Id };
        }

        if (DashRules.CheckTile(tile) is { } code)
        {
            ShowPageMessage(ErrorText(code)); // 画面の選びからは出ない(知らない種類)。Core の判定に合わせて止める
            return;
        }

        tile = tile with { Title = DefaultTitle(host, tile) };
        ShowPageMessage(null);
        _tileId = tile.Id;
        Save(d => ReplacePage(d, page.Id, p => p with { Tiles = [.. p.Tiles, tile] }));
        FocusTile();
        Motion.Appear(EditForm);
        if (kind == "weather" && WeatherOff(host.Settings) is { } off)
        {
            ShowPageMessage(Strings.Get("Dash_Off_" + off), (Strings.Get("Dash_GoWeather"), GoWeather)); // 足したが、まだ何も出ない。オンにする道を出す
        }
    }

    /// <summary>見出しを空にした時の題。外部タイルは空のまま(ファイルの題を出す)。</summary>
    private static string DefaultTitle(AppHost host, DashTileDef t) => t.Kind switch
    {
        "disk" => Strings.Format("Dash_DiskTitle", t.Drive ?? ""),
        "fan" => Strings.Format("Dash_FanTitle", FanNumber(t)),
        "monitor" => host.Settings.Monitors.FirstOrDefault(m => m.Id == t.MonitorId)?.Name ?? KindName(t.Kind),
        "ext" => "",
        _ => KindName(t.Kind),
    };

    private static string FanNumber(DashTileDef t) => t.Fan is { } f && f.StartsWith("fan:", StringComparison.Ordinal) ? f["fan:".Length..] : "";

    /// <summary>今のページの中でタイルを to 番目(0 から)へ移す。</summary>
    internal void MoveTile(string id, int to)
    {
        if (CurrentPage is { } page && page.Tiles.FirstOrDefault(t => t.Id == id) is { } tile)
        {
            var list = page.Tiles.Where(t => t.Id != id).ToList();
            list.Insert(Math.Clamp(to, 0, list.Count), tile);
            Save(d => ReplacePage(d, page.Id, p => p with { Tiles = list }));
        }
    }

    /// <summary>選んだタイルを前か後ろへ 1 つ(帯は升目に入らないので飛ばす)。行き先の番号。無ければ -1。</summary>
    private int Neighbor(int step)
    {
        var tiles = CurrentPage?.Tiles ?? [];
        var at = tiles.ToList().FindIndex(t => t.Id == _tileId);
        if (at < 0 || tiles[at].Kind == "quakeBanner")
        {
            return -1;
        }

        do
        {
            at += step;
        }
        while (at >= 0 && at < tiles.Count && tiles[at].Kind == "quakeBanner");
        return at < tiles.Count ? at : -1;
    }

    internal void MoveSelected(int step)
    {
        Commit();
        if (_tileId is { } id && Neighbor(step) is >= 0 and var to)
        {
            MoveTile(id, to);
        }
    }

    private void OnEarlier(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnLater(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void OnRemoveTile(object sender, RoutedEventArgs e)
    {
        if (_tileId is { } id)
        {
            RemoveTile(id);
            FocusSide();
        }
    }

    /// <summary>タイルを外す(「元に戻す」で戻る)。next は、外した後に選ぶタイル。</summary>
    internal void RemoveTile(string id, string? next = null)
    {
        if (CurrentPage is { } page)
        {
            if (id == _tileId)
            {
                _tileId = next;
            }

            ShowPageMessage(null);
            Save(d => ReplacePage(d, page.Id, p => p with { Tiles = p.Tiles.Where(t => t.Id != id).ToList() }));
        }
    }

    // ===== 選んだタイルの欄 =====

    /// <summary>タイルを選ぶ(null は選びを外して、種類の一覧に戻る)。打ちかけの欄は先に書き込む。</summary>
    internal void SelectTile(string? id)
    {
        Commit();
        if (id == _tileId)
        {
            return;
        }

        var swap = _tileId is null || id is null; // 一覧と欄が入れ替わる時だけ動かす(矢印で選び替えるたびに、欄が明滅しないように)
        _tileId = id;
        ShowPageMessage(null);
        Refresh(force: true);
        if (swap)
        {
            Motion.Appear(_tileId is null ? Side : EditForm);
        }
    }

    private void OnBackToKinds(object sender, RoutedEventArgs e)
    {
        SelectTile(null);
        FocusSide();
    }

    private void ShowSide(AppHost host, Settings s, DashPageDef? page)
    {
        var tile = Selected;
        SideBox.Header = Strings.Get(tile is null ? "Dash_AddHeader" : "Dash_EditHeader");
        SideBox.Tag = tile is null ? Glyphs.Add : Glyphs.Rename;
        AppsBox.Visibility = Palette.Visibility = Show(tile is null);
        EditForm.Visibility = Show(tile is not null);
        ShowPalette(s);
        Rules.Show(page?.Id ?? "", [.. (page?.Apps ?? []).Select(a => new RuleRow(a.Exe, a.Back))]);
        if (tile is not null)
        {
            Rules.CloseOpen(); // 隠れた一覧が、次の Esc を取らないように
        }

        if (tile is null || page is null)
        {
            _fields = null;
            return;
        }

        ShowTargets(host, s, page, tile);
        if (tile != _fields)
        {
            LoadFields(tile);
        }

        TitleNote.Text = Strings.Format("Dash_TitleDefault", tile.Kind == "ext" ? host.Ext.Find(tile.Source, tile.ExtId)?.Title ?? $"{tile.Source} / {tile.ExtId}" : DefaultTitle(host, tile));
        EarlierButton.Visibility = LaterButton.Visibility = SizeField.Visibility = Show(tile.Kind != "quakeBanner");
        EarlierButton.IsEnabled = Neighbor(-1) >= 0;
        LaterButton.IsEnabled = Neighbor(1) >= 0;
    }

    /// <summary>監視の対象と外部タイルの候補。中身が変わった時だけ入れ替える(開いている一覧を閉じさせない)。</summary>
    private void ShowTargets(AppHost host, Settings s, DashPageDef page, DashTileDef tile)
    {
        if (tile.Kind == "monitor")
        {
            if (!ReferenceEquals(MonitorBox.ItemsSource, s.Monitors))
            {
                MonitorBox.ItemsSource = s.Monitors;
            }

            MonitorBox.SelectedItem = s.Monitors.FirstOrDefault(m => m.Id == tile.MonitorId);
            MonitorError.Text = MonitorBox.SelectedItem is not null ? "" : Strings.Get(s.Monitors.Count > 0 ? "Dash_MonitorPick" : "Dash_MonitorNone");
            MonitorError.Visibility = Show(MonitorError.Text.Length > 0);
        }
        else if (tile.Kind == "ext")
        {
            var picks = ExtPicks(host, page, tile);
            if (ExtBox.ItemsSource is not List<DashExtPick> old || !old.Select(p => (p.Source, p.Id, p.Text)).SequenceEqual(picks.Select(p => (p.Source, p.Id, p.Text))))
            {
                ExtBox.ItemsSource = picks;
            }

            ExtBox.SelectedItem = ExtBox.Items.Cast<DashExtPick>().FirstOrDefault(p => IsPick(tile, p));
        }
    }

    /// <summary>このページに置ける外部タイル(同じ物は 1 ページに 1 枚)。own は選んでいるタイルで、ファイルが無くなっていても残す(閉じた欄が空に見えないように)。</summary>
    private static List<DashExtPick> ExtPicks(AppHost host, DashPageDef page, DashTileDef? own)
    {
        var picks = (host.Settings.Features.Ext ? host.Ext.Choices : [])
            .Select(c => new DashExtPick(c.Source, c.Id, $"{c.SourceTitle} / {c.Title}"))
            .Where(p => page.Tiles.All(t => t == own || !IsPick(t, p))).ToList();
        if (own is not null && !picks.Exists(p => IsPick(own, p)))
        {
            picks.Insert(0, new DashExtPick(own.Source ?? "", own.ExtId ?? "", $"{own.Source} / {own.ExtId}"));
        }

        return picks;
    }

    private static bool IsPick(DashTileDef t, DashExtPick p) => t.Kind == "ext" && p.Source == (t.Source ?? "") && p.Id == (t.ExtId ?? "");

    private void LoadFields(DashTileDef t)
    {
        _fields = t;
        KindGlyph.Text = DashKinds.GlyphOf(t.Kind);
        KindText.Text = KindName(t.Kind);
        KindNote.Text = Strings.TryGet("KindNote_" + t.Kind) ?? "";
        KindNote.Visibility = Show(KindNote.Text.Length > 0);
        FieldKit.Put(TitleBox, t.Title);
        FieldKit.Put(DriveBox, t.Drive ?? "");
        FieldKit.Put(FanBox, FanNumber(t));
        FieldKit.Put(WarnBox, WarnText(t));
        DriveField.Visibility = Show(t.Kind == "disk");
        FanField.Visibility = Show(t.Kind == "fan");
        MonitorField.Visibility = Show(t.Kind == "monitor");
        ExtField.Visibility = Show(t.Kind == "ext");
        WarnField.Visibility = Show(t.Kind is "cpuTemp" or "gpuTemp");
        foreach (var size in SizeBox.Children.OfType<RadioButton>())
        {
            size.IsChecked = (string)size.Tag == (t.Size ?? "");
        }

        ShowFieldErrors(false, false, false);
    }

    private static string WarnText(DashTileDef t) => (t.WarnAt ?? DefaultWarnAt).ToString(CultureInfo.InvariantCulture);

    private void ShowFieldErrors(bool drive, bool fan, bool warn)
    {
        DriveError.Visibility = Show(drive);
        FanError.Visibility = Show(fan);
        WarnError.Visibility = Show(warn);
    }

    private void OnFieldLeft(object sender, RoutedEventArgs e) => Commit();

    private void OnFieldKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Commit();
        }
    }

    private void OnTargetPicked(object sender, SelectionChangedEventArgs e) => Commit();

    /// <summary>欄の値を、選んでいるタイルに書き込む。誤りのある欄は下に文を出して、その欄だけ前の値のまま(ほかの欄は書く)。</summary>
    internal void Commit()
    {
        if (_loading || _host is not { } host || _fields is not { } was || Selected is not { } tile || tile != was)
        {
            return;
        }

        var next = tile;
        bool badDrive = false, badFan = false, badWarn = false;
        switch (tile.Kind)
        {
            case "disk":
                var drive = NormalizeDrive(DriveBox.Text);
                badDrive = drive is null;
                next = next with { Drive = drive ?? tile.Drive };
                break;
            case "fan":
                badFan = !MainView.TryRange(FanBox.Text, 1, 99, out var n);
                next = next with { Fan = badFan ? tile.Fan : $"fan:{n}" };
                break;
            case "cpuTemp" or "gpuTemp" when WarnBox.Text.Trim() != WarnText(tile):
                badWarn = !double.TryParse(WarnBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || !(w >= MinWarnAt && w <= MaxWarnAt); // NaN もここで断る(JSON に書けない)
                next = next with { WarnAt = badWarn ? tile.WarnAt : w };
                break;
            case "monitor" when MonitorBox.SelectedItem is MonitorDef m:
                next = next with { MonitorId = m.Id };
                break;
            case "ext" when ExtBox.SelectedItem is DashExtPick p && !IsPick(tile, p):
                next = next with { Source = p.Source, ExtId = p.Id };
                break;
        }

        ShowFieldErrors(badDrive, badFan, badWarn);
        var title = TitleBox.Text.Trim();
        if (title != tile.Title || next != tile)
        {
            // 空なら既定の題。対象を替えた時、題が前の対象の既定のままなら、新しい対象の既定に付け替える
            next = next with { Title = title.Length == 0 || title == DefaultTitle(host, tile) ? DefaultTitle(host, next) : title };
        }

        // 誤りの無い欄は、書いた形にそろえる(d → D:、02 → 2)
        TitleBox.Text = next.Title;
        DriveBox.Text = badDrive ? DriveBox.Text : next.Drive ?? "";
        FanBox.Text = badFan ? FanBox.Text : FanNumber(next);
        WarnBox.Text = badWarn ? WarnBox.Text : WarnText(next);
        if (next != tile)
        {
            _fields = next; // 誤りのある欄の打ちかけを、描き直しで消さない
            Save(d => ReplaceTile(d, next));
        }
    }

    private void OnSizePicked(object sender, RoutedEventArgs e)
    {
        if (!_loading && sender is RadioButton { Tag: string size })
        {
            SetSize(size.Length == 0 ? null : size);
        }
    }

    /// <summary>升目の大きさ(small・wide・large、null は種類に任せる)。</summary>
    internal void SetSize(string? size)
    {
        Commit();
        if (Selected is { } tile && tile.Size != size)
        {
            _fields = tile with { Size = size };
            Save(d => ReplaceTile(d, _fields));
        }
    }

    /// <summary>ドライブの欄の文字を "C:" の形にする。形が違えば null。</summary>
    internal static string? NormalizeDrive(string text)
    {
        var t = text.Trim().TrimEnd('\\');
        return DriveLetter().IsMatch(t) ? char.ToUpperInvariant(t[0]) + ":" : null;
    }

    [GeneratedRegex(@"^[A-Za-z]:?$")]
    private static partial Regex DriveLetter();

    // ===== センサーと地震 =====

    private void OnSensor(object sender, RoutedEventArgs e)
    {
        var on = SensorCheck.IsChecked == true;
        SensorCheck.IsChecked = _host?.Settings.SensorHostEnabled; // 見た目は設定で決める(オンは確かめと UAC の後)
        if (on)
        {
            AskSensors();
        }
        else
        {
            _ = SetSensorsAsync(false);
        }
    }

    /// <summary>オンにする時の確かめ(§3.5 の文)。「登録する」でタスクを登録する。</summary>
    internal void AskSensors() =>
        _ask(new Confirmation(Glyphs.Sensor, Strings.Get("Dash_SensorHeader"), Strings.Get("Dash_SensorConfirm"), Strings.Get("Dash_SensorOk"), input => _ = SetSensorsAsync(true)));

    /// <summary>
    /// タスクを登録(オン)・削除(オフ)してから sensorHostEnabled を書く。UAC で断られたら設定を変えず「管理者の確認が要ります」(§10)。
    /// 仮決め: オフで削除を断られたときもオンのまま(タスクが残っている間は動くため)。タスクが無ければ UAC を出さずにオフにする。
    /// </summary>
    internal async Task SetSensorsAsync(bool on)
    {
        if (_host is not { } host || _sensorBusy)
        {
            return;
        }

        _sensorBusy = true;
        _sensorMessage = null;
        Refresh();
        bool ok;
        try
        {
            // オフでタスクが元から無いときは UAC を出さずに設定だけ切る(SensorHost.exe が無いと削除は偽になり、切れなくなるため)
            ok = on ? await host.SensorTask.InstallAsync().ConfigureAwait(true)
                : !host.SensorTask.IsInstalled() || await host.SensorTask.RemoveAsync().ConfigureAwait(true);
        }
        finally
        {
            _sensorBusy = false;
        }

        if (ok)
        {
            await host.ApplySettingsAsync(s => s with { SensorHostEnabled = on }).ConfigureAwait(true);
        }
        else
        {
            _sensorMessage = Strings.Get("Dash_SensorNeedsAdmin");
            host.Log.Write($"SensorHost のタスクの{(on ? "登録" : "削除")}が断られた");
        }

        Refresh(force: true);
    }

    private void OnQuake(object sender, RoutedEventArgs e)
    {
        var on = QuakeCheck.IsChecked == true;
        QuakeCheck.IsChecked = _host?.Settings.QuakeEnabled;
        if (on)
        {
            AskQuake();
        }
        else
        {
            SetQuake(false);
        }
    }

    /// <summary>オンにする時の確かめ(§3.5 の文)。</summary>
    internal void AskQuake() =>
        _ask(new Confirmation(Glyphs.Quake, Strings.Get("Dash_QuakeSwitch"), Strings.Get("Dash_QuakeConfirm"), Strings.Get("Dash_QuakeOk"), _ => SetQuake(true)));

    internal void SetQuake(bool on)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(s => s with { QuakeEnabled = on });
            Refresh(force: true);
        }
    }
}
