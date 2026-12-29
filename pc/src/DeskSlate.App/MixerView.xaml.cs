// P4 ミキサーの操作卓(FR-13〜FR-15): MixerService の状態を卓に出し、動かした音量・消音・出力先を書く。アプリの並びは Core が決めた順のまま。
// 音の口(COM)は別のスレッドから呼び、書くのは押した順に 1 つずつ。読み直し(mixerPollMs)と音の高さ(80 ms)は、画面が見えている間だけ。
// Smoke と --shots は ShowRows に作り物の行を渡して写す(本物の音のセッションに触らない)。音量プリセットは MixerView.Presets.cs。
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>「隠しているアプリ」の 1 行。</summary>
public sealed class MixerHiddenRow(string key, string name)
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    public string UnhideName => Strings.Format("Mixer_UnhideOf", Name);
}

public partial class MixerView : UserControl
{
    private readonly DispatcherTimer _poll = new();
    private readonly DispatcherTimer _fall = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Dictionary<string, MixerStrip> _strips = new(StringComparer.Ordinal); // Key → チャンネル(並びが変わっても使い回す)
    private readonly Dictionary<string, ImageSource?> _arts = new(StringComparer.Ordinal); // 絵の印 → 絵
    private readonly MeterBoard _board = new();
    private AppHost? _host;
    private Window? _window;
    private IReadOnlyList<MixerAppRow> _rows = [];
    private bool _hasDevice;
    private bool _known; // 1 回は読んだ(読む前に「再生デバイスがありません」と出さない)
    private bool _reading;
    private bool _metering;
    private string? _hiddenDrawn;

