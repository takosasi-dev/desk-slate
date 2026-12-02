// メインの画面(P2): 上の帯・左の一覧(状態・パネル・ミキサー・ダッシュボード・監視・読み取りとパッド・安全・設定。Ctrl+1〜8)・右の中身・確かめの重ね・下の行(待ち受け・センサー・地震)。
// Refresh は部品(AppHost)から値を作り、Show〜 に渡して描く。確かめ(Smoke の --shots)は本物の接続なしで Show〜 に作り物の値を渡して全部の状態を写す。
// 端末を追加: 受け付けを 120 秒開き、要求が来たら名前と 6 桁を出して許可/拒否を待つ(「許可」は番号が出てから 1 秒は押せない)。TabSpan の PairWindow の流れを写した。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.App;

/// <summary>端末の一覧の 1 行。</summary>
public sealed record DeviceRow(string DeviceId, string Name, string PairedLine, bool Connected);

/// <summary>確かめの重ねの事実の表の 1 行(スクリプトの場所・大きさなど)。</summary>
public sealed record Fact(string Label, string Value);

/// <summary>確かめの重ね。Input が null でなければ文字の欄を出し、その文字を OnConfirm に渡す。</summary>
internal sealed record Confirmation(string Glyph, string Title, string Body, string ConfirmText, Action<string> OnConfirm,
    IReadOnlyList<Fact>? Facts = null, string? Note = null, string? Input = null, bool Danger = false);

/// <summary>上の帯の種類。Stopped = 斜線と赤、Problem = 注意の色と三角、Note = 地の色と i。</summary>
internal enum BannerKind { Stopped, Problem, Note }

public partial class MainView : UserControl
{
    internal const int StatusSection = 0, PanelSection = 1, MixerSection = 2, DashboardSection = 3, MonitorSection = 4, ScanPadSection = 5, SafetySection = 6, SettingsSection = 7;

    private readonly DispatcherTimer _pairTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private AppHost? _host;
    private IDisposable? _pairing;
    private DateTime _pairEndsAt;
    private TaskCompletionSource<bool>? _decision;
    private TrayState? _shownState;
    private Action? _bannerAction;
    private Confirmation? _asking;

