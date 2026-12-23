// P6 監視(画面設計書 §3.6・FR-19・§9.6): settings.monitors(20 件まで)の表と、DashboardService.Monitors の状態・直近 60 回。追加と編集は画面の中の重ねで行う。
// 欄の文字を数に直すのはここ、登録できるかの判定は Core の MonitorRules(誤りの符号を欄の下の文に写す)。消すときは、その対象を出しているタイルも消す。
// Smoke と --shots は、部品の状態のほかに ShowStatuses・ShowErrors へ作り物の値を渡しても写す(直近 60 回がそろった形など)。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>表の 1 行(画面に出す形)。State は unknown・ok・bad。Reason は異常のときだけ。</summary>
public sealed record MonitorRow(string Id, string Name, string TypeName, string Target, string State, string StateText, string Since, string Reason)
{
    /// <summary>理由の符号の、ふつうの言葉での意味(異常のときだけ)。</summary>
    public string Why => Reason.Length == 0 ? "" : MonitorView.WhyOf(Reason);

    /// <summary>読み上げの名前(行の中身は、並んだ字のままだと読まれない)。</summary>
    public override string ToString() => $"{Name} {TypeName} {Target} {StateText} {Reason}".TrimEnd();
}

public partial class MonitorView : UserControl
{
    public const int RecentMax = 60; // 帯の列の数にも使う(XAML の型紙から引くので public)

    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private IReadOnlyList<MonitorStatus> _statuses = [];
    private string? _selectedId;
    private string? _editingId; // 重ねで編集している対象(null = 追加)
    private IInputElement? _from; // 重ねを出した所
    private (List<MonitorRow> Rows, string Recent)? _drawn;

