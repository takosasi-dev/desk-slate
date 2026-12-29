// パネルの編集の、固定ボタン(端末のどのページでも同じマスに出すボタン)の確かめ: 固定にする 2 つの道(欄のスイッチと、右クリックの一覧)・留め具の印・ほかのページの薄い絵・
// 薄いマスがただの空きと同じに動く事・元のボタンを開く・出ないページの訳・消した時の知らせ・写した物は固定でない事・描き直し。
// 道具(Hand…)は EditorKeysChecks.cs にある。どのページに出るかの決まりそのものは Core の PinnedTests が見るので、ここは、画面がそのとおりに見せるかを見る。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>開いているページのボタンを選び、欄のスイッチで固定にする・やめる(もうその通りなら触らない)。</summary>
    private static void PinSet(PanelEditor ed, string id, bool on = true)
    {
        ed.SelectButton(id);
        ed.UpdateLayout();
        if (ed.Inspector.PinCheck.IsChecked != on)
        {
            UiaToggle(ed.Inspector.PinCheck);
        }

        ed.UpdateLayout();
    }

    /// <summary>そのマスに、ほかのページの固定ボタン(字が label の鍵)が薄く出ているか。マスは空きのまま。</summary>
    private static bool PinFaint(PanelEditor ed, int row, int col, string label)
    {
        ed.UpdateLayout();
        var (cell, key) = (HandCell(ed, row, col), FindAll<KeyFace>(HandItem(ed, row, col)).Single());
        return cell is { Id: null, Look: null, IsEmpty: true, IsFaint: true, Pinned: false } && cell.Faint?.Label == label && key.Look == cell.Faint && key.Opacity is > 0 and < 0.6;
    }

    /// <summary>薄い絵の出ているマス(「行-列」を空白で並べた物)。page を渡せば、そのページを開いてから。</summary>
    private static string PinFaints(PanelEditor ed, string? page = null)
    {
        if (page is not null)
        {
            ed.OpenPage(page);
        }

        return string.Join(' ', ed.Board.Items.Where(c => c.IsFaint).Select(c => $"{c.Row}-{c.Col}"));
    }

    /// <summary>留め具の印が見えているマス。</summary>
    private static string PinMarks(PanelEditor ed)
    {
        ed.UpdateLayout();
        return string.Join(' ', ed.Board.Items.Where(c => Shown(FindAll<Border>(HandItem(ed, c.Row, c.Col)).Single(b => b.Name == "Pin"))).Select(c => $"{c.Row}-{c.Col}"));
    }

    /// <summary>欄の、出ないページの訳(出ていなければ空)。</summary>
    private static string PinMiss(PanelEditor ed)
    {
        ed.UpdateLayout();
        return Shown(ed.Inspector.PinMiss) ? ed.Inspector.PinMiss.Text : "";
    }

    /// <summary>欄の、出ても押す場所がずれるページの 1 行(行と列の数が違う)。</summary>
    private static string PinMoves(params string[] pages) => Strings.Format("Pin_Moves", string.Join(Strings.Get("Pin_Join"), pages));

    /// <summary>固定にする 2 つの道・印・読み上げ・ほかのページ(フォルダも)の薄い絵。どれも 1 回の「元に戻す」。</summary>
    private static void CheckPinSwitch(AppHost host, MainView view, PanelEditor ed)
    {
        var (side, mark, here) = (ed.Inspector, Strings.Get("Pin_Mark"), Strings.Format("Pin_Here", "A", "work"));
        bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);
        var steps = new HandSteps(host, ed);
        steps.Do("固定: (用意)会話のページをフォルダにする", () => ed.SetFolder("chat", on: true), () => host.Settings.Panel.Pages[2].Folder);
        ed.SelectButton("a");
        Layout(view);
        Check(Shown(side.PinCheck) && side.PinCheck.IsChecked == false && NameOf(side.PinCheck) == Strings.Get("Pin_All") && PinMiss(ed) == "" && PinMarks(ed) == "" && PinFaints(ed, "game") == "",
            "固定: 初めは切れていて、どこにも出ない(スイッチの読み上げの名前は、見出しの字)");

        ed.OpenPage("work");
        ed.SelectButton("a");
        steps.Do("固定: 欄のスイッチで入れる", () => UiaToggle(side.PinCheck), () => Saved(host, "a")?.Pinned == true && side.PinCheck.IsChecked == true && PinMiss(ed) == PinMoves("game", "chat") && host.Settings.Panel.Pages.SelectMany(p => p.Buttons).Count(b => b.Pinned) == 1);
        var own = HandCell(ed, 0, 0);
        Check(PinMarks(ed) == "0-0" && PinFaints(ed) == "" && own.Id == "a" && Has(own.Name, mark) && Has(own.Tip, mark) && !Has(HandCell(ed, 0, 1).Name, mark), $"固定: 自分のページでは、隅に留め具の印。読み上げの名前と ToolTip にも出る: {own.Name}");
        foreach (var page in new[] { "game", "chat" })
        {
            Check(PinFaints(ed, page) == "0-0" && PinFaint(ed, 0, 0, "A") && PinMarks(ed) == "", $"固定: ほかのページ({page})の同じマスに、薄く見える");
            var cell = HandCell(ed, 0, 0);
            Check(cell.Name.StartsWith(Strings.Get("Cell_Empty"), StringComparison.Ordinal) && Has(cell.Name, here) && Has(cell.Tip, here) && Has(cell.Tip, Strings.Get("Cell_EmptyTip")), $"固定: 薄いマスの名前は「空きのマス」のまま、どのページの何が出るかを添える({page}): {cell.Name}");
        }

        ed.OpenPage("work");
        ed.SelectButton("a");
        steps.Do("固定: 右クリックの一覧で外す", () => Choose(ed.CellMenu(), Strings.Get("Mixer_Unpin")), () => Saved(host, "a")?.Pinned == false && side.PinCheck.IsChecked == false && PinMarks(ed) == "");
        Check(PinFaints(ed, "game") == "" && PinFaints(ed, "chat") == "", "固定: 外すと、ほかのページからも消える");
        ed.OpenPage("work");
        ed.SelectButton("a");
        steps.Do("固定: 右クリックの一覧で入れる", () => Choose(ed.CellMenu(), Strings.Get("Pin_All")), () => Saved(host, "a")?.Pinned == true && side.PinCheck.IsChecked == true && PinMarks(ed) == "0-0");
        steps.Do("固定: スイッチで外す", () => UiaToggle(side.PinCheck), () => Saved(host, "a")?.Pinned == false && PinMarks(ed) == "");
        steps.Do("固定: もう一度入れる", () => UiaToggle(side.PinCheck), () => Saved(host, "a")?.Pinned == true);
        steps.Back("固定", ed.Undo, ed.Redo);
        ed.Undo();
        Check(ed.PageId == "work" && PinMarks(ed) == "" && PinFaints(ed, "game") == "", "固定: 戻すと、固定にしたページが開いて、どのページからも消えている");
        ed.Redo();
        Check(PinMarks(ed) == "0-0" && PinFaints(ed, "game") == "0-0", "固定: やり直すと、また出る");

        // 自分のページへ移るボタンは、ほかのページから戻る道になる: 「押しても何も起きません」の印を出さない
        ed.OpenPage("work");
        ed.CreateAt(1, 0, ActionCatalog.Get("page"));
        ed.ApplyCurrent(new PageAction { PageId = "work" });
        bool Warned() => Has(HandCell(ed, 1, 0).Status, Strings.Get("Page_Same"));
        var (was, said) = (Warned(), Shown(ed.Fields.PageError));
        UiaToggle(side.PinCheck);
        Check(was && !Warned(), "固定: 自分のページへ移るボタンを固定にすると、「何も起きません」の印が消える");
        Check(said && !Shown(ed.Fields.PageError), "固定: 自分のページへ移るボタンを固定にすると、欄の「何も起きません」も消える");

        // その動作を替えている途中も、ほかのページでは前のまま働く: 作りかけのボタンと取り違えない
        ed.SetKind("open");
        Check(Saved(host, ed.SelectedId) is { Pinned: true, Action: PageAction { PageId: "work" } } && ed.DraftText.Text == Strings.Get("Draft_Note") && Shown(ed.DraftDiscard), $"固定: 自分のページへ移る固定ボタンを替えている途中も、「何も起きません」とは言わず、やめて戻せる: {ed.DraftText.Text}");
        ed.CopySelected();
        ed.OpenPage("chat");
        ed.PickCell(1, 1);
        ed.Paste();
        Check(Saved(host, ed.SelectedId) is { Pinned: false, Action: PageAction { PageId: "work" } }, "固定: 替えている途中の固定ボタンを写しても、写しは元と同じページへ移る");

        // 固定で出る「開く」も、フォルダへ行く道に数える(chat を開くボタンは、行けないフォルダ game の中の物)
        ed.SetFolder("game", on: true);
        ed.OpenPage("game");
        ed.CreateAt(1, 1, ActionCatalog.Get("page"));
        ed.ApplyCurrent(new PageAction { PageId = "chat" });
        bool Lost(string id) => ed.PagesList.Rows.Single(r => r.Id == id).Lost;
        var lost = Lost("game") && Lost("chat");
        UiaToggle(side.PinCheck);
        Check(lost && Lost("game") && !Lost("chat"), "固定: 固定にした「開く」が普段のページにも出れば、そのフォルダは「開くボタンなし」でなくなる");
    }

    /// <summary>薄いマスは、ただの空きのマス: 押す・置く・引いて落とす・貼る・右クリック・キー。元のボタンは動かず、欄から開ける。</summary>
    private static void CheckPinSlot(AppHost host, MainView view, PanelEditor ed)
    {
        var bd = ed.Board;
        ed.SelectButton("c");
        ed.CopySelected();
        PinSet(ed, "a");
        ed.OpenPage("game");
        ed.CreateAt(1, 1);
        var mover = ed.SelectedId;
        var before = HandState(host);

        HandPress(ed, 0, 0);
        Check(HandState(host) == before && ed.SelectedId is null && Shown(ed.SlotFields) && Shown(ed.GalleryFields) && !Shown(ed.Inspector) && PinFaint(ed, 0, 0, "A"), "薄いマス: 押すと、空きのマスと同じ「ここに作る」が出る(押しただけでは作らない)");
        Check(Shown(ed.SlotPin) && ed.SlotPinText.Text == Strings.Format("Pin_Here", "A", "work") + "\n" + Strings.Get("Pin_HereNote"), $"薄いマス: 何が出るかと、置くとどうなるかを添える: {ed.SlotPinText.Text}");
        Layout(view);
        var tabs = HandTabs(ed.SideBody);
        Check(tabs.IndexOf(ed.SlotPinOpen) is >= 0 and var open && open < tabs.IndexOf(ed.SlotAppButton), "薄いマス: 「元のボタンを開く」も、Tab で上から順に回れる");
        Check(ed.CellMenu().Items.Cast<MenuItem>().Where(i => i.IsEnabled).Select(i => (string)i.Header).SequenceEqual([Strings.Get("Tip_Paste")]), "薄いマス: 右クリックでは、貼るだけができる");
        foreach (var (key, mod) in new[] { (Key.Delete, ModifierKeys.None), (Key.X, ModifierKeys.Control), (Key.D, ModifierKeys.Control), (Key.Right, ModifierKeys.Control) })
        {
            bd.BoardKey(key, mod);
        }

        bd.Press(HandMid(ed, 0, 0));
        bd.DragTo(HandMid(ed, 0, 1));
        var moving = bd.IsMoving;
        bd.Land();
        Check(!moving && HandState(host) == before && view.Overlay.Visibility != Visibility.Visible, "薄いマス: 消す・切る・複製・動かすキーも、引くのも、元のボタンに効かない");
        var (hover, face, plus) = (HandItem(ed, 0, 0), FindAll<KeyFace>(HandItem(ed, 0, 0)).Single(), FindAll<TextBlock>(HandItem(ed, 0, 0)).Single(t => t.Name == "Plus"));
        var hidden = plus.Opacity == 0;
        PinHover(hover, on: true);
        Check(hidden && plus.Opacity == 1 && face.Opacity is > 0 and < 0.2, "薄いマス: マウスを乗せると、絵はもっと薄くなって、置ける印の「+」が出る");
        PinHover(hover, on: false);
        ed.PickCell(0, 1);
        Check(Shown(ed.SlotFields) && !Shown(ed.SlotPin) && PinFaint(ed, 0, 0, "A"), "何も出ない空きのマスでは、その案内は無い");

        void Put(string what, Action act, Func<PanelButtonDef, bool> ok)
        {
            act();
            ed.UpdateLayout();
            Check(HandAt(host, ed, 0, 0) is { Pinned: false } b && ok(b) && HandCell(ed, 0, 0) is { IsFaint: false, Faint: null, Look: { } look } cell && cell.Id == b.Id && look.Label == b.Label, $"薄いマス: {what}と、ただの空きと同じに置ける(薄い絵は、置いた鍵に替わる)");
            Check(Saved(host, "a") is { Row: 0, Col: 0, Label: "A", Pinned: true } && host.Settings.Panel.Pages[0].Buttons.Count == 3, $"薄いマス: {what}: 元のボタンはそのまま");
            ed.Undo();
            Check(HandState(host) == before && PinFaint(ed, 0, 0, "A"), $"薄いマス: {what}: 戻すと、また薄く見える");
        }

        Put("一覧の行を押す", () =>
        {
            ed.PickCell(0, 0);
            Click(HandRow(ed.Gallery, "next"));
        }, b => b.Action is MediaAction { Command: "next" } && b.Id == ed.SelectedId);
        Put("一覧から引いて落とす", () =>
        {
            ed.SelectNothing();
            bd.BeginPlace(ActionCatalog.Get("lock"), new Point(-300, 40));
            bd.DragTo(HandMid(ed, 0, 0));
            bd.Land();
        }, b => b.Action is PowerAction { Command: "lock" });
        Put("ボタンを引いて落とす", () => HandDrag(ed, (1, 1), (0, 0)), b => b.Id == mover && HandAt(host, ed, 1, 1) is null);
        Put("Ctrl を押しながら引いて落とす", () => HandDrag(ed, (1, 1), (0, 0), copy: true), b => b.Id != mover && HandAt(host, ed, 1, 1)?.Id == mover);
        Put("貼る", () =>
        {
            ed.PickCell(0, 0);
            Choose(ed.CellMenu(), Strings.Get("Tip_Paste"));
        }, b => b.Label == "C" && b.Id != "c");
        Put("アドレスを落とす", () => bd.DropData(new DataObject(DataFormats.UnicodeText, "https://example.com/"), HandMid(ed, 0, 0)), b => b.Action is OpenAction { Kind: "url" });

        ed.PickCell(0, 0);
        ed.UpdateLayout();
        Check(HandGoes(view, () => Click(ed.SlotPinOpen)) is ListBoxItem { DataContext: PanelCell { Id: "a" } } && ed.PageId == "work" && ed.SelectedId == "a" && Shown(ed.Inspector) && HandState(host) == before, "「元のボタンを開く」で、元のページのそのボタンが開き、フォーカスもそのマスへ行く");
    }

    /// <summary>出ないページの訳: マスが無い・別のボタンがある・先の固定がある。出ても、行と列の数が違えば押す場所がずれる事。同じ訳のページは 1 行に。書きかけの間は、登録した時にどうなるかを見せる。</summary>
    private static void CheckPinMiss(AppHost host, MainView view, PanelEditor ed)
    {
        var side = ed.Inspector;
        static string Why(PinState state, params string[] pages) => Strings.Format("Pin_" + state, string.Join(Strings.Get("Pin_Join"), pages));
        PinSet(ed, "c"); // 2 行 3 列目
        Check(PinMiss(ed) == Why(PinState.NoCell, "game") + "\n" + PinMoves("chat") && PinFaints(ed, "game") == "" && PinFaints(ed, "chat") == "1-2", $"出ない訳: 同じマスが無い。行と列の数が違うページでは、場所がずれる: {PinMiss(ed)}");

        ed.CreateAt(1, 2);
        ed.CopyPage("chat");
        var (copy, name) = (ed.PageId!, HandPage(host, ed).Name);
        Check(PinFaints(ed) == "" && PinFaints(ed, "chat") == "", "自分のボタンを置いたページには、薄い絵が出ない");
        ed.OpenPage("work");
        ed.SelectButton("c");
        Check(PinMiss(ed) == Why(PinState.NoCell, "game") + "\n" + Why(PinState.Taken, "chat", name), $"出ない訳: 別のボタンがある。同じ訳のページは 1 行に並べる: {PinMiss(ed)}");

        PinSet(ed, "a");
        ed.OpenPage("game");
        ed.CreateAt(0, 0);
        var later = ed.SelectedId!;
        UiaToggle(side.PinCheck);
        Check(PinMiss(ed) == Why(PinState.Taken, "work") + "\n" + Why(PinState.Earlier, "chat", name), $"出ない訳: 先のページの固定ボタンが出る: {PinMiss(ed)}");
        ed.OpenPage("chat");
        Check(PinFaint(ed, 0, 0, "A"), "同じマスに固定が 2 つなら、先のページの物が薄く見える");
        ed.MovePage(1, 0);
        Check(PinFaint(ed, 0, 0, Saved(host, later)!.Label), "ページの並びを替えると、先になった方に替わる");
        ed.Undo();

        // 書きかけ: 登録できるまで、保存もしないし、ほかのページにも出さない。訳は、登録した時の物
        ed.OpenPage("chat");
        ed.CreateAt(2, 2, ActionCatalog.Get("openUrl"));
        var fresh = ed.SelectedId!;
        UiaToggle(side.PinCheck);
        Check(Saved(host, fresh) is { Pinned: false } && ed.Draft is { Pinned: true } && side.PinCheck.IsChecked == true && PinMarks(ed) == "" && PinMiss(ed) == Why(PinState.NoCell, "work", "game"), $"書きかけのボタンは、登録するまで固定にならない(行と列の数が同じページの事は、書かない): {PinMiss(ed)}");
        Check(PinFaints(ed, copy) == "0-0", "書きかけの固定は、ほかのページに出さない");
        ed.OpenPage("chat");
        ed.SelectButton(fresh);
        Check(ed.DraftText.Text == Strings.Get("Draft_NoteNew") && !Shown(ed.DraftDiscard), "作ったばかりの書きかけは、固定のスイッチを入れても、まだ押しても何も起きない");
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "https://example.com/" } });
        Check(Saved(host, fresh) is { Pinned: true } && PinMarks(ed) == "2-2" && PinFaints(ed) == "0-0", "登録できると、一緒に固定になる");
        Check(PinFaints(ed, copy) == "0-0 2-2" && PinMarks(ed) == "", "マスを使い回す同じ形のページへ替えても、印は残らず、薄い絵に替わる");
        Check(PinFaints(ed, "chat") == "0-0" && PinMarks(ed) == "2-2" && HandCell(ed, 2, 2) is { Faint: null, Pinned: true }, "戻っても、薄い絵は残らない");
        PinSet(ed, fresh, on: false);
        Check(PinMiss(ed) == "" && PinMarks(ed) == "", "固定をやめると、訳も消える");

        // 固定にしたフォルダの中の「戻る」は、どのページから開いても、作ったページへ移る: その鍵がある時だけ、そう言う
        ed.OpenPage("game");
        ed.CreateAt(1, 1, ActionCatalog.Get("folder"));
        var (opens, inside, back) = (ed.SelectedId!, host.Settings.Panel.Pages[^1].Id, Strings.Format("Pin_Back", Strings.Get("Icon_back"), "game"));
        var quiet = PinMiss(ed) == "";
        UiaToggle(side.PinCheck);
        Check(quiet && PinMiss(ed).EndsWith("\n" + back, StringComparison.Ordinal), $"固定にしたフォルダ: 中の「戻る」の行き先を 1 行書く: {PinMiss(ed)}");
        ed.OpenPage(inside);
        ed.SelectButton(HandPage(host, ed).Buttons.Single().Id);
        ed.CutSelected();
        ed.OpenPage("game");
        ed.SelectButton(opens);
        Check(PinMiss(ed) is { Length: > 0 } rest && !rest.Contains(back, StringComparison.Ordinal), "固定にしたフォルダ: 中に「戻る」が無ければ、その行も無い");
        ed.OpenPage(inside);
        ed.CreateAt(1, 0, ActionCatalog.Get("page"));
        ed.ApplyCurrent(new PageAction { PageId = inside });
        UiaToggle(side.PinCheck);
        Check(PinMiss(ed) == PinMoves("work", "chat", name), $"フォルダの中に置いた、そのフォルダを開く固定ボタン: 自分を「戻る」に数えない: {PinMiss(ed)}");
    }

    /// <summary>消した時の知らせ(ほかのページからも消えた事と、元に戻す)。出ていなかった物・固定でない物では言わない。</summary>
    private static void CheckPinGone(AppHost host, MainView view, PanelEditor ed)
    {
        string Toast() => Shown(ed.Toast) ? ed.ToastText.Text : "";
        static string Gone(string name) => Strings.Format("Page_Deleted", name) + "\n" + Strings.Get("Pin_Gone");
        PinSet(ed, "a");
        var before = HandState(host);
        Click(ed.DeleteButtonButton);
        Click(view.OverlayOk);
        Check(Saved(host, "a") is null && Toast() == Gone("A") && Shown(ed.ToastUndo) && Shown(ed.SlotFields), $"固定ボタンを消すと、ほかのページからも消えた事を知らせる: {Toast()}");
        Click(ed.ToastUndo);
        Check(HandState(host) == before && PinMarks(ed) == "0-0" && Toast() == "", "知らせの「元に戻す」で、固定のまま戻る");

        ed.SelectButton("a");
        ed.CutSelected();
        Check(Toast() == Gone("A") && PinFaints(ed, "game") == "", $"切った時も同じ: {Toast()}");
        ed.Undo();
        ed.SelectButton("c");
        ed.CutSelected();
        Check(Saved(host, "c") is null && Toast() == "", "固定でないボタンを消した時は、何も言わない");
        ed.Undo();

        ed.OpenPage("chat");
        ed.CreateAt(1, 2);
        ed.OpenPage("work");
        PinSet(ed, "c");
        Check(Strings.Get("Pin_All").Contains(Strings.Get("Pin_Mark"), StringComparison.CurrentCultureIgnoreCase), $"固定の印の言葉は「固定」だけ: どこにも出ていない時に、ほかのページにも出るとは言わない: {HandCell(ed, 1, 2).Name}");
        ed.CutSelected();
        Check(Saved(host, "c") is null && Toast() == "", "ほかのページに 1 つも出ていなかった固定ボタンでも、言わない");
        ed.Undo();

        before = HandState(host);
        ed.RemovePage("work");
        Check(host.Settings.Panel.Pages.All(p => p.Id != "work") && Toast() == Gone("work") && Shown(ed.ToastUndo) && PinFaints(ed) == "", $"固定ボタンのあるページを消した時も: {Toast()}");
        ed.Undo();
        Check(HandState(host) == before && PinFaints(ed, "game") == "0-0", "戻すと、ほかのページにもまた出る");
        ed.RemovePage("game");
        Check(Toast() == Strings.Format("Page_Deleted", "game"), "固定ボタンの無いページなら、今までと同じ知らせ");

        // 確かめを見ている間に外で並びが変わった(描き直しは、まだ来ていない): 前の並びを見て頼んだ物は消さないので、消したとも言わない
        void Outside(string name) => Await(host.ApplySettingsAsync(s => s with { Panel = PanelEdit.ReplacePage(s.Panel, "chat", p => p with { Name = name }) }));
        ed.OpenPage("work");
        ed.SelectButton("a");
        Click(ed.DeleteButtonButton);
        Outside("外で 1 回");
        Click(view.OverlayOk);
        Check(Saved(host, "a") is { Pinned: true } && Toast() == "", $"外で並びが変わって消さなかった固定ボタンを、消したと言わない: {Toast()}");
        Outside("外で 2 回");
        ed.RemovePage("work");
        Check(Saved(host, "a") is { Pinned: true } && Toast() == "", $"外で並びが変わって消さなかったページを、消したと言わない: {Toast()}");
    }

    /// <summary>
    /// マスを選ばずに置く時は、固定ボタンの出るマスを避ける(埋めると、そのページだけ、固定が黙って消える): 一覧の行・複製・ボタンを選んだままの貼り付け・塞がったマスへ引いた物・
    /// いくつも落とした時の 2 つ目・新しいフォルダの「戻る」。ほかに空きが無い時だけ使う。薄いマスを指した時に置ける事は、CheckPinSlot が見る。
    /// </summary>
    private static void CheckPinFree(AppHost host, MainView view, PanelEditor ed)
    {
        PinSet(ed, "a"); // 1 行 1 列目
        ed.OpenPage("chat");
        ed.CreateAt(2, 2);
        var last = ed.SelectedId!;
        void Free(string what, string at, Action act)
        {
            act();
            var made = string.Join(' ', HandPage(host, ed).Buttons.Where(b => b.Id != last).Select(b => $"{b.Row}-{b.Col}"));
            Check(made == at && PinFaints(ed) == "0-0", $"固定の出るマスを避けて置く: {what}: {made}(薄い絵 {PinFaints(ed)})");
            ed.Undo();
        }

        Free("何も選ばずに一覧の行を押す", "0-1", () =>
        {
            ed.SelectNothing();
            Click(HandRow(ed.Gallery, "next"));
        });
        Free("最後のマスのボタンの複製", "0-1", () =>
        {
            ed.SelectButton(last);
            ed.DuplicateSelected();
        });
        Free("ボタンを選んだまま貼る", "0-1", () =>
        {
            ed.SelectButton(last);
            ed.CopySelected();
            ed.Paste();
        });
        Free("塞がったマスへ、一覧から引いて落とす", "0-1", () =>
        {
            ed.Board.BeginPlace(ActionCatalog.Get("lock"), new Point(-300, 40));
            ed.Board.DragTo(HandMid(ed, 2, 2));
            ed.Board.Land();
        });
        Free("2 つ落とした物の 2 つ目", "2-1 0-1", () => ed.Board.DropData(new DataObject(DataFormats.FileDrop, new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) }), HandMid(ed, 2, 1)));

        ed.OpenPage("work");
        ed.CreateAt(1, 0, ActionCatalog.Get("folder"));
        var folder = host.Settings.Panel.Pages[^1];
        Check(folder is { Folder: true, Buttons: [{ Row: 0, Col: 1, Icon: "back" }] } && PinFaints(ed, folder.Id) == "0-0", $"固定の出るマスを避けて置く: 新しいフォルダの「戻る」(固定は、フォルダの中にも出る): {folder.Buttons[0].Row}-{folder.Buttons[0].Col}");

        ed.OpenPage("game");
        foreach (var (row, col) in new[] { (0, 1), (1, 0), (1, 1) })
        {
            ed.CreateAt(row, col);
        }

        ed.SelectNothing();
        Click(HandRow(ed.Gallery, "next"));
        Check(HandAt(host, ed, 0, 0)?.Action is MediaAction { Command: "next" } && PinFaints(ed) == "", "ほかに空きが無ければ、固定の出るマスに置く");
    }

    /// <summary>写した物は固定にしない(同じマスを取り合うだけになる): 複製・Ctrl で引く・貼る・ページの写し。書きかけの中の固定も。動かした物は、固定のまま。</summary>
    private static void CheckPinCopy(AppHost host, MainView view, PanelEditor ed)
    {
        PinSet(ed, "a");
        HandDrag(ed, (0, 0), (1, 1));
        Check(Saved(host, "a") is { Row: 1, Col: 1, Pinned: true } && PinMarks(ed) == "1-1" && PinFaints(ed, "chat") == "1-1", "動かした固定ボタンは固定のままで、ほかのページでも同じマスへ動く");
        ed.Undo();
        ed.OpenPage("work");
        ed.SelectButton("a");
        void Plain(string what, Action act)
        {
            act();
            Check(ed.SelectedId is not "a" and { } id && Saved(host, id) is { Label: "A", Pinned: false } && Saved(host, "a") is { Pinned: true }, $"写し: {what}は、固定にならない(元は固定のまま)");
        }

        Plain("複製", ed.DuplicateSelected);
        Plain("Ctrl を押しながら引いた物", () => HandDrag(ed, (0, 0), (1, 0), copy: true));
        ed.SelectButton("a");
        ed.CopySelected();
        ed.PickCell(1, 1);
        Plain("貼った物", ed.Paste);
        ed.SelectButton("a");
        ed.CutSelected();
        ed.OpenPage("chat");
        ed.PickCell(2, 2);
        ed.Paste();
        Check(HandAt(host, ed, 2, 2) is { Label: "A", Pinned: false }, "写し: 切って貼った物も、固定でない");
        ed.Undo();
        ed.Undo();

        ed.OpenPage("work");
        ed.SelectButton("c");
        ed.Apply(d => d with { Pinned = true, Action = new OpenAction { Kind = "url", Target = "ftp://example.com/" } });
        ed.CopyPage("work");
        Check(HandPage(host, ed).Buttons.Count == host.Settings.Panel.Pages[0].Buttons.Count && HandPage(host, ed).Buttons.All(b => !b.Pinned) && Saved(host, "a") is { Pinned: true }, "写し: 写したページのボタンは、どれも固定でない");
        ed.SelectButton(HandAt(host, ed, 1, 2)!.Id);
        Check(ed.Draft is { Pinned: false, Action: OpenAction }, "写し: 書きかけの中の固定も外す");
    }

    /// <summary>小さい窓で見る 6 行のページの低い鍵でも、留め具の印は、ラベルに掛からない(つまみの下の線は、端だけなら掛かってよい)。</summary>
    private static void CheckPinLow(AppHost host, MainView view, PanelEditor ed)
    {
        Await(host.ApplySettingsAsync(host.Settings with { Panel = PinSamplePanel() }));
        view.Refresh();
        ed.OpenPage("page-full");
        foreach (var (width, height) in new[] { (1040, 800), (900, 600), (1600, 1000) })
        {
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            view.UpdateLayout();
            Pump();
            view.UpdateLayout();
            var worst = ed.Board.Items.Where(c => c.Pinned).Max(c =>
            {
                var (face, pin) = (FindAll<KeyFace>(HandItem(ed, c.Row, c.Col)).Single(), FindAll<Border>(HandItem(ed, c.Row, c.Col)).Single(b => b.Name == "Pin"));
                var (scale, inside) = (face.ActualWidth / c.Dp.Width, face.Inside);
                var both = Rect.Intersect(pin.TransformToVisual(face).TransformBounds(new Rect(pin.RenderSize)), new Rect(inside.X * scale, inside.Y * scale, inside.Width * scale, inside.Height * scale));
                return both.IsEmpty ? 0 : Math.Min(both.Width, both.Height);
            });
            Check(worst < 4, $"留め具の印: {width}x{height} の窓で、6 行 8 列の鍵の字に掛からない(重なり {worst:0.0} px、マスの高さ {ed.Board.Items[0].Box.Height:0} px)");
        }
    }

    /// <summary>描き直しで、薄いマスの選び・打ちかけ・部品がそのまま残る。薄い絵も「点いている時」の見た目に替わる。打ちかけのまま固定にしても、字は残る。</summary>
    private static void CheckPinRedraw(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("b");
        ed.Apply(d => d with { Action = (ToggleAction)d.Action with { LabelB = "B の側" } });
        PinSet(ed, "b");
        ed.OpenPage("game");
        var off = PinFaint(ed, 0, 1, "B");
        ed.Board.LitView.IsChecked = true;
        var on = PinFaint(ed, 0, 1, "B の側");
        ed.Board.OffView.IsChecked = true;
        Check(off && on && PinFaint(ed, 0, 1, "B"), "描き直し: 薄い絵も、「点いている時」に合わせて替わる");

        ed.PickCell(0, 1);
        FocusOn(ed.Gallery.FilterBox);
        ed.Gallery.FilterBox.Text = "v";
        Layout(view);
        var (parts, drawn) = (FindAll<FrameworkElement>(ed).ToList(), FindAll<KeyFace>(ed).Sum(f => f.Drawn));
        for (var i = 0; i < 3; i++)
        {
            ed.Refresh(force: true);
            view.Refresh();
            view.UpdateLayout();
            Pump();
        }

        Check(ed.Gallery.FilterBox.Text == "v" && HandFocus(view) == ed.Gallery.FilterBox && Shown(ed.SlotPin) && ed.Board.Cells.SelectedItem == HandCell(ed, 0, 1), "描き直し: 薄いマスの選びも、絞り込みに打った字も残る");
        Check(FindAll<FrameworkElement>(ed).SequenceEqual(parts) && FindAll<KeyFace>(ed).Sum(f => f.Drawn) == drawn, "描き直し: 部品を作り直さず、変わらない鍵は描かない");

        ed.OpenPage("work");
        ed.SelectButton("a");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "打ちかけ";
        ed.Refresh(force: true);
        Check(ed.LabelBox.Text == "打ちかけ" && ed.SelectedId == "a" && ed.Inspector.PinCheck.IsChecked == false, "描き直し: ボタンの欄の打ちかけも残る");
        Choose(ed.CellMenu(), Strings.Get("Pin_All"));
        Check(Saved(host, "a") is { Label: "打ちかけ", Pinned: true }, "打ちかけのまま、右クリックの一覧で固定にしても、打った字が入る");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
    }
}
