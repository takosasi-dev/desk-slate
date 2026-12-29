// 前面のアプリに合わせて端末の画面を替える・戻す(AutoScreens と DeskHub。docs/protocol.md「前面のアプリに合わせる」): 決まりの表、送る枠と順、
// つないだ直後の送り直し、遅い線・切れた線、設定の読み書き。時計は偽物(見回りの 250 ms だけは本物の時間で待つ)。
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

internal static class ScreenSamples
{
    /// <summary>
    /// 戻す決まり: game・other → d2、work → d3、editor → p2、both → d3 と p2。戻さない決まり: code → p2、clock → d2。
    /// mixed は d3(戻す)と p2(戻さない)、mixed2 は d2(戻さない)と p2(戻す)。gone は行き先のページが無い。
    /// </summary>
    public static Settings Make() => new()
    {
        Panel = Of(Button("a", new MediaAction())) with
        {
            Pages = [Of(Button("a", new MediaAction())).Pages[0], new PanelPageDef { Id = "p2", Name = "編集" }],
            PageRules = [Rule("code.exe", "p2"), Rule("editor.exe", "p2", true), Rule("both.exe", "p2", true), Rule("mixed.exe", "p2"), Rule("mixed2.exe", "p2", true), Rule("gone.exe", "p9", true)],
        },
        Dashboard = new Dashboard
        {
            Pages =
            [
                Page("d1"),
                Page("d2", ("game.exe", true), ("other.exe", true), ("clock.exe", false), ("mixed2.exe", false)),
                Page("d3", ("work.exe", true), ("both.exe", true), ("mixed.exe", true)),
            ],
        },
    };

    /// <summary>同じ見本の、戻す決まりを全部外した物(アプリの決まりは残す)。</summary>
    public static Settings WithoutBack()
    {
        var s = Make();
        return s with
        {
            Panel = s.Panel with { PageRules = [.. s.Panel.PageRules.Select(r => r with { Back = false })] },
            Dashboard = new Dashboard { Pages = [.. s.Dashboard.Pages.Select(p => p with { Apps = p.Apps?.Select(a => a with { Back = false }).ToList() })] },
        };
    }

    private static PageRule Rule(string exe, string page, bool back = false) => new() { Exe = exe, PageId = page, Back = back };

    private static DashPageDef Page(string id, params (string Exe, bool Back)[] apps) => new()
    {
        Id = id,
        Name = id,
        Tiles = [new DashTileDef { Id = "t-" + id, Kind = "clock" }],
        Apps = apps.Length == 0 ? null : [.. apps.Select(a => new DashApp { Exe = a.Exe, Back = a.Back })],
    };
}

/// <summary>決まりの表(送らずに、何を送ると決めたかだけを見る)。どの試験も、端末をつないだ所から始める。</summary>
public sealed class AutoScreensTests
{
    private readonly AutoScreens _screens = new();
    private Settings _s = ScreenSamples.Make();
    private string _device = "a";
    private long _now = 10_000_000;

    public AutoScreensTests() => Connect("notepad.exe");

    private string Front(string exe) => Text(_screens.Front(_s, exe, _device, _now));

    private string After(int ms) => Text(_screens.Tick(_device, _now += ms * 1000L));

    private string Connect(string exe) => Text(_screens.Connected(_s, exe, _device, _now));

    /// <summary>ms たってから切れる。0 なら、端末の覚えが分からない所(本体を起動し直した直後と同じ)へ戻る。</summary>
    private void Cut(int ms) => _screens.Ended(_now += ms * 1000L);

    /// <summary>送る順に並べた文字。「*」は、離れたら戻す物。</summary>
    private static string Text(ScreenMove m) => string.Join(' ', new[]
    {
        m.Restore ? "restore" : null, m.Back.Dash is { } d ? d + "*" : m.Stay.Dash, m.Back.Page is { } p ? p + "*" : m.Stay.Page,
    }.OfType<string>());

    [Fact]
    public void 決まりのアプリが前に来たら替わり_離れて1秒半たったら1回だけ戻す()
    {
        Assert.Equal("", After(5000));
        Assert.Equal("d2*", Front("game.exe"));
        Assert.Equal("", After(60_000)); // 前にいる間は、何分でもそのまま
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("", After(1499));
        Assert.Equal("restore", After(1));
        Assert.Equal("", After(60_000));
        Assert.Equal("d2*", Front("GAME.EXE")); // もう戻したので、また替える
    }

