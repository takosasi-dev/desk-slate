// 固定ボタン(PanelButtonDef.Pinned): どのページに出るか・出ない訳(PanelPins)、保存の形、端末へ送る並びと絵の印、押下は 1 回だけ。
// DeskHub と PanelRunner は本物。実行器の下の口・絵・送り口は偽。
using System.Text;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PinnedTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-pinned-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeOpener _opener = new();
    private readonly FakeKeys _keys = new();
    private PanelRunner? _runner;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static PanelButtonDef At(string id, int row, int col, bool pinned = false) => Button(id, new MediaAction(), id) with { Row = row, Col = col, Pinned = pinned };

    private static PanelPageDef Page(string id, int rows, int cols, params PanelButtonDef[] buttons) => new() { Id = id, Name = id, Rows = rows, Cols = cols, Buttons = buttons };

    /// <summary>端末に出る形の、ページごとのボタンの ID。</summary>
    private static string[] Rows(Panel panel) => [.. panel.Shown().Select(p => string.Join(' ', p.Buttons.Select(b => b.Id)))];

    /// <summary>その固定ボタンが、ほかの各ページに出るか・出ない訳。</summary>
    private static (string Page, PinState State)[] Places(Panel panel, string id) =>
        [.. panel.Pages.SelectMany(panel.PinsOn).Where(p => p.Button.Id == id).Select(p => (p.To.Id, p.State))];

    [Fact]
    public void ほかのページの同じマスに_ID_もそのままで出て_フォルダにも出る()
    {
        var panel = new Panel { Pages = [Page("a", 3, 5, At("mic", 1, 2, pinned: true), At("x", 0, 0)), Page("b", 3, 5, At("y", 0, 0)), Page("folder", 2, 3) with { Folder = true }] };

        Assert.Equal(["mic x", "y mic", "mic"], Rows(panel)); // 元のページには足さない
        Assert.Equal(["mic x", "y mic", "mic"], panel.ToLayout().Pages.Select(p => string.Join(' ', p.Buttons.Select(b => b.Id))));
        Assert.All(panel.ToLayout().Pages, p => Assert.Equal((1, 2), p.Buttons.Where(b => b.Id == "mic").Select(b => (b.Row, b.Col)).Single()));
        Assert.Equal([null, null, true], panel.ToLayout().Pages.Select(p => p.Folder));
        Assert.Equal("a", panel.Find("mic")?.Page.Id); // 押下と検査は、設定の形(元のページの 1 つ)を見たまま
        Assert.Empty(PanelRules.CheckPanel(panel));
    }

    [Fact]
    public void そのページの自分のボタンが勝つ()
    {
        var panel = new Panel { Pages = [Page("a", 3, 5, At("mic", 1, 2, pinned: true)), Page("b", 3, 5, At("own", 1, 2)), Page("c", 3, 5)] };

        Assert.Equal(["mic", "own", "mic"], Rows(panel));
        Assert.Equal([("b", PinState.Taken), ("c", PinState.Shown)], Places(panel, "mic"));
    }

    [Theory]
    [InlineData(2, 5)] // 行が足りない
    [InlineData(3, 2)] // 列が足りない
    public void 同じ行と列のマスが無いページには出ない(int rows, int cols)
    {
        var panel = new Panel { Pages = [Page("a", 3, 5, At("mic", 2, 2, pinned: true)), Page("small", rows, cols), Page("just", 3, 3)] };

        Assert.Equal(["mic", "", "mic"], Rows(panel)); // 隅のマスちょうどなら出る
        Assert.Equal([("small", PinState.NoCell), ("just", PinState.Shown)], Places(panel, "mic"));
    }

    [Fact]
    public void 同じマスに_2_つ来たら_ページの並びで先の物が出る()
    {
        var (a, b, c) = (Page("a", 3, 5, At("mic", 1, 2, pinned: true)), Page("b", 3, 5, At("mute", 1, 2, pinned: true)), Page("c", 3, 5));

        Assert.Equal(["mic", "mute", "mic"], Rows(new Panel { Pages = [a, b, c] }));
        Assert.Equal([("a", PinState.Taken), ("c", PinState.Earlier)], Places(new Panel { Pages = [a, b, c] }, "mute"));
        Assert.Equal(["mute", "mute", "mic"], Rows(new Panel { Pages = [c, b, a] })); // ページを並べ替えれば入れ替わる
    }

    [Fact]
    public void どんな並びでも_出ると言った物だけが重ならずに足される()
    {
        var random = new Random(20261225);
        for (var n = 0; n < 300; n++)
        {
            var panel = new Panel
            {
                Pages = [.. Enumerable.Range(0, random.Next(1, 6)).Select(p =>
                {
                    var (rows, cols) = (random.Next(2, 5), random.Next(2, 5));
                    return Page($"p{p}", rows, cols, [.. Enumerable.Range(0, rows * cols).Where(_ => random.Next(3) == 0).Select(i => At($"b{p}-{i}", i / cols, i % cols, random.Next(2) == 0))]);
                })],
            };
            foreach (var (page, shown) in panel.Pages.Zip(panel.Shown()))
            {
                var pins = panel.PinsOn(page);
                Assert.Equal(panel.Pages.Where(p => p.Id != page.Id).SelectMany(p => p.Buttons).Where(b => b.Pinned), pins.Select(p => p.Button)); // どの固定にも、出るか出ない訳が 1 つ付く
                Assert.Equal([.. page.Buttons, .. pins.Where(p => p.State == PinState.Shown).Select(p => p.Button)], shown.Buttons);
                Assert.Equal(shown.Buttons.Count, shown.Buttons.DistinctBy(b => b.Id).Count());
                Assert.Equal(shown.Buttons.Count, shown.Buttons.DistinctBy(b => (b.Row, b.Col)).Count());
                Assert.DoesNotContain(shown.Buttons, b => b.Row >= page.Rows || b.Col >= page.Cols);
            }
        }
    }

    [Fact]
    public void 固定が無ければ_保存の形も端末への並びも_前と_1_バイトも変わらない()
    {
        var panel = Of(Button("b1", new MediaAction(), "再生"));

        Assert.Same(panel.Pages, panel.Shown());
        Assert.Equal(
            """
            {
              "pages": [
                {
                  "id": "p1",
                  "name": "作業",
                  "rows": 3,
                  "cols": 5,
                  "buttons": [
                    {
                      "id": "b1",
                      "row": 0,
                      "col": 0,
                      "label": "再生",
                      "color": "blue",
                      "icon": "play",
                      "action": {
                        "type": "media",
                        "command": "playPause"
                      }
                    }
                  ]
                }
              ],
              "pageRules": []
            }
            """, PanelFile.Export(panel), ignoreLineEndingDifferences: true);
        Assert.Equal("""{"pages":[{"id":"p1","name":"作業","rows":3,"cols":5,"buttons":[{"id":"b1","row":0,"col":0,"label":"再生","color":"blue","icon":"play"}]}]}""", Encoding.UTF8.GetString(MessageJson.Serialize(panel.ToLayout())));
    }

    [Fact]
    public void 固定は真の時だけ書き_読み込みでも残り_端末へは印を送らない()
    {
        var panel = Of(Button("b1", new MediaAction()) with { Pinned = true }, Button("b2", new MediaAction()));
        var json = PanelFile.Export(panel);

        Assert.Equal(1, json.Split("pinned").Length - 1);
        Assert.Contains("\"pinned\": true", json, StringComparison.Ordinal);
        Assert.Equal([true, false], PanelFile.Import(json).Pages[0].Buttons.Select(b => b.Pinned));
        Assert.DoesNotContain("pin", Encoding.UTF8.GetString(MessageJson.Serialize(panel.ToLayout())), StringComparison.OrdinalIgnoreCase);
    }

    private DeskHub Hub(Panel panel)
    {
        var none = new NoRunners();
        var hub = new DeskHub(new Settings { AllowKeyActions = true, Panel = panel }, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), none, _keys, _clock, _ => { }, () => "notepad.exe");
        _runner = new PanelRunner(() => hub.Settings, _opener, hub.Keys, new FakeScripts(), () => "notepad.exe", _clock, _ => { }, new FakeDelay().Delay);
        hub.Attach(new DeskServices(Pictures: Encoding.UTF8.GetBytes)); // 絵の中身は、印の文字そのもの
        return hub;
    }

    /// <summary>つないで、1 つずつ結果を待ちながら押し、閉じるまでに送った枠を返す。</summary>
    private static async Task<List<(MessageType Type, byte[] Payload)>> Session(DeskHub hub, params string[] presses)
    {
        var sent = new List<(MessageType Type, byte[] Payload)>();
        var frames = Channel.CreateUnbounded<Frame>();
        var run = hub.RunSessionAsync((type, payload, _) =>
        {
            lock (sent)
            {
                sent.Add((type, payload.ToArray()));
            }

            return ValueTask.CompletedTask;
        }, frames.Reader, CancellationToken.None);
        int Results()
        {
            lock (sent)
            {
                return sent.Count(s => s.Type == MessageType.ButtonResult);
            }
        }

        foreach (var (i, id) in presses.Index())
        {
            frames.Writer.TryWrite(new Frame((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, i + 1))));
            for (var n = 0; n < 500 && Results() <= i; n++)
            {
                await Task.Delay(10);
            }
        }

        frames.Writer.Complete();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        return sent;
    }

    private static PanelLayoutMsg LastLayout(List<(MessageType Type, byte[] Payload)> sent) => MessageJson.Deserialize<PanelLayoutMsg>(sent.Last(s => s.Type == MessageType.PanelLayout).Payload);

    [Fact]
    public async Task 絵の印は_足したボタンにも隣のボタンにも_自分の物が付く()
    {
        static string Icon(char c) => PanelLimits.PicturePrefix + new string(c, 16);
        static string Mark(char c) => PictureStore.MarkOf(Encoding.UTF8.GetBytes(new string(c, 16)));
        var sent = await Session(Hub(new Panel
        {
            Pages =
            [
                Page("a", 3, 5, At("plain", 0, 0), At("mic", 1, 2, pinned: true) with { Icon = Icon('a') }),
                Page("b", 3, 5, At("own", 0, 0) with { Icon = Icon('b') }, At("none", 0, 1)),
                Page("c", 3, 5),
            ],
        }));

        var pages = LastLayout(sent).Pages.Select(p => p.Buttons.Select(b => (b.Id, b.Art)).ToList()).ToList();
        Assert.Equal([("plain", null), ("mic", Mark('a'))], pages[0]);
        Assert.Equal([("own", Mark('b')), ("none", null), ("mic", Mark('a'))], pages[1]);
        Assert.Equal([("mic", Mark('a'))], pages[2]);
        Assert.Equal(2, sent.Count(s => s.Type == MessageType.ButtonArt)); // 3 ページに出ても、絵は 1 回だけ送る
    }

    [Fact]
    public async Task 固定ボタンの押下は_1_回だけ実行され_トグルはどのページでも一緒に変わる()
    {
        var hub = Hub(new Panel
        {
            Pages =
            [
                Page("a", 3, 5, At("web", 0, 0, pinned: true) with { Action = new OpenAction { Kind = "url", Target = "https://example.com/" } },
                    At("mic", 1, 2, pinned: true) with { Action = new ToggleAction { A = Keys("F5"), B = Keys("F6"), LabelB = "消音中" } }),
                Page("b", 3, 5),
                Page("folder", 2, 3) with { Folder = true },
            ],
        });
        var sent = await Session(hub, "web", "mic");

        Assert.Equal([(1L, true), (2L, true)], sent.Where(s => s.Type == MessageType.ButtonResult).Select(s => MessageJson.Deserialize<ButtonResultMsg>(s.Payload)).Select(r => (r.PressId, r.Ok)));
        Assert.Single(_opener.Opened);
        Assert.Single(_keys.Calls);
        Assert.Equal(["消音中", "消音中", "消音中"], LastLayout(sent).Pages.SelectMany(p => p.Buttons).Where(b => b.Id == "mic").Select(b => b.Label));
        Assert.Equal(["web", "mic"], hub.Settings.Panel.Pages.SelectMany(p => p.Buttons).Select(b => b.Id)); // 設定には 1 つずつのまま
    }
}
