// パネルの編集: 直す・ボタンを作る・動かす・写す・動作を替える(保存と元に戻すは PanelEditor.Undo.cs)。
// 選んだボタンは下書き(_draft)で持ち、PanelRules が誤りを返さない間だけ保存する。返す間は書きかけ(_drafts)に残し、端末と設定のファイルは前のまま。登録できた時に、まとめて保存する。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;
using Drafts = System.Collections.Immutable.ImmutableDictionary<string, DeskSlate.Core.PanelButtonDef>;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

public partial class PanelEditor
{
    private readonly Dictionary<(string Id, bool Long, string Key), ButtonAction> _kinds = []; // 動作を替える前の中身(戻した時に使う)
    private Taken? _clip;

    /// <summary>この画面の中だけの控え(Windows のクリップボードには置かない)。From は写した時のページ。</summary>
    private sealed record Taken(PanelButtonDef Saved, PanelButtonDef? Draft, string From);

    // ===== 直す =====

    /// <summary>
    /// 下書きを変える。PanelRules が誤りを返さなければ保存する。返せば欄の下に出し、書きかけとして残す(ほかのボタンを見て戻っても消えない)。
    /// 普段の動作・見た目・長く押した時の設定は、普段の動作が登録できた時に一緒に入れる。先に見た目だけを入れると、端末で名前と動く物が食い違い、
    /// 「長く押した時だけ」を先に外すと、まだ前のままの動作(スリープなど)が短い押下で動く。長く押した時の動作だけが書きかけなら、そこを除いて保存する。
    /// </summary>
    internal void Apply(Func<PanelButtonDef, PanelButtonDef> change, PanelPageDef? folder = null)
    {
        if (_draft is { } d)
        {
            ApplyTo(d.Id, change, folder);
        }
    }

    /// <summary>選んでいないボタンにも使える Apply(読み終えた画像を、頼んだボタンへ入れる)。もう無いボタンなら何もしない。folder は、一緒に足すページ。</summary>
    private void ApplyTo(string id, Func<PanelButtonDef, PanelButtonDef> change, PanelPageDef? folder = null)
    {
        if (_host is not { } host || DropIfChanged(host) || host.Settings.Panel.Find(id) is not ({ Id: var pageId }, { } saved))
        {
            return;
        }

        var d = WithSavedOn(change(DraftOf(saved)));
        if (id == _selectedId)
        {
            Inspector.ClearMessages();
        }

        var drafts = _drafts.Remove(d.Id);
        var panel = PanelEdit.AddPage(host.Settings.Panel, folder);
        var ok = new[] { d, d with { LongAction = saved.LongAction, LongOnly = saved.LongOnly } }.FirstOrDefault(x => CanSave(x, saved, panel));
        if (ok != d)
        {
            drafts = drafts.SetItem(d.Id, d);
        }

        Save(p => PanelEdit.ReplacePage(PanelEdit.AddPage(p, folder), pageId, pg => ok is null ? pg : pg with { Buttons = [.. pg.Buttons.Select(b => b.Id == ok.Id ? ok : b)] }), drafts);
    }

    /// <summary>保存できる形か。前から保存してある動作は、今は登録できない形(読めない動作・消したページへの切り替えなど)でも、そのまま残せる。</summary>
    private static bool CanSave(PanelButtonDef x, PanelButtonDef saved, Panel panel)
    {
        var (usual, longer) = (x.Action == saved.Action, x.LongAction == saved.LongAction && x.LongOnly == saved.LongOnly);
        return PanelRules.CheckLooks(x) is null && (usual || PanelRules.CheckAction(x.Action, panel) is null)
            && ((usual && longer) || PanelRules.CheckLong(x, panel) is null || (longer && !x.Action.OwnTouch)); // 押し方が重なるのは、普段の動作を替えた事で起きる
    }

    /// <summary>今直している動作を next に差し替えて Apply する。</summary>
    internal void ApplyCurrent(ButtonAction next, bool isLong = false)
    {
        var part = PartOf(isLong);
        Apply(d => RootOf(d, isLong) is { } root ? With(d, isLong, Replace(root, part, next)) : d);
    }

