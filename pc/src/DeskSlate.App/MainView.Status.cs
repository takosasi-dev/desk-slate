// 状態の画面(P2)の上の段: 接続の札(応答の速さ・つないでからの時間・待機中の次の 1 歩)、最近の操作(端末から来た操作の結果と、通らなかった理由)、2 列の並べ方。
// 1 秒ごと(札)と 200 ms ごと(記録)の描き直しは、部品を作り直さずに字だけを書き換える(押している最中のボタンと選んだ行が木から外れないように)。
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>最近の操作の 1 行。</summary>
/// <remarks>record にしない(中身の同じ行が UI オートメーションで 1 行にまとまる)。まとめられた時は、同じ行の時刻と回数だけを書き換える。</remarks>
public sealed class RecentRow : INotifyPropertyChanged
{
    private string _times = "";

    internal RecentRow(RecentOp op)
    {
        var kind = RecentText.Kind(op.Kind);
        (Id, Lamp, Glyph) = (op.Id, RecentText.Lamp(op), RecentText.Glyph(op.Kind));
        (Title, Kind) = op.Name is { } name ? (name, kind) : (kind, "");
        (Why, Hint) = (RecentText.Why(op), RecentText.Hint(op));
        Update(op);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal long Id { get; }

    public string Time { get; private set; } = "";

    /// <summary>灯の形: ok = 点いた丸、fail = 三角、cut = 消えた輪、link = 青い丸、stop = 赤い四角(接続の札の灯と同じ分け方)。</summary>
    public string Lamp { get; }

    public string Glyph { get; }

    /// <summary>ボタンのラベルなどの名前。無ければ種類の文。</summary>
    public string Title { get; }

    /// <summary>種類の文(名前のある時だけ。横に薄く)。</summary>
    public string Kind { get; }

    /// <summary>「×3」。1 回なら空。</summary>
    public string Count { get; private set; } = "";

    /// <summary>通らなかった理由。通った物は空。</summary>
    public string Why { get; }

    /// <summary>理由のある時の、直し方の短い案内(無ければ空)。</summary>
    public string Hint { get; }

    /// <summary>読み上げの名前。</summary>
    public string Spoken => string.Join(" ", new[] { Time, Title, Kind, Why.Length > 0 ? Why : Strings.Get("Result_ok"), Hint, _times }.Where(s => s.Length > 0));

    /// <summary>まとめられた(種類・名前・結果は同じ)。</summary>
    internal void Update(RecentOp op)
    {
        Time = op.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Count = op.Count > 1 ? "×" + op.Count.ToString(CultureInfo.InvariantCulture) : "";
        _times = op.Count > 1 ? Strings.Format("Recent_Times", op.Count) : "";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("")); // 全部
    }

    public override string ToString() => Spoken;
}

/// <summary>最近の操作の種類・結果を、画面の文と記号にする。失敗の言い方は端末の画面と同じ(端末で見た文を、この一覧で探せるように)。</summary>
internal static class RecentText
{
    /// <summary>種類の文: Recent_(種類)。ボタンは動作の種類の名前(Kind_open など)。</summary>
    internal static string Kind(string kind) => Strings.TryGet("Recent_" + kind) ?? Strings.Get("Kind_" + ButtonOp(kind));

    /// <summary>理由の文。通った物は空。</summary>
    internal static string Why(RecentOp op)
    {
        if (op.Result == RecentOps.Ok)
        {
            return "";
        }

        var reason = op.Result is Reasons.NotJpeg or Reasons.HashMismatch ? Reasons.WriteFailed : op.Result; // 写真は端末でも同じ文
        return string.Format(Strings.Culture, Pick("Recent_Why_", reason, op.Kind) ?? Strings.TryGet("Result_" + reason) ?? Strings.Get("Result_Other"),
            reason == Reasons.ExitCode ? op.ExitCode : reason);
    }