    public MainView()
    {
        InitializeComponent();
        NavList.SelectedIndex = StatusSection; // 中身がそろってから選ぶ(XAML で選ぶと読み込みの途中で呼ばれる)
        _pairTimer.Tick += (_, _) => TickPairing();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void Attach(AppHost host)
    {
        _host = host;
        PanelPage.Attach(host, Ask);
        MixerPage.Attach(host);
        DashboardPage.Attach(host, Ask);
        MonitorPage.Attach(host, Ask);
        ScanPadPage.Attach(host);
        SafetyPage.Attach(host, Ask);
        LoadSettings();
        Refresh();
    }

    public void Detach() => ClosePairing();

    /// <summary>キーの登録の欄が待っている(Esc と Ctrl+数字もその欄へ)。</summary>
    internal bool CapturingKeys => PanelPage.Capturing;

    /// <summary>欄の文字を範囲の中の整数として読む。</summary>
    internal static bool TryRange(string text, int min, int max, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    /// <summary>ホットキーの文字(Ctrl+Alt+P)を鍵帽の並びにする。</summary>
    internal static string[] KeysOf(string hotkey) => hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>部品の状態から描き直す。UI のスレッドで呼ぶ。</summary>
    public void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        var session = host.Session;
        ShowStatus(host.State, session?.DeviceName, session?.IsUsb ?? false);

        // 帯: 画面設計書 §3.2 の表の順(Phase 1 の案内は adb の行の後ろに置いた)
        var unapproved = PanelEditor.NeedsApproval(s.Panel);
        var fg = host.ForegroundExe;
        if (s.Panic)
        {
            ShowBanner(Strings.Get(host.SettingsBroken ? "Banner_PanicBroken" : "Banner_Panic"), BannerKind.Stopped, Strings.Get("Banner_Resume"), () => _ = host.SetPanicAsync(false));
        }
        else if (host.PortUnavailable)
        {
            ShowBanner(Strings.Format("Problem_Port", s.Port), BannerKind.Problem, Strings.Get("Banner_OpenSettings"), () => ShowSection(SettingsSection));
        }
        else if (host.Watcher is { ReverseFailing: true })
        {
            ShowBanner(Strings.Get("Problem_Reverse"), BannerKind.Problem);
        }
        else if ((host.Watcher is { Unauthorized.Count: > 0 } ? "Note_Unauthorized" : host.AdbMissing ? "Note_AdbMissing" : host.PairingDataLost ? "Note_PairingLost" : null) is { } note)
        {
            ShowBanner(Strings.Get(note), BannerKind.Note);
        }
        else if (unapproved > 0)
        {
            ShowBanner(Strings.Format("Banner_Unapproved", unapproved), BannerKind.Note, Strings.Get("Banner_OpenPanel"), OpenFirstUnapproved);
        }
        else if (fg is not null && s.BlockedApps.Contains(fg, StringComparer.OrdinalIgnoreCase))
        {
            ShowBanner(Strings.Format("Banner_Blocked", fg), BannerKind.Note);
        }
        else
        {
            ShowBanner(null, BannerKind.Note);
        }

        ShowNavMarks(s.Panic, unapproved);
        ShowPanic(s.Panic, s.PanicHotkey, host.HotKeyFailed);
        foreach (var check in FeatureList.Children.OfType<CheckBox>())
        {
            check.IsChecked = DeskHub.IsOn(s.Features, (string)check.Tag);
        }

        NowPlayingCheck.IsChecked = s.NowPlayingEnabled;

        var connectedId = session?.Hello.DeviceId;
        ShowDevices([.. host.Devices.Select(d => new DeviceRow(d.DeviceId, d.Name,
            Strings.Format("Devices_PairedAt", d.PairedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)), d.DeviceId == connectedId))]);
        PanelPage.Refresh();
        MixerPage.Refresh();
        ScanPadPage.Refresh();
        SafetyPage.Refresh();
        RefreshDashboard();
    }