    /// <summary>今直している動作(トグルならその側、マルチならその段)。</summary>
    private ButtonAction? CurrentOf(bool isLong) => _draft is { } d && RootOf(d, isLong) is { } root ? Parts(root).ElementAtOrDefault(PartOf(isLong)) : null;

    // ===== 動作の欄から =====

    /// <summary>動作の欄で直した。決めた物から付く名前と記号の案は、名前がまだ手つかずの時だけ使う(手で直した名前は変えない)。長く押した時の動作では、見た目は変えない。</summary>
    internal void OnEdited(ActionEdit edit, bool isLong = false)
    {
        if (isLong)
        {
            ApplyCurrent(edit.Action, isLong);
            return;
        }

        if (_draft is not { } d || _host?.Settings.Panel is not { } panel)
        {
            return;
        }

        var (root, before) = (d.Action is not (ToggleAction or MultiAction), ActionCatalog.Of(d.Action, panel));
        var next = d with { Action = Replace(d.Action, _part, edit.Action) };
        if (root && ActionCatalog.Of(next.Action, panel) is { } after && after != before)
        {
            next = ActionCatalog.Dress(next, before, after); // 「開く」の種類・音量の操作・移るページを、欄の中で替えた
        }

        if (edit.Label is { } label && (next.Label.Length == 0 || next.Label == Strings.Get("Btn_NewLabel") || next.Label == ActionCatalog.Of(next.Action, panel)?.Name
            || (root && new[] { d.Action, panel.Find(d.Id)?.Button.Action }.OfType<ButtonAction>().Any(a => next.Label == PanelEdit.NameOf(a))))) // 前に選んだ物から付いたままの名前も(閉じる相手を選び直したのに、前の名前が残らないように)。間に登録できない物をはさんでも、保存してある物の名前で分かる
        {
            next = next with { Label = label };
        }

        if (root && edit.Icon is { } icon && PanelLimits.PictureOf(next.Icon) is null // 自分で選んだ画像は、選び直すまで変えない
            && (edit.Action is not KeyDialAction || KeyDialFields.IsOwnIcon(next.Icon)))
        {
            next = next with { Icon = icon };
        }

        Apply(_ => next);
    }

    /// <summary>
    /// 一覧で動作を選び直した(inner はトグルの側・マルチの段)。中身がそのまま使える替え方なら引き継ぎ、ボタンの動作なら、前に書いた中身が残っていればそれを戻す。
    /// 名前・色・記号は、前の動作の既定のままの物だけ替える(長く押した時の動作では替えない)。
    /// </summary>
    internal void ChangeAction(ActionItem item, bool inner, bool isLong = false)
    {
        var now = inner ? CurrentOf(isLong) : _draft is null ? null : RootOf(_draft, isLong);
        var panel = inner || isLong ? null : _host?.Settings.Panel; // 中の一覧と長い方の一覧には「フォルダ」が無いので、「ページへ移る」と見る
        var before = ActionCatalog.Of(now, panel);
        if (_draft is not { } d || before == item || (now is null && !isLong)) // 長く押した時の動作は、ここで初めて決まる事がある
        {
            return;
        }

        var turned = now is null ? null : Turn(now, item.Make(DefaultPageId()));
        if (inner)
        {
            ApplyCurrent(turned ?? item.Make(DefaultPageId()), isLong);
        }
        else
        {
            var kept = _kinds.GetValueOrDefault((d.Id, isLong, item.Key));
            kept = ActionCatalog.Of(kept, panel) == item ? kept : null; // 前のフォルダを消したか、普段のページにした
            PanelPageDef? folder = null;
            if (kept is null && !NewFolder(item, out folder))
            {
                return;
            }

            if (before is not null)
            {
                _kinds[(d.Id, isLong, before.Key)] = now!;
            }

            var next = WithVoice(turned ?? kept ?? item.Make(folder?.Id ?? DefaultPageId()), _host);
            PartOf(isLong) = 0;
            var icon = next is OpenAction { Kind: "app", Target.Length: > 0 } ? PanelLimits.ExeIcon : null; // 前に書いたアプリに戻した時は、アイコンも戻す
            Apply(x => isLong ? With(x, isLong, next) : ActionCatalog.Dress(x with { Action = next }, before, item, folder?.Name, icon), folder);
        }

        Inspector.FocusNeed(isLong);
    }

