// メインの画面(P2): 上の帯・左の一覧(状態・パネル・ミキサー・ダッシュボード・監視・読み取りとパッド・安全・設定。Ctrl+1〜8)・右の中身・確かめの重ね・下の行(待ち受け・センサー・地震)。
// Refresh は部品(AppHost)から値を作り、Show〜 に渡して描く。確かめ(Smoke の --shots)は本物の接続なしで Show〜 に作り物の値を渡して全部の状態を写す。
// 端末を追加: 受け付けを 120 秒開き、要求が来たら名前と 6 桁を出して許可/拒否を待つ(「許可」は番号が出てから 1 秒は押せない)。接続の札と最近の操作は MainView.Status.cs、設定の画面は MainView.Settings.cs と MainView.Backup.cs。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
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

/// <summary>確かめの重ね。Input が null でなければ文字の欄を出し、その文字を OnConfirm に渡す。Wait は、進む側を 1 秒押せなくする(読む前に押させない)。</summary>
internal sealed record Confirmation(string Glyph, string Title, string Body, string ConfirmText, Action<string> OnConfirm,
    IReadOnlyList<Fact>? Facts = null, string? Note = null, string? Input = null, bool Danger = false, bool Wait = false);

/// <summary>上の帯の種類。Stopped = 斜線と赤、Problem = 注意の色と三角、Note = 地の色と i。</summary>
internal enum BannerKind { Stopped, Problem, Note }

public partial class MainView : UserControl
{
    internal const int StatusSection = 0, PanelSection = 1, MixerSection = 2, DashboardSection = 3, MonitorSection = 4, ScanPadSection = 5, SafetySection = 6, SettingsSection = 7;

    /// <summary>窓が狭い: 左の一覧を記号だけにする。窓が低い: 左の一覧の行を詰めて題を隠す。</summary>
    public static readonly DependencyProperty NavCompactProperty = DependencyProperty.Register(nameof(NavCompact), typeof(bool), typeof(MainView)),
        NavShortProperty = DependencyProperty.Register(nameof(NavShort), typeof(bool), typeof(MainView));

    /// <summary>左の一覧を細くする幅(窓の幅 900 から、窓の枠 16 を引いた中身)と、詰める高さ。</summary>
    internal const double CompactBelow = 884, ShortBelow = 530;

    private readonly DispatcherTimer _pairTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _okTimer = new() { Interval = TimeSpan.FromSeconds(1) }; // 確かめの Wait
    private AppHost? _host;
    private IDisposable? _pairing;
    private DateTime _pairEndsAt;
    private TaskCompletionSource<bool>? _decision;
    private TrayState? _shownState;
    private Action? _bannerAction;
    private Confirmation? _asking;
    private IInputElement? _askedFrom;

