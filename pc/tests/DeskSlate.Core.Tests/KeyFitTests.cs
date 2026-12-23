// 端末の鍵の中身の大きさ(KeyFit)。例は docs\test-vectors\key-fit.json(端末の Sizes.kt の式を、どちらの実装とも別に書き直した物で作った)。
// 選べる行と列の全部で、中身が升からはみ出さない事も見る。
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public sealed class KeyFitTests
{
    private static JsonElement Vectors() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "test-vectors", "key-fit.json"))).RootElement;

    private static void Near(string where, float got, JsonElement want) => Assert.True(Math.Abs(got - want.GetSingle()) <= 0.001f, $"{where}: {got}(例は {want})");

    [Fact]
    public void 共通の例のとおりに大きさを決める()
    {
        var root = Vectors();
        var labels = root.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("text").GetString()!).ToList();
        Assert.All(root.GetProperty("labels").EnumerateArray(), l => Near(l.GetProperty("text").GetString()!, KeyFit.Units(l.GetProperty("text").GetString()!), l.GetProperty("units")));
        var cells = root.GetProperty("cells").EnumerateArray().ToList();
        Assert.Equal(2 * 5 * 7, cells.Count);
        foreach (var c in cells)
        {
            var (rows, cols, panel) = (c.GetProperty("rows").GetInt32(), c.GetProperty("cols").GetInt32(), c.GetProperty("panel"));
            var where = $"{panel} {rows}x{cols}";
            var (w, h) = KeyFit.Cell(rows, cols, panel[0].GetSingle(), panel[1].GetSingle());
            Near(where, w, c.GetProperty("w"));
            Near(where, h, c.GetProperty("h"));
            var k = KeyFit.Of(w, h);
            Near(where, k.Icon, c.GetProperty("icon"));
            Near(where, k.Label, c.GetProperty("label"));
            Near(where, k.Value, c.GetProperty("value"));
            Near(where, k.Gap, c.GetProperty("gap"));
            Near($"{where} 記号だけ", k.Alone(), c.GetProperty("alone"));
            Near($"{where} 192 px の絵だけ", k.Alone(192), c.GetProperty("art")[0]);
            Near($"{where} 48 px の絵だけ", k.Alone(48), c.GetProperty("art")[1]);
            Assert.Equal((where, c.GetProperty("lines").GetInt32(), c.GetProperty("iconWithValue").GetBoolean()), (where, k.Lines, k.IconWithValue));
            for (var i = 0; i < labels.Count; i++)
            {
                Near($"{where} 1 行の {labels[i]}", k.LabelFor(labels[i], 1), c.GetProperty("one")[i]);
                Near($"{where} {k.Lines} 行の {labels[i]}", k.LabelFor(labels[i], k.Lines), c.GetProperty("wrap")[i]);
            }
        }
    }

    [Fact]
    public void 選べる升の全部で_中身がはみ出さない()
    {
        foreach (var (pw, ph) in new[] { (KeyFit.PanelWidth, KeyFit.PanelHeight), (608f, 780f) })
        {
            for (var rows = PanelLimits.MinRows; rows <= PanelLimits.MaxRows; rows++)
            {
                for (var cols = PanelLimits.MinCols; cols <= PanelLimits.MaxCols; cols++)
                {
                    var (w, h) = KeyFit.Cell(rows, cols, pw, ph);
                    var k = KeyFit.Of(w, h);
                    var where = $"{rows}x{cols}";
                    Assert.True(k.Icon + k.Gap + (k.Lines * k.Label * KeyFit.Line) <= k.Room + 0.01f, where);
                    Assert.True((k.IconWithValue ? k.Icon + k.Gap : 0) + ((k.Label + k.Value) * KeyFit.Line) + k.Gap <= k.Room + 0.01f, where);
                    Assert.True(k.Icon <= k.Inner, where);
                    Assert.All(new[] { k.Alone(), k.Alone(PictureStore.MaxSide), k.Alone(16) }, size => Assert.InRange(size, 1f, Math.Min(k.Inner, k.Room)));
                    Assert.All(Enumerable.Range(1, PanelLimits.MaxLabel), n => Assert.InRange(k.LabelFor(new string('字', n), k.Lines), KeyFit.MinLabel, k.Label));
                }
            }
        }
    }
}
