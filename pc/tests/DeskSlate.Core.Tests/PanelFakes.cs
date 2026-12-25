// パネルのテストの道具: 偽の起動器・注入の口・スクリプトの口・時間切れの待ち、見本のパネルを作る関数、一時フォルダのスクリプト。
// 本物の OS は呼ばない(開かない・注入しない・起動しない)。
namespace DeskSlate.Core.Tests;

internal sealed class FakeOpener : IShellOpener
{
    public List<(string Kind, string Target)> ExistsCalls { get; } = [];
    public List<OpenAction> Opened { get; } = [];
    public bool ExistsResult { get; set; } = true;
    public bool OpenResult { get; set; } = true;

    /// <summary>開くたびに、開く物を渡して呼ぶ(返ってこない共有フォルダのまね)。押下は並んで走るので、Opened の最後の物は自分の物とは限らない。</summary>
    public Action<OpenAction>? OnOpen { get; set; }

    public bool Exists(string kind, string target)
    {
        ExistsCalls.Add((kind, target));
        return ExistsResult;
    }

    public bool Open(OpenAction action)
    {
        lock (Opened)
        {
            Opened.Add(action);
        }

        OnOpen?.Invoke(action);
        return OpenResult;
    }
}

internal sealed class FakeKeys : IKeySender
{
    public List<IReadOnlyList<InputEvent>> Calls { get; } = [];

    /// <summary>Send のたびに呼ぶ(途中で前面のアプリや非常停止を変えるため)。</summary>
    public Action? OnSend { get; set; }

    public void Send(IReadOnlyList<InputEvent> inputs)
    {
        lock (Calls)
        {
            Calls.Add([.. inputs]);
        }

        OnSend?.Invoke();
    }
}

internal sealed class FakeProcess : IScriptProcess
{
    public TaskCompletionSource<int> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<int> Exited => Exit.Task;
    public string OutputHead { get; set; } = "出力の先頭";
    public int Kills { get; private set; }
    public bool Disposed { get; private set; }

    /// <summary>本物と同じく、終わらせると Exited が終わる(終了コードは -1 にした)。</summary>
    public void Kill()
    {
        Kills++;
        Exit.TrySetResult(-1);
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeScripts : IScriptHost
{
    public List<ScriptCommand> Started { get; } = [];
    public List<FakeProcess> Processes { get; } = [];
    public bool Fail { get; set; }

    /// <summary>起動した物の出力の先頭(FakeProcess.OutputHead)。</summary>
    public string OutputHead { get; set; } = "出力の先頭";

    /// <summary>真なら、起動した時点で終了コード 0 で終わっている。</summary>
    public bool ExitAtOnce { get; set; }

    public IScriptProcess? Start(ScriptCommand command)
    {
        lock (Started)
        {
            Started.Add(command);
            if (Fail)
            {
                return null;
            }

            var p = new FakeProcess { OutputHead = OutputHead };
            if (ExitAtOnce)
            {
                p.Exit.SetResult(0);
            }

            Processes.Add(p);
            return p;
        }
    }
}

/// <summary>ステップの間(30 ms)はすぐ済ませ、それ以外(スクリプトの時間切れ)はテストが Fire を呼ぶまで待つ。</summary>
internal sealed class FakeDelay
{
    private readonly TaskCompletionSource _timeout = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<TimeSpan> Asked { get; } = [];

    /// <summary>待ちを頼まれた時に呼ぶ(待っている間の状態を見る)。</summary>
    public Action? OnAsk { get; set; }

    public Task Delay(TimeSpan t, CancellationToken ct)
    {
        OnAsk?.Invoke();
        lock (Asked)
        {
            Asked.Add(t);
        }

        return t == TimeSpan.FromMilliseconds(30) ? Task.CompletedTask : _timeout.Task.WaitAsync(ct);
    }

    public void Fire() => _timeout.TrySetResult();
}

internal sealed class FixedClock : IClock
{
    public long NowUs { get; set; } = 10_000_000;
    public DateTimeOffset UtcNow { get; set; } = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
}

/// <summary>後から作る実行器へ回す(DeskHub と PanelRunner がお互いを要るので)。</summary>
internal sealed class LateRunner(Func<IActionRunner> runner) : IActionRunner
{
    public Operation? KindOf(string buttonId, bool longPress = false) => runner().KindOf(buttonId, longPress);

    public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) => runner().RunAsync(press, ct);

    public string? Turn(string buttonId, int steps) => runner().Turn(buttonId, steps);
}

internal sealed class TempScript : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-script-").FullName;

    public TempScript(string name = "a.ps1", string content = "exit 0\n")
    {
        Path = System.IO.Path.Combine(_dir, name);
        File.WriteAllText(Path, content);
    }

    public string Path { get; }

    /// <summary>承認した動作(今の中身の SHA-256)。</summary>
    public ScriptAction Approved(params string[] args) =>
        ScriptApproval.Approve(new ScriptAction { Path = Path, Args = args }, ScriptApproval.Inspect(Path)!, new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.FromHours(9)));

    public void AppendByte() => File.AppendAllText(Path, " ");

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}

internal static class PanelSamples
{
    public static PanelButtonDef Button(string id, ButtonAction action, string label = "ボタン") =>
        new() { Id = id, Label = label, Color = "blue", Icon = "play", Action = action };

    /// <summary>1 ページ(p1、3 行 5 列)に、渡したボタンを左上から順に並べる。</summary>
    public static Panel Of(params PanelButtonDef[] buttons) => new()
    {
        Pages = [new PanelPageDef { Id = "p1", Name = "作業", Buttons = buttons.Select((b, i) => b with { Row = i / 5, Col = i % 5 }).ToList() }],
    };

    public static KeysAction Keys(params string[] combos) => new()
    {
        Steps = combos.Select(c =>
        {
            var parts = c.Split('+');
            return new KeyStep { Mods = parts[..^1].Select(m => m.ToLowerInvariant()).ToList(), Key = parts[^1] };
        }).ToList(),
    };
}