    /// <summary>中身を引き継げる替え方: 「キーを送る」と「押している間だけ」はキー、音量の上げる・下げる・ミュート・決まった値・つまみは対象と量、マルチと「どれか 1 つ」は段。引き継げなければ null。</summary>
    private static ButtonAction? Turn(ButtonAction now, ButtonAction to) => (now, to) switch
    {
        (KeysAction { Steps.Count: > 0 } k, KeysAction t) => k with { Hold = t.Hold },
        (AudioAction { Target: not "mic", Command: not ("preset" or "output") } a, AudioAction { Target: not "mic", Command: not ("preset" or "output") } t) => t with { Target = a.Target, Step = a.Step },
        (MultiAction m, MultiAction t) => m with { Random = t.Random },
        _ => null,
    };

    /// <summary>「ページへ移る」の最初の行き先: 今のページでない最初のページ。普段のページが先(無ければフォルダ、それも無ければ今のページ)。</summary>
    private string DefaultPageId() => _host?.Settings.Panel.Pages.Where(p => p.Id != _pageId).OrderBy(p => p.Folder).FirstOrDefault()?.Id ?? _pageId ?? "";

    /// <summary>「フォルダ」の行なら、今のページから開く新しいページを用意する(パネルに足すのは、ボタンと同じ 1 回の保存)。ページの数が上限なら、そう断って偽。ほかの行では何もしない。</summary>
    private bool NewFolder(ActionItem item, out PanelPageDef? folder)
    {
        folder = null;
        if (item.Key != "folder" || _host is not { } host || CurrentPage is not { } page)
        {
            return true;
        }

        folder = HasRoomForPage(host) ? PanelEdit.Folder(host.Settings.Panel, page) : null;
        return folder is not null;
    }

    // ===== マルチのステップ =====

    /// <summary>ステップを末尾に足して選ぶ(メディアの再生/一時停止から。8 つまで)。</summary>
    internal void AddMultiStep(bool isLong = false)
    {
        CommitTyping();
        if (StepsOf(isLong) is { } steps && steps.Count < MultiAction.MaxSteps)
        {
            ChangeSteps(steps.Count, [.. steps, new MultiStep()], isLong);
        }
    }

    /// <summary>選んだステップを消す(最後の 1 つは消さない。マルチをやめるときは動作を変える)。</summary>
    internal void RemoveMultiStep(bool isLong = false)
    {
        if (StepsOf(isLong) is { Count: > 1 } steps)
        {
            var part = PartOf(isLong);
            ChangeSteps(Math.Min(part, steps.Count - 2), [.. steps.Where((_, i) => i != part)], isLong);
        }
    }

    /// <summary>from のステップを to の所へ。動かしたステップを開く。</summary>
    internal void MoveMultiStep(int from, int to, bool isLong = false)
    {
        CommitTyping();
        if (StepsOf(isLong) is { } steps && from != to && from >= 0 && from < steps.Count && to >= 0 && to < steps.Count)
        {
            ChangeSteps(to, PanelEdit.Move(steps, from, to), isLong);
        }
    }

    /// <summary>そのステップの後の待ち。</summary>
    internal void SetStepDelay(int part, int ms, bool isLong = false)
    {
        if (StepsOf(isLong) is { } steps)
        {
            ChangeSteps(PartOf(isLong), [.. steps.Select((s, i) => i == part ? s with { DelayMs = ms } : s)], isLong, same: true);
        }
    }

