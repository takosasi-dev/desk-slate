// パネルの編集の、独立点検(2026-12-23)で見つかった物の確かめ: 使い回す欄の Ctrl+Z・打ちかけと断った文・書きかけの間の見た目と長い方・アプリのボタンの動作替え・9 段以上のマルチ・消えた物の印と理由・書き出し。
// どれも「直した物が黙って消える・別の物へ入る・端末で名前と動作が食い違う」を防ぐ物。道具(Hand…・Long…)は EditorKeysChecks.cs と EditorLongChecks.cs にある。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>文字の欄のある動作を 1 列に 1 種類ずつ。上の 2 行は中身が全部同じ、3 行目は全部違う。</summary>
    private static PanelPageDef TwinPage()
    {
        static ButtonAction Text(string n) => new TextAction { Text = n };
        static PanelButtonDef[] Row(int row, string n)
        {
            (ButtonAction Action, string? Live)[] all =
            [
                (new OpenAction { Kind = "app", Target = $@"C:\SampleApps\{n}.exe", Args = ["--" + n] }, null),
                (new ScriptAction { Path = $@"C:\SampleApps\{n}.ps1", Args = ["--" + n] }, null),
                (Text(n), null),
                (new AudioAction { Target = n + ".exe", Command = "up", Step = n.Length }, null),
                (new ToggleAction { A = Text(n), B = Text(n), LabelB = n }, null),
                (new MultiAction { Steps = [.. Enumerable.Range(0, 3).Select(_ => new MultiStep { Action = Text(n), DelayMs = n.Length * 100 })] }, null),
                (new MediaAction(), "running:" + n + ".exe"),
                (new MediaAction(), "mute:" + n + ".exe"),
            ];
            return [.. all.Select((x, col) => new PanelButtonDef { Id = $"t{row}{col}", Row = row, Col = col, Label = n, Action = x.Action, Live = x.Live })];
        }

        return new PanelPageDef { Id = "twin", Name = "twin", Rows = 3, Cols = 8, Buttons = [.. Row(0, "one"), .. Row(1, "one"), .. Row(2, "three")] };
    }

    /// <summary>同じ並びで、2026-12-24 に足した動作の分。</summary>
    private static PanelPageDef TwinActs()
    {
        static PanelButtonDef[] Row(int row, string n)
        {
            ButtonAction[] all =
            [
                new SoundAction { Path = $@"C:\SampleApps\{n}.wav", Volume = n.Length * 10 },
                new TimerAction { Seconds = n.Length * 61, Sound = $@"C:\SampleApps\{n}.mp3" },
                new TimerAction { Kind = "counter", Step = n.Length },
                new AudioAction { Target = n + ".exe", Command = "set", Level = n.Length * 10 },
                new CloseAction { Exe = n + ".exe" },
                new AudioAction { Target = n + ".exe", Command = "dial" },
            ];
            return [.. all.Select((action, col) => new PanelButtonDef { Id = $"u{row}{col}", Row = row, Col = col, Label = n, Action = action })];
        }

        return new PanelPageDef { Id = "acts", Name = "acts", Rows = 3, Cols = 6, Buttons = [.. Row(0, "one"), .. Row(1, "one"), .. Row(2, "three")] };
    }

    /// <summary>
    /// 使い回す文字の欄の Ctrl+Z: 前に見ていた物の中身は戻らない(戻ると、欄を離れた時に今の物へ保存される)。前の物と偶然同じ文でも、その前の文は戻らない。
    /// 同じ物の欄で打った分は、離れて戻った後も、今までどおり戻せる。
    /// </summary>
    private static void CheckBoxUndo(AppHost host, MainView view, PanelEditor ed)
    {
        Await(host.ApplySettingsAsync(s => s with { Panel = s.Panel with { Pages = [TwinPage(), .. s.Panel.Pages, TwinActs()] } }));
        view.Refresh();

        // 畳んである欄の分も見る(次に出た時に戻ってしまう)。絞り込みの欄は、どの物の中身でもない
        string Left(TextBox? same = null) => string.Join(", ", FindAll<TextBox>(ed).Where(b => b.CanUndo && b.Name != "FilterBox" && b != same).Select(b => b.Name).Distinct());
        List<string> typed = [];
        void TypeAll() // 見えている欄の全部に打って、元の文に打ち直して離れる(保存する中身は変わらない)
        {
            foreach (var box in FindAll<TextBox>(ed).Where(Shown).ToList())
            {
                var text = box.Text;
                FocusOn(box);
                box.SelectAll();
                box.SelectedText = "前の物の字";
                box.SelectAll();
                box.SelectedText = text;
                typed.Add(box.Name);
            }

            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
        }

        var before = HandState(host);
        foreach (var (page, col) in Enumerable.Range(0, 14).Select(i => i < 8 ? ("twin", i) : ("acts", i - 8)))
        {
            foreach (var (row, next, what) in new[] { (1, col, "中身が同じボタンへ移る"), (2, col, "中身の違うボタンへ移る"), (0, (col + 1) % (page == "twin" ? 8 : 6), "種類の違うボタンへ移って、前のボタンと同じ中身に替える") })
            {
                foreach (var part in (page, col) == ("twin", 4) ? new[] { 0, 1 } : [0]) // トグルは B の側も
                {
                    ed.OpenPage(page);
                    ed.PickCell(0, col);
                    ed.SelectPart(part);
                    ed.UpdateLayout();
                    TypeAll();
                    Check(Left().Length > 0, $"{page} の {col} 列目: 打った欄は、その場では元に戻せる");
                    ed.PickCell(row, next);
                    if (row == 0) // 前のボタンの欄は 1 度畳まれて、また出てくる
                    {
                        var was = HandAt(host, ed, 0, col)!;
                        ed.Apply(d => d with { Action = was.Action, Live = was.Live });
                    }

                    ed.UpdateLayout();
                    Check(Left().Length == 0, $"{page} の {col} 列目から、{what}と、前のボタンで打った分は戻らない: {Left()}");
                    if (row == 0)
                    {
                        ed.Undo();
                    }
                }
            }
        }

        // マルチの段: 開き直す・消して次の段が同じ番号に来る・動かして別の段が同じ番号に来る
        ed.OpenPage("twin");
        ed.PickCell(0, 5);
        foreach (var (what, act) in new (string, Action)[]
        {
            ("別の段を開く", () => ed.SelectPart(2)),
            ("前の段を消す", () => { ed.SelectPart(1); TypeAll(); ed.RemoveMultiStep(); }),
            ("ほかの段が同じ番号へ来る", () => { ed.AddMultiStep(); ed.SelectPart(1); TypeAll(); ed.MoveMultiStep(0, 1); }),
        })
        {
            ed.SelectPart(0);
            TypeAll();
            act();
            ed.UpdateLayout();
            Check(Left(ed.LabelBox).Length == 0, $"マルチの段: {what}と、前の段で打った分は戻らない(名前の欄は同じボタンの物): {Left()}");
        }

        while (ed.CanUndo)
        {
            ed.Undo();
        }

        Check(HandState(host) == before, "ここまで、保存した中身は変わっていない");

        // ページの名前と、足す前の exe 名・一覧の上で直す名前(行の部品は、上から順に使い回す)
        ed.SelectNothing();
        ed.UpdateLayout();
        TypeAll();
        ed.OpenPage("game");
        ed.UpdateLayout();
        Check(Left().Length == 0, $"別のページへ移ると、前のページで打った分は戻らない: {Left()}");
        foreach (var id in new[] { "twin", "work" })
        {
            ed.OpenPage(id);
            ed.PagesList.BeginRename();
            var edit = ed.PagesList.Editor(ed.PagesList.Rows[0])!;
            Check(!edit.CanUndo && edit.Text == id, $"一覧の上で名前を直し始めた時に、前の名前は戻らない({edit.Text})");
            edit.SelectAll();
            edit.SelectedText = "直しかけ";
            ed.PagesList.EndRename(keep: false);
            if (id == "twin")
            {
                ed.MovePage(0, 1); // 同じ行に、次のページが来る
            }
        }

        Check(new[]
            {
                "LabelBox", "LabelBBox", "TargetBox", "OpenArgsBox", "ScriptPathBox", "ScriptArgsBox", "TypeBox", "AudioExeBox", "AudioStepBox", "DelayBox", "LiveRunningBox", "LiveExeBox", "NameBox", "RuleExeBox",
                "AudioLevelBox", "SoundPathBox", "SoundVolumeBox", "TimerMinBox", "TimerSecBox", "TimerStepBox", "CloseExeBox",
            }.All(typed.Contains),
            $"編集画面の文字の欄の全部で確かめた: {string.Join(", ", typed.Distinct())}");

        // 欄の中の Ctrl+Z を押しても、前のボタンの中身は保存されない(通し)
        ed.OpenPage("twin");
        ed.PickCell(0, 0);
        ed.PickCell(2, 0);
        foreach (var box in new[] { ed.LabelBox, ed.TargetBox })
        {
            FocusOn(box);
            box.Undo();
            FocusOn(ed.ChangeButton);
        }

        Check(Saved(host, "t20") is { Label: "three", Action: OpenAction { Target: @"C:\SampleApps\three.exe" } }, $"選んですぐの Ctrl+Z で、前のボタンの名前と行き先は入らない: {Saved(host, "t20")?.Label}");

        // 同じボタンの欄で打った分は、離れて保存した後も、ほかの所が変わった後も戻せる
        FocusOn(ed.LabelBox);
        ed.LabelBox.SelectAll();
        ed.LabelBox.SelectedText = "打った字";
        FocusOn(ed.TargetBox);
        ed.Apply(d => d with { Color = "teal" });
        FocusOn(ed.LabelBox);
        Check(Saved(host, "t20")?.Label == "打った字" && ed.LabelBox.CanUndo, "同じボタンの欄で打った分は、保存した後も欄の中で戻せる");
        ed.LabelBox.Undo();
        FocusOn(ed.ChangeButton);
        Check(Saved(host, "t20")?.Label == "three", $"欄の中の Ctrl+Z で、自分が打つ前の文に戻る: {Saved(host, "t20")?.Label}");

        // 絞り込みの欄: 開き直すと空から
        var icons = ed.Inspector.IconPick;
        icons.Open();
        ed.UpdateLayout(); // 画面に出る前の欄には「元に戻す」の記録が付かない
        icons.FilterBox.SelectedText = "play";
        Check(icons.FilterBox.CanUndo, "絞り込みで打った分は、欄の中で戻せる");
        icons.Close();
        icons.Open();
        Check(icons.FilterBox is { Text: "", CanUndo: false }, "記号の絞り込みは、開き直すと空から(前の字は戻らない)");
        icons.Close();
    }

    /// <summary>
    /// 普段の動作が書きかけの間は、見た目(名前・色・記号・値)も長く押した時の設定も、端末と設定のファイルでは前のまま。登録できた時に、まとめて入る。
    /// 先に入ると、端末で名前と動く物が食い違い、「長く押した時だけ」のスリープが短い押下で動く。
    /// </summary>
    private static void CheckDraftWhole(AppHost host, MainView view, PanelEditor ed)
    {
        // 長く押した時だけのスリープ → 「アプリを開く」(行き先はまだ) → 長く押した時を「なし」に
        ed.SelectButton("c");
        ed.Apply(d => d with { Label = "スリープ", Action = new PowerAction { Command = "sleep" }, LongOnly = true });
        var before = HandState(host);
        ed.ChangeAction(ActionCatalog.Get("openApp"), inner: false);
        LongPick(ed, LongMode.None);
        Check(HandState(host) == before && Saved(host, "c") is { LongOnly: true, Action: PowerAction { Command: "sleep" } } && LongShown(ed) == LongMode.None && ed.Draft is { LongOnly: false, Action: OpenAction },
            "普段の動作が書きかけの間は「長く押した時だけ」を外さない(短い押下でスリープしない)");

        // 見た目を手で直しても、動く物が替わるまでは前のまま
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "メモ帳";
        FocusOn(ed.ChangeButton);
        ed.Inspector.ColorList.Children.OfType<RadioButton>().First(r => (string)r.Tag == "yellow").IsChecked = true;
        Pick(ed.Inspector.IconPick, "text");
        Pick(ed.Inspector.Live.LiveBox, "clock");
        ed.UpdateLayout();
        var cell = HandCell(ed, 1, 2);
        Check(HandState(host) == before && cell.Unsaved && cell.Look!.Label == "スリープ", $"動作が書きかけの間は、手で直した名前・色・記号・値も保存しない(端末は「{cell.Look!.Label}」のまま): {Saved(host, "c")}");
        Check(ed.Draft is { Label: "メモ帳", Color: "yellow", Icon: "text", Live: "clock" } && ed.Inspector.Preview.Look!.Label == "メモ帳" && Shown(ed.DraftNote) && ed.DraftText.Text == Strings.Get("Draft_Note"), "直した分は書きかけに残り、右の欄の鍵に出る。まだ保存していない事も出る");

        // ほかのボタンを見て戻っても、1 つずつ元に戻しても
        ed.SelectButton("a");
        ed.SelectButton("c");
        Check(ed.Draft is { Label: "メモ帳", Color: "yellow", Icon: "text", Live: "clock", LongOnly: false, Action: OpenAction }, "ほかのボタンを見て戻っても、書きかけは全部残っている");
        ed.Undo();
        Check(ed.Draft is { Label: "メモ帳", Icon: "text", Live: null } && HandState(host) == before, "元に戻すは、書きかけの中の直しも 1 つずつ");
        ed.Redo();

        ed.ApplyCurrent(new OpenAction { Kind = "app", Target = @"C:\SampleApps\notepad.exe" });
        Check(Saved(host, "c") is { Label: "メモ帳", Color: "yellow", Icon: "text", Live: "clock", LongOnly: false, Action: OpenAction { Target: @"C:\SampleApps\notepad.exe" } } && !cell.Unsaved && !Shown(ed.DraftNote),
            $"登録できた時に、見た目も長く押した時の設定も、まとめて入る: {Saved(host, "c")}");
        ed.Undo();
        Check(HandState(host) == before && ed.Draft is { Label: "メモ帳", LongOnly: false }, "まとめて入った分は、1 回で戻る(書きかけに戻る)");
        Click(ed.DraftDiscard);
        Check(ed.Draft is { Label: "スリープ", Icon: "sleep" or null, Live: null, LongOnly: true, Action: PowerAction } && !cell.Unsaved && HandState(host) == before, "「書きかけをやめる」で、名前も長く押した時の設定も前のまま");

        // 長く押した時の動作を先に決めても、普段の動作が決まるまでは入らない
        ed.SelectButton("a");
        ed.SetKind("text");
        LongChoose(view, ed, "next");
        Check(Saved(host, "a") is { LongAction: null, Action: MediaAction { Command: "playPause" } } && ed.Draft?.LongAction is MediaAction { Command: "next" }, "普段の動作が書きかけの間は、長く押した時の動作も保存しない");
        ed.SetTypedText("こんにちは");
        Check(Saved(host, "a") is { Action: TextAction { Text: "こんにちは" }, LongAction: MediaAction { Command: "next" } } && !HandCell(ed, 0, 0).Unsaved, "普段の動作が決まると、一緒に入る");

        // 作ったばかりのボタンも同じ
        ed.CreateAt(1, 0, ActionCatalog.Get("openUrl"));
        var id = ed.SelectedId!;
        ed.Apply(d => d with { Label = "天気", Color = "teal" });
        Check(Saved(host, id) is { Action: PageAction } blank && blank.Label == Strings.Get("Act_openUrl") && ed.DraftText.Text == Strings.Get("Draft_NoteNew"), $"作ったばかりのボタンの名前も、行き先が決まるまでは書きかけ: {Saved(host, id)?.Label}");
        ed.ApplyCurrent(new OpenAction { Kind = "url", Target = "https://example.com/" });
        Check(Saved(host, id) is { Label: "天気", Color: "teal", Action: OpenAction }, "行き先が決まると、名前と色も入る");
    }

    /// <summary>
    /// 名前を打っている途中で、フォーカスが移らないまま起きる事の全部(落とす・引く・下絵とページのキー・メニュー・上の帯): 打った字は打っていたボタンに入り、ほかのボタンには入らない。
    /// </summary>
    private static void CheckTypedKept(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (file, script, panel) = (Path.Combine(dir, "typed.txt"), Path.Combine(dir, "typed.ps1"), Path.Combine(dir, "typed.json"));
        File.WriteAllText(file, "");
        File.WriteAllText(script, "exit 0\n");
        File.WriteAllText(panel, PanelFile.Export(HandPanel()));
        ed.Pick = kind => kind switch { PickKind.Import => panel, PickKind.Export => Path.Combine(dir, "typed-out.json"), _ => null };
        Await(host.ApplySettingsAsync(s => s with
        {
            Panel = PanelEdit.AddButton(s.Panel, "chat", new PanelButtonDef { Id = "script", Row = 0, Col = 0, Label = "script", Action = new ScriptAction { Path = script } }),
        }));
        view.Refresh();
        const string typed = "打ちかけ";
        int Typed() => host.Settings.Panel.Pages.SelectMany(p => p.Buttons).Count(b => b.Label == typed);
        void Leave() => FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null); // 選びの変わらない物は、ここで欄を離れて決まる

        foreach (var (what, act, count) in new (string, Action, int)[]
        {
            ("エクスプローラーから落とす", () => ed.AddDropped([PanelEdit.ActionOf(file)!], 1, 0), 1),
            ("受けない物を落とす", () => ed.AddDropped([], 1, 0), 1),
            ("画像でない物を画像として落とす", () => { ed.DropPicture(1, 2, file); Check(WaitFor(() => !ed.IsReading("c", sideB: false)), "読み終わる"); }, 1),
            ("別のマスを押す", () => ed.PickCell(1, 2), 1),
            ("空のマスを押す", () => ed.PickCell(1, 0), 1),
            ("マスの間を押す", ed.SelectNothing, 1),
            ("ほかのボタンを引いて動かす", () => ed.MoveButton("c", 1, 0), 1),
            ("ほかのボタンを Ctrl で引く", () => ed.CopyButton("c", 1, 0), 1),
            ("写して貼る", () => { ed.CopySelected(); ed.Paste(); }, 2),
            ("切って貼る", () => { ed.CutSelected(); ed.Paste(); }, 1),
            ("複製する", ed.DuplicateSelected, 2),
            ("別のページを開く", () => ed.OpenPage("game"), 1),
            ("Ctrl+PageDown", () => ed.PageKey(Key.PageDown), 1),
            ("ページを足す", ed.AddPage, 1),
            ("ひな形のページを足す", () => ed.AddTemplatePage("discord"), 1),
            ("ページを写す", () => ed.CopyPage("work"), 2),
            ("ページを動かす", () => ed.MovePage(1, 0), 1),
            ("ほかのページを消す", () => ed.RemovePage("game"), 1),
            ("帯の「パネルを開く」", ed.SelectFirstUnapproved, 1),
            ("書き出す", ed.Export, 1),
            ("読み込んで、元に戻す", () => { ed.Import(); view.ConfirmOverlay(); ed.Undo(); }, 1),
            ("長く押した時の札を替える", () => ed.SetLongMode(LongMode.Only), 1),
            ("Esc", () => view.CloseOverlay(), 1),
        })
        {
            ed.OpenPage("work");
            ed.SelectButton("a");
            FocusOn(ed.LabelBox);
            ed.LabelBox.Text = typed;
            act();
            Leave();
            var kept = Saved(host, "a")?.Label ?? "(切った)";
            Check((kept == typed || what == "切って貼る") && Typed() == count, $"名前を打っている途中で{what}: 打った字は、打っていたボタンにだけ入る({kept}・{Typed()} 個)");
            while (ed.CanUndo)
            {
                ed.Undo();
            }

            Check(Typed() == 0 && Saved(host, "a")?.Label == "A", $"{what}: 元に戻すと、打つ前");
        }

        // 段の後の待ちを打っている途中で、段を開く・足す・動かす
        foreach (var (what, act, at) in new (string, Action, int)[] { ("別の段を開く", () => ed.SelectPart(1), 0), ("段を足す", () => ed.AddMultiStep(), 0), ("段を動かす", () => ed.MoveMultiStep(0, 1), 1) })
        {
            ed.OpenPage("work");
            ed.SelectButton("a");
            ed.ApplyCurrent(new MultiAction { Steps = [new MultiStep(), new MultiStep { Action = new MediaAction { Command = "next" } }] });
            ed.SelectPart(0);
            FocusOn(ed.DelayBox);
            ed.DelayBox.Text = "700";
            act();
            Leave();
            var delays = ((MultiAction)Saved(host, "a")!.Action).Steps.Select(s => s.DelayMs).ToList();
            Check(delays[at] == 700 && delays.Sum() == 700, $"待ちを打っている途中で{what}: 打った数は、打っていた段に入る({string.Join('/', delays)})");
            while (ed.CanUndo)
            {
                ed.Undo();
            }
        }
    }

    /// <summary>
    /// 登録できない長さや数を打っても、打った物は書きかけに残る: ほかのボタンを見て戻っても、打った文のまま・赤い文のまま。端末と設定のファイルは前の物のままで、直すと入る。
    /// </summary>
    private static void CheckRefusedKept(AppHost host, MainView view, PanelEditor ed)
    {
        Await(host.ApplySettingsAsync(s => s with { Panel = s.Panel with { Pages = [TwinPage(), .. s.Panel.Pages, TwinActs()] } }));
        view.Refresh();
        ed.OpenPage("twin");
        var side = ed.Inspector;
        ed.SelectButton("t06");
        ed.Apply(d => d with { LongAction = new MultiAction { Steps = [new MultiStep(), new MultiStep { Action = new TextAction { Text = "長い方" } }] } });
        foreach (var (what, id, part, isLong, box, error, typed, code, good) in new (string What, string Id, int Part, bool Long, TextBox Box, TextBlock Error, string Typed, string Code, string Good)[]
        {
            ("1001 文字", "t02", 0, false, side.Root.TypeBox, side.Root.TextError, new string('字', 1001), "text_too_long", "短い文"),
            ("21 個の改行", "t02", 0, false, side.Root.TypeBox, side.Root.TextError, string.Concat(Enumerable.Repeat("行\r\n", 21)), "text_too_many_keys", "1 行"),
            ("音量の量", "t03", 0, false, side.Root.AudioStepBox, side.Root.AudioError, "40", "audio_step", "８"),
            ("0 の量", "t03", 0, false, side.Root.AudioStepBox, side.Root.AudioError, "0", "audio_step", "9"),
            ("トグルの A の文", "t04", 0, false, side.SideFields.TypeBox, side.SideFields.TextError, new string('字', 1001), "text_too_long", "消えている"),
            ("トグルの B の文", "t04", 1, false, side.SideFields.TypeBox, side.SideFields.TextError, new string('字', 1001), "text_too_long", "点いている"),
            ("B の側の名前", "t04", 1, false, side.LabelBBox, side.ToggleError, new string('字', 21), "label_too_long", "入"),
            ("段の後の待ち", "t05", 1, false, side.Multi.DelayBox, side.Multi.MultiError, "6000", "multi_delay", "１５００"),
            ("段の文", "t05", 2, false, side.Multi.Fields.TypeBox, side.Multi.Fields.TextError, new string('字', 1001), "text_too_long", "段"),
            ("長く押した時の段の待ち", "t06", 1, true, side.LongMulti.DelayBox, side.LongMulti.MultiError, "99999", "multi_delay", "400"),
            ("音の大きさ", "u00", 0, false, side.Root.SoundVolumeBox, side.Root.SoundError, "101", "sound_volume", "７"),
            ("音のファイル", "u00", 0, false, side.Root.SoundPathBox, side.Root.SoundPathError, @"\\server\a.wav", "network_path", @"C:\音\直した.wav"),
            ("タイマーの長さ", "u01", 0, false, side.Root.TimerMinBox, side.Root.TimerError, "1440", "timer_length", "2"),
            ("終わりに鳴らす音", "u01", 0, false, side.Root.SoundPathBox, side.Root.SoundPathError, @"C:\a.txt", "sound_type", ""),
            ("足す数", "u02", 0, false, side.Root.TimerStepBox, side.Root.TimerError, "0", "timer_step", "-3"),
            ("決まった音量", "u03", 0, false, side.Root.AudioLevelBox, side.Root.AudioError, "101", "audio_level", "0"),
            ("閉じるアプリ", "u04", 0, false, side.Root.CloseExeBox, side.Root.CloseError, "applicationframehost.exe", "close_store", "other.exe"),
        })
        {
            var acts = id[0] == 'u';
            ed.OpenPage(acts ? "acts" : "twin");
            var cell = HandCell(ed, 0, id[2] - '0');
            void Open()
            {
                ed.SelectButton(id);
                ed.SelectPart(part, isLong);
                ed.UpdateLayout();
            }

            bool Seen() => box.Text.ReplaceLineEndings() == typed.ReplaceLineEndings() && Shown(error) && error.Text == PanelEditor.ErrorText(code);
            var before = HandState(host);
            Open();
            FocusOn(box);
            box.Text = typed;
            FocusOn(ed.LabelBox);
            Check(Seen() && HandState(host) == before && Shown(ed.DraftNote) && cell.Unsaved, $"{what}: 欄を離れると、赤い文が出て、保存はされない(書きかけの印も出る)");
            ed.PickCell(1, acts ? 5 : 7);
            Open();
            Check(Seen() && HandState(host) == before && cell.Unsaved && Shown(ed.DraftNote), $"{what}: ほかのボタンを見て戻っても、打った物と赤い文が残っている({box.Text.Length} 字・{error.Text})");
            ed.SelectButton(acts ? "u10" : "t10");
            ed.SelectButton(id);
            ed.UpdateLayout();
            Check(HandGoes(view, () => Click(ed.DraftFix)) == box && Seen(), $"{what}: 「直す所へ」で、その欄へ");
            box.Text = good;
            FocusOn(ed.LabelBox);
            Check(HandState(host) != before && !cell.Unsaved && !Shown(error) && !Shown(ed.DraftNote), $"{what}: 直すと入る");
        }

        Check(Saved(host, "t03") is { Action: AudioAction { Step: 9 } } && Saved(host, "t04") is { Action: ToggleAction { A: TextAction { Text: "消えている" }, B: TextAction { Text: "点いている" }, LabelB: "入" } }
            && Saved(host, "t05") is { Action: MultiAction m } && m.Steps[1].DelayMs == 1500 && m.Steps[2].Action is TextAction { Text: "段" } && Saved(host, "t06") is { LongAction: MultiAction l } && l.Steps[1].DelayMs == 400,
            "直した物は、直した所に入っている(全角の数字も読む)");
        Check(Saved(host, "u00") is { Label: "直した", Action: SoundAction { Volume: 7, Path: @"C:\音\直した.wav" } } && Saved(host, "u01") is { Label: "one", Action: TimerAction { Seconds: 123, Sound: null } } && Saved(host, "u02")?.Action is TimerAction { Step: -3 }
            && Saved(host, "u03")?.Action is AudioAction { Command: "set", Level: 0, Target: "one.exe" } && Saved(host, "u04")?.Action is CloseAction { Exe: "other.exe" }, $"新しい動作の欄も同じ: {Saved(host, "u00")}");
        ed.OpenPage("twin");

        // 数として読めない物は、入れる所が無いので、今までどおり欄に残して赤い文を出すだけ
        ed.SelectButton("t03");
        var still = HandState(host);
        Commit(side.Root.AudioStepBox, "たくさん");
        Check(side.Root.AudioStepBox.Text == "たくさん" && side.Root.AudioError.Text == Strings.Get("Err_audio_step") && HandState(host) == still && !Shown(ed.DraftNote), "数でない量は、欄に残して赤い文");
        ed.SelectButton("t05");
        Commit(side.Multi.DelayBox, "abc");
        Check(side.Multi.DelayBox.Text == "abc" && side.Multi.MultiError.Text == Strings.Get("Err_multi_delay") && HandState(host) == still && !Shown(ed.DraftNote), "数でない待ちも同じ");

        // 直す所が 2 つある時: 見ている所の赤い文は、ほかの所の誤りに隠れない。「直す所へ」は先の方から
        ed.SelectButton("t14");
        ed.Apply(d => d with { Action = (ToggleAction)d.Action with { A = new TextAction(), LabelB = new string('字', 21) } });
        ed.SelectPart(1);
        Check(Shown(side.ToggleError) && side.ToggleError.Text == Strings.Get("Err_label_too_long"), $"A にも誤りがある時、B を開くと B の名前の赤い文: {side.ToggleError.Text}");
        ed.SelectPart(0);
        Check(side.SideFields.TextError.Text == Strings.Get("Err_text_empty") && !Shown(side.ToggleError), "A を開くと A の赤い文だけ");
        ed.SelectPart(1);
        Check(HandGoes(view, () => Click(ed.DraftFix)) == side.SideFields.TypeBox && ed.SideA.IsChecked == true, "直す所へ: A が先");
        ed.SelectButton("t15");
        ed.Apply(d => d with { Action = new MultiAction { Steps = [new MultiStep { Action = new TextAction() }, new MultiStep { DelayMs = 6000 }] } });
        ed.SelectPart(1);
        Check(Shown(side.Multi.MultiError) && side.Multi.MultiError.Text == Strings.Get("Err_multi_delay"), $"前の段にも誤りがある時、開いた段の待ちの赤い文: {side.Multi.MultiError.Text}");
        Check(HandGoes(view, () => Click(ed.DraftFix)) == side.Multi.Fields.TypeBox && side.Multi.PartCaption.Text == Strings.Format("Multi_Step", 1), "直す所へ: 前の段が先");
    }

    /// <summary>「開いているアプリから作る」の記号(アプリのアイコン)は自動で付いた物: 動作を替えると新しい動作の記号に替わって、保存できる。手で選んだ記号は残る。</summary>
    private static void CheckAppIcon(AppHost host, MainView view, PanelEditor ed)
    {
        const string exe = @"C:\SampleApps\Game\game.exe";
        ed.PickCell(1, 0);
        ed.CreateFromApp("game.exe", exe);
        var id = ed.SelectedId!;
        Check(Saved(host, id) is { Icon: PanelLimits.ExeIcon, Color: "blue", Label: "game" }, "アプリから作ると、記号はアプリのアイコン");
        var app = ActionCatalog.Get("openApp");
        foreach (var item in ActionCatalog.All.Where(i => i != app))
        {
            ed.ChangeAction(item, inner: false);
            var ready = PanelRules.CheckAction(ed.Draft!.Action, host.Settings.Panel) is null;
            Check(ed.Draft.Icon == item.Icon && ed.Draft.Color == item.Color && !Shown(ed.IconError) && (ready ? Saved(host, id)!.Icon == item.Icon && !Shown(ed.DraftNote) : Shown(ed.DraftNote)),
                $"アプリのボタンを「{item.Name}」に替えると、記号も替わる{(ready ? "(すぐ保存できる)" : "")}: {ed.Draft.Icon}");
            ed.ChangeAction(app, inner: false);
            Check(Saved(host, id) is { Icon: PanelLimits.ExeIcon, Action: OpenAction { Kind: "app", Target: exe } } && !Shown(ed.DraftNote), $"「{item.Name}」から「アプリを開く」に戻すと、アプリのアイコンも戻る");
        }

        Pick(ed.OpenKindBox, "file");
        Check(Saved(host, id) is { Icon: "file", Action: OpenAction { Kind: "file" } }, $"欄の中で種類を替えても同じ: {Saved(host, id)!.Icon}");
        ed.Undo();
        Pick(ed.IconPick, "star");
        ed.ChangeAction(ActionCatalog.Get("next"), inner: false);
        Check(Saved(host, id) is { Icon: "star", Action: MediaAction }, "手で選んだ記号は、動作を替えても残る");
    }

    /// <summary>
    /// 落とした .ps1・.bat・.cmd は、未承認の「スクリプト」になる(落としただけでは動く物にならない。INV-6)。登録できない場所の物は置かずに理由を出す。
    /// ほかの物と、「開く」の欄に自分で入れたスクリプトは「開く」のまま。欄の下に、「スクリプト」を勧める案内を出す。
    /// </summary>
    private static void CheckDropScript(AppHost host, MainView view, PanelEditor ed, string dir, Fakes fakes)
    {
        string At(string name)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, "");
            return path;
        }

        void Drop(int row, int col, params string[] files) => ed.Board.DropData(new DataObject(DataFormats.FileDrop, files), HandMid(ed, row, col));
        Await(host.ApplySettingsAsync(host.Settings with { AllowScriptActions = true }));
        view.Refresh();
        ed.OpenPage("chat");
        foreach (var name in new[] { "起動.ps1", "backup.bat", "SETUP.CMD" })
        {
            var path = At(name);
            Drop(0, 0, path);
            var b = HandAt(host, ed, 0, 0);
            Check(b is { Color: "green", Icon: "terminal", Action: ScriptAction { Approved: false, Args.Count: 0 } s } && s.Path == path && b.Label == Path.GetFileNameWithoutExtension(name) && b.Id == ed.SelectedId,
                $"{name} を落とすと、未承認の「スクリプト」: {b?.Action.GetType().Name}");
            Check(b is not null && PanelEditor.NeedsApproval(b) && HandCell(ed, 0, 0).NeedsApproval && Shown(ed.Fields.ApproveScriptButton) && ed.ScriptStateText.Text == Strings.Get("Script_Unapproved"), $"{name}: 承認が要る印と、「承認する」が出る");
            var (opens, starts) = (fakes.Opener.Opens, fakes.Scripts.Starts);
            Await(ed.TrySelectedAsync());
            Check(fakes.Opener.Opens == opens && fakes.Scripts.Starts == starts && ed.TryResultText.Text != Strings.Get("Result_ok"), $"{name}: 承認するまで動かない({ed.TryResultText.Text})");
            ed.Undo();
        }

        var before = HandState(host);
        Drop(0, 0, At("a&b.bat"));
        Check(HandState(host) == before && Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Err_bat_chars"), $"登録できない名前の .bat は置かずに理由を出す: {ed.ToastText.Text}");
        Drop(0, 0, At("ok.ps1"), At("c%d.cmd"), At("memo2.txt"));
        Check(HandPage(host, ed).Buttons is [{ Label: "ok", Action: ScriptAction }, { Label: "memo2", Action: OpenAction { Kind: "file" } }] && Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Err_bat_chars"), "いくつも落とした中に登録できない物があれば、残りを置いて、理由も出す");
        ed.Undo();
        Check(HandState(host) == before, "1 回で戻る");
        foreach (var name in new[] { "macro.vbs", "tool.py", "近道2.lnk", "bat.txt" })
        {
            Drop(0, 0, At(name));
            Check(HandAt(host, ed, 0, 0)?.Action is OpenAction { Kind: "file" }, $"{name} は今までどおり「ファイルを開く」");
            ed.Undo();
        }

        // 「開く」の欄に自分で入れたスクリプト: 登録はできる(FR-6)。欄の下に案内が出る
        var note = ed.Inspector.Root.OpenScriptNote;
        ed.CreateAt(1, 1, ActionCatalog.Get("openFile"));
        Check(!Shown(note), "行き先が空なら、案内は出さない");
        foreach (var (target, on) in new[] { (@"C:\Tools\run.BAT", true), (@"C:\Tools\run.txt", false), (@"C:\Tools\run.ps1", true), (@"C:\Tools\run.exe", false), (@"C:\Tools\run.cmd", true) })
        {
            Commit(ed.TargetBox, target);
            Check(Saved(host, ed.SelectedId)?.Action is OpenAction { Kind: "file" } o && o.Target == target && Shown(note) == on && (!on || note.Text == Strings.Get("Open_ScriptNote")), $"「ファイルを開く」の {Path.GetFileName(target)}: 保存して、案内は{(on ? "出す" : "出さない")}");
        }

        Commit(ed.TargetBox, "https://example.com/run.bat");
        Pick(ed.OpenKindBox, "url");
        Check(!Shown(note), "アドレスでは出さない");
    }

    /// <summary>手で書いたファイルの、9 段以上のマルチ(動かすのは今までどおり断る): 選んでも落ちず、札は 8 枚。赤い文を出したまま、1 段ずつ消すと直せる(9 段目は 8 枚目に出てくる)。</summary>
    private static void CheckTooManySteps(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var script = Path.Combine(dir, "ninth.ps1");
        File.WriteAllText(script, "exit 0\n");
        MultiAction Steps(int n) => new() { Steps = [.. Enumerable.Range(1, n).Select(i => new MultiStep { Action = i == 9 ? new ScriptAction { Path = script } : new TextAction { Text = "段" + i } })] };
        void Put(ButtonAction usual, ButtonAction? held) => Await(host.ApplySettingsAsync(s => s with
        {
            Panel = PanelEdit.ReplacePage(s.Panel, "work", p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == "a" ? b with { Action = usual, LongAction = held } : b)] }),
        }));
        foreach (var isLong in new[] { false, true })
        {
            var multi = isLong ? ed.Inspector.LongMulti : ed.Inspector.Multi;
            Put(isLong ? new MediaAction() : Steps(10), isLong ? Steps(10) : null);
            view.Refresh();
            var side = isLong ? "長く押した時" : "普段";
            List<string> All() => [.. ((MultiAction)(isLong ? ed.Draft!.LongAction : ed.Draft!.Action)!).Steps.Select(s => s.Action is TextAction t ? t.Text : "スクリプト")];
            bool Red() => Shown(multi.MultiError) && multi.MultiError.Text == Strings.Get("Err_multi_too_many");
            ed.SelectButton(null);
            ed.SelectButton("a");
            ed.UpdateLayout();
            Check(multi.Rows.Count == 8 && multi.Cards.Count == 8 && Red() && !multi.AddMultiStepButton.IsEnabled && !ed.TryButton.IsEnabled, $"{side}: 10 段のマルチを選んでも落ちず、札は 8 枚で、赤い文が出る({multi.Rows.Count} 枚)");
            Check(HandCell(ed, 0, 0).NeedsApproval, $"{side}: 札に出ない段のスクリプトも、承認の印に数える");
            ed.SelectFirstUnapproved();
            ed.UpdateLayout();
            Check(ed.SelectedId == "a" && multi.PartCaption.Text == Strings.Format("Multi_Step", 8), $"{side}: 札に出ない段のスクリプトを開こうとしても落ちない(最後の札を開く): {multi.PartCaption.Text}");
            Check(!multi.StepDownButton.IsEnabled && multi.StepKey(Key.Down, ModifierKeys.None, multi.Cards[7]) && multi.PartCaption.Text == Strings.Format("Multi_Step", 8), $"{side}: 8 枚目より下へは行かない");
            ed.MoveMultiStep(7, 0, isLong);
            Check(All() is ["段8", "段1", .., "段7", "スクリプト", "段10"] && Red(), $"{side}: 並べ替えても、見えない段は残る: {string.Join(' ', All())}");
            ed.Undo();
            var before = HandState(host);
            ed.SelectPart(7, isLong);
            ed.UpdateLayout();
            Click(multi.StepRemoveButton);
            ed.UpdateLayout();
            Check(All() is [.., "段7", "スクリプト", "段10"] && All().Count == 9 && multi.Rows.Count == 8 && multi.Rows[7].Glyph == Glyphs.Script && Red() && HandState(host) == before && HandCell(ed, 0, 0).Unsaved,
                $"{side}: 1 段消すと、9 段目が 8 枚目に出てくる。まだ多いので赤い文のまま、書きかけ: {string.Join(' ', All())}");
            Check(HandGoes(view, () => Click(ed.DraftFix)) == multi.StepRemoveButton, $"{side}: 「直す所へ」は、段を消すボタンへ");
            ed.SelectPart(0, isLong);
            ed.UpdateLayout();
            Click(multi.StepRemoveButton);
            ed.UpdateLayout();
            Check(All() is ["段2", .., "段7", "スクリプト", "段10"] && All().Count == 8 && multi.Rows.Count == 8 && !Red() && HandState(host) != before && !HandCell(ed, 0, 0).Unsaved, $"{side}: 8 段まで消すと、赤い文が消えて保存される: {string.Join(' ', All())}");
            ed.Undo();
            ed.Undo();
            Check(All().Count == 10 && Red() && HandState(host) == before && !HandCell(ed, 0, 0).Unsaved, $"{side}: 元に戻すと 10 段(落ちない)");
        }
    }

    /// <summary>段の札は、動作の名前と中身の短い文が同じ時は 1 度だけ出す(「次の曲 次の曲」にしない。英語では大文字小文字だけが違う物もある)。</summary>
    private static void CheckStepRows(AppHost host, MainView view, PanelEditor ed)
    {
        foreach (var lang in new[] { "en", "ja" })
        {
            Strings.UseLanguage(lang);
            var twice = new List<string>();
            foreach (var some in ActionCatalog.Inner.Chunk(MultiAction.MaxSteps))
            {
                var steps = new MultiAction { Steps = [.. some.Select(i => new MultiStep { Action = i.Make("work") })] };
                Await(host.ApplySettingsAsync(s => s with { Panel = PanelEdit.ReplacePage(s.Panel, "work", p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == "a" ? b with { Action = steps } : b)] }) }));
                view.Refresh();
                ed.SelectButton("a");
                Check(ed.MultiRows.Select(r => r.Kind).SequenceEqual(some.Select(i => i.Name)), $"{lang}: 段の札に、動作の名前: {string.Join("・", ed.MultiRows.Select(r => r.Kind))}");
                twice.AddRange(ed.MultiRows.Where(r => string.Equals(r.Kind, r.Summary, StringComparison.CurrentCultureIgnoreCase)).Select(r => $"{r.Kind} {r.Summary}"));
            }

            Check(twice.Count == 0, $"{lang}: 段の札に、同じ文を 2 度出さない: {string.Join("・", twice)}");
        }
    }
}
