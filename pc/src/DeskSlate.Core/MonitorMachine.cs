// 監視の対象 1 つの状態の移り変わり(仕様書 §9.6・FR-19・AC-22)。最初は不明、成功 1 回で正常、失敗が failThreshold 回続いたら異常。
// 直近 60 回の結果と、状態が変わった時刻・最後の失敗の理由を持つ。表は docs\test-vectors\monitors.json。
// 仮決め: DashAlert を出すのは「異常になった」と「異常から正常に戻った」だけ(不明から正常は、起動と復帰のたびに出るので出さない)。
namespace DeskSlate.Core;

public sealed class MonitorMachine(MonitorDef def)
{
    public const int RecentMax = 60;

    private readonly Queue<bool> _recent = new();
    private int _fails;

    public MonitorDef Def { get; } = def;

    /// <summary>unknown・ok・bad。</summary>
    public string State { get; private set; } = "unknown";

    public DateTimeOffset? Since { get; private set; }

    public string? LastReason { get; private set; }

    /// <summary>Reset のたびに増える。見ている途中で戻した結果を捨てるのに使う。</summary>
    public int Epoch { get; private set; }

    /// <summary>見回りが次に見る時刻(µs)。</summary>
    public long DueUs { get; set; }

    public bool Running { get; set; }

    public MonitorStatus Status => new(Def.Id, Def.Name, State, Since, LastReason, [.. _recent]);

    /// <summary>1 回分の結果を入れる。DashAlert を出すべき移り変わりなら、その文(画面設計書 §5。英語の文は PC の通知と同じ)を返す。</summary>
    public string? Record(ProbeResult result, DateTimeOffset now, bool english = false)
    {
        _recent.Enqueue(result.Ok);
        while (_recent.Count > RecentMax)
        {
            _recent.Dequeue();
        }

        var before = State;
        if (result.Ok)
        {
            _fails = 0;
            LastReason = null;
            if (State != "ok")
            {
                State = "ok";
                Since = now;
            }

            return before != "bad" ? null : english ? $"{Def.Name} is back up" : $"{Def.Name} が正常に戻りました";
        }

        _fails++;
        LastReason = result.Reason ?? "error";
        if (State != "bad" && _fails >= Math.Clamp(Def.FailThreshold, 1, 10))
        {
            State = "bad";
            Since = now;
            return english ? $"{Def.Name} is down ({LastReason})" : $"{Def.Name} が異常になりました({LastReason})";
        }

        return null;
    }

    /// <summary>スリープからの復帰(§10): 不明に戻す。直近の結果は残す(P6 の帯)。</summary>
    public void Reset()
    {
        State = "unknown";
        Since = null;
        LastReason = null;
        _fails = 0;
        Epoch++;
    }
}