    private IReadOnlyList<MultiStep>? StepsOf(bool isLong) => _draft is { } d ? (RootOf(d, isLong) as MultiAction)?.Steps : null;

    /// <summary>段を入れ替える。same は、開いている段が同じ物のままか(中身だけを直した)。別の段になるなら、番号が同じでも、欄を新しくする。</summary>
    private void ChangeSteps(int part, IReadOnlyList<MultiStep> steps, bool isLong, bool same = false)
    {
        PartOf(isLong) = part;
        if (!same)
        {
            (isLong ? Inspector.LongMulti : Inspector.Multi).Reset();
        }

        Apply(d => With(d, isLong, (MultiAction)RootOf(d, isLong)! with { Steps = [.. steps] }));
    }

    // ===== 作る・動かす・写す =====

    /// <summary>今のページで、指されたマス at か、次の空のマス(PanelEdit.FreeSlot)。</summary>
    internal (int Row, int Col)? FreeSlot((int Row, int Col)? at = null) => _host is { } host && CurrentPage is { } page ? PanelEdit.FreeSlot(host.Settings.Panel, page, at) : null;

    /// <summary>一覧で動作を選んだ: 選んでいる空のマスか、最初の空のマスに置く。</summary>
    private void PlaceAction(ActionItem item)
    {
        if ((_slot ?? FreeSlot()) is { } at)
        {
            CreateAt(at.Row, at.Col, item);
        }
        else
        {
            Say(Strings.Get("Paste_Full"));
        }
    }

    /// <summary>そのマスに、動作の既定の名前と色と記号でボタンを作って選び、右の欄の最初に決める所へフォーカスを置く。フォルダは、開く先のページも一緒に作る。</summary>
    internal void CreateAt(int row, int col, ActionItem item)
    {
        if (NewFolder(item, out var folder))
        {
            Create([new PanelButtonDef { Label = folder?.Name ?? item.Label, Color = item.Color, Icon = item.Icon, Live = item.Live, Action = WithVoice(item.Make(folder?.Id ?? DefaultPageId()), _host) }], row, col, folder);
            Inspector.FocusNeed();
        }
    }

    private void OnSlotApps(object sender, RoutedEventArgs e) => ShowSlotApps();

    /// <summary>空のマスの「開いているアプリから作る」の一覧を出す(場所を読めないアプリは選べない行)。</summary>
    internal void ShowSlotApps()
    {
        if (_host is { } host)
        {
            SlotApps.Open(host.WindowApps(), "Slot_FromAppNote", needPath: true);
        }
    }

    /// <summary>空のマスの「開いているアプリから作る」: 動いていれば前へ出す「開く」。名前は exe 名から拡張子を取った物、記号はアプリのアイコン。</summary>
    internal void CreateFromApp(string exe, string path)
    {
        if (_slot is { } at)
        {
            Create([ButtonOf(new OpenAction { Kind = "app", Target = path, FocusIfRunning = true }, LabelOfExe(exe))], at.Row, at.Col);
            Inspector.FocusNeed();
        }
    }

    private static PanelButtonDef ButtonOf(ButtonAction action, string label)
    {
        var item = ActionCatalog.Of(action)!;
        return new() { Label = label, Color = item.Color, Icon = action is OpenAction { Kind: "app" } ? PanelLimits.ExeIcon : item.Icon, Action = action };
    }

    /// <summary>エクスプローラーなどから落とした物をボタンにする。登録できない物(スクリプトの場所に使えない文字がある ほか)は置かずに、その理由を出す。</summary>
    internal void AddDropped(IReadOnlyList<ButtonAction> items, int row, int col)
    {
        CommitTyping(); // 外から落とした時は、欄からフォーカスが移らない
        var usable = items.Where(a => PanelRules.CheckAction(a) is null).ToList();
        if (usable.Count > 0)
        {
            Create(usable.Select(a => ButtonOf(a, PanelEdit.NameOf(a))), row, col);
            Board.FocusCell();
        }

        if (items.Count == 0)
        {
            Say(Strings.Get("Drop_Refused"));
        }
        else if (items.Select(a => PanelRules.CheckAction(a)).FirstOrDefault(code => code is not null) is { } code)
        {
            Say(ErrorText(code));
        }
    }

