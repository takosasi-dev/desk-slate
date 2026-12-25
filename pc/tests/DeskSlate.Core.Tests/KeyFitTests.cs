// 端末の鍵の中身の大きさ(KeyFit)。例は docs\test-vectors\key-fit.json(端末の Sizes.kt の式を、どちらの実装とも別に書き直した物で作った)。
// 選べる行と列の全部で、中身が升からはみ出さない事も見る。
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public sealed class KeyFitTests
{
    private static JsonElement Vectors(string name = "key-fit.json") => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "test-vectors", name))).RootElement;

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
            Assert.Equal((where, c.GetProperty("lines").GetInt32()), (where, k.Lines));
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
                    Assert.True(k.Icon <= k.Inner, where);
                    Assert.All(new[] { k.Alone(), k.Alone(PictureStore.MaxSide), k.Alone(16) }, size => Assert.InRange(size, 1f, Math.Min(k.Inner, k.Room)));
                    Assert.All(Enumerable.Range(1, PanelLimits.MaxLabel), n => Assert.InRange(k.LabelFor(new string('字', n), k.Lines), KeyFit.MinLabel, k.Label));
                }
            }
        }
    }

    /// <summary>値のある鍵(時計・残り時間・使用率など)。端末の試験と同じ例を読む。</summary>
    [Fact]
    public void 値のある鍵は_共通の例のとおりに大きさを決める()
    {
        var root = Vectors("value-fit.json");
        var texts = root.GetProperty("texts").EnumerateArray().Select(t => t.GetProperty("text").GetString()!).ToList();
        var cells = root.GetProperty("cells").EnumerateArray().ToList();
        Assert.True(cells.Count >= 20 && texts.Count >= 6);
        foreach (var c in cells)
        {
            var k = KeyFit.Of(c.GetProperty("w").GetSingle(), c.GetProperty("h").GetSingle());
            for (var t = 0; t < texts.Count; t++)
            {
                var n = 0;
                foreach (var (label, icon) in new[] { (true, true), (true, false), (false, true), (false, false) })
                {
                    var want = c.GetProperty("fits")[t][n++];
                    var got = ValueFit.Of(k, KeyFit.Units(texts[t]), label, icon);
                    var where = $"{c.GetProperty("cols")} x {c.GetProperty("rows")} {texts[t]} label={label} icon={icon}";
                    Near(where + " 値", got.Value, want[0]);
                    Near(where + " ラベル", got.Label, want[1]);
                    Near(where + " 記号", got.Icon, want[2]);
                    Assert.Equal((where, want[3].GetInt32() == 1), (where, got.Beside));
                }
            }
        }
    }

    /// <summary>つまみの輪は、どの升でもはみ出さない。輪の入らない低い升は、値の鍵の形(null)。数は端末の Sizes.kt と同じ式の答え。</summary>
    [Fact]
    public void つまみの輪は升に収まり_低い升では出さない()
    {
        for (var rows = PanelLimits.MinRows; rows <= PanelLimits.MaxRows; rows++)
        {
            for (var cols = PanelLimits.MinCols; cols <= PanelLimits.MaxCols; cols++)
            {
                var (w, h) = KeyFit.Cell(rows, cols);
                var k = KeyFit.Of(w, h);
                foreach (var label in new[] { true, false })
                {
                    if (DialFit.Of(k, label) is { } d)
                    {
                        Assert.True((2 * d.Radius) <= k.Inner + 0.01f && (d.Radius * (1 + DialFit.Foot)) + (label ? k.Label * KeyFit.Line : 0) <= k.Room + 0.01f, $"{rows}x{cols} {label} {d}");
                        Assert.True(d.Middle <= 2 * d.Radius * DialFit.Knob, $"{rows}x{cols}");
                    }
                }
            }
        }

        var usual = KeyFit.Cell(3, 5);
        Assert.Equal(57.32f, DialFit.Of(KeyFit.Of(usual.W, usual.H), label: true)!.Value.Radius, 0.01f);
        var low = KeyFit.Cell(6, 8);
        Assert.Null(DialFit.Of(KeyFit.Of(low.W, low.H), label: true));
    }
}
