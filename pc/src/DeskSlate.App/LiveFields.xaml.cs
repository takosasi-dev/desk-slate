// ボタンに出す値(Live)の欄: 値の文字を受けて、直した物を Edited で返すだけ(保存は PanelEditor)。
// 監視は対象が 1 つも無ければ選べない。「アプリが動いている」は exe 名を入れるまで登録できない(案内の文を出す)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;
using static DeskSlate.App.FieldKit;

namespace DeskSlate.App;

public partial class LiveFields : UserControl
{
    private string? _id, _live;
    private Settings _settings = new();
    private string? _error;
    private bool _same, _rendering, _own, _manual; // _manual: 消音の状態の対象を「exe 名を入れる」にした

    public LiveFields()
    {
        InitializeComponent();
        LiveBox.Items.Add(Item("", Strings.Get("Live_none")));
        foreach (var k in LiveSources.Fixed)
        {
            LiveBox.Items.Add(Item(k, Strings.TryGet("Live_" + k) ?? Strings.Get("Kind_" + k))); // media は動作の「メディア」と分けて「再生中の曲」
        }

        LiveBox.Items.Add(Item("monitor", Strings.Get("Kind_monitor")));
        LiveBox.Items.Add(Item("mute", Strings.Get("Live_mute")));
        LiveBox.Items.Add(Item("running", Strings.Get("Live_running")));
        LiveApps.Picked += row => Edited?.Invoke("running:" + PanelEditor.NormalizeExe(row.Exe));
    }

    internal AppHost? Host { get; set; }

    internal event Action<string?>? Edited;

    /// <summary>id のボタンの値を出す(ボタンが替わったら、欄を全部書き直す)。own は、動作が自分の値を出す(ここで選んだ物は出ない)。</summary>
    internal void Show(string id, string? live, Settings settings, string? error, bool own = false)
    {
        _same = id == _id;
        if (!_same)
        {
            _manual = false;
            LiveApps.Close();
            Put(LiveRunningBox, LiveRunningBox.Text); // 今は畳んである欄の分も(次に出た時に、前のボタンの文が戻る)
            Put(LiveExeBox, LiveExeBox.Text);
        }

        (_id, _live, _settings, _error, _own) = (id, live, settings, error, own);
        Render();
    }

    /// <summary>次の Show で、打っている途中の欄も書き直す。</summary>
    internal void Reset() => _id = null;

    internal bool CloseOpen() => LiveApps.Close();

    /// <summary>値が登録できない形なら、その欄へ。登録できるなら偽。</summary>
    internal bool FocusError()
    {
        if (LiveError.Visibility != Visibility.Visible)
        {
            return false;
        }

        (LiveRunningPanel.Visibility == Visibility.Visible ? LiveRunningBox : LiveExeBox.Visibility == Visibility.Visible ? LiveExeBox : (Control)LiveBox).Focus();
        return true;
    }

    private void SetText(TextBox box, string text) => FieldKit.SetText(box, text, _same);

    private void Render()
    {
        var was = _rendering;
        _rendering = true;
        var live = _live ?? "";
        var (kind, of) = live.Split(':', 2) is [var k, var a] ? (k, a) : (live, "");
        foreach (var item in LiveBox.Items.OfType<ComboBoxItem>().Where(i => (string)i.Tag == "monitor"))
        {
            item.IsEnabled = _settings.Monitors.Count > 0 || kind == "monitor";
            item.ToolTip = _settings.Monitors.Count > 0 ? null : Strings.Get("Dash_MonitorNone");
        }

        FieldKit.Show(LiveOwnNote, _own);
        FieldKit.Show(LiveChoice, !_own || _error is not null); // 前に選んだ値が登録できない形なら、直せるように出しておく
        Select(LiveBox, kind);
        FieldKit.Show(LiveMonitorPanel, kind == "monitor");
        FieldKit.Show(LiveMutePanel, kind == "mute");
        FieldKit.Show(LiveRunningPanel, kind == "running");
        FieldKit.Show(LiveNote, kind.Length > 0 && kind != "running"); // running は値の文字を出さない
        FieldKit.Show(LiveRunningNote, kind == "running");
        FieldKit.Show(LiveStateNote, LiveSources.HasState(_live));
        var error = _error;
        if (kind == "running")
        {
            SetText(LiveRunningBox, of);
            error = error is not null && of.Length == 0 ? Strings.Get("Live_RunningEmpty") : error; // まだ exe 名が無い(選んだ直後)
        }
        else
        {
            LiveApps.Close();
        }

        if (kind == "monitor")
        {
            SetItems(LiveMonitorBox, _settings.Monitors.Select(m => (m.Id, m.Name)));
            Select(LiveMonitorBox, of);
            FieldKit.Show(LiveMonitorNote, LiveMonitorBox.SelectedItem is null); // 監視の画面で消した(ボタンは動くので、誤りにはしない)
        }
        else if (kind == "mute")
        {
            ActionFields.FillTargets(Host, LiveMuteBox, LiveExeBox, of, _manual, SetText);
        }

        ShowError(LiveError, error);
        _rendering = was;
    }

    private void OnLiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(LiveBox) is { } kind)
        {
            SetLiveKind(kind);
        }
    }

    /// <summary>値の種類を選ぶ。監視は最初の対象、消音の状態は全体から、アプリが動いているは exe 名が空(入れるまで保存しない)。同じ種類なら何もしない。</summary>
    internal void SetLiveKind(string kind)
    {
        if ((_live ?? "").Split(':')[0] == kind)
        {
            return;
        }

        _manual = false;
        Edited?.Invoke(kind switch
        {
            "" => null,
            "monitor" => _settings.Monitors.FirstOrDefault() is { } m ? "monitor:" + m.Id : null,
            "mute" => "mute:master",
            "running" => "running:",
            _ => kind,
        });
    }

    private void OnLiveMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(LiveMonitorBox) is { } id && _live != "monitor:" + id)
        {
            Edited?.Invoke("monitor:" + id);
        }
    }

    private void OnLiveMuteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || TagOf(LiveMuteBox) is not { } tag)
        {
            return;
        }

        _manual = tag == "*";
        if (_manual)
        {
            _same = true;
            Render();
            LiveExeBox.Focus();
            return;
        }

        Edited?.Invoke("mute:" + tag);
    }

    private void OnFieldEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnFieldCommit(sender, e);
        }
    }

    private void OnFieldCommit(object sender, RoutedEventArgs e)
    {
        if (_rendering || sender is not TextBox box)
        {
            return;
        }

        var exe = PanelEditor.NormalizeExe(box.Text);
        if (box == LiveExeBox && exe.Length > 0 && _live?.StartsWith("mute:", StringComparison.Ordinal) == true && "mute:" + exe != _live)
        {
            Edited?.Invoke("mute:" + exe);
        }
        else if (box == LiveRunningBox && _live?.StartsWith("running:", StringComparison.Ordinal) == true && "running:" + exe != _live)
        {
            Edited?.Invoke("running:" + exe);
        }
    }

    private void OnShowLiveApps(object sender, RoutedEventArgs e) => ShowLiveApps();

    /// <summary>「アプリが動いている」の対象を、窓を持つアプリ(手前の窓から)から選ぶ一覧を出す。</summary>
    internal void ShowLiveApps()
    {
        if (Host is { } host)
        {
            LiveApps.Open(host.WindowApps(), "Live_RunningPickNote", needPath: false);
        }
    }
}
