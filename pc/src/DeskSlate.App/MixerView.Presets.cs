// P4 ミキサーの音量プリセット: 棚の「当てる」「元に戻す」「今の音量を保存」と、札(当てる・今の音量で上書き・名前を変える・消す)。
// 保存・名前・消すは設定(mixerPresets)を書き換えるだけ。当てる・戻すのは MixerService(COM を呼ぶので、MixerView の書く列で)。
// 上書きと消すは、しばらく(UndoFor)札の所で元に戻せる。前の中身はこの画面が持つ。
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>プリセットの札 1 枚。Id で使い回し、変わった所だけを知らせる(押している最中のボタンと、打ちかけの名前が消えない)。</summary>
public sealed class MixerPresetRow(string id) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; } = id;

    public string Name
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(ApplyName));
                Raise(nameof(MoreName));
                Raise(nameof(UndoName));
            }
        }
    } = "";

    public string Device { get; set => Set(ref field, value); } = "";

    public string Apps { get; set => Set(ref field, value); } = "";

    /// <summary>今のプリセット(音量を変えると自動で保存される物。「使用中」の印を出す)。</summary>
    public bool Current { get; set => Set(ref field, value); }

    /// <summary>今の音量で上書きできる(再生デバイスがある)。</summary>
    public bool CanOverwrite { get; set => Set(ref field, value); }

    /// <summary>結果の文(無ければ "")。</summary>
    public string Status { get; set => Set(ref field, value); } = "";

    public bool StatusError { get; set => Set(ref field, value); }

    /// <summary>上書き・消したのを、まだ元に戻せる。</summary>
    public bool CanUndo { get; set => Set(ref field, value); }

    /// <summary>消した(戻せる間だけ、同じ所に残っている)。</summary>
    public bool Deleted { get; set => Set(ref field, value); }

    public bool Renaming { get; set => Set(ref field, value); }

    /// <summary>名前を変えている間の、欄の文字。</summary>
    public string NewName
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanRename));
            }
        }
    } = "";

    public bool CanRename => !string.IsNullOrWhiteSpace(NewName);

    public string ApplyName => Strings.Format("Mixer_ApplyOf", Name);

    public string MoreName => Strings.Format("Mixer_MoreOf", Name);

    public string UndoName => Strings.Format("Mixer_PutBackOf", Name);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public partial class MixerView
{
    /// <summary>_status の Id のうち、棚にだけ出す物(出力先の切り替え・保存した。プリセットの Id とは重ならない)。</summary>
    private const string ShelfStatus = "shelf:";

    private readonly ObservableCollection<MixerPresetRow> _cards = [];
    private readonly List<Kept> _kept = [];
    private (string Id, string Text, bool Error) _status = ("", "", false);
    private bool _applying;

    /// <summary>上書きした・消したのを戻せる間(確かめは短くする)。</summary>
    internal static TimeSpan UndoFor { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>上書きした・消した物の、前の中身。wasCurrent はその時に使用中だったプリセットの Id("" は無し)。</summary>
    private sealed class Kept(string id, MixerPreset old, string wasCurrent, bool deleted, string text)
    {
        public string Id { get; } = id;

        public MixerPreset Old { get; } = old;

        public string WasCurrent { get; } = wasCurrent;

        public bool Deleted { get; } = deleted;

        public string Text { get; set; } = text;

        public bool Error { get; set; }
    }

    private Kept? KeptOf(string id) => _kept.Find(k => k.Id == id);

    private MixerPresetRow? CardOf(string id) => _cards.FirstOrDefault(c => c.Id == id);

    private void RedrawPresets()
    {
        if (_host is not { } host)
        {
            return;
        }

        var presets = host.Settings.MixerPresets;
        var current = Mixer?.Current.CurrentPreset;
        AutoCheck.IsChecked = host.Settings.MixerAutoPreset;
        var focused = Focused;
        var held = (focused as FrameworkElement)?.DataContext as MixerPresetRow;
        var heldAt = held is null ? -1 : _cards.IndexOf(held);

        // 並びは設定の順。消した物は、戻せる間だけ元の所に残す
        List<string> want = [.. presets.Select(p => p.Id)];
        _kept.RemoveAll(k => k.Deleted == want.Contains(k.Id)); // 戻した・よそで消えた
        for (var i = 0; i < _cards.Count; i++)
        {
            if (KeptOf(_cards[i].Id) is { Deleted: true })
            {
                want.Insert(Math.Min(i, want.Count), _cards[i].Id);
            }
        }

        foreach (var gone in _cards.Where(c => !want.Contains(c.Id)).ToList())
        {
            _cards.Remove(gone);
        }

        for (var i = 0; i < want.Count; i++)
        {
            if (CardOf(want[i]) is not { } card)
            {
                _cards.Insert(i, new MixerPresetRow(want[i]));
            }
            else if (_cards[i] != card)
            {
                _cards.Move(_cards.IndexOf(card), i);
            }
        }

        foreach (var card in _cards)
        {
            var kept = KeptOf(card.Id);
            (card.Status, card.StatusError) = kept is not null ? (kept.Text, kept.Error) : _status.Id == card.Id ? (_status.Text, _status.Error) : ("", false);
            card.CanUndo = kept is not null;
            card.Deleted = kept is { Deleted: true };
            if (presets.FirstOrDefault(p => p.Id == card.Id) is { } p)
            {
                card.Name = p.Name;
                card.Device = p.DeviceName.Length > 0 ? p.DeviceName : Strings.Get("Mixer_PresetDeviceUnknown");
                card.Apps = Strings.Format("Mixer_PresetApps", p.Apps.Count);
                card.Current = p.Id == current;
                card.CanOverwrite = _hasDevice;
            }
        }

        PresetNone.Visibility = Show(_cards.Count == 0);
        if (held is not null && !(_cards.Contains(held) && Shown(focused!)))
        {
            // フォーカスのあった所が消えた: 同じ札の押せる物へ。札ごと消えたら隣の札へ
            var next = _cards.Contains(held) ? held : _cards.Count == 0 ? null : _cards[Math.Min(heldAt, _cards.Count - 1)];
            MoveFocus((next is null ? null : PartOf(next, next.Deleted ? "UndoButton" : "MoreButton")) ?? SaveOpenButton);
        }

        RedrawQuick(presets);
        UpdateSaveState();
    }

    /// <summary>札の中の部品(名前は MixerView.xaml の型紙の物)。まだ並べていなければ null。</summary>
    internal UIElement? PartOf(MixerPresetRow card, string name)
    {
        if (PresetList.ItemContainerGenerator.ContainerFromItem(card) is not ContentPresenter p)
        {
            return null;
        }

        p.ApplyTemplate();
        return PresetList.ItemTemplate.FindName(name, p) as UIElement;
    }

    /// <summary>畳まれた所に入っていないか(IsVisible は、窓が無いといつも偽なので使わない)。</summary>
    private bool Shown(Visual v)
    {
        for (DependencyObject? d = v; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
        {
            if (d is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>結果の文を出す(前の文は消える)。上書きの「元に戻す」は、同じ札で次の事をしたら下げる。</summary>
    private void SetStatus(string id, string text, bool error = false)
    {
        _status = (id, text, error);
        _kept.RemoveAll(k => !k.Deleted && k.Id == id);
        RedrawPresets();
        if (text.Length > 0)
        {
            Announce(text);
        }
    }

    // ----- 棚の「プリセットを当てる」: 選んだ物は Id で覚え、名前の変更や並びの変わりでも残す -----

    private string? _quickDrawn;
    private string? _quickId;
    private string? _currentShown;
    private bool _quickSync;

    private static string QuickText(MixerPreset p) => p.DeviceName.Length > 0 ? $"{p.Name} ({p.DeviceName})" : p.Name;

    private void RedrawQuick(IReadOnlyList<MixerPreset> presets)
    {
        QuickPanel.Visibility = Show(presets.Count > 0);
        if (QuickBox.IsDropDownOpen)
        {
            return; // 選んでいる最中
        }

        _quickSync = true; // 項目の入れ替えで出る SelectionChanged を、人の選びと取り違えない
        try
        {
            var drawn = string.Join('\n', presets.Select(p => $"{p.Id}\t{QuickText(p)}"));
            if (drawn != _quickDrawn)
            {
                _quickDrawn = drawn;
                QuickBox.Items.Clear();
                foreach (var p in presets)
                {
                    QuickBox.Items.Add(ItemOf(p.Id, QuickText(p)));
                }
            }

            // 今のプリセットが替わったら(端末やボタンから当てた時も)、選びをそれに合わせる
            var current = Mixer?.Current.CurrentPreset;
            if (current != _currentShown)
            {
                _currentShown = current;
                _quickId = current ?? _quickId;
            }

            // 選んだ物が消えた(または最初)なら、今の既定のデバイスのプリセット(いくつかあれば最初の物)。無ければ空
            if (!presets.Any(p => p.Id == _quickId))
            {
                _quickId = _hasDevice ? presets.FirstOrDefault(p => p.DeviceId == Mixer?.DeviceId)?.Id : null;
            }

            QuickBox.SelectedItem = QuickBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _quickId);
        }
        finally
        {
            _quickSync = false;
        }

        UpdateQuickState();
    }

    /// <summary>「当てる」「元に戻す」の押せる・押せない(当てている間は押せない)と、結果の文(棚の物か、選んだプリセットの物)。</summary>
    private void UpdateQuickState()
    {
        QuickApply.IsEnabled = _quickId is not null && !_applying;
        QuickUndo.Visibility = Show(Mixer?.Current.CanUndo == true);
        QuickUndo.IsEnabled = !_applying;
        QuickBox.ToolTip = (QuickBox.SelectedItem as ComboBoxItem)?.Content;
        var text = _status.Id == ShelfStatus || _status.Id == (_quickId ?? "") ? _status.Text : "";
        QuickStatus.Text = _status.Error ? "" : text;
        QuickError.Text = _status.Error ? text : "";
        QuickError.Visibility = Show(QuickError.Text.Length > 0);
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

    private void OnApplyPreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            _ = ApplyPresetAsync(id);
        }
    }

    /// <summary>プリセットを当てる。結果は札と棚に文で出す。当てている間の 2 回目は無視する。</summary>
    internal async Task ApplyPresetAsync(string id)
    {
        if (_applying || Mixer is not { } mixer || _host?.Settings.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } preset)
        {
            return;
        }

        SetStatus(id, Strings.Get("Mixer_PresetApplying"));
        var reason = await SwitchAsync(() => mixer.ApplyPreset(preset));
        SetStatus(id, Strings.Get(reason switch { null => "Mixer_PresetApplied", Reasons.NotFound => "Mixer_PresetNotFound", _ => "Mixer_PresetWriteFailed" }), reason is not null);
    }

    /// <summary>直前に当てたプリセットの前へ戻す。結果は、戻った後の今のプリセットの物として出す。</summary>
    internal async Task UndoAsync()
    {
        if (_applying || Mixer is not { } mixer)
        {
            return;
        }

        var reason = await SwitchAsync(mixer.Undo);
        SetStatus(_quickId ?? "", Strings.Get(reason switch { null => "Mixer_Undone", Reasons.NotFound => "Mixer_UndoGone", _ => "Mixer_PresetWriteFailed" }), reason is not null);
    }

    /// <summary>当てる・戻すを回し、終わったら描き直す。その間は棚のボタンを押せなくする(押したボタンからフォーカスが外れるので、後で戻す)。</summary>
    private async Task<string?> SwitchAsync(Func<string?> work)
    {
        var pressed = Focused as UIElement;
        _applying = true;
        UpdateQuickState();
        UpdateSaveState();
        try
        {
            return await Switch(work);
        }
        finally
        {
            _applying = false;
            Refresh();
            if (pressed is not null && Focused is null or ScrollViewer || pressed == QuickUndo)
            {
                MoveFocus(pressed is not null && Shown(pressed) ? pressed : QuickBox);
            }
        }
    }

    /// <summary>「再生デバイスが替わったら自動で当てる」(mixerAutoPreset)。押した時に設定へ書く。</summary>
    internal void SetAutoPreset(bool on) => Apply(s => s with { MixerAutoPreset = on });

    private void OnAutoPreset(object sender, RoutedEventArgs e) => SetAutoPreset(AutoCheck.IsChecked == true);

    // ----- 今の音量を保存 -----

    private bool Full => (_host?.Settings.MixerPresets.Count ?? 0) >= MixerPresetLimits.MaxPresets;

    private bool CanSave => _hasDevice && !Full && !Switching && !string.IsNullOrWhiteSpace(PresetNameBox.Text);

    /// <summary>保存のボタンと、保存できない理由の文(デバイスが無い・8 個まで)。</summary>
    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = CanSave;
        SaveNote.Text = !_hasDevice ? Strings.Get("Mixer_PresetNoDevice") : Full ? Strings.Format("Mixer_PresetFull", MixerPresetLimits.MaxPresets) : "";
        SaveNote.Visibility = Show(SaveNote.Text.Length > 0);
    }

    private void OnSaveOpen(object sender, RoutedEventArgs e)
    {
        if (SavePanel.Visibility == Visibility.Visible)
        {
            CloseSave();
            return;
        }

        SavePanel.Visibility = Visibility.Visible;
        MoveFocus(PresetNameBox);
    }

    private void OnSaveClose(object sender, RoutedEventArgs e) => CloseSave();

    private void CloseSave()
    {
        PresetNameBox.Clear();
        SavePanel.Visibility = Visibility.Collapsed;
        MoveFocus(SaveOpenButton);
    }

    /// <summary>今の既定のデバイスと音量に名前を付けて保存する。保存したら true。</summary>
    internal bool SavePreset()
    {
        if (Mixer is not { } mixer || !CanSave)
        {
            return false;
        }

        if (mixer.Capture(PresetNameBox.Text.Trim()) is not { } preset)
        {
            Refresh(); // 読んだ時にはデバイスが無かった(理由の文が出る)
            return false;
        }

        Apply(s => s.MixerPresets.Count >= MixerPresetLimits.MaxPresets ? s : s with { MixerPresets = [.. s.MixerPresets, preset], MixerCurrentPreset = preset.Id });
        mixer.SetCurrent(preset); // 保存した物が今のプリセット(この後の音量の変化はこれに自動で保存される)
        CloseSave();
        SetStatus(ShelfStatus, Strings.Format("Mixer_Saved", preset.Name));
        return true;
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

    /// <summary>名前の欄の Esc: 保存・名前の変更をやめる。</summary>
    private void OnEscape(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        if (e.OriginalSource == PresetNameBox)
        {
            CloseSave();
            e.Handled = true;
        }
        else if (e.OriginalSource is TextBox { DataContext: MixerPresetRow { Renaming: true } })
        {
            EndRename();
            e.Handled = true;
        }
    }

    // ----- 札の「…」: 今の音量で上書き・名前を変える・消す -----

    private void OnPresetMore(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } button)
        {
            MixerDesk.Open(BuildPresetMenu(id), button);
        }
    }

    /// <summary>「…」の中身。窓なしの確かめは、開かずに項目を押す。</summary>
    internal ContextMenu BuildPresetMenu(string id) => MixerDesk.Menu(
        (Glyphs.Save, Strings.Get("Mixer_PresetOverwrite"), CardOf(id) is { CanOverwrite: true } && !Switching, () => OverwritePreset(id)),
        (Glyphs.Rename, Strings.Get("Mixer_PresetRename"), true, () => BeginRename(id)),
        (Glyphs.Delete, Strings.Get("Mixer_PresetDelete"), true, () => DeletePreset(id)));

    /// <summary>プリセットの中身(デバイス・全体・アプリの音量)を今の状態で置き換える。Id と名前は残す。置き換えたら true。</summary>
    internal bool OverwritePreset(string id)
    {
        var before = _host?.Settings;
        if (Mixer is not { } mixer || !_hasDevice || Switching || before?.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } existing)
        {
            return false;
        }

        if (mixer.Capture(existing.Name) is not { } now)
        {
            SetStatus(id, Strings.Get("Mixer_PresetNoDevice"), error: true); // 読んだ時にはデバイスが無かった
            return false;
        }

        var replaced = now with { Id = existing.Id, Name = existing.Name };
        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Select(p => p.Id == id ? replaced : p)], MixerCurrentPreset = id });
        mixer.SetCurrent(replaced);

        // 戻せる間に 2 度上書きしたら、戻すのは最初の中身
        var first = KeptOf(id);
        _ = ExpireAsync(Keep(new Kept(id, first?.Old ?? existing, first?.WasCurrent ?? before.MixerCurrentPreset, deleted: false, Strings.Get("Mixer_PresetOverwritten"))));
        return true;
    }

    internal void DeletePreset(string id)
    {
        if (_host?.Settings is not { } before || before.MixerPresets.FirstOrDefault(p => p.Id == id) is not { } existing)
        {
            return;
        }

        if (CardOf(id) is { Renaming: true })
        {
            EndRename();
        }

        var kept = Keep(new Kept(id, existing, before.MixerCurrentPreset, deleted: true, Strings.Format("Mixer_Deleted", existing.Name))); // 先に覚える(消した札が元の所に残る)
        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Where(p => p.Id != id)] });
        _ = ExpireAsync(kept);
    }

    private Kept Keep(Kept kept)
    {
        _kept.RemoveAll(k => k.Id == kept.Id);
        _kept.Add(kept);
        return kept;
    }

    /// <summary>札に文と「元に戻す」を出し、UndoFor がたったら前の中身を捨てて下げる。</summary>
    private async Task ExpireAsync(Kept kept)
    {
        RedrawPresets();
        Announce(kept.Text);
        await Task.Delay(UndoFor);
        if (_kept.Remove(kept))
        {
            RedrawPresets();
        }
    }

    private void OnPresetUndo(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            RestorePreset(id);
        }
    }

    /// <summary>上書きした・消したのを元に戻す(名前は今の物、並びは元の所)。戻したら true。</summary>
    internal bool RestorePreset(string id)
    {
        if (_host is not { } host || Mixer is not { } mixer || KeptOf(id) is not { } kept)
        {
            return false;
        }

        if (kept.Deleted)
        {
            if (Full) // 待つ間に、空いた所へ新しく保存した
            {
                kept.Text = Strings.Format("Mixer_PresetFull", MixerPresetLimits.MaxPresets);
                kept.Error = true;
                RedrawPresets();
                Announce(kept.Text);
                return false;
            }

            var at = _cards.TakeWhile(c => c.Id != id).Count(c => !c.Deleted);
            Apply(s => s with { MixerPresets = [.. s.MixerPresets.Take(at), kept.Old, .. s.MixerPresets.Skip(at)] });
            if (kept.WasCurrent == id && host.Settings.MixerCurrentPreset.Length == 0)
            {
                mixer.SetCurrent(kept.Old);
            }
        }
        else
        {
            // 今のプリセットのままだと、Core が今の音量をまたここへ書き戻す。先に、上書きの前に使用中だった物へ(無かったなら無しへ)
            var s = host.Settings;
            if (s.MixerCurrentPreset == id)
            {
                mixer.SetCurrent(kept.WasCurrent == id ? kept.Old : s.MixerPresets.FirstOrDefault(p => p.Id == kept.WasCurrent) ?? new MixerPreset());
            }

            Apply(st => st with { MixerPresets = [.. st.MixerPresets.Select(p => p.Id == id ? kept.Old with { Name = p.Name } : p)] });
        }

        SetStatus(id, Strings.Get("Mixer_PutBack"));
        return true;
    }

    // ----- 名前を変える(札の中で) -----

    internal void BeginRename(string id)
    {
        if (CardOf(id) is not { Deleted: false } card)
        {
            return;
        }

        EndRename();
        card.NewName = card.Name;
        card.Renaming = true;
        if (PartOf(card, "RenameBox") is TextBox box)
        {
            MoveFocus(box);
            box.SelectAll();
        }
    }

    /// <summary>名前を変えて閉じる。空の名前は受けず、開いたまま。</summary>
    internal bool CommitRename()
    {
        if (_cards.FirstOrDefault(c => c.Renaming) is not { CanRename: true } card)
        {
            return false;
        }

        var name = MixerPresetLimits.Trim(card.NewName.Trim());
        EndRename();
        Apply(s => s with { MixerPresets = [.. s.MixerPresets.Select(p => p.Id == card.Id ? p with { Name = name } : p)] });
        return true;
    }

    /// <summary>名前の欄を閉じ、フォーカスを「…」へ戻す。</summary>
    private void EndRename()
    {
        if (_cards.FirstOrDefault(c => c.Renaming) is { } card)
        {
            card.Renaming = false;
            if (PartOf(card, "MoreButton") is { } more)
            {
                MoveFocus(more);
            }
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
    }

    /// <summary>札の幅: 1 枚 236 より狭くならない枚数で、横いっぱいに等分する。</summary>
    private void OnCardsSized(object sender, SizeChangedEventArgs e)
    {
        var width = PresetList.ActualWidth;
        PresetList.Tag = Math.Floor(width / Math.Max(1, Math.Floor(width / 236)));
    }
}
