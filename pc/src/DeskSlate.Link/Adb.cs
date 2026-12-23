// adb の操作: 引数の組み立て(§9.6 の 5 つの形だけ。INV-10)、場所の探し方(FR-29)、端末の見回りと reverse・am start(FR-1・FR-7)。
// 引数は 1 つずつ分けて渡し、シェルを通さない。1 回の実行は 10 秒で打ち切る。adb の実行は IAdbRunner の裏に置く(テストは偽物)。
// TabSpan の実装(takosasi-dev/tab-span b656208)から写した(仕様書 D-2・§8.9)。コメントの FR・INV・AC・D・§ の番号は、断りが無ければ TabSpan の仕様書の物。
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DeskSlate.Core;

namespace DeskSlate.Link;

/// <summary>adb を 1 回実行した結果。時間切れや起動の失敗は ExitCode -1。</summary>
public sealed record AdbResult(int ExitCode, string Output);

public interface IAdbRunner
{
    Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct);

    /// <summary>動いている adb サーバから、端末の一覧が変わるたびに受け取る(adb devices と同じ「シリアル + タブ + 状態」の行)。サーバが終わったら例外で戻る。既定は「使えない」。</summary>
    Task FollowAsync(Action<string> onList, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// adb サーバ(127.0.0.1:5037)への直の問い合わせ。読むだけの host:track-devices の 1 つだけを使う。
/// 決定(2026-12-22): 3 秒ごとの adb devices は 1 日 28,800 回のプロセスの起動になり、見回りの間の抜き差しも見逃すので、つなぎ放しで一覧を受け取る。
/// </summary>
public static class AdbServer
{
    /// <summary>ponytail: ANDROID_ADB_SERVER_PORT は見ない(つながらなければ adb devices の見回りだけで動く)。</summary>
    public const int Port = 5037;

    public static async Task FollowAsync(int port, Action<string> onList, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
        var stream = client.GetStream();
        await stream.WriteAsync("0012host:track-devices"u8.ToArray(), ct).ConfigureAwait(false);
        if (await ReadAsync(stream, 4, ct).ConfigureAwait(false) is not "OKAY")
        {
            throw new IOException("adb サーバが断った");
        }

        while (true)
        {
            var head = await ReadAsync(stream, 4, ct).ConfigureAwait(false); // 16 進 4 桁(最大 65,535)
            if (!int.TryParse(head, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
            {
                throw new IOException("adb サーバの返事を読めない");
            }

            onList(await ReadAsync(stream, length, ct).ConfigureAwait(false));
        }
    }

    private static async Task<string> ReadAsync(NetworkStream stream, int length, CancellationToken ct)
    {
        var buffer = new byte[length];
        await stream.ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(buffer);
    }
}

/// <summary>§9.6 の表の形だけを作る。</summary>
public static class AdbCommands
{
    public const string AppComponent = "io.github.takosasidev.deskslate/.MainActivity";

    public static string[] Version() => ["version"];

    public static string[] Devices() => ["devices"];

    /// <summary>端末側は、いつも既定の番号で待たせる(端末のアプリは、PC が番号を変えた事を知らない)。</summary>
    public static string[] Reverse(string serial, int port) => ["-s", serial, "reverse", Tcp(LinkOptions.DefaultPort), Tcp(port)];

    public static string[] ReverseRemove(string serial) => ["-s", serial, "reverse", "--remove", Tcp(LinkOptions.DefaultPort)];

    public static string[] AmStart(string serial) => ["-s", serial, "shell", "am", "start", "-n", AppComponent];

    private static string Tcp(int port) => "tcp:" + port.ToString(CultureInfo.InvariantCulture);
}

/// <summary>本物の adb を動かす。終了だけを待ち、パイプの終わりは待たない(adb devices が起こしたサーバーがパイプを握ったままになる)。</summary>
public sealed class ProcessAdbRunner : IAdbRunner
{
    public const int TimeoutMs = 10_000;

    public Task FollowAsync(Action<string> onList, CancellationToken ct) => AdbServer.FollowAsync(AdbServer.Port, onList, ct);

    public Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct) => Task.Run(() =>
    {
        var info = new ProcessStartInfo(adbPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        var output = new StringBuilder();
        void Collect(string? line)
        {
            if (line is not null)
            {
                lock (output)
                {
                    output.AppendLine(line);
                }
            }
        }

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new AdbResult(-1, ex.Message);
        }

        if (process is null)
        {
            return new AdbResult(-1, "プロセスを始められない");
        }

        using (process)
        {
            process.OutputDataReceived += (_, e) => Collect(e.Data);
            process.ErrorDataReceived += (_, e) => Collect(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(TimeoutMs))
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // ちょうど終わったか、終わりかけている
                }

                return new AdbResult(-1, $"{TimeoutMs / 1000} 秒で打ち切った");
            }

            Thread.Sleep(100); // 届く途中の行を少し待つ
            lock (output)
            {
                return new AdbResult(process.ExitCode, output.ToString());
            }
        }
    }, ct);
}

