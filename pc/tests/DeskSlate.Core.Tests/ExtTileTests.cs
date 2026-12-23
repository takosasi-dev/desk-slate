// 外部タイル(追補1)の検査・覚え・載せ方: AC-1〜AC-4・AC-6 のタイルの数・AC-7・AC-8・AC-10。ファイルには触らない(見張りは Platform.Tests)。
// 例は docs\test-vectors\ext-tiles.json。
using System.Text;
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public sealed class ExtTileTests
{
    private static readonly DateTimeOffset At = new FixedClock().UtcNow;

    /// <summary>通るファイル 1 つ。tiles は (id, 題, 本文, 値, 単位, 状態)。</summary>
    internal static byte[] File(string title, DateTimeOffset updatedAt, int ttlSec, params (string Id, string Title, string? Text, double? Value, string? Unit, string? State)[] tiles) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema = 1,
            title,
            updatedAt,
            ttlSec,
            tiles = tiles.Select(t => new { id = t.Id, title = t.Title, text = t.Text, value = t.Value, unit = t.Unit, state = t.State }),
        });

    private static ExtTileCheck Ok(string title = "TaskDeck", int ttlSec = 60, string state = "ok", string id = "today") =>
        ExtTileParser.Parse(File(title, At, ttlSec, (id, "今日のタスク", "残り 3 件", 3, "件", state)), At);

    private static DashTileDef Ext(string source, string id, string title = "") => new() { Id = $"g-{source}-{id}", Kind = "ext", Title = title, Source = source, ExtId = id };

    private static byte[] Bytes(JsonElement c)
    {
        var text = c.TryGetProperty("raw", out var raw) ? raw.GetString()! : c.GetProperty("file").GetRawText();
        var bytes = Encoding.UTF8.GetBytes((c.TryGetProperty("bom", out var bom) && bom.GetBoolean() ? "\uFEFF" : "") + text);
        return c.TryGetProperty("size", out var size) ? [.. bytes, .. Enumerable.Repeat((byte)' ', size.GetInt32() - bytes.Length)] : bytes;
    }

    // ---- 検査(ExtTileParser) ----

    [Fact]
    public void AC1_共通の例のとおりに通すか_理由と項目を返す()
    {
        var root = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "test-vectors", "ext-tiles.json"))).RootElement;
        var now = root.GetProperty("now").GetDateTimeOffset();
        var cases = root.GetProperty("cases").EnumerateArray().ToList();
        Assert.True(cases.Count(c => c.TryGetProperty("expect", out _)) >= 3);
        foreach (var c in cases)
        {
            var name = c.GetProperty("name").GetString();
            var got = ExtTileParser.Parse(Bytes(c), now);
            string? Want(string key) => c.TryGetProperty(key, out var v) ? v.GetString() : null;
            Assert.Equal((name, Want("reason"), Want("field")), (name, got.Reason, got.Field));
            if (!c.TryGetProperty("expect", out var expect))
            {
                Assert.Null(got.File); // 通らない物は丸ごと捨てる(D-5)
                continue;
            }

            var file = JsonSerializer.SerializeToElement(new { got.File!.Title, got.File.TtlSec, got.File.Tiles },
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
            Assert.True(JsonElement.DeepEquals(expect, file), $"{name}: {file}");
        }
    }

    [Fact]
    public void UTF8_でない文字は_JSON_として読めない()
    {
        // PowerShell 5.1 の既定(ANSI)と、> で書いた物(UTF-16)
        byte[] sjis = [.. "{\"schema\":1,\"title\":\""u8, 0x93, 0xFA, .. "\"}"u8];
        Assert.Equal("bad_json", ExtTileParser.Parse(sjis, At).Reason);
        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("{}")];
        Assert.Equal("bad_json", ExtTileParser.Parse(utf16, At).Reason);
    }

    [Fact]
    public void AC2_64KiB_を_1_バイト超えたら_中身を読まずに_too_large()
    {
        var reads = 0;
        ReadOnlyMemory<byte> Read()
        {
            reads++;
            return File("T", At, 60, ("a", "A", null, null, null, null));
        }

        Assert.Equal("too_large", ExtTileParser.Check(64 * 1024 + 1, Read, At).Reason);
        Assert.Equal(0, reads);
        Assert.Null(ExtTileParser.Check(64 * 1024, Read, At).Reason);
        Assert.Equal(1, reads);
        Assert.Equal("too_large", ExtTileParser.Check(10, () => new byte[64 * 1024 + 1], At).Reason); // 読んでいる間に伸びた
    }

    // ---- 覚え(ExtTileStore) ----

    private static ExtTileStore Store(List<string>? logs = null) => new(l => logs?.Add(l));

    [Fact]
    public void AC3_ttl_ちょうどまでは出し_1_秒過ぎると止まったとする()
    {
        var s = Store();
        s.Put("taskdeck", Ok(ttlSec: 60), At);
        Assert.Equal((3, (string?)null), (s.Look("taskdeck", "today", At.AddSeconds(60)).Item?.Value, s.Look("taskdeck", "today", At.AddSeconds(60)).Why));
        Assert.Equal((null, "stale"), s.Look("taskdeck", "today", At.AddSeconds(61)));
        var row = Assert.Single(s.Rows(At.AddSeconds(61)));
        Assert.Equal(("stale", 0, null), (row.Result, row.Tiles, row.ExpiresAt));
        Assert.Equal("bad_time", ExtTileParser.Parse(File("T", At.AddMinutes(6), 60, ("a", "A", null, null, null, null)), At).Reason);
    }

    [Fact]
    public void AC4_通らない物で置き換えても直前の中身を使い_古くなったら出さない()
    {
        var s = Store();
        s.Put("taskdeck", Ok(ttlSec: 60), At);
        s.Put("taskdeck", new ExtTileCheck(null, "bad_field", "tiles[1].title"), At.AddSeconds(5));
        Assert.Equal(3, s.Look("taskdeck", "today", At.AddSeconds(60)).Item?.Value);
        var alive = Assert.Single(s.Rows(At.AddSeconds(60)));
        Assert.Equal(("TaskDeck", At.AddSeconds(5), At.AddSeconds(60), 1, "bad_field", "tiles[1].title"),
            (alive.Title, alive.ReadAt, alive.ExpiresAt, alive.Tiles, alive.Result, alive.Field));
        Assert.Equal((null, "bad_form"), s.Look("taskdeck", "today", At.AddSeconds(61)));
        Assert.Equal(("bad_field", 0), (s.Rows(At.AddSeconds(61))[0].Result, s.Rows(At.AddSeconds(61))[0].Tiles));
    }

    [Fact]
    public void 見回りの前は不明_見回りの後に無ければ_ファイルがありません()
    {
        var s = Store();
        Assert.Equal((null, null), s.Look("taskdeck", "today", At));
        s.Seen([], []);
        Assert.Equal((null, "missing"), s.Look("taskdeck", "today", At));
        s.Put("taskdeck", Ok(), At);
        s.Seen(["taskdeck"], []);
        Assert.NotNull(s.Look("taskdeck", "today", At).Item);
        Assert.Equal((null, "no_tile"), s.Look("taskdeck", "yesterday", At));
        s.Seen([], []);
        Assert.Equal((null, "missing"), s.Look("taskdeck", "today", At));
        Assert.Equal("missing", Assert.Single(s.Rows(At)).Result);
        Assert.Empty(s.Choices);
        Assert.Equal("今日のタスク", s.Find("taskdeck", "today")?.Title); // 消えても、題は最後に見た物を出す
    }

    [Fact]
    public void 三回続けて読めなければ読めませんとし_それまでは前の結果のまま()
    {
        var s = Store();
        s.Put("a", Ok(ttlSec: 60), At);
        s.Fail("a");
        s.Fail("a");
        Assert.Equal("ok", s.Rows(At)[0].Result);
        s.Fail("a");
        Assert.Equal("unreadable", s.Rows(At)[0].Result);
        Assert.NotNull(s.Look("a", "today", At).Item); // 古くなるまでは前の中身
        Assert.Equal((null, "stale"), s.Look("a", "today", At.AddSeconds(61)));
        s.Put("a", Ok(), At);
        s.Fail("a");
        Assert.Equal("ok", s.Rows(At)[0].Result); // 読めたら数え直す

        s.Fail("b");
        Assert.Equal("waiting", s.Rows(At)[1].Result);
        Assert.Equal((null, null), s.Look("b", "x", At));
        s.Fail("b");
        s.Fail("b");
        Assert.Equal((null, "unreadable"), s.Look("b", "x", At));
    }

    [Fact]
    public void 多すぎて読まない物は画面に出し_消えた物とともに_増え続けない()
    {
        var s = Store();
        s.Put("a", Ok(), At);
        s.Seen(["a"], [.. Enumerable.Range(0, 40).Select(i => $"z{i:00}")]);
        Assert.Equal(["ok", .. Enumerable.Repeat("too_many", 16)], s.Rows(At).Select(r => r.Result));
        Assert.Equal(24, s.Unlisted);
        Assert.Equal((null, "too_many"), s.Look("z39", "x", At));

        // 名前を変えながら置くツールで、消えた物の行が溜まり続けない
        for (var i = 0; i < 50; i++)
        {
            s.Put($"run{i:00}", Ok(), At.AddSeconds(i));
            s.Seen([$"run{i:00}"], []);
        }

        Assert.Equal(17, s.Rows(At).Count);
        Assert.Equal("run33", s.Rows(At)[0].Name); // 残るのは新しい物から 16 個
        s.Clear();
        Assert.Empty(s.Rows(At));
        Assert.Equal((null, null), s.Look("run49", "today", At));
    }

    [Fact]
    public void 選べる物は_source_の題とタイルの題を並べて出し_古くなっても選べる()
    {
        var s = Store();
        s.Put("zeta", ExtTileParser.Parse(File("練習", At, 60, ("b", "二つ目", null, null, null, null), ("a", "一つ目", null, null, null, null)), At), At);
        s.Put("alpha", Ok(), At);
        s.Put("broken", new ExtTileCheck(null, "bad_json"), At);
        Assert.Equal([("alpha", "TaskDeck", "today", "今日のタスク"), ("zeta", "練習", "b", "二つ目"), ("zeta", "練習", "a", "一つ目")],
            s.Choices.Select(c => (c.Source, c.SourceTitle, c.Id, c.Title)));
    }

    // ---- 載せ方(TileBuilder・DashboardService) ----

    private static DashRig Rig(ExtTileStore? store, bool english = false, params DashTileDef[] tiles) => new(DashRig.With(tiles), store, english);

    [Fact]
    public void AC7_kind_ext_と_ID_で載り_消えてもタイルは残って_unavailable()
    {
        var store = Store();
        store.Put("taskdeck", Ok(state: "warn"), At);
        store.Seen(["taskdeck"], []);
        using var rig = Rig(store, false, Ext("taskdeck", "today"), DashRig.T("c", "cpu"));

        Assert.Equal("""{"pages":[{"id":"p1","name":"1","tiles":[{"id":"ext:taskdeck:today","kind":"ext","title":"今日のタスク","unit":"件"},{"id":"c","kind":"cpu","title":"c"}]}]}""",
            Encoding.UTF8.GetString(MessageJson.Serialize(rig.Service.Layout)));
        Assert.Equal(new DashTileData("warn", 3, "残り 3 件"), rig.Tile("ext:taskdeck:today")); // 値と文字の両方を載せる

        store.Seen([], []);
        Assert.Equal(new DashTileData("unavailable", Text: "ファイルがありません"), rig.Tile("ext:taskdeck:today"));
        Assert.Equal(["ext:taskdeck:today", "c"], rig.Service.Layout.Pages[0].Tiles.Select(t => t.Id));
        Assert.Equal(("今日のタスク", "件"), (rig.Service.Layout.Pages[0].Tiles[0].Title, rig.Service.Layout.Pages[0].Tiles[0].Unit)); // 並びは動かさない
    }

    [Fact]
    public void 題は付けた物が先で_無ければファイルの題_それも無ければ_source_と_id()
    {
        var store = Store();
        store.Put("taskdeck", Ok(), At);
        using var rig = Rig(store, false, Ext("taskdeck", "today", "机のタスク"), Ext("grindlog", "week"));
        Assert.Equal(["机のタスク", "grindlog / week"], rig.Service.Layout.Pages[0].Tiles.Select(t => t.Title));
    }

    [Theory]
    [InlineData("stale", "更新が止まっています", "Updates have stopped")]
    [InlineData("missing", "ファイルがありません", "The file is missing")]
    [InlineData("bad_form", "形が合いません", "The file is not in the right form")]
    [InlineData("no_tile", "ファイルにこのタイルがありません", "The file has no such tile")]
    [InlineData("too_many", "多すぎるため読んでいません", "Not read: too many files")]
    [InlineData("unreadable", "読めません", "Cannot be read")]
    [InlineData("off", "外部タイルがオフです", "External tiles are off")]
    public void 出せない理由の文は_PC_の表示の言葉に合わせる(string why, string ja, string en)
    {
        var store = Store();
        store.Seen([], []);
        switch (why)
        {
            case "stale":
                store.Put("s", ExtTileParser.Parse(File("T", At.AddMinutes(-2), 60, ("today", "A", null, null, null, null)), At), At);
                break;
            case "bad_form":
                store.Put("s", new ExtTileCheck(null, "bad_json"), At);
                break;
            case "no_tile":
                store.Put("s", Ok(id: "other"), At);
                break;
            case "too_many":
                store.Seen([], ["s"]);
                break;
            case "unreadable":
                for (var i = 0; i < 3; i++)
                {
                    store.Fail("s");
                }

                break;
        }

        foreach (var (english, text) in new[] { (false, ja), (true, en) })
        {
            using var rig = Rig(store, english, Ext("s", "today"));
            if (why == "off")
            {
                rig.Settings = rig.Settings with { Features = rig.Settings.Features with { Ext = false } };
            }

            Assert.Equal(new DashTileData("unavailable", Text: text), rig.Tile("ext:s:today"));
        }
    }

    [Fact]
    public void 見回りの前は不明_口が無ければオフ()
    {
        using var before = Rig(Store(), false, Ext("s", "today"));
        Assert.Equal(new DashTileData("unknown"), before.Tile("ext:s:today"));
        using var none = Rig(null, false, Ext("s", "today"));
        Assert.Equal("外部タイルがオフです", none.Tile("ext:s:today").Text);
    }

    [Fact]
    public void 手で直した設定で同じ物が_2_枚あっても_同じ_ID_を_2_回送らない()
    {
        using var rig = Rig(Store(), false, Ext("s", "a"), Ext("s", "a", "2 枚目") with { Id = "other" }, Ext("s", "b"));
        Assert.Equal(["ext:s:a", "ext:s:b"], rig.Service.Layout.Pages[0].Tiles.Select(t => t.Id));
    }

    [Fact]
    public async Task AC8_状態が_bad_に変わっても_DashAlert_を出さない()
    {
        var store = Store();
        using var rig = Rig(store, false, Ext("taskdeck", "today"));
        using var cts = new CancellationTokenSource();
        var run = rig.Service.RunAsync(cts.Token);
        foreach (var state in new[] { "ok", "bad", "ok", "bad" })
        {
            store.Put("taskdeck", Ok(state: state), At);
            Assert.Equal(state, rig.Tile("ext:taskdeck:today").State);
            await Task.Delay(20);
        }

        await cts.CancelAsync();
        await run;
        Assert.Empty(rig.Alerts);
    }

    [Fact]
    public void AC10_ログに出すのは_source_と結果の種類だけで_同じ結果は繰り返さない()
    {
        var logs = new List<string>();
        var store = Store(logs);
        using var rig = Rig(store, false, Ext("taskdeck", "today"));
        const string secretTitle = "ひみつの題";
        const string secretText = "ひみつの本文";
        var good = ExtTileParser.Parse(File(secretTitle, At, 60, ("today", secretTitle, secretText, 7, "件", "ok")), At);
        var bad = ExtTileParser.Parse(File(secretTitle, At, 60, ("today", secretTitle, secretText + new string('あ', 80), null, null, null)), At);
        Assert.Equal("bad_field", bad.Reason);
        for (var i = 0; i < 3; i++)
        {
            store.Put("taskdeck", good, At);
            store.Seen(["taskdeck"], []);
            Assert.Equal(secretText, rig.Tile("ext:taskdeck:today").Text);
        }

        store.Put("taskdeck", bad, At);
        store.Put("taskdeck", new ExtTileCheck(null, "too_large"), At);
        store.Fail("taskdeck");
        store.Fail("taskdeck");
        store.Fail("taskdeck");
        store.Seen([], ["zzz"]);
        rig.Service.Snapshot();
        lock (rig.Logs)
        {
            logs.AddRange(rig.Logs);
        }

        Assert.Equal(["外部タイル taskdeck: ok", "外部タイル taskdeck: bad_field", "外部タイル taskdeck: too_large", "外部タイル taskdeck: unreadable",
            "外部タイル taskdeck: missing", "外部タイル zzz: too_many"], logs);
        Assert.DoesNotContain("ひみつ", string.Concat(logs), StringComparison.Ordinal);
    }

    [Fact]
    public void 種類_ext_は足せる種類で_設定に_source_と_id_が残る()
    {
        Assert.Contains("ext", DashLimits.Kinds);
        var s = MessageJson.Deserialize<Settings>(Encoding.UTF8.GetBytes(
            """{"dashboard":{"pages":[{"id":"p","name":"p","tiles":[{"id":"a","kind":"ext","title":"","source":"taskdeck","extId":"today"},{"id":"b","kind":"ext","title":"壊れた設定"}]}]}}""")).Normalize();
        Assert.Equal(("taskdeck", "today"), (s.Dashboard.Pages[0].Tiles[0].Source, s.Dashboard.Pages[0].Tiles[0].ExtId));
        Assert.True(s.Features.Ext); // 書いていなければ真
        Assert.DoesNotContain("wireId", Encoding.UTF8.GetString(MessageJson.Serialize(s)), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["ext:taskdeck:today", "b"], s.Dashboard.ToLayout().Pages[0].Tiles.Select(t => t.Id));
        Assert.Equal((1, 1), DashPacking.Span("ext", null));
    }
}