    /// <summary>
    /// ボタンを、そのマスから順に空いている所へ作り、最後の物を選ぶ(空きが足りなければ、置けた所まで)。1 回の「元に戻す」で全部戻る。
    /// まだ登録できない動作(行き先の無い「開く」など)は書きかけに入れ、端末へは押しても何も起きない仮の動作で出す。folder は、一緒に足すページ。
    /// </summary>
    private void Create(IEnumerable<PanelButtonDef> buttons, int row, int col, PanelPageDef? folder = null)
    {
        if (CurrentPage is not { } page || _host is not { } host)
        {
            return;
        }

        var (added, drafts, full, panel) = (new List<PanelButtonDef>(), _drafts, false, PanelEdit.AddPage(host.Settings.Panel, folder));
        foreach (var b in buttons)
        {
            if (PanelEdit.FreeSlot(panel, page with { Buttons = [.. page.Buttons, .. added] }, (row, col)) is not { } at)
            {
                full = true;
                break;
            }

            var made = b with { Id = PanelEdit.NewId(), Row = at.Row, Col = at.Col };
            if (PanelRules.CheckLooks(made) is not null || PanelRules.CheckAction(made.Action, panel) is not null)
            {
                drafts = drafts.SetItem(made.Id, made);
                made = made with { Action = PanelEdit.Blank(page.Id), Icon = made.Icon == PanelLimits.ExeIcon ? null : made.Icon };
            }

            added.Add(made);
        }

        if (added.Count > 0)
        {
            Save(p => PanelEdit.ReplacePage(PanelEdit.AddPage(p, folder), page.Id, pg => pg with { Buttons = [.. pg.Buttons, .. added] }), drafts);
            Select(added[^1].Id, null);
        }

        if (full)
        {
            Say(Strings.Get("Paste_Full"));
        }
    }

    /// <summary>ボタンを別のマスへ移す。行き先にボタンがあれば入れ替える。</summary>
    internal void MoveButton(string id, int row, int col)
    {
        CommitTyping();
        if (CurrentPage is not { } page || page.Buttons.FirstOrDefault(b => b.Id == id) is not { } moving || (moving.Row == row && moving.Col == col))
        {
            return;
        }

        Save(p => PanelEdit.ReplacePage(p, page.Id, pg => pg with
        {
            Buttons = [.. pg.Buttons.Select(b => b.Id == id ? b with { Row = row, Col = col }
                : b.Row == row && b.Col == col ? b with { Row = moving.Row, Col = moving.Col } : b)],
        }));
        if (_selectedId != id)
        {
            Select(id, null);
        }
    }

    /// <summary>Ctrl を押しながら引いた: 写しをそのマスに置く。</summary>
    internal void CopyButton(string id, int row, int col)
    {
        if (Take(id) is { } clip)
        {
            Place(clip, row, col);
        }
    }

    private Taken? Take(string? id)
    {
        CommitTyping();
        return CurrentPage is { } page && page.Buttons.FirstOrDefault(b => b.Id == id) is { } b ? new(b, _drafts.GetValueOrDefault(b.Id), page.Id) : null;
    }

    /// <summary>写しを置いて選ぶ。ID は新しく作り、書きかけも写す。</summary>
    private void Place(Taken clip, int row, int col)
    {
        if (_pageId is not { } pageId)
        {
            return;
        }

        var (copy, drafts) = (PanelEdit.Copy(clip.Saved, row, col), _drafts);
        if (clip.Draft is { } draft)
        {
            drafts = drafts.SetItem(copy.Id, PanelEdit.Copy(draft, row, col) with { Id = copy.Id });
            copy = PanelEdit.IsBlank(clip.Saved, copy.Action, clip.From) ? copy with { Action = PanelEdit.Blank(pageId) } : copy; // 仮の動作は、置いたページで何も起きない形に
        }

        Save(p => PanelEdit.AddButton(p, pageId, copy), drafts);
        Select(copy.Id, null);
    }