    [Fact]
    public void すぐ戻った時と_同じ行き先の別のアプリへ移った時は_何も送らない()
    {
        Assert.Equal("d2*", Front("game.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("", After(1400));
        Assert.Equal("", Front("game.exe"));
        Assert.Equal("", After(60_000)); // 待っていた「戻す」も、もう来ない
        Assert.Equal("", Front("other.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("restore", After(1500));
    }

    [Fact]
    public void 行き先の無いアプリを渡り歩いても_戻すまでの時間は延びない()
    {
        Front("game.exe");
        Front("notepad.exe");
        Assert.Equal("", After(1000));
        Assert.Equal("", Front("explorer.exe"));
        Assert.Equal("restore", After(500));
    }

    [Fact]
    public void 別の行き先のアプリへ移ったら_待たずに戻してから替える()
    {
        Assert.Equal("d2*", Front("game.exe"));
        Assert.Equal("restore d3*", Front("work.exe"));
        Assert.Equal("restore p2*", Front("editor.exe"));
        Assert.Equal("restore p2", Front("code.exe")); // 戻さない決まりの相手でも
        Assert.Equal("", After(60_000)); // もう戻したので、2 回目は無い

        Assert.Equal("d2*", Front("game.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("", After(1000));
        Assert.Equal("restore d3*", Front("work.exe")); // 待っている途中でも
        Assert.Equal("", After(60_000)); // 前の待ちで、新しい画面を戻さない
    }

    [Fact]
    public void パネルとダッシュボードの両方の決まりに当たれば_両方替えて_1回で戻す()
    {
        Assert.Equal("d3* p2*", Front("both.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("restore", After(1500));

        Assert.Equal("d3* p2*", Front("both.exe"));
        Assert.Equal("restore d3*", Front("work.exe")); // ダッシュボードは同じでも、パネルの分を戻す
    }

    [Fact]
    public void 片方だけ戻す決まりなら_戻さない方は_前に出るたびに送る()
    {
        Assert.Equal("d3* p2", Front("mixed.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("p2", Front("mixed.exe"));
        Assert.Equal("restore d2 p2*", Front("mixed2.exe")); // どちらが戻す方でも、ダッシュボードが先
        Assert.Equal("d2", Front("mixed2.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("restore", After(1500));
    }

    [Fact]
    public void 戻さない決まりは_前に出るたびに送り_離れても何もしない()
    {
        Assert.Equal("p2", Front("code.exe"));
        Assert.Equal("p2", Front("Code.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("", After(60_000));
        Assert.Equal("d2", Front("clock.exe"));
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("", After(60_000));
    }

    [Fact]
    public void 行き先のページが無い決まりは_当たらないのと同じ()
    {
        Assert.Equal("", Front("gone.exe"));
        Assert.Equal("d2*", Front("game.exe"));
        Assert.Equal("", Front("gone.exe"));
        Assert.Equal("restore", After(1500));
    }

    [Fact]
    public void フォルダのページへの決まりは_当たらないのと同じ()
    {
        // アプリを足したページを後でフォルダにすると、決まりは残る。フォルダは、端末のボタンで開いた時だけ出す
        Assert.Equal("p2*", Front("editor.exe"));
        _s = _s with { Panel = _s.Panel with { Pages = [.. _s.Panel.Pages.Select(p => p with { Folder = p.Id == "p2" })] } };
        Assert.Equal("", Front("code.exe")); // 替えた分は、離れたのと同じで戻す
        Assert.Equal("restore", After(1500));
        Assert.Equal("", Front("editor.exe"));
        Assert.Equal("d3*", Front("both.exe")); // ダッシュボードの方だけ替える
    }

    [Fact]
    public void 機能がオフの方は替えない_オンの間に替えた分は_オフにした後でも戻す()
    {
        _s = _s with { Features = new Features { Dashboard = false } };
        Assert.Equal("", Front("game.exe"));
        Assert.Equal("p2*", Front("both.exe"));
        _s = _s with { Features = new Features { Panel = false } };
        Assert.Equal("restore d3*", Front("both.exe"));
        Assert.Equal("", Front("code.exe")); // 待ちに入る(パネルの決まりは、当たらないのと同じ)
        _s = _s with { Features = new Features { Panel = false, Dashboard = false } };
        Assert.Equal("", Front("game.exe"));
        Assert.Equal("restore", After(1500));
    }

    [Fact]
    public void 決まりを消した後に離れても戻す()
    {
        Assert.Equal("d2*", Front("game.exe"));
        _s = new Settings();
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("restore", After(1500));

        _s = ScreenSamples.Make();
        Assert.Equal("d2*", Front("game.exe"));
        _s = ScreenSamples.WithoutBack();
        Assert.Equal("", Connect("game.exe")); // つなぎ直しても、戻す決まりが無ければ何も足さない
        Assert.Equal("", Front("notepad.exe"));
        Assert.Equal("restore", After(1500));
    }

    [Fact]
    public void つないだ直後は_今の画面を送り直し_違う覚えが残っていれば先に戻す()
    {
        Assert.Equal("restore", Connect("notepad.exe")); // 伝えた物が無い: 端末に古い覚えが残っているかもしれない
        Assert.Equal("restore d2*", Connect("game.exe"));
        Assert.Equal("d2*", Connect("game.exe")); // 同じ: 切れている間に、端末が画面を忘れたかもしれない
        Assert.Equal("restore d3* p2*", Connect("both.exe")); // 違う
        Assert.Equal("restore", Connect("code.exe")); // 戻さない決まりは、つないだ時には送らない
        Assert.Equal("restore d3*", Connect("mixed.exe"));
        Assert.Equal("", Front("notepad.exe")); // つないだ時に送った分も、離れたら戻す
        Assert.Equal("restore", After(1500));
    }

    [Theory]
    [InlineData("notepad.exe", "")]
    [InlineData("game.exe", "d2")]
    [InlineData("code.exe", "p2")]
    public void 戻す決まりが1つも無ければ_つないだ直後に何も送らず_替わった時も先に戻さない(string exe, string sent)
    {
        _s = ScreenSamples.WithoutBack();
        Cut(0);
        Assert.Equal("", Connect(exe));
        Assert.Equal(sent, Front(exe));
    }

    [Theory]
    [InlineData("editor.exe", "p2*")]
    [InlineData("game.exe", "d2*")]
    public void 戻す決まりが_1_つだけでも_つないだ直後に送り直す(string only, string sent)
    {
        var s = ScreenSamples.Make();
        _s = s with
        {
            Panel = s.Panel with { PageRules = [.. s.Panel.PageRules.Select(r => r with { Back = r.Exe == only })] },
            Dashboard = new Dashboard { Pages = [.. s.Dashboard.Pages.Select(p => p with { Apps = p.Apps?.Select(a => a with { Back = a.Exe == only }).ToList() })] },
        };
        Cut(0);
        Assert.Equal("restore " + sent, Connect(only));
    }

    [Fact]
    public void 戻すのを待っている間に切れたら_つないだ時に戻し_待ちを残さない()
    {
        Front("game.exe");
        Front("notepad.exe");
        Cut(1000);
        _now += 600_000_000;
        Assert.Equal("restore", Connect("notepad.exe"));
        Assert.Equal("", After(60_000));
        Assert.Equal("d2*", Front("game.exe"));
        Front("notepad.exe");
        Cut(1000);
        Assert.Equal("restore d2*", Connect("game.exe"));
        Assert.Equal("", After(60_000));
    }

    [Theory]
    [InlineData(9_999, "restore d2*")] // 無線が切れても、PC が気づくのは 5〜6 秒後。その間に伝えた物は届いていない
    [InlineData(10_000, "d2*")]
    public void 伝えてから10秒の内に切れたら_同じ画面でも先に戻す(int ms, string sent)
    {
        Front("game.exe");
        Cut(ms);
        Assert.Equal(sent, Connect("game.exe"));

        Front("notepad.exe");
        Assert.Equal("restore", After(1500)); // 「戻す」も同じ
        Cut(ms);
        Assert.Equal(sent, Front("game.exe")); // つないだ直後の 1 回より先に替わった時
    }

    [Fact]
    public void 届いている画面は_線が何度切れても先に戻さない()
    {
        Front("game.exe");
        Cut(10_000);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("d2*", Connect("game.exe")); // 先に戻すと、つなぎ直すたびに、手で動かした画面を奪う
            Cut(1000);
        }
    }

    [Fact]
    public void 違う端末につないだ後は_同じ画面でも先に戻す()
    {
        Front("game.exe");
        Cut(60_000);
        _device = "b";
        Cut(0); // つないだ直後の 1 回の前に切れた: 何も伝えていない
        _device = "a";
        Assert.Equal("d2*", Connect("game.exe"));
        Cut(60_000);
        _device = "b";
        Assert.Equal("restore d2*", Connect("game.exe"));
        Cut(60_000);
        _device = "a";
        Assert.Equal("restore d2*", Connect("game.exe"));
    }

    [Fact]
    public void 覚えの分からない端末は_つないだ直後の1回より先に替わっても_戻してから替える()
    {
        Cut(0);
        Assert.Equal("restore p2", Front("code.exe")); // 戻さない決まりでも。後から戻すと、この画面を消す
        Assert.Equal("restore", Connect("code.exe")); // 覚えはもう消えているので、端末では何も起きない
        Assert.Equal("p2", Front("code.exe"));

        Cut(0);
        Assert.Equal("restore d2*", Front("game.exe"));
        Assert.Equal("d2*", Connect("game.exe")); // ページを知る前に届いた分は読み飛ばされるので、もう 1 回
    }
}

/// <summary>DeskHub とのつなぎ: 端末へ送る枠の中身と順。</summary>
public sealed class AutoScreenHubTests : IDisposable
{
    private const string Restore = """AutoScreen {"restore":true}""", GameBack = """AutoScreen {"dashPageId":"d2","back":true}""", WorkBack = """AutoScreen {"dashPageId":"d3","back":true}""",
        PageBack = """ShowPage {"pageId":"p2","back":true}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-screen-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _trace = [];
    private string? _front = "notepad.exe";
    private Func<string, CancellationToken, Task> _line = (_, _) => Task.CompletedTask; // 線の具合(遅い・止まる・切れる)

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DeskHub Hub(Settings settings)
    {
        var none = new NoRunners();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), none, none, _keys, _clock, _ => { }, () => _front);
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        var dash = new DashboardService(() => hub.Settings, new FakeMetrics(), new FakeProbes(), new FakeSensors(), new FakeQuakeSocket(), _clock, _ => { }, quakeSandbox: true,
            delay: (_, ct) => Task.Delay(1, ct), startJitter: () => TimeSpan.Zero);
        hub.Attach(new DeskServices(Dashboard: dash, Hold: new HoldKeys(hub.Keys, () => hub.Settings, () => _front, _clock, _ => { }, new TypingSlot())));
        return hub;
    }

    private async ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetString(payload.Span);
        await _line($"{type} {json}", ct);
        lock (_sent)
        {
            _sent.Add((type, json));
        }
    }

    /// <summary>端末へ届いた、画面の切り替えの枠だけ(届いた順)。</summary>
    private List<string> Screens()
    {
        lock (_sent)
        {
            return [.. _sent.Where(s => s.Type is MessageType.AutoScreen or MessageType.ShowPage).Select(s => $"{s.Type} {s.Json}")];
        }
    }

    private (ChannelWriter<Frame> Writer, Task Run) Live(DeskHub hub, string device = "a")
    {
        var frames = Channel.CreateUnbounded<Frame>();
        return (frames.Writer, hub.RunSessionAsync(Send, frames.Reader, CancellationToken.None, device));
    }

    private static async Task EndAsync((ChannelWriter<Frame> Writer, Task Run) live)
    {
        live.Writer.Complete();
        await live.Run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task WaitUntil(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    /// <summary>見回りが 2 回は回るだけ待つ(何も送らない事を見る時)。</summary>
    private static Task SomeTicks() => Task.Delay(DeskHub.PadTickInterval * 3);

    [Fact]
    public async Task 決まりのアプリが前に来たら端末の画面が替わり_離れて1秒半たったら戻る()
    {
        var hub = Hub(ScreenSamples.Make());
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        Assert.Equal([Restore], Screens()); // つないだ直後: 端末に残っているかもしれない古い覚えを消す

        await hub.ForegroundChangedAsync("game.exe");
        Assert.Equal([Restore, GameBack], Screens());
        await hub.ForegroundChangedAsync(null); // 不明の間は何もしない(離れたとも見ない)
        _clock.Advance(TimeSpan.FromMinutes(1));
        await SomeTicks();
        Assert.Equal(2, Screens().Count);
        await hub.ForegroundChangedAsync("notepad.exe");
        _clock.Advance(TimeSpan.FromMilliseconds(1400));
        await hub.ForegroundChangedAsync(null);
        await SomeTicks();
        Assert.Equal(2, Screens().Count);
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        await WaitUntil(() => Screens().Count > 2);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await SomeTicks();
        Assert.Equal([Restore, GameBack, Restore], Screens());
        await EndAsync(live);

        Assert.Equal(["SENT AutoScreen restore=true", "SENT AutoScreen back=true", "SENT AutoScreen restore=true"], _trace.Where(t => t.Contains("Screen", StringComparison.Ordinal)));
        Assert.DoesNotContain(_trace, t => t.Contains("d2", StringComparison.Ordinal) || t.Contains(".exe", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_sent, s => s.Json.Contains(".exe", StringComparison.OrdinalIgnoreCase)); // 端末へ、どのアプリの決まりかは送らない
    }

    [Fact]
    public async Task 送る順は_戻す_ダッシュボード_パネル()
    {
        var hub = Hub(ScreenSamples.Make());
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        foreach (var exe in new[] { "game.exe", "both.exe", "mixed2.exe", "code.exe", "clock.exe" })
        {
            await hub.ForegroundChangedAsync(exe);
        }

        await EndAsync(live);
        Assert.Equal(
            [
                Restore,
                GameBack,
                Restore, WorkBack, """ShowPage {"pageId":"p2","back":true}""",
                Restore, """AutoScreen {"dashPageId":"d2"}""", """ShowPage {"pageId":"p2","back":true}""",
                Restore, """ShowPage {"pageId":"p2"}""",
                """AutoScreen {"dashPageId":"d2"}""",
            ], Screens());
    }

    [Theory]
    [InlineData(true)] // 端末がいない間に始まった
    [InlineData(false)] // 本体を起動し直した(前面の知らせは、替わった時にしか来ない)
    public async Task 途中で端末をつないだら_並びを両方送った後に_今の画面へ替える(bool told)
    {
        _front = "game.exe";
        var hub = Hub(ScreenSamples.Make());
        if (told)
        {
            await hub.ForegroundChangedAsync("game.exe");
        }

        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _line = (frame, ct) => frame.StartsWith("DashLayout", StringComparison.Ordinal) ? open.Task.WaitAsync(ct) : Task.CompletedTask;
        var live = Live(hub);
        await SomeTicks();
        Assert.Empty(Screens()); // ページを知らない端末は、読み飛ばす
        open.SetResult();
        await WaitUntil(() => Screens().Contains(GameBack));
        await SomeTicks();
        Assert.Equal([Restore, GameBack], Screens()); // つないだ時の 1 回だけ
        await EndAsync(live);

        // 切れている間に離れた分は、次につないだ時に戻す
        _front = "notepad.exe";
        await hub.ForegroundChangedAsync("notepad.exe");
        var before = Screens().Count;
        live = Live(hub);
        await WaitUntil(() => Screens().Count > before);
        Assert.Equal([Restore], Screens()[before..]);
        await EndAsync(live);
    }

    /// <summary>つないで、つないだ直後に届いた切り替えを返す(線はつないだまま)。</summary>
    private async Task<((ChannelWriter<Frame> Writer, Task Run) Live, List<string> Got)> JoinAsync(DeskHub hub, string device = "a")
    {
        var before = Screens().Count;
        var live = Live(hub, device);
        await WaitUntil(() => Screens().Count > before);
        await SomeTicks();
        return (live, Screens()[before..]);
    }

    private Task FrontAsync(DeskHub hub, string exe)
    {
        _front = exe;
        return hub.ForegroundChangedAsync(exe);
    }

    [Theory]
    [InlineData("game.exe", new[] { GameBack })] // 同じ画面: 先に戻すと、つなぎ直すたびに、手で動かした画面を奪う
    [InlineData("work.exe", new[] { Restore, WorkBack })] // 戻さずに替えると、端末はゲームの画面を「前の画面」と覚え直す
    [InlineData("editor.exe", new[] { Restore, PageBack })]
    [InlineData("notepad.exe", new[] { Restore })]
    public async Task 切れている間に別のアプリへ移ったら_端末が覚えている物を先に戻してから替える(string next, string[] sent)
    {
        var hub = Hub(ScreenSamples.Make());
        var (live, _) = await JoinAsync(hub);
        await FrontAsync(hub, "game.exe");
        _clock.Advance(TimeSpan.FromMinutes(1));
        await EndAsync(live);

        await FrontAsync(hub, "notepad.exe");
        await FrontAsync(hub, next);
        (live, var got) = await JoinAsync(hub);
        await EndAsync(live);
        Assert.Equal(sent, got);
    }

    [Fact]
    public async Task 送り始める時に_ほかの操作を待たせない()
    {
        var hub = Hub(ScreenSamples.Make());
        var (live, _) = await JoinAsync(hub);
        var free = new List<bool>();
        _line = (frame, ct) =>
        {
            if (frame.StartsWith("AutoScreen", StringComparison.Ordinal))
            {
                var other = new Thread(() => _ = hub.Settings);
                other.Start();
                free.Add(other.Join(TimeSpan.FromSeconds(3)));
            }

            return Task.CompletedTask;
        };
        await hub.ForegroundChangedAsync("game.exe");
        await EndAsync(live);
        Assert.Equal([true], free);
    }

    [Fact]
    public async Task 切れる直前に替えた分は_届いていないかもしれないので_つないだら先に戻す()
    {
        var hub = Hub(ScreenSamples.Make());
        var (live, _) = await JoinAsync(hub);
        await FrontAsync(hub, "game.exe");
        _clock.Advance(TimeSpan.FromMinutes(1));
        await FrontAsync(hub, "work.exe"); // 無線はもう切れていて、届いていない。PC が気づくのは 5〜6 秒後
        _clock.Advance(TimeSpan.FromSeconds(6));
        await EndAsync(live);
        (live, var got) = await JoinAsync(hub);
        Assert.Equal([Restore, WorkBack], got);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await EndAsync(live);
        (live, got) = await JoinAsync(hub);
        await EndAsync(live);
        Assert.Equal([WorkBack], got); // 今度は届いているので、戻さない
    }

    [Fact]
    public async Task 別の端末をつないだ後に戻って来た端末には_覚えている物を先に戻してから替える()
    {
        var hub = Hub(ScreenSamples.Make());
        var (live, _) = await JoinAsync(hub);
        await FrontAsync(hub, "game.exe");
        _clock.Advance(TimeSpan.FromMinutes(1));
        await EndAsync(live);

        await FrontAsync(hub, "work.exe");
        (live, var got) = await JoinAsync(hub, "b");
        Assert.Equal([Restore, WorkBack], got);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await EndAsync(live);
        (live, got) = await JoinAsync(hub);
        await EndAsync(live);
        Assert.Equal([Restore, WorkBack], got); // 1 台目が覚えているのは、ゲームの画面のまま
    }

    [Fact]
    public async Task 戻すのを待っている間に非常停止を入れても_1回だけ戻す()
    {
        var hub = Hub(ScreenSamples.Make());
        var (live, _) = await JoinAsync(hub);
        await FrontAsync(hub, "game.exe");
        await FrontAsync(hub, "notepad.exe");
        await hub.UpdateAsync(s => s with { Panic = true });
        await SomeTicks();
        Assert.Equal([Restore, GameBack], Screens());
        _clock.Advance(AutoScreens.RestoreAfter);
        await WaitUntil(() => Screens().Count > 2);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await SomeTicks();
        await EndAsync(live);
        Assert.Equal([Restore, GameBack, Restore], Screens());
    }

    [Fact]
    public async Task 前面が分からない間につないだら_分かってから今の画面へ替える()
    {
        _front = null;
        var live = Live(Hub(ScreenSamples.Make()));
        await SomeTicks();
        Assert.Empty(Screens());
        _front = "game.exe"; // 窓の切り替わりの一瞬だけ不明だった時は、替わった知らせも来ない
        await WaitUntil(() => Screens().Count > 1);
        await EndAsync(live);
        Assert.Equal([Restore, GameBack], Screens());
    }

    [Theory]
    [InlineData("game.exe")]
    [InlineData("code.exe")]
    public async Task 戻す決まりが1つも無ければ_つないだ直後に送る枠は今までと同じ(string front)
    {
        _front = front;
        var live = Live(Hub(ScreenSamples.WithoutBack()));
        await WaitUntil(() =>
        {
            lock (_sent)
            {
                return _sent.Exists(s => s.Type == MessageType.DashData);
            }
        });
        await SomeTicks();
        await EndAsync(live);
        Assert.Equal([MessageType.Features, MessageType.PanelLayout, MessageType.DashLayout], _sent.Select(s => s.Type).Where(t => t is not (MessageType.DashData or MessageType.ButtonLive)));
    }

    [Fact]
    public async Task ダッシュボードがオフでも_つないだ直後にパネルのページへ替える()
    {
        _front = "both.exe";
        var live = Live(Hub(ScreenSamples.Make() with { Features = new Features { Dashboard = false } }));
        await WaitUntil(() => Screens().Count > 1);
        await EndAsync(live);
        Assert.Equal([Restore, """ShowPage {"pageId":"p2","back":true}"""], Screens());
    }

    [Fact]
    public async Task 遅い線で続けて替わっても_決めた順に届く()
    {
        var hub = Hub(ScreenSamples.Make());
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        _line = (_, ct) => Task.Delay(Random.Shared.Next(12), ct); // 前の枠を待たずに渡すと、順が入れ替わる線
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => hub.ForegroundChangedAsync(i % 2 == 0 ? "game.exe" : "work.exe")).ToList());
        await EndAsync(live);
        Assert.Equal([Restore, .. Enumerable.Range(0, 20).SelectMany(i => new[] { Restore, i % 2 == 0 ? GameBack : WorkBack }).Skip(1)], Screens());
    }

    [Fact]
    public async Task 見回りの_戻す_が詰まっている間に次のアプリが来ても_先に戻してから替える()
    {
        var hub = Hub(ScreenSamples.Make());
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        await hub.ForegroundChangedAsync("game.exe");
        await hub.ForegroundChangedAsync("notepad.exe");
        var (held, open) = Hold(Restore);
        _clock.Advance(TimeSpan.FromSeconds(1.5));
        await held.WaitAsync(TimeSpan.FromSeconds(10));
        var next = hub.ForegroundChangedAsync("work.exe");
        await Task.Delay(100);
        Assert.Equal([Restore, GameBack], Screens());
        open.SetResult();
        await next.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([Restore, GameBack, Restore, WorkBack], Screens());
        await EndAsync(live);
    }

    /// <summary>線を、その枠の所で止める。返すのは、止まった知らせと、放す口。</summary>
    private (Task Held, TaskCompletionSource Open) Hold(string at)
    {
        var (held, open) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _line = (frame, ct) =>
        {
            if (frame != at)
            {
                return Task.CompletedTask;
            }

            held.TrySetResult();
            return open.Task.WaitAsync(ct);
        };
        return (held.Task, open);
    }

    [Fact]
    public async Task 戻す知らせが詰まっていても_押したままのキーを離す見張りは止まらない()
    {
        var s = ScreenSamples.Make();
        var hub = Hub(s with { AllowKeyActions = true, Panel = s.Panel with { Pages = [Of(Button("h", Keys("F13") with { Hold = true })).Pages[0], s.Panel.Pages[1]] } });
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        await hub.ForegroundChangedAsync("game.exe");
        await hub.ForegroundChangedAsync("notepad.exe");
        var (held, open) = Hold(Restore);
        _clock.Advance(TimeSpan.FromSeconds(1.5));
        await held.WaitAsync(TimeSpan.FromSeconds(10));

        live.Writer.TryWrite(new Frame((byte)MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("h", 1, true))));
        await WaitUntil(() => Pressed() == 1);
        _clock.Advance(HoldKeys.Timeout);
        await WaitUntil(() => Pressed() == 2); // 端末から何も来ないまま 1 秒: 離す(INV-10)
        open.SetResult();
        await EndAsync(live);

        int Pressed()
        {
            lock (_keys.Calls)
            {
                return _keys.Calls.Count;
            }
        }
    }

    [Fact]
    public async Task 送る途中で切れても落ちず_つなぎ直したら今の画面へ替える()
    {
        var hub = Hub(ScreenSamples.Make());
        var live = Live(hub);
        await WaitUntil(() => Screens().Count > 0);
        _line = (frame, ct) => frame.StartsWith("AutoScreen", StringComparison.Ordinal) ? Task.FromException(new IOException("切れた(偽)")) : Task.CompletedTask;
        _front = "game.exe";
        await hub.ForegroundChangedAsync("game.exe");
        await hub.ForegroundChangedAsync("work.exe");
        await hub.ForegroundChangedAsync("game.exe");
        Assert.Equal([Restore], Screens());
        await EndAsync(live);

        _line = (_, _) => Task.CompletedTask;
        live = Live(hub);
        await WaitUntil(() => Screens().Count > 2);
        await hub.ForegroundChangedAsync("work.exe");
        await EndAsync(live);
        Assert.Equal([Restore, Restore, GameBack, Restore, WorkBack], Screens());
    }
}

/// <summary>決まりの読み書き。</summary>
public sealed class AutoScreenSettingsTests
{
    [Fact]
    public void 決まりの無い設定と_戻さない決まりは_今までと同じ形で書く()
    {
        var json = SettingsStore.Serialize(new Settings
        {
            Panel = Of(Button("a", new MediaAction())) with { PageRules = [new PageRule { Exe = "code.exe", PageId = "p1" }] },
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "d", Name = "d" }] },
        }.Normalize());
        Assert.DoesNotContain("\"back\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"apps\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void 決まりは書いて読み直しても同じで_書き出しと読み込みにも付いて来る()
    {
        var s = ScreenSamples.Make().Normalize();
        var json = SettingsStore.Serialize(s);
        var game = JsonNode.Parse(json)!["dashboard"]!["pages"]![1]!["apps"]!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[ { "exe": "game.exe", "back": true }, { "exe": "other.exe", "back": true }, { "exe": "clock.exe" }, { "exe": "mixed2.exe" } ]"""), game), game.ToJsonString());
        Assert.Equal(json, SettingsStore.Serialize(System.Text.Json.JsonSerializer.Deserialize<Settings>(json, SettingsStore.Options)!.Normalize()));
        Assert.Equal(s.Panel.PageRules, PanelFile.Import(PanelFile.Export(s.Panel)).PageRules);
        Assert.Equal(json, SettingsStore.Serialize(SettingsBackup.Restore(new Settings(), s)));
    }

    [Fact]
    public void 手で書いたダッシュボードのアプリは_小文字にして空を捨て_先のページの物だけにする()
    {
        var read = System.Text.Json.JsonSerializer.Deserialize<Settings>("""
            { "dashboard": { "pages": [
                { "id": "a", "apps": [ null, {}, { "exe": null }, { "exe": "" }, { "exe": "Game.EXE", "back": true }, { "exe": "game.exe" }, { "exe": "b.exe" } ] },
                { "id": "b", "apps": [ { "exe": "GAME.exe" }, { "exe": "c.exe", "back": true } ] },
                { "id": "c", "apps": [ { "exe": "b.exe" } ] },
                { "id": "d", "apps": [] }, { "id": "e", "apps": null } ] } }
            """, SettingsStore.Options)!.Normalize();

        Assert.Equal(["a: game.exe* b.exe", "b: c.exe*", "c: ", "d: ", "e: "],
            read.Dashboard.Pages.Select(p => $"{p.Id}: {string.Join(' ', (p.Apps ?? []).Select(a => a.Exe + (a.Back ? "*" : "")))}"));
        Assert.All(read.Dashboard.Pages.Skip(2), p => Assert.Null(p.Apps)); // 空は書かない
        Assert.Equal(SettingsStore.Serialize(read), SettingsStore.Serialize(read.Normalize()));
        Assert.DoesNotContain("exe", Encoding.UTF8.GetString(MessageJson.Serialize(read.Dashboard.ToLayout())), StringComparison.OrdinalIgnoreCase); // 端末へは送らない
    }
}
