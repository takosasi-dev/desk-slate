// P7 読み取りとパッド(画面設計書 §3.7・FR-24・FR-25・FR-28): scanMode・scanSuffix・scanKeyIntervalMs・photoDir・photoToClipboard・padSpeed・padScrollInvert を AppHost の設定を通して書く。
// 描き直し(Refresh)は選びとスイッチだけを設定から入れ直し、文字の欄は Attach と自分の保存の時だけ入れる(打っている途中の文字を消さない)。
// カーソルの速さは 0.1 きざみに丸め、つまみを離した時に保存する。「参照」のフォルダ選びは差し替え口(確かめはダイアログを開かない)。
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;
using Microsoft.Win32;

namespace DeskSlate.App;

public partial class ScanPadView : UserControl
{
    private AppHost? _host;
    private bool _loading;
    private bool _dragging;

    public ScanPadView() => InitializeComponent();

    /// <summary>「参照」のフォルダ選び(今の値を渡し、選んだ場所かやめたら null)。</summary>
    internal Func<string, string?> PickFolder { get; set; } = DefaultPickFolder;

    internal void Attach(AppHost host)
    {
        _host = host;
        LoadFields();
        Refresh();
    }

    /// <summary>文字の欄に今の値を入れ、誤りの文を消す。</summary>
    internal void LoadFields()
    {
        if (_host is not { } host)
        {
            return;
        }

        IntervalBox.Text = host.Settings.ScanKeyIntervalMs.ToString(CultureInfo.InvariantCulture);
        PhotoDirBox.Text = host.Settings.PhotoDir;
        IntervalError.Visibility = PhotoDirError.Visibility = Visibility.Collapsed;
        PhotoDirNote.Visibility = host.Settings.PhotoDir.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>選びとスイッチを設定から入れ直す(保存は走らない)。</summary>
    internal void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        _loading = true;
        try
        {
            ModeType.IsChecked = s.ScanMode == "type";
            ModeClipboard.IsChecked = s.ScanMode == "clipboard";
            SuffixEnter.IsChecked = s.ScanSuffix == "enter";
            SuffixTab.IsChecked = s.ScanSuffix == "tab";
            SuffixNone.IsChecked = s.ScanSuffix == "none";
            PhotoClipboardCheck.IsChecked = s.PhotoToClipboard;
            ScrollInvertCheck.IsChecked = s.PadScrollInvert;
            if (!_dragging)
            {
                SpeedSlider.Value = s.PadSpeed;
            }
        }
        finally
        {
            _loading = false;
        }

        ModeNote.Text = Strings.Get(s.ScanMode == "type" ? "Scan_ModeTypeNote" : "Scan_ModeClipboardNote");
        SpeedText.Text = SpeedLabel(SpeedSlider.Value);
        ScanOff.Visibility = s.Features.Scan ? Visibility.Collapsed : Visibility.Visible;
        PadOff.Visibility = s.Features.Pad ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>速さの札の文字(1.0x)。</summary>
    internal static string SpeedLabel(double v) => Math.Round(v, 1).ToString("0.0", CultureInfo.InvariantCulture) + "x";

    /// <summary>写真の保存先として受け付けるか(空 = 既定のピクチャ\DeskSlate、またはドライブから始まる場所)。</summary>
    internal static bool IsPhotoDir(string text) => text.Length == 0 || Path.IsPathFullyQualified(text);

    private void Apply(Func<Settings, Settings> change)
    {
        if (_loading || _host is not { } host)
        {
            return;
        }

        _ = host.ApplySettingsAsync(change(host.Settings));
        Refresh();
    }

    private void OnMode(object sender, RoutedEventArgs e) =>
        Apply(s => s with { ScanMode = ModeClipboard.IsChecked == true ? "clipboard" : "type" });

    private void OnSuffix(object sender, RoutedEventArgs e) =>
        Apply(s => s with { ScanSuffix = SuffixTab.IsChecked == true ? "tab" : SuffixNone.IsChecked == true ? "none" : "enter" });

    private void OnPhotoClipboard(object sender, RoutedEventArgs e) => Apply(s => s with { PhotoToClipboard = PhotoClipboardCheck.IsChecked == true });

    private void OnScrollInvert(object sender, RoutedEventArgs e) => Apply(s => s with { PadScrollInvert = ScrollInvertCheck.IsChecked == true });

    // ----- 打つ間隔 -----

    private void OnIntervalKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitInterval();
        }
    }

    private void OnIntervalCommit(object sender, RoutedEventArgs e) => CommitInterval();

    /// <summary>打つ間隔の欄を保存する。0〜50 の外・数字でなければ文を出して保存しない。</summary>
    internal void CommitInterval()
    {
        if (_host is not { } host)
        {
            return;
        }

        var ok = MainView.TryRange(IntervalBox.Text, 0, 50, out var ms);
        IntervalError.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        if (ok && ms != host.Settings.ScanKeyIntervalMs)
        {
            Apply(s => s with { ScanKeyIntervalMs = ms });
        }

        if (ok)
        {
            IntervalBox.Text = ms.ToString(CultureInfo.InvariantCulture);
        }
    }

    // ----- 写真の保存先 -----

    private void OnPhotoDirKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitPhotoDir();
        }
    }

    private void OnPhotoDirCommit(object sender, RoutedEventArgs e) => CommitPhotoDir();

    /// <summary>保存先の欄を保存する。ドライブから始まらない場所は文を出して保存しない(空は既定に戻す)。</summary>
    internal void CommitPhotoDir()
    {
        if (_host is not { } host)
        {
            return;
        }

        var dir = PhotoDirBox.Text.Trim();
        var ok = IsPhotoDir(dir);
        PhotoDirError.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        PhotoDirNote.Visibility = ok && dir.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ok && dir != host.Settings.PhotoDir)
        {
            Apply(s => s with { PhotoDir = dir });
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e) => Browse();

    internal void Browse()
    {
        if (PickFolder(PhotoDirBox.Text.Trim()) is { } dir)
        {
            PhotoDirBox.Text = dir;
            CommitPhotoDir();
        }
    }

    private static string? DefaultPickFolder(string current)
    {
        var dialog = new OpenFolderDialog { Multiselect = false };
        if (current.Length > 0 && Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    // ----- カーソルの速さ -----

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpeedText is null)
        {
            return; // 読み込みの途中(Minimum を入れた時にも呼ばれる)
        }

        SpeedText.Text = SpeedLabel(e.NewValue);
        if (!_dragging)
        {
            SaveSpeed(); // キーボードと、溝を押したとき
        }
    }

    private void OnSpeedDragStarted(object sender, DragStartedEventArgs e) => _dragging = true;

    private void OnSpeedDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _dragging = false;
        SaveSpeed();
    }

    private void SaveSpeed()
    {
        var v = Math.Round(Math.Clamp(SpeedSlider.Value, 0.5, 3.0), 1);
        if (_host is { } host && Math.Abs(v - host.Settings.PadSpeed) > 0.001)
        {
            Apply(s => s with { PadSpeed = v });
        }
    }
}