    /// <summary>選んでいる空のマス、ボタンの上なら次の空のマスに置く。空きが無ければ文を出す。</summary>
    private void PlaceNear(Taken clip)
    {
        if (FreeSlot(_slot ?? (_draft is { } d ? (d.Row, d.Col) : null)) is { } at)
        {
            Place(clip, at.Row, at.Col);
        }
        else
        {
            Say(Strings.Get("Paste_Full"));
        }
    }

    internal void CopySelected() => _clip = Take(_selectedId) ?? _clip;

    /// <summary>切る: 控えに取ってから消す(貼れるので、確かめは出さない)。</summary>
    internal void CutSelected()
    {
        if (Take(_selectedId) is { } clip)
        {
            _clip = clip;
            RemoveButton(clip.Saved);
        }
    }

    internal void Paste()
    {
        CommitTyping(); // 先に: 外で並びが変わっていれば、ここで控えも捨てる
        if (_clip is { } clip)
        {
            PlaceNear(clip);
        }
    }

    internal void DuplicateSelected()
    {
        if (Take(_selectedId) is { } clip)
        {
            PlaceNear(clip);
        }
    }

    private void OnDuplicate(object sender, RoutedEventArgs e) => DuplicateSelected();

    /// <summary>消して、空いたマスを選ぶ(そこから続けてキーで動ける)。固定ボタンで、ほかのページからも消えたなら、そう知らせる。</summary>
    private void RemoveButton(PanelButtonDef b)
    {
        if (_pageId is { } pageId)
        {
            var gone = ShownElsewhere(x => x.Button.Id == b.Id);
            if (!Save(p => PanelEdit.RemoveButton(p, pageId, b.Id)))
            {
                return; // 外で並びが変わっていて、消さなかった
            }

            Select(null, (b.Row, b.Col));
            if (gone)
            {
                SayDeleted(LabelOf(b), gone);
            }
        }
    }

    // ===== 下絵のキーとメニュー =====

    /// <summary>下絵にフォーカスがある時のキー(矢印のほか)。使ったら真。</summary>
    internal bool BoardCommand(Key key, ModifierKeys modifiers)
    {
        switch (key, modifiers)
        {
            case (Key.Enter, ModifierKeys.None):
                EnterSide();
                return true;
            case (Key.Delete, ModifierKeys.None) when _draft is not null:
                AskDeleteButton();
                return true;
            case (Key.C, ModifierKeys.Control):
                CopySelected();
                return true;
            case (Key.X, ModifierKeys.Control):
                CutSelected();
                break;
            case (Key.V, ModifierKeys.Control):
                Paste();
                break;
            case (Key.D, ModifierKeys.Control):
                DuplicateSelected();
                break;
            default:
                return false;
        }

        Board.FocusCell(); // 選びが動いたので、フォーカスも付いていく
        return true;
    }

    /// <summary>マスの右クリック(とメニューのキー)の中身。</summary>
    internal ContextMenu CellMenu()
    {
        var (any, pinned) = (_draft is not null, _draft is { Pinned: true });
        return MixerDesk.Menu(
            (Glyphs.Copy, Strings.Get("Tip_Copy"), any, CopySelected),
            (Glyphs.Cut, Strings.Get("Tip_Cut"), any, CutSelected),
            (Glyphs.Paste, Strings.Get("Tip_Paste"), _clip is not null, Paste),
            (Glyphs.Layers, Strings.Get("Btn_Copy"), any, DuplicateSelected),
            (pinned ? Glyphs.Unpin : Glyphs.Pin, Strings.Get(pinned ? "Mixer_Unpin" : "Pin_All"), any, () => SetPinned(!pinned)),
            (Glyphs.Delete, Strings.Get("Confirm_DeleteOk"), any, AskDeleteButton));
    }
}
