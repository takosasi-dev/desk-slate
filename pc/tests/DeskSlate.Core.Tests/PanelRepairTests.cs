// 手で書いたり直したりしたパネル(読み込むファイルと settings.json)の直し: ID が無い・重なる、マスが範囲の外・重なる、引数の null。
// 直さないと、画面で見えないボタンが残る、選んだ物と違うボタンが変わる・動く、編集の画面が落ちる。正しい並びは 1 字も変えない。
using System.Text.Json;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PanelRepairTests
{
    private static string Json(Panel p) => JsonSerializer.Serialize(p, SettingsStore.Options);

    private static string Places(PanelPageDef page) => string.Join(" ", page.Buttons.Select(b => $"{b.Label}@{b.Row},{b.Col}"));

    [Fact]
    public void ID_の無い物と重なる物には_新しい_ID_を付ける()
    {
        var panel = PanelFile.Import("""
            { "pages": [
              { "name": "手書き", "rows": 2, "cols": 3, "buttons": [
                { "row": 0, "col": 0, "label": "次", "action": { "type": "media", "command": "next" } },
                { "row": 0, "col": 1, "label": "ロック", "action": { "type": "power", "command": "lock" } },
                { "id": "x", "row": 0, "col": 2, "label": "前", "action": { "type": "media", "command": "prev" } } ] },
              { "id": "p2", "name": "写し", "rows": 2, "cols": 2, "buttons": [
                { "id": "x", "row": 0, "col": 0, "label": "スリープ", "action": { "type": "power", "command": "sleep" } },
                { "id": "p2", "row": 0, "col": 1, "label": "ページと同じ ID", "action": { "type": "page", "pageId": "p2" } } ] },
              { "id": "p2", "name": "3 枚目", "buttons": [] } ],
              "pageRules": [ { "exe": "code.exe", "pageId": "p2" } ] }
            """);

        List<string> ids = [.. panel.Pages.SelectMany(p => p.Buttons.Select(b => b.Id).Prepend(p.Id))];
        Assert.DoesNotContain("", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(("前", "p2"), (panel.Find("x")!.Value.Button.Label, panel.Pages[1].Id)); // 先に出た物の ID は変えない(決まりの行き先も)
        Assert.Equal("スリープ", panel.Find(panel.Pages[1].Buttons[0].Id)!.Value.Button.Label);
        Assert.Empty(PanelRules.CheckPanel(panel));
        Assert.Equal(Json(panel), Json(panel.Normalize())); // 直した物は、もう変わらない
    }

    [Fact]
    public void 範囲の外と同じマスのボタンは_空いたマスへ置く_空きが無ければ次のページへ()
    {
        PanelButtonDef At(string name, int row, int col) => Button(name, new MediaAction(), name) with { Row = row, Col = col };
        var page = new PanelPageDef { Id = "p", Name = "作業", Rows = 2, Cols = 2, Buttons = [At("外", 5, 7), At("中", 0, 0), At("同じ", 0, 0), At("負", -1, 0), At("右下", 1, 1), At("余り", 0, 9)] };
        var panel = new Panel { Pages = [page, new PanelPageDef { Id = "次", Name = "次" }] }.Normalize();

        Assert.Equal(["外@0,1 中@0,0 同じ@1,0 右下@1,1", "負@0,0 余り@0,1", ""], panel.Pages.Select(Places));
        Assert.Equal([("p", "作業", 2, 2), (panel.Pages[1].Id, "作業", 2, 2), ("次", "次", 3, 5)], panel.Pages.Select(p => (p.Id, p.Name, p.Rows, p.Cols)));
        Assert.Empty(PanelRules.CheckPanel(panel));
        Assert.Equal(Json(panel), Json(panel.Normalize()));
    }

    /// <summary>行と列の多すぎるページ(手で書いた物と、後の版で広がった時の物)。既定の 3 行 5 列に戻すと、並びが崩れたうえに入らないボタンが消え、次に保存した時に元のファイルからも無くなる。</summary>
    [Theory]
    [InlineData(7, 6, 6, 6)]
    [InlineData(6, 9, 6, 8)]
    [InlineData(1, 40, 2, 8)]
    public void 行と列の多すぎるページは_近い方の端に直し_ボタンは_1_つも落とさない(int rows, int cols, int keptRows, int keptCols)
    {
        List<PanelButtonDef> buttons = [.. Enumerable.Range(0, rows * cols).Select(i => Button($"b{i}", new MediaAction(), $"{i}") with { Row = i / cols, Col = i % cols })];
        var panel = new Panel { Pages = [new PanelPageDef { Id = "p", Name = "大きい", Rows = rows, Cols = cols, Buttons = buttons }] }.Normalize();

        Assert.All(panel.Pages, p => Assert.Equal(("大きい", keptRows, keptCols), (p.Name, p.Rows, p.Cols)));
        Assert.Equal(buttons.Select(b => b.Id).Order(), panel.Pages.SelectMany(p => p.Buttons).Select(b => b.Id).Order());
        Assert.All(panel.Pages[0].Buttons.Where(b => b.Id != "b0" && buttons.Any(o => o.Id == b.Id && o.Row < keptRows && o.Col < keptCols)), // 中にある物は動かさない
            b => Assert.Equal(buttons.Where(o => o.Id == b.Id).Select(o => (o.Row, o.Col)), [(b.Row, b.Col)]));
        Assert.Empty(PanelRules.CheckPanel(panel));
        Assert.Equal(Json(panel), Json(panel.Normalize()));
    }

    /// <summary>よその人のファイルには、大きさの決まりが無い。読み込む前の確かめ(数を見せて、やめられる)まで、落ちずに、待たせずに着く。</summary>
    [Fact]
    public void ボタンが_10_万個あるファイルでも_落ちずに直せる()
    {
        var panel = PanelFile.Import($$"""{ "pages": [ { "rows": 2, "cols": 2, "buttons": [ {{string.Join(",", Enumerable.Repeat("{}", 100_000))}} ] } ] }""");

        Assert.Equal((25_000, 100_000), (panel.Pages.Count, panel.Pages.Sum(p => p.Buttons.Count)));
        Assert.Equal(125_000, panel.Pages.SelectMany(p => p.Buttons.Select(b => b.Id).Prepend(p.Id)).Distinct().Count());
        Assert.Equal("too_many_pages", Assert.Single(PanelRules.CheckPanel(panel)).Code);
    }

    [Fact]
    public void ボタンと後ろのページの_ID_が同じなら_変えるのはボタンの方()
    {
        var panel = Of(Button("p2", new PageAction { PageId = "p2" }, "次へ"), Button("b", new MediaAction()));
        panel = (panel with { Pages = [.. panel.Pages, new PanelPageDef { Id = "p2", Name = "次" }], PageRules = [new PageRule { Exe = "code.exe", PageId = "p2" }] }).Normalize();

        Assert.Equal("次", Assert.Single(panel.Pages, p => p.Id == "p2").Name); // ページへ移る動作と、アプリの決まりの行き先が切れない
        Assert.Null(panel.Find("p2"));
        Assert.Equal(["次へ", "ボタン"], panel.Pages[0].Buttons.Select(b => b.Label));
        Assert.Empty(PanelRules.CheckPanel(panel));
    }

    [Fact]
    public void 引数の_null_は除き_9_段のマルチは削らずに断る()
    {
        var steps = string.Join(",", Enumerable.Range(1, 9).Select(i => $$"""{ "action": { "type": "open", "kind": "app", "target": "C:\\{{i}}.exe", "args": [null, "a{{i}}"] } }"""));
        var button = PanelFile.Import($$"""
            { "pages": [ { "id": "p", "rows": 2, "cols": 2, "buttons": [
              { "id": "m", "action": { "type": "multi", "steps": [ {{steps}} ] }, "longAction": { "type": "script", "path": "C:\\a.ps1", "args": ["x", null] } } ] } ] }
            """).Pages[0].Buttons[0];

        var opens = Assert.IsType<MultiAction>(button.Action).Steps.Select(s => (OpenAction)s.Action).ToList();
        Assert.Equal(Enumerable.Range(1, 9).Select(i => $"a{i}"), opens.Select(o => Assert.Single(o.Args)));
        Assert.Equal("multi_too_many", PanelRules.CheckAction(button.Action)); // 8 段だけ動かすことはしない
        Assert.Equal(["x"], ((ScriptAction)button.LongAction!).Args);
    }

    [Fact]
    public void 正しい並びは変えない()
    {
        var panel = Of(Button("a", Keys("ctrl+C", "F5")), Button("b", new MultiAction { Steps = [.. Enumerable.Repeat(new MultiStep { Action = new OpenAction { Kind = "app", Target = @"C:\a.exe", Args = ["-a", ""] } }, 8)] }),
            Button("c", new ToggleAction { A = new MediaAction(), B = new PageAction { PageId = "p2" } })) with { PageRules = [new PageRule { Exe = "code.exe", PageId = "p2" }] };
        panel = panel with { Pages = [panel.Pages[0] with { Buttons = [.. panel.Pages[0].Buttons.Reverse()] }, new PanelPageDef { Id = "p2", Name = "次", Rows = 6, Cols = 8, Buttons = [Button("z", new MediaAction()) with { Row = 5, Col = 7 }] }] };

        Assert.Equal(Json(panel), Json(panel.Normalize()));
    }
}
