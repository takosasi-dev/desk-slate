// 長く押した時の動作(PanelButtonDef.LongAction。2026-12-22): 設定の読み書き・書き出しと読み込み・付けられない組み合わせ・端末へ送る印・実行と門番・DeskHub を通した押下。
// 実行の口は全部偽(何も開かない・注入しない・起動しない)。
using System.Text.Json;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class LongPressTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-long-").FullName;
    private readonly FakeOpener _opener = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeScripts _scripts = new() { ExitAtOnce = true };
    private readonly FakeDelay _delay = new();
    private readonly FixedClock _clock = new();
    private readonly FakePower _power = new();
    private readonly List<string> _logs = [];
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private int _panics;
    private Settings _settings;

    private static readonly OpenAction Url = new() { Kind = "url", Target = "https://example.com/" };
    private static readonly MediaAction Next = new() { Command = "next" };

    public LongPressTests() => _settings = With(Next, Url);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static PanelButtonDef B(ButtonAction action, ButtonAction? longAction, string id = "b") => Button(id, action) with { LongAction = longAction };

    private static Settings With(ButtonAction action, ButtonAction? longAction) => new()
    {
        AllowKeyActions = true, AllowScriptActions = true, AllowPowerActions = true, Panel = Of(B(action, longAction), Button("plain", Next)),
    };

    private PanelRunner Runner(Func<Settings>? settings = null) =>
        new(settings ?? (() => _settings), _opener, _keys, _scripts, () => "notepad.exe", _clock, _logs.Add, _delay.Delay)
        {
            Extras = new PanelExtras(Power: _power, Panic: () =>
            {
                _panics++;
                return Task.CompletedTask;
            }),
        };

    private Task<ButtonResultMsg> Run(bool longPress = true) => Runner().RunAsync(new ButtonPressMsg("b", 1, longPress ? true : null), CancellationToken.None);

    // ---- 設定 ----

    [Fact]
    public void 無ければ書かず_あれば読み書きで残り_読めない物も元のまま残る()
    {
        Assert.DoesNotContain("longAction", SettingsStore.Serialize(With(Next, null)), StringComparison.Ordinal);
        var json = SettingsStore.Serialize(With(Next, Url));
        Assert.Contains("\"longAction\"", json, StringComparison.Ordinal);
        Assert.Equal(Url.Target, Assert.IsType<OpenAction>(PanelFile.Import(PanelFile.Export(With(Next, Url).Panel)).Pages[0].Buttons[0].LongAction).Target);

        // 新しい版の種類: 設定では元の JSON のまま持ち、よそのファイルの読み込みでは受けない
        var newer = PanelFile.Export(With(Next, Url).Panel).Replace("\"open\"", "\"future\"", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => PanelFile.Import(newer));
        var kept = JsonSerializer.Deserialize<Panel>(newer, SettingsStore.Options)!.Normalize();
        Assert.IsType<UnknownAction>(kept.Pages[0].Buttons[0].LongAction);
        Assert.Contains("\"future\"", PanelFile.Export(kept), StringComparison.Ordinal);
    }

    [Fact]
    public void 読み込みと控えからの戻しで_長く押した時のスクリプトの承認も外れる()
    {
        using var script = new TempScript();
        var multi = new MultiAction { Steps = [new() { Action = script.Approved() }] };
        foreach (var action in new ButtonAction[] { script.Approved(), multi })
        {
            var back = PanelFile.Import(PanelFile.Export(With(Next, action).Panel)).Pages[0].Buttons[0].LongAction!;
            Assert.False((back is MultiAction m ? Assert.IsType<ScriptAction>(m.Steps[0].Action) : Assert.IsType<ScriptAction>(back)).Approved);
        }
    }

    [Fact]
    public void 付けられない組み合わせを断り_中身の判定も通す()
    {
        var hold = Keys("F13") with { Hold = true };
        var toggle = new ToggleAction { A = Next, B = Url };
        string? Check(ButtonAction action, ButtonAction? longAction) => PanelRules.CheckLong(B(action, longAction));

        Assert.Null(Check(Next, null));
        Assert.Null(Check(hold, null));
        Assert.Null(Check(Next, Url));
        Assert.Null(Check(toggle, Url)); // 普段の動作がトグルなのはよい
        Assert.Null(Check(Next, new MultiAction { Steps = [new() { Action = Next }] }));
        Assert.Equal("long_hold", Check(hold, Url));
        Assert.Equal("long_hold", Check(Next, hold));
        Assert.Equal("long_toggle", Check(Next, toggle));
        Assert.Equal("url_scheme", Check(Next, Url with { Target = "file:///c:/x" }));
        var panel = Of(B(Next, new PageAction { PageId = "p9" }));
        Assert.Equal([new PanelIssue("page_missing", "p1", "b")], PanelRules.CheckPanel(panel)); // 行き先の無いページも見つける
    }

    [Fact]
    public void 端末へは印だけを送り_押している間だけのキーには付けない()
    {
        var buttons = Of(B(Next, Url), B(Next, null, "x"), B(Keys("F13") with { Hold = true }, Url, "h"), B(new ToggleAction { A = Next, B = Url, On = true }, Url, "t")).ToLayout().Pages[0].Buttons;
        Assert.Equal([true, null, null, true], buttons.Select(b => b.Long));
        var json = System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(With(Next, Url).Panel.ToLayout()));
        Assert.Contains("\"long\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("example.com", json, StringComparison.Ordinal);
        Assert.Equal(new ButtonPressMsg("b-long", 9, true), MessageJson.Deserialize<ButtonPressMsg>("""{"buttonId":"b-long","pressId":9,"long":true}"""u8));
        Assert.Equal("""{"buttonId":"b1","pressId":7}""", System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(new ButtonPressMsg("b1", 7)))); // 普段の押下は前と同じ形
    }

    [Fact]
    public void 長く押した時だけ動くボタンは_印を送り_偽なら書かない()
    {
        var only = B(Next, null) with { LongOnly = true };
        Assert.DoesNotContain("longOnly", PanelFile.Export(Of(B(Next, null))), StringComparison.Ordinal);
        Assert.True(PanelFile.Import(PanelFile.Export(Of(only))).Pages[0].Buttons[0].LongOnly);
        Assert.Null(PanelRules.CheckLong(only));
        var hold = B(Keys("F13") with { Hold = true }, null) with { LongOnly = true };
        Assert.Equal("long_hold", PanelRules.CheckLong(hold)); // 押している間だけ押すキーは、長く押すのが普段の使い方
        Assert.Equal([true, null], Of(only, hold with { Id = "h" }).ToLayout().Pages[0].Buttons.Select(b => b.Long));
    }

    // ---- 実行 ----

    [Fact]
    public async Task 長く押した時だけ動くボタンは_短く押しても実行せず案内を返す()
    {
        _settings = _settings with { Panel = Of(B(Url, Next) with { LongOnly = true }) }; // 手で両方書いてあっても、普段の動作を長く押した時だけ
        Assert.Equal(new ButtonResultMsg(1, false, Reasons.LongPress), await Run(longPress: false));
        Assert.Empty(_opener.Opened);
        Assert.True((await Run()).Ok);
        Assert.Equal(Url, Assert.Single(_opener.Opened));
        Assert.Empty(_keys.Calls);
        Assert.Equal(["button open long_press", "button open ok"], _logs);
        Assert.True((await Runner().TryAsync("b", CancellationToken.None)).Ok); // PC の画面の「試す」は押すだけでよい
        Assert.Equal(2, _opener.Opened.Count);
    }

    [Fact]
    public async Task 長く押すと長い方だけ_普段の押下は普段の方だけを実行する()
    {
        var r = Runner();
        Assert.Equal((Operation.ButtonMedia, Operation.ButtonOpen), (r.KindOf("b"), r.KindOf("b", longPress: true)));
        Assert.True((await Run()).Ok);
        Assert.Equal(Url, Assert.Single(_opener.Opened));
        Assert.Empty(_keys.Calls);
        Assert.True((await Run(longPress: false)).Ok);
        Assert.Single(_opener.Opened);
        Assert.Single(_keys.Calls);
        Assert.Equal(["button open ok", "button media ok"], _logs);
    }

    [Fact]
    public async Task 無いボタンと_手で書いたトグルと押したままは_何も実行しない()
    {
        Assert.Null(Runner().KindOf("plain", longPress: true));
        Assert.Equal(new ButtonResultMsg(3, false, Reasons.UnknownButton), await Runner().RunAsync(new ButtonPressMsg("plain", 3, true), CancellationToken.None));

        foreach (var bad in new ButtonAction[] { new ToggleAction { A = Url, B = Url }, Keys("F13") with { Hold = true } })
        {
            _settings = With(Next, bad);
            Assert.Equal(new ButtonResultMsg(1, false, Reasons.NotFound), await Run());
        }

        _settings = With(Keys("F13") with { Hold = true }, Url); // 押している間だけ押すキーの長い方は無いのと同じ
        Assert.Equal(new ButtonResultMsg(1, false, Reasons.UnknownButton), await Run());
        Assert.Empty(_opener.Opened);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task 門番と承認は長い方の種類で見る()
    {
        using var script = new TempScript();
        _settings = With(Url, new ScriptAction { Path = script.Path });
        Assert.Equal(Reasons.NotApproved, (await Run()).Reason);
        _settings = With(Url, Keys("F5"));
        Assert.True((await Run()).Ok);
        Assert.True((await Runner().TryAsync("b", CancellationToken.None, longPress: true)).Ok); // PC の画面の「試す」も長い方を動かす
        Assert.Empty(_opener.Opened);
        _settings = _settings with { AllowKeyActions = false };
        Assert.Equal(Reasons.Disabled, (await Run()).Reason);
        Assert.Equal(Reasons.Disabled, (await Runner().TryAsync("b", CancellationToken.None, longPress: true)).Reason);
        Assert.True((await Runner().TryAsync("b", CancellationToken.None)).Ok); // 普段の方(開く)は通る
        Assert.Equal(2, _keys.Calls.Count);
    }

    [Fact]
    public async Task スリープから戻った直後でも_長く押した非常停止は待たせない()
    {
        var r = Runner();
        _settings = With(new PowerAction { Command = "sleep" }, new AppAction { Command = "panic" });
        Assert.True((await r.RunAsync(new ButtonPressMsg("b", 1), CancellationToken.None)).Ok);
        Assert.Equal(Reasons.Busy, (await r.RunAsync(new ButtonPressMsg("b", 2), CancellationToken.None)).Reason); // 押し直しは捨てる
        Assert.True((await r.RunAsync(new ButtonPressMsg("b", 3, true), CancellationToken.None)).Ok);
        Assert.Equal(["sleep"], _power.Calls);
        Assert.Equal(1, _panics);
    }

    // ---- DeskHub ----

    private async Task<DeskHub> Session(Settings settings, params ButtonPressMsg[] presses)
    {
        PanelRunner? runner = null;
        var none = new NoRunners();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => runner!), none, _keys, _clock, _ => { }, () => "notepad.exe");
        runner = Runner(() => hub.Settings);
        var ch = Channel.CreateUnbounded<Frame>();
        foreach (var p in presses)
        {
            ch.Writer.TryWrite(new Frame((byte)MessageType.ButtonPress, MessageJson.Serialize(p)));
        }

        ch.Writer.Complete();
        await hub.RunSessionAsync(
            (type, payload, _) =>
            {
                lock (_sent)
                {
                    _sent.Add((type, System.Text.Encoding.UTF8.GetString(payload.Span)));
                }

                return ValueTask.CompletedTask;
            }, ch.Reader, CancellationToken.None);
        return hub;
    }

    private List<string> Sent(MessageType type) => _sent.Where(s => s.Type == type).Select(s => s.Json).ToList();

    [Fact]
    public async Task トグルのボタンを長く押しても_側は変わらない()
    {
        var hub = await Session(With(new ToggleAction { A = Next, B = Next }, Url), new ButtonPressMsg("b", 1, true));
        Assert.Equal(["""{"pressId":1,"ok":true}"""], Sent(MessageType.ButtonResult));
        Assert.False(Assert.IsType<ToggleAction>(hub.Settings.Panel.Pages[0].Buttons[0].Action).On);
        Assert.Single(_opener.Opened);
        Assert.Single(Sent(MessageType.PanelLayout));
    }

    [Fact]
    public async Task 長く押した時だけのトグルは_長く押した時だけ側が変わる()
    {
        var panel = Of(B(new ToggleAction { A = Url, B = Url }, null) with { LongOnly = true });
        var hub = await Session(With(Next, null) with { Panel = panel }, new ButtonPressMsg("b", 1));
        Assert.Equal(["""{"pressId":1,"ok":false,"reason":"long_press"}"""], Sent(MessageType.ButtonResult));
        Assert.False(Assert.IsType<ToggleAction>(hub.Settings.Panel.Pages[0].Buttons[0].Action).On);
        hub = await Session(With(Next, null) with { Panel = panel }, new ButtonPressMsg("b", 2, true));
        Assert.True(Assert.IsType<ToggleAction>(hub.Settings.Panel.Pages[0].Buttons[0].Action).On);
        Assert.Single(_opener.Opened);
    }

    [Fact]
    public async Task 長い方の無いボタンの長押しは_断ってから並びを送り直す()
    {
        await Session(With(Next, Url), new ButtonPressMsg("plain", 4, true));
        Assert.Equal(["""{"pressId":4,"ok":false,"reason":"unknown_button"}"""], Sent(MessageType.ButtonResult));
        Assert.Equal(2, Sent(MessageType.PanelLayout).Count);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task 非常停止の間は_長い方が何でも断る()
    {
        await Session(With(new AppAction { Command = "panic" }, Url) with { Panic = true }, new ButtonPressMsg("b", 1, true), new ButtonPressMsg("b", 2));
        Assert.Equal(["""{"pressId":1,"ok":false,"reason":"panic"}""", """{"pressId":2,"ok":true}"""], Sent(MessageType.ButtonResult)); // DeskSlate 自身の動作だけは通る(前からの決まり)
        Assert.Empty(_opener.Opened);
    }
}