    /// <summary>ダッシュボードの状態だけを描き直す(1 秒ごとにも来る): 下の行・P5・P6・一覧の異常の数。UI のスレッドで呼ぶ。</summary>
    public void RefreshDashboard()
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        ShowFooter(!host.PortUnavailable, Strings.Format("Footer", $"{(s.LanEnabled ? "0.0.0.0" : "127.0.0.1")}:{s.Port}",
            Strings.Get(s.UsbEnabled ? "On" : "Off"), Strings.Get(s.LanEnabled ? "On" : "Off"))
            + Strings.Format("Footer_Dash", Strings.Get("Footer_Sensor_" + DashboardView.SensorStateOf(host)), Strings.Get("Quake_State_" + DashboardView.QuakeStateOf(host))));
        DashboardPage.Refresh();
        MonitorPage.Refresh();
        ShowMonitorBadge(host.Dashboard.Monitors.Count(m => m.State == "bad"));
    }

    /// <summary>左の一覧の「監視」の印: 異常の対象の数(0 なら出さない)。</summary>
    internal void ShowMonitorBadge(int bad)
    {
        NavMonitorBadge.Visibility = bad > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavMonitorCount.Text = bad.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>左の一覧の印: 状態 = 止めている間の赤い四角、パネル = 承認の要るスクリプトの数。</summary>
    internal void ShowNavMarks(bool panic, int unapproved)
    {
        NavStatusMark.Visibility = panic ? Visibility.Visible : Visibility.Collapsed;
        NavPanelBadge.Visibility = unapproved > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavPanelCount.Text = unapproved.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>左の一覧で中身を選ぶ(0 = 状態・1 = パネル・2 = ミキサー・3 = ダッシュボード・4 = 監視・5 = 読み取りとパッド・6 = 安全・7 = 設定)。</summary>
    internal void ShowSection(int index) => NavList.SelectedIndex = index;

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex < 0)
        {
            NavList.SelectedIndex = StatusSection;
            return;
        }

        MonitorPage.CloseDialog(); // 監視の重ねを開いたまま切り替えたら閉じる(見えない重ねが Esc と Ctrl+数字を止めないように)
        var pages = Pages;
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i].Visibility = i == NavList.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        }

        if (NavList.SelectedIndex == PanelSection)
        {
            PanelPage.Refresh(force: true); // スクリプトのファイルの状態を読み直す
        }

        Motion.Appear(pages[NavList.SelectedIndex]);
    }

    /// <summary>右の中身(左の一覧と同じ順)。</summary>
    internal UIElement[] Pages => [StatusPage, PanelPage, MixerPage, DashboardPage, MonitorPage, ScanPadPage, SafetyPage, SettingsPage];

    /// <summary>Ctrl+1〜8 で左の一覧を切り替える(画面設計書 §6)。キーの登録の欄が待っている間と、重ね(確かめ・監視の追加と編集)が出ている間は譲る。</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (CapturingKeys || _asking is not null || MonitorPage.DialogOpen || Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        var n = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            Key.D7 or Key.NumPad7 => 6,
            Key.D8 or Key.NumPad8 => 7,
            _ => -1,
        };
        if (n >= 0)
        {
            ShowSection(n);
            e.Handled = true;
        }
    }

    private void OpenFirstUnapproved()
    {
        ShowSection(PanelSection);
        PanelPage.SelectFirstUnapproved();
    }

    /// <summary>下の帯: 待ち受けられている = 点いた丸(青緑)、ポートを使えない = 消えた輪(注意の色)。形でも分ける。</summary>
    internal void ShowFooter(bool listening, string text)
    {
        FooterLamp.Fill = listening ? (Brush)FindResource("AccentBrush") : null;
        FooterLamp.Stroke = listening ? null : (Brush)FindResource("WarningBrush");
        FooterLamp.StrokeThickness = 1.5;
        FooterText.Text = text;
    }

    /// <summary>状態のカード: 灯(形と色)・言葉・端末・経路・切断。deviceName が null なら つないでいない。左の一覧の下の小さな灯も同じ色にする。</summary>
    internal void ShowStatus(TrayState state, string? deviceName, bool usb)
    {
        LampWaiting.Visibility = state == TrayState.Waiting ? Visibility.Visible : Visibility.Collapsed;
        LampConnected.Visibility = state == TrayState.Connected ? Visibility.Visible : Visibility.Collapsed;
        LampStopped.Visibility = state == TrayState.Stopped ? Visibility.Visible : Visibility.Collapsed;
        LampProblem.Visibility = state == TrayState.Problem ? Visibility.Visible : Visibility.Collapsed;
        if (_shownState is { } before && before != state)
        {
            Motion.Pulse(StateLamp);
        }

        _shownState = state;
        StateText.Text = Strings.Get(state switch
        {
            TrayState.Stopped => "State_Stopped",
            TrayState.Problem => "State_Problem",
            TrayState.Connected => "State_Connected",
            _ => "State_Waiting",
        });
        var brush = (Brush)FindResource(state switch
        {
            TrayState.Stopped => "DangerBrush",
            TrayState.Problem => "StateProblemBrush",
            TrayState.Connected => "StateConnectedBrush",
            _ => "TextBrush",
        });
        StateText.Foreground = brush;
        MiniStateText.Text = StateText.Text;
        MiniLamp.Fill = state == TrayState.Waiting ? null : brush;
        MiniLamp.Stroke = state == TrayState.Waiting ? (Brush)FindResource("StateWaitingBrush") : null;
        MiniLamp.StrokeThickness = 1.5;

        var connected = deviceName is not null;
        DeviceText.Text = deviceName ?? Strings.Get("Main_NoDevice");
        DeviceText.Foreground = (Brush)FindResource(connected ? "TextBrush" : "TextMutedBrush");
        RouteLabel.Visibility = RouteChip.Visibility = DisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        RouteGlyph.Text = usb ? Glyphs.Usb : Glyphs.Lan;
        RouteText.Text = Strings.Get(usb ? "Route_Usb" : "Route_Lan");
    }

    /// <summary>上の帯。text が null なら隠す。action があれば右にボタン。</summary>
    internal void ShowBanner(string? text, BannerKind kind, string? actionText = null, Action? action = null)
    {
        Banner.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        BannerText.Text = text ?? "";
        Banner.Background = (Brush)FindResource(kind switch { BannerKind.Stopped => "DangerSoftBrush", BannerKind.Problem => "WarningSoftBrush", _ => "SurfaceAltBrush" });
        Banner.BorderBrush = (Brush)FindResource(kind switch { BannerKind.Stopped => "DangerLineBrush", BannerKind.Problem => "WarningLineBrush", _ => "LineBrush" });
        BannerHazard.Visibility = kind == BannerKind.Stopped ? Visibility.Visible : Visibility.Collapsed;
        BannerGlyph.Text = kind switch { BannerKind.Stopped => Glyphs.Stop, BannerKind.Problem => Glyphs.Warning, _ => Glyphs.Info };
        BannerGlyph.Foreground = (Brush)FindResource(kind switch { BannerKind.Stopped => "DangerBrush", BannerKind.Problem => "WarningBrush", _ => "AccentBrush" });
        BannerText.Foreground = (Brush)FindResource(kind == BannerKind.Stopped ? "DangerBrush" : "TextBrush");
        BannerText.FontWeight = kind == BannerKind.Stopped ? FontWeights.SemiBold : FontWeights.Normal;
        _bannerAction = action;
        BannerButton.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        BannerButton.Content = actionText;
        BannerButton.Style = (Style)FindResource(kind == BannerKind.Stopped ? "CompactDangerButton" : "CompactButton");
    }

    private void OnBannerAction(object sender, RoutedEventArgs e) => _bannerAction?.Invoke();

    /// <summary>非常停止: きのこの頭(止めている間は沈んだまま)・斜線の帯・文・ホットキーの鍵帽。</summary>
    internal void ShowPanic(bool on, string hotkey, bool hotKeyFailed)
    {
        PanicButton.IsChecked = on;
        PanicButton.Content = Strings.Get(on ? "Panic_Resume" : "Panic_Stop");
        PanicBand.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PanicText.Text = Strings.Get(on ? "Panic_On" : "Panic_Off");
        PanicText.Foreground = (Brush)FindResource(on ? "DangerBrush" : "TextBrush");

        PanicHotKeyLine.Visibility = hotKeyFailed ? Visibility.Collapsed : Visibility.Visible;
        PanicHotKeyFailedLine.Visibility = hotKeyFailed ? Visibility.Visible : Visibility.Collapsed;
        PanicHotKeyText.Text = Strings.Format("Panic_HotKeyFailed", hotkey);
        var template = Strings.Get("Panic_HotKey");
        var at = template.IndexOf("{0}", StringComparison.Ordinal);
        PanicHotKeyBefore.Text = at < 0 ? template : template[..at].TrimEnd();
        PanicHotKeyAfter.Text = at < 0 ? "" : template[(at + 3)..].TrimStart();
        PanicHotKeyAfter.Margin = new Thickness(PanicHotKeyAfter.Text is [var first, ..] && char.IsPunctuation(first) ? 2 : 6, 0, 0, 0); // 「.」は鍵帽に寄せる
        PanicKeys.ItemsSource = KeysOf(hotkey);
    }

    /// <summary>端末の一覧。空なら線画と案内。</summary>
    internal void ShowDevices(IReadOnlyList<DeviceRow> rows)
    {
        DeviceList.ItemsSource = rows;
        EmptyDevices.Visibility = rows.Count == 0 && PairPanel.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>設定の欄に今の値を入れる。</summary>
    internal void LoadSettings()
    {
        var s = _host!.Settings;
        UsbCheck.IsChecked = s.UsbEnabled;
        LanCheck.IsChecked = s.LanEnabled;
        StartupCheck.IsChecked = s.StartWithWindows;
        PortBox.Text = s.Port.ToString(CultureInfo.InvariantCulture);
        LanguageBox.SelectedItem = LanguageBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.Language) ?? LanguageBox.Items[0];
        SaveText.Text = "";
        SafetyPage.LoadHotkey();
    }

    // ===== 確かめの重ね =====

    /// <summary>確かめの重ねを出す。進む側のボタンは Enter に付けない。</summary>
    internal void Ask(Confirmation c)
    {
        _asking = c;
        OverlayGlyph.Text = c.Glyph;
        OverlayGlyph.Foreground = (Brush)FindResource(c.Danger ? "DangerBrush" : "AccentBrush");
        OverlayGlyphWell.Background = (Brush)FindResource(c.Danger ? "DangerSoftBrush" : "AccentSoftBrush");
        OverlayGlyphWell.BorderBrush = (Brush)FindResource(c.Danger ? "DangerLineBrush" : "AccentLineBrush");
        OverlayTitle.Text = c.Title;
        OverlayBody.Text = c.Body;
        OverlayBody.Visibility = c.Body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        OverlayFacts.ItemsSource = c.Facts;
        OverlayFacts.Visibility = c.Facts is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        OverlayNote.Text = c.Note ?? "";
        OverlayNote.Visibility = c.Note is null ? Visibility.Collapsed : Visibility.Visible;
        OverlayInput.Text = c.Input ?? "";
        OverlayInput.Visibility = c.Input is null ? Visibility.Collapsed : Visibility.Visible;
        OverlayCancel.Content = Strings.Get("Confirm_Cancel");
        OverlayOk.Content = c.ConfirmText;
        OverlayOk.Style = (Style)FindResource(c.Danger ? "DangerButton" : "PrimaryButton");
        Overlay.Visibility = Visibility.Visible;
        Motion.Appear(OverlayCard);
        // 最初のフォーカスは「やめる」か文字の欄(進む側に置かない)
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (c.Input is not null)
            {
                OverlayInput.Focus();
                OverlayInput.SelectAll();
            }
            else
            {
                OverlayCancel.Focus();
            }
        });
    }

    /// <summary>重ね(確かめ、無ければ監視の追加と編集)が出ていれば閉じて真(Esc)。</summary>
    internal bool CloseOverlay()
    {
        if (_asking is null)
        {
            return MonitorPage.CloseDialog();
        }

        _asking = null;
        Overlay.Visibility = Visibility.Collapsed;
        return true;
    }

    /// <summary>進む側を押した(確かめからも呼ぶ)。</summary>
    internal void ConfirmOverlay()
    {
        if (_asking is not { } c)
        {
            return;
        }

        var input = OverlayInput.Text;
        CloseOverlay();
        c.OnConfirm(input);
    }

    private void OnOverlayOk(object sender, RoutedEventArgs e) => ConfirmOverlay();

    private void OnOverlayCancel(object sender, RoutedEventArgs e) => CloseOverlay();

    /// <summary>名前の欄では Enter で進めてよい(承認の確かめには欄が無い)。</summary>
    private void OnOverlayInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmOverlay();
        }
    }

    // ===== 状態と設定 =====

    private void OnPanic(object sender, RoutedEventArgs e)
    {
        // 見た目は部品の状態で決める(押した瞬間の自動の切り替えは戻し、Changed の Refresh で描き直す)
        PanicButton.IsChecked = _host?.Settings.Panic;
        _ = _host?.TogglePanicAsync();
    }

    private void OnDisconnect(object sender, RoutedEventArgs e) => _ = _host?.DisconnectAsync();

    private void OnFeature(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host || sender is not CheckBox { Tag: string name } check)
        {
            return;
        }

        var f = host.Settings.Features;
        if (DeskHub.IsOn(f, name) != (check.IsChecked == true))
        {
            _ = host.ApplySettingsAsync(host.Settings with { Features = DeskHub.Toggle(f, name)! });
        }
    }

    /// <summary>再生中の曲を端末に出す(既定オン)。オンもオフもすぐ(送るのは題・歌手・絵だけで、PC を動かす力は増えない)。</summary>
    private void OnNowPlaying(object sender, RoutedEventArgs e)
    {
        if (_host is { } host && (NowPlayingCheck.IsChecked == true) != host.Settings.NowPlayingEnabled)
        {
            _ = host.ApplySettingsAsync(host.Settings with { NowPlayingEnabled = NowPlayingCheck.IsChecked == true });
        }
    }

    /// <summary>ポートの欄で Enter = 保存。</summary>
    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnSave(sender, e);
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host)
        {
            return;
        }

        if (!TryRange(PortBox.Text, 1024, 65535, out var port))
        {
            SaveText.Text = Strings.Get("Set_Invalid");
            SaveText.Foreground = (Brush)FindResource("WarningBrush");
            return;
        }

        await host.ApplySettingsAsync(host.Settings with
        {
            Port = port,
            UsbEnabled = UsbCheck.IsChecked == true,
            LanEnabled = LanCheck.IsChecked == true,
            StartWithWindows = StartupCheck.IsChecked == true,
            Language = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto",
        }).ConfigureAwait(true);
        SaveText.Text = Strings.Get("Set_Saved");
        SaveText.Foreground = (Brush)FindResource("AccentBrush");
    }

    private void OnUnpair(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string deviceId })
        {
            _ = _host?.UnpairAsync(deviceId);
        }
    }

    private void OnAddDevice(object sender, RoutedEventArgs e) => StartPairing();

    /// <summary>受け付けを開き、残り時間の輪を出す。</summary>
    internal void StartPairing()
    {
        if (_host is null)
        {
            return;
        }

        _pairing?.Dispose();
        _pairing = _host.OpenPairing(DecideAsync);
        _pairEndsAt = DateTime.UtcNow + LinkServer.PairingWindowLength; // 残りの表示だけに使う(判定は LinkServer がする)
        PairPanel.Visibility = Visibility.Visible;
        EmptyDevices.Visibility = Visibility.Collapsed;
        AddDeviceButton.Visibility = Visibility.Collapsed;
        CodeCells.Visibility = DenyButton.Visibility = ApproveButton.Visibility = Visibility.Collapsed;
        CancelPairButton.Visibility = PairButtons.Visibility = Visibility.Visible;
        _pairTimer.Start();
        TickPairing();
        Motion.Appear(PairPanel);
    }

    private void TickPairing()
    {
        if (_decision is null)
        {
            ShowRemaining(_pairEndsAt - DateTime.UtcNow);
        }
    }

    /// <summary>待っている間: 輪(残りの割合)と m:ss。0 以下なら時間切れ。</summary>
    internal void ShowRemaining(TimeSpan left)
    {
        if (left <= TimeSpan.Zero)
        {
            ClosePairing();
            ShowOutcome(Glyphs.Warning, "WarningBrush", Strings.Get("Pair_TimedOut"));
            return;
        }

        var clock = $"{(int)left.TotalMinutes}:{left.Seconds:00}";
        PairRing.Visibility = Visibility.Visible;
        PairGlyph.Visibility = Visibility.Collapsed;
        PairArc.Data = Arc(left / LinkServer.PairingWindowLength);
        PairLeftText.Text = clock;
        PairText.Text = Strings.Format("Pair_Waiting", clock);
        PairText.Foreground = (Brush)FindResource("TextMutedBrush");
    }

    /// <summary>残り時間の輪の弧(60px の枠、上から時計回り)。</summary>
    internal static Geometry Arc(double fraction)
    {
        const double C = 30, R = 26; // 枠 60、地の輪(Margin 2・太さ 4)の線の中心
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction >= 0.999)
        {
            return new EllipseGeometry(new Point(C, C), R, R);
        }

        var a = fraction * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(C, C - R) };
        figure.Segments.Add(new ArcSegment(new Point(C + (R * Math.Sin(a)), C - (R * Math.Cos(a))), new Size(R, R), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var g = new PathGeometry([figure]);
        g.Freeze();
        return g;
    }

    /// <summary>LinkServer から呼ばれる(UI 以外のスレッド)。画面で許可・拒否を押すか、取り消されるまで待つ。</summary>
    private async Task<bool> DecideAsync(PairingPrompt prompt, CancellationToken ct)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() => ShowRequest(prompt, decision));
        bool approved;
        using (ct.Register(() => decision.TrySetResult(false)))
        {
            approved = await decision.Task.ConfigureAwait(false);
        }

        // 受け付けを閉じる(ShowResult → ClosePairing → Dispose)と、処理中の要求は LinkServer で拒否になる。
        // 許可のときは、サーバーが許可を返し終えるのを待ってから結果を出して閉じる(先に閉じると許可が拒否に変わる)
        var ok = approved && !ct.IsCancellationRequested;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            ApproveButton.IsEnabled = DenyButton.IsEnabled = false;
            if (ok)
            {
                await Task.Delay(1500);
            }

            ShowResult(ok);
        });
        return approved;
    }

    /// <summary>要求が来た: 端末の名前と 6 桁の升、許可(1 秒は押せない)と拒否。</summary>
    internal void ShowRequest(PairingPrompt prompt, TaskCompletionSource<bool> decision)
    {
        _decision = decision;
        PairRing.Visibility = Visibility.Collapsed;
        PairGlyph.Visibility = Visibility.Visible;
        PairGlyph.Text = Glyphs.Device;
        PairGlyph.Foreground = (Brush)FindResource("AccentBrush");
        PairText.Text = Strings.Format("Pair_Request", prompt.DeviceName);
        PairText.Foreground = (Brush)FindResource("TextBrush");
        CodeCells.ItemsSource = (string[])[.. prompt.Code[..3].Select(c => c.ToString()), " ", .. prompt.Code[3..].Select(c => c.ToString())];
        CodeCells.Visibility = DenyButton.Visibility = ApproveButton.Visibility = Visibility.Visible;
        ApproveButton.IsEnabled = false;
        Motion.Appear(CodeCells);
        var unlock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; // 番号を見ずに押すのを防ぐ
        unlock.Tick += (_, _) =>
        {
            unlock.Stop();
            ApproveButton.IsEnabled = true;
        };
        unlock.Start();
    }

    /// <summary>結果: ペアリングした(印 = チェック)/しなかった(印 = バツ)。</summary>
    internal void ShowResult(bool approved)
    {
        _decision = null;
        ClosePairing();
        ShowOutcome(approved ? Glyphs.Check : Glyphs.Cancel, approved ? "AccentBrush" : "TextMutedBrush", Strings.Get(approved ? "Pair_Done" : "Pair_Denied"));
        Refresh();
    }

    private void ShowOutcome(string glyph, string brush, string text)
    {
        PairPanel.Visibility = Visibility.Visible;
        EmptyDevices.Visibility = Visibility.Collapsed;
        PairRing.Visibility = Visibility.Collapsed;
        CancelPairButton.Visibility = PairButtons.Visibility = Visibility.Collapsed; // 結果の行は印と文だけ(次は「端末を追加」から)
        PairGlyph.Visibility = Visibility.Visible;
        PairGlyph.Text = glyph;
        PairGlyph.Foreground = (Brush)FindResource(brush);
        PairText.Text = text;
        PairText.Foreground = (Brush)FindResource("TextBrush");
    }

    /// <summary>受け付けを止め(処理中の要求は拒否になる)、「端末を追加」を出し直す。</summary>
    private void ClosePairing()
    {
        _pairTimer.Stop();
        _decision?.TrySetResult(false);
        _pairing?.Dispose();
        _pairing = null;
        PairPanel.Visibility = Visibility.Collapsed;
        CodeCells.Visibility = DenyButton.Visibility = ApproveButton.Visibility = Visibility.Collapsed;
        AddDeviceButton.Visibility = Visibility.Visible;
        EmptyDevices.Visibility = DeviceList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnApprove(object sender, RoutedEventArgs e) => _decision?.TrySetResult(true);

    private void OnDeny(object sender, RoutedEventArgs e) => _decision?.TrySetResult(false);

    private void OnCancelPair(object sender, RoutedEventArgs e) => ClosePairing();
}
