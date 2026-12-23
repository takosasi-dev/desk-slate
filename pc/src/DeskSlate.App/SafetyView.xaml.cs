// P8 安全(画面設計書 §3.8): 非常停止(大きいスイッチとホットキー)、キー・スクリプト・電源の動作のオンとオフ(オンにする時に確かめる)、
// 入力を送らないアプリ(手で足す・今動いているアプリから足す・外す)、実行の記録(PanelRunner.Recent、消す)。値はすべて AppHost の設定を通す。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.App;

/// <summary>実行の記録の 1 行(画面に出す形)。</summary>
/// <remarks>record にしない: 中身の同じ行が UI オートメーションで 1 行にまとまる(WPF は行の部品を Equals で引く)。</remarks>
public sealed class LogRow(string time, string label, string result, bool ok, string output)
{
    public string Time { get; } = time;
    public string Label { get; } = label;
    public string Result { get; } = result;
    public bool Ok { get; } = ok;
    public string Output { get; } = output;

    public override string ToString() => $"{Time} {Label} {Result}";
}

/// <summary>入力を送らないアプリと、今動いているアプリの 1 行。文字列をそのまま並べると、描き直しの後に同じ名前の行の「外す」が UI オートメーションから消える。</summary>
public sealed class BlockedRow(string exe)
{
    public string Exe { get; } = exe;

    public override string ToString() => Exe;
}

