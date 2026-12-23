// パネルの編集の、書き出しと読み込みの確かめ: 読み込む前に、動く物(長く押した時・トグルの A と B・マルチの段も)となくなる物を数えて見せる、画像も一緒に持ち運ぶ、しまえない画像があってもパネルは入る、形の悪いファイルで落ちない。
// 別の PC へ持っていった事にする時は、画像の置き場を空にして AppHost を作り直す(PictureStore は読んだ画像を覚えているため)。
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>種類ごとの数を、確かめの表の書き方で(並びは動作の一覧と同じ)。</summary>
    private static string FileCounts(params (string Kind, int Count)[] counts) =>
        counts.Length == 0 ? Strings.Get("Long_None") : string.Join("\n", counts.Select(c => $"{Strings.Get("Kind_" + c.Kind)} {c.Count}").Chunk(3).Select(line => string.Join(" / ", line)));

    private static Panel FilePanel(params PanelButtonDef[] buttons) =>
        new() { Pages = [new PanelPageDef { Id = "in", Name = "in", Rows = 3, Cols = 3, Buttons = [.. buttons.Select((b, i) => b with { Id = "in" + i, Row = i / 3, Col = i % 3, Label = "in" + i })] }] };

    /// <summary>そのパネルのファイルを読み込み、確かめを出した所で止める。表の値(押した時・長く押した時・なくなる動作)を返す。</summary>
    private static string[] FileAsk(MainView view, PanelEditor ed, string file, Panel panel)
    {
        File.WriteAllText(file, PanelFile.Export(panel));
        ed.Pick = kind => kind == PickKind.Import ? file : null;
        ed.Import();
        view.UpdateLayout();
        Check(Shown(view.Overlay) && Shown(view.OverlayFacts) && view.OverlayTitle.Text == Strings.Get("Import_Title"), "読み込むと、数えた表の付いた確かめが出る");
        var facts = view.OverlayFacts.ItemsSource.Cast<Fact>().ToList();
        Check(facts.Select(f => f.Label).SequenceEqual([Strings.Get("Import_Press"), Strings.Get("Import_Long"), Strings.Get("Import_Lost")]), "表は、押した時・長く押した時・なくなる動作");
        return [.. facts.Select(f => f.Value)];
    }

    /// <summary>読み込みの確かめ(点検の A2): 承認なしで動く物を、見せないまま入れない。</summary>
    private static void CheckImportCounts(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var file = Path.Combine(dir, "import.json");
        var (open, keys, script) = (new OpenAction { Kind = "app", Target = @"C:\x\a.exe" }, new KeysAction { Steps = [new KeyStep { Key = "F5" }] }, new ScriptAction { Path = @"C:\x\a.ps1", Sha256 = new string('a', 64), ApprovedAt = "2026-12-01T00:00:00+09:00" });
        var first = HandState(host);

        // 長い方だけに「開く」: 普段の動作だけを数えていると、見えない
        var said = FileAsk(view, ed, file, FilePanel(new PanelButtonDef { Action = new MediaAction(), LongAction = open }));
        Check(said[0] == FileCounts(("media", 1)) && said[1] == FileCounts(("open", 1)), $"長い方だけの「開く」も、確かめに出る: {said[0]} | {said[1]}");
        Check(view.OverlayBody.Text == Strings.Format("Import_Body", 3, 3, 1, 1), $"ページとボタンの数: {view.OverlayBody.Text}");
        view.CloseOverlay();
        Check(HandState(host) == first && !ed.CanUndo, "やめると、何も変わらない");

        // トグルの A と B・マルチの段・長い方のマルチ
        said = FileAsk(view, ed, file, FilePanel(
            new PanelButtonDef { Action = new ToggleAction { A = keys, B = open } },
            new PanelButtonDef { Action = new MultiAction { Steps = [new MultiStep { Action = new TextAction { Text = "a" } }, new MultiStep { Action = script }, new MultiStep { Action = open }] } },
            new PanelButtonDef { Action = keys, LongAction = new MultiAction { Steps = [new MultiStep { Action = open }, new MultiStep { Action = open }, new MultiStep { Action = script }] } }));
        Check(said[0] == FileCounts(("open", 2), ("keys", 2), ("text", 1), ("script", 1)), $"トグルの A と B・マルチの段の中も、1 つずつ数える: {said[0]}");
        Check(said[1] == FileCounts(("open", 2), ("script", 1)), $"長い方のマルチの段の中も: {said[1]}");
        view.CloseOverlay();

        // 「長く押した時だけ」のボタンは長く押した時に数え、使われない長い方(手で書いたファイル)も隠さない。押している間だけのキーは押した時
        said = FileAsk(view, ed, file, FilePanel(
            new PanelButtonDef { Action = new PowerAction(), LongOnly = true },
            new PanelButtonDef { Action = new AudioAction(), LongAction = open, LongOnly = true },
            new PanelButtonDef { Action = new KeysAction { Hold = true, Steps = keys.Steps }, LongAction = open, LongOnly = true }));
        Check(said[0] == FileCounts(("keys", 1)) && said[1] == FileCounts(("open", 2), ("audio", 1), ("power", 1)), $"長く押した時だけの物と、使われない長い方: {said[0]} | {said[1]}");
        view.CloseOverlay();

        // なくなる動作: 今の物のうち、読み込む物に同じ中身が無い分。長い方も数え、承認の違いは見ない
        var mine = FilePanel(
            new PanelButtonDef { Action = keys, LongAction = open },
            new PanelButtonDef { Action = keys },
            new PanelButtonDef { Action = script, LongAction = new UnknownAction(JsonDocument.Parse("""{"type":"teleport"}""").RootElement) },
            new PanelButtonDef { Action = new ToggleAction { On = true, A = open, B = new PowerAction() } });
        Await(host.ApplySettingsAsync(s => s with { Panel = mine }));
        view.Refresh();
        said = FileAsk(view, ed, file, FilePanel(new PanelButtonDef { Action = new MediaAction(), LongAction = keys }, new PanelButtonDef { Action = script.Unapproved() }));
        Check(said[2] == FileCounts(("unknown", 1), ("open", 2), ("keys", 1), ("power", 1)), $"なくなる動作は、長い方と読めない物も数え、読み込む物に残る分は数えない: {said[2]}");
        view.CloseOverlay();
        said = FileAsk(view, ed, file, mine with { Pages = [mine.Pages[0] with { Buttons = [.. mine.Pages[0].Buttons.Select(b => b with { LongAction = b.LongAction as OpenAction })] }] });
        Check(said[2] == FileCounts(("unknown", 1)), $"自分で書き出した物を読み戻すと、読めない動作の分だけがなくなる: {said[2]}");
        view.CloseOverlay();
        said = FileAsk(view, ed, file, new Panel());
        Check(said[0] == Strings.Get("Long_None") && said[1] == said[0] && said[2].Contains(FileCounts(("script", 1)), StringComparison.Ordinal), $"空のファイル: {string.Join(" | ", said)}");
        view.CloseOverlay();
        Check(FileCounts() == said[0] && host.Settings.Panel.Pages[0].Buttons.Count == 4, "ここまで、パネルは変わっていない");
    }

    /// <summary>進めた後: 承認は長い方も外れ、知らせから元に戻せる(承認も戻る)。書きかけは捨て、戻すと戻る。確かめの間に外で並びが変わっても、押した通りに入れ替わる。</summary>
    private static void CheckImportApply(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var file = Path.Combine(dir, "import2.json");
        var script = new ScriptAction { Path = @"C:\x\a.ps1", Sha256 = new string('a', 64), ApprovedAt = "2026-12-01T00:00:00+09:00" };
        ed.SelectButton("c");
        ed.SetKind("text");
        var before = HandState(host);
        FileAsk(view, ed, file, FilePanel(new PanelButtonDef { Action = script, LongAction = new MultiAction { Steps = [new MultiStep { Action = script }] } }));
        view.ConfirmOverlay();
        Check(host.Settings.Panel.Pages.Single().Buttons.Single() is { Action: ScriptAction { Approved: false }, LongAction: MultiAction { Steps: [{ Action: ScriptAction { Approved: false } }] } }, "読み込んだスクリプトは、長い方もマルチの段の中も未承認");
        Check(ed.PageId == "in" && ed.Draft is null && Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Import_Done") && ed.ToastGlyph.Text == Glyphs.Check && Shown(ed.ToastUndo), "読み込んだ最初のページが開き、「元に戻す」の付いた知らせが出る");
        Click(ed.ToastUndo);
        Check(HandState(host) == before && HandCell(ed, 1, 2).Unsaved && !Shown(ed.Toast), "知らせの「元に戻す」で、前の並びと書きかけに戻る");
        ed.Redo();
        Check(host.Settings.Panel.Pages.Single().Id == "in", "やり直せる");

        FileAsk(view, ed, file, FilePanel(new PanelButtonDef { Action = new PowerAction() }));
        Await(host.ApplySettingsAsync(s => s with { Panel = HandPanel() })); // 確かめを見ている間に、外で並びが変わる(描き直しは、まだ来ていない)
        view.ConfirmOverlay();
        Check(host.Settings.Panel.Pages.Single().Buttons.Single().Action is PowerAction && ed.ToastText.Text == Strings.Get("Import_Done"), "確かめの間に外で並びが変わっても、知らせの通りに入れ替わる");
        ed.Undo();
        Check(HandState(host) == PanelFile.Export(HandPanel()) && !ed.CanUndo, "元に戻すと、外で変わった後の並びへ(その前の物へは戻れない)");

        // 今と同じ中身のファイル(書き出してすぐ読み込んだ時)
        ed.SelectButton("a");
        ed.Apply(d => d with { Label = "前の直し" });
        FileAsk(view, ed, file, host.Settings.Panel);
        view.ConfirmOverlay();
        Check(ed.ToastText.Text == Strings.Get("Import_Done") && !Shown(ed.ToastUndo) && ed.CanUndo, "何も替わらない読み込みの知らせには、「元に戻す」を添えない(押すと、1 つ前の別の直しが戻ってしまう)");
    }

    /// <summary>形の悪いファイル(手で書いた物): 同じマスに 2 つ・マスの外・同じ ID・空の名前・上限より多いページ・行き先の無い決まり。落ちずに開けて、直せる。</summary>
    private static void CheckImportOdd(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var file = Path.Combine(dir, "import3.json");
        static PanelButtonDef B(string id, int row, int col) => new() { Id = id, Row = row, Col = col, Label = id, Action = new MediaAction() };
        var odd = new Panel
        {
            Pages =
            [
                new PanelPageDef { Id = "p", Name = "", Rows = 2, Cols = 2, Buttons = [B("x", 0, 0), B("y", 0, 0), B("x", 0, 1), B("z", 5, 7), B("w", -1, 0)] },
                new PanelPageDef { Id = "p", Name = "p2", Rows = 2, Cols = 2, Buttons = [B("x", 0, 0)] },
                .. Enumerable.Range(0, 25).Select(i => new PanelPageDef { Id = "q" + i, Name = "q" + i }),
            ],
            PageRules = [new PageRule { Exe = "a.exe", PageId = "none" }, new PageRule { Exe = "a.exe", PageId = "p" }],
        };
        FileAsk(view, ed, file, odd);
        view.ConfirmOverlay();
        Layout(view);
        Check(host.Settings.Panel.Pages.Count == 28 && ed.PagesList.Rows.Count == 28 && ed.Board.Items.Count == 4, "形の悪いファイルでも、開いて並べられる");
        var buttons = host.Settings.Panel.Pages[0].Buttons;
        foreach (var b in buttons)
        {
            ed.PickCell(b.Row, b.Col);
            ed.UpdateLayout();
            Check(ed.SelectedId == b.Id && ed.Draft?.Label == b.Label, $"ID とマスの間違いは読み込む時に直り、どのボタンも下絵で選べる: {b.Label}({b.Id})");
        }

        var next = host.Settings.Panel.Pages[1];
        Check(buttons.Select(b => b.Label).SequenceEqual(["x", "y", "x", "z"]) && next is { Name: "", Rows: 2, Cols: 2, Buttons: [{ Label: "w" }] }, $"入らない分は、すぐ後ろに足したページへ移る: {string.Join(' ', buttons.Select(b => b.Label))} / {string.Join(' ', next.Buttons.Select(b => b.Label))}");
        ed.PickCell(0, 0);
        ed.CutSelected();
        ed.PickCell(1, 1);
        ed.Paste();
        ed.OpenPage("q24");
        ed.MovePage(26, 0);
        ed.RemovePage("p");
        ed.AddPage();
        Check(ed.ToastText.Text == PanelEditor.ErrorText("too_many_pages"), "上限より多い間は、ページを足せない");
        while (ed.CanUndo)
        {
            ed.Undo();
        }

        Check(HandState(host) == PanelFile.Export(HandPanel()), "全部戻せば、読み込む前の並び");
    }

    /// <summary>画像を持ち運ぶ: 画像の無い PC で読み込むと画像も入る。しまえない・ファイルに入っていない時は、パネルだけを入れてそう知らせる。</summary>
    private static void CheckImportPictures(DataPaths paths)
    {
        var dir = Path.GetDirectoryName(paths.Settings)!;
        var file = Path.Combine(dir, "pictures.json");
        var (iconA, iconB) = ("", "");
        void Fresh(Panel panel, Action<AppHost, MainView, PanelEditor> check)
        {
            if (Directory.Exists(paths.Icons))
            {
                Directory.Delete(paths.Icons, recursive: true);
            }

            WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = panel }, new Fakes(), new FakeAdb(), host =>
            {
                var view = new MainView();
                view.Attach(host);
                view.ShowSection(MainView.PanelSection);
                Layout(view);
                view.PanelPage.Pick = _ => file;
                check(host, view, view.PanelPage);
                view.Detach();
            });
        }

        Fresh(HandPanel(), (host, view, ed) =>
        {
            Await(ed.UsePictureAsync("a", sideB: false, PictureAt(dir, "carry-red.png", Brushes.Red)));
            Await(ed.UsePictureAsync("b", sideB: true, PictureAt(dir, "carry-blue.png", Brushes.Blue)));
            (iconA, iconB) = (Saved(host, "a")!.Icon!, ((ToggleAction)Saved(host, "b")!.Action).IconB!);
            ed.Export();
            Check(ed.ToastText.Text == Strings.Format("Export_Done", "pictures.json") && File.ReadAllText(file).Contains(PanelLimits.PictureOf(iconB)!, StringComparison.Ordinal), "書き出したファイルに、画像も入る");
        });
        var whole = File.ReadAllText(file);
        Check(PanelFile.PicturesIn(whole, PanelFile.Import(whole)).Count == 2, "トグルの B の画像も書き出す");

        Fresh(new Panel(), (host, view, ed) =>
        {
            bool? ready = null;
            host.Changed += () => ready ??= host.Settings.Panel.Pages.Count == 0 ? null : host.Settings.Panel.Pictures().All(mark => host.Pictures.Read(mark) is not null);
            ed.Import();
            Check(Shown(view.Overlay) && !Directory.Exists(paths.Icons), "確かめを見ている間は、画像をまだ置かない");
            view.ConfirmOverlay();
            Check(ready == true, "並びが替わる時には、もう画像が置いてある(端末は、並びを受けるとすぐ画像を取りに来る)");
            Layout(view);
            Check(ed.ToastText.Text == Strings.Get("Import_Done") && PictureColor(ed, iconA) == Colors.Red && PictureColor(ed, iconB) == Colors.Blue && HandCell(ed, 0, 0).Look!.Art is not null,
                "画像の無い PC で読み込むと、画像も入って、下絵に出る");
        });

        Fresh(new Panel(), (host, view, ed) =>
        {
            File.WriteAllText(paths.Icons, ""); // フォルダの名前のファイルがあると、しまえない
            try
            {
                ed.Import();
                view.ConfirmOverlay();
                Check(host.Settings.Panel.Pages.Count == 3 && Saved(host, "a")!.Icon == iconA && ed.ToastText.Text == Strings.Format("Import_NoPictures", 2) && ed.ToastGlyph.Text == Glyphs.Info && Shown(ed.ToastUndo),
                    $"画像をしまえなくても、パネルは入れて、そう知らせる: {ed.ToastText.Text}");
            }
            finally
            {
                File.Delete(paths.Icons);
            }
        });

        // 1 枚だけ中身が合わないファイル(手で直した物): 合う方は入る
        var (markA, markB) = (PanelLimits.PictureOf(iconA)!, PanelLimits.PictureOf(iconB)!);
        File.WriteAllText(file, whole.Replace($"\"{markB}\":", $"\"{new string('0', 16)}\":", StringComparison.Ordinal));
        Fresh(new Panel(), (host, view, ed) =>
        {
            ed.Import();
            view.ConfirmOverlay();
            Check(host.Pictures.Read(markA) is not null && host.Pictures.Read(markB) is null && host.Pictures.Read(new string('0', 16)) is null && ed.ToastText.Text == Strings.Format("Import_NoPictures", 1),
                $"ファイルに入っていない画像も数えて知らせる: {ed.ToastText.Text}");
        });

        // 画像の所が壊れたファイル(同じ名前が 2 つ): 確かめを出さずに断る
        File.WriteAllText(file, whole.Replace($"\"{markB}\":", $"\"{markA}\":", StringComparison.Ordinal));
        Fresh(HandPanel(), (host, view, ed) =>
        {
            ed.Import();
            Check(!Shown(view.Overlay) && ed.ToastText.Text == Strings.Get("Import_Failed") && HandState(host) == PanelFile.Export(HandPanel()), "画像の所が壊れたファイルは、読み込まない");
        });
    }
}
