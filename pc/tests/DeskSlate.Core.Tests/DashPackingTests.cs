// ダッシュボードの升目の置き方(DashPacking)と、タイルの大きさ(size)の設定・送る形。
// 例は docs\test-vectors\dash-packing.json(端末の DashGrid の試験も同じ物を読む。どちらの実装とも別に書いた物で作った)。
using System.Text;
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public sealed class DashPackingTests
{
    private static JsonElement Vectors() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "test-vectors", "dash-packing.json"))).RootElement;

    private static List<(string Kind, string? Size)> Tiles(JsonElement e) =>
        e.GetProperty("tiles").EnumerateArray().Select(t => (t.GetProperty("kind").GetString()!, t.TryGetProperty("size", out var s) ? s.GetString() : null)).ToList();

    [Fact]
    public void 共通の例のとおりに置く()
    {
        var all = Vectors().GetProperty("place").EnumerateArray().ToList();
        Assert.True(all.Count >= 20);
        foreach (var e in all)
        {
            var (cells, rows) = DashPacking.Place(Tiles(e), e.GetProperty("cols").GetInt32());
            var want = e.GetProperty("cells").EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Null ? (DashCell?)null : new DashCell(c[0].GetInt32(), c[1].GetInt32(), c[2].GetInt32(), c[3].GetInt32()));
            Assert.Equal((e.GetProperty("name").GetString(), string.Join(' ', want)), (e.GetProperty("name").GetString(), string.Join(' ', cells)));
            Assert.Equal(e.GetProperty("rows").GetInt32(), rows);
        }
    }

    [Fact]
    public void 共通の例のとおりに列の数を決める()
    {
        var all = Vectors().GetProperty("choose").EnumerateArray().ToList();
        Assert.True(all.Count >= 15);
        foreach (var e in all)
        {
            var got = DashPacking.Columns(Tiles(e), e.GetProperty("width").GetInt32(), e.GetProperty("height").GetInt32());
            Assert.Equal((e.GetProperty("name").GetString(), e.GetProperty("cols").GetInt32()), (e.GetProperty("name").GetString(), got));
        }
    }

    [Fact]
    public void 大きさは設定に残り_知らない値は捨て_端末へは決めた時だけ書く()
    {
        var s = MessageJson.Deserialize<Settings>(Encoding.UTF8.GetBytes(
            """{"dashboard":{"pages":[{"id":"p","name":"p","tiles":[{"id":"a","kind":"cpu","title":"CPU","size":"large"},{"id":"b","kind":"disk","title":"D","size":"huge"},{"id":"c","kind":"net","title":"N"}]}]}}""")).Normalize();
        Assert.Equal(["large", null, null], s.Dashboard.Pages[0].Tiles.Select(t => t.Size));
        Assert.Equal("""{"pages":[{"id":"p","name":"p","tiles":[{"id":"a","kind":"cpu","title":"CPU","size":"large"},{"id":"b","kind":"disk","title":"D"},{"id":"c","kind":"net","title":"N"}]}]}""",
            Encoding.UTF8.GetString(MessageJson.Serialize(s.Dashboard.ToLayout())));
    }
}