    public MainView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => FitNav(e.NewSize);
        IsVisibleChanged += (_, _) =>
        {
            ForgetUndo(); // 窓をしまった
            if (IsVisible && NavList.SelectedIndex == PanelSection)
            {
                PanelPage.Reopen(); // しまっている間に、アプリを入れた・スクリプトを直した
            }
        };
        InitStatus();
        NavList.SelectedIndex = StatusSection; // 中身がそろってから選ぶ(XAML で選ぶと読み込みの途中で呼ばれる)
        _pairTimer.Tick += (_, _) => TickPairing();
        _okTimer.Tick += (_, _) => AllowOk(true);
    }

    public bool NavCompact
    {
        get => (bool)GetValue(NavCompactProperty);
        private set => SetValue(NavCompactProperty, value);
    }

    public bool NavShort
    {
        get => (bool)GetValue(NavShortProperty);
        private set => SetValue(NavShortProperty, value);
    }

    public void Attach(AppHost host)
    {
        _host = host;
        PanelPage.Attach(host, AskPanel);
        MixerPage.Attach(host);
        DashboardPage.Attach(host, Ask, () => ShowSection(MonitorSection));
        MonitorPage.Attach(host, Ask);
        ScanPadPage.Attach(host);
        SafetyPage.Attach(host, Ask);
        ObsPart.Attach(host);
        VersionText.Text = AppHost.Version;
        LoadPort();
        Refresh();
        AttachStatus(host);
    }

    public void Detach()
    {
        ClosePairing();
        DetachStatus();
    }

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
        var unauthorized = host.Watcher is { Unauthorized.Count: > 0 };
        var last = host.Devices.MaxBy(d => d.LastSeenAt);
        ShowStatus(host.State, session?.DeviceName, session?.IsUsb ?? false,
            host.State == TrayState.Problem ? null : Strings.Get(NextStep(s, host.AdbMissing, unauthorized, last is not null)), // 問題がある時は帯に理由がある
            last is null ? null : Strings.Format("Status_Last", last.Name, last.LastSeenAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        TickLink();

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
        else if (host.SaveFailed)
        {
            ShowBanner(Strings.Get("Problem_Save"), BannerKind.Problem);
        }
        else if (host.Watcher is { ReverseFailing: true })
        {
            ShowBanner(Strings.Get("Problem_Reverse"), BannerKind.Problem);
        }
        else if ((unauthorized ? "Note_Unauthorized" : host.AdbMissing ? "Note_AdbMissing" : host.PairingDataLost ? "Note_PairingLost" : null) is { } note)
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
        ShowSettings(s, host.DiscoveryUnavailable);

        var connectedId = session?.Hello.DeviceId;
        ShowDevices([.. host.Devices.Select(d => new DeviceRow(d.DeviceId, d.Name,
            Strings.Format("Devices_PairedAt", d.PairedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)), d.DeviceId == connectedId))]);
        PanelPage.Refresh();
        MixerPage.Refresh();
        ScanPadPage.Refresh();
        SafetyPage.Refresh();
        ObsPart.Refresh();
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

    /// <summary>窓の大きさに合わせて左の一覧の形を決める。記号だけの間は、名前と Ctrl+数字をツールチップに出す(読み上げの名前は AutomationProperties.Name のまま)。</summary>
    private void FitNav(Size size)
    {
        NavShort = size.Height < ShortBelow;
        NavCompact = size.Width < CompactBelow;
        foreach (ListBoxItem item in NavList.Items)
        {
            item.ToolTip = NavCompact ? $"{AutomationProperties.GetName(item)} (Ctrl+{NavList.Items.IndexOf(item) + 1})" : null;
        }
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

        LeaveField();
        MonitorPage.CloseDialog(); // 監視の重ねを開いたまま切り替えたら閉じる(見えない重ねが Esc と Ctrl+数字を止めないように)
        ForgetUndo();
        var pages = Pages;
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i].Visibility = i == NavList.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        }

        if (NavList.SelectedIndex == PanelSection)
        {
            PanelPage.Reopen();
        }
        else if (NavList.SelectedIndex == ScanPadSection)
        {
            ScanPadPage.LoadFields(); // 保存していない打ちかけは、画面を離れたら今の値に戻す(下の 2 つも)
        }
        else if (NavList.SelectedIndex == SafetySection)
        {
            SafetyPage.LoadHotkey();
        }
        else if (NavList.SelectedIndex == SettingsSection)
        {
            LoadPort();
            ObsPart.Load();
            _ = LoadBackupsAsync();
            _ = LoadAddressAsync();
        }

        if (!Motion.Keyed)
        {
            Motion.Appear(pages[NavList.SelectedIndex]);
        }

        SlideMark(e.RemovedItems.OfType<ListBoxItem>().FirstOrDefault());
    }

    /// <summary>選んだ行の左の棒が、前に選んでいた行 from から滑ってくる。</summary>
    private void SlideMark(ListBoxItem? from)
    {
        if (from is { ActualHeight: > 0 } && NavList.SelectedItem is ListBoxItem to && to.IsDescendantOf(NavList) && from.IsDescendantOf(NavList) && to.Template?.FindName("Bar", to) is UIElement bar)
        {
            Motion.Slide(bar, 0, from.TranslatePoint(default, to).Y);
        }
    }

    /// <summary>右の中身(左の一覧と同じ順)。</summary>
    internal UIElement[] Pages => [StatusPage, PanelPage, MixerPage, DashboardPage, MonitorPage, ScanPadPage, SafetyPage, SettingsPage];

    /// <summary>
    /// 窓のどこにいても効くキー: Ctrl+1〜8 で左の一覧を切り替える(画面設計書 §6)、パネルとダッシュボードの画面では Ctrl+Z・Ctrl+Y で元に戻す・やり直す(文字の欄の中は、欄の中の元に戻すに譲る)。
    /// キーの登録の欄が待っている間と、重ね(確かめ・監視の追加と編集)が出ている間は譲る。使ったら真。
    /// </summary>
    internal bool Shortcut(Key key, ModifierKeys modifiers)
    {
        if (CapturingKeys || _asking is not null || MonitorPage.DialogOpen || modifiers != ModifierKeys.Control)
        {
            return false;
        }

        if (key is Key.Z or Key.Y)
        {
            (Action Undo, Action Redo)? page = NavList.SelectedIndex switch
            {
                PanelSection => (PanelPage.Undo, PanelPage.Redo),
                DashboardSection when DashboardPage.Editing => (DashboardPage.Undo, DashboardPage.Redo),
                _ => null,
            };
            if (page is null || FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is TextBox)
            {
                return false;
            }

            (key == Key.Z ? page.Value.Undo : page.Value.Redo)();
            return true;
        }

        var n = key switch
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
        if (n < 0)
        {
            return false;
        }

        ShowSection(n);
        return true;
    }

    /// <summary>打っている途中の文字の欄を離れる(欄は LostFocus で保存する。画面の切り替えと窓をしまう時は、それが来ない)。欄にいなければ偽。</summary>
    internal bool LeaveField()
    {
        var scope = FocusManager.GetFocusScope(this);
        if (FocusManager.GetFocusedElement(scope) is not TextBox)
        {
            return false;
        }

        FocusManager.SetFocusedElement(scope, null);
        Keyboard.Focus(null); // 窓に戻す(どこにも無いと、次の Esc と Ctrl+数字が届かない)
        return true;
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

    /// <summary>接続の札: 灯(形と色)・言葉・端末・経路・切断。左の一覧の下の小さな灯も同じ色にする。</summary>
    /// <param name="deviceName">つないでいる端末。null なら つないでいない。</param>
    /// <param name="next">つないでいない時の、次の 1 歩の文。</param>
    /// <param name="last">つないでいない時の、前につないだ端末の文。</param>
    internal void ShowStatus(TrayState state, string? deviceName, bool usb, string? next = null, string? last = null)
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
        DeviceText.Text = deviceName ?? next ?? Strings.Get("Main_NoDevice");
        DeviceText.Foreground = (Brush)FindResource(connected || next is not null ? "TextBrush" : "TextMutedBrush");
        LastText.Text = last ?? "";
        LastText.Visibility = connected || last is null ? Visibility.Collapsed : Visibility.Visible;
        RouteChip.Visibility = DisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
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
        PanicKeys.Margin = new Thickness(0, 2, PanicHotKeyAfter.Text is [var first, ..] && char.IsPunctuation(first) ? 2 : 6, 2); // 「.」は鍵帽に寄せる
        PanicKeys.ItemsSource = KeysOf(hotkey);
    }

    /// <summary>端末の一覧。空なら線画と案内。同じ中身なら行を作り直さない(「解除」を押している最中に、ボタンが木から外れないように)。</summary>
    internal void ShowDevices(IReadOnlyList<DeviceRow> rows)
    {
        FieldKit.Fill(DeviceList, rows, r => r, AddDeviceButton);
        EmptyDevices.Visibility = rows.Count == 0 && PairPanel.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===== 確かめの重ね =====

    /// <summary>確かめの重ねを出す。進む側のボタンは Enter に付けない。</summary>
    internal void Ask(Confirmation c)
    {
        _askedFrom = _asking is null ? FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) : _askedFrom;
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
        FieldKit.Put(OverlayInput, c.Input ?? "");
        OverlayInput.Visibility = c.Input is null ? Visibility.Collapsed : Visibility.Visible;
        OverlayCancel.Content = Strings.Get("Confirm_Cancel");
        OverlayOk.Content = c.ConfirmText;
        OverlayOk.Style = (Style)FindResource(c.Danger ? "DangerButton" : "PrimaryButton");
        AllowOk(!c.Wait);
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

    private void AllowOk(bool ok)
    {
        _okTimer.Stop(); // 閉じてすぐ出し直した時も、1 秒を数え直す
        (OverlayOk.IsEnabled, _okTimer.IsEnabled) = (ok, !ok);
    }

    /// <summary>重ね(確かめ、無ければ監視の追加と編集)が出ていれば閉じて真(Esc)。ダッシュボードでは、タイルを引くのをやめるか、開いているアプリの一覧を閉じる。パネルの画面の Esc は PanelEditor が決める。</summary>
    internal bool CloseOverlay()
    {
        if (_asking is null)
        {
            return (NavList.SelectedIndex == PanelSection && PanelPage.Escape()) || DashboardPage.CancelDrag()
                || (NavList.SelectedIndex == DashboardSection && DashboardPage.CloseApps()) || MonitorPage.CloseDialog();
        }

        _asking = null;
        Overlay.Visibility = Visibility.Collapsed;
        _askedFrom?.Focus(); // 確かめを出した所へ戻す(続けてキーで動かせる)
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
            _ = host.ApplySettingsAsync(s => s with { Features = DeskHub.Toggle(s.Features, name)! });
        }
    }

    /// <summary>再生中の曲を端末に出す(既定オン)。オンもオフもすぐ(送るのは題・歌手・絵だけで、PC を動かす力は増えない)。</summary>
    private void OnNowPlaying(object sender, RoutedEventArgs e)
    {
        if (_host is { } host && (NowPlayingCheck.IsChecked == true) != host.Settings.NowPlayingEnabled)
        {
            _ = host.ApplySettingsAsync(s => s with { NowPlayingEnabled = NowPlayingCheck.IsChecked == true });
        }
    }

    internal void OnUnpair(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string deviceId } && _host is { } host && host.Devices.FirstOrDefault(d => d.DeviceId == deviceId) is { } device)
        {
            Ask(new Confirmation(Glyphs.Device, Strings.Format("Confirm_Unpair", device.Name), Strings.Get("Confirm_UnpairBody"), Strings.Get("Devices_Unpair"),
                input => _ = host.UnpairAsync(deviceId), Danger: true));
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
        _pairing = _host.OpenPairing(DecideAsync, reason => Dispatcher.BeginInvoke(() => ShowRejected(reason)));
        _pairEndsAt = DateTime.UtcNow + LinkServer.PairingWindowLength; // 残りの表示だけに使う(判定は LinkServer がする)
        PairPanel.Visibility = Visibility.Visible;
        EmptyDevices.Visibility = Visibility.Collapsed;
        AddDeviceButton.Visibility = Visibility.Collapsed;
        CodeCells.Visibility = DenyButton.Visibility = ApproveButton.Visibility = Visibility.Collapsed;
        CancelPairButton.Visibility = PairButtons.Visibility = Visibility.Visible;
        FieldKit.LeaveFor(AddDeviceButton, CancelPairButton); // 要求が来ても「やめる」のまま(フォーカスを「許可」へは持っていかない)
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
    internal async Task<bool> DecideAsync(PairingPrompt prompt, CancellationToken ct)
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
        PairRejectText.Visibility = Visibility.Collapsed;
        ApproveButton.IsEnabled = false;
        DenyButton.IsEnabled = true; // 前の要求を決めた時に押せなくしてある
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
        CodeCells.Visibility = DenyButton.Visibility = ApproveButton.Visibility = PairRejectText.Visibility = Visibility.Collapsed;
        AddDeviceButton.Visibility = Visibility.Visible;
        FieldKit.LeaveFor(PairPanel, AddDeviceButton);
        EmptyDevices.Visibility = DeviceList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>LinkServer が要求を断った。10 台で埋まっていれば、待っても足せないので終わる。ほかは理由を足して続ける(知らない相手に、ペアリングを止めさせない)。</summary>
    internal void ShowRejected(string reason)
    {
        var text = reason switch
        {
            "full" => Strings.Get("Pair_Full"),
            "usb_only" => Strings.Get("Pair_UsbOnly"),
            "busy" => Strings.Get("Pair_Busy"),
            _ => null, // 表に無い理由。denied は、この画面で断った物
        };
        if (text is null || _pairing is null)
        {
            return;
        }

        if (reason == "full" && _decision is null)
        {
            ClosePairing();
            ShowOutcome(Glyphs.Warning, "WarningBrush", text);
            return;
        }

        PairRejectText.Text = text;
        PairRejectText.Visibility = Visibility.Visible;
    }

    private void OnApprove(object sender, RoutedEventArgs e) => _decision?.TrySetResult(true);

    private void OnDeny(object sender, RoutedEventArgs e) => _decision?.TrySetResult(false);

    private void OnCancelPair(object sender, RoutedEventArgs e) => ClosePairing();
}
