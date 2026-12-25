// 地震(AC-25・AC-26): §8.5 の実物の報(Fixtures\p2p)を偽の IQuakeSocket から流し、一覧・重なりの除去・帯と DashAlert・取消・訓練・知らない code、
// つなぎ直しの間隔(5・10・20・40・80・160・300・300 秒、1 分以上つながった後は 5 秒から)、オフの間につながないことを確かめる。ネットにはつながない。
using System.Text.Json.Nodes;

namespace DeskSlate.Core.Tests;

public sealed class QuakeFeedTests
{
    private readonly FixedClock _clock = new();
    private readonly FakeQuakeSocket _socket = new();
    private readonly List<string> _logs = [];
    private readonly List<QuakeBanner> _warned = [];
    private Settings _settings = new() { QuakeEnabled = true };

    private QuakeFeed Feed(Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(_socket, () => _settings, _clock, l =>
        {
            lock (_logs)
            {
                _logs.Add(l);
            }
        }, sandbox: true, delay ?? ((_, ct) => Task.Delay(1, ct)), b =>
        {
            lock (_warned)
            {
                _warned.Add(b);
            }
        }, () => { });

    private static readonly string Detail = P2pFixtures.Read("ws_551_DetailScale.json"); // トカラ列島近海 M2.6 震度 1、_id
    private static readonly string Prompt = P2pFixtures.Read("ws_551_ScalePrompt.json"); // 震度速報: 震央とマグニチュードが不明
    private static readonly string Eew1 = P2pFixtures.Read("eew_prod_1.json"); // 千島列島、eventId 20261016123810 serial 1
    private static readonly string Eew2 = P2pFixtures.Read("eew_prod_2.json"); // 同じ地震の serial 2
    private static readonly string EewCancel = P2pFixtures.Read("eew_prod_3.json"); // 取消(earthquake は null)

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    [Fact]
    public async Task 実物の報を流すと一覧に4つの項目が出て_重なりを除き_警報で1回知らせる()
    {
        var settings = DashRig.With(DashRig.T("list", "quakeList"), DashRig.T("banner", "quakeBanner")) with { QuakeEnabled = true };
        using var rig = new DashRig(settings);
        rig.Quake.Script.Enqueue([Detail, Detail, Prompt, """{"code":555,"_id":"x1"}""", """{"code":9611,"_id":"x2"}""", Eew1, Eew2]);
        using var cts = new CancellationTokenSource();
        var run = rig.Service.RunAsync(cts.Token);
        await Until(() => rig.Service.Quake.Connected && rig.Service.Quake.Banner is not null);

        Assert.Equal(new DashTileData("ok", Text: "09/09 09:27 — M— 最大震度 3\n09/09 09:00 トカラ列島近海 M2.6 最大震度 1"), rig.Tile("list"));
        var detail = rig.Service.Quake.Recent[1];
        Assert.Equal(("6ae44f26e72797fa8afc4e7d", new DateTimeOffset(2023, 9, 9, 9, 0, 0, TimeSpan.FromHours(9)), "トカラ列島近海", 2.6, 10),
            (detail.Id, detail.Time!.Value, detail.Epicenter!, detail.Magnitude!.Value, detail.MaxScale!.Value));

        var text = "緊急地震速報(警報) 12:40 千島列島 参考の情報です";
        Assert.Equal(new DashTileData("bad", Text: text), rig.Tile("banner"));
        Assert.Equal([new DashAlertMsg("banner", "quake", text)], rig.Alerts); // serial 2 では知らせ直さない
        Assert.Equal([QuakeEndpoints.SandboxWs], rig.Quake.Connects);

        rig.Clock.Advance(TimeSpan.FromSeconds(179));
        Assert.Equal("bad", rig.Tile("banner").State);
        rig.Clock.Advance(TimeSpan.FromSeconds(1)); // quakeBannerSec(既定 180)で消える
        Assert.Equal(new DashTileData("ok"), rig.Tile("banner"));
        Assert.Null(rig.Service.BannerAlert());

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>仕様書 §8.5 に貼った 1 件。帯を出す長さは、設定の値に従う。</summary>
    [Fact]
    public async Task 仕様書の実物の報が一覧に出て_帯は設定の秒数で消える()
    {
        using var rig = new DashRig(DashRig.With(DashRig.T("list", "quakeList"), DashRig.T("banner", "quakeBanner")) with { QuakeEnabled = true, QuakeBannerSec = 60 });
        rig.Quake.Script.Enqueue([P2pFixtures.Read("ws_551_spec.json"), Eew1]);
        using var cts = new CancellationTokenSource();
        var run = rig.Service.RunAsync(cts.Token);
        await Until(() => rig.Service.Quake.Banner is not null);

        Assert.Equal(new DashTileData("ok", Text: "05/12 05:50 石川県能登地方 M2.4 最大震度 1"), rig.Tile("list"));
        rig.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal("bad", rig.Tile("banner").State);
        rig.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new DashTileData("ok"), rig.Tile("banner"));

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void 同じ_ID_を2回受けても1件のまま_REST_の_id_も見る()
    {
        var feed = Feed();
        feed.Accept(Detail);
        feed.Accept(Detail);
        var rest = JsonNode.Parse(Detail)!.AsObject(); // 別の報(発表の時刻が違う)を REST の形(id)で
        rest.Remove("_id");
        rest["id"] = "rest-1";
        rest["issue"]!["time"] = "2023/09/09 09:05:00";
        feed.Accept(rest.ToJsonString());
        feed.Accept(rest.ToJsonString());
        rest["issue"]!["time"] = "2023/09/09 09:06:00"; // 中身の組では別の報に見えても、ID が同じなら重なり
        feed.Accept(rest.ToJsonString());
        Assert.Equal(["6ae44f26e72797fa8afc4e7d", "rest-1"], feed.Status.Recent.Select(q => q.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void 出所で_id_が違っても同じ報の組なら1件()
    {
        // ShindoAtlas の §8.2: /history と /jma/quake で同じ報の id が違った(E-17 の組で突き合わせる)
        var feed = Feed();
        feed.Accept(Detail);
        var renumbered = JsonNode.Parse(Detail)!.AsObject();
        renumbered.Remove("_id");
        renumbered["id"] = "6ae424d164680b00075eada6";
        feed.Accept(renumbered.ToJsonString());
        Assert.Single(feed.Status.Recent);

        feed.Accept(Eew1);
        var eewAgain = JsonNode.Parse(Eew1)!.AsObject();
        eewAgain["id"] = "other-id";
        _clock.Advance(TimeSpan.FromSeconds(200)); // 帯が消えた後に同じ報がもう一度来ても出し直さない
        feed.Accept(eewAgain.ToJsonString());
        Assert.Single(_warned);
        Assert.Null(feed.Status.Banner);
    }

    [Fact]
    public void 直近5件を新しい順に持つ()
    {
        var feed = Feed();
        for (var i = 1; i <= 7; i++)
        {
            var q = JsonNode.Parse(Detail)!.AsObject();
            q["_id"] = $"q{i}";
            q["earthquake"]!["time"] = $"2026/11/{i:00} 1:02:03";
            feed.Accept(q.ToJsonString());
        }

        Assert.Equal(["q7", "q6", "q5", "q4", "q3"], feed.Status.Recent.Select(q => q.Id));
        Assert.Equal(new DateTimeOffset(2026, 11, 7, 1, 2, 3, TimeSpan.FromHours(9)), feed.Status.Recent[0].Time);
    }

    [Fact]
    public void 別の地震の取消では出ている警報を消さない()
    {
        var feed = Feed();
        feed.Accept(Eew1);
        var other = JsonNode.Parse(EewCancel)!.AsObject();
        other["id"] = "other-cancel";
        other["issue"]!["eventId"] = "20991231000000";
        feed.Accept(other.ToJsonString());
        Assert.False(feed.Status.Banner!.Cancelled);

        feed.Accept(EewCancel); // 出ている警報の取消は効く
        Assert.True(feed.Status.Banner!.Cancelled);
    }

    [Fact]
    public async Task つながるまでは受信中にしない()
    {
        _socket.Stuck = true;
        var feed = Feed();
        using var cts = new CancellationTokenSource();
        var run = feed.RunAsync(cts.Token);
        await Until(() => _socket.Connects.Count == 1);
        await Task.Delay(1300); // 前は 1 秒戻らなければ「つながった」とみなしていた
        Assert.False(feed.Status.Connected);
        Assert.Empty(_socket.Histories);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task 復帰ではつなぎ直しの待ちの途中でも待たずにつなぐ()
    {
        var waits = new List<TimeSpan>();
        int Waits()
        {
            lock (waits)
            {
                return waits.Count;
            }
        }

        var feed = Feed((t, ct) =>
        {
            lock (waits)
            {
                waits.Add(t);
            }

            return Task.Delay(Timeout.Infinite, ct);
        });
        using var cts = new CancellationTokenSource();
        var run = feed.RunAsync(cts.Token); // Script が空なので、つなぐたびにすぐ失敗する
        await Until(() => Waits() == 1);
        feed.Reconnect();
        await Until(() => Waits() == 2);
        Assert.Equal(2, _socket.Connects.Count);
        Assert.Equal([QuakeFeed.FirstWait, QuakeFeed.FirstWait], waits); // 倍にせず 5 秒から数え直す
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void 取消で文が変わり30秒で消える()
    {
        var feed = Feed();
        feed.Accept(Eew1);
        Assert.Single(_warned);
        feed.Accept(EewCancel);
        Assert.Equal("緊急地震速報(警報)は取り消されました", TileBuilder.BannerText(feed.Status.Banner!));
        Assert.Single(_warned); // 取消では知らせない
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(feed.Status.Banner);
    }

    [Fact]
    public void 訓練と試験の報は帯を出さずログに1行_知らない_code_と読めない報は捨てる()
    {
        var feed = Feed();
        var drill = JsonNode.Parse(Eew1)!.AsObject();
        drill["test"] = true;
        feed.Accept(drill.ToJsonString());
        Assert.Null(feed.Status.Banner);
        Assert.Empty(_warned);
        Assert.Single(_logs, l => l.Contains("訓練", StringComparison.Ordinal));

        feed.Accept("""{"code":552,"_id":"t1","areas":[]}""");
        feed.Accept("""{"code":"551"}""");
        feed.Accept("[1,2]");
        feed.Accept("{ 壊れた");
        Assert.Empty(feed.Status.Recent);
        Assert.Single(_logs, l => l.Contains("読めない", StringComparison.Ordinal));
    }

    [Fact]
    public void 知らない項目は無視し_欠けた項目は不明にする()
    {
        var feed = Feed();
        feed.Accept("""{"code":551,"_id":"bare","extra":{"x":1}}""");
        feed.Accept("""{"code":556,"_id":"bare-eew","issue":{"time":"壊れた時刻"}}""");
        Assert.Equal(new QuakeItem("bare", null, null, null, null), Assert.Single(feed.Status.Recent));
        Assert.Equal(_clock.UtcNow, feed.Status.Banner!.IssuedAt); // 時刻が読めなければ受けた時刻
        Assert.Null(feed.Status.Banner.Epicenter);
    }

    [Fact]
    public async Task つながったら履歴を1回取り_551_だけを一覧に使う()
    {
        var eewFromHistory = JsonNode.Parse(Eew1)!.AsObject();
        _socket.History = new JsonArray(JsonNode.Parse(P2pFixtures.Read("ws_551_DetailScale.json"))!, eewFromHistory).ToJsonString();
        _socket.Script.Enqueue([]); // つながって、何も来ない(1 秒でつながったとみなす)
        var feed = Feed();
        using var cts = new CancellationTokenSource();
        var run = feed.RunAsync(cts.Token);
        await Until(() => feed.Status.Recent.Count == 1);

        Assert.True(feed.Status.Connected);
        Assert.Null(feed.Status.Banner);
        Assert.Empty(_warned);
        Assert.Equal([QuakeEndpoints.SandboxRest], _socket.Histories);

        // 履歴に載っていた 556 が WebSocket で来たら、それは帯にする(履歴では見ていない扱い)
        feed.Accept(Eew1);
        Assert.Single(_warned);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task 失敗が続くとつなぎ直しの間隔が倍になり300秒で止まる()
    {
        using var cts = new CancellationTokenSource();
        var waits = new List<TimeSpan>();
        var feed = Feed((t, ct) =>
        {
            waits.Add(t);
            if (waits.Count == 8)
            {
                cts.Cancel();
            }

            return Task.CompletedTask;
        });
        await feed.RunAsync(cts.Token).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([5, 10, 20, 40, 80, 160, 300, 300], waits.Select(w => w.TotalSeconds));
        Assert.Equal(8, _socket.Connects.Count);
        Assert.All(_socket.Connects, u => Assert.Equal(QuakeEndpoints.SandboxWs, u));
        Assert.Empty(_socket.Histories); // つながらなかった回は履歴を取らない
    }

    [Fact]
    public async Task 一分以上つながった後の切断は5秒から数え直す()
    {
        using var cts = new CancellationTokenSource();
        var waits = new List<TimeSpan>();
        _socket.Script.Enqueue(null);
        _socket.Script.Enqueue(null);
        _socket.Script.Enqueue([Detail]);
        var feed = Feed((t, ct) =>
        {
            lock (waits)
            {
                waits.Add(t);
                if (waits.Count == 4)
                {
                    cts.Cancel();
                }
            }

            return Task.CompletedTask;
        });
        var run = feed.RunAsync(cts.Token);
        await Until(() => feed.Status.Connected);
        _clock.Advance(TimeSpan.FromSeconds(61));
        _socket.CloseCurrent(); // 10 分の強制切断に当たる
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([5, 10, 5, 10], waits.Select(w => w.TotalSeconds));
        // 続けて失敗しても 1 行。戻った事も残す(切れたままなのか後から分からなかった。2026-12-22)
        Assert.Equal(["地震の受信が切れた: IOException", "地震の受信が戻った", "地震の受信が切れた: IOException"], _logs);
    }

    [Fact]
    public async Task 一分より短い接続の切断は倍のまま()
    {
        using var cts = new CancellationTokenSource();
        var waits = new List<TimeSpan>();
        _socket.Script.Enqueue(null);
        _socket.Script.Enqueue([Detail]);
        var feed = Feed((t, ct) =>
        {
            lock (waits)
            {
                waits.Add(t);
                if (waits.Count == 3)
                {
                    cts.Cancel();
                }
            }

            return Task.CompletedTask;
        });
        var run = feed.RunAsync(cts.Token);
        await Until(() => feed.Status.Connected);
        _clock.Advance(TimeSpan.FromSeconds(59));
        _socket.CloseCurrent();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([5, 10, 20], waits.Select(w => w.TotalSeconds));
    }

    [Fact]
    public async Task quakeEnabled_が偽の間は1回もつながない()
    {
        _settings = new Settings();
        using var cts = new CancellationTokenSource();
        var polls = 0;
        var feed = Feed((t, ct) =>
        {
            if (++polls == 20)
            {
                cts.Cancel();
            }

            return Task.CompletedTask;
        });
        await feed.RunAsync(cts.Token).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(_socket.Connects);
        Assert.Empty(_socket.Histories);
        Assert.False(feed.Status.Enabled);
        Assert.False(feed.Status.Connected);
    }

    [Fact]
    public async Task オフにしたら切り_復帰ではすぐつなぎ直す()
    {
        _socket.Script.Enqueue([Detail]);
        _socket.Script.Enqueue([Prompt]);
        var waits = new List<TimeSpan>();
        var feed = Feed((t, ct) =>
        {
            lock (waits)
            {
                waits.Add(t);
            }

            return Task.Delay(10, ct);
        });
        using var cts = new CancellationTokenSource();
        var run = feed.RunAsync(cts.Token);
        await Until(() => feed.Status.Connected);

        feed.Reconnect();
        await Until(() => _socket.Connects.Count == 2 && feed.Status.Connected);
        Assert.Empty(waits); // 待たずにつなぎ直した

        _settings = new Settings();
        await Until(() => !feed.Status.Connected && waits.Count > 0);
        Assert.Equal(2, _socket.Connects.Count);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("2023/09/09 09:00:00", "2023-09-09T00:00:00Z")]
    [InlineData("2016/4/16 1:25:00", "2016-04-15T16:25:00Z")]
    [InlineData("2026/10/16 12:40:02.961", "2026-10-16T03:40:02.961Z")]
    [InlineData("2026/10/16 12:40", "2026-10-16T03:40:00Z")]
    public void 時刻は日本時間として読む(string text, string utc) =>
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), QuakeFeed.ParseJst(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2023-09-09T09:00:00+09:00")]
    public void 読めない時刻は_null(string? text) => Assert.Null(QuakeFeed.ParseJst(text));
}
