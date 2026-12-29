// パネルの編集の「長く押した時」の確かめ: 札 3 つ・押している間だけ押すキーとの組み合わせ・片方だけの書きかけ・マルチの段・写しと元に戻す・承認(INV-6)・試す・読み上げの名前。
// 道具(Hand…)は EditorKeysChecks.cs にある。スクリプトは一時フォルダに書くだけで、動かさない(「試す」だけは別の偽の口で受けて、動いた物を数える)。
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static RadioButton LongTab(PanelEditor ed, LongMode mode) => ed.Inspector.LongModes.Children.OfType<RadioButton>().Single(r => (string)r.Tag == mode.ToString());

    /// <summary>選んである札(いつも 1 つ)。</summary>
    private static LongMode LongShown(PanelEditor ed) => Enum.GetValues<LongMode>().Single(m => LongTab(ed, m).IsChecked == true);

    private static void LongPick(PanelEditor ed, LongMode mode)
    {
        LongTab(ed, mode).IsChecked = true;
        ed.UpdateLayout();
    }

    /// <summary>長く押した時の動作を、札と一覧で選ぶ。フォーカスの行き先を返す。</summary>
    private static object? LongChoose(MainView view, PanelEditor ed, string key)
    {
        var root = ed.Inspector.LongRoot;
        LongPick(ed, LongMode.Action);
        if (!Shown(root.GalleryBox))
        {
            Click(root.ChangeButton);
            ed.UpdateLayout();
        }

        var at = HandGoes(view, () => Click(HandRow(root.Gallery, key)));
        ed.UpdateLayout();
        return at;
    }

    /// <summary>札: 「別の動作」は一覧で選ぶまで何も変えない・やめれば元の札へ・替えて戻しても前の物が残る・1 つずつ元に戻せる・ほかのボタンには出ない。</summary>
    private static void CheckLongTabs(AppHost host, MainView view, PanelEditor ed)
    {
        var side = ed.Inspector;
        var root = side.LongRoot;
        PanelButtonDef A() => Saved(host, "a")!;
        ed.SelectButton("a");
        Layout(view);
        var first = HandState(host);
        Check(LongShown(ed) == LongMode.None && side.LongModes.IsEnabled && HandCell(ed, 0, 0).Look is { Long: false }
            && !new UIElement[] { root, side.LongMulti, side.LongNote, side.LongError, ed.TryLongButton }.Any(Shown), "長く押した時は「なし」から始まる(欄も「長い方を試す」も鍵の印も無い)");

        Check(HandGoes(view, () => LongPick(ed, LongMode.Action)) == root.Gallery.FilterBox && LongShown(ed) == LongMode.Action && HandState(host) == first && !ed.CanUndo, "「別の動作」を押すと、一覧が開いて絞り込みの欄へ(選ぶまでは何も変えない)");
        Check(root.Gallery.Rows.Select(r => r.Item.Key).Order().SequenceEqual(ActionCatalog.All.Select(i => i.Key).Except(["toggle", "hold", "micHold", "timer", "stopwatch", "counter", "volDial", "balance", "keyDial", "folder"]).Order()) && Shown(root.Gallery.LongNote), "一覧には、トグル・押し方に自分の意味がある物・フォルダが無く、その断りがある");
        ed.Refresh(force: true);
        ed.UpdateLayout();
        Check(Shown(root.Gallery) && LongShown(ed) == LongMode.Action, "選んでいる間に描き直しても、一覧は閉じない");
        Check(view.CloseOverlay() && LongShown(ed) == LongMode.None && HandFocus(view) == LongTab(ed, LongMode.None) && !Shown(root) && HandState(host) == first && !ed.CanUndo, "Esc でやめると、フォーカスごと元の札へ戻る");
        LongPick(ed, LongMode.Action);
        FocusOn(ed.LabelBox);
        root.CloseGallery();
        Check(LongShown(ed) == LongMode.None && HandFocus(view) == ed.LabelBox, "ほかの欄にいる間に閉じても、フォーカスは動かさない");
        LongPick(ed, LongMode.Action);
        LongPick(ed, LongMode.None);
        Check(!Shown(root) && HandState(host) == first && !ed.CanUndo, "選ばずに「なし」へ戻しても、何も変わらない");
        LongPick(ed, LongMode.Action);
        ed.SelectButton("c");
        Check(!Shown(root) && LongShown(ed) == LongMode.None, "選んでいる途中でほかのボタンを選ぶと、一覧は閉じる");

        ed.SelectButton("a");
        var steps = new HandSteps(host, ed);
        steps.Do("一覧で選ぶと入る(名前・色・記号と、普段の動作は変わらない)", () => LongChoose(view, ed, "next"),
            () => A() is { Label: "A", Color: "blue", Icon: "play", LongOnly: false, Action: MediaAction { Command: "playPause" }, LongAction: MediaAction { Command: "next" } });
        var (cell, mark) = (HandCell(ed, 0, 0), Strings.Format("Long_Mark", Strings.Get("Act_next")));
        Check(cell.Look is { Long: true } && side.Preview.Look is { Long: true } && cell.Name.EndsWith(", " + mark, StringComparison.Ordinal) && cell.Tip.Contains(mark, StringComparison.Ordinal) && NameOf(HandItem(ed, 0, 0)) == cell.Name, $"鍵に印が付き、読み上げの名前と ToolTip に「{mark}」: {cell.Name}");
        Check(Shown(ed.TryLongButton) && Shown(root.MediaFields) && !Shown(root.Gallery), "欄と「長い方を試す」が出る");
        steps.Do("「長く押した時だけ」", () => LongPick(ed, LongMode.Only), () => A() is { LongOnly: true, LongAction: null, Action: MediaAction { Command: "playPause" } });
        Check(Shown(side.LongNote) && side.LongNote.Text == Strings.Get("Long_OnlyNote") && !Shown(root) && !Shown(ed.TryLongButton) && cell.Look is { Long: true }
            && cell.Name.EndsWith(", " + Strings.Get("Long_Only"), StringComparison.Ordinal) && cell.Tip.Contains(Strings.Get("Long_Only"), StringComparison.Ordinal), $"「長く押した時だけ」の説明と、鍵の言葉: {cell.Name}");
        steps.Do("「なし」", () => LongPick(ed, LongMode.None), () => HandState(host) == first && !Shown(side.LongNote) && cell.Look is { Long: false } && !cell.Tip.Contains(Strings.Get("Long_Only"), StringComparison.Ordinal));
        steps.Do("「別の動作」へ戻すと、前に選んだ物がそのまま戻る", () => LongPick(ed, LongMode.Action), () => A().LongAction is MediaAction { Command: "next" } && !Shown(root.Gallery) && Shown(root.MediaFields));
        steps.Do("長い方の欄で直す", () => Pick(root.MediaBox, "prev"), () => A() is { Action: MediaAction { Command: "playPause" }, LongAction: MediaAction { Command: "prev" } });
        steps.Do("長い方の「変える」で選び直す", () => LongChoose(view, ed, "page"), () => A() is { Label: "A", Icon: "play", LongAction: PageAction { PageId: "game" } } && Shown(root.PageFields));
        steps.Back("長く押した時", ed.Undo, ed.Redo);

        // 替える前の中身は、普段の方と長い方で別々に覚える
        ed.ApplyCurrent(new OpenAction { Kind = "url", Target = "https://example.com/long" }, isLong: true);
        LongChoose(view, ed, "next");
        ed.SetKind("open");
        Check(ed.Draft?.Action is OpenAction { Target.Length: 0 }, "長い方に書いた行き先は、普段の動作には出さない");
        ed.DiscardDraft();
        LongChoose(view, ed, "openUrl");
        Check(A().LongAction is OpenAction { Target: "https://example.com/long" }, "長い方で動作を選び直すと、前に書いた行き先が戻る");
        ed.SelectButton("c");
        LongPick(ed, LongMode.Action);
        Check(Shown(root.Gallery) && Saved(host, "c") is { LongAction: null }, "覚えた動作は、ほかのボタンには出さない");
        ed.Undo();
        Check(!Shown(root.Gallery) && LongShown(ed) == LongMode.None, "選んでいる途中で元に戻すと、一覧は閉じる");
    }

    /// <summary>押している間だけ押すキーとの組み合わせ: 無ければ札の代わりに理由を出す。あるまま替えたら、黙って消さずに書きかけに残し、「なし」で直せる。</summary>
    private static void CheckLongHold(AppHost host, MainView view, PanelEditor ed)
    {
        var side = ed.Inspector;
        PanelButtonDef C() => Saved(host, "c")!;
        ed.SelectButton("c");
        Layout(view);
        ed.SetKind("hold");
        ed.UpdateLayout();
        Check(C().Action is KeysAction { Hold: true } && !Shown(side.LongModes) && Shown(side.LongNote) && side.LongNote.Text == Strings.Get("Err_long_hold") && !Shown(side.LongError), "押している間だけ押すキーのボタンでは、札の代わりに理由が出る");
        ed.Undo();
        ed.UpdateLayout();
        Check(Shown(side.LongModes) && !Shown(side.LongNote), "戻せば、また選べる");

        foreach (var mode in new[] { LongMode.Action, LongMode.Only })
        {
            ed.Apply(d => d with { LongAction = mode == LongMode.Action ? new MediaAction { Command = "next" } : null, LongOnly = mode == LongMode.Only });
            var kept = HandState(host);
            ed.SetKind("hold");
            Check(HandState(host) == kept && ed.Draft?.Action is KeysAction { Hold: true } && HandCell(ed, 1, 2).Unsaved && Shown(ed.DraftNote) && Shown(side.LongError) && side.LongError.Text == Strings.Get("Err_long_hold") && Shown(side.LongModes) && LongShown(ed) == mode,
                $"{mode}: あるまま押している間だけにすると、赤い文を出して書きかけに残す(長い方を黙って消さない)");
            Check(HandGoes(view, () => Click(ed.DraftFix)) == LongTab(ed, mode), $"{mode}: 「直す所へ」で札へ");
            FocusOn(LongTab(ed, LongMode.None));
            LongPick(ed, LongMode.None);
            Check(HandFocus(view) == side.Root.ChangeButton, $"{mode}: 「なし」を選ぶと札が畳まれるので、フォーカスは「変える」へ");
            Check(C() is { Action: KeysAction { Hold: true }, LongAction: null, LongOnly: false } && !HandCell(ed, 1, 2).Unsaved && !Shown(side.LongError) && !Shown(side.LongModes), $"{mode}: 「なし」を選ぶと、そのまま保存する");
            ed.Undo();
            ed.Undo();
            ed.Undo();
            Check(C() is { Action: KeysAction { Hold: false }, LongAction: null, LongOnly: false } && !HandCell(ed, 1, 2).Unsaved, $"{mode}: 3 回で元に戻る");
        }

        ed.SelectButton("a");
        LongPick(ed, LongMode.Action);
        var choosing = Shown(side.LongRoot.GalleryBox);
        ed.SetKind("hold");
        side.Root.AddStep(new KeyStep { Mods = [], Key = "F9" });
        Check(choosing && !Shown(side.LongRoot) && LongShown(ed) == LongMode.None && !Shown(side.LongModes) && Saved(host, "a")?.Action is KeysAction { Hold: true }, "選んでいる途中で普段の動作をそのキーにすると、一覧は閉じる");
        ed.SelectButton("c");
        Check(LongChoose(view, ed, "keys") == side.LongRoot.CaptureButton && Shown(side.LongRoot.KeysFields) && !Shown(side.LongRoot.HoldCheck), "長い方のキーには、押している間だけの入切が無い(キーの登録へ進む)");
        side.LongRoot.AddStep(new KeyStep { Mods = ["ctrl"], Key = "V" });
        Check(C() is { Action: KeysAction { Steps: [{ Key: "C" }] }, LongAction: KeysAction { Hold: false, Steps: [{ Key: "V" }] } }, "長い方のキーを登録できる");
    }

    /// <summary>長い方だけが登録できない間は、普段の動作と見た目は保存する。普段の動作が登録できない間は、長い方も待つ。直す所へは、誤りのある方へ。読めない動作は消さない。</summary>
    private static void CheckLongDraft(AppHost host, MainView view, PanelEditor ed)
    {
        var side = ed.Inspector;
        PanelButtonDef A() => Saved(host, "a")!;
        ed.SelectButton("a");
        LongChoose(view, ed, "next");
        Check(LongChoose(view, ed, "openUrl") == side.LongRoot.TargetBox && A().LongAction is MediaAction { Command: "next" } && ed.Draft?.LongAction is OpenAction && HandCell(ed, 0, 0).Unsaved && !ed.TryButton.IsEnabled && !ed.TryLongButton.IsEnabled,
            "行き先が決まるまでは書きかけ(動くのは前の動作。試せない)");
        ed.Apply(d => d with { Label = "変えた", Action = new MediaAction { Command = "prev" } });
        Check(A() is { Label: "変えた", Action: MediaAction { Command: "prev" }, LongAction: MediaAction { Command: "next" } } && ed.Draft?.LongAction is OpenAction, "長い方が書きかけでも、普段の動作とラベルは保存する");
        Check(HandGoes(view, () => Click(ed.DraftFix)) == side.LongRoot.TargetBox, "「直す所へ」で、長い方の行き先の欄へ");
        side.LongRoot.TargetBox.Text = "https://example.com/long";
        FocusOn(ed.LabelBox);
        Check(A() is { Label: "変えた", Icon: "play", LongAction: OpenAction { Target: "https://example.com/long" } } && !HandCell(ed, 0, 0).Unsaved, "行き先を打てば保存する(名前と記号は変えない)");

        ed.SetKind("text");
        ed.ApplyCurrent(new PageAction { PageId = "chat" }, isLong: true);
        Check(A() is { Action: MediaAction { Command: "prev" }, LongAction: OpenAction { Target: "https://example.com/long" } } && ed.Draft is { Action: TextAction, LongAction: PageAction { PageId: "chat" } }, "普段の動作が書きかけの間は、長い方も前のまま(登録できた時に一緒に入る)");
        ed.ApplyCurrent(new OpenAction { Kind = "url", Target = "ftp://example.com/" }, isLong: true);
        Check(HandGoes(view, () => Click(ed.DraftFix)) == side.Root.TypeBox, "両方に誤りがあれば、普段の動作が先");
        side.Root.TypeBox.Text = "こんにちは";
        FocusOn(ed.LabelBox);
        Check(A() is { Action: TextAction { Text: "こんにちは" }, LongAction: OpenAction { Target: "https://example.com/long" } } && HandGoes(view, () => Click(ed.DraftFix)) == side.LongRoot.TargetBox, "普段の動作を直すと保存して、残りは長い方");
        Click(ed.DraftDiscard);
        Check(ed.Draft is { Action: TextAction, LongAction: OpenAction { Target: "https://example.com/long" } } && !HandCell(ed, 0, 0).Unsaved && LongShown(ed) == LongMode.Action, "書きかけをやめると、保存してある長い方に戻る");

        // 普段の動作に登録できない形が保存されていても(行き先のページを消した ほか)、長い方は直せる。逆も
        ed.Apply(d => d with { Action = new PageAction { PageId = "chat" }, LongAction = new PageAction { PageId = "game" } });
        ed.RemovePage("chat");
        ed.OpenPage("work");
        ed.SelectButton("a");
        ed.ApplyCurrent(new MediaAction { Command = "next" }, isLong: true);
        Check(A() is { Action: PageAction { PageId: "chat" }, LongAction: MediaAction { Command: "next" } } && !HandCell(ed, 0, 0).Unsaved, "普段の動作の行き先が消えていても、長い方は直して保存できる");

        // この版では読めない長い方: 見せるだけで、ほかを直しても残る
        var unknown = new UnknownAction(JsonDocument.Parse("""{"type":"from-the-future","speed":3}""").RootElement);
        Await(host.ApplySettingsAsync(s => s with { Panel = PanelEdit.ReplacePage(s.Panel, "work", p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == "c" ? b with { LongAction = unknown } : b)] }) }));
        view.Refresh();
        ed.SelectButton("c");
        ed.UpdateLayout();
        Check(side.LongRoot.KindText.Text == Strings.Get("Kind_unknown") && Shown(side.LongRoot.UnknownNote) && HandCell(ed, 1, 2).Look!.Marks.Contains(Glyphs.Warning, StringComparison.Ordinal), "読めない長い方は「読めない動作」と出し、鍵にも印");
        ed.Apply(d => d with { Label = "残す", Action = new MediaAction() });
        Check(Saved(host, "c") is { Label: "残す", Action: MediaAction, LongAction: UnknownAction } && HandState(host).Contains("from-the-future", StringComparison.Ordinal) && !HandCell(ed, 1, 2).Unsaved, "普段の動作を替えても、読めない長い方は残る(書きかけにもしない)");
    }

    /// <summary>長く押した時のマルチ: 足す・選ぶ・待ち・引く・キー・消す。普段の動作のマルチとは、段も開いている所も別。</summary>
    private static void CheckLongMulti(AppHost host, MainView view, PanelEditor ed)
    {
        var (usual, multi) = (ed.Inspector.Multi, ed.Inspector.LongMulti);
        MultiAction Long() => (MultiAction)Saved(host, "a")!.LongAction!;
        string Order() => string.Join(' ', Long().Steps.Select(s => ((MediaAction)s.Action).Command));
        void Add(string key)
        {
            Check(HandGoes(view, () => Click(multi.AddMultiStepButton)) == multi.Fields.ChangeButton, "段を足すと、その動作を選ぶ所へ");
            Click(multi.Fields.ChangeButton);
            Click(HandRow(multi.Fields.Gallery, key));
            ed.UpdateLayout();
        }

        ed.SelectButton("a");
        LongChoose(view, ed, "multi");
        Check(Shown(multi) && !Shown(usual) && multi.Rows.Count == 1 && Saved(host, "a") is { Action: MediaAction, LongAction: MultiAction }, "長い方にマルチを選べる");
        Add("next");
        Add("prev");
        multi.SetDelay("500");
        Check(Order() == "playPause next prev" && Long().Steps[2].DelayMs == 500 && multi.Rows[2].Delay.Length > 0, "段の動作と待ち");
        Check(!multi.Fields.Gallery.Rows.Any(r => r.Item.Key is "toggle" or "multi" or "hold"), "段の一覧には、入れられる物だけ");
        Layout(view);
        multi.Drag.Press(2, HandCenter(multi.Cards[2], multi.Host));
        multi.Drag.DragTo(HandCenter(multi.Cards[0], multi.Host));
        multi.Drag.Drop();
        Check(Order() == "prev playPause next" && multi.PartCaption.Text == Strings.Format("Multi_Step", 1), "引いて並べ替え(動かした段が開く)");
        Check(multi.StepKey(Key.Down, ModifierKeys.Alt, multi.Cards[0]) && Order() == "playPause prev next", "Alt+下で並べ替え");
        Click(multi.StepRemoveButton);
        Check(Order() == "playPause next", "開いている段を消す");

        ed.SetKind("multi");
        ed.AddMultiStep();
        ed.AddMultiStep();
        ed.SelectPart(1, isLong: true);
        Layout(view);
        Check(Shown(usual) && Shown(multi) && usual.PartCaption.Text == Strings.Format("Multi_Step", 3) && multi.PartCaption.Text == Strings.Format("Multi_Step", 2), "普段の動作もマルチの時、開いている段は別々");
        usual.SetDelay("100");
        multi.SetDelay("200");
        Check(((MultiAction)Saved(host, "a")!.Action).Steps.Select(s => s.DelayMs).SequenceEqual([0, 0, 100]) && Long().Steps.Select(s => s.DelayMs).SequenceEqual([0, 200]), "直すのも別々");
        ed.SelectPart(0, isLong: true);
        Check(usual.PartCaption.Text == Strings.Format("Multi_Step", 3), "長い方の段を選んでも、普段の動作の段は動かない");
        multi.Drag.Press(1, HandCenter(multi.Cards[1], multi.Host));
        multi.Drag.DragTo(HandCenter(multi.Cards[0], multi.Host));
        var moving = multi.Drag.Moving;
        ed.Undo();
        var after = HandState(host);
        multi.Drag.Drop();
        Check(moving && !multi.Drag.Moving && HandState(host) == after, "長い方の段を引いている途中で元に戻すと、引くのをやめる");
    }

    /// <summary>写す・貼る・複製・切る・引く・ページの写しで、長い方と「長く押した時だけ」が一緒に動く。</summary>
    private static void CheckLongCopy(AppHost host, MainView view, PanelEditor ed)
    {
        static bool Kept(PanelButtonDef? b) => b is { LongAction: MediaAction { Command: "next" }, LongOnly: false };
        var first = HandState(host);
        ed.SelectButton("a");
        LongChoose(view, ed, "next");
        ed.SelectButton("b");
        LongChoose(view, ed, "next");
        Check(Saved(host, "b") is { Action: ToggleAction { On: true }, LongAction: MediaAction }, "トグルのボタンにも、長い方を付けられる");
        ed.SelectButton("c");
        LongPick(ed, LongMode.Only);

        ed.SelectButton("a");
        ed.CopySelected();
        ed.OpenPage("chat");
        ed.Paste();
        Check(Kept(HandAt(host, ed, 0, 0)) && HandCell(ed, 0, 0).Look is { Long: true }, "写して貼る");
        ed.DuplicateSelected();
        Check(Kept(HandAt(host, ed, 0, 1)), "複製");
        ed.CutSelected();
        Check(HandAt(host, ed, 0, 1) is null, "切る");
        ed.Paste();
        Check(Kept(HandAt(host, ed, 0, 1)), "切った物を貼る");
        ed.UpdateLayout();
        HandDrag(ed, (0, 0), (2, 2), copy: true);
        Check(Kept(HandAt(host, ed, 0, 0)) && Kept(HandAt(host, ed, 2, 2)), "Ctrl で引いた写し");
        HandDrag(ed, (2, 2), (1, 1));
        Check(Kept(HandAt(host, ed, 1, 1)) && HandAt(host, ed, 2, 2) is null, "引いて動かす");
        ed.OpenPage("work");
        ed.SelectButton("b");
        ed.CopySelected();
        ed.OpenPage("chat");
        ed.PickCell(2, 0);
        ed.Paste();
        Check(HandAt(host, ed, 2, 0) is { Action: ToggleAction { On: false } } toggle && Kept(toggle), "トグルの写し(消えている側から始まる)にも、長い方が残る");
        ed.OpenPage("work");
        ed.SelectButton("c");
        ed.CopySelected();
        ed.OpenPage("chat");
        ed.PickCell(2, 1);
        ed.Paste();
        Check(HandAt(host, ed, 2, 1) is { LongOnly: true, LongAction: null, Action: KeysAction }, "「長く押した時だけ」も写る");

        // 書きかけの長い方も写る
        ed.SelectButton(HandAt(host, ed, 0, 0)!.Id);
        LongChoose(view, ed, "openUrl");
        ed.DuplicateSelected();
        Check(ed.Draft?.LongAction is OpenAction && Kept(Saved(host, ed.SelectedId)) && Shown(ed.DraftNote), "書きかけの長い方は、書きかけのまま写る(動くのは前の動作)");

        // ページの写し: 自分のページへ移る長い方は、写しのページへ
        ed.OpenPage("work");
        ed.SelectButton("a");
        ed.ApplyCurrent(new PageAction { PageId = "work" }, isLong: true);
        Choose(ed.PagesList.PageMenu(), Strings.Get("Btn_Copy"));
        var copy = HandPage(host, ed);
        Check(copy.Id != "work" && copy.Buttons.Single(b => b.Label == "A").LongAction is PageAction to && to.PageId == copy.Id && Kept(copy.Buttons.Single(b => b.Label == "B")) && copy.Buttons.Single(b => b.Label == "C").LongOnly,
            "ページの写しでも一緒に写り、自分のページへ移る長い方は、写しのページへ向く");
        while (ed.CanUndo)
        {
            ed.Undo();
        }

        Check(HandState(host) == first, "全部戻すと、最初と同じ");
    }

    /// <summary>長い方のスクリプトの承認(INV-6): 数と印・帯から開く所・出している間に変わったら無効・普段の方とは別々・マルチの段の中・使われない長い方。</summary>
    private static void CheckLongApprove(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (path, other) = (Path.Combine(dir, "long.ps1"), Path.Combine(dir, "long-other.ps1"));
        File.WriteAllText(path, "Write-Output 1");
        File.WriteAllText(other, "Write-Output 1"); // 中身が同じでも、場所が違えば別の物
        var side = ed.Inspector;
        PanelButtonDef A() => Saved(host, "a")!;
        bool NoneApproved() => !host.Settings.Panel.Pages.SelectMany(p => p.Buttons).SelectMany(b => new[] { b.Action, b.LongAction }).OfType<ButtonAction>().SelectMany(PanelEditor.Parts).OfType<ScriptAction>().Any(s => s.Approved);
        bool Refused() => NoneApproved() && ed.ToastText.Text == Strings.Get("Approve_Stale") && Shown(ed.Toast);
        ScriptAction Script(string file, params string[] args) => new() { Path = file, Args = args };
        void Put(ButtonAction action)
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null); // 欄に居たままだと、打ちかけの方が残る
            ed.ApplyCurrent(action, isLong: true);
        }

        ed.SelectButton("a");
        Check(LongChoose(view, ed, "script") == side.LongRoot.ScriptPathBox && Shown(side.LongRoot.ScriptFields), "長い方にスクリプトを選ぶと、場所の欄へ");
        Put(Script(path, "--one"));
        view.Refresh();
        Check(A() is { Action: MediaAction, LongAction: ScriptAction { Approved: false } } && HandCell(ed, 0, 0).NeedsApproval && ed.PagesList.Rows[0].Approvals == 1 && PanelEditor.NeedsApproval(host.Settings.Panel) == 1
            && view.BannerText.Text == Strings.Format("Banner_Unapproved", 1) && view.NavPanelCount.Text == "1", "長い方だけが未承認でも、鍵の印・ページの行・帯・左の一覧の数に入る");
        ed.OpenPage("chat");
        Click(view.BannerButton);
        ed.UpdateLayout();
        Check(ed.PageId == "work" && ed.SelectedId == "a" && Shown(side.LongRoot.ApproveScriptButton) && side.LongRoot.ApproveScriptButton.IsEnabled, "帯の「パネルを開く」で、そのボタンの長い方の欄が出る");

        Click(side.LongRoot.ApproveScriptButton);
        var facts = view.OverlayFacts.ItemsSource.Cast<Fact>().ToList();
        Check(view.Overlay.Visibility == Visibility.Visible && facts[0].Value == path && facts[1].Value == "--one" && !view.OverlayOk.IsEnabled && HandGoes(view, Pump) == view.OverlayCancel, "長い方の「承認する」も、場所と引数を全部出し、1 秒待たせ、「やめる」から始まる");
        view.CloseOverlay();
        Check(NoneApproved(), "やめれば承認しない");
        ed.AskApprove();
        Check(view.Overlay.Visibility != Visibility.Visible, "普段の動作がスクリプトでなければ、普段の方の確かめは出ない");

        foreach (var (what, change) in new (string, Action)[]
        {
            ("場所", () => Put(Script(other, "--one"))),
            ("引数", () => Put(Script(path, "--one", "--two"))),
            ("ファイルの中身", () => File.WriteAllText(path, "Write-Output 2")),
            ("選んでいるボタン", () => ed.SelectButton("c")),
            ("選んでいるボタン(同じスクリプトの別のボタン)", () =>
            {
                ed.SelectButton("c");
                ed.Apply(d => d with { LongAction = Script(path, "--one") });
            }),
            ("長い方の動作", () => Put(new MediaAction())),
            ("札(なし)", () => ed.SetLongMode(LongMode.None)),
            ("札(長く押した時だけ)", () => ed.SetLongMode(LongMode.Only)),
        })
        {
            File.WriteAllText(path, "Write-Output 1");
            ed.SelectButton("a");
            ed.Apply(d => d with { LongOnly = false, LongAction = Script(path, "--one") });
            ed.AskApprove(isLong: true);
            change();
            view.ConfirmOverlay();
            Check(Refused(), $"長い方の承認: 出している間に{what}が変わったら承認せず、そう知らせる");
        }

        ed.SelectButton("c");
        ed.SetLongMode(LongMode.None);
        File.WriteAllText(path, "Write-Output 1");
        ed.SelectButton("a");
        ed.Apply(d => d with { LongOnly = false, LongAction = Script(path, "--one") });
        ed.AskApprove(isLong: true);
        view.ConfirmOverlay();
        Check(A() is { Action: MediaAction, LongAction: ScriptAction { Approved: true } } && !HandCell(ed, 0, 0).NeedsApproval && ed.PagesList.Rows[0].Approvals == 0, "何も変わらなければ承認できる(印も消える)");

        // 両方ともスクリプト: 承認は別々
        ed.Apply(d => d with { Action = Script(other) });
        Check(PanelEditor.NeedsApproval(host.Settings.Panel) == 1 && A().LongAction is ScriptAction { Approved: true }, "普段の方だけが未承認");
        Click(side.Root.ApproveScriptButton);
        Check(view.OverlayFacts.ItemsSource.Cast<Fact>().First().Value == other, "普段の方の「承認する」は、普段の方の場所を出す");
        view.ConfirmOverlay();
        Check(A() is { Action: ScriptAction { Approved: true }, LongAction: ScriptAction { Approved: true } }, "両方とも承認できる");
        FocusOn(side.LongRoot.ScriptArgsBox);
        side.LongRoot.ScriptArgsBox.Text = "--changed";
        FocusOn(ed.LabelBox);
        Check(A() is { Action: ScriptAction { Approved: true }, LongAction: ScriptAction { Approved: false, Args: ["--changed"] } } && HandCell(ed, 0, 0).NeedsApproval, "長い方の引数を直すと、長い方だけが未承認に戻る");

        // マルチの段の中
        ed.Apply(d => d with { Action = new MediaAction(), LongAction = new MultiAction { Steps = [new MultiStep(), new MultiStep { Action = Script(path) }] } });
        ed.SelectNothing();
        ed.SelectFirstUnapproved();
        ed.UpdateLayout();
        Check(side.LongMulti.PartCaption.Text == Strings.Format("Multi_Step", 2) && Shown(side.LongMulti.Fields.ApproveScriptButton), "長い方のマルチの中なら、その段を開く");
        ed.AskApprove(isLong: true);
        ed.SelectPart(0, isLong: true);
        view.ConfirmOverlay();
        Check(Refused(), "出している間に別の段を開いたら承認しない");
        ed.Apply(d => d with { LongAction = new MultiAction { Steps = [new MultiStep { Action = Script(path) }, new MultiStep { Action = Script(path) }] } });
        ed.SelectPart(1, isLong: true);
        ed.AskApprove(isLong: true);
        ed.SelectPart(0, isLong: true);
        view.ConfirmOverlay();
        Check(Refused(), "開いた段が同じスクリプトでも、確かめを出した段でなければ承認しない");
        ed.Undo();
        ed.SelectPart(1, isLong: true);
        Click(side.LongMulti.Fields.ApproveScriptButton);
        view.ConfirmOverlay();
        Check(A().LongAction is MultiAction { Steps: [_, { Action: ScriptAction { Approved: true } }] } && PanelEditor.NeedsApproval(host.Settings.Panel) == 0, "段の中のスクリプトも承認できる");

        // 使われない長い方(「長く押した時だけ」なのに長い方も書いてあるファイル)は動かないので、数えない
        Await(host.ApplySettingsAsync(s => s with { Panel = PanelEdit.ReplacePage(s.Panel, "work", p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == "a" ? b with { LongOnly = true, LongAction = Script(path) } : b)] }) }));
        view.Refresh();
        Check(A().ActionFor(longPress: true) is MediaAction && PanelEditor.NeedsApproval(host.Settings.Panel) == 0 && !HandCell(ed, 0, 0).NeedsApproval, "使われない長い方は、承認の数に入れない");
    }

    /// <summary>「試す」と「長い方を試す」: 動くのはその方だけ・結果の頭・トグルの入り切りは普段の方だけが変える・「長く押した時だけ」は 1 つ・未承認の長い方は動かない。</summary>
    private static void CheckLongTry(DataPaths paths)
    {
        var fakes = new Fakes();
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, AllowScriptActions = true, Panel = HandPanel() }, fakes, new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.PanelSection);
            var ed = view.PanelPage;
            OpenAction Url(string name) => new() { Kind = "url", Target = "https://example.com/" + name };
            bool Opened(int count, string name) => fakes.Opener.Opens == count && fakes.Opener.Last?.Target == Url(name).Target;
            var ok = Strings.Get("Result_ok");

            ed.SelectButton("a");
            ed.Apply(d => d with { Action = Url("usual"), LongAction = Url("long") });
            Layout(view);
            Check(Shown(ed.TryButton) && Shown(ed.TryLongButton) && ed.TryButton.IsEnabled && ed.TryLongButton.IsEnabled, "長い方のあるボタンには「試す」が 2 つ");
            Click(ed.TryButton);
            Check(WaitFor(() => ed.TryResultChip.Visibility == Visibility.Visible) && Opened(1, "usual") && ed.TryResultText.Text == Strings.Format("Try_Short", ok), $"「試す」は普段の方だけ: {ed.TryResultText.Text}");
            Click(ed.TryLongButton);
            Check(WaitFor(() => ed.TryResultText.Text == Strings.Format("Try_Long", ok)) && Opened(2, "long"), $"「長い方を試す」は長い方だけ: {ed.TryResultText.Text}");

            LongPick(ed, LongMode.Only);
            Layout(view);
            Check(!Shown(ed.TryLongButton), "「長く押した時だけ」のボタンの「試す」は 1 つ");
            Await(ed.TrySelectedAsync());
            Check(Opened(3, "usual") && ed.TryResultText.Text == ok, $"押すだけで試せる(頭は付けない): {ed.TryResultText.Text}");

            ed.SelectButton("b");
            ed.Apply(d => d with { LongAction = Url("toggle") });
            Await(ed.TrySelectedAsync(longPress: true));
            Check(Opened(4, "toggle") && Saved(host, "b")?.Action is ToggleAction { On: true }, "トグルのボタンの長い方を試しても、入り切りは変わらない");
            Await(ed.TrySelectedAsync());
            Check(fakes.Opener.Opens == 4 && fakes.Keys.Sends == 1 && Saved(host, "b") is { Action: ToggleAction { On: false }, LongAction: OpenAction }, "普段の方を試すと、入り切りが変わる(長い方は残る)");

            var path = Path.Combine(Path.GetDirectoryName(paths.Settings)!, "long-try.ps1");
            File.WriteAllText(path, "Write-Output 1");
            ed.SelectButton("c");
            ed.Apply(d => d with { LongAction = new ScriptAction { Path = path } });
            Await(ed.TrySelectedAsync(longPress: true));
            Check(fakes.Scripts.Starts == 0 && ed.TryResultText.Text.Length > 0 && ed.TryResultText.Text != Strings.Format("Try_Long", ok), $"承認していない長い方のスクリプトは、試しても動かない: {ed.TryResultText.Text}");
            ed.AskApprove(isLong: true);
            view.ConfirmOverlay();
            Await(ed.TrySelectedAsync(longPress: true));
            Check(fakes.Scripts.Starts == 1 && fakes.Keys.Sends == 1, "承認すれば動く(普段の方のキーは送らない)");
            view.Detach();
        });
    }

    /// <summary>動作のどの種類の欄にも、読み上げの名前がある(普段の方も、長く押した時の方も)。</summary>
    private static void CheckFieldNames(AppHost host, MainView view, PanelEditor ed)
    {
        void Named(string what)
        {
            Layout(view);
            var bad = FindAll<Control>(ed.Inspector).Where(c => c is TextBox or ComboBox or Slider or ButtonBase && c.TemplatedParent is null && Shown(c) && NameOf(c).Length == 0 && (c as ContentControl)?.Content is not string)
                .Select(c => $"{c.GetType().Name} {c.Name}").ToList();
            Check(bad.Count == 0, $"{what}: 読み上げの名前の無い部品: {string.Join(", ", bad)}");
        }

        ed.SelectButton("a");
        foreach (var item in ActionCatalog.All)
        {
            ed.ChangeAction(item, inner: false);
            Named(item.Key);
        }

        ed.ChangeAction(ActionCatalog.Get("playPause"), inner: false);
        foreach (var item in ActionCatalog.Long)
        {
            ed.ChangeAction(item, inner: false, isLong: true);
            Named($"長く押した時の {item.Key}");
            Check(Shown(ed.Inspector.LongRoot), $"長く押した時の {item.Key} の欄が出る");
        }
    }
}
