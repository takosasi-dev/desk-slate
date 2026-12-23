// パネルの編集の画面の外で、並びが変わった時の確かめ: 設定の控えに戻したら、前の並びの物(元に戻す・やり直す・書きかけ・写した物・替える前の動作)を捨てる。
// 捨てないと、控えに戻した時に外したスクリプトの承認まで生き返る(docs/security.ja.md §1)。控えは本物の口(AppHost.RestoreAsync)で戻す。
// 端末がトグルを押しただけの変更と、パネルと関係の無い設定の保存では、捨てない。
using System.IO;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckOutside(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var path = Path.Combine(dir, "outside.ps1");
        File.WriteAllText(path, "Write-Output 1");
        void Restore(string name)
        {
            var task = host.RestoreAsync(name);
            Await(task);
            Check(task.Result is { Undo: not null, Problem: null }, "控えに戻せた");
        }

        void Approve()
        {
            ed.AskApprove();
            view.ConfirmOverlay();
        }

        // 書きかけ: 控えに戻した後に色だけを替えても、前の書きかけのラベルと動作は戻らない
        var plain = host.Backups.Take(host.Settings)!;
        ed.SelectButton("a");
        ed.Apply(d => d with { Color = "teal" });
        ed.SelectButton("c");
        ed.Apply(d => d with { Label = "古い書きかけ", Action = new TextAction() });
        Check(Saved(host, "c")?.Action is KeysAction && ed.Draft is { Label: "古い書きかけ", Action: TextAction }, "外で変わる前: 登録できない書きかけがある");
        Restore(plain);
        view.Refresh();
        ed.SelectButton("c");
        ed.Apply(d => d with { Color = "green" });
        Check(Saved(host, "c") is { Label: "C", Color: "green", Action: KeysAction } && ed.Draft?.Action is KeysAction && !HandCell(ed, 1, 2).Unsaved, $"控えに戻した後に色だけを替えても、前の書きかけは戻らない: {Saved(host, "c")?.Label}");

        // 元に戻す: 戻す前の並びも、控えに戻した時に外れた承認も、生き返らない
        ed.SelectButton("a");
        ed.Apply(d => d with { Action = new ScriptAction { Path = path } });
        Approve();
        Check(Saved(host, "a")?.Action is ScriptAction { Approved: true }, "外で変わる前: 承認したスクリプトがある");
        var approved = host.Backups.Take(host.Settings)!;
        ed.Apply(d => d with { Label = "直した" });
        Restore(approved);
        view.Refresh();
        var restored = HandState(host);
        Check(Saved(host, "a") is { Label: "A", Action: ScriptAction { Approved: false } } && !ed.CanUndo && !ed.UndoButton.IsEnabled && !ed.RedoButton.IsEnabled, "控えに戻すと承認は外れ、この画面の「元に戻す」は空になる");
        ed.Undo();
        Check(HandState(host) == restored && PanelEditor.NeedsApproval(host.Settings.Panel) == 1, "控えに戻した後の Ctrl+Z で、戻す前の並びも承認も生き返らない");
        Approve();
        ed.Apply(d => d with { Label = "もう一度" });
        Restore(approved);
        ed.Undo();
        Check(HandState(host) == restored, "描き直しが来る前に押しても同じ");

        // 描き直しが来る前の貼り付けと直しも、前の並びを見て頼んだ物なので、しない(承認したままのスクリプトが入ってしまう)
        ed.SelectButton("a");
        Approve();
        ed.CopySelected();
        ed.PickCell(1, 0);
        Restore(approved);
        ed.Paste();
        Check(HandState(host) == restored, "描き直しが来る前に貼っても、何も入らない");
        ed.SelectButton("a");
        ed.Apply(d => d with { Action = new MultiAction { Steps = [new MultiStep(), new MultiStep { Action = d.Action }] } });
        ed.SelectPart(1);
        Approve();
        var multi = host.Backups.Take(host.Settings)!;
        Restore(multi);
        var unapproved = HandState(host);
        ed.SetStepDelay(0, 500);
        Check(HandState(host) == unapproved && PanelEditor.NeedsApproval(host.Settings.Panel) == 1, "描き直しが来る前にマルチの段を直しても、前の承認は生き返らない");
        Restore(approved);
        ed.SetStepDelay(0, 700);
        Check(HandState(host) == restored, "描き直しが来る前に、もうマルチでなくなったボタンの段を直しても、何も起きない");
        view.Refresh();

        // 写した物と、替える前の動作(普段の方・長く押した時の方)からも
        ed.SelectButton("a");
        Approve();
        ed.CopySelected();
        ed.Apply(d => d with { LongAction = d.Action });
        ed.SetLongMode(LongMode.None);
        ed.SetKind("media");
        Restore(plain);
        view.Refresh();
        ed.SelectButton("a");
        ed.SetKind("script");
        Check(ed.Draft?.Action is ScriptAction { Path.Length: 0, Approved: false }, "控えに戻した後に動作を選び直しても、前に承認したスクリプトは出てこない");
        ed.DiscardDraft();
        Check(!ed.SetLongMode(LongMode.Action) && ed.Draft is { LongAction: null }, "長く押した時の動作も同じ");
        ed.PickCell(1, 0);
        ed.Paste();
        Check(HandAt(host, ed, 1, 0) is null, "控えに戻す前に写した物は貼れない");

        // 打ちかけの欄: 前の並びのボタンに打っていた字は、書き直して、離れても入れない
        ed.SelectButton("a");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "打ちかけ";
        view.Refresh();
        Check(ed.LabelBox.Text == "打ちかけ", "ふだんの描き直しは、打ちかけの欄に触らない");
        Restore(approved); // a がスクリプトの並び
        view.Refresh();
        var shown = ed.LabelBox.Text;
        FocusOn(ed.ChangeButton);
        Check(shown == "A" && Saved(host, "a")?.Label == "A", $"控えに戻した時に打ちかけだった字は、捨てる: {shown} / {Saved(host, "a")?.Label}");
        Restore(plain);
        view.Refresh();

        // 端末がトグルを押しただけ・ほかの設定の保存では、残る
        ed.SelectButton("a");
        ed.Apply(d => d with { Label = "残る" });
        ed.CopySelected();
        ed.SelectButton("c");
        ed.SetKind("text");
        Await(host.ToggleDoneAsync("b", wasOn: true));
        view.Refresh();
        Check(ed.CanUndo && ed.UndoButton.IsEnabled && ed.Draft?.Action is TextAction && HandCell(ed, 1, 2).Unsaved, "端末がトグルを押しただけでは、元に戻すも書きかけも残る");
        Await(host.ApplySettingsAsync(s => s with { ScriptTimeoutSec = s.ScriptTimeoutSec + 1, PadSpeed = 2.5, Monitors = [SshMonitor], MixerPresets = [FakePreset("a", "机", "dev-a", "Speakers", 1)], BlockedApps = ["game.exe"] }));
        view.Refresh();
        Check(ed.CanUndo && ed.UndoButton.IsEnabled && ed.Draft?.Action is TextAction && HandCell(ed, 1, 2).Unsaved, "監視・プリセット・ほかの設定の保存でも残る");
        ed.Undo();
        ed.Undo();
        Check(Saved(host, "a")?.Label == "A" && Saved(host, "c")?.Action is KeysAction && ed.Draft?.Action is KeysAction && Saved(host, "b")?.Action is ToggleAction { On: false }, "その後も 1 つずつ戻せて、トグルの入り切りは今のまま");
        ed.PickCell(1, 0);
        ed.Paste();
        Check(HandAt(host, ed, 1, 0)?.Label == "残る", "写した物も残る");

        // 自分で替えた物(読み込み・やり直す)は、描き直しが来ても消えない
        var file = Path.Combine(dir, "outside.json");
        ed.Pick = _ => file;
        ed.Export();
        ed.RemovePage("chat");
        var before = HandState(host);
        ed.Import();
        view.ConfirmOverlay();
        view.Refresh();
        Check(host.Settings.Panel.Pages.Count == 3 && ed.CanUndo, "読み込んだ後の描き直しでは消えない");
        ed.Undo();
        view.Refresh();
        Check(HandState(host) == before && ed.CanUndo && ed.RedoButton.IsEnabled, "読み込みを元に戻した後の描き直しでも消えない");
    }
}
