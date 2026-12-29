// OBS(obs-websocket 5.x)とのつながりの状態の機械: つなぐ・名乗る・状態と一覧を取り直す・知らせで直す・切れたら消して 5 秒おきにつなぎ直す。
// 命令はためない・やり直さない(後でつながった時に、いきなり配信が始まってはいけない)。始めるか終えるかは今の状態から選び、Toggle の要求は使わない。
// 場面と入力の名前・送った中身・パスワードは、ログにも例外の文にも出さない。項目の名前は obs-websocket の protocol.md で 1 つずつ確かめた。
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

public sealed class ObsClient : IObsControl
{
    /// <summary>切れてから、つなぎ直すまで。</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(5);

    /// <summary>返事を待つ長さ(名乗りが済むまでも同じ)。</summary>
    public static readonly TimeSpan ReplyWait = TimeSpan.FromSeconds(5);

    /// <summary>OBS がまだ準備中(207)の時に、状態を聞き直すまで。</summary>
    public static readonly TimeSpan NotReadyWait = TimeSpan.FromSeconds(1);

    /// <summary>リプレイが残ってから、ボタンを点けておく長さ。</summary>
    public static readonly TimeSpan SavedLit = TimeSpan.FromSeconds(5);

    // General・Config・Scenes・Inputs・Outputs。Config は、場面の一覧ごと替わる間は何も頼まないために要る(頼むと OBS が落ちることがある、と文書にある)
    private const int Subscriptions = 1 | 2 | 4 | 8 | 64;
    private const int RpcVersion = 1;
    private const int Success = 100, NotReady = 207, ResourceNotFound = 600;
    private const int MaxInputs = 500; // ponytail: 消音を 1 つずつ聞くので上限を置く。超える人がいたら、ボタンにある名前を先に聞く

    // 一覧ごと替わる間(終わりの知らせが来なくても、ここまで)
    private static readonly TimeSpan MaxSwitching = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly IObsSocket _socket;
    private readonly Func<ObsSettings> _settings;
    private readonly Func<string, string?> _unprotect;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Lock _lock = new();
    private ObsSettings? _seen; // 今の回が見ている設定
    private CancellationTokenSource? _turn; // 今の回(接続か待ち)。設定が変わったら取り消す
    private ObsLink? _refused; // 今の回が、設定が変わるまでつなぎ直さない理由
    private Line? _line;
    private bool _down; // つながらないとログに書いて、まだつながっていない
    private ObsReplays? _saved; // 残ったリプレイ。切れても、つなぎ直しても消さないので、線には持たせない
    private long _savedAtUs;
    private bool _over; // OBS が終わった。次に残った物は、別の起動の 1 本目(始まった知らせは、つながる前だと受け取れない)

    /// <param name="unprotect">守ったパスワードを平文にする。できなければ null。</param>
    /// <param name="delay">つなぎ直しと返事の待ち。テストは偽。</param>
    public ObsClient(IObsSocket socket, Func<ObsSettings> settings, Func<string, string?> unprotect, IClock clock, Action<string> log,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _socket = socket;
        _settings = settings;
        _unprotect = unprotect;
        _clock = clock;
        _log = log;
        _delay = delay ?? Task.Delay;
    }

    public event Action? Changed;

    public ObsStatus Status
    {
        get
        {
            var enabled = _settings().Enabled;
            lock (_lock)
            {
                return !enabled ? new(ObsLink.Off, [], [])
                    : _line is { Ready: true } l ? new(ObsLink.Connected, [.. l.Scenes], [.. l.Inputs.Where(l.Mutes.ContainsKey)])
                    : new(_refused ?? ObsLink.Waiting, [], []);
            }
        }
    }

