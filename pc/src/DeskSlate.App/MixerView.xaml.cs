// P4 ミキサー(画面設計書 §3.4・FR-13〜FR-15): MixerService.AllRows を、隠した物を除いて 固定の並び → 音を出している → 名前順 に並べて出す(端末と同じ順)。
// 「先頭に固定」「隠す」「戻す」は mixerPinned・mixerHidden を書き換えるだけ(音量はここでは変えない)。出ている間は mixerPollMs ごとに描き直す。
// Smoke と --shots は ShowRows に作り物の行を渡して写す(本物の音のセッションに触らない)。
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>P4 の 1 行(画面に出す形)。Present = 今その exe の音のセッションがある(固定しただけの物は偽)。Meter は音量の灯 12 個。</summary>
public sealed record MixerViewRow(string Key, string Name, string Sub, string VolumeText, IReadOnlyList<bool> Meter, bool Muted, bool Active, bool Pinned, bool Present);

/// <summary>「隠しているアプリ」の 1 行。</summary>
public sealed record MixerHiddenRow(string Key, string Name);

public partial class MixerView : UserControl
{
    internal const int MeterSegments = 12;

    private readonly DispatcherTimer _poll = new();
    private AppHost? _host;
    private IReadOnlyList<MixerAppRow> _rows = [];
    private bool _hasDevice;
    private (IReadOnlyList<MixerAppRow> Rows, bool Device, string Pinned, string Hidden, bool On)? _drawn;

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
}