    /// <summary>直し方の短い案内。無ければ空。ボタンの失敗は、ほかに無ければ「パネル」を見る案内にする(write_failed は再生デバイスの側の失敗なので、付けない)。</summary>
    internal static string Hint(RecentOp op) => op.Result == RecentOps.Ok ? ""
        : Pick("Recent_Hint_", op.Result, op.Kind) ?? (ButtonOp(op.Kind) is null || op.Result == Reasons.WriteFailed ? "" : Strings.Get("Recent_Hint_button"));

    internal static string Lamp(RecentOp op) => op.Kind switch
    {
        RecentKinds.Disconnected => "cut",
        RecentKinds.ConnectedUsb or RecentKinds.ConnectedLan => "link",
        RecentKinds.PanicOn => "stop",
        _ => op.Result == RecentOps.Ok ? "ok" : "fail",
    };

    internal static string Glyph(string kind) => kind switch
    {
        RecentKinds.ConnectedUsb => Glyphs.Usb,
        RecentKinds.ConnectedLan => Glyphs.Lan,
        RecentKinds.Disconnected => Glyphs.Device,
        RecentKinds.PanicOn or RecentKinds.PanicOff => Glyphs.Shield, // Stop の四角は、行の中では豆腐に見える
        RecentKinds.MasterMute or RecentKinds.Mute => Glyphs.Mute,
        RecentKinds.MasterVolume or RecentKinds.MasterUnmute or RecentKinds.Volume or RecentKinds.Unmute => Glyphs.Volume,
        RecentKinds.MicMute => Glyphs.PanelIcons["micOff"],
        RecentKinds.MicUnmute => Glyphs.PanelIcons["mic"],
        RecentKinds.Preset => Glyphs.Mixer,
        RecentKinds.PresetUndo => Glyphs.Undo,
        RecentKinds.PresetSave => Glyphs.Save,
        RecentKinds.Output => Glyphs.Switch,
        RecentKinds.Scan => Glyphs.Scan,
        RecentKinds.Photo => Glyphs.Camera,
        RecentKinds.Media => Glyphs.Media,
        RecentKinds.Text or RecentKinds.ClipboardSet or RecentKinds.ClipboardGet => Glyphs.Text,
        _ => ButtonOp(kind) switch
        {
            "open" => Glyphs.Open,
            "keys" => Glyphs.Keyboard,
            "script" => Glyphs.Script,
            "text" => Glyphs.Text,
            "toggle" => Glyphs.Toggle,
            "multi" => Glyphs.Layers,
            "page" => Glyphs.Page,
            "audio" => Glyphs.Volume,
            "power" => Glyphs.Power,
            "media" => Glyphs.Media,
            "sound" => Glyphs.Sound,
            "timer" => Glyphs.Timer,
            "close" => Glyphs.Close,
            "obs" => Glyphs.Record,
            _ => Glyphs.Panel, // DeskSlate の操作と、知らないボタン
        },
    };

    /// <summary>ボタンなら動作の種類(open・keys …)、ほかは null。</summary>
    private static string? ButtonOp(string kind) =>
        kind.StartsWith(RecentKinds.Button, StringComparison.Ordinal) ? kind[RecentKinds.Button.Length..] : null;

    // 種類だけの文 → 似た種類でまとめた文 → 理由だけの文、の順に探す
    private static string? Pick(string head, string reason, string kind) =>
        Strings.TryGet($"{head}{reason}_{kind}") ?? Strings.TryGet($"{head}{reason}_{GroupOf(kind)}") ?? Strings.TryGet(head + reason);

    private static string GroupOf(string kind) => kind switch
    {
        RecentKinds.Text or RecentKinds.ClipboardSet or RecentKinds.Scan => "typed",
        RecentKinds.Preset or RecentKinds.PresetUndo or RecentKinds.Output => "device",
        RecentKinds.MicMute or RecentKinds.MicUnmute => "mic",
        RecentKinds.Volume or RecentKinds.Mute or RecentKinds.Unmute => "app",
        _ => ButtonOp(kind) is null ? "other" : "button",
    };
}

