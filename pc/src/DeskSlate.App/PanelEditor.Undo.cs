// パネルの編集の、保存・元に戻す・書きかけ。
// 変えるたびに前のパネルと書きかけの組を覚え、「元に戻す」で 1 つずつ戻せる(50 回。アプリを閉じるか、この画面の外で並びが変わるまで)。トグルの入り切りは端末が変える物なので、戻さない。
using System.Collections.Immutable;
using System.Text.Json;
using System.Windows;
using DeskSlate.Core;
using Drafts = System.Collections.Immutable.ImmutableDictionary<string, DeskSlate.Core.PanelButtonDef>;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

public partial class PanelEditor
{
    private const int MaxUndo = 50;
    private readonly List<(Panel Panel, Drafts Drafts)> _undo = [], _redo = [];
    private Drafts _drafts = Drafts.Empty; // まだ登録できない動作のボタン(ID → 下書き)
    private Panel? _known; // この画面が最後に見た並び(外で変わったかを見る)

    // ===== 保存・元に戻す =====

    /// <summary>
    /// この画面の外で並びが変わっていたら(設定の控えに戻した)、前の並びの物を全部捨てて見せ直す: 元に戻す・やり直す・書きかけ・打ちかけ・写した物・替える前の動作・読んでいる途中の画像。
    /// 残すと、控えに戻した時に外したスクリプトの承認と、外で消した物が生き返る(docs/security.ja.md §1)。端末がトグルを押しただけの違いでは捨てない。
    /// 捨てたら真: 前の並びを見て頼んだ直しは、しない。
    /// </summary>
    private bool DropIfChanged(AppHost host)
    {
        var (known, now) = (_known, host.Settings.Panel);
        _known = now;
        if (known is null || ReferenceEquals(known, now) || PanelFile.Export(WithOnOf(known, now)) == PanelFile.Export(now))
        {
            return false; // ほかの設定の保存でも実体は作り直されるので、中身で見る
        }

        StopDrags();
        HideToast();
        _undo.Clear();
        _redo.Clear();
        _kinds.Clear();
        _longs.Clear();
        _reading.Clear();
        (_drafts, _clip) = (Drafts.Empty, null);
        ResetFields();
        Render(host.Settings);
        return true;
    }

    /// <summary>この画面からパネルを替える。設定はこの呼び出しの中で入れ替わる(端末へ送るのは後)。</summary>
    private void Put(AppHost host, Func<Panel, Panel> change)
    {
        _known = null; // 保存の知らせで先に描き直しが来ても、外の変更と見なさない
        _ = host.ApplySettingsAsync(s => s with { Panel = change(s.Panel) });
        _known = host.Settings.Panel;
    }

    /// <summary>次の描き直しで、打っている途中の欄も書き直す。</summary>
    private void ResetFields()
    {
        Inspector.Reset();
        Inspector.ClearMessages();
        PageProps.Reset();
        PagesList.EndRename(keep: false);
    }

    /// <summary>パネルと書きかけを替える(1 回分の「元に戻す」)。どちらも変わらなければ積まずに偽。change は 2 回呼ぶので、新しい ID は外で作っておく。</summary>
    private bool Save(Func<Panel, Panel> change, Drafts? drafts = null)
    {
        if (_host is not { } host || DropIfChanged(host))
        {
            return false;
        }

        StopDrags();
        HideToast();
        var before = host.Settings.Panel;
        var after = change(before);
        drafts = (drafts ?? _drafts).RemoveRange(_drafts.Keys.Where(id => after.Find(id) is null)); // 消えたボタンの書きかけは持たない
        if (PanelFile.Export(after) != PanelFile.Export(before))
        {
            Put(host, p => change(before = p));
        }
        else if (Json(drafts) == Json(_drafts))
        {
            Refresh(force: true);
            return false;
        }

        _undo.Add((before, _drafts));
        if (_undo.Count > MaxUndo)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
        _drafts = drafts;
        Refresh(force: true);
        return true;
    }

    private static string Json(object? value) => JsonSerializer.Serialize(value, SettingsStore.Options);

