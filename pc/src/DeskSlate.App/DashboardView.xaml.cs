// P5 ダッシュボードの編集(画面設計書 §3.5・FR-16〜FR-20): ページ(10 まで)とタイル(1 ページ 24 まで)の並びを settings.dashboard に書く。値は端末へ DeskHub が送る。
// センサーの取得のスイッチは ISensorTask(UAC)を通してから sensorHostEnabled を書き、地震のスイッチは確かめてから quakeEnabled を書く。
// 状態の文(センサー・地震)は DashboardService から読む。合流まで(Dashboard が null)は設定から決め、Smoke と --shots は Show〜 に値を渡して写す。
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>タイルの並びの 1 行(画面に出す形)。Missing = 指す監視の対象が無い。</summary>
public sealed record DashTileRow(string Id, int Number, string Title, string KindName, string Detail, bool Editing, bool CanUp, bool CanDown, bool Missing);

public partial class DashboardView : UserControl
{
    /// <summary>温度の「注意」の範囲(仮決め。§9.8 は既定 85 ℃ だけを決めている)。</summary>
    internal const double MinWarnAt = 20, MaxWarnAt = 120, DefaultWarnAt = 85;

    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private string? _pageId;
    private string? _editingId;
    private bool _sensorBusy;
    private string? _sensorMessage;
    private string? _drawn;
    private string? _dragId;
    private Point _dragStart;

    public DashboardView()
    {
        InitializeComponent();
        foreach (var kind in DashLimits.Kinds)
        {
            KindBox.Items.Add(new ComboBoxItem { Tag = kind, Content = KindName(kind) });
        }

        KindBox.SelectedIndex = DashLimits.Kinds.ToList().IndexOf("cpu");
    }

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        _host = host;
        _ask = ask;
        Refresh(force: true);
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

    /// <summary>部品の今の値で描き直す。中身が前回と同じなら何もしない(1 秒ごとに来るため。打ちかけの欄は触らない)。</summary>
    internal void Refresh(bool force = false)
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        var sensor = SensorStateOf(host);
        var quake = QuakeStateOf(host);
        var key = string.Join('|', Ref(s.Dashboard), Ref(s.Monitors), s.Features.Dashboard, _pageId, _editingId, s.SensorHostEnabled, s.QuakeEnabled,
            sensor, quake, _sensorBusy, _sensorMessage, Strings.Culture.Name);
        if (!force && key == _drawn)
        {
            return;
        }

        _drawn = key;
        FeatureOff.Visibility = s.Features.Dashboard ? Visibility.Collapsed : Visibility.Visible;
        var pages = s.Dashboard.Pages;
        NoPagesPanel.Visibility = pages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageArea.Visibility = pages.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var page = CurrentPage;
        _pageId = page?.Id;
        PageBox.ItemsSource = pages;
        PageBox.SelectedItem = page;
        var tiles = page?.Tiles ?? [];
        TileList.ItemsSource = tiles.Select((t, i) => RowOf(t, i, tiles.Count, s.Monitors) with { Editing = t.Id == _editingId }).ToList();
        NoTiles.Visibility = tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TileCount.Text = $"{tiles.Count} / {DashLimits.MaxTiles}";
        MonitorBox.ItemsSource = s.Monitors;
        if (_editingId is not null && tiles.All(t => t.Id != _editingId))
        {
            EndEdit(); // 編集していたタイルが消えた
        }