/// <summary>
/// 状態の画面の上の段の並べ方: 幅 760(縦に流れる棒の 10 が出ている時は 750)以上なら 2 列(左 3 : 右 2。どちらかは Grid.Column)、未満なら書いた順に 1 列。
/// 左の最後の子(最近の操作)は中で流れる物なので、高さを決めて測る: 2 列なら右の下端まで、1 列なら 10 行ほど。
/// </summary>
public sealed class StatusColumns : System.Windows.Controls.Panel
{
    internal const double SplitAt = 750, Gap = 24, ListHeight = 372; // 既定の窓(中身 1024)では 768 か 758 になる

    private UIElement? _list;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (two, left, right) = Split(availableSize.Width);
        _list = InternalChildren.Cast<UIElement>().LastOrDefault(c => Grid.GetColumn(c) == 0);
        double leftHeight = 0, rightHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child == _list)
            {
                continue;
            }

            var onRight = Grid.GetColumn(child) == 1;
            child.Measure(new Size(onRight ? right : left, double.PositiveInfinity));
            if (two && onRight)
            {
                rightHeight += child.DesiredSize.Height;
            }
            else
            {
                leftHeight += child.DesiredSize.Height;
            }
        }

        _list?.Measure(new Size(left, two ? Math.Max(rightHeight - leftHeight, ListHeight) : ListHeight));
        return new Size(two ? left + Gap + right : left, Math.Max(leftHeight + (_list?.DesiredSize.Height ?? 0), rightHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (two, left, right) = Split(finalSize.Width);
        double leftTop = 0, rightTop = 0;
        foreach (UIElement child in InternalChildren)
        {
            var height = child.DesiredSize.Height;
            if (two && Grid.GetColumn(child) == 1)
            {
                child.Arrange(new Rect(left + Gap, rightTop, right, height));
                rightTop += height;
            }
            else
            {
                child.Arrange(new Rect(0, leftTop, left, two && child == _list ? Math.Max(height, finalSize.Height - leftTop) : height));
                leftTop += height;
            }
        }

        return finalSize;
    }

    private static (bool Two, double Left, double Right) Split(double width)
    {
        if (width < SplitAt || double.IsInfinity(width))
        {
            width = Math.Min(width, SplitAt);
            return (false, width, width);
        }

        var left = Math.Floor((width - Gap) * 0.6);
        return (true, left, width - Gap - left);
    }
}

public partial class MainView
{
    /// <summary>最近の操作を描き直す間隔(フェーダーを動かす間は 1 秒に 20 回ほど知らせが来る)。</summary>
    internal static readonly TimeSpan RecentEvery = TimeSpan.FromMilliseconds(200);

    private readonly DispatcherTimer _linkTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _recentTimer = new() { Interval = RecentEvery };
    private readonly ObservableCollection<RecentRow> _recent = [];
    private int _recentChanged;

    private void InitStatus()
    {
        RecentList.ItemsSource = _recent;
        StatusTop.SizeChanged += (_, e) => FeatureList.Columns = e.NewSize.Width < StatusColumns.SplitAt ? 2 : 1;
        _linkTimer.Tick += (_, _) => TickLink();
        _recentTimer.Tick += (_, _) =>
        {
            _recentTimer.Stop();
            if (_recentChanged != 0)
            {
                DrawRecent();
            }
        };
        StatusPage.IsVisibleChanged += (_, _) =>
        {
            _linkTimer.IsEnabled = StatusPage.IsVisible && _host is not null; // 見えている間だけ動かす
            TickLink();
        };
    }

    private void AttachStatus(AppHost host)
    {
        host.Recent.Changed += OnRecentChanged;
        DrawRecent();
    }

    private void DetachStatus()
    {
        _host?.Recent.Changed -= OnRecentChanged;
        _linkTimer.Stop();
        _recentTimer.Stop();
    }