    private static string Json(Drafts drafts) => Json(drafts.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => d.Value).ToList());

    internal bool CanUndo => _undo.Count > 0;

    internal void Undo() => Step(_undo, _redo);

    internal void Redo() => Step(_redo, _undo);

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private void OnRedo(object sender, RoutedEventArgs e) => Redo();

    /// <summary>from の末尾のパネルと書きかけにし、今の物を to に積む。打ちかけの欄も戻した中身にし、変わったページを開いて見せる。</summary>
    private void Step(List<(Panel Panel, Drafts Drafts)> from, List<(Panel Panel, Drafts Drafts)> to)
    {
        if (_host is not { } host || DropIfChanged(host) || from.Count == 0)
        {
            return;
        }

        StopDrags();
        var (back, drafts) = from[^1];
        from.RemoveAt(from.Count - 1);
        var now = host.Settings.Panel;
        if (PanelFile.Export(WithOnOf(back, now)) != PanelFile.Export(now))
        {
            Put(host, p => WithOnOf(back, now = p)); // 書きかけだけが違う時は、保存しない
        }

        to.Add((now, _drafts));
        var was = _drafts;
        _drafts = drafts;
        ResetFields();
        HideToast();
        string Seen(PanelPageDef? p, Drafts d) => Json(p) + Json(p?.Buttons.Select(b => d.GetValueOrDefault(b.Id)));
        var open = _pageId;
        _pageId = host.Settings.Panel.Pages.FirstOrDefault(p => Seen(p, drafts) != Seen(now.Pages.FirstOrDefault(x => x.Id == p.Id), was))?.Id ?? _pageId;
        if (_pageId == open && _slot is { } at && CurrentPage?.Buttons.FirstOrDefault(b => (b.Row, b.Col) == at) is { } came)
        {
            (_selectedId, _slot) = (came.Id, null); // 選んでいた空きのマスに戻ったボタンを選ぶ(消したのを戻した後、続けてキーで動かせる)
        }

        Refresh(force: true);
    }

    /// <summary>panel のトグルの入り切りだけを、current の同じボタンにそろえる。</summary>
    private static Panel WithOnOf(Panel panel, Panel current) => panel with
    {
        Pages = [.. panel.Pages.Select(p => p with
        {
            Buttons = [.. p.Buttons.Select(b => b.Action is ToggleAction t && current.Find(b.Id)?.Button.Action is ToggleAction now ? b with { Action = t with { On = now.On } } : b)],
        })],
    };

    /// <summary>トグルの On は押下と「試す」の成功で Core が変えて保存する(画面では変えない)。下書きはいつも保存済みの On にそろえる(古い On を書き戻さない)。</summary>
    private PanelButtonDef WithSavedOn(PanelButtonDef d) =>
        d.Action is ToggleAction t && _host?.Settings.Panel.Find(d.Id)?.Button.Action is ToggleAction saved && saved.On != t.On
            ? d with { Action = t with { On = saved.On } }
            : d;

    /// <summary>このボタンの下書き: 書きかけがあればそれ(場所は保存済みの所)、無ければ保存済みの物。</summary>
    private PanelButtonDef DraftOf(PanelButtonDef saved) =>
        _drafts.TryGetValue(saved.Id, out var d) ? WithSavedOn(d with { Row = saved.Row, Col = saved.Col }) : saved;

    /// <summary>書きかけの案内(書きかけでなければ null)。作ったばかりで、戻る動作がまだ無いボタンは文を分ける。</summary>
    private (string Text, bool CanDiscard)? DraftNoteOf(PanelButtonDef d, PanelPageDef page) =>
        !_drafts.ContainsKey(d.Id) ? null
        : page.Buttons.Any(b => b.Id == d.Id && PanelEdit.IsBlank(b, b.Action, page.Id)) && d.Action is not PageAction ? (Strings.Get("Draft_NoteNew"), false)
        : (Strings.Get("Draft_Note"), true);

    private void OnFixDraft(object sender, RoutedEventArgs e) => Inspector.FocusError();

    private void OnDiscardDraft(object sender, RoutedEventArgs e) => DiscardDraft();

    /// <summary>書きかけをやめて、保存してある動作に戻す。</summary>
    internal void DiscardDraft()
    {
        if (_draft is { } d && _drafts.ContainsKey(d.Id))
        {
            Inspector.Reset();
            Inspector.ClearMessages();
            Save(p => p, _drafts.Remove(d.Id));
        }
    }
}
