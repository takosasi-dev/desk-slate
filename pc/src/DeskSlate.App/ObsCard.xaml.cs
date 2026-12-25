// 「設定」の OBS の札: 使う・ポート・パスワードを設定へ書き、つながりの今の様子を出す。パスワードは打った時だけ欄にあり、入れたら欄を空にして「入っています」だけを出す。
// 入切は触った時に、ポートとパスワードは「保存」「入れる」(か Enter)を押した時に効く。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class ObsCard : UserControl
{
    private AppHost? _host;

    public ObsCard() => InitializeComponent();

    public void Attach(AppHost host)
    {
        _host = host;
        Load();
        Refresh();
    }

    /// <summary>打ちかけを捨てて、今の値を入れる(設定の画面を開いた時)。</summary>
    internal void Load()
    {
        PasswordField.Clear();
        PortBox.Text = (_host?.Settings.Obs.Port ?? ObsSettings.DefaultPort).ToString(CultureInfo.InvariantCulture);
        FieldKit.Show(PortText, false);
    }

    /// <summary>入切・今の様子・パスワードが入っているかを描き直す。欄には触らない。</summary>
    public void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var (obs, link) = (host.Settings.Obs, host.Obs.Status.Link);
        UseCheck.IsChecked = obs.Enabled;
        FieldKit.Show(StateLine, link != ObsLink.Off);
        var (glyph, brush) = link switch
        {
            ObsLink.Connected => (Glyphs.Check, "AccentBrush"),
            ObsLink.Waiting => (Glyphs.Info, "TextMutedBrush"), // OBS を開いていないのは普段の事
            _ => (Glyphs.Warning, "WarningBrush"),
        };
        StateGlyph.Text = glyph;
        StateGlyph.Foreground = StateText.Foreground = (Brush)FindResource(brush);
        StateText.Text = link == ObsLink.Off ? "" : Strings.Get("Obs_State_" + link);

        var has = obs.Password.Length > 0;
        PasswordState.Text = Strings.Get(has ? "Obs_PasswordSet" : "Obs_PasswordNone");
        if (!has)
        {
            FieldKit.LeaveFor(PasswordClear, PasswordField);
        }

        FieldKit.Show(PasswordClear, has);
    }

    private async Task ChangeAsync(Func<ObsSettings, ObsSettings> change)
    {
        if (_host is { } host)
        {
            await host.ApplySettingsAsync(s => s with { Obs = change(s.Obs) }).ConfigureAwait(true);
            Refresh();
        }
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        var on = UseCheck.IsChecked == true;
        _ = ChangeAsync(o => o with { Enabled = on });
    }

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
        var ok = MainView.TryRange(PortBox.Text, 1024, 65535, out var port);
        if (ok)
        {
            await ChangeAsync(o => o with { Port = port }).ConfigureAwait(true);
        }

        var saved = ok && _host is { SaveFailed: false };
        PortText.Text = Strings.Get(!ok ? "Set_Invalid" : saved ? "Set_Saved" : "Set_NotSaved");
        PortText.Foreground = (Brush)FindResource(saved ? "AccentBrush" : "WarningBrush");
        FieldKit.Show(PortText, true);
    }

    private void OnPasswordKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnPasswordSave(sender, e);
        }
    }

    /// <summary>打った物を守って入れ、欄を空にする。空のままなら何もしない(消すのは「消す」)。</summary>
    private void OnPasswordSave(object sender, RoutedEventArgs e)
    {
        if (PasswordField.Password is { Length: > 0 } typed)
        {
            PasswordField.Clear();
            var kept = Platform.ObsPassword.Protect(typed);
            _ = ChangeAsync(o => o with { Password = kept });
        }
        else
        {
            PasswordField.Focus();
        }
    }

    private void OnPasswordClear(object sender, RoutedEventArgs e) => _ = ChangeAsync(o => o with { Password = "" });
}