    /// <summary>待機中の次の 1 歩(文のキー)。USB がオフ・adb が無い・端末が未承認・ペアリングが無い の順に見て、その時の 1 つだけ。無線でつながる端末があれば、USB の 2 つは飛ばす。</summary>
    internal static string NextStep(Settings s, bool adbMissing, bool unauthorized, bool paired)
    {
        var wireless = s.LanEnabled && paired;
        return !s.UsbEnabled && !wireless ? "Status_Next_Usb"
            : s.UsbEnabled && adbMissing && !wireless ? "Status_Next_Adb"
            : s.UsbEnabled && unauthorized ? "Status_Next_Allow"
            : !paired ? "Status_Next_Pair"
            : "Status_Next_Open";
    }

    /// <summary>つないでからの時間の文(1 分ごとに変わる)。</summary>
    internal static string Elapsed(TimeSpan t) => t.TotalMinutes < 1 ? Strings.Get("Status_UnderMinute")
        : t.TotalHours < 1 ? Strings.Format("Status_Minutes", t.Minutes)
        : Strings.Format("Status_Hours", (int)t.TotalHours, t.Minutes);

    /// <summary>応答の速さと、つないでからの時間の札。無い物は出さない。</summary>
    internal void ShowLink(long? rttUs, TimeSpan? since)
    {
        RttChip.Visibility = rttUs is null ? Visibility.Collapsed : Visibility.Visible;
        RttText.Text = rttUs is { } us ? Strings.Format("Status_Rtt", us < 1000 ? "<1" : Math.Round(us / 1000.0).ToString("0", CultureInfo.InvariantCulture)) : "";
        SinceChip.Visibility = since is null ? Visibility.Collapsed : Visibility.Visible;
        SinceText.Text = since is { } t ? Strings.Format("Status_Since", Elapsed(t)) : "";
    }

    private void TickLink() => ShowLink(_host?.Session?.Latency.RttUs, _host?.ConnectedFor);

    /// <summary>記録が変わった(受け取りなどのスレッドから)。最初の 1 回はすぐ描き、続きは 200 ms に 1 回まで。</summary>
    private void OnRecentChanged()
    {
        if (Interlocked.Exchange(ref _recentChanged, 1) == 0)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_recentTimer.IsEnabled)
                {
                    DrawRecent();
                }
            });
        }
    }

    private void DrawRecent()
    {
        Interlocked.Exchange(ref _recentChanged, 0); // 読む前に下ろす(読んだ後の知らせを落とさない)
        if (_host is { } host)
        {
            ShowRecent(host.Recent.Items);
            _recentTimer.Start();
        }
    }

    /// <summary>最近の操作の一覧。行は番号で突き合わせて、増えた行だけを足し、残る行は字だけを書き換える(選んだ行と流した場所を保つ)。</summary>
    internal void ShowRecent(IReadOnlyList<RecentOp> ops)
    {
        // どちらも新しい順(番号の大きい順)に並ぶ
        for (var i = 0; i < ops.Count; i++)
        {
            while (i < _recent.Count && _recent[i].Id > ops[i].Id)
            {
                _recent.RemoveAt(i);
            }

            if (i < _recent.Count && _recent[i].Id == ops[i].Id)
            {
                _recent[i].Update(ops[i]);
            }
            else
            {
                _recent.Insert(i, new RecentRow(ops[i]));
            }
        }

        while (_recent.Count > ops.Count)
        {
            _recent.RemoveAt(_recent.Count - 1);
        }

        RecentClear.IsEnabled = ops.Count > 0;
        RecentNone.Visibility = ops.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentList.Visibility = ops.Count == 0 ? Visibility.Collapsed : Visibility.Visible; // 空の一覧に Tab が止まらないように
    }

    private void OnClearRecent(object sender, RoutedEventArgs e) => _host?.Recent.Clear();

    /// <summary>一覧がもうその向きに流れない時は、車輪を外のページへ回す(一覧の上に来ると、ページが止まってしまうため)。</summary>
    private void OnRecentWheel(object sender, MouseWheelEventArgs e)
    {
        if (RecentList.Template.FindName("Scroll", RecentList) is ScrollViewer s && (e.Delta > 0 ? s.VerticalOffset <= 0 : s.VerticalOffset >= s.ScrollableHeight))
        {
            e.Handled = true;
            StatusPage.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = RecentList });
        }
    }
}
