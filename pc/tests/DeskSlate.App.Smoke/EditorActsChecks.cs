// 2026-12-24 に足した動作の確かめ(欄のほか): 動作を替えた時に残る物・鍵に出る見た目・フォルダ(置く・戻す・ほかの動作から替える・ページの設定・開けない注意)。
// 欄(音・タイマー・閉じる ほか)は EditorActFieldsChecks.cs。窓は出さず、音と再生デバイスは偽の口だけを使う。
using System.Windows;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>動作を替えた時: 音量どうしは対象と量、マルチと「どれか 1 つ」は段を引き継ぐ。値の表示は、出力先を切り替えるボタンにだけ付いて離れたら外れる(手で選んだ値は変えない)。</summary>
    private static void CheckActTurns(AppHost host, MainView view, PanelEditor ed)
    {
        ed.OpenPage("chat");
        ed.CreateAt(0, 0, ActionCatalog.Get("volUp"));
        var id = ed.SelectedId!;
        PanelButtonDef B() => Saved(host, id)!;
        void Turn(string key) => ed.ChangeAction(ActionCatalog.Get(key), inner: false);

        ed.ApplyCurrent(new AudioAction { Target = "discord.exe", Command = "up", Step = 10 });
        Turn("volSet");
        Check(B() is { Action: AudioAction { Target: "discord.exe", Command: "set", Level: 50, Step: 10 }, Icon: "volumeUp" } && B().Label == Strings.Get("Act_volSet"), $"上げる → 決まった値: 対象と量はそのまま、50 から: {B().Action}");
        Turn("volDial");
        Check(B().Action is AudioAction { Target: "discord.exe", Command: "dial", Level: null }, "決まった値 → つまみ: 対象はそのまま(使わない値は残さない)");
        Turn("mute");
        Check(B() is { Action: AudioAction { Target: "discord.exe", Command: "toggleMute" }, Color: "red", Icon: "mute" }, "つまみ → ミュート: 対象はそのまま");

        // 出力先を切り替える: 先を選ぶまでは書きかけ。値の表示が付く
        Turn("output");
        Check(ed.Draft is { Action: AudioAction { Command: "output", Target: "master", Device: null }, Live: "output", Icon: "headphones" } && B().Action is AudioAction { Command: "toggleMute" } && Shown(ed.DraftNote), "ミュート → 出力先: 先を選ぶまでは書きかけで、今の出力先の名前を出す");
        Turn("mute");
        Check(ed.Draft is { Action: AudioAction { Target: "discord.exe", Command: "toggleMute" }, Live: null } && !Shown(ed.DraftNote), "戻すと、前の対象のまま。値の表示も外れる");
        ed.Apply(d => d with { Live = "clock" });
        Turn("output");
        Check(ed.Draft?.Live == "clock", "手で選んだ値は、替えても変えない");
        Turn("mic");
        Turn("micHold");
        Check(B() is { Action: AudioAction { Target: "mic", Command: "hold" }, Icon: "micOff", Live: "clock" }, "マイクのミュート → 押す間マイクを切る");

        // マルチ ↔ どれか 1 つ: 段も待ちも残る
        Turn("multi");
        ed.AddMultiStep();
        ed.SetDelay("300");
        var steps = ((MultiAction)B().Action).Steps;
        Turn("random");
        Check(B() is { Action: MultiAction { Random: true, Steps: [_, { DelayMs: 300 }] }, Icon: "shuffle" }, "マルチ → どれか 1 つ: 段はそのまま");
        Turn("multi");
        Check(B().Action is MultiAction { Random: false } back && back.Steps.SequenceEqual(steps), "どれか 1 つ → マルチ: 待ちも戻る");

        // 長く押した時の動作があるまま、押し方に自分の意味がある動作へは、書きかけに残す(長い方を黙って消さない)
        Turn("next");
        ed.Apply(d => d with { LongAction = new MediaAction { Command = "prev" } });
        var kept = HandState(host);
        foreach (var (key, code) in new[] { ("timer", "long_timer"), ("counter", "long_timer"), ("volDial", "long_dial"), ("balance", "long_dial"), ("keyDial", "long_dial"), ("micHold", "long_hold") })
        {
            Turn(key);
            Check(HandState(host) == kept && Shown(ed.DraftNote) && Shown(ed.Inspector.LongError) && ed.Inspector.LongError.Text == PanelEditor.ErrorText(code), $"長い方があるまま {key} に替えると、保存せずに文: {ed.Inspector.LongError.Text}");
            Turn("next");
            Check(HandState(host) == kept && !Shown(ed.DraftNote), $"{key} から戻すと、書きかけも消える");
        }
    }

    /// <summary>鍵の見た目(端末に出る形): 始める前のタイマー・カウンター・つまみ・出力先の値、押している間だけの印、点く条件。</summary>
    private static void CheckActFaces(AppHost host, MainView view, PanelEditor ed)
    {
        static KeyLook Look(ButtonAction action, bool lit = false, string? live = null) => KeyLook.Of(new PanelButtonDef { Label = "x", Action = action, Live = live }, lit, _ => null);
        Check(Look(new TimerAction { Seconds = 90 }).Value == "1:30" && Look(new TimerAction { Kind = "stopwatch" }).Value == ButtonTimers.Idle(new() { Kind = "stopwatch" }) && Look(new TimerAction { Kind = "counter" }).Value == "0"
            && Look(new AudioAction { Command = "dial" }).Value == "50%", "タイマー類は押す前の値、つまみは 50%");
        Check(Look(new TimerAction { Seconds = 90 }, live: "clock").Value == "1:30" && Look(new AudioAction { Command = "dial" }, live: "cpu").Value == "50%", "自分の値は、値の表示より先に出る(端末と同じ)");
        Check(Look(new AudioAction { Command = "output" }, live: "output").Value == Strings.Get("Live_SampleOutput"), "出力先の名前の見本");
        Check(Look(new AudioAction { Target = "mic", Command = "hold" }).Hold && Look(new KeysAction { Hold = true }).Hold && !Look(new AudioAction { Target = "mic" }).Hold, "押している間だけの印は、マイクにも付く");
        Check(Look(new TimerAction()).Long && !Look(new AudioAction { Command = "dial" }).Long, "長く押すと動く印: タイマー(初めに戻す)だけ。つまみには無い");
        Check(Look(new KeyDialAction(), lit: true, live: "cpu") is { Turn: true, Dial: false, Value: null, Lit: false, Long: false, Hold: false }, "キーのつまみ: 値も灯も、長く押すと動く印も無い");
        ButtonAction[] glow = [new TimerAction(), new TimerAction { Kind = "stopwatch" }, new SoundAction(), new AudioAction { Command = "dial" }, new AudioAction { Command = "output" }, new AudioAction { Command = "preset" }, new MultiAction { Steps = [new MultiStep { Action = new SoundAction() }] }];
        ButtonAction[] dark = [new TimerAction { Kind = "counter" }, new SoundAction { Command = "stopAll" }, new AudioAction { Command = "set" }, new CloseAction(), new MultiAction { Steps = [new MultiStep()] }];
        Check(glow.All(a => Look(a, lit: true).Lit && !Look(a).Lit) && dark.All(a => !Look(a, lit: true).Lit) && !Look(new TimerAction { Kind = "counter" }, lit: true, live: "media").Lit && Look(new CloseAction(), lit: true, live: "running:x.exe").Lit, "点くのは、端末で点く物だけ");

        ed.OpenPage("chat");
        ed.CreateAt(0, 0, ActionCatalog.Get("counter"));
        Check(HandCell(ed, 0, 0) is { Look.Value: "0" } cell && cell.Name.Contains(Strings.Format("Long_Mark", Strings.Get("Long_Reset")), StringComparison.Ordinal), $"下絵の読み上げに、長く押すと初めに戻る事が入る: {HandCell(ed, 0, 0).Name}");

        // 段の札に出る短い文(キーのつまみは段に入らないが、読み込んだ物には在りうる)
        string Short(ButtonAction a) => PanelEditor.Summary(a, host.Settings.Panel, []);
        var (one, two) = (new DeviceRef { Id = "1", Name = "机" }, new DeviceRef { Id = "2", Name = "耳" });
        Check(Short(new SoundAction { Path = @"C:\音\ベル.mp3" }) == "ベル.mp3" && Short(new SoundAction()) == "-" && Short(new SoundAction { Command = "stopAll", Path = @"C:\音\ベル.mp3" }).Length == 0 && Short(new CloseAction { Exe = "game.exe" }) == "game.exe" && Short(new CloseAction()) == "-",
            "短い文: 音はファイルの名前、閉じるは exe");
        Check(Short(new AudioAction { Command = "set", Target = "discord.exe", Level = 30 }) == "discord.exe 30%" && Short(new AudioAction { Command = "output", Device = one }) == "机" && Short(new AudioAction { Command = "output", Device = one, Device2 = two }) == "机 / 耳" && Short(new AudioAction { Command = "output" }) == "-"
            && Short(new AudioAction { Command = "dial", Target = "discord.exe" }) == "discord.exe" && Short(new AudioAction { Target = "mic", Command = "hold" }).Length == 0
            && Short(KeyDialFields.Sets[0].Action) == "Ctrl+NumAdd / Ctrl+NumSubtract" && Short(new KeyDialAction()) == "- / -",
            "短い文: 決まった値は対象と %、出力先は行き来する 2 つ、つまみは対象だけ");
    }

    /// <summary>フォルダを置く: 中のページ(左上に「戻る」)とそこへ移るボタンが 1 つの操作でできて、1 回で戻り、やり直せる。続けて置くと番号が付き、フォルダの中にも置ける。断る時は何も作らない。</summary>
    private static void CheckFolderPlace(AppHost host, MainView view, PanelEditor ed)
    {
        var item = ActionCatalog.Get("folder");
        IReadOnlyList<PanelPageDef> Pages() => host.Settings.Panel.Pages;
        var before = HandState(host);
        ed.CreateAt(1, 0, item);
        var name = Strings.Get("Act_folder");
        Check(Pages() is [.., { Folder: true, Rows: 2, Cols: 3 } made] && Pages().Count == 4 && made.Name == name
            && made.Buttons is [{ Row: 0, Col: 0, Color: "gray", Icon: "back", Action: PageAction { PageId: "work" } } back] && back.Label == Strings.Get("Icon_back"), "フォルダを置くと、今のページと同じ行と列のページができて、左上に「戻る」がある");
        Check(HandAt(host, ed, 1, 0) is { Color: "yellow", Icon: "folder", Action: PageAction to } b && to.PageId == Pages()[^1].Id && b.Label == name && ed.PageId == "work" && ed.SelectedId == b.Id && !Shown(ed.DraftNote), "押した升に、そのページへ移るボタン(今のページのまま、そのボタンを選ぶ)");
        Check(PanelRules.CheckPanel(host.Settings.Panel).Count == 0 && Pages().SelectMany(p => p.Buttons).Select(x => x.Id).Distinct().Count() == 5, "できた物は、全部登録できる形");
        var after = HandState(host);
        ed.Undo();
        Check(HandState(host) == before && !ed.CanUndo && ed.PageId == "work", "元に戻す 1 回で、ページもボタンも消える");
        ed.Redo();
        Check(HandState(host) == after && ed.PageId == "work", "やり直すと、両方戻る");

        // 2 つ目は番号付き。フォルダの中に置いたフォルダは、そのフォルダへ戻る
        ed.CreateAt(1, 1, item);
        Check(Pages()[^1].Name == name + " 2" && HandAt(host, ed, 1, 1)?.Label == name + " 2", $"同じ名前があれば番号: {Pages()[^1].Name}");
        var outer = Pages()[^1].Id;
        ed.OpenPage(outer);
        ed.CreateAt(0, 1, item);
        Check(Pages()[^1] is { Folder: true, Buttons: [{ Action: PageAction inBack }] } && inBack.PageId == outer && ed.PageId == outer, "フォルダの中のフォルダの「戻る」は、外側のフォルダへ");
        Check(PanelEdit.Reachable(host.Settings.Panel).SetEquals(Pages().Select(p => p.Id)), "どのフォルダにも、ボタンで行ける");

        // 空きが無い時・ページが 20 枚の時は、ページもボタンも作らない
        ed.OpenPage("game");
        for (var i = 0; i < 4; i++)
        {
            ed.CreateAt(0, 0);
        }

        var full = HandState(host);
        ed.CreateAt(0, 0, item);
        Check(HandState(host) == full && ed.ToastText.Text == Strings.Get("Paste_Full") && Shown(ed.Toast), "空きが無ければ、ページも作らない");
        while (Pages().Count < PanelLimits.MaxPages)
        {
            ed.AddPage();
        }

        var most = HandState(host);
        ed.CreateAt(0, 0, item);
        Check(HandState(host) == most && ed.ToastText.Text == Strings.Get("Err_too_many_pages") && Shown(ed.Toast) && ed.SelectedId is null, "20 ページある時は、そう断って何も置かない");
        ed.OpenPage("work");
        ed.SelectButton("a");
        ed.ChangeAction(item, inner: false);
        Check(HandState(host) == most && ed.ToastText.Text == Strings.Get("Err_too_many_pages") && Shown(ed.Toast) && ed.Draft?.Action is MediaAction, "ほかの動作から替える時も同じ");
    }

    /// <summary>今あるボタンをフォルダに替える: ページも同じ 1 回でできる。ほかの動作へ替えて戻しても、同じページを使う(ページを増やさない)。消した後や、普段のページに変えた後なら、新しく作る。</summary>
    private static void CheckFolderSwap(AppHost host, MainView view, PanelEditor ed)
    {
        var item = ActionCatalog.Get("folder");
        PanelButtonDef A() => Saved(host, "a")!;
        void Turn(string key) => ed.ChangeAction(ActionCatalog.Get(key), inner: false);
        var before = HandState(host);
        ed.SelectButton("a");
        Turn("folder");
        Check(host.Settings.Panel.Pages is [_, _, _, { Folder: true } made] && A() is { Label: "A", Color: "blue", Icon: "folder", Action: PageAction { PageId: { } to } } && to == made.Id && ActionCatalog.Of(A().Action, host.Settings.Panel) == item, "ボタンの動作をフォルダに替えると、ページもできる(手で付けた名前と色はそのまま、既定のままの記号だけ替わる)");
        ed.Undo();
        Check(HandState(host) == before, "元に戻す 1 回で、両方戻る");
        ed.Redo();
        var folder = host.Settings.Panel.Pages[^1].Id;
        Turn("next");
        Check(A().Action is MediaAction && !PanelEdit.Reachable(host.Settings.Panel).Contains(folder), "ほかの動作に替えても、ページは残る(開くボタンが無くなる)");
        Turn("folder");
        Check(host.Settings.Panel.Pages.Count == 4 && A().Action is PageAction { PageId: { } again } && again == folder, "フォルダに戻すと、同じページへ(増やさない)");
        Turn("page");
        Check(A().Action is PageAction { PageId: "game" } && ActionCatalog.Of(A().Action, host.Settings.Panel)?.Key == "page", "「ページへ移る」にすると、普段のページへ向く");
        ed.RemovePage(folder);
        ed.OpenPage("work");
        ed.SelectButton("a");
        Turn("folder");
        var fresh = host.Settings.Panel.Pages[^1].Id;
        Check(host.Settings.Panel.Pages is [_, _, _, { Folder: true }] && fresh != folder && A().Action is PageAction { PageId: { } now } && now == fresh, "消した後なら、新しく作る");

        // 行き先を選び直して決まる見た目: 既定のままなら、フォルダの名前・色・記号に替わる
        ed.CreateAt(1, 0, ActionCatalog.Get("page"));
        ed.OnEdited(new ActionEdit(new PageAction { PageId = fresh }));
        Check(HandAt(host, ed, 1, 0) is { Color: "yellow", Icon: "folder" } b && b.Label == item.Name && ed.Fields.KindText.Text == item.Name, "「ページへ移る」の行き先をフォルダにすると、フォルダのボタンになる");
        ed.OnEdited(new ActionEdit(new PageAction { PageId = "game" }));
        Check(HandAt(host, ed, 1, 0) is { Color: "purple", Icon: "pages" } && ed.Fields.KindText.Text == Strings.Get("Act_page"), "普段のページに向け直すと、元の見た目に戻る");
    }

    /// <summary>ページの設定の「フォルダにする」と、ページの一覧の印: 最後の普段のページは押せずに理由を出す・開くボタンの無いフォルダの注意・普段のページを全部消した時。</summary>
    private static void CheckFolderPages(AppHost host, MainView view, PanelEditor ed)
    {
        var (props, list) = (ed.PageProps, ed.PagesList);
        PanelPageDef Page(string id) => host.Settings.Panel.Pages.Single(p => p.Id == id);
        PageRow Row(string id) => list.Rows.Single(r => r.Id == id);
        ed.OpenPage("game");
        Layout(view);
        Check(props.FolderCheck.IsEnabled && props.FolderCheck.IsChecked == false && !Shown(props.FolderWarn) && !Row("game").Folder && Shown(props.RuleAddPart) && props.RulesNote.Text == Strings.Get("Rules_NotePanel"), "普段のページには、印も注意も無い(説明は、端末の「パネル」が替わる方)");

        UiaToggle(props.FolderCheck);
        ed.UpdateLayout();
        Check(Page("game").Folder && props.FolderCheck.IsChecked == true && Row("game") is { Folder: true, Lost: true, Apps.Length: 0 } lost && lost.Status.Contains(Strings.Get("Page_FolderMark"), StringComparison.Ordinal) && lost.Status.Contains(Strings.Get("Page_FolderLost"), StringComparison.Ordinal)
            && lost.Tip.Contains(Strings.Get("Page_FolderLost"), StringComparison.Ordinal), $"フォルダにすると、一覧に印。開くボタンが無い事も出す: {Row("game").Tip}");
        Check(Shown(props.FolderWarn) && props.FolderWarn.Text == Strings.Get("Page_FolderLost") && !Shown(props.RuleAddPart) && Shown(props.RulesList) && props.RulesNote.Text == Strings.Get("Page_FolderRules"), "設定にも直し方を出す。自動で出す決まりは足せない(前からの決まりは、外せるように見せる)");

        // ボタンを置くと注意が消える。戻るボタンだけでは消えない
        ed.CreateAt(0, 0, ActionCatalog.Get("page"));
        ed.ApplyCurrent(new PageAction { PageId = "game" });
        Check(Row("game").Lost, "自分の中のボタンでは、開けるようにならない");
        ed.OpenPage("work");
        ed.CreateAt(1, 0, ActionCatalog.Get("page"));
        ed.ApplyCurrent(new PageAction { PageId = "game" });
        Check(Row("game") is { Folder: true, Lost: false } && !Row("game").Status.Contains(Strings.Get("Page_FolderLost"), StringComparison.Ordinal), "ほかのページから移るボタンを置くと、注意が消える");
        ed.SelectButton("a");
        ed.Apply(d => d with { LongAction = new ToggleAction { A = new PageAction { PageId = "chat" } } });
        ed.OpenPage("chat");
        UiaToggle(props.FolderCheck);
        Check(Page("chat").Folder && Row("chat").Lost && ed.CanUndo, "登録できない動作(書きかけ)からの行き方は数えない");

        // 残った普段のページは「work」だけ: フォルダにできない
        ed.OpenPage("work");
        ed.UpdateLayout();
        Check(!props.FolderCheck.IsEnabled && Shown(props.FolderWarn) && props.FolderWarn.Text == Strings.Get("Page_FolderLast"), $"最後の普段のページは押せず、理由を出す: {props.FolderWarn.Text}");
        ed.SetFolder("work", on: true);
        Check(!Page("work").Folder, "口から頼んでも、フォルダにしない");
        ed.OpenPage("game");
        UiaToggle(props.FolderCheck);
        Check(!Page("game").Folder && !Shown(props.FolderWarn) && Shown(props.RuleAddPart), "フォルダをやめると、普段のページに戻る");
        ed.OpenPage("work");
        Check(props.FolderCheck.IsEnabled && !Shown(props.FolderWarn), "普段のページが 2 枚になれば、また押せる");

        // 普段のページを全部消すと、残った最初のフォルダが普段のページになる(端末に何も出ないパネルを作らない)
        ed.RemovePage("game");
        ed.RemovePage("work");
        Check(host.Settings.Panel.Pages is [{ Id: "chat", Folder: false }] && list.Rows is [{ Folder: false }], "普段のページを全部消すと、フォルダが普段のページになる");
        ed.Undo();
        Check(Page("chat").Folder && !Page("work").Folder, "戻せば、またフォルダ");
    }
}
