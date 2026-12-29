// このページを出すアプリの一覧(FR-11): 足す(名前を打つか、開いているアプリから選ぶ)・外す・離れたら前の画面に戻すか。パネルのページの設定とダッシュボードの横の欄で使い回す。
// ここは見せて頼むだけで、設定に書くのは置く側(パネルは PanelEditor、ダッシュボードは DashboardView)。
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Platform;

namespace DeskSlate.App;

/// <summary>このページを出すアプリの 1 行。</summary>
/// <param name="lost">行き先のページが無い(読み込んだファイルにあり得る)。</param>
/// <param name="idle">前に来ても出ない(行き先が無いか、フォルダ)。戻すかどうかは見せない。</param>
public sealed class RuleRow(string exe, bool back, bool lost = false, bool idle = false) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Exe => exe;

    public bool Lost => lost;

    public bool Idle => idle;

    /// <summary>離れたら、前の画面に戻す。</summary>
    public bool Back
    {
        get;
        internal set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new(nameof(Back)));
            }
        }
    } = back;

    public override string ToString() => Exe;
}

public partial class PageApps : UserControl
{
    private Func<string, bool> _add = _ => false;
    private Action<string> _remove = _ => { };
    private Action<string, bool> _setBack = (_, _) => { };
    private Func<IReadOnlyList<WindowApp>> _running = () => [];
    private string? _page;
    private string _note = "Rules_Note";

    public PageApps()
    {
        InitializeComponent();
        RuleApps.Picked += row =>
        {
            FieldKit.Put(RuleExeBox, row.Exe);
            RuleExeBox.Focus();
        };
    }

    /// <param name="add">打った名前のアプリを、見せているページに足す(足せたら真)。</param>
    /// <param name="running">開いているアプリ(窓を持つ物。手前の窓から)。</param>
    /// <param name="note">説明の文言の名前。パネルのページは、端末が「パネル」を出している時だけ替わる(タブは替えない)ので、別の文。</param>
    internal void Wire(Func<string, bool> add, Action<string> remove, Action<string, bool> setBack, Func<IReadOnlyList<WindowApp>> running, string note = "Rules_Note") =>
        (_add, _remove, _setBack, _running, _note) = (add, remove, setBack, running, note);

    /// <summary>page のページのアプリを見せる。別のページに替わった時は、開いた一覧と打ちかけの名前を片付ける。</summary>
    /// <param name="folder">フォルダのページ(アプリが前に来ても出ないので、足せない)。</param>
    internal void Show(string page, IReadOnlyList<RuleRow> rows, bool folder = false)
    {
        if (page != _page)
        {
            RuleApps.Close();
            FieldKit.Put(RuleExeBox, "");
            _page = page;
        }

        FieldKit.Fill(RulesList, rows, r => (r.Exe, r.Lost, r.Idle), RuleExeBox);
        foreach (var (shown, now) in RulesList.Items.Cast<RuleRow>().Zip(rows))
        {
            shown.Back = now.Back; // 行は作り直さない(押したスイッチにフォーカスが残り、つまみが動く)
        }

        FieldKit.Show(RulesNone, rows.Count == 0 && !folder);
        FieldKit.Show(RuleAddPart, !folder);
        RulesNote.Text = Strings.Get(folder ? "Page_FolderRules" : _note);
    }

    /// <summary>次の Show で、打ちかけの名前も消す(元に戻す)。</summary>
    internal void Forget() => _page = null;

    /// <summary>開いている一覧を閉じる(Esc)。出ていなければ偽。</summary>
    internal bool CloseOpen() => RuleApps.Close();

    private void OnRuleTyping(object sender, TextChangedEventArgs e) => FieldKit.Show(RuleExeHint, RuleExeBox.Text.Length == 0);

    private void OnRuleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnAddRule(sender, e);
        }
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        if (_add(RuleExeBox.Text))
        {
            FieldKit.Put(RuleExeBox, "");
        }
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string exe })
        {
            _remove(exe);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string exe } check)
        {
            _setBack(exe, check.IsChecked == true);
        }
    }

    private void OnShowRuleApps(object sender, RoutedEventArgs e) => ShowRuleApps();

    /// <summary>窓を持つアプリ(ゲームやソフト)を、手前の窓から並べる。押すと exe 名が欄に入る(足すのは「追加」)。</summary>
    internal void ShowRuleApps() => RuleApps.Open(_running(), "Rules_PickNote", needPath: false);
}