/// <summary>FR-29: 設定の場所 → PATH → winget の既定の場所(新しい順)。adb version の終了コードが 0 でない物は飛ばす。</summary>
public static class AdbLocator
{
    public static IEnumerable<string> Candidates(string configured, string? pathVariable, string localAppData)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            yield return configured;
        }

        foreach (var dir in (pathVariable ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = Path.Combine(dir.Trim('"'), "adb.exe");
            if (File.Exists(p))
            {
                yield return p;
            }
        }

        var packages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(packages))
        {
            foreach (var p in Directory.EnumerateDirectories(packages, "Google.PlatformTools_*")
                         .Select(d => Path.Combine(d, "platform-tools", "adb.exe"))
                         .Where(File.Exists)
                         .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                yield return p;
            }
        }
    }

    /// <summary>使える adb の場所。無ければ null。</summary>
    public static async Task<string?> FindAsync(string configured, string? pathVariable, string localAppData, IAdbRunner runner, CancellationToken ct)
    {
        foreach (var p in Candidates(configured, pathVariable, localAppData).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if ((await runner.RunAsync(p, AdbCommands.Version(), ct).ConfigureAwait(false)).ExitCode == 0)
            {
                return p;
            }
        }

        return null;
    }
}

/// <summary>
/// FR-1・FR-7: 状態が device の端末に reverse を 1 回張る。消えた端末は表から外す。一覧は adb サーバが押し出してくる物(IAdbRunner.FollowAsync)を使い、
/// それが無い間だけ adbPollSec ごとに adb devices を見る(adb devices はサーバも起こす)。
/// 張った直後に、autoLaunch が真なら am start を 1 回(同じ端末には、一覧から消えるか StartOver まで再実行しない)。終わる時に張った端末へ reverse --remove。
/// 端末側の待ち受けは抜き差し・スリープ・adb サーバの終了で黙って消える。見回りの間に起きると一覧からは分からないので、
/// つながっていない間(hasSession が偽)は ReassertEvery ごとに張り直す(同じ reverse は何度張ってもよい。am start は付けない)。
/// </summary>
public sealed class AdbWatcher(IAdbRunner runner, string adbPath, int port, Func<bool> autoLaunch, Action<string> log,
    Func<bool>? hasSession = null, IClock? clock = null)
{
    public const int FailuresToReport = 3;

    public static readonly TimeSpan ReassertEvery = TimeSpan.FromSeconds(60);

    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly SemaphoreSlim _kick = new(0, 1);
    private readonly Lock _lock = new();

    /// <summary>張った端末と、最後に張った時刻。</summary>
    private readonly Dictionary<string, long> _reversed = [];
    private readonly HashSet<string> _launched = [];
    private readonly Dictionary<string, int> _failures = [];
    private string[] _unauthorized = [];
    private bool _listFailed;

    /// <summary>adb サーバから最後に届いた一覧。つながっていない間は null。</summary>
    private volatile string? _pushed;

    /// <summary>見回りの結果が変わった(画面の更新用)。</summary>
    public event Action? Changed;

    /// <summary>reverse を張った端末のシリアル。</summary>
    public IReadOnlyList<string> Reversed { get { lock (_lock) { return [.. _reversed.Keys]; } } }

    /// <summary>USB デバッグを許可していない端末(案内の対象)。</summary>
    public IReadOnlyList<string> Unauthorized { get { lock (_lock) { return _unauthorized; } } }

    /// <summary>reverse が 3 回続けて失敗している端末がある(画面に出す)。</summary>
    public bool ReverseFailing { get { lock (_lock) { return _failures.Values.Any(f => f >= FailuresToReport); } } }

    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        var follow = Task.CompletedTask;
        while (!ct.IsCancellationRequested)
        {
            var ended = follow.IsCompleted; // 見回りの前に見る: 途中で終わった時は、次の見回り(adb devices から)の後で
            await PollOnceAsync(ct).ConfigureAwait(false);
            if (ended && !_listFailed)
            {
                follow = FollowAsync(ct); // adb devices が通った後に(サーバが動いていないとつながらない)
            }

            try
            {
                await _kick.WaitAsync(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await follow.ConfigureAwait(false);
    }

    private async Task FollowAsync(CancellationToken ct)
    {
        try
        {
            await runner.FollowAsync(list =>
            {
                Forget(ParseDevices(list)); // 見回りの間に消えて戻った端末も見逃さないように、届いたその場で忘れる
                _pushed = list;
                Kick();
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            // サーバが終わった・つながらない・止めた。次の見回りは adb devices から
        }

        // 止めた時は覚えを残す(この後の RemoveAllAsync が、張った分を外す)
        if (_pushed is not null && !ct.IsCancellationRequested)
        {
            _pushed = null;
            lock (_lock)
            {
                _reversed.Clear(); // サーバが終わると、端末側の待ち受けも消える
            }
        }
    }

    /// <summary>PC がスリープから戻った: 張った覚えと起動した覚えを捨てて、すぐ見回る(端末のアプリも 1 回だけ起動し直す)。</summary>
    public void StartOver()
    {
        lock (_lock)
        {
            _reversed.Clear();
            _launched.Clear();
        }

        Kick();
    }

    /// <summary>次の見回りを待たずに始める。</summary>
    private void Kick()
    {
        lock (_lock)
        {
            if (_kick.CurrentCount == 0)
            {
                _kick.Release();
            }
        }
    }

    /// <summary>一覧から消えた端末を忘れる。</summary>
    private void Forget(IReadOnlyList<(string Serial, string State)> listed)
    {
        lock (_lock)
        {
            foreach (var gone in _reversed.Keys.Except(listed.Where(d => d.State == "device").Select(d => d.Serial)).ToList())
            {
                _reversed.Remove(gone); // offline になっただけでも、端末側の待ち受けは消えている
            }

            var present = listed.Select(d => d.Serial).ToHashSet();
            _launched.RemoveWhere(s => !present.Contains(s));
            foreach (var gone in _failures.Keys.Where(s => !present.Contains(s)).ToList())
            {
                _failures.Remove(gone);
            }
        }
    }

    /// <summary>1 回見回る。</summary>
    public async Task PollOnceAsync(CancellationToken ct)
    {
        var list = _pushed;
        if (list is null)
        {
            var devices = await runner.RunAsync(adbPath, AdbCommands.Devices(), ct).ConfigureAwait(false);
            if (devices.ExitCode != 0)
            {
                lock (_lock)
                {
                    _reversed.Clear(); // サーバが落ちたなら、端末側の待ち受けも消えている
                }

                if (!_listFailed)
                {
                    _listFailed = true;
                    log($"adb devices が失敗した(終了コード {devices.ExitCode})。直るまで黙って続ける");
                    Changed?.Invoke();
                }

                return;
            }

            if (_listFailed)
            {
                _listFailed = false;
                log("adb devices が戻った");
            }

            list = devices.Output;
        }

        var listed = ParseDevices(list);
        Forget(listed);
        lock (_lock)
        {
            _unauthorized = [.. listed.Where(d => d.State == "unauthorized").Select(d => d.Serial)];
        }

        foreach (var (serial, _) in listed.Where(d => d.State == "device"))
        {
            await EnsureAsync(serial, ct).ConfigureAwait(false);
        }

        Changed?.Invoke();
    }

    /// <summary>1 台に reverse を張る。もう張ってあれば何もしない(つながっていない間は ReassertEvery ごとに張り直す)。</summary>
    private async Task EnsureAsync(string serial, CancellationToken ct)
    {
        bool known;
        lock (_lock)
        {
            known = _reversed.TryGetValue(serial, out var at);
            if (known && (hasSession?.Invoke() != false || _clock.NowUs - at < (long)ReassertEvery.TotalMicroseconds))
            {
                return;
            }
        }

        var r = await runner.RunAsync(adbPath, AdbCommands.Reverse(serial, port), ct).ConfigureAwait(false);
        if (r.ExitCode != 0)
        {
            int failures;
            lock (_lock)
            {
                _reversed.Remove(serial);
                failures = _failures[serial] = _failures.GetValueOrDefault(serial) + 1;
            }

            if (failures == 1)
            {
                log($"adb reverse が失敗した(終了コード {r.ExitCode}): {r.Output.Trim()}");
            }

            return;
        }

        bool launch;
        lock (_lock)
        {
            _reversed[serial] = _clock.NowUs;
            _failures.Remove(serial);
            launch = autoLaunch() && _launched.Add(serial);
        }

        if (!known)
        {
            log($"端末に reverse tcp:{port} を張った");
        }

        if (launch)
        {
            var a = await runner.RunAsync(adbPath, AdbCommands.AmStart(serial), ct).ConfigureAwait(false);
            log($"端末のアプリを起動した(終了コード {a.ExitCode})");
        }
    }

    /// <summary>張った端末それぞれに reverse --remove を行う(終了時)。</summary>
    public async Task RemoveAllAsync(CancellationToken ct)
    {
        string[] serials;
        lock (_lock)
        {
            serials = [.. _reversed.Keys];
            _reversed.Clear();
        }

        foreach (var serial in serials)
        {
            var r = await runner.RunAsync(adbPath, AdbCommands.ReverseRemove(serial), ct).ConfigureAwait(false);
            log($"reverse --remove(終了コード {r.ExitCode})");
        }
    }

    /// <summary>adb devices の出力の「シリアル + タブ + 状態」の行を読む(§8.8 の実物の形)。</summary>
    public static IReadOnlyList<(string Serial, string State)> ParseDevices(string output) =>
        [.. output.Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Contains('\t', StringComparison.Ordinal))
            .Select(l => l.Split('\t', 2))
            .Where(p => p[0].Length > 0)
            .Select(p => (p[0], p[1].Trim()))];
}