        SensorCheck.IsChecked = s.SensorHostEnabled;
        SensorCheck.IsEnabled = !_sensorBusy;
        ShowSensorState(sensor);
        SensorMessage.Visibility = _sensorMessage is null ? Visibility.Collapsed : Visibility.Visible;
        SensorMessageText.Text = _sensorMessage ?? "";
        QuakeCheck.IsChecked = s.QuakeEnabled;
        ShowQuakeState(quake, host.QuakeSandbox);
    }

    /// <summary>参照が変わったかだけを見る印(設定は記録で、保存のたびに作り直される)。</summary>
    private static int Ref(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

    private static DashTileRow RowOf(DashTileDef t, int index, int count, IReadOnlyList<MonitorDef> monitors)
    {
        var missing = false;
        var detail = t.Kind switch
        {
            "disk" => t.Drive ?? "",
            "fan" => t.Fan ?? "",
            "cpuTemp" or "gpuTemp" => Strings.Format("Dash_WarnDetail", (t.WarnAt ?? DefaultWarnAt).ToString("0.#", CultureInfo.InvariantCulture)),
            "monitor" => monitors.FirstOrDefault(m => m.Id == t.MonitorId)?.Name ?? MissingText(out missing),
            "quakeList" or "quakeBanner" => Strings.Get("Dash_QuakeSourceShort"),
            _ => "",
        };
        return new DashTileRow(t.Id, index + 1, t.Title, KindName(t.Kind), detail, false, index > 0, index < count - 1, missing);
    }

    private static string MissingText(out bool missing)
    {
        missing = true;
        return Strings.Get("Dash_MonitorMissing");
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

    private void ShowPageMessage(string? text)
    {
        PageMessage.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        PageMessageText.Text = text ?? "";
    }

    // ===== 保存 =====

    private void SaveDashboard(Func<Dashboard, Dashboard> change)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(host.Settings with { Dashboard = change(host.Settings.Dashboard) });
            Refresh(force: true);
        }
    }

    private static Dashboard ReplacePage(Dashboard d, string pageId, Func<DashPageDef, DashPageDef> change) =>
        d with { Pages = d.Pages.Select(p => p.Id == pageId ? change(p) : p).ToList() };

    // ===== ページ =====

    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageBox.SelectedItem is DashPageDef page && page.Id != _pageId)
        {
            _pageId = page.Id;
            EndEdit();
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

        var count = host.Settings.Dashboard.Pages.Count;
        if (!DashRules.CanAddPage(host.Settings.Dashboard))
        {
            ShowPageMessage(ErrorText("too_many_pages"));
            return;
        }

        var page = new DashPageDef { Id = Guid.NewGuid().ToString(), Name = Strings.Format("Page_New", count + 1) };
        _pageId = page.Id;
        EndEdit();
        ShowPageMessage(null);
        SaveDashboard(d => d with { Pages = [.. d.Pages, page] });
    }

    private void OnAddPage(object sender, RoutedEventArgs e) => AddPage();

    private void OnRenamePage(object sender, RoutedEventArgs e)
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Rename, Strings.Get("Rename_Title"), "", Strings.Get("Rename_Ok"), name =>
        {
            name = name.Trim();
            if (name.Length > 0)
            {
                SaveDashboard(d => ReplacePage(d, page.Id, p => p with { Name = name }));
            }
        }, Input: page.Name));
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", page.Name), Strings.Format("Dash_DeletePageBody", page.Tiles.Count),
            Strings.Get("Confirm_DeleteOk"), _ => DeletePage(page.Id), Danger: true));
    }

    internal void DeletePage(string pageId)
    {
        _pageId = null;
        EndEdit();
        ShowPageMessage(null);
        SaveDashboard(d => d with { Pages = d.Pages.Where(p => p.Id != pageId).ToList() });
    }

    // ===== タイルの並び =====

    /// <summary>今のページの中でタイルを to 番目(0 から)へ移す。</summary>
    internal void MoveTile(string id, int to)
    {
        if (CurrentPage is not { } page || page.Tiles.FirstOrDefault(t => t.Id == id) is not { } tile)
        {
            return;
        }

        var list = page.Tiles.Where(t => t.Id != id).ToList();
        list.Insert(Math.Clamp(to, 0, list.Count), tile);
        if (!list.SequenceEqual(page.Tiles))
        {
            SaveDashboard(d => ReplacePage(d, page.Id, p => p with { Tiles = list }));
        }
    }

    private int IndexOf(string id) => CurrentPage?.Tiles.ToList().FindIndex(t => t.Id == id) ?? -1;

    private void OnMoveUp(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            MoveTile(id, IndexOf(id) - 1);
        }
    }

    private void OnMoveDown(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            MoveTile(id, IndexOf(id) + 1);
        }
    }

    private void OnGripDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            _dragId = id;
            _dragStart = e.GetPosition(this);
        }
    }

    private void OnRowMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragId is not { } id || sender is not Border row)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragId = null;
            return;
        }

        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance)
        {
            return;
        }

        _dragId = null;
        DragDrop.DoDragDrop(row, new DataObject(typeof(TileDrag), new TileDrag(id)), DragDropEffects.Move);
    }

    /// <summary>引いているタイル(ほかのアプリから落とされた物と分ける)。</summary>
    private sealed record TileDrag(string Id);

    private void OnRowDragEnter(object sender, DragEventArgs e)
    {
        if (sender is Border row && e.Data.GetDataPresent(typeof(TileDrag)))
        {
            row.BorderBrush = (Brush)FindResource("AccentBrush");
        }
    }

    private void OnRowDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border row)
        {
            row.ClearValue(Border.BorderBrushProperty);
        }
    }

    private void OnRowDrop(object sender, DragEventArgs e)
    {
        if (sender is Border { Tag: string target } row && e.Data.GetData(typeof(TileDrag)) is TileDrag drag)
        {
            row.ClearValue(Border.BorderBrushProperty);
            MoveTile(drag.Id, IndexOf(target));
        }
    }

    private void OnRemoveTile(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            RemoveTile(id);
        }
    }

    internal void RemoveTile(string id)
    {
        if (CurrentPage is { } page)
        {
            if (_editingId == id)
            {
                EndEdit();
            }

            SaveDashboard(d => ReplacePage(d, page.Id, p => p with { Tiles = p.Tiles.Where(t => t.Id != id).ToList() }));
        }
    }

    // ===== タイルを足す・変える =====

    private string SelectedKind => (KindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "cpu";

    private void OnKindChanged(object sender, SelectionChangedEventArgs e) => ShowFields();

    /// <summary>種類ごとの欄だけを出す(disk はドライブ、fan は番号、monitor は対象、温度はしきい値)。</summary>
    private void ShowFields()
    {
        var kind = SelectedKind;
        DriveField.Visibility = kind == "disk" ? Visibility.Visible : Visibility.Collapsed;
        FanField.Visibility = kind == "fan" ? Visibility.Visible : Visibility.Collapsed;
        MonitorField.Visibility = kind == "monitor" ? Visibility.Visible : Visibility.Collapsed;
        WarnField.Visibility = kind is "cpuTemp" or "gpuTemp" ? Visibility.Visible : Visibility.Collapsed;
        KindNote.Text = Strings.TryGet("KindNote_" + kind) ?? "";
        KindNote.Visibility = KindNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (WarnBox.Text.Length == 0)
        {
            WarnBox.Text = DefaultWarnAt.ToString(CultureInfo.InvariantCulture);
        }

        if (DriveBox.Text.Length == 0)
        {
            DriveBox.Text = "C:";
        }

        if (FanBox.Text.Length == 0)
        {
            FanBox.Text = "1";
        }

        ShowFieldErrors(null, null, null, null);
    }

    /// <summary>種類を選ぶ(確かめからも呼ぶ)。</summary>
    internal void SelectKind(string kind) => KindBox.SelectedItem = KindBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == kind);

    private void ShowFieldErrors(bool? drive, bool? fan, string? monitor, bool? warn)
    {
        DriveError.Visibility = drive == true ? Visibility.Visible : Visibility.Collapsed;
        FanError.Visibility = fan == true ? Visibility.Visible : Visibility.Collapsed;
        MonitorError.Text = monitor ?? "";
        MonitorError.Visibility = monitor is null ? Visibility.Collapsed : Visibility.Visible;
        WarnError.Visibility = warn == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>ドライブの欄の文字を "C:" の形にする。形が違えば null。</summary>
    internal static string? NormalizeDrive(string text)
    {
        var t = text.Trim().TrimEnd('\\');
        return DriveLetter().IsMatch(t) ? char.ToUpperInvariant(t[0]) + ":" : null;
    }

    [GeneratedRegex(@"^[A-Za-z]:?$")]
    private static partial Regex DriveLetter();

    /// <summary>欄の値からタイルを作る。誤りがあれば欄の下に出して null。</summary>
    internal DashTileDef? BuildTile(string id)
    {
        var kind = SelectedKind;
        string? drive = null, fan = null, monitorId = null;
        double? warnAt = null;
        bool badDrive = false, badFan = false, badWarn = false;
        string? monitorError = null;
        switch (kind)
        {
            case "disk":
                drive = NormalizeDrive(DriveBox.Text);
                badDrive = drive is null;
                break;
            case "fan":
                badFan = !MainView.TryRange(FanBox.Text, 1, 99, out var n);
                fan = $"fan:{n}";
                break;
            case "monitor":
                monitorId = (MonitorBox.SelectedItem as MonitorDef)?.Id;
                monitorError = monitorId is not null ? null : Strings.Get(_host?.Settings.Monitors.Count > 0 ? "Dash_MonitorPick" : "Dash_MonitorNone");
                break;
            case "cpuTemp" or "gpuTemp":
                badWarn = !double.TryParse(WarnBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || w < MinWarnAt || w > MaxWarnAt;
                warnAt = w;
                break;
        }

        ShowFieldErrors(badDrive, badFan, monitorError, badWarn);
        if (badDrive || badFan || badWarn || monitorError is not null)
        {
            return null;
        }

        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            title = kind switch
            {
                "disk" => Strings.Format("Dash_DiskTitle", drive!),
                "fan" => Strings.Format("Dash_FanTitle", fan!["fan:".Length..]),
                "monitor" => (MonitorBox.SelectedItem as MonitorDef)?.Name ?? KindName(kind),
                _ => KindName(kind),
            };
        }

        // 仮決め: 単位は種類で決める(端末はそのまま出す)。cpu・gpu・memory・battery・disk は %、温度は ℃、fan は rpm
        var unit = kind switch
        {
            "cpu" or "gpu" or "memory" or "battery" or "disk" => "%",
            "cpuTemp" or "gpuTemp" => "℃",
            "fan" => "rpm",
            _ => null,
        };
        return new DashTileDef { Id = id, Kind = kind, Title = title, Unit = unit, Drive = drive, Fan = fan, MonitorId = monitorId, WarnAt = warnAt };
    }

    private void OnSaveTile(object sender, RoutedEventArgs e) => SaveTile();

    /// <summary>「タイルを足す」(24 まで)か、編集中のタイルを置き換える。</summary>
    internal void SaveTile()
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        if (_editingId is null && !DashRules.CanAddTile(page))
        {
            ShowPageMessage(ErrorText("too_many_tiles"));
            return;
        }

        if (BuildTile(_editingId ?? Guid.NewGuid().ToString()) is not { } tile)
        {
            return;
        }

        if (DashRules.CheckTile(tile) is { } code)
        {
            ShowPageMessage(ErrorText(code)); // 画面の選びからは出ない(知らない種類)。Core の判定に合わせて止める
            return;
        }

        ShowPageMessage(null);
        var editing = _editingId;
        EndEdit();
        SaveDashboard(d => ReplacePage(d, page.Id, p => p with
        {
            Tiles = editing is null ? [.. p.Tiles, tile] : p.Tiles.Select(t => t.Id == editing ? tile : t).ToList(),
        }));
    }

    private void OnEditTile(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            EditTile(id);
        }
    }

    /// <summary>タイルの値を欄に入れて「変える」にする。</summary>
    internal void EditTile(string id)
    {
        if (CurrentPage?.Tiles.FirstOrDefault(t => t.Id == id) is not { } t || _host is not { } host)
        {
            return;
        }

        _editingId = id;
        SelectKind(t.Kind);
        TitleBox.Text = t.Title;
        DriveBox.Text = t.Drive ?? "C:";
        FanBox.Text = t.Fan is { } f && f.StartsWith("fan:", StringComparison.Ordinal) ? f["fan:".Length..] : "1";
        WarnBox.Text = (t.WarnAt ?? DefaultWarnAt).ToString(CultureInfo.InvariantCulture);
        MonitorBox.SelectedItem = host.Settings.Monitors.FirstOrDefault(m => m.Id == t.MonitorId);
        ShowFields();
        FormBox.Header = Strings.Get("Dash_EditHeader");
        FormBox.Tag = Glyphs.Rename;
        SaveTileText.Text = Strings.Get("Dash_SaveTile");
        SaveTileGlyph.Text = Glyphs.Check;
        CancelEditButton.Visibility = Visibility.Visible;
        Refresh(force: true);
        Motion.Appear(FormBox);
    }

    private void OnCancelEdit(object sender, RoutedEventArgs e) => CancelEdit();

    /// <summary>「やめる」: 編集をやめて「足す」に戻す。</summary>
    internal void CancelEdit()
    {
        EndEdit();
        Refresh(force: true);
    }

    /// <summary>「足す」に戻す(欄を空にする)。</summary>
    private void EndEdit()
    {
        _editingId = null;
        TitleBox.Text = "";
        FormBox.Header = Strings.Get("Dash_AddHeader");
        FormBox.Tag = Glyphs.Add;
        SaveTileText.Text = Strings.Get("Dash_AddTile");
        SaveTileGlyph.Text = Glyphs.Add;
        CancelEditButton.Visibility = Visibility.Collapsed;
        ShowFieldErrors(null, null, null, null);
    }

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
            await host.ApplySettingsAsync(host.Settings with { SensorHostEnabled = on }).ConfigureAwait(true);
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
            _ = host.ApplySettingsAsync(host.Settings with { QuakeEnabled = on });
            Refresh(force: true);
        }
    }
}
