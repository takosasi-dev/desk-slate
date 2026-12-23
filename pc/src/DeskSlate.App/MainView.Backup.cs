// 設定の画面の「控え」(自動で取った設定の控え): 日時・中身の数・大きさの一覧と「この時に戻す」、戻した後の「元に戻す」。何を戻すかの決めは Core の SettingsBackup.Restore。
// パネルの読み込みで並びを丸ごと置き換える直前にも、ここで控えを取る。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>控えの一覧の 1 行(record にしない理由は RecentRow と同じ)。</summary>
public sealed class BackupRow
{
    internal BackupRow(BackupInfo info)
    {
        Name = info.Name;
        When = info.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Size = $"{Math.Max(1, info.Bytes / 1024)} KB";
        Readable = info.Counts is not null;
        Detail = info.Counts is { } c ? Strings.Format("Backup_Counts", c.Pages, c.Buttons, c.Tiles, c.Monitors, c.Presets) : Strings.Get("Backup_Bad");
        RestoreName = $"{Strings.Get("Backup_Restore")} {When}";
    }

    /// <summary>ファイルの名前(戻す時に渡す)。</summary>
    internal string Name { get; }

    public string When { get; }

    public string Size { get; }

    /// <summary>中身の数か「読めません」。</summary>
    public string Detail { get; }

    /// <summary>読めない控えは戻せない。</summary>
    public bool Readable { get; }

    /// <summary>ボタンの読み上げの名前(どの行のボタンか分かるように、日時を付ける)。</summary>
    public string RestoreName { get; }

    public override string ToString() => $"{When} {Detail}";
}

public partial class MainView
{
    private string? _undoBackup; // 戻す直前に取った控え(「元に戻す」)。設定の画面を離れたら忘れる

    /// <summary>控えの一覧を読み直す(ファイルを読むので、UI の外のスレッドで)。</summary>
    internal async Task LoadBackupsAsync()
    {
        if (_host is { } host)
        {
            ShowBackups(await Task.Run(host.Backups.List).ConfigureAwait(true));
        }
    }

    /// <summary>戻した後の文と「元に戻す」を消す。残しておくと、後で直した並びを、確かめ無しで捨てるボタンになる。</summary>
    private void ForgetUndo()
    {
        _undoBackup = null;
        BackupResult.Visibility = Visibility.Collapsed;
    }

    internal void ShowBackups(IReadOnlyList<BackupInfo> items)
    {
        FieldKit.Fill(BackupList, items.Select(i => new BackupRow(i)).ToList(), r => (r.Name, r.Detail));
        BackupNone.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>パネルの画面からの確かめ。読み込み(並びを丸ごと置き換える)だけは、進める時に、置き換える前の設定を控えに取ってから進む(取れなくても進む。ログには残る)。</summary>
    private void AskPanel(Confirmation c) => Ask(c.Glyph != Glyphs.Import ? c : c with
    {
        OnConfirm = input =>
        {
            _host?.Backups.Take(_host.Settings);
            c.OnConfirm(input);
        },
    });

    private void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BackupRow { Readable: true } row })
        {
            Ask(new Confirmation(Glyphs.History, Strings.Format("Backup_Title", row.When), Strings.Get("Backup_Body"), Strings.Get("Backup_Ok"),
                input => _ = RestoreAsync(row.Name, Strings.Format("Backup_Done", row.When)),
                Facts: [new(Strings.Get("Backup_Back"), Strings.Get("Backup_BackList")), new(Strings.Get("Backup_Kept"), Strings.Get("Backup_KeptList"))],
                Note: Strings.Get("Backup_ScriptNote")));
        }
    }

    private void OnUndoRestore(object sender, RoutedEventArgs e)
    {
        if (_undoBackup is { } name)
        {
            _ = RestoreAsync(name, Strings.Get("Backup_Undone"));
        }
    }

    /// <summary>控えに戻し、結果の文と「元に戻す」を出す。戻せなかった時は何も変わっていない。</summary>
    internal async Task RestoreAsync(string name, string done)
    {
        if (_host is not { } host)
        {
            return;
        }

        var (undo, problem) = await host.RestoreAsync(name).ConfigureAwait(true);
        _undoBackup = undo ?? _undoBackup;
        BackupText.Text = problem is null ? done : Strings.Get(problem);
        BackupText.Foreground = (Brush)FindResource(problem is null ? "AccentBrush" : "WarningBrush");
        BackupResult.Visibility = Visibility.Visible;
        BackupUndo.Visibility = _undoBackup is null ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
        await LoadBackupsAsync().ConfigureAwait(true);
    }
}
