// パネルの編集の、独立点検(2026-12-23)の軽い物の確かめ: 消えた物(監視・ページ・音量プリセット)を使っているボタンの理由と印、書き出し(前のファイルを壊さない・書きかけの数)、
// ページの写しの書きかけ、後から入れたアプリのアイコン。道具(Hand…)は EditorKeysChecks.cs にある。
using System.IO;
using System.Text.Json;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>
    /// 消えた物を使っているボタン。消した監視: 監視の欄に理由が出る(ボタンは動くので、下絵の印は付けない)。
    /// 消したページ・プリセットへ向いているボタンは押しても動かないので、直す所のあるボタンと同じ印と理由が下絵に出る(トグルの中・長く押した時の動作も)。選び直すと消える。
    /// </summary>
    private static void CheckGoneTargets(AppHost host, MainView view, PanelEditor ed)
    {
        static PanelButtonDef At(string id, int row, int col, ButtonAction action, ButtonAction? held = null, string? live = null) =>
            new() { Id = id, Row = row, Col = col, Label = id, Action = action, LongAction = held, Live = live };
        var toGame = new PageAction { PageId = "game" };
        var preset = new AudioAction { Command = "preset", Preset = "p1" };
        Await(host.ApplySettingsAsync(s => s with
        {
            Monitors = [SshMonitor, BotMonitor], MixerPresets = [FakePreset("p1", "配信", "dev-a", "ヘッドホン", 1)],
            Panel = PanelEdit.ReplacePage(s.Panel, "work", p => p with
            {
                Rows = 2, Cols = 5,
                Buttons =
                [
                    At("page", 0, 0, toGame), At("side", 0, 1, new ToggleAction { A = new MediaAction(), B = toGame }), At("held", 0, 2, new MediaAction(), toGame), At("preset", 0, 3, preset),
                    At("odd", 0, 4, new UnknownAction(JsonDocument.Parse("""{"type":"teleport"}""").RootElement)),
                    At("watch", 1, 0, new MediaAction(), live: "monitor:m-ssh"), At("step", 1, 1, new MultiAction { Steps = [new MultiStep { Action = new MediaAction() }, new MultiStep { Action = preset }] }),
                    At("fine", 1, 2, new PageAction { PageId = "chat" }),
                    At("same", 1, 3, new PageAction { PageId = "work" }), At("back", 1, 4, new ToggleAction { A = new MediaAction(), B = new PageAction { PageId = "work" } }),
                ],
            }),
        }));
        view.Refresh();
        ed.OpenPage("work");
        PanelCell Cell(string id) => ed.Board.Items.Single(c => c.Id == id);
        bool Marked(string id, string why) => Cell(id) is { } c && c.Look!.Marks == Glyphs.Warning && c.Status == Strings.Get(why) && c.Tip.Contains(Strings.Get(why), StringComparison.Ordinal);
        bool Plain(params string[] ids) => ids.All(id => Cell(id) is { Look.Marks: "", Status: "" });
        Check(Plain("page", "side", "held", "preset", "watch", "step", "fine") && Marked("odd", "Kind_unknown"), "行き先がある間は、印を出さない(読めない動作だけ)");

        // 行き先が自分のページ(作りかけのまま DeskSlate を終えた時に残る形)。押しても何も起きないので、印と理由。トグルの側は戻るのに使うので付けない
        ed.SelectButton("same");
        Check(Marked("same", "Page_Same") && Shown(ed.Fields.PageError) && ed.Fields.PageError.Text == Strings.Get("Page_Same") && !Shown(ed.DraftNote), $"自分のページへ移るボタンに、印と理由: {Cell("same").Status}");
        ed.SelectButton("back");
        ed.Inspector.SideB.IsChecked = true;
        Check(Plain("back") && !Shown(ed.Fields.PageError), "トグルの側が自分のページでも、何も言わない");
        ed.SelectButton("same");
        Pick(ed.Fields.PageTargetBox, "chat");
        Check(Plain("same") && !Shown(ed.Fields.PageError) && Saved(host, "same") is { Action: PageAction { PageId: "chat" } }, "ほかのページを選ぶと消える");

        // 監視
        var live = ed.Inspector.Live;
        ed.SelectButton("watch");
        Check(!Shown(live.LiveMonitorNote) && Shown(live.LiveMonitorBox), "監視がある間は、理由を出さない");
        var before = HandState(host);
        Await(host.ApplySettingsAsync(s => s with { Monitors = [BotMonitor] }));
        view.Refresh();
        Check(Shown(live.LiveMonitorNote) && live.LiveMonitorNote.Text == Strings.Get("Live_MonitorGone") && live.LiveMonitorBox.SelectedItem is null && !Shown(live.LiveError) && !Shown(ed.DraftNote) && HandState(host) == before && Plain("watch"),
            "使っている監視を消すと、監視の欄に理由が出る(ボタンは前のまま動く)");
        Pick(live.LiveMonitorBox, BotMonitor.Id);
        Check(!Shown(live.LiveMonitorNote) && Saved(host, "watch")?.Live == "monitor:" + BotMonitor.Id, "選び直すと消える");
        Await(host.ApplySettingsAsync(s => s with { Monitors = [] }));
        view.Refresh();
        Check(Shown(live.LiveMonitorNote), "監視が 1 つも無くなっても、理由が出る");
        Pick(live.LiveBox, "");
        Check(!Shown(live.LiveMonitorNote) && Saved(host, "watch") is { Live: null }, "「なし」にすると消える");

        // ページ
        ed.RemovePage("game");
        ed.OpenPage("work");
        foreach (var id in new[] { "page", "side", "held" })
        {
            Check(Marked(id, "Err_page_missing") && !Cell(id).Unsaved, $"消したページへ移るボタン({id})に、印と理由: {Cell(id).Look!.Marks.Length}・{Cell(id).Status}");
        }

        Check(Plain("fine", "preset", "step", "watch") && Marked("odd", "Kind_unknown"), "ほかのボタンには付かない。読めない動作の印は 1 つのまま");
        ed.SelectButton("page");
        ed.Apply(d => d with { Action = new TextAction() });
        Check(Cell("page").Look!.Marks == Glyphs.Rename && Cell("page").Status == Strings.Get("Draft_Mark"), $"直している途中は、書きかけの印だけ: {Cell("page").Status}");
        ed.DiscardDraft();
        Check(Marked("page", "Err_page_missing"), "書きかけをやめると、また出る");
        Pick(ed.Fields.PageTargetBox, "chat");
        Check(Plain("page") && Saved(host, "page") is { Action: PageAction { PageId: "chat" } }, "ページを選び直すと消える");

        // 音量プリセット
        Await(host.ApplySettingsAsync(s => s with { MixerPresets = [] }));
        view.Refresh();
        Check(Marked("preset", "Audio_PresetGone") && Marked("step", "Audio_PresetGone") && Plain("page", "fine", "watch"), $"消した音量プリセットのボタン(マルチの段も)にも、印と理由: {Cell("preset").Status}");
    }

    /// <summary>書き出し: 途中で失敗したら前のファイルがそのまま残り、書きかけの一時ファイルも残さない。書きかけのボタンがあれば、入ったのは今動いている方だと知らせる。</summary>
    private static void CheckExportSafe(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var path = Path.Combine(dir, "export-safe.json");
        const string old = "前に書き出した物";
        File.WriteAllText(path, old);
        ed.Pick = kind => kind == PickKind.Export ? path : null;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) // 置き換えを止める(ディスクが一杯・抜かれた、の代わり)
        {
            ed.Export();
            Check(ed.ToastText.Text == Strings.Get("Export_Failed"), $"書けなければ、そう知らせる: {ed.ToastText.Text}");
        }

        Check(File.ReadAllText(path) == old && !File.Exists(path + ".tmp"), "失敗しても、前のファイルはそのまま。一時ファイルも残さない");
        var done = Strings.Format("Export_Done", "export-safe.json");
        ed.Export();
        Check(File.ReadAllText(path) == HandState(host) && ed.ToastText.Text == done && !File.Exists(path + ".tmp"), "書けたら置き換わる。書きかけが無ければ、数は言わない");

        ed.SelectButton("a");
        ed.Apply(d => d with { Label = "直している", Action = new TextAction() });
        var saved = HandState(host);
        ed.Export();
        Check(File.ReadAllText(path) == saved && Saved(host, "a") is { Label: "A", Action: MediaAction } && ed.ToastText.Text == done + "\n" + Strings.Format("Export_Drafts", 1), $"書きかけがあれば、今動いている方で書き出した事と数を足す: {ed.ToastText.Text}");
        ed.SelectButton("c");
        ed.Apply(d => d with { Action = new KeysAction() });
        ed.OpenPage("game");
        ed.Export();
        Check(ed.ToastText.Text == done + "\n" + Strings.Format("Export_Drafts", 2), $"ほかのページの書きかけも数える: {ed.ToastText.Text}");
        ed.OpenPage("work");
        foreach (var id in new[] { "a", "c" })
        {
            ed.SelectButton(id);
            ed.DiscardDraft();
        }

        ed.Export();
        Check(ed.ToastText.Text == done, "書きかけをやめたら言わない");
    }

    /// <summary>ページの写し: 書きかけの中の「自分のページへ移る」(トグルの中・マルチの段・長く押した時)も、写しのページへ向ける。元のページの書きかけは変えない。</summary>
    private static void CheckCopyDrafts(AppHost host, MainView view, PanelEditor ed)
    {
        var (here, there) = (new PageAction { PageId = "work" }, new PageAction { PageId = "chat" });
        ButtonAction Half(ButtonAction page) => new MultiAction { Steps = [new MultiStep { Action = page }, new MultiStep { Action = new TextAction() }] };
        ed.SelectButton("a");
        ed.Apply(d => d with { Action = Half(here), LongAction = new ToggleAction { A = here, B = there } }); // 長い方のトグルは登録できない。書きかけの中身として持てればよい
        ed.SelectButton("c");
        ed.Apply(d => d with { LongAction = Half(there) });
        Check(HandCell(ed, 0, 0).Unsaved && HandCell(ed, 1, 2).Unsaved, "2 つとも書きかけ");
        ed.CopyPage("work");
        var id = ed.PageId!;
        Check(id != "work" && HandCell(ed, 0, 0).Unsaved && HandCell(ed, 1, 2).Unsaved, "写しにも書きかけが付く");
        static string To(ButtonAction? action) => string.Join(' ', PanelEditor.Parts(action!).Select(a => (a as PageAction)?.PageId ?? "-"));
        ed.PickCell(0, 0);
        Check(To(ed.Draft!.Action) == $"{id} -" && To(ed.Draft.LongAction) == $"{id} chat", $"写しの書きかけは、写しのページへ移る: {To(ed.Draft.Action)} | {To(ed.Draft.LongAction)}");
        ed.Apply(d => d with { Action = new MultiAction { Steps = [((MultiAction)d.Action).Steps[0]] }, LongAction = null });
        Check(HandAt(host, ed, 0, 0) is { Action: MultiAction { Steps: [{ Action: PageAction p }] } } && p.PageId == id, "直して保存しても、写しのページ");
        ed.PickCell(1, 2);
        Check(To(ed.Draft!.LongAction) == "chat -", "ほかのページへ移る物は、そのまま");
        ed.OpenPage("work");
        ed.PickCell(0, 0);
        Check(To(ed.Draft!.Action) == "work -" && To(ed.Draft.LongAction) == "work chat", "元のページの書きかけは変わらない");
    }

    /// <summary>後から入れたアプリのアイコン: 取れなかった物は、画面を開き直すと取り直す(1 秒ごとの描き直しや選び替えでは読みに行かない)。取れた物は取り直さない。</summary>
    private static void CheckLateIcon(AppHost host, MainView view, PanelEditor ed, Fakes fakes)
    {
        const string late = @"C:\SampleApps\Late\late.exe", here = @"C:\SampleApps\Here\here.exe";
        fakes.Icons.Missing = late;
        ed.PickCell(0, 2);
        ed.CreateFromApp("late.exe", late);
        ed.PickCell(1, 0);
        ed.CreateFromApp("here.exe", here);
        bool HasArt(int row, int col) => HandCell(ed, row, col).Look!.Art is not null;
        Check(!HasArt(0, 2) && HasArt(1, 0), "まだ入れていないアプリは、アイコン無し");
        fakes.Icons.Missing = null;
        var calls = fakes.Icons.Calls;
        ed.SelectButton("a");
        Await(host.ApplySettingsAsync(s => s with { Panel = PanelEdit.ReplacePage(s.Panel, "chat", p => p with { Name = "talk" }) }));
        view.Refresh();
        Check(!HasArt(0, 2) && fakes.Icons.Calls == calls, "見ている間は取り直さない(無い場所を、描くたびに読みに行かない)");
        view.ShowSection(MainView.StatusSection);
        view.ShowSection(MainView.PanelSection);
        Check(HasArt(0, 2) && HasArt(1, 0) && fakes.Icons.Calls == calls + 1, $"画面を開き直すと出る(取れていた物は取り直さない): {fakes.Icons.Calls - calls} 回");
    }
}
