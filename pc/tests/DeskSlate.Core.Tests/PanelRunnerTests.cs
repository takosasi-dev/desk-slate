// PanelRunner(ボタンの動作の実行)を偽の口で確かめる(AC-8・AC-10・AC-11・AC-41、§10 のキーの途中の見直し、FR-31 のログ、実行の記録)。
// 何も開かず、注入せず、起動しない。スクリプトのファイルだけは一時フォルダに本物を置く(SHA-256 の照合を通すため)。
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class PanelRunnerTests : IDisposable
{
    private readonly TempScript _script = new();
    private readonly FakeOpener _opener = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeScripts _scripts = new();
    private readonly FakeDelay _delay = new();
    private readonly FixedClock _clock = new();
    private readonly List<string> _logs = [];
    private Settings _settings;
    private string? _foreground = "notepad.exe";

    public PanelRunnerTests()
    {
        _settings = new Settings
        {
            AllowKeyActions = true,
            AllowScriptActions = true,
            BlockedApps = ["game.exe"],
            ScriptTimeoutSec = 7,
            Panel = Of(
                Button("open-url", new OpenAction { Kind = "url", Target = "https://example.com/?token=abc" }),
                Button("open-app", new OpenAction { Kind = "app", Target = @"C:\Tools\x.exe", Args = ["-a"] }),
                Button("keys", Keys("ctrl+shift+M", "F5", "alt+Tab", "Enter")),
                Button("media", new MediaAction { Command = "mute" }),
                Button("script", _script.Approved("-Secret"), "ビルドのボタン"),
                Button("bad-url", new OpenAction { Kind = "url", Target = "javascript:alert(1)" }),
                Button("bad-keys", Keys("ctrl+alt+Delete")),
                Button("bad-script", new ScriptAction { Path = @"\\server\share\a.ps1", Sha256 = new string('a', 64) })),
        };
    }

    public void Dispose() => _script.Dispose();

    private PanelRunner Runner(IKeySender? keys = null) =>
        new(() => _settings, _opener, keys ?? _keys, _scripts, () => _foreground, _clock, _logs.Add, _delay.Delay);

    private static ButtonPressMsg Press(string id, long pressId = 1) => new(id, pressId);

    [Fact]
    public void 種類はボタンの_ID_から引き_無ければ_null()
    {
        var r = Runner();
        Assert.Equal(Operation.ButtonOpen, r.KindOf("open-url"));
        Assert.Equal(Operation.ButtonKeys, r.KindOf("keys"));
        Assert.Equal(Operation.ButtonMedia, r.KindOf("media"));
        Assert.Equal(Operation.ButtonScript, r.KindOf("script"));
        Assert.Null(r.KindOf("nothing"));
    }

    [Fact]
    public async Task AC8_開くは起動器の_Open_だけに渡り_url_は存在を確かめない()
    {
        var r = Runner();

        Assert.Equal(new ButtonResultMsg(3, true), await r.RunAsync(Press("open-url", 3), default));
        Assert.Equal(new ButtonResultMsg(4, true), await r.RunAsync(Press("open-app", 4), default));

        Assert.Equal(["https://example.com/?token=abc", @"C:\Tools\x.exe"], _opener.Opened.Select(o => o.Target));
        Assert.Equal([("app", @"C:\Tools\x.exe")], _opener.ExistsCalls);
    }

    [Fact]
    public async Task 開く対象が無ければ_not_found_開けなければ_launch_failed_登録できない_URL_は開かない()
    {
        var r = Runner();
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("bad-url"), default)).Reason);
        Assert.Empty(_opener.Opened);

        _opener.ExistsResult = false;
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("open-app"), default)).Reason);
        Assert.Empty(_opener.Opened);

        _opener.ExistsResult = true;
        _opener.OpenResult = false;
        Assert.Equal(Reasons.LaunchFailed, (await r.RunAsync(Press("open-app"), default)).Reason);
    }

    [Fact]
    public async Task AC41_キーはステップごとに_1_回ずつ_4_回まで送り_間を_30_ms_空ける()
    {
        var result = await Runner().RunAsync(Press("keys"), default);

        Assert.True(result.Ok);
        Assert.Equal(4, _keys.Calls.Count);
        Assert.Equal(6, _keys.Calls[0].Count); // ctrl shift M の押す・離す
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(30), 3), _delay.Asked);
    }

    [Fact]
    public void 押していない物の離すは送らない_打鍵と動きとホイールはそのまま()
    {
        var held = new HeldInputs(_keys, () => false);
        InputEvent down = new(InputKind.MouseButton, 1, true), up = new(InputKind.MouseButton, 1, false);
        held.Send([down]);
        held.ReleaseAll(); // 入力を送らないアプリが前に来た・非常停止
        held.Send([up]); // パッドの 1 秒の見張りや、端末の遅れて届いた「離す」
        Assert.Equal(2, _keys.Calls.Count);

        IReadOnlyList<InputEvent> tap = [new(InputKind.Key, 0x10, true), new(InputKind.Key, 0x74, true), new(InputKind.Key, 0x74, false), new(InputKind.Key, 0x10, false)];
        held.Send(tap);
        Assert.Equal(tap, _keys.Calls[2]);
        IReadOnlyList<InputEvent> move = [new(InputKind.MouseMove, 0, false, 3, 4), new(InputKind.Scroll, 0, false, 0, 120)];
        held.Send(move);
        Assert.Equal(move, _keys.Calls[3]);
        held.Send([.. move, up]);
        Assert.Equal(move, _keys.Calls[4]);
    }

    [Fact]
    public async Task 途中で前面が入力を送らないアプリに変わると残りを送らず_押したままの物を離して_blocked_app()
    {
        var held = new HeldInputs(_keys, () => _settings.Panic);
        held.Send([new(InputKind.MouseButton, 1, true)]); // 別の口(パッド)が押したままのボタン
        _keys.Calls.Clear();
        _keys.OnSend = () => _foreground = "game.exe";

        var result = await Runner(held).RunAsync(Press("keys"), default);

        Assert.Equal(Reasons.BlockedApp, result.Reason);
        Assert.Equal(2, _keys.Calls.Count); // 1 ステップ目と、離す入力
        Assert.Equal([new InputEvent(InputKind.MouseButton, 1, false)], _keys.Calls[1]);
    }

    [Fact]
    public async Task 途中で非常停止を入れると残りを送らず_panic_前面が不明になると_blocked_app()
    {
        _keys.OnSend = () => _settings = _settings with { Panic = true };
        Assert.Equal(Reasons.Panic, (await Runner().RunAsync(Press("keys"), default)).Reason);
        Assert.Single(_keys.Calls);

        _settings = _settings with { Panic = false };
        _keys.Calls.Clear();
        _keys.OnSend = () => _foreground = null;
        Assert.Equal(Reasons.BlockedApp, (await Runner().RunAsync(Press("keys"), default)).Reason);
        Assert.Single(_keys.Calls);
    }

    [Fact]
    public async Task 登録できないキーの動作は送らず_unknown_key()
    {
        Assert.Equal(Reasons.UnknownKey, (await Runner().RunAsync(Press("bad-keys"), default)).Reason);
        Assert.Empty(_keys.Calls);
    }

    [Fact]
    public async Task メディアは_1_回だけ送る()
    {
        Assert.True((await Runner().RunAsync(Press("media"), default)).Ok);
        Assert.Equal([[new InputEvent(InputKind.Key, 0xAD, true), new InputEvent(InputKind.Key, 0xAD, false)]], _keys.Calls);
    }

    [Fact]
    public async Task 承認したスクリプトは_ps1_の起動のしかたで動き_0_で_ok()
    {
        _scripts.ExitAtOnce = true;
        var r = Runner();

        Assert.Equal(new ButtonResultMsg(9, true), await r.RunAsync(Press("script", 9), default));

        var cmd = Assert.Single(_scripts.Started);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-File", _script.Path, "-Secret"], cmd.Args);
        Assert.True(_scripts.Processes[0].Disposed);
        var rec = Assert.Single(r.Recent);
        Assert.Equal(new ExecRecord(_clock.UtcNow, "ビルドのボタン", "ok", null, "出力の先頭"), rec);
    }

    [Fact]
    public async Task AC10_承認の後に_1_バイト足すと_not_approved_で起動せず_承認し直すと動く()
    {
        _scripts.ExitAtOnce = true;
        var r = Runner();
        _script.AppendByte();

        Assert.Equal(Reasons.NotApproved, (await r.RunAsync(Press("script"), default)).Reason);
        Assert.Empty(_scripts.Started);

        _settings = _settings with { Panel = Of(Button("script", _script.Approved())) };
        Assert.True((await r.RunAsync(Press("script"), default)).Ok);
        Assert.Single(_scripts.Started);
    }

    [Fact]
    public async Task 無いスクリプトは_not_found_未承認と登録できない場所は_not_approved()
    {
        var r = Runner();
        File.Delete(_script.Path);
        Assert.Equal(Reasons.NotFound, (await r.RunAsync(Press("script"), default)).Reason);
        Assert.Equal(Reasons.NotApproved, (await r.RunAsync(Press("bad-script"), default)).Reason);

        using var other = new TempScript("b.cmd");
        _settings = _settings with { Panel = Of(Button("script", new ScriptAction { Path = other.Path })) };
        Assert.Equal(Reasons.NotApproved, (await r.RunAsync(Press("script"), default)).Reason);
        Assert.Empty(_scripts.Started);
    }

    [Fact]
    public async Task AC11_実行中の_2_回目は_busy_終了コード_3_は_exit_code_と_detail_3()
    {
        var r = Runner();
        var first = r.RunAsync(Press("script", 1), default);
        Assert.Single(_scripts.Started);

        Assert.Equal(new ButtonResultMsg(2, false, Reasons.Busy), await r.RunAsync(Press("script", 2), default));
        Assert.Single(_scripts.Started);

        _scripts.Processes[0].Exit.SetResult(3);
        Assert.Equal(new ButtonResultMsg(1, false, Reasons.ExitCode, "3"), await first);
        Assert.Equal(new ButtonResultMsg(3, false, Reasons.ExitCode, "3"), await StartAndExit(r, 3, 3));
    }

    private async Task<ButtonResultMsg> StartAndExit(PanelRunner r, long pressId, int code)
    {
        var run = r.RunAsync(Press("script", pressId), default);
        _scripts.Processes[^1].Exit.SetResult(code);
        return await run;
    }

    [Fact]
    public async Task AC11_scriptTimeoutSec_を過ぎると終了の要求を_1_回呼んで_timeout()
    {
        var r = Runner();
        var run = r.RunAsync(Press("script"), default);
        Assert.Equal([TimeSpan.FromSeconds(7)], _delay.Asked);
        Assert.False(run.IsCompleted);

        _delay.Fire();

        Assert.Equal(Reasons.Timeout, (await run).Reason);
        Assert.Equal(1, _scripts.Processes[0].Kills);
        Assert.True(_scripts.Processes[0].Exited.IsCompleted && _scripts.Processes[0].Disposed); // 終わりを待ってから Dispose
        Assert.Equal("timeout", r.Recent[0].Result);
    }

    [Fact]
    public async Task 起動できなければ_launch_failed()
    {
        _scripts.Fail = true;
        Assert.Equal(Reasons.LaunchFailed, (await Runner().RunAsync(Press("script"), default)).Reason);
    }

    [Fact]
    public async Task KillRunning_は実行中のスクリプトを終わらせる()
    {
        var r = Runner();
        var run = r.RunAsync(Press("script"), default);
        r.KillRunning();
        Assert.Equal(1, _scripts.Processes[0].Kills);
        Assert.Equal(new ButtonResultMsg(1, false, Reasons.ExitCode, "-1"), await run);
        Assert.True(_scripts.Processes[0].Disposed);
        r.KillRunning(); // 走っていなければ何もしない
        Assert.Equal(1, _scripts.Processes[0].Kills);
    }

    [Fact]
    public async Task 実行の記録は新しい順に_20_件まで_消せる_変わったら知らせる()
    {
        _scripts.ExitAtOnce = true;
        var r = Runner();
        var changes = 0;
        r.RecentChanged += () => changes++;
        for (var i = 0; i < 25; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddSeconds(1);
            await r.RunAsync(Press("script", i), default);
        }

        Assert.Equal(20, r.Recent.Count);
        Assert.Equal(_clock.UtcNow, r.Recent[0].At);
        Assert.Equal(25, changes);
        r.ClearRecent();
        Assert.Empty(r.Recent);
        Assert.Equal(26, changes);
    }

    [Fact]
    public async Task FR31_ログは種類と結果だけで_場所_キー_ラベル_出力を書かない()
    {
        _scripts.ExitAtOnce = true;
        var r = Runner();
        await r.RunAsync(Press("open-url"), default);
        await r.RunAsync(Press("keys"), default);
        await r.RunAsync(Press("media"), default);
        await r.RunAsync(Press("script"), default);
        _script.AppendByte();
        await r.RunAsync(Press("script"), default);

        Assert.Equal(["button open ok", "button keys ok", "button media ok", "button script ok exit=0", "button script not_approved"], _logs);
        var all = string.Join("\n", _logs);
        foreach (var secret in new[] { "token=abc", "example.com", _script.Path, "Secret", "ビルド", "出力", "Tab", "shift" })
        {
            Assert.DoesNotContain(secret, all, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task 試すは機能パネルのオフでも動き_非常停止_種類のオフ_入力を送らないアプリは効く()
    {
        _settings = _settings with { Features = new Features { Panel = false } };
        var r = Runner();
        Assert.Equal(new ButtonResultMsg(0, true), await r.TryAsync("media", default));

        _foreground = "GAME.EXE";
        Assert.Equal(new ButtonResultMsg(0, false, Reasons.BlockedApp), await r.TryAsync("keys", default));
        Assert.True((await r.TryAsync("open-url", default)).Ok); // 開くは入力を送らないアプリで断らない

        _foreground = "notepad.exe";
        _settings = _settings with { AllowKeyActions = false };
        Assert.Equal(Reasons.Disabled, (await r.TryAsync("keys", default)).Reason);

        _settings = _settings with { Panic = true };
        Assert.Equal(Reasons.Panic, (await r.TryAsync("open-url", default)).Reason);
        Assert.Equal(Reasons.UnknownButton, (await r.TryAsync("nothing", default)).Reason);
        Assert.Single(_keys.Calls); // 送ったのはメディアの 1 回だけ
    }
}
