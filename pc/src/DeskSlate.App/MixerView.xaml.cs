// P4 ミキサー(画面設計書 §3.4・FR-13〜FR-15): MixerService.AllRows を、隠した物を除いて 固定の並び → 音を出している → 名前順 に並べて出す(端末と同じ順)。
// 「先頭に固定」「隠す」「戻す」は mixerPinned・mixerHidden を書き換えるだけ(音量はここでは変えない)。出ている間は mixerPollMs ごとに描き直す。
// Smoke と --shots は ShowRows に作り物の行を渡して写す(本物の音のセッションに触らない)。
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>P4 の 1 行(画面に出す形)。Present = 今その exe の音のセッションがある(固定しただけの物は偽)。Meter は音量の灯 12 個。</summary>
public sealed record MixerViewRow(string Key, string Name, string Sub, string VolumeText, IReadOnlyList<bool> Meter, bool Muted, bool Active, bool Pinned, bool Present);

/// <summary>「隠しているアプリ」の 1 行。</summary>
public sealed record MixerHiddenRow(string Key, string Name);

/// <summary>音量プリセットの 1 行(画面に出す形)。Detail = デバイスの名前とアプリの数。Status は当てた結果の文(無ければ "")。CanOverwrite = 今の音量で上書きできる(再生デバイスがある)。
/// Current = 今のプリセット(音量を変えると自動で保存される物。「使用中」の印を出す)。</summary>
public sealed record MixerPresetRow(string Id, string Name, string Detail, string Status, bool StatusError, bool CanOverwrite, bool Current = false);

public partial class MixerView : UserControl
{
    internal const int MeterSegments = 12;

    private readonly DispatcherTimer _poll = new();
    private AppHost? _host;
    private IReadOnlyList<MixerAppRow> _rows = [];
    private bool _hasDevice;
    private (IReadOnlyList<MixerAppRow> Rows, bool Device, string Pinned, string Hidden, bool On)? _drawn;

    // 音量プリセット: 当てた結果の文(プリセットの Id ごと)・名前を変えている最中の Id・当てている最中か
    private readonly Dictionary<string, (string Text, bool Error)> _status = [];
    private string? _presetsDrawn;
    private string? _currentShown;
    private string? _renaming;
    private bool _applying;