    /// <summary>設定が変わったかもしれない: OBS の分が変わっていれば、今の接続か待ちを切り上げてやり直す。</summary>
    public void SettingsChanged()
    {
        var now = _settings();
        CancellationTokenSource? turn;
        lock (_lock)
        {
            turn = now == _seen ? null : _turn;
        }

        // 取り消しの続きはその場で走るので、ロックの外で。終わった後の回なら何もしない
        try
        {
            turn?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>アプリの寿命の間回す輪。Enabled の間だけつなぐ。</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var turn = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ObsSettings s;
            lock (_lock)
            {
                (_turn, s) = (turn, _settings());
                (_seen, _refused) = (s, null); // 断られた回が終わるのは、設定が変わった時だけ。切ってすぐ入れ直すと、前と同じ設定に見えるので、比べない
            }

            try
            {
                if (!s.Enabled)
                {
                    _down = false;
                }
                else if (s.Password.Length > 0 && _unprotect(s.Password) is null)
                {
                    Refuse(ObsLink.PasswordUnreadable);
                }
                else
                {
                    await ConnectAsync(s, turn.Token).ConfigureAwait(false);
                }

                turn.Token.ThrowIfCancellationRequested();
                Changed?.Invoke();
                await _delay(s.Enabled && _refused is null ? Retry : Timeout.InfiniteTimeSpan, turn.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 設定が変わったか、終了
            }
        }
    }

    private void Refuse(ObsLink why)
    {
        _log(why switch
        {
            ObsLink.AuthFailed => "obs auth failed",
            ObsLink.VersionMismatch => "obs version mismatch",
            ObsLink.Kicked => "obs kicked",
            _ => "obs password unreadable",
        });
        lock (_lock)
        {
            _refused = why;
        }
    }

    /// <summary>1 回つなぎ、切れるまで待つ。</summary>
    private async Task ConnectAsync(ObsSettings s, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var line = new Line(stop);
        lock (_lock)
        {
            _line = line;
        }

        int? code = null;
        try
        {
            var run = _socket.RunAsync(s.Port, send => line.Send = send, json => Receive(line, json), stop.Token);
            if (await Task.WhenAny(run, line.Identified.Task, _delay(ReplyWait, stop.Token)).ConfigureAwait(false) is var first && first != run && first != line.Identified.Task)
            {
                line.Stop(); // 同じ番号で待っている、OBS でない物
            }

            code = await run.ConfigureAwait(false);
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            // OBS を開いていないのが普段。下で 1 回だけログに書く
        }
        finally
        {
            lock (_lock)
            {
                _line = null; // 切れた瞬間に、出している状態と一覧を消す
                line.Closed = true;
            }

            await stop.CancelAsync().ConfigureAwait(false); // 残っている待ちも終わらせる
        }

        ct.ThrowIfCancellationRequested();
        if (line.Refused is null && code is 4009 or 4010 or 4011)
        {
            line.Refused = code switch
            {
                4009 => ObsLink.AuthFailed,
                4010 => ObsLink.VersionMismatch,
                _ => ObsLink.Kicked,
            };
        }

        if (line.Refused is { } why)
        {
            Refuse(why);
        }
        else if (!_down)
        {
            _down = true;
            _log(line.Ready ? "obs lost" : "obs offline"); // つながるまでは 1 行だけ
        }
    }

    // ---- 受け取り

    /// <summary>受けた 1 件。読めない物と知らない種類は読み飛ばす。返事と知らせは、来た順にその場で状態へ入れる(後から古い返事で上書きしない)。</summary>
    private void Receive(Line line, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var d = Get(doc.RootElement, "d");
            switch (Number(doc.RootElement, "op"))
            {
                case 0:
                    Greet(line, d);
                    break;
                case 2 when line.Greeted && line.Identified.TrySetResult():
                    _ = LoadAsync(line);
                    break;
                case 5:
                    Told(line, Text(d, "eventType"), Get(d, "eventData"));
                    break;
                case 7:
                    Answered(line, d);
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // InvalidOperationException は、組になっていないサロゲートのある文字
        {
        }
    }

    private void Greet(Line line, JsonElement d)
    {
        if (line.Greeted)
        {
            return;
        }

        line.Greeted = true;
        string? auth = null;
        if (Get(d, "authentication") is { ValueKind: JsonValueKind.Object } a)
        {
            string stored;
            lock (_lock)
            {
                stored = _seen!.Password;
            }

            if (stored.Length == 0 || _unprotect(stored) is not { } password)
            {
                line.Refused = ObsLink.AuthFailed;
                line.Stop();
                return;
            }

            auth = Authentication(password, Text(a, "salt") ?? "", Text(a, "challenge") ?? "");
        }

        _ = SendAsync(line, new { op = 1, d = new { rpcVersion = RpcVersion, authentication = auth, eventSubscriptions = Subscriptions } });
    }

    /// <summary>base64(sha256(base64(sha256(password + salt)) + challenge))。</summary>
    internal static string Authentication(string password, string salt, string challenge)
    {
        static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        return Hash(Hash(password + salt) + challenge);
    }

    private void Told(Line line, string? type, JsonElement data)
    {
        lock (_lock)
        {
            switch (type)
            {
                case "ExitStarted":
                    _over = true;
                    break;
                case "StreamStateChanged":
                    line.Stream.Told(data, _clock.UtcNow);
                    break;
                case "RecordStateChanged":
                    line.Record.Told(data, _clock.UtcNow);
                    break;
                case "ReplayBufferStateChanged":
                    line.Replay.Told(data, _clock.UtcNow);
                    _saved = Text(data, "outputState") == "OBS_WEBSOCKET_OUTPUT_STARTED" ? null : _saved; // 新しく始まったら、0 から数え直す
                    break;
                case "ReplayBufferSaved": // 中身は保存先のパスだけなので、見ない
                    (_saved, _savedAtUs, _over) = (new(_clock.UtcNow, (_over ? 0 : _saved?.Count ?? 0) + 1), _clock.NowUs, false);
                    break;
                case "VirtualcamStateChanged":
                    line.VirtualCam.Told(data, _clock.UtcNow);
                    break;
                case "CurrentProgramSceneChanged":
                    line.Scene = Text(data, "sceneName");
                    break;
                case "InputMuteStateChanged" when Text(data, "inputName") is { } input && Flag(data, "inputMuted") is { } muted:
                    line.Mutes[input] = muted;
                    break;
                case "CurrentSceneCollectionChanging":
                    line.SwitchingUntilUs = _clock.NowUs + (long)MaxSwitching.TotalMicroseconds;
                    break;
                case "CurrentSceneCollectionChanged":
                    line.SwitchingUntilUs = 0;
                    break;
                case "SceneListChanged" or "SceneCreated" or "SceneRemoved" or "SceneNameChanged" or "InputCreated" or "InputRemoved" or "InputNameChanged":
                    break;
                default:
                    return;
            }
        }

        if (type == "ExitStarted")
        {
            line.Stop(); // OBS が終わる所。切れるのを待たずに消す
            return;
        }

        if (type is "CurrentSceneCollectionChanged" or "SceneListChanged" or "SceneCreated" or "SceneRemoved" or "SceneNameChanged" or "InputCreated" or "InputRemoved" or "InputNameChanged")
        {
            _ = RelistAsync(line);
        }

        Changed?.Invoke();
    }

    private void Answered(Line line, JsonElement d)
    {
        var status = Get(d, "requestStatus");
        var ok = Flag(status, "result") == true;
        Waiting? waiting;
        lock (_lock)
        {
            if (Text(d, "requestId") is not { } id || !line.Waiting.Remove(id, out waiting))
            {
                return;
            }

            if (ok)
            {
                waiting.Apply?.Invoke(Get(d, "responseData"));
            }
        }

        waiting.Done.TrySetResult(ok ? Success : (int)(Number(status, "code") ?? 0));
    }

    // ---- 頼む

    /// <summary>名乗りが済んだ: 状態と一覧を全部取る。そろってから「つながっている」にする(分からないまま、始めるか終えるかを選ばない)。</summary>
    private async Task LoadAsync(Line line)
    {
        try
        {
            while (true)
            {
                var codes = await Task.WhenAll(
                    AskAsync(line, "GetStreamStatus", null, r => line.Stream.Load(r, _clock.UtcNow)),
                    AskAsync(line, "GetRecordStatus", null, r => line.Record.Load(r, _clock.UtcNow)),
                    AskAsync(line, "GetReplayBufferStatus", null, r => line.Replay.Load(r, _clock.UtcNow)),
                    AskAsync(line, "GetVirtualCamStatus", null, r => line.VirtualCam.Load(r, _clock.UtcNow)),
                    AskScenesAsync(line),
                    AskInputsAsync(line)).ConfigureAwait(false);
                if (codes.Contains(null))
                {
                    line.Stop();
                    return;
                }

                if (!codes.Contains(NotReady))
                {
                    break;
                }

                await _delay(NotReadyWait, line.Token).ConfigureAwait(false);
            }

            lock (_lock)
            {
                if (line.Closed)
                {
                    return;
                }

                line.Ready = true;
                _down = false;
            }

            _log("obs connected");
            Changed?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // 切れた
        }
    }

    /// <summary>場面と入力の一覧を取り直す。取っている途中に来た分は、終わってからもう 1 回にまとめる。</summary>
    private async Task RelistAsync(Line line)
    {
        lock (_lock)
        {
            line.ListAgain = true;
            if (line.Listing || Switching(line))
            {
                return; // 一覧ごと替わる間は頼まない。終わりの知らせで、また来る
            }

            line.Listing = true;
        }

        try
        {
            while (true)
            {
                lock (_lock)
                {
                    if (!line.ListAgain || Switching(line))
                    {
                        line.Listing = false;
                        return;
                    }

                    line.ListAgain = false;
                }

                await Task.WhenAll(AskScenesAsync(line), AskInputsAsync(line)).ConfigureAwait(false);
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            // 切れた
        }
    }

    private bool Switching(Line line) => _clock.NowUs < line.SwitchingUntilUs;

    private Task<int?> AskScenesAsync(Line line) => AskAsync(line, "GetSceneList", null, r =>
    {
        line.Scene = Text(r, "currentProgramSceneName");
        line.Scenes = Names(r, "scenes", "sceneName");
    });

    /// <summary>入力の一覧と、それぞれの消音。消音を聞けない入力(音の無い物)は一覧に出さない。返すのは一覧の返事の番号。</summary>
    private async Task<int?> AskInputsAsync(Line line)
    {
        List<string> names = [];
        var code = await AskAsync(line, "GetInputList", null, r =>
        {
            line.Inputs = names = [.. Names(r, "inputs", "inputName").Take(MaxInputs)];
            foreach (var gone in line.Mutes.Keys.Except(names).ToList())
            {
                line.Mutes.Remove(gone);
            }
        }).ConfigureAwait(false);
        await Task.WhenAll(names.Select(name => AskAsync(line, "GetInputMute", new { inputName = name }, r =>
        {
            if (Flag(r, "inputMuted") is { } muted)
            {
                line.Mutes[name] = muted;
            }
        }))).ConfigureAwait(false);
        return code;
    }

    /// <summary>1 つ頼み、返事の番号を返す(うまくいけば 100、5 秒来なければ null)。切れたら OperationCanceledException。</summary>
    private async Task<int?> AskAsync(Line line, string type, object? data, Action<JsonElement>? apply)
    {
        var waiting = new Waiting(apply);
        string id;
        lock (_lock)
        {
            if (line.Closed)
            {
                throw new OperationCanceledException(line.Token);
            }

            id = (++line.LastId).ToString(CultureInfo.InvariantCulture);
            line.Waiting[id] = waiting;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(line.Token);
        var late = _delay(ReplyWait, limit.Token);
        var send = SendAsync(line, new { op = 6, d = new { requestType = type, requestId = id, requestData = data } });
        if (await Task.WhenAny(waiting.Done.Task, late).ConfigureAwait(false) == late)
        {
            line.Token.ThrowIfCancellationRequested();
            lock (_lock)
            {
                line.Waiting.Remove(id);
            }

            if (!send.IsCompleted)
            {
                line.Stop(); // まだ送り終えていない: 線ごと捨てる(あきらめた命令が、後から届かないように)
            }

            return null;
        }

        await limit.CancelAsync().ConfigureAwait(false);
        return await waiting.Done.Task.ConfigureAwait(false);
    }

    private static async Task SendAsync(Line line, object message)
    {
        try
        {
            await (line.Send ?? throw new InvalidOperationException("まだつながっていない"))(JsonSerializer.Serialize(message, Json), line.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            line.Stop(); // 送れない線は切る(つなぎ直しは RunAsync)
        }
    }

    // ---- ボタン

    public async Task<string?> PressAsync(ObsAction action)
    {
        Line line;
        string type;
        object? data = null;
        Action<JsonElement>? apply = null;
        var key = (action.Command, action.Name);
        lock (_lock)
        {
            if (_line is not { Ready: true } l)
            {
                return Reasons.ObsOffline;
            }

            line = l;
            if (action.Command == "mute" && !line.Mutes.ContainsKey(action.Name ?? ""))
            {
                return Reasons.NotFound;
            }

            if (Switching(line) || line.Pressing.Contains(key))
            {
                return Reasons.Busy;
            }

            switch (action.Command)
            {
                case "stream":
                    type = line.Stream.Active ? "StopStream" : "StartStream";
                    break;
                case "record":
                    type = line.Record.Active ? "StopRecord" : "StartRecord";
                    break;
                case "recordPause":
                    type = line.Record.Paused ? "ResumeRecord" : "PauseRecord";
                    break;
                case "replay":
                    type = line.Replay.Active ? "StopReplayBuffer" : "StartReplayBuffer";
                    break;
                case "replaySave":
                    type = "SaveReplayBuffer";
                    break;
                case "virtualCam":
                    type = line.VirtualCam.Active ? "StopVirtualCam" : "StartVirtualCam";
                    break;
                case "scene":
                    type = "SetCurrentProgramScene";
                    data = new { sceneName = action.Name };
                    break;
                case "mute":
                    var (input, muted) = (action.Name!, !line.Mutes[action.Name!]);
                    type = "SetInputMute";
                    data = new { inputName = input, inputMuted = muted };
                    apply = _ => line.Mutes[input] = muted;
                    break;
                default:
                    return Reasons.NotFound;
            }

            line.Pressing.Add(key);
        }

        try
        {
            var code = await AskAsync(line, type, data, apply).ConfigureAwait(false);
            Changed?.Invoke();
            return code switch
            {
                Success => null,
                null => Reasons.Timeout,
                ResourceNotFound => Reasons.NotFound,
                _ => Reasons.LaunchFailed,
            };
        }
        catch (OperationCanceledException)
        {
            return Reasons.ObsOffline; // 返事の前に切れた
        }
        finally
        {
            lock (_lock)
            {
                line.Pressing.Remove(key);
            }
        }
    }

    public ObsLook Look(ObsAction action)
    {
        lock (_lock)
        {
            if (action.Command == "replaySave")
            {
                var left = SavedLit - TimeSpan.FromMicroseconds(_clock.NowUs - _savedAtUs);
                return _saved is not null && _line is { Ready: true } && left > TimeSpan.Zero ? new(true, null, left, _saved) : new(false, Saved: _saved);
            }

            if (_line is not { Ready: true } line)
            {
                return ObsLook.Offline(action);
            }

            return action.Command switch
            {
                "stream" => line.Stream.Look(_clock.UtcNow),
                "record" => line.Record.Look(_clock.UtcNow),
                "recordPause" => new(line.Record.Paused),
                "scene" => new(action.Name is not null && line.Scene == action.Name),
                "mute" => new(line.Mutes.GetValueOrDefault(action.Name ?? "")),
                "replay" => new(line.Replay.Active),
                "virtualCam" => new(line.VirtualCam.Active),
                _ => new(false),
            };
        }
    }

    // ---- 1 本の線と、その間に分かった事(切れたら丸ごと捨てる)

    private sealed class Waiting(Action<JsonElement>? apply)
    {
        /// <summary>うまくいった返事の responseData を状態に入れる(受け取りの中で、ロックを持って呼ぶ)。</summary>
        public Action<JsonElement>? Apply { get; } = apply;

        public TaskCompletionSource<int?> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Line(CancellationTokenSource stop)
    {
        public CancellationToken Token { get; } = stop.Token;
        public Func<string, CancellationToken, Task>? Send { get; set; }
        public TaskCompletionSource Identified { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Greeted { get; set; }
        public ObsLink? Refused { get; set; }
        public bool Ready { get; set; }
        public bool Closed { get; set; }
        public long LastId { get; set; }
        public Dictionary<string, Waiting> Waiting { get; } = new(StringComparer.Ordinal);
        public HashSet<(string Command, string? Name)> Pressing { get; } = [];

        public Output Stream { get; } = new();
        public Output Record { get; } = new();
        public Output Replay { get; } = new();
        public Output VirtualCam { get; } = new();
        public string? Scene { get; set; }
        public List<string> Scenes { get; set; } = [];
        public List<string> Inputs { get; set; } = [];
        public Dictionary<string, bool> Mutes { get; } = new(StringComparer.Ordinal);
        public long SwitchingUntilUs { get; set; }
        public bool Listing { get; set; }
        public bool ListAgain { get; set; }

        /// <summary>この線を切る。受け取りの中からも呼ぶので、続きをその場で走らせない。</summary>
        public void Stop() => _ = Task.Run(() =>
        {
            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // もう切れている
            }
        });
    }

    /// <summary>始める・終える物 1 つ。</summary>
    private sealed class Output
    {
        private DateTimeOffset _since; // 0:00 だった時刻(止めている間は使わない)
        private TimeSpan _kept; // 止めている間の、経った時間

        public bool Active { get; private set; }
        public bool Paused { get; private set; }

        public void Load(JsonElement r, DateTimeOffset now)
        {
            Paused = Flag(r, "outputPaused") == true;
            Active = Flag(r, "outputActive") == true || Paused;
            _kept = TimeSpan.FromMilliseconds(Math.Clamp(Number(r, "outputDuration") ?? 0, 0, TimeSpan.FromDays(365).TotalMilliseconds));
            _since = now - _kept;
        }

        /// <summary>
        /// 変わった知らせ。名前の分かる状態は名前で決める: outputActive は「一時停止」や「止めている途中」に偽で来ても、終わったとは限らない
        /// (終わったと取り違えると、止めるつもりの押下で「始める」を送ってしまう)。
        /// </summary>
        public void Told(JsonElement e, DateTimeOffset now)
        {
            switch (Text(e, "outputState")?.Replace("OBS_WEBSOCKET_OUTPUT_", "", StringComparison.Ordinal))
            {
                case "STARTED":
                    (Active, Paused, _since) = (true, false, now);
                    break;
                case "PAUSED":
                    (_kept, Active, Paused) = (Spent(now), true, true);
                    break;
                case "RESUMED":
                    (_since, Active, Paused) = (now - Spent(now), true, false);
                    break;
                case "STOPPED":
                    (Active, Paused) = (false, false);
                    break;
                case "STARTING" or "STOPPING" or "RECONNECTING" or "RECONNECTED":
                    break; // まだ始まっていない・まだ動いている・つなぎ直しているだけ
                default:
                    var active = Flag(e, "outputActive") == true;
                    (_since, Active, Paused) = (active && !Active ? now : _since, active, active && Paused);
                    break;
            }
        }

        public ObsLook Look(DateTimeOffset now)
        {
            if (!Active)
            {
                return new(false);
            }

            var spent = Spent(now);
            return new(!Paused, ButtonTimers.Text(spent), Paused ? null : TimeSpan.FromSeconds(1) - new TimeSpan(spent.Ticks % TimeSpan.TicksPerSecond));
        }

        private TimeSpan Spent(DateTimeOffset now) => !Active ? TimeSpan.Zero : Paused ? _kept : now > _since ? now - _since : TimeSpan.Zero; // PC の時計を戻した時は 0:00
    }

    // ---- 読み方(違う型の項目は、無い物として扱う)

    private static JsonElement Get(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    private static string? Text(JsonElement e, string name) => Get(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static double? Number(JsonElement e, string name) => Get(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;

    private static bool? Flag(JsonElement e, string name) => Get(e, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    // 一覧の要素の項目は文書に書かれていないので、名前が文字の物だけを拾う
    private static List<string> Names(JsonElement e, string list, string name) =>
        Get(e, list) is { ValueKind: JsonValueKind.Array } items ? [.. items.EnumerateArray().Select(i => Text(i, name)).OfType<string>().Where(n => n.Length is > 0 and <= ObsAction.MaxName).Distinct()] : [];
}