public partial class SafetyView : UserControl
{
    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };

    public SafetyView() => InitializeComponent();

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        _host = host;
        _ask = ask;
        LoadHotkey();
        Refresh();
    }

    /// <summary>ホットキーの欄に今の値を入れる。</summary>
    internal void LoadHotkey()
    {
        if (_host is { } host)
        {
            HotkeyBox.Text = host.Settings.PanicHotkey;
            HotkeyText.Visibility = Visibility.Collapsed;
        }
    }

    internal void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        PanicButton.IsChecked = s.Panic;
        PanicButton.Content = Strings.Get(s.Panic ? "Panic_Resume" : "Panic_Stop");
        PanicBand.Visibility = s.Panic ? Visibility.Visible : Visibility.Collapsed;
        PanicText.Text = Strings.Get(s.Panic ? "Panic_On" : "Panic_Off");
        PanicText.Foreground = (Brush)FindResource(s.Panic ? "DangerBrush" : "TextBrush");
        KeyActionsCheck.IsChecked = s.AllowKeyActions;
        ScriptActionsCheck.IsChecked = s.AllowScriptActions;
        PowerActionsCheck.IsChecked = s.AllowPowerActions;
        RemoteEnterCheck.IsChecked = s.AllowRemoteEnter;
        ClipboardReadCheck.IsChecked = s.AllowClipboardRead;
        FieldKit.Fill(BlockedList, s.BlockedApps.Select(x => new BlockedRow(x)).ToList(), r => r.Exe, BlockedBox);
        BlockedNone.Visibility = s.BlockedApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ForegroundText.Text = Strings.Format("Safety_Foreground", host.ForegroundExe ?? Strings.Get("Safety_Unknown"));
        ShowLog(host.Runner.Recent);
    }

    /// <summary>実行の記録(新しい順)。時刻・ボタンのラベル・結果・出力の先頭。</summary>
    internal void ShowLog(IReadOnlyList<ExecRecord> records)
    {
        FieldKit.Fill(LogList, records.Select(r => new LogRow(r.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            r.Label.Length > 0 ? r.Label : Strings.Get("Btn_NoLabel"), PanelEditor.ResultText(r.Result, r.Detail), r.Result == "ok", r.OutputHead.Trim())).ToList(), r => (r.ToString(), r.Output));
        LogNone.Visibility = records.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LogClearButton.IsEnabled = records.Count > 0;
    }

    private void OnPanic(object sender, RoutedEventArgs e)
    {
        PanicButton.IsChecked = _host?.Settings.Panic; // 見た目は部品の状態で決める
        _ = _host?.TogglePanicAsync();
    }

    // ----- ホットキー -----

    private void OnHotkeyChanged(object sender, TextChangedEventArgs e) =>
        HotkeyPreview.ItemsSource = HotKey.Parse(HotkeyBox.Text.Trim()) is null ? null : MainView.KeysOf(HotkeyBox.Text);

    private void OnHotkeyKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnHotkeySave(sender, e);
        }
    }

    private async void OnHotkeySave(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host)
        {
            return;
        }

        var hotkey = HotkeyBox.Text.Trim();
        HotkeyText.Visibility = Visibility.Visible;
        if (HotKey.Parse(hotkey) is null)
        {
            HotkeyText.Text = Strings.Get("Hotkey_Invalid");
            HotkeyText.Foreground = (Brush)FindResource("WarningBrush");
            return;
        }

        await host.ApplySettingsAsync(s => s with { PanicHotkey = hotkey }).ConfigureAwait(true);
        HotkeyText.Text = Strings.Get(host.HotKeyFailed ? "Hotkey_Failed" : host.SaveFailed ? "Set_NotSaved" : "Set_Saved");
        HotkeyText.Foreground = (Brush)FindResource(host.HotKeyFailed || host.SaveFailed ? "WarningBrush" : "AccentBrush");
    }

    // ----- 動作の種類 -----

    private void OnAllowKeys(object sender, RoutedEventArgs e) => SetAllow("keys", KeyActionsCheck.IsChecked == true);

    private void OnAllowScripts(object sender, RoutedEventArgs e) => SetAllow("scripts", ScriptActionsCheck.IsChecked == true);

    private void OnAllowPower(object sender, RoutedEventArgs e) => SetAllow("power", PowerActionsCheck.IsChecked == true);

    private void OnAllowEnter(object sender, RoutedEventArgs e) => SetAllow("enter", RemoteEnterCheck.IsChecked == true);

    private void OnAllowClipboard(object sender, RoutedEventArgs e) => SetAllow("clipboard", ClipboardReadCheck.IsChecked == true);

    /// <summary>
    /// kind は keys・scripts・power・enter(端末で打った文の Enter)・clipboard(PC のクリップボードを端末で見る)。
    /// オフはすぐ。オンは確かめの重ねで「オンにする」を押したときだけ(画面設計書 §3.8)。
    /// </summary>
    internal void SetAllow(string kind, bool on)
    {
        if (_host is not { } host)
        {
            return;
        }

        Settings Change(Settings s) => kind switch
        {
            "keys" => s with { AllowKeyActions = on },
            "power" => s with { AllowPowerActions = on },
            "enter" => s with { AllowRemoteEnter = on },
            "clipboard" => s with { AllowClipboardRead = on },
            _ => s with { AllowScriptActions = on },
        };
        Refresh(); // スイッチは設定の値で描く(オンは確かめの後)
        if (!on)
        {
            _ = host.ApplySettingsAsync(Change);
            Refresh();
            return;
        }

        var (glyph, title, body) = kind switch
        {
            "keys" => (Glyphs.Keyboard, "Safety_AllowKeys", "Allow_KeysBody"),
            "power" => (Glyphs.Power, "Safety_AllowPower", "Allow_PowerBody"),
            "enter" => (Glyphs.Keyboard, "Safety_AllowRemoteEnter", "Allow_EnterBody"),
            "clipboard" => (Glyphs.Text, "Safety_AllowClipboardRead", "Allow_ClipboardBody"),
            _ => (Glyphs.Script, "Safety_AllowScripts", "Allow_ScriptsBody"),
        };
        _ask(new Confirmation(glyph, Strings.Get(title), Strings.Get(body), Strings.Get("Allow_Ok"), input =>
            {
                _ = host.ApplySettingsAsync(Change);
                Refresh();
            }));
    }

    // ----- 入力を送らないアプリ -----

    private void OnBlockedKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnAddBlocked(sender, e);
        }
    }

    private void OnAddBlocked(object sender, RoutedEventArgs e)
    {
        AddBlocked(BlockedBox.Text);
        BlockedBox.Text = "";
    }

    /// <summary>exe 名を足す(小文字。拡張子が無ければ .exe。同じ物は足さない)。</summary>
    internal void AddBlocked(string text)
    {
        var exe = PanelEditor.NormalizeExe(text);
        if (_host is not { } host || exe.Length == 0 || host.Settings.BlockedApps.Contains(exe, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        _ = host.ApplySettingsAsync(s => s with { BlockedApps = [.. s.BlockedApps, exe] });
        Refresh();
    }

    private void OnRemoveBlocked(object sender, RoutedEventArgs e)
    {
        if (_host is { } host && sender is Button { Tag: string exe })
        {
            _ = host.ApplySettingsAsync(s => s with { BlockedApps = s.BlockedApps.Where(x => x != exe).ToList() });
            Refresh();
        }
    }

    private void OnShowRunning(object sender, RoutedEventArgs e) => ShowRunning();

    /// <summary>今動いているアプリの exe 名を並べる(もう入っている物は出さない)。</summary>
    internal void ShowRunning()
    {
        if (_host is not { } host)
        {
            return;
        }

        FieldKit.Fill(RunningList, host.RunningExeNames().Except(host.Settings.BlockedApps, StringComparer.OrdinalIgnoreCase).Select(x => new BlockedRow(x)).ToList(), r => r.Exe, RunningClose);
        RunningPanel.Visibility = Visibility.Visible;
        Motion.Appear(RunningPanel);
    }

    private void OnHideRunning(object sender, RoutedEventArgs e)
    {
        FieldKit.LeaveFor(RunningPanel, RunningButton);
        RunningPanel.Visibility = Visibility.Collapsed;
    }

    private void OnPickRunning(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string exe })
        {
            AddBlocked(exe);
            ShowRunning();
        }
    }

    // ----- 実行の記録 -----

    private void OnClearLog(object sender, RoutedEventArgs e)
    {
        _host?.Runner.ClearRecent();
        Refresh();
    }
}
