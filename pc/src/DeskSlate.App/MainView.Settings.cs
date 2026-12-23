// 設定の画面(P9)の「接続」と「全般」: 入切と言語は触った時に設定へ書く(ほかの画面と同じ)。ポートだけは、つないでいる端末が一度切れるので「保存」を押した時。
// LAN がオンの間は、端末で「アドレスを手で入れる」時のこの PC のアドレスを出す。控えは MainView.Backup.cs。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.App;

public partial class MainView
{
    private bool _showingSettings; // 設定から入れ直している間(選びの箱の知らせで、書き戻さない)

    /// <summary>この PC のアドレスを読む口(確かめは作り物に差し替える。本物は、依頼者の家のアドレスが写真に写る)。</summary>
    internal static Func<IReadOnlyList<string>> ReadAddresses { get; set; } = LanAddresses.Read;

    /// <summary>入切と言語を設定から入れ直す(保存は走らない)。ほかの画面や控えから変わった時も、ここで合う。</summary>
    /// <param name="hidden">端末からの探索(UDP)を受けられない(AppHost.DiscoveryUnavailable)。</param>
    internal void ShowSettings(Settings s, bool hidden = false)
    {
        _showingSettings = true;
        try
        {
            UsbCheck.IsChecked = s.UsbEnabled;
            LanCheck.IsChecked = s.LanEnabled;
            StartupCheck.IsChecked = s.StartWithWindows;
            LanguageBox.SelectedItem = LanguageBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.Language) ?? LanguageBox.Items[0];
        }
        finally
        {
            _showingSettings = false;
        }

        AddressLine.Visibility = s.LanEnabled ? Visibility.Visible : Visibility.Collapsed;
        HiddenText.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>ポートの欄に今の値を入れ、結果の文を消す。</summary>
    private void LoadPort()
    {
        if (_host is { } host)
        {
            PortBox.Text = host.Settings.Port.ToString(CultureInfo.InvariantCulture);
            PortText.Visibility = FolderText.Visibility = StartupText.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>この PC のアドレスを読み直す(見せるのは LAN がオンの間だけ)。アダプターの一覧は遅い事があるので、UI の外のスレッドで。</summary>
    internal async Task LoadAddressAsync()
    {
        var found = await Task.Run(ReadAddresses).ConfigureAwait(true);
        AddressText.Text = found.Count == 0 ? Strings.Get("Set_NoAddress") : string.Join(" / ", found);
    }

    private void Change(Func<Settings, Settings> change)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(change);
            ShowSettings(host.Settings, host.DiscoveryUnavailable);
        }
    }

    private void OnUsb(object sender, RoutedEventArgs e)
    {
        var on = UsbCheck.IsChecked == true;
        Change(s => s with { UsbEnabled = on });
    }

    private void OnLan(object sender, RoutedEventArgs e)
    {
        var on = LanCheck.IsChecked == true;
        Change(s => s with { LanEnabled = on });
        _ = LoadAddressAsync();
    }

    /// <summary>Windows の登録を書けなければ、AppHost が設定を元に戻す。スイッチも戻し、文を出す。</summary>
    private async void OnStartup(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host)
        {
            return;
        }

        var on = StartupCheck.IsChecked == true;
        await host.ApplySettingsAsync(s => s with { StartWithWindows = on }).ConfigureAwait(true);
        StartupText.Visibility = host.Settings.StartWithWindows == on ? Visibility.Collapsed : Visibility.Visible;
        ShowSettings(host.Settings, host.DiscoveryUnavailable);
    }

    private void OnLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (!_showingSettings && LanguageBox.SelectedItem is ComboBoxItem { Tag: string language })
        {
            Change(s => s with { Language = language });
        }
    }

    /// <summary>ポートの欄で Enter = 保存。</summary>
    private void OnPortKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnPortSave(sender, e);
        }
    }

    private async void OnPortSave(object sender, RoutedEventArgs e)
    {
        if (_host is not { } host)
        {
            return;
        }

        PortText.Visibility = Visibility.Visible;
        if (!TryRange(PortBox.Text, 1024, 65535, out var port))
        {
            PortText.Text = Strings.Get("Set_Invalid");
            PortText.Foreground = (Brush)FindResource("WarningBrush");
            return;
        }

        await host.ApplySettingsAsync(s => s with { Port = port }).ConfigureAwait(true);
        PortText.Text = Strings.Get(host.SaveFailed ? "Set_NotSaved" : "Set_Saved");
        PortText.Foreground = (Brush)FindResource(host.SaveFailed ? "WarningBrush" : "AccentBrush");
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e) => ShowFolderResult(_host?.OpenDataFolder());

    private void OnOpenLogFolder(object sender, RoutedEventArgs e) => ShowFolderResult(_host?.OpenLogFolder());

    private void ShowFolderResult(bool? opened) => FolderText.Visibility = opened == false ? Visibility.Visible : Visibility.Collapsed;
}
