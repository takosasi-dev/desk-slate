// 「外部タイル」の画面(追補1 FR-1・FR-8・§9.3): ExtTileStore の行を表にする。ダッシュボードの画面が 1 秒ごとに Refresh を呼び、行の部品は作り直さず文字だけを替える。
// ここからできる操作は、使うかのスイッチと、フォルダ・書き方を開くことだけ(開く場所は AppHost の決まった物。ファイルの中身からは決めない。INV-1)。
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>表の 1 行の、変わる文字。Look は灯の形(ok・wait・bad)。</summary>
public sealed record ExtRowText(string Title, string ReadAt, string Left, string Tiles, string Result, string Look, string Note);

/// <summary>表の 1 行。V を替えると、変わった文字だけが描き直される。</summary>
public sealed class ExtRow(string name, ExtRowText v) : INotifyPropertyChanged
{
    private ExtRowText _v = v;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => name;

    public ExtRowText V
    {
        get => _v;
        set
        {
            if (_v != value)
            {
                _v = value;
                PropertyChanged?.Invoke(this, new(nameof(V)));
            }
        }
    }
}

public partial class ExtTilesView : UserControl
{
    private AppHost? _host;
    private List<ExtRow> _rows = [];
    private string? _message; // フォルダか書き方を開けなかった

    public ExtTilesView() => InitializeComponent();

    internal void Attach(AppHost host)
    {
        _host = host;
        FolderText.Text = Shorten(host.ExtFolder);
        Refresh();
    }

    /// <summary>今の覚えで描き直す。UI のスレッドで呼ぶ。</summary>
    internal void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var on = host.Settings.Features.Ext;
        var now = DateTimeOffset.UtcNow;
        UseCheck.IsChecked = on;
        var sources = on ? host.Ext.Rows(now) : [];
        if (_rows.Select(r => r.Name).SequenceEqual(sources.Select(s => s.Name)))
        {
            foreach (var (row, s) in _rows.Zip(sources))
            {
                row.V = TextOf(s, now);
            }
        }
        else
        {
            Rows.ItemsSource = _rows = [.. sources.Select(s => new ExtRow(s.Name, TextOf(s, now)))];
        }

        Heads.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = _rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = Strings.Get(on ? "Ext_None" : "Ext_Off");
        var unlisted = on ? host.Ext.Unlisted : 0;
        UnlistedText.Text = Strings.Format("Ext_Unlisted", unlisted);
        UnlistedText.Visibility = unlisted > 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Text = _message ?? (on && host.ExtFolderFailed ? Strings.Get("Ext_FolderFailed") : "");
        Message.Visibility = MessageText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static ExtRowText TextOf(ExtSource s, DateTimeOffset now) => new(
        s.Title ?? "—",
        s.ReadAt?.ToLocalTime() is { } at ? at.ToString(at.Date == now.ToLocalTime().Date ? "HH:mm:ss" : "MM/dd HH:mm", CultureInfo.InvariantCulture) : "—",
        s.ExpiresAt is { } end ? LeftText(end - now) : "—",
        s.Tiles.ToString(CultureInfo.InvariantCulture),
        ResultText(s),
        s.Result switch { "ok" => "ok", "stale" or "missing" or "too_many" or "waiting" => "wait", _ => "bad" },
        s.Result != "ok" && s.Tiles > 0 ? Strings.Get("Ext_UsingPrevious") : "");

    /// <summary>検査の結果の文(§9.3)。形が合わない時は、どの項目かを添える。</summary>
    internal static string ResultText(ExtSource s) =>
        s.Result == "bad_field" ? Strings.Format("Ext_Result_bad_field", s.Field ?? "") : Strings.Get("Ext_Result_" + s.Result);

    /// <summary>古くなるまでの残り(1 日以内。切り上げるので、出している間に 0 秒にならない)。</summary>
    internal static string LeftText(TimeSpan left)
    {
        var t = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, left.TotalSeconds)));
        return t.TotalHours >= 1 ? Strings.Format("Ext_LeftHours", (int)t.TotalHours, t.Minutes)
            : t.TotalMinutes >= 1 ? Strings.Format("Ext_LeftMinutes", t.Minutes, t.Seconds)
            : Strings.Format("Ext_LeftSeconds", t.Seconds);
    }

    /// <summary>自分の %APPDATA% の下なら、その名前で短く書く(エクスプローラーの欄にそのまま貼れる)。</summary>
    private static string Shorten(string folder)
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return roaming.Length > 0 && folder.StartsWith(roaming + "\\", StringComparison.OrdinalIgnoreCase) ? "%APPDATA%" + folder[roaming.Length..] : folder;
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        if (_host is { } host)
        {
            var on = UseCheck.IsChecked == true;
            _message = null;
            _ = host.ApplySettingsAsync(s => s with { Features = s.Features with { Ext = on } });
            Refresh();
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Say(_host is not { } host || host.OpenExtFolder() ? null : Strings.Get(host.Settings.Features.Ext ? "Ext_FolderNotOpened" : "Ext_FolderNotMade"));

    private void OnOpenGuide(object sender, RoutedEventArgs e) =>
        Say(_host is not { } host || host.OpenExtGuide() ? null : Strings.Get("Ext_GuideNotOpened"));

    private void Say(string? message)
    {
        _message = message;
        Refresh();
    }
}