    public MixerView()
    {
        InitializeComponent();
        _poll.Tick += (_, _) =>
        {
            _host?.RefreshMixer();
            Refresh();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _host is { } host)
            {
                _poll.Interval = TimeSpan.FromMilliseconds(host.Settings.MixerPollMs);
                host.RefreshMixer();
                Refresh();
                _poll.Start();
            }
            else
            {
                _poll.Stop();
            }
        };
    }

    internal void Attach(AppHost host)
    {
        _host = host;
        Refresh();
    }

    /// <summary>部品の今の行で描き直す。ミキサーの部品が無い(合流まで)なら、前に渡された行のまま描き直す。</summary>
    internal void Refresh()
    {
        if (_host?.Mixer is { } mixer)
        {
            ShowRows(mixer.AllRows, mixer.HasDevice);
        }
        else
        {
            Redraw();
        }
    }

    /// <summary>行を渡して描く(確かめは作り物の行を渡す)。</summary>
    internal void ShowRows(IReadOnlyList<MixerAppRow> rows, bool hasDevice)
    {
        _rows = rows;
        _hasDevice = hasDevice;
        Redraw();
    }

    private void Redraw()
    {
        if (_host is not { } host)
        {
            return;
        }

        RedrawPresets();

        // 中身が前回と同じなら描き直さない(mixerPollMs ごとに行の部品を入れ替えると、押している最中のスイッチが木から外れる)
        var s = host.Settings;
        (IReadOnlyList<MixerAppRow> Rows, bool Device, string Pinned, string Hidden, bool On) drawn =
            (_rows, _hasDevice, string.Join('\n', s.MixerPinned), string.Join('\n', s.MixerHidden), s.Features.Mixer);
        if (_drawn is { } d && d.Rows.SequenceEqual(drawn.Rows) && (d.Device, d.Pinned, d.Hidden, d.On) == (drawn.Device, drawn.Pinned, drawn.Hidden, drawn.On))
        {
            return;
        }

        _drawn = drawn;
        FeatureOff.Visibility = s.Features.Mixer ? Visibility.Collapsed : Visibility.Visible;
        var rows = _hasDevice ? Arrange(_rows, s.MixerPinned, s.MixerHidden) : [];
        RowList.ItemsSource = rows;
        NoDevicePanel.Visibility = _hasDevice ? Visibility.Collapsed : Visibility.Visible;
        EmptyPanel.Visibility = _hasDevice && rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LimitText.Visibility = rows.Count > MixerService.MaxRows ? Visibility.Visible : Visibility.Collapsed;
        LimitText.Text = Strings.Format("Mixer_Limit", MixerService.MaxRows);
        var hidden = s.MixerHidden.Select(k => new MixerHiddenRow(k, NameOf(k, _rows))).ToList();
        HiddenList.ItemsSource = hidden;
        HiddenNone.Visibility = hidden.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 端末と同じ並び(FR-13・FR-15): 隠した物を除き、固定した物を mixerPinned の順で先に、次に音を出している物、次に名前順。
    /// 固定したのに今セッションが無い exe も出す(固定を外せるように)。端末に送るのは上から 16 行(MixerService が絞る)。
    /// </summary>
    internal static List<MixerViewRow> Arrange(IReadOnlyList<MixerAppRow> rows, IReadOnlyList<string> pinned, IReadOnlyList<string> hidden)
    {
        var shown = rows.Where(r => !Has(hidden, r.Key)).Select(r => (Row: r, Present: true)).ToList();
        foreach (var p in pinned.Where(p => !Has(hidden, p) && !rows.Any(r => Same(r.Key, p))))
        {
            shown.Add((new MixerAppRow(p, NameOf(p, rows), 0, false, false, true, false), false));
        }

        int PinIndex(string key)
        {
            var i = pinned.ToList().FindIndex(p => Same(p, key));
            return i < 0 ? int.MaxValue : i;
        }

        return shown
            .OrderBy(x => PinIndex(x.Row.Key))
            .ThenBy(x => x.Row.Active ? 0 : 1)
            .ThenBy(x => x.Row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => ViewOf(x.Row, Has(pinned, x.Row.Key), x.Present))
            .ToList();
    }

    private static MixerViewRow ViewOf(MixerAppRow r, bool pinned, bool present)
    {
        var lit = present ? (int)Math.Round(Math.Clamp(r.Volume, 0, 100) / 100.0 * MeterSegments) : 0;
        var sub = !present ? $"{r.Key}  {Strings.Get("Mixer_NotRunning")}" : r.Key == MixerService.SystemKey ? Strings.Get("Mixer_SystemSub") : r.Key;
        return new MixerViewRow(r.Key, r.Name, sub, present ? r.Volume.ToString(CultureInfo.InvariantCulture) : "-",
            [.. Enumerable.Range(0, MeterSegments).Select(i => i < lit)], r.Muted, r.Active, pinned, present);
    }

    /// <summary>行の表示名。今の行にあればその名前、システム音は決まった文言、ほかは exe 名から拡張子を除いた物。</summary>
    internal static string NameOf(string key, IReadOnlyList<MixerAppRow> rows) =>
        rows.FirstOrDefault(r => Same(r.Key, key))?.Name
        ?? (key == MixerService.SystemKey ? Strings.Get("Mixer_SystemSounds") : Path.GetFileNameWithoutExtension(key));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Has(IReadOnlyList<string> list, string key) => list.Any(x => Same(x, key));

    private static IReadOnlyList<string> With(IReadOnlyList<string> list, string key, bool on) =>
        on ? (Has(list, key) ? list : [.. list, key]) : [.. list.Where(x => !Same(x, key))];

    /// <summary>先頭に固定する・外す(mixerPinned の末尾に足す)。</summary>
    internal void SetPinned(string key, bool on) => Apply(s => s with { MixerPinned = With(s.MixerPinned, key, on) });

    /// <summary>隠す・戻す(mixerHidden)。</summary>
    internal void SetHidden(string key, bool on) => Apply(s => s with { MixerHidden = With(s.MixerHidden, key, on) });

    private void Apply(Func<Settings, Settings> change)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(change(host.Settings));
            Redraw();
        }
    }

    private void OnPin(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string key } c)
        {
            SetPinned(key, c.IsChecked == true);
        }
    }

    private void OnHide(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string key } c && c.IsChecked == true)
        {
            SetHidden(key, true);
        }
    }

    private void OnUnhide(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            SetHidden(key, false);
        }
    }

    // ----- 音量プリセット(2026-12-05): 保存・名前の変更・削除は設定(mixerPresets)を書き換えるだけ。当てるのは MixerService.ApplyPreset(COM を呼ぶので別のスレッド) -----

    private bool CanSave => _hasDevice && !string.IsNullOrWhiteSpace(PresetNameBox.Text)
        && (_host?.Settings.MixerPresets.Count ?? 0) < MixerPresetLimits.MaxPresets;

    private void RedrawPresets()
    {
        if (_host is not { } host)
        {
            return;
        }

        var presets = host.Settings.MixerPresets;
        var current = host.Mixer?.Current.CurrentPreset;
        AutoCheck.IsChecked = host.Settings.MixerAutoPreset;

        // 画面に出る所(名前・デバイス・アプリの数・使用中の印)だけ比べる。今のプリセットは音量を変えるたびに設定の中身が書き換わるので、
        // 一覧の入れ替わりで比べると、押している最中のボタンが木から外れる
        var drawn = $"{_hasDevice}\n{current}\n{host.Mixer?.Current.CanUndo}\n" + string.Join("\n", presets.Select(p => $"{p.Id}\t{p.Name}\t{p.DeviceName}\t{p.Apps.Count}"));
        if (drawn == _presetsDrawn)
        {
            return;
        }

        _presetsDrawn = drawn;
        PresetList.ItemsSource = presets.Select(p =>
        {
            var (text, error) = _status.TryGetValue(p.Id, out var st) ? st : ("", false);
            var device = p.DeviceName.Length > 0 ? p.DeviceName : Strings.Get("Mixer_PresetDeviceUnknown");
            return new MixerPresetRow(p.Id, p.Name, $"{device}   {Strings.Format("Mixer_PresetApps", p.Apps.Count)}", text, error, _hasDevice, p.Id == current);
        }).ToList();
        PresetNone.Visibility = presets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_renaming is { } r && !presets.Any(p => p.Id == r))
        {
            EndRename();
        }

        RedrawQuick(presets);
        UpdateSaveState();
    }

    // 手早く当てる(上の 1 行): 選びの項目は文字のまま("名前 (デバイス名)"、Tag = Id)。選んだ物は Id で覚え、名前の変更や並びの変わりでも残す
    private string? _quickKey;
    private string? _quickId;
    private bool _quickSync;

    private static string QuickText(MixerPreset p) => p.DeviceName.Length > 0 ? $"{p.Name} ({p.DeviceName})" : p.Name;

    private void RedrawQuick(IReadOnlyList<MixerPreset> presets)
    {
        QuickPanel.Visibility = presets.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _quickSync = true; // 項目の入れ替えで出る SelectionChanged を、人の選びと取り違えない
        try
        {
            var key = string.Join("\n", presets.Select(p => p.Id + "\t" + QuickText(p)));
            if (key != _quickKey)
            {
                _quickKey = key;
                QuickBox.Items.Clear();
                foreach (var p in presets)
                {
                    QuickBox.Items.Add(new ComboBoxItem { Tag = p.Id, Content = QuickText(p) });
                }
            }

            // 今のプリセットが替わったら(端末やボタンから当てた時も)、選びをそれに合わせる
            var current = _host?.Mixer?.Current.CurrentPreset;
            if (current != _currentShown)
            {
                _currentShown = current;
                _quickId = current ?? _quickId;
            }

            // 選んだ物が消えた(または最初)なら、今の既定のデバイスのプリセット(いくつかあれば最初の物)。無ければ空
            if (!presets.Any(p => p.Id == _quickId))
            {
                _quickId = _hasDevice ? presets.FirstOrDefault(p => p.DeviceId == CurrentDeviceId())?.Id : null;
            }

            QuickBox.SelectedItem = QuickBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _quickId);
        }
        finally
        {
            _quickSync = false;
        }

        UpdateQuickState();
    }

    /// <summary>今の既定の再生デバイスの ID(ミキサーが最後に読んだ物)。無ければ null。</summary>
    private string? CurrentDeviceId() => _host?.Mixer?.DeviceId;

    /// <summary>「当てる」の押せる・押せない(選んでいない・当てている間は押せない)と、選んだ物の結果の文。</summary>
    private void UpdateQuickState()
    {
        QuickApply.IsEnabled = _quickId is not null && !_applying;
        QuickUndo.Visibility = _host?.Mixer?.Current.CanUndo == true ? Visibility.Visible : Visibility.Collapsed;
        QuickUndo.IsEnabled = !_applying;
        var (text, error) = _quickId is { } id && _status.TryGetValue(id, out var st) ? st : ("", false);
        QuickStatus.Text = text;
        QuickStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        QuickStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerBrush" : "AccentBrush");
    }

    private void OnQuickChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_quickSync)
        {
            _quickId = (QuickBox.SelectedItem as ComboBoxItem)?.Tag as string;
            UpdateQuickState();
        }
    }

    private void OnApplyQuick(object sender, RoutedEventArgs e)
    {
        if (_quickId is { } id)
        {
            _ = ApplyPresetAsync(id);
        }
    }

    private void OnUndo(object sender, RoutedEventArgs e) => _ = UndoAsync();

    /// <summary>「再生デバイスが替わったら自動で当てる」(mixerAutoPreset)。押した時に設定へ書く。</summary>
    internal void SetAutoPreset(bool on) => Apply(s => s with { MixerAutoPreset = on });

    private void OnAutoPreset(object sender, RoutedEventArgs e) => SetAutoPreset(AutoCheck.IsChecked == true);

    /// <summary>直前に当てたプリセットの前へ戻す(別のスレッドで)。結果は上の行の文で出す(戻った後の今のプリセットの物として)。</summary>
    internal async Task UndoAsync()
    {
        if (_applying || _host?.Mixer is not { } mixer)
        {
            return;
        }

        _applying = true;
        UpdateQuickState();
        string? reason;
        try
        {
            reason = await Task.Run(mixer.Undo);
        }
        finally
        {
            _applying = false;
        }

        Refresh(); // 戻った今のプリセットに選びを合わせてから、その行に文を出す
        SetStatus(_quickId ?? "", Strings.Get(reason switch { null => "Mixer_Undone", Reasons.NotFound => "Mixer_UndoGone", _ => "Mixer_PresetWriteFailed" }), reason is not null);
    }

    /// <summary>保存のボタンと、保存できない理由の文(デバイスが無い・8 個まで)。</summary>
    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = CanSave;
        var full = (_host?.Settings.MixerPresets.Count ?? 0) >= MixerPresetLimits.MaxPresets;
        SaveNote.Text = !_hasDevice ? Strings.Get("Mixer_PresetNoDevice") : full ? Strings.Format("Mixer_PresetFull", MixerPresetLimits.MaxPresets) : "";
        SaveNote.Visibility = SaveNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string id, string text, bool error)
    {
        _status.Clear();
        _status[id] = (text, error);
        _presetsDrawn = null; // 文だけ変わるので、同じ一覧でも描き直す
        RedrawPresets();
    }

    /// <summary>今の既定のデバイスと音量に名前を付けて保存する。保存したら true。</summary>
    internal bool SavePreset()
    {
        if (_host?.Mixer is not { } mixer || !CanSave)
        {
            return false;
        }

        if (mixer.Capture(PresetNameBox.Text.Trim()) is not { } preset)
        {
            SaveNote.Text = Strings.Get("Mixer_PresetNoDevice"); // 読んだ時にはデバイスが無かった
            SaveNote.Visibility = Visibility.Visible;
            return false;
        }

        PresetNameBox.Clear();
        Apply(s => s.MixerPresets.Count >= MixerPresetLimits.MaxPresets ? s : s with { MixerPresets = [.. s.MixerPresets, preset], MixerCurrentPreset = preset.Id });
        mixer.SetCurrent(preset); // 保存した物が今のプリセット(この後の音量の変化はこれに自動で保存される)
        Redraw();
        return true;
    }

    /// <summary>プリセットの中身(デバイス・全体・アプリの音量)を今の状態で置き換える。Id と名前は残す。置き換えたら true。</summary>
    internal bool OverwritePreset(string id)
    {
        if (_host?.Mixer is not { } mixer || !_hasDevice || _host.Settings.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } existing)
        {
            return false;
        }

        if (mixer.Capture(existing.Name) is not { } now)
        {
            SetStatus(id, Strings.Get("Mixer_PresetNoDevice"), true); // 読んだ時にはデバイスが無かった
            return false;
        }

        var replaced = now with { Id = existing.Id, Name = existing.Name };
        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Select(p => p.Id == id ? replaced : p)], MixerCurrentPreset = id });
        mixer.SetCurrent(replaced);
        SetStatus(id, Strings.Get("Mixer_PresetOverwritten"), false);
        return true;
    }

    /// <summary>プリセットを当てる(別のスレッドで)。結果は行の中に文で出す。当てている間の 2 回目は無視する。</summary>
    internal async Task ApplyPresetAsync(string id)
    {
        if (_applying || _host?.Mixer is not { } mixer || _host.Settings.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } preset)
        {
            return;
        }

        _applying = true;
        string? reason;
        try
        {
            SetStatus(id, Strings.Get("Mixer_PresetApplying"), false);
            reason = await Task.Run(() => mixer.ApplyPreset(preset));
        }
        finally
        {
            _applying = false;
        }

        SetStatus(id, Strings.Get(reason switch { null => "Mixer_PresetApplied", Reasons.NotFound => "Mixer_PresetNotFound", _ => "Mixer_PresetWriteFailed" }), reason is not null);
        Refresh();
    }

    internal void BeginRename(string id)
    {
        if (_host?.Settings.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } preset)
        {
            return;
        }

        _renaming = id;
        RenameBox.Text = preset.Name;
        RenamePanel.Visibility = Visibility.Visible;
        RenameBox.Focus();
        RenameBox.SelectAll();
    }

    /// <summary>名前を変えて閉じる。空の名前は受けず、開いたまま。</summary>
    internal bool CommitRename()
    {
        var name = MixerPresetLimits.Trim(RenameBox.Text.Trim());
        if (_renaming is not { } id || name.Length == 0)
        {
            return false;
        }

        EndRename();
        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Select(p => p.Id == id ? p with { Name = name } : p)] });
        return true;
    }

    private void EndRename()
    {
        _renaming = null;
        RenamePanel.Visibility = Visibility.Collapsed;
    }

    internal void DeletePreset(string id)
    {
        _status.Remove(id);
        if (_renaming == id)
        {
            EndRename();
        }

        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Where(p => p.Id != id)] });
    }

    private void OnSavePreset(object sender, RoutedEventArgs e) => SavePreset();

    private void OnPresetNameChanged(object sender, TextChangedEventArgs e) => UpdateSaveState();

    private void OnPresetNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SavePreset();
            e.Handled = true;
        }
    }

    private void OnApplyPreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            _ = ApplyPresetAsync(id);
        }
    }

    private void OnOverwritePreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            OverwritePreset(id);
        }
    }

    private void OnRenamePreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            BeginRename(id);
        }
    }

    private void OnDeletePreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            DeletePreset(id);
        }
    }

    private void OnRenameOk(object sender, RoutedEventArgs e) => CommitRename();

    private void OnRenameCancel(object sender, RoutedEventArgs e) => EndRename();

    private void OnRenameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitRename();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndRename();
            e.Handled = true;
        }
    }
}
