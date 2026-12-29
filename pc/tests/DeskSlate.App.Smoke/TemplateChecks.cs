// できあいのページ(ひな形)の確かめ: どれも日英で登録できる形・ラベルの長さ・前面のアプリの決まり・オフの動作の案内・「お試し」が設定なしで動くこと・固定ボタンの場所を空けること。
using System.Globalization;
using System.IO;
using System.Windows.Controls;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckTemplates(DataPaths paths)
    {
        foreach (var lang in new[] { "ja", "en" })
        {
            Strings.UseLanguage(lang);
            foreach (var name in PanelEditor.Templates)
            {
                var (page, rule) = PanelEditor.TemplatePage(name);
                var issues = PanelRules.CheckPanel(new Panel { Pages = [page], PageRules = rule is null ? [] : [rule] });
                Check(issues.Count == 0, $"[{lang}] ひな形「{page.Name}」は、そのまま登録できる形: {string.Join(' ', issues.Select(i => i.Code))}");
                var labels = page.Buttons.Select(b => b.Label).ToList();
                Check(labels.All(l => l.Length > 0 && new StringInfo(l).LengthInTextElements <= PanelLimits.MaxLabel) && labels.Distinct().Count() == labels.Count,
                    $"[{lang}] 「{page.Name}」のラベルは空でなく、20 文字までで、重ならない: {string.Join(" / ", labels)}");
                Check(!page.Buttons.SelectMany(PanelEditor.ActionsOf).SelectMany(PanelEditor.Parts).Any(a => a is ScriptAction or OpenAction or PowerAction or CloseAction or UnknownAction),
                    $"[{lang}] 「{page.Name}」に、スクリプト・開く・閉じる・電源は入れない");
                Check(PanelEditor.TemplatePage(name).Page.Buttons.Select(b => b.Id).Intersect(page.Buttons.Select(b => b.Id)).Any() == false, $"[{lang}] 「{page.Name}」のボタンの ID は毎回新しい");
            }
        }

        Strings.UseLanguage("ja");
        Check(PanelEditor.Templates.SelectMany(t => PanelEditor.TemplatePage(t).Page.Buttons).Where(b => b.LongOnly).Select(b => b.Action).ToList() is [ObsAction { Command: "stream" }], "長く押した時だけ動くのは、配信のボタンだけ");
        var fakes = new Fakes();
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = HandPanel() }, fakes, new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.PanelSection);
            var ed = view.PanelPage;

            // どの組も一覧から足せる(空のページの次に、決めた順で)
            Check(ed.PagesList.AddMenu().Items.Cast<MenuItem>().Select(i => (string)i.Header).SequenceEqual([Strings.Get("Page_Blank"), .. PanelEditor.Templates.Select(t => Strings.Get("Template_" + t))]),
                "「ページを足す」の中身は、空のページと、ひな形の全部");

            // オフの動作のあるページは足した時にそう言い、無いページは何も言わない
            var before = host.Settings.Panel.PageRules.Count;
            ed.AddTemplatePage("sound");
            Check(!Shown(ed.Toast) && host.Settings.Panel.PageRules.Count == before, "音: すぐ動く物だけなので何も言わない。前面のアプリの決まりも足さない");
            ed.AddTemplatePage("record");
            Check(Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Kind_Off_obs") && RuleOf("obs64.exe") is { Back: false }, $"録画: OBS を使う設定がオフなら、オンにする所を言う: {ed.ToastText.Text}");
            ed.AddTemplatePage("kanade");
            Check(Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Tpl_KeysOff") && RuleOf("kanade daw.exe") is { Back: true } r && r.PageId == ed.PageId,
                $"KANADE DAW: キーの動作がオフなら、オンにする所を言う。離れたら前の画面に戻す決まりが付く: {ed.ToastText.Text}");
            ed.SelectButton(null);
            Await(host.ApplySettingsAsync(host.Settings with { AllowKeyActions = true }));
            ed.Refresh(force: true);
            ed.AddTemplatePage("kanade");
            Check(ed.ToastText.Text != Strings.Get("Tpl_KeysOff") || !Shown(ed.Toast), "キーの動作がオンなら、何も言わない");
            Check(host.Settings.Panel.PageRules.Count(x => x.Exe == "kanade daw.exe") == 1 && RuleOf("kanade daw.exe")!.PageId != ed.PageId, "2 枚目を足しても、決まりは初めのページのまま");

            // お試し: 頭の番号の順に並び、何も用意しなくても全部動く(声のアプリは偽の口が鳴らしている)
            ed.AddTemplatePage("tryout");
            var page = host.Settings.Panel.Pages.Single(p => p.Id == ed.PageId);
            Check(page.Buttons.Select((b, i) => b.Label.StartsWith($"{i + 1} ", StringComparison.Ordinal) && (b.Row * page.Cols) + b.Col == i).All(x => x), "お試し: 左上から番号の順に並ぶ");
            foreach (var b in page.Buttons)
            {
                ed.SelectButton(b.Id);
                Await(ed.TrySelectedAsync());
                Check(ed.TryResultText.Text == (b.LongAction is null ? Strings.Get("Result_ok") : Strings.Format("Try_Short", Strings.Get("Result_ok"))), $"お試し「{b.Label}」が、足したまま動く: {ed.TryResultText.Text}");
            }

            // 固定ボタンのある設定に足す: どのひな形も、そのマスを空けて同じ順に並ぶ(列や行が足りなければ増やす)
            var pinned = new Panel
            {
                Pages =
                [
                    new PanelPageDef { Id = "a", Name = "a", Rows = 2, Cols = 3, Buttons = [Pin("a1", 0, 0), Pin("a2", 1, 2)] },
                    new PanelPageDef { Id = "b", Name = "b", Rows = 4, Cols = 6, Buttons = [Pin("b1", 3, 5)] },
                    new PanelPageDef { Id = "shut", Name = "shut", Rows = 2, Cols = 2, Folder = true },
                ],
                PageRules = [new PageRule { Exe = "discord.exe", PageId = "a" }, new PageRule { Exe = "obs64.exe", PageId = "gone" }, new PageRule { Exe = "kanade daw.exe", PageId = "shut" }],
            };
            Await(host.ApplySettingsAsync(host.Settings with { Panel = pinned }));
            ed.Refresh(force: true);
            var ids = PanelEditor.Templates.ToDictionary(t => t, t =>
            {
                ed.AddTemplatePage(t);
                return ed.PageId!;
            });
            foreach (var (t, id) in ids)
            {
                var added = host.Settings.Panel.Pages.Single(p => p.Id == id);
                Check(host.Settings.Panel.PinsOn(added) is { Count: 3 } pins && pins.All(p => p.State == PinState.Shown), $"「{added.Name}」に、固定ボタンが 3 つとも出る: {added.Rows}×{added.Cols}");
                Check(added.Buttons.Select(b => b.Label).SequenceEqual(PanelEditor.TemplatePage(t).Page.Buttons.Select(b => b.Label)) && added.Buttons.Zip(added.Buttons.Skip(1)).All(x => (x.First.Row, x.First.Col).CompareTo((x.Second.Row, x.Second.Col)) < 0),
                    $"「{added.Name}」のボタンは、空けても同じ順");
            }

            Check(PanelRules.CheckPanel(host.Settings.Panel).Count == 0, "空けて並べたページも、登録できる形");
            Check(RuleOf("discord.exe")!.PageId == "a", "ほかのページを出すアプリは、そのまま");
            Check(RuleOf("obs64.exe")!.PageId == ids["record"] && RuleOf("kanade daw.exe") is { Back: true } k && k.PageId == ids["kanade"], "行き先が無い・フォルダになっている決まりは、足したページに置き換える");
            var full = PanelEditor.TemplatePage("sound").Page;
            Check(PanelEditor.Around(full, []) == full && PanelEditor.Around(full, [.. Enumerable.Range(0, 24).Select(i => (i / 4, i % 4))]) == full, "空けるマスが無い時と、どうしても入り切らない時は、元の並びのまま");
            view.Detach();

            static PanelButtonDef Pin(string id, int row, int col) => new() { Id = id, Row = row, Col = col, Label = id, Action = new MediaAction(), Pinned = true };

            PageRule? RuleOf(string exe) => host.Settings.Panel.PageRules.FirstOrDefault(x => x.Exe == exe);
        });
    }

    /// <summary>できあいのページの写真(--shots <フォルダ> templates で、これだけ): 足した時のままの下絵・この PC でオフの動作の印・足した時の案内。</summary>
    private static void TemplateShots(string lang, string outDir)
    {
        var settings = new Settings { Language = lang, UsbEnabled = false, Panel = HandPanel() };
        WithDesk(DataPaths.Resolve(), new DeskAudio(Session("chrome.exe", 60), Session("discord.exe", 85)), new Fakes(), settings, (host, main) =>
        {
            main.View.ShowSection(MainView.PanelSection);
            var stage = Stage(main);
            foreach (var name in PanelEditor.Templates)
            {
                Shot(stage, W, 800, Path.Combine(outDir, $"template-{name}-{lang}.png"));
                main.View.PanelPage.AddTemplatePage(name);
                Pump();
                Shot(stage, W, 800, Path.Combine(outDir, $"template-{name}-{lang}.png"));
            }
        });
    }
}
