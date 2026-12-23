// DeskHub と PanelRunner をつないで、パネルの枠を確かめる(AC-7・AC-13・AC-14・AC-41・AC-47、§10 のスクリプトの実行中も受け取りを止めないこと)。
// 実行器の下の口(開く・注入・スクリプト)は偽。送った枠は送り口の偽で受ける。
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class DeskHubPanelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-panel-").FullName;
    private readonly TempScript _script = new();
    private readonly FixedClock _clock = new();
    private readonly FakeOpener _opener = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeScripts _scripts = new();
    private readonly FakeDelay _delay = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _trace = [];
    private readonly List<string> _logs = [];
    private string? _foreground = "notepad.exe";
    private PanelRunner? _runner;

    public void Dispose()
    {
        _script.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Panel Sample()
    {
        var first = Of(
            Button("open", new OpenAction { Kind = "app", Target = @"C:\Secret\tool.exe" }, "開く"),
            Button("keys", Keys("ctrl+shift+M", "F5", "alt+Tab", "Enter"), "キー"),
            Button("media", new MediaAction { Command = "playPause" }, "再生"),
            Button("script", _script.Approved(), "スクリプト")).Pages[0];
        return new Panel
        {
            Pages = [first, new PanelPageDef { Id = "p2", Name = "コード", Buttons = [Button("f5", Keys("F5"), "実行")] }],
            PageRules = [new PageRule { Exe = "code.exe", PageId = "p2" }, new PageRule { Exe = "old.exe", PageId = "gone" }],
        };
    }

    private DeskHub Hub(Settings settings)
    {
        var none = new NoRunners();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), none, _keys, _clock, l => { lock (_logs) { _logs.Add(l); } }, () => _foreground);
        _runner = new PanelRunner(() => hub.Settings, _opener, hub.Keys, _scripts, () => _foreground, _clock, _ => { }, _delay.Delay);
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        return hub;
    }

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, System.Text.Encoding.UTF8.GetString(payload.Span)));
        }

        return ValueTask.CompletedTask;
    }

    private List<(MessageType Type, string Json)> Sent(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).ToList();
        }
    }

    private static Frame Press(string id, long pressId = 1) => new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId)));

    private async Task Session(DeskHub hub, params Frame[] frames)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        foreach (var f in frames)
        {
            ch.Writer.TryWrite(f);
        }

        ch.Writer.Complete();
        await hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None);
    }

    /// <summary>セッションを走らせたままにする。枠は返した Writer で流す。</summary>
    private (ChannelWriter<Frame> Writer, Task Run) Live(DeskHub hub)
    {
        var ch = Channel.CreateUnbounded<Frame>();
        return (ch.Writer, hub.RunSessionAsync(Send, ch.Reader, CancellationToken.None));
    }

    private async Task<ButtonResultMsg> ResultAsync(long pressId)
    {
        for (var i = 0; i < 200; i++)
        {
            var hit = Sent(MessageType.ButtonResult).Select(s => JsonSerializer.Deserialize<ButtonResultMsg>(s.Json, JsonSerializerOptions.Web)!).FirstOrDefault(r => r.PressId == pressId);
            if (hit is not null)
            {
                return hit;
            }

            await Task.Delay(10);
        }

        throw new Xunit.Sdk.XunitException($"pressId={pressId} の ButtonResult が来ない");
    }

    private static List<ButtonResultMsg> Results(IEnumerable<(MessageType Type, string Json)> sent) =>
        sent.Select(s => JsonSerializer.Deserialize<ButtonResultMsg>(s.Json, JsonSerializerOptions.Web)!).ToList();

    [Fact]
    public async Task 認証の直後に_Features_の次に_PanelLayout_を送る()
    {
        await Session(Hub(new Settings { Panel = Sample() }));

        Assert.Equal([MessageType.Features, MessageType.PanelLayout], _sent.Select(s => s.Type));
        Assert.Equal("SENT PanelLayout pages=2 buttons=5", _trace[1]);
        var layout = JsonSerializer.Deserialize<PanelLayoutMsg>(_sent[1].Json, JsonSerializerOptions.Web)!;
        Assert.Equal(["open", "keys", "media", "script"], layout.Pages[0].Buttons.Select(b => b.Id));
        Assert.Equal(new PanelButton("keys", 0, 1, "キー", "blue", "play"), layout.Pages[0].Buttons[1]);
    }

    [Fact]
    public async Task AC7_PanelLayout_に動作の種類と中身を載せない()
    {
        await Session(Hub(new Settings { Panel = Sample() }));

        var json = Sent(MessageType.PanelLayout).Single().Json;
        foreach (var word in new[] { "action", "target", "path", "steps", "sha256", "type", "kind", @"C:\\Secret", _script.Path.Replace(@"\", @"\\", StringComparison.Ordinal), "code.exe", "pageRules" })
        {
            Assert.DoesNotContain(word, json, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(_trace, t => t.Contains("キー", StringComparison.Ordinal) || t.Contains("Secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AC13_設定に無い_ID_には_unknown_button_を返し_PanelLayout_を_1_回送り直す()
    {
        await Session(Hub(new Settings { Panel = Sample() }), Press("gone", 5));

        Assert.Equal([MessageType.Features, MessageType.PanelLayout, MessageType.ButtonResult, MessageType.PanelLayout], _sent.Select(s => s.Type));
        Assert.Equal(new ButtonResultMsg(5, false, Reasons.UnknownButton), Results(Sent(MessageType.ButtonResult)).Single());
    }

    [Fact]
    public async Task AC14_前面が_code_exe_になると_ShowPage_を_1_回送り_当たらない_exe_と不明では送らない()
    {
        var hub = Hub(new Settings { Panel = Sample() });
        await hub.ForegroundChangedAsync("code.exe"); // つないでいない
        var (writer, run) = Live(hub);
        while (Sent(MessageType.PanelLayout).Count == 0)
        {
            await Task.Delay(5);
        }

        await hub.ForegroundChangedAsync("code.exe");
        await hub.ForegroundChangedAsync("notepad.exe");
        await hub.ForegroundChangedAsync(null);
        await hub.ForegroundChangedAsync("old.exe"); // 行のページが無い
        Assert.Equal(["""{"pageId":"p2"}"""], Sent(MessageType.ShowPage).Select(s => s.Json));
        Assert.Contains("SENT ShowPage", _trace);

        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = false } });
        await hub.ForegroundChangedAsync("CODE.EXE");
        Assert.Single(Sent(MessageType.ShowPage));

        await hub.UpdateAsync(s => s with { Features = s.Features with { Panel = true } });
        await hub.ForegroundChangedAsync("CODE.EXE");
        Assert.Equal(2, Sent(MessageType.ShowPage).Count);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task パネルの見た目が変わったら_PanelLayout_を送り_動作だけ_機能だけの変更では送らない()
    {
        var hub = Hub(new Settings { Panel = Sample() });
        var (writer, run) = Live(hub);
        while (Sent(MessageType.PanelLayout).Count == 0)
        {
            await Task.Delay(5);
        }

        Panel Relabel(Panel p) => p with { Pages = [p.Pages[0] with { Buttons = [p.Pages[0].Buttons[0] with { Label = "新しい名前" }, .. p.Pages[0].Buttons.Skip(1)] }, .. p.Pages.Skip(1)] };
        Panel Retarget(Panel p) => p with { Pages = [p.Pages[0] with { Buttons = [p.Pages[0].Buttons[0] with { Action = new MediaAction() }, .. p.Pages[0].Buttons.Skip(1)] }, .. p.Pages.Skip(1)] };

        await hub.UpdateAsync(s => s with { Panel = Retarget(s.Panel) });
        await hub.UpdateAsync(s => s with { Features = s.Features with { Mixer = false } });
        await hub.UpdateAsync(s => s with { Panel = Relabel(s.Panel) });
        await hub.UpdateAsync(s => s with { Panel = Relabel(s.Panel) }); // 同じ中身の別の物

        Assert.Equal(2, Sent(MessageType.PanelLayout).Count);
        Assert.Contains("新しい名前", Sent(MessageType.PanelLayout)[1].Json, StringComparison.Ordinal);
        Assert.Equal(2, Sent(MessageType.Features).Count);

        writer.Complete();
        await run;
    }

    [Fact]
    public async Task AC47_既定の設定ではキーとスクリプトに_disabled_を返して何も呼ばず_開くとメディアは動く()
    {
        _scripts.ExitAtOnce = true;
        var hub = Hub(new Settings { Panel = Sample() });
        await Session(hub, Press("keys", 1), Press("script", 2), Press("open", 3), Press("media", 4));

        Assert.Equal(
            [new(1, false, Reasons.Disabled), new(2, false, Reasons.Disabled), new(3, true), new(4, true)],
            Results(Sent(MessageType.ButtonResult)).OrderBy(r => r.PressId)); // 開くは待たずに進めるので、結果の順は前後する(端末は pressId で合わせる)
        Assert.Single(_keys.Calls); // メディアの 1 回だけ
        // 門番で断った押下も、種類と理由がログに残る(本物の実行の確かめ 2026-11-27)
        Assert.Contains("button keys disabled", _logs);
        Assert.Contains("button script disabled", _logs);
        Assert.Empty(_scripts.Started);
        Assert.Single(_opener.Opened);

        await hub.UpdateAsync(s => s with { AllowKeyActions = true, AllowScriptActions = true });
        _sent.Clear();
        _keys.Calls.Clear();
        await Session(hub, Press("keys", 5), Press("script", 6));

        Assert.Equal([new(5, true), new(6, true)], Results(Sent(MessageType.ButtonResult)).OrderBy(r => r.PressId));
        Assert.Equal(4, _keys.Calls.Count); // AC-41: 1 回の押下で 4 回まで
        Assert.Single(_scripts.Started);
    }

    [Fact]
    public async Task スクリプトの実行中もほかのボタンを受け_2_回目は_busy()
    {
        var hub = Hub(new Settings { Panel = Sample(), AllowScriptActions = true });
        var (writer, run) = Live(hub);

        await writer.WriteAsync(Press("script", 1));
        await writer.WriteAsync(Press("media", 2));
        Assert.True((await ResultAsync(2)).Ok);
        await writer.WriteAsync(Press("script", 3));
        Assert.Equal(Reasons.Busy, (await ResultAsync(3)).Reason);
        Assert.DoesNotContain(Results(Sent(MessageType.ButtonResult)), r => r.PressId == 1);

        _scripts.Processes.Single().Exit.SetResult(0);
        Assert.True((await ResultAsync(1)).Ok);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 開くが返らない間もほかのボタンを受け_同じボタンの_2_回目は_busy()
    {
        using var gate = new ManualResetEventSlim();
        _opener.OnOpen = _ => gate.Wait(TimeSpan.FromSeconds(8)); // 応答しない共有フォルダ
        var (writer, run) = Live(Hub(new Settings { Panel = Sample() }));
        try
        {
            writer.TryWrite(Press("open", 1));
            writer.TryWrite(Press("media", 2));
            writer.TryWrite(Press("open", 3));

            Assert.True((await ResultAsync(2)).Ok); // 受け取りは止まっていない(端末の非常停止も通る)
            Assert.Equal(Reasons.Busy, (await ResultAsync(3)).Reason);
        }
        finally
        {
            gate.Set();
        }

        Assert.True((await ResultAsync(1)).Ok);
        Assert.Single(_opener.Opened);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 長い方が先に終わっても_返らない開くの_2_回目は_busy_のまま()
    {
        using var gate = new ManualResetEventSlim();
        var web = new OpenAction { Kind = "url", Target = "https://example.com/" };
        _opener.OnOpen = open =>
        {
            if (open.Kind == "app")
            {
                gate.Wait(TimeSpan.FromSeconds(8));
            }
        };
        _scripts.ExitAtOnce = true;
        var app = new OpenAction { Kind = "app", Target = @"C:\Secret\tool.exe" };
        var (writer, run) = Live(Hub(new Settings { Panel = Of(Button("s", app) with { LongAction = _script.Approved() }, Button("o", app) with { LongAction = web }), AllowScriptActions = true }));
        Frame Long(string id, long pressId) => new((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId, true)));
        try
        {
            writer.TryWrite(Press("s", 1));
            writer.TryWrite(Long("s", 2));
            Assert.True((await ResultAsync(2)).Ok);
            await Task.Delay(50); // 長い方の片付けが済むまで
            writer.TryWrite(Press("s", 3));
            Assert.Equal(Reasons.Busy, (await ResultAsync(3)).Reason);

            // 長い方の「開く」は、返らない短い方を待たない
            writer.TryWrite(Press("o", 4));
            writer.TryWrite(Long("o", 5));
            Assert.True((await ResultAsync(5)).Ok);
        }
        finally
        {
            gate.Set();
        }

        Assert.True((await ResultAsync(1)).Ok && (await ResultAsync(4)).Ok);
        Assert.Equal(3, _opener.Opened.Count);
        writer.Complete();
        await run;
    }

    [Fact]
    public async Task 入力を送らないアプリが前面ならキーとメディアは_blocked_app_開くとスクリプトは動く()
    {
        _scripts.ExitAtOnce = true;
        _foreground = "game.exe";
        await Session(Hub(new Settings { Panel = Sample(), AllowKeyActions = true, AllowScriptActions = true, BlockedApps = ["game.exe"] }),
            Press("keys", 1), Press("media", 2), Press("open", 3), Press("script", 4));

        Assert.Equal(
            [new(1, false, Reasons.BlockedApp), new(2, false, Reasons.BlockedApp), new(3, true), new(4, true)],
            Results(Sent(MessageType.ButtonResult)).OrderBy(r => r.PressId));
        Assert.Empty(_keys.Calls);
    }
}