    public MonitorView() => InitializeComponent();

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        _host = host;
        _ask = ask;
        Refresh();
    }

    /// <summary>追加と編集の重ねが出ているか。</summary>
    internal bool DialogOpen => Dialog.Visibility == Visibility.Visible;

    // ===== 描き直し =====

    /// <summary>部品(DashboardService)の今の状態で描き直す。</summary>
    internal void Refresh()
    {
        if (_host is { } host)
        {
            ShowStatuses(host.Dashboard.Monitors);
        }
    }

    /// <summary>状態を渡して描く(確かめは作り物の状態を渡す)。</summary>
    internal void ShowStatuses(IReadOnlyList<MonitorStatus> statuses)
    {
        _statuses = statuses;
        Redraw();
    }

    private void Redraw()
    {
        if (_host is not { } host)
        {
            return;
        }

        var defs = host.Settings.Monitors;
        var rows = defs.Select(d => RowOf(d, _statuses.FirstOrDefault(x => x.Id == d.Id))).ToList();
        if (_selectedId is null || defs.All(d => d.Id != _selectedId))
        {
            _selectedId = defs.FirstOrDefault()?.Id;
        }

        var recent = _statuses.FirstOrDefault(x => x.Id == _selectedId)?.Recent ?? [];
        var recentKey = _selectedId + ":" + string.Concat(recent.Select(r => r ? '1' : '0')) + ":" + Strings.Culture.Name;
        // 中身が前回と同じなら描き直さない(1 秒ごとに来る。選びと押している最中のボタンを外さない)
        if (_drawn is { } d && d.Rows.SequenceEqual(rows) && d.Recent == recentKey)
        {
            return;
        }

        _drawn = (rows, recentKey);
        FieldKit.Fill(MonitorList, rows, r => r, AddButton);
        MonitorList.SelectedItem = rows.FirstOrDefault(r => r.Id == _selectedId);
        EmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MonitorList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CountText.Text = $"{rows.Count} / {DashLimits.MaxMonitors}";
        EditButton.IsEnabled = DeleteButton.IsEnabled = _selectedId is not null;
        if (rows.Count < DashLimits.MaxMonitors)
        {
            LimitText.Visibility = Visibility.Collapsed;
        }

        var name = defs.FirstOrDefault(x => x.Id == _selectedId)?.Name;
        RecentTitle.Text = name ?? "";
        RecentTitle.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        var cells = recent.TakeLast(RecentMax).ToList();
        RecentBar.ItemsSource = cells;
        RecentNone.Text = Strings.Get(name is null ? "Mon_RecentPick" : "Mon_RecentNone");
        RecentNone.Visibility = cells.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentSummary.Text = cells.Count == 0 ? "" : Strings.Format("Mon_RecentSummary", cells.Count(c => c), cells.Count);
        var bad = rows.FirstOrDefault(r => r.Id == _selectedId && r.Reason.Length > 0);
        WhyPanel.Visibility = bad is null ? Visibility.Collapsed : Visibility.Visible;
        WhyText.Text = bad is null ? "" : $"{bad.Reason}: {bad.Why}";
    }

    internal static MonitorRow RowOf(MonitorDef d, MonitorStatus? s)
    {
        var state = s?.State is "ok" or "bad" ? s.State : "unknown";
        return new MonitorRow(d.Id, d.Name, TypeName(d.Type), TargetOf(d), state, Strings.Get("MonState_" + state),
            s?.Since is { } since ? since.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) : "-",
            state == "bad" ? s!.LastReason ?? "" : "");
    }

    /// <summary>失敗の理由の符号(NetProbe の timeout・refused・status 503 など)の意味。知らない符号は error の文。</summary>
    internal static string WhyOf(string reason) =>
        Strings.TryGet("Mon_Why_" + (reason.StartsWith("status ", StringComparison.Ordinal) ? "status" : reason)) ?? Strings.Get("Mon_Why_error");

    internal static string TypeName(string type) => Strings.TryGet("MonType_" + type) ?? type;

    /// <summary>表の「対象」の欄: tcp は host:port、http は URL、ping は host、file は場所。</summary>
    internal static string TargetOf(MonitorDef d) => d.Type switch
    {
        "tcp" => $"{d.Host}:{d.Port?.ToString(CultureInfo.InvariantCulture)}",
        "http" => d.Url ?? "",
        "file" => d.Path ?? "",
        _ => d.Host ?? "",
    };

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (MonitorList.SelectedItem is MonitorRow row && row.Id != _selectedId)
        {
            Select(row.Id);
        }
    }

    /// <summary>対象を選ぶ(直近 60 回の帯が変わる)。</summary>
    internal void Select(string id)
    {
        _selectedId = id;
        _drawn = null;
        Redraw();
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (MonitorList.SelectedItem is MonitorRow row)
        {
            OpenDialog(row.Id);
        }
    }

    private void Save(Func<Settings, Settings> change)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(change);
            _drawn = null;
            Redraw();
        }
    }

    // ===== 追加・編集・消す =====

    private void OnAdd(object sender, RoutedEventArgs e) => OpenDialog(null);

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (_selectedId is { } id)
        {
            OpenDialog(id);
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_host?.Settings.Monitors.FirstOrDefault(m => m.Id == _selectedId) is not { } m)
        {
            return;
        }

        // この対象を使っている所の数(黙って外さない)。タイルは一緒に消え、パネルのボタンは残って値が「—」になる
        var s = _host.Settings;
        var tiles = s.Dashboard.Pages.Sum(p => p.Tiles.Count(t => t.Kind == "monitor" && t.MonitorId == m.Id));
        var buttons = s.Panel.Pages.Sum(p => p.Buttons.Count(b => b.Live == "monitor:" + m.Id));
        List<Fact> uses = [];
        if (tiles > 0)
        {
            uses.Add(new(Strings.Get("Mon_UsedTiles"), Strings.Format("Mon_UsedTilesNote", tiles)));
        }

        if (buttons > 0)
        {
            uses.Add(new(Strings.Get("Mon_UsedButtons"), Strings.Format("Mon_UsedButtonsNote", buttons)));
        }

        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", m.Name), uses.Count == 0 ? "" : Strings.Get("Mon_DeleteBody"),
            Strings.Get("Confirm_DeleteOk"), _ => Delete(m.Id), uses, Danger: true));
    }

    /// <summary>対象を消す。仮決め: その対象を出しているタイルも一緒に消す(指す先の無いタイルを残さない)。</summary>
    internal void Delete(string id) => Save(s => s with
    {
        Monitors = s.Monitors.Where(m => m.Id != id).ToList(),
        Dashboard = s.Dashboard with
        {
            Pages = s.Dashboard.Pages.Select(p => p with { Tiles = p.Tiles.Where(t => !(t.Kind == "monitor" && t.MonitorId == id)).ToList() }).ToList(),
        },
    });

    /// <summary>重ねを開く。id が null なら追加(20 件あれば開かずに文を出す)。</summary>
    internal void OpenDialog(string? id)
    {
        if (_host is not { } host)
        {
            return;
        }

        var def = id is null ? null : host.Settings.Monitors.FirstOrDefault(m => m.Id == id);
        if (def is null && host.Settings.Monitors.Count >= DashLimits.MaxMonitors)
        {
            LimitText.Text = ErrorText("too_many");
            LimitText.Visibility = Visibility.Visible;
            return;
        }

        _editingId = def?.Id;
        var d = def ?? new MonitorDef();
        DialogTitle.Text = Strings.Get(def is null ? "Mon_AddTitle" : "Mon_EditTitle");
        FieldKit.Put(NameBox, d.Name);
        FieldKit.Put(HostBox, d.Host ?? "");
        FieldKit.Put(PortBox, d.Port?.ToString(CultureInfo.InvariantCulture) ?? "");
        FieldKit.Put(UrlBox, d.Url ?? "");
        FieldKit.Put(PathBox, d.Path ?? "");
        FieldKit.Put(MaxAgeBox, (d.MaxAgeSec ?? 180).ToString(CultureInfo.InvariantCulture));
        FieldKit.Put(IntervalBox, d.IntervalSec.ToString(CultureInfo.InvariantCulture));
        FieldKit.Put(TimeoutBox, d.TimeoutMs.ToString(CultureInfo.InvariantCulture));
        FieldKit.Put(ThresholdBox, d.FailThreshold.ToString(CultureInfo.InvariantCulture));
        SelectType(d.Type);
        ShowErrors([]);
        _from = FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this));
        Dialog.Visibility = Visibility.Visible;
        Motion.Appear(DialogCard);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => NameBox.Focus());
    }

    /// <summary>重ねが出ていれば閉じて真(Esc)。</summary>
    internal bool CloseDialog()
    {
        if (!DialogOpen)
        {
            return false;
        }

        Dialog.Visibility = Visibility.Collapsed;
        _from?.Focus(); // 重ねを出した所へ戻す(続けてキーで動かせる)
        _editingId = null;
        return true;
    }

    private void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog();

    private void OnDialogSave(object sender, RoutedEventArgs e) => SaveDialog();

    private RadioButton[] TypeButtons => [TypeTcp, TypeHttp, TypePing, TypeFile];

    private string SelectedType => TypeButtons.FirstOrDefault(b => b.IsChecked == true)?.Tag as string ?? "tcp";

    /// <summary>種類を選ぶ(欄が変わる)。</summary>
    internal void SelectType(string type)
    {
        foreach (var b in TypeButtons)
        {
            b.IsChecked = (string)b.Tag == type;
        }

        ShowTypeFields();
    }

    private void OnTypeChanged(object sender, RoutedEventArgs e) => ShowTypeFields();

    private void ShowTypeFields()
    {
        var type = SelectedType;
        HostField.Visibility = type is "tcp" or "ping" ? Visibility.Visible : Visibility.Collapsed;
        PortField.Visibility = type == "tcp" ? Visibility.Visible : Visibility.Collapsed;
        UrlField.Visibility = type == "http" ? Visibility.Visible : Visibility.Collapsed;
        PathField.Visibility = type == "file" ? Visibility.Visible : Visibility.Collapsed;
        TimeoutField.Visibility = type == "file" ? Visibility.Collapsed : Visibility.Visible; // file は待つ時間を使わない(ネットワークのドライブは 5 秒で打ち切る)
    }

    /// <summary>誤りの符号から欄の下の文(無い符号は総称の文)。</summary>
    internal static string ErrorText(string code) => Strings.TryGet("MonErr_" + code) ?? Strings.Get("Err_Generic");

    /// <summary>誤りの符号を、その欄の下に出す(符号の無い欄は消す)。低い窓では、最初の誤りが見える所まで欄を流す。</summary>
    internal void ShowErrors(IReadOnlyCollection<string> codes)
    {
        TextBlock? first = null;
        void Show(TextBlock block, params string[] mine)
        {
            var code = codes.FirstOrDefault(c => mine.Contains(c));
            block.Text = code is null ? "" : ErrorText(code);
            block.Visibility = code is null ? Visibility.Collapsed : Visibility.Visible;
            first ??= code is null ? null : block;
        }

        Show(TypeError, "bad_type");
        Show(HostError, "empty_host");
        Show(PortError, "bad_port");
        Show(UrlError, "url_scheme", "url_userinfo");
        Show(PathError, "empty_path");
        Show(MaxAgeError, "bad_max_age");
        Show(IntervalError, "bad_interval");
        Show(TimeoutError, "bad_timeout");
        Show(ThresholdError, "bad_threshold");
        var other = codes.FirstOrDefault(c => c is "too_many" || ErrorFields.All(f => f != c));
        DialogMessage.Visibility = other is null ? Visibility.Collapsed : Visibility.Visible;
        DialogMessageText.Text = other is null ? "" : ErrorText(other);
        first?.BringIntoView();
    }

    private static readonly string[] ErrorFields =
        ["bad_type", "empty_host", "bad_port", "url_scheme", "url_userinfo", "empty_path", "bad_max_age", "bad_interval", "bad_timeout", "bad_threshold"];

    /// <summary>欄の文字から対象を作る。数でない欄は、その欄の符号にする(範囲は Core の判定で見る)。</summary>
    internal (MonitorDef Def, List<string> Codes) BuildDef()
    {
        var codes = new List<string>();
        int? Number(TextBox box, string code)
        {
            if (int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            {
                return n;
            }

            codes.Add(code);
            return null;
        }

        var type = SelectedType;
        var def = new MonitorDef
        {
            Id = _editingId ?? Guid.NewGuid().ToString(),
            Type = type,
            Host = type is "tcp" or "ping" ? HostBox.Text.Trim() : null,
            Port = type == "tcp" ? Number(PortBox, "bad_port") ?? 0 : null,
            Url = type == "http" ? UrlBox.Text.Trim() : null,
            Path = type == "file" ? PathBox.Text.Trim() : null,
            MaxAgeSec = type == "file" ? Number(MaxAgeBox, "bad_max_age") ?? 0 : null,
            IntervalSec = Number(IntervalBox, "bad_interval") ?? 0,
            TimeoutMs = type == "file" ? new MonitorDef().TimeoutMs : Number(TimeoutBox, "bad_timeout") ?? 0,
            FailThreshold = Number(ThresholdBox, "bad_threshold") ?? 0,
        };
        // 仮決め: 名前が空なら対象の文字を名前にする
        def = def with { Name = NameBox.Text.Trim() is { Length: > 0 } name ? name : TargetOf(def) };
        // 範囲・URL・20 件は Core の判定(all を渡すと 20 件も見る)
        if (codes.Count == 0 && MonitorRules.Check(def, _host?.Settings.Monitors ?? []) is { } code)
        {
            codes.Add(code);
        }

        return (def, codes);
    }

    /// <summary>「保存」: 誤りがあれば欄の下に出して閉じない。追加は 20 件まで。</summary>
    internal bool SaveDialog()
    {
        if (_host is not { } host)
        {
            return false;
        }

        var (def, codes) = BuildDef();
        if (_editingId is null && host.Settings.Monitors.Count >= DashLimits.MaxMonitors)
        {
            codes.Add("too_many");
        }

        ShowErrors(codes);
        if (codes.Count > 0)
        {
            return false;
        }

        var editing = _editingId;
        CloseDialog();
        _selectedId = def.Id;
        Save(s => s with { Monitors = editing is null ? [.. s.Monitors, def] : s.Monitors.Select(m => m.Id == editing ? def : m).ToList() });
        return true;
    }
}