    public MixerView()
    {
        InitializeComponent();
        MasterSlot.Child = Master;
        MicSlot.Child = Mic;
        Master.Write += Write;
        Mic.Write += Write;
        PresetList.ItemsSource = _cards;
        PresetList.Tag = double.NaN;
        _poll.Tick += (_, _) => _ = ReadAsync();
        _fall.Tick += (_, _) => StepMeters(Environment.TickCount64);
        IsVisibleChanged += (_, _) => Watch();
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnEscape), handledEventsToo: true); // Esc は窓が先に受ける(欄を離れるだけ)。欄のやめる・閉じるはここで
    }

    /// <summary>全体(左に止める)。</summary>
    internal MixerStrip Master { get; } = new(StripKind.Master, MixerService.MasterKey);

    /// <summary>マイク(右に止める)。</summary>
    internal MixerStrip Mic { get; } = new(StripKind.Mic, MixerService.MicKey);

    /// <summary>間のアプリ(並んでいる順)。</summary>
    internal IEnumerable<MixerStrip> Strips => Apps.Children.Cast<MixerStrip>();

    private MixerService? Mixer => _host?.Mixer;

    internal void Attach(AppHost host)
    {
        _host = host;
        Refresh();
        Watch();
    }

    // ----- 見えている間だけ、読み直しと音の高さを回す -----

    /// <summary>最小化しても IsVisible は真のままなので、見えている間は窓の知らせも聞く。</summary>
    private void Watch()
    {
        if (_window is not null)
        {
            _window.StateChanged -= OnWindowState;
        }

        _window = IsVisible ? Window.GetWindow(this) : null;
        if (_window is not null)
        {
            _window.StateChanged += OnWindowState;
        }

        SetLive(IsVisible && _window?.WindowState != WindowState.Minimized);
    }

    private void OnWindowState(object? sender, EventArgs e) => SetLive(IsVisible && _window?.WindowState != WindowState.Minimized);

    /// <summary>見えていて、読み直しと音の高さを回している。</summary>
    internal bool Live { get; private set; }

    /// <summary>画面が見え始めた・見えなくなった(窓なしの確かめは直に呼ぶ)。</summary>
    internal void SetLive(bool live)
    {
        if (live == Live || _host is not { } host)
        {
            return;
        }

        Live = live;
        if (live)
        {
            _poll.Interval = TimeSpan.FromMilliseconds(host.Settings.MixerPollMs);
            _poll.Start();
            Refresh(); // 離れている間に変わった設定の分。音の方は読めてから
            _ = ReadAsync();
            _ = MeterAsync();
        }
        else
        {
            _poll.Stop();
            PushPeaks(null, smooth: false); // 戻って来た時に、前の高さから始めない
        }
    }

    /// <summary>別のスレッドで読み直してから描く。前の読みが長引いていれば飛ばす。</summary>
    private async Task ReadAsync()
    {
        if (_reading || _host is not { } host)
        {
            return;
        }

        _reading = true;
        try
        {
            await Task.Run(host.RefreshMixer);
        }
        finally
        {
            _reading = false;
        }

        _known = true;
        Refresh();
    }

    /// <summary>音の高さを読み続ける。画面を離れたら口を閉じる(端末が読んでいれば、そちらがまた開く)。</summary>
    private async Task MeterAsync()
    {
        if (_metering || Mixer is not { } mixer)
        {
            return; // 離れてすぐ戻った時は、前の回しがそのまま続く
        }

        _metering = true;
        try
        {
            while (Live)
            {
                var peaks = await Task.Run(mixer.ReadPeaks);
                if (Live)
                {
                    PushPeaks(peaks, Motion.Enabled);
                }

                await Task.Delay(Motion.Enabled ? 80 : 250);
            }
        }
        finally
        {
            _metering = false;
            await Task.Run(mixer.CloseMeter);
        }
    }

    /// <summary>読めたピークを柱へ(null は底)。smooth なら下がりをゆっくり見せ、偽(Windows の設定で動きを切っている)なら届いた高さをそのまま。</summary>
    internal void PushPeaks(IReadOnlyDictionary<string, float>? peaks, bool smooth)
    {
        _board.Push(Strips.Prepend(Master).ToDictionary(s => s.Key, s => Meter.Height(peaks?.GetValueOrDefault(s.Key) ?? 0, s.Muted ? 0 : s.Volume)));
        if (smooth)
        {
            StepMeters(Environment.TickCount64);
        }
        else
        {
            _board.Snap();
            _fall.Stop();
            ShowLevels();
        }
    }

    /// <summary>柱を今の時刻まで進める。全部が着いたら、次に届くまで描き直さない。</summary>
    internal void StepMeters(long now)
    {
        _board.Advance(now);
        ShowLevels();
        _fall.IsEnabled = !_board.Still;
    }

    /// <summary>柱が下がっている途中(描き直しの時計が動いている)。</summary>
    internal bool Falling => _fall.IsEnabled;

    private void ShowLevels()
    {
        foreach (var s in Strips.Prepend(Master))
        {
            s.Level(_board.Shown(s.Key));
        }
    }

    // ----- 描く -----

    /// <summary>部品の今の状態で描き直す。出ていない間は描かない(出る時に描く)。切り替えの間も読まない(Core が鍵を持っていて画面が止まる。終わったらまた来る)。</summary>
    internal void Refresh()
    {
        if (Visibility != Visibility.Visible || Switching)
        {
            return;
        }

        if (Mixer is { } mixer)
        {
            _rows = mixer.AllRows;
            _hasDevice = mixer.HasDevice;
            _known |= _hasDevice;
        }

        Redraw();
    }

    /// <summary>行を渡して描く(確かめは作り物の行を渡す)。</summary>
    internal void ShowRows(IReadOnlyList<MixerAppRow> rows, bool hasDevice)
    {
        _rows = rows;
        _hasDevice = hasDevice;
        _known = true;
        Redraw();
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private void Redraw()
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        var state = Mixer?.Current;
        FeatureOff.Visibility = Show(!s.Features.Mixer);
        DrawLean();
        DrawOutputs(state);

        MasterSlot.Visibility = Show(_hasDevice);
        if (_hasDevice && state is not null)
        {
            Master.Show(new MixerAppRow(MixerService.MasterKey, Strings.Get("Mixer_Master"), state.Master.Volume, state.Master.Muted, true, false, false), present: true, state.Device ?? "");
        }

        MicSlot.Visibility = Show(state?.Mic is not null);
        if (state?.Mic is { } mic)
        {
            Mic.Show(new MixerAppRow(MixerService.MicKey, Strings.Get("Mixer_Mic"), 0, mic.Muted, true, false, false), present: true, "");
        }

        var apps = _hasDevice ? Arrange(_rows, s.MixerPinned, s.MixerHidden) : [];
        DrawApps(apps);
        Rail.Visibility = _hasDevice ? Visibility.Visible : Visibility.Hidden; // 高さは残す(デバイスが替わる間に、下の札が跳ねない)
        NoDevicePanel.Visibility = Show(_known && !_hasDevice);
        EmptyPanel.Visibility = Show(_hasDevice && apps.Count == 0);
        LimitText.Text = Strings.Format("Mixer_Limit", MixerService.MaxRows);
        LimitText.Visibility = Show(apps.Count(a => a.Present) > MixerService.MaxRows);

        DrawHidden(s.MixerHidden);
        RedrawPresets();
    }

    /// <summary>
    /// 卓に出すアプリ: 隠した物を除き、固定した物を mixerPinned の順で先に、ほかは Core が決めた並びのまま(端末と同じ)。
    /// 固定したのに今セッションの無い exe も Present = 偽 で出す(固定を外せるように)。
    /// </summary>
    internal static List<(MixerAppRow Row, bool Present)> Arrange(IReadOnlyList<MixerAppRow> rows, IReadOnlyList<string> pinned, IReadOnlyList<string> hidden)
    {
        var shown = rows.Where(r => !Has(hidden, r.Key)).ToList();
        var first = pinned.Where(p => !Has(hidden, p)).Select(p => p.ToLowerInvariant()).Distinct().Select(p => shown.Find(r => Same(r.Key, p)) is { } r
            ? (r with { Pinned = true }, true)
            : (new MixerAppRow(p, NameOf(p, rows), 0, false, false, true, false), false));
        return [.. first, .. shown.Where(r => !Has(pinned, r.Key)).Select(r => (r with { Pinned = false }, true))];
    }

    private void DrawApps(List<(MixerAppRow Row, bool Present)> apps)
    {
        List<string> want = [.. apps.Select(a => a.Row.Key)];
        if (Strips.Any(s => s.Busy))
        {
            // 触れている間は、並べ替えず外しもしない(指の下のつまみが別のアプリの物に替わる)。増えた物は後ろへ。離した後の読み直しで直る
            want = [.. Strips.Select(s => s.Key).Union(want)];
        }

        foreach (var key in want.Where(k => !_strips.ContainsKey(k)))
        {
            _strips[key] = NewStrip(key);
        }

        foreach (var (row, present) in apps)
        {
            _strips[row.Key].Show(row, present, row.Key == MixerService.SystemKey ? Strings.Get("Mixer_SystemSub") : row.Key, ArtOf(row.Art));
        }

        Place([.. want.Select(k => _strips[k])]);
    }

    private MixerStrip NewStrip(string key)
    {
        var strip = new MixerStrip(StripKind.App, key) { Margin = new Thickness(0, 0, 8, 0) };
        strip.Write += Write;
        strip.PinChanged += on => SetPinned(key, on);
        strip.HideChosen += () => SetHidden(key, true);
        return strip;
    }

    /// <summary>卓の並びを want にする。フォーカスのあるチャンネルは木から外さない(外すと、どこを触っていたか分からなくなる)。それが消えた時は隣へ。</summary>
    private void Place(List<MixerStrip> want)
    {
        List<MixerStrip> now = [.. Strips];
        if (now.SequenceEqual(want))
        {
            return;
        }

        var held = Focused is { } focused ? now.Find(s => s.IsAncestorOf(focused)) : null;
        var kept = held is not null && want.Contains(held) ? held : null;
        now.Where(s => s != kept).ToList().ForEach(Apps.Children.Remove);
        for (var i = 0; i < want.Count; i++)
        {
            if (want[i] != kept)
            {
                Apps.Children.Insert(i, want[i]);
            }
        }

        foreach (var gone in now.Except(want))
        {
            _strips.Remove(gone.Key);
        }

        if (held is not null && kept is null)
        {
            MoveFocus((want.Count == 0 ? Master : want[Math.Min(now.IndexOf(held), want.Count - 1)]).FirstStop);
        }
    }

    private ImageSource? ArtOf(string? mark)
    {
        if (mark is null)
        {
            return null;
        }

        if (!_arts.TryGetValue(mark, out var art))
        {
            _arts[mark] = art = MixerDesk.Decode(Mixer?.ArtPng(mark));
        }

        return art;
    }

    private void DrawHidden(IReadOnlyList<string> hidden)
    {
        var rows = hidden.Select(k => new MixerHiddenRow(k, NameOf(k, _rows))).ToList();
        var drawn = string.Join('\n', rows.Select(r => $"{r.Key}\t{r.Name}"));
        if (drawn != _hiddenDrawn) // 同じなら触らない(押している最中の「戻す」が木から外れる)
        {
            _hiddenDrawn = drawn;
            HiddenList.ItemsSource = rows;
            HiddenNone.Visibility = Show(rows.Count == 0);
        }
    }

    /// <summary>行の表示名。今の行にあればその名前、システム音は決まった文言、ほかは exe 名から拡張子を除いた物。</summary>
    internal static string NameOf(string key, IReadOnlyList<MixerAppRow> rows) =>
        rows.FirstOrDefault(r => Same(r.Key, key))?.Name
        ?? (key == MixerService.SystemKey ? Strings.Get("Mixer_SystemSounds") : Path.GetFileNameWithoutExtension(key));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Has(IReadOnlyList<string> list, string key) => list.Any(x => Same(x, key));

    // ----- 動かす: 音の口へ書くのは 1 本の列で(押した順に届き、前の値が後の値に勝たない) -----

    private Task _writes = Task.CompletedTask;
    private ConcurrentDictionary<string, MixerSetMsg> _newest = new(); // Key → 最後に動かした音量(切り替えるたびに新しくする)

    private Task<T> Queue<T>(Func<T> work)
    {
        var next = _writes.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        _writes = next;
        return next;
    }

    /// <summary>出力先を切り替える・プリセットを当てる・戻す。前に動かした音量は、この後で同じ物を動かしても飛ばさない(前の出力先に入らなくなる)。</summary>
    private Task<string?> Switch(Func<string?> work)
    {
        _newest = new();
        return Queue(work);
    }

    /// <summary>チャンネルで動かした音量・消音を書く。音の口が遅くて溜まった間の音量は飛ばす(離した後に、音量が遅れて動き続けない)。</summary>
    private void Write(MixerSetMsg set)
    {
        if (Mixer is not { } mixer)
        {
            return;
        }

        var newest = _newest;
        if (set.Volume is not null)
        {
            newest[set.Key] = set;
        }

        _ = Queue(() =>
        {
            if (set.Volume is null || ReferenceEquals(newest[set.Key], set))
            {
                mixer.Apply(set);
            }

            return true;
        });
    }

    // 出力先: 選びは Current.Output に合わせる。読み直しで合わせた時の SelectionChanged は _outputSync で見分け、切り替えを走らせない
    private string? _outputsDrawn;
    private bool _outputSync;
    private int _switching;

    /// <summary>出力先の切り替えか、プリセットを当てている・戻している途中(Core が鍵を持って音の口を待っている。この間に読むと画面が止まる)。</summary>
    private bool Switching => _switching > 0 || _applying;

    private void DrawOutputs(MixerStateMsg? state)
    {
        var outputs = _hasDevice ? state?.Outputs ?? [] : [];
        OutputPanel.Visibility = Show(outputs.Count > 0);
        if (OutputBox.IsDropDownOpen || _switching > 0)
        {
            return; // 選んでいる最中・切り替えている最中
        }

        _outputSync = true;
        try
        {
            var drawn = string.Join('\n', outputs.Select(o => $"{o.Id}\t{o.Name}"));
            if (drawn != _outputsDrawn)
            {
                _outputsDrawn = drawn;
                OutputBox.Items.Clear();
                foreach (var o in outputs)
                {
                    OutputBox.Items.Add(ItemOf(o.Id, o.Name));
                }
            }

            OutputBox.SelectedItem = OutputBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == state?.Output);
            OutputBox.ToolTip = (OutputBox.SelectedItem as ComboBoxItem)?.Content;
        }
        finally
        {
            _outputSync = false;
        }
    }

    /// <summary>選びの項目。中身は文字のまま(部品にすると、閉じた欄には部品の写しが出て、一度も開いていない間は空に見える)。</summary>
    private ComboBoxItem ItemOf(string id, string text) => new() { Tag = id, Content = text, ContentTemplate = (DataTemplate)Resources["OneLine"] };

    private void OnOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_outputSync && OutputBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            _ = SetOutputAsync(id);
        }
    }

    /// <summary>出力先を切り替える。できなければ理由を棚の下に出し、選びは本当の出力先へ戻る。続けて選んだら、最後の物の結果だけを見せる。</summary>
    internal async Task SetOutputAsync(string id)
    {
        if (Mixer is not { } mixer)
        {
            return;
        }

        _switching++;
        UpdateSaveState();
        string? reason;
        try
        {
            reason = await Switch(() => mixer.SetOutput(id));
        }
        finally
        {
            _switching--;
        }

        if (_switching == 0)
        {
            Refresh();
            SetStatus(ShelfStatus, reason switch { null => "", Reasons.NotFound => Strings.Get("Mixer_PresetNotFound"), _ => Strings.Get("Mixer_PresetWriteFailed") }, reason is not null);
        }
    }

    /// <summary>声とゲームの音のつまみで寄せている間の帯。中のボタンにフォーカスがあるまま消える時は、卓の最初へ移す。</summary>
    private void DrawLean()
    {
        if (Strips.Prepend(Master).Any(s => s.Busy))
        {
            return; // つまみを引いている間は出し入れしない(下の卓がずれて、音量が跳ぶ)。離した後の読み直しで直る
        }

        var (on, held) = (Mixer?.Leaning == true, Focused == LeanCenter);
        LeanBar.Visibility = Show(on);
        if (held && !on)
        {
            MoveFocus(Master.FirstStop);
        }
    }

    private void OnLeanCenter(object sender, RoutedEventArgs e) => _ = CenterAsync();

    /// <summary>つまみを真ん中に戻す(元の音量に戻る)。</summary>
    internal async Task CenterAsync()
    {
        if (Mixer is not { } mixer)
        {
            return;
        }

        await Queue(() =>
        {
            mixer.Center();
            return true;
        });
        Refresh();
        Announce(Strings.Get("Mixer_Centered"));
    }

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
            _ = host.ApplySettingsAsync(change);
            Redraw();
        }
    }

    private void OnUnhide(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MixerHiddenRow row })
        {
            var at = HiddenList.Items.IndexOf(row);
            SetHidden(row.Key, false);
            HiddenList.UpdateLayout();

            // 押したボタンは消える: 次の「戻す」へ。最後の 1 つなら、卓に戻ったチャンネルへ
            if (HiddenList.Items.Count > 0 && HiddenList.ItemContainerGenerator.ContainerFromIndex(Math.Min(at, HiddenList.Items.Count - 1)) is ContentPresenter next)
            {
                next.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
            else if (_strips.TryGetValue(row.Key, out var strip))
            {
                MoveFocus(strip.FirstStop);
            }
        }
    }

    // ----- 棚の形・車輪・フォーカス -----

    /// <summary>棚: 幅があれば 1 段、狭ければプリセットの組を 2 段目へ。</summary>
    private void OnBodySized(object sender, SizeChangedEventArgs e)
    {
        var wide = Body.ActualWidth >= 700;
        OutputPanel.Width = wide ? 206 : double.NaN;
        Grid.SetColumnSpan(OutputPanel, wide ? 1 : 2);
        Grid.SetRow(QuickPanel, wide ? 0 : 1);
        Grid.SetColumn(QuickPanel, wide ? 1 : 0);
        Grid.SetColumnSpan(QuickPanel, wide ? 1 : 3);
        QuickPanel.Margin = wide ? new Thickness(0, 0, 14, 0) : new Thickness(0, 10, 0, 0);
    }

    /// <summary>卓の上の車輪は、ページの巻きへ回す(音量は動かさない)。Shift を押していれば卓を横へ。</summary>
    private void OnRailWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            Rail.ScrollToHorizontalOffset(Rail.HorizontalOffset - e.Delta);
        }
        else
        {
            (VisualTreeHelper.GetParent(Rail) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = Rail });
        }
    }

    /// <summary>この画面の中で、フォーカスのある部品。</summary>
    private Visual? Focused => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is Visual v && IsAncestorOf(v) ? v : null;

    private void MoveFocus(UIElement to)
    {
        // ほかのアプリを使っている間は触らない(音のアプリが閉じただけで、こちらの窓が動いて見える)
        if (Window.GetWindow(this) is not { IsActive: false } && !to.Focus())
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(to), to);
        }
    }

    /// <summary>結果の文を読み上げソフトに伝える(押した所から離れた所に出るため)。</summary>
    private void Announce(string text) =>
        UIElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, text, "mixer");
}
