// OBS の操作(契約 V4 の §1): 動作の判定と書き出し、ObsClient(名乗り・状態・切れた時・つなぎ直し・断る)、ボタンに出す物、DeskHub とのつなぎ。
// 相手は偽の OBS(Probe の FakeObs。メモリの中だけ)、待ちも偽。ネットにはつながない。
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DeskSlate.Probe;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class ObsRulesTests
{
    [Theory]
    [InlineData("stream", null, null)]
    [InlineData("record", null, null)]
    [InlineData("recordPause", null, null)]
    [InlineData("replay", null, null)]
    [InlineData("replaySave", null, null)]
    [InlineData("virtualCam", null, null)]
    [InlineData("scene", "Game", null)]
    [InlineData("mute", "Mic", null)]
    [InlineData("scene", null, "obs_name")]
    [InlineData("mute", " ", "obs_name")]
    [InlineData("quit", null, "obs_command")]
    [InlineData("", null, "obs_command")]
    public void 操作と名前の判定(string command, string? name, string? expected) =>
        Assert.Equal(expected, PanelRules.CheckAction(new ObsAction { Command = command, Name = name }));

    [Fact]
    public void 名前は_200_字まで()
    {
        Assert.Null(PanelRules.CheckObs(new ObsAction { Command = "scene", Name = new string('あ', 200) }));
        Assert.Equal("obs_name", PanelRules.CheckObs(new ObsAction { Command = "scene", Name = new string('あ', 201) }));
    }

    [Fact]
    public void トグルとマルチの中と_長く押した時の動作に入れてよい()
    {
        var (start, scene) = (new ObsAction(), new ObsAction { Command = "scene", Name = "Game" });
        Assert.Null(PanelRules.CheckAction(new ToggleAction { A = start, B = scene }));
        Assert.Null(PanelRules.CheckAction(new MultiAction { Steps = [new() { Action = scene }, new() { Action = start }] }));
        Assert.Null(PanelRules.CheckLong(Button("b", scene) with { LongAction = start }));
        Assert.Equal("obs_name", PanelRules.CheckAction(new MultiAction { Steps = [new() { Action = new ObsAction { Command = "scene" } }] }));
    }

    [Fact]
    public void 書き出しは_type_が_obs_で_名前は要る物だけ_読み込みで戻る()
    {
        var plain = JsonNode.Parse(PanelFile.Export(Of(Button("s", new ObsAction()))))!["pages"]![0]!["buttons"]![0]!["action"]!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "type": "obs", "command": "stream" }"""), plain), plain.ToJsonString());
        var scene = new ObsAction { Command = "scene", Name = "ゲーム" };
        Assert.Equal(scene, PanelFile.Import(PanelFile.Export(Of(Button("g", scene)))).Find("g")!.Value.Button.Action);
        Assert.Equal(new ObsAction(), new ObsAction { Name = "" }.Normalize());
    }

    [Theory]
    [InlineData(1023, 4455)]
    [InlineData(1024, 1024)]
    [InlineData(65535, 65535)]
    [InlineData(65536, 4455)]
    [InlineData(-1, 4455)]
    public void ポートは範囲の外なら既定(int port, int expected) =>
        Assert.Equal(expected, new Settings { Obs = new ObsSettings { Port = port, Password = null! } }.Normalize().Obs.Port);

    [Fact]
    public void 既定はオフで_パスワードは空() => Assert.Equal((false, 4455, ""), (new Settings().Obs.Enabled, new Settings().Obs.Port, new Settings().Obs.Password));
}

/// <summary>頼んだ長さごとに、Fire を呼ぶまで終わらない待ち。</summary>
internal sealed class StepDelay
{
    private readonly List<(TimeSpan T, TaskCompletionSource Done, CancellationToken Ct)> _waits = [];

    public Task Delay(TimeSpan t, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waits)
        {
            _waits.Add((t, done, ct));
        }

        return done.Task.WaitAsync(ct);
    }

    public int Waiting(TimeSpan t)
    {
        lock (_waits)
        {
            return _waits.Count(w => w.T == t && !w.Done.Task.IsCompleted && !w.Ct.IsCancellationRequested);
        }
    }

    public void Fire(TimeSpan t)
    {
        List<TaskCompletionSource> fire;
        lock (_waits)
        {
            fire = [.. _waits.Where(w => w.T == t).Select(w => w.Done)];
            _waits.RemoveAll(w => w.T == t);
        }

        fire.ForEach(f => f.TrySetResult());
    }
}

public sealed class ObsClientTests : IAsyncLifetime
{
    private const string Secret = "ZqPasswordMark";

    private readonly FixedClock _clock = new();
    private readonly FakeObs _obs = new();
    private readonly StepDelay _delay = new();
    private readonly List<string> _logs = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly ObsClient _client;
    private ObsSettings _settings = new() { Enabled = true };
    private ObsSettings? _once; // 次に読まれる時だけ、これを返す
    private Action<string>? _told; // ログに書いている最中に呼ぶ
    private int _changes;
    private Task _run = Task.CompletedTask;

    public ObsClientTests() =>
        _client = new ObsClient(_obs, () => Interlocked.Exchange(ref _once, null) ?? _settings, p => p.StartsWith("box:", StringComparison.Ordinal) ? p[4..] : null, _clock, l =>
        {
            lock (_logs)
            {
                _logs.Add(l);
            }

            _told?.Invoke(l);
        }, _delay.Delay);

    public Task InitializeAsync()
    {
        _client.Changed += () => Interlocked.Increment(ref _changes);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _stop.CancelAsync();
        await _run.WaitAsync(TimeSpan.FromSeconds(5));
        _stop.Dispose();
    }

    private static async Task Until(Func<bool> done, string what = "")
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done(), what);
    }

    private ObsLink Link => _client.Status.Link;

    private void Start() => _run = Task.Run(() => _client.RunAsync(_stop.Token));

    /// <summary>何かを 1 つして、その知らせ(Changed)が来るまで待つ。つながりの様子は、ログと知らせより先に変わる。</summary>
    private async Task Heard(Action tell)
    {
        var before = Volatile.Read(ref _changes);
        tell();
        await Until(() => Volatile.Read(ref _changes) > before, "知らせが来ない");
    }

    /// <summary>
    /// つながらなくなる事を 1 つして、つなぎ直しの待ちに入るまで待つ。名乗りと返事の期限も同じ 5 秒なので、
    /// 待ちの数だけを見ると、片付く前のそちらを数えてしまう(PC が混むと落ちる)。知らせの後なら、期限はもう残っていない。
    /// </summary>
    private async Task Lost(Action tell)
    {
        await Heard(tell);
        await Until(() => _delay.Waiting(ObsClient.Retry) == 1, "つなぎ直しを待っていない");
    }

    private async Task Connected()
    {
        await Heard(Start);
        Assert.True(Link == ObsLink.Connected, "つながらない");
    }

    private void Set(ObsSettings s)
    {
        _settings = s;
        _client.SettingsChanged();
    }

    private string[] Logs
    {
        get
        {
            lock (_logs)
            {
                return [.. _logs];
            }
        }
    }

    // 返ってこない命令は、試験を止めずに落とす
    private Task<string?> Press(string command, string? name = null) => _client.PressAsync(new ObsAction { Command = command, Name = name }).WaitAsync(TimeSpan.FromSeconds(10));

    private ObsLook Look(string command, string? name = null) => _client.Look(new ObsAction { Command = command, Name = name });

    // ---- つなぎ

    [Fact]
    public void 認証の文字は_文書の_challenge_と_salt_から作る() => // 答えは、文書の手順を別の言語(Python の hashlib)で計算した物
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=",
            ObsClient.Authentication("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY="));

    [Fact]
    public async Task オフの間はつながず_オンにするとつながり_状態と一覧を取る()
    {
        _settings = new();
        _obs["Stream"] = true;
        _obs.StreamMs = 65_000;
        Start();
        await Until(() => _delay.Waiting(Timeout.InfiniteTimeSpan) == 1);
        Assert.Equal((ObsLink.Off, 0), (Link, _obs.Connects));

        Set(new ObsSettings { Enabled = true, Port = 5000 });
        await Until(() => Link == ObsLink.Connected);
        Assert.Equal([5000], _obs.Ports);
        Assert.Equal(["Game", "Talk"], _client.Status.Scenes);
        Assert.Equal(["Mic", "Desktop Audio"], _client.Status.Inputs); // 音の無い入力は出さない
        Assert.Equal((true, "1:05"), (Look("stream").Lit, Look("stream").Text));
        Assert.Equal((1, 79), ((int)_obs.Identify!["rpcVersion"]!, (int)_obs.Identify["eventSubscriptions"]!));
        Assert.False(_obs.Identify.ContainsKey("authentication"));
        Assert.Empty(_obs.Commands); // つないだだけでは、何も動かさない

        Set(new ObsSettings { Port = 5000 });
        await Until(() => _delay.Waiting(Timeout.InfiniteTimeSpan) == 1);
        Assert.Equal(ObsLink.Off, Link);
        Assert.Equal(["obs connected"], Logs);
    }

    [Fact]
    public async Task パスワードで名乗り_違えば設定が変わるまでつなぎ直さない()
    {
        _obs.Password = Secret;
        _settings = _settings with { Password = "box:wrong" };
        Start();
        await Until(() => Link == ObsLink.AuthFailed && _delay.Waiting(Timeout.InfiniteTimeSpan) == 1);
        _delay.Fire(ObsClient.Retry);
        await Task.Delay(50);
        Assert.Equal((1, 0), (_obs.Connects, _delay.Waiting(ObsClient.Retry)));
        Assert.Equal("obs_offline", await Press("stream"));

        await Heard(() => Set(_settings with { Password = "box:" + Secret }));
        Assert.Equal(ObsLink.Connected, Link);
        Assert.Equal(["obs auth failed", "obs connected"], Logs);
        Assert.DoesNotContain(Secret, _obs.Identify!.ToJsonString(), StringComparison.Ordinal); // 平文は送らない
    }

    [Fact]
    public async Task パスワードが要るのに入っていなければ_名乗らずに断る()
    {
        _obs.Password = Secret;
        Start();
        await Until(() => Link == ObsLink.AuthFailed);
        Assert.Null(_obs.Identify);
    }

    [Fact]
    public async Task 読めないパスワードはつながずに知らせ_入れ直せばつながる()
    {
        _settings = _settings with { Password = "別の PC の物" };
        Start();
        await Until(() => Link == ObsLink.PasswordUnreadable);
        Assert.Equal((0, "別の PC の物"), (_obs.Connects, _settings.Password));
        Set(_settings with { Password = "" });
        await Until(() => Link == ObsLink.Connected);
    }

    [Theory]
    [InlineData(4009, ObsLink.AuthFailed)]
    [InlineData(4010, ObsLink.VersionMismatch)]
    [InlineData(4011, ObsLink.Kicked)]
    public async Task 断られた番号では_つなぎ直さない(int code, ObsLink link)
    {
        _obs.KickCode = code;
        Start();
        await Until(() => Link == link && _delay.Waiting(Timeout.InfiniteTimeSpan) == 1);
        Assert.Equal(1, _obs.Connects);

        _obs.KickCode = null;
        Set(_settings with { Port = 5001 });
        await Until(() => Link == ObsLink.Connected);
    }

    [Fact]
    public async Task ほかの設定が変わっただけなら_つないだまま()
    {
        await Connected();
        Set(_settings with { });
        await Task.Delay(50);
        Assert.Equal((ObsLink.Connected, 1), (Link, _obs.Connects));
    }

    [Fact]
    public async Task 断られた後に切ってすぐ入れ直しても_つなぎ直す()
    {
        _obs.KickCode = 4011;
        Start();
        await Until(() => Link == ObsLink.Kicked && _delay.Waiting(Timeout.InfiniteTimeSpan) == 1);
        _obs.KickCode = null;
        _once = _settings with { Enabled = false }; // 知らせの時は切ってあり、つなぐ側が見に来た時には、もう前と同じ設定に戻っている
        _client.SettingsChanged();
        await Until(() => Link == ObsLink.Connected, "断られたまま、つなぎ直さない");
    }

    /// <summary>止まる理由を書き込む直前に、設定を切って入れ直した(理由は、その後から書き込まれる)。</summary>
    [Fact]
    public async Task 断られた理由を書く直前に_切って入れ直しても_つなぎ直す()
    {
        _obs.KickCode = 4011;
        _told = l =>
        {
            if (l == "obs kicked")
            {
                _told = null;
                _obs.KickCode = null;
                Set(_settings with { Enabled = false });
                Set(_settings with { Enabled = true });
            }
        };
        Start();
        await Until(() => Link == ObsLink.Connected, "断られたまま、つなぎ直さない");
    }

    /// <summary>止まった事を知らせている最中に、設定を切って入れ直した(輪は「切」を 1 度も見ない)。</summary>
    [Fact]
    public async Task 断られた直後に_切って入れ直しても_つなぎ直す()
    {
        _obs.Password = Secret;
        var once = true;
        _client.Changed += () =>
        {
            if (once && Link == ObsLink.AuthFailed)
            {
                once = false;
                _obs.Password = "";
                Set(_settings with { Enabled = false });
                Set(_settings with { Enabled = true });
            }
        };
        Start();
        await Until(() => Link == ObsLink.Connected);
    }

    [Fact]
    public async Task 開いていない間は_5_秒おきにつなぎ直し_ログは_1_回だけ()
    {
        _obs.Online = false;
        await Lost(Start);
        for (var i = 1; i <= 4; i++)
        {
            Assert.Equal((i, ObsLink.Waiting), (_obs.Connects, Link));
            await Lost(() => _delay.Fire(ObsClient.Retry));
        }

        Assert.Equal(5, _obs.Connects);
        Assert.Equal(["obs offline"], Logs);
        _obs.Online = true;
        await Heard(() => _delay.Fire(ObsClient.Retry));
        Assert.Equal(ObsLink.Connected, Link);
        Assert.Equal(["obs offline", "obs connected"], Logs);
    }

    [Fact]
    public async Task 名乗りの始まらない相手と_返事の来ない相手は切る()
    {
        _obs.Silent.Add("GetRecordStatus");
        Start();
        await Until(() => _obs.Requests.Any(r => r.Type == "GetRecordStatus"));
        Assert.NotEqual(ObsLink.Connected, Link); // そろうまでは、つながっていない扱い
        Assert.Equal("obs_offline", await Press("record"));
        _obs.Silent.Clear();
        await Lost(() => _delay.Fire(ObsClient.ReplyWait));
        Assert.Equal(1, _obs.Connects);
        _delay.Fire(ObsClient.Retry);
        await Until(() => Link == ObsLink.Connected);
        Assert.Equal(2, _obs.Connects);
    }

    [Fact]
    public async Task 準備中なら_1_秒後に聞き直す()
    {
        _obs.Refuse["GetStreamStatus"] = 207;
        Start();
        await Until(() => _delay.Waiting(ObsClient.NotReadyWait) == 1);
        Assert.Equal(ObsLink.Waiting, Link);
        _obs.Refuse.Clear();
        _delay.Fire(ObsClient.NotReadyWait);
        await Until(() => Link == ObsLink.Connected);
        Assert.Equal(1, _obs.Connects);
    }

    [Fact]
    public async Task リプレイを使えない_OBS_でもつながり_押すと_launch_failed()
    {
        _obs.Refuse["GetReplayBufferStatus"] = 604;
        _obs.Refuse["StartReplayBuffer"] = 604;
        await Connected();
        Assert.Equal("launch_failed", await Press("replay"));
    }

    // ---- 切れた時

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 切れた瞬間に状態と一覧を消し_返事待ちは_obs_offline(bool exit)
    {
        _obs["Stream"] = true;
        await Connected();
        Assert.True(Look("stream").Lit && Look("scene", "Game").Lit);
        _obs.Silent.Add("SaveReplayBuffer");
        var press = Press("replaySave");
        await Until(() => _obs.Commands.Count == 1);
        var changed = 0;
        _client.Changed += () => Interlocked.Increment(ref changed);
        if (exit)
        {
            _obs.Tell("ExitStarted");
        }
        else
        {
            _obs.Drop();
        }

        Assert.Equal("obs_offline", await press.WaitAsync(TimeSpan.FromSeconds(5)));
        await Until(() => Link == ObsLink.Waiting && Volatile.Read(ref changed) > 0);
        Assert.Equal(new ObsLook(false, "—"), Look("stream"));
        Assert.Equal(new ObsLook(false, "—"), Look("record"));
        Assert.Equal(new ObsLook(false), Look("scene", "Game"));
        Assert.Empty(_client.Status.Scenes);
        Assert.Empty(_client.Status.Inputs);
        Assert.Contains("obs lost", Logs);
    }

    [Fact]
    public async Task つながっていない間の命令はすぐ断り_後でつながっても送らない()
    {
        _obs.Online = false;
        await Lost(Start);
        Assert.All(ObsAction.Commands, c =>
        {
            var press = Press(c, "Game");
            Assert.True(press.IsCompletedSuccessfully, c + ": 待たせない");
#pragma warning disable xUnit1031 // 終わっているのを見た後
            Assert.Equal("obs_offline", press.Result);
#pragma warning restore xUnit1031
        });

        _obs.Online = true;
        _delay.Fire(ObsClient.Retry);
        await Until(() => Link == ObsLink.Connected);
        await Task.Delay(50);
        Assert.Empty(_obs.Commands);
    }

    [Fact]
    public async Task 返事の前に切れた命令は_つなぎ直した後に送り直さない()
    {
        await Connected();
        _obs.Silent.Add("StartStream");
        var press = Press("stream");
        await Until(() => _obs.Commands.Count == 1);
        _obs.Silent.Clear();
        await Lost(() => _obs.Drop());
        Assert.Equal("obs_offline", await press.WaitAsync(TimeSpan.FromSeconds(5)));
        _delay.Fire(ObsClient.Retry);
        await Until(() => Link == ObsLink.Connected);
        await Task.Delay(50);
        Assert.Equal(["StartStream"], _obs.Commands);
    }

    [Fact]
    public async Task 詰まって送れない命令は_5_秒であきらめ_線ごと捨てる()
    {
        await Connected();
        _obs.Stuck = true;
        var press = Press("stream");
        await Until(() => _delay.Waiting(ObsClient.ReplyWait) == 2); // 名乗りの期限(もう見ていない)と、この命令
        _delay.Fire(ObsClient.ReplyWait);
        Assert.Equal("timeout", await press.WaitAsync(TimeSpan.FromSeconds(5)));
        await Until(() => Link == ObsLink.Waiting && _delay.Waiting(ObsClient.Retry) == 1);
        _obs.Stuck = false;
        _delay.Fire(ObsClient.Retry);
        await Until(() => Link == ObsLink.Connected);
        Assert.Empty(_obs.Commands);
    }

    // ---- 押した時

    [Theory]
    [InlineData("stream", "Stream")]
    [InlineData("record", "Record")]
    [InlineData("replay", "ReplayBuffer")]
    [InlineData("virtualCam", "VirtualCam")]
    public async Task 始めるか終えるかは_今の状態から選ぶ(string command, string name)
    {
        await Connected();
        Assert.Null(await Press(command));
        await Until(() => Look(command).Lit);
        Assert.Null(await Press(command));
        await Until(() => !Look(command).Lit);
        Assert.Equal(["Start" + name, "Stop" + name], _obs.Commands);
    }

    [Fact]
    public async Task 返事を待つ間の_2_回目は_busy_で_始めてすぐ止まらない()
    {
        await Connected();
        _obs.Silent.Add("StartStream");
        var first = Press("stream");
        await Until(() => _obs.Commands.Count == 1);
        Assert.Equal("busy", await Press("stream"));
        Assert.Null(await Press("scene", "Talk")); // ほかの操作は待たせない
        _delay.Fire(ObsClient.ReplyWait);
        Assert.Equal("timeout", await first.WaitAsync(TimeSpan.FromSeconds(5)));

        // 返事だけ来て、始まった知らせがまだの間に押しても、止める命令にはならない
        _obs.Silent.Clear();
        _obs.Tells = false;
        Assert.Null(await Press("stream"));
        Assert.Null(await Press("stream"));
        Assert.Equal(["StartStream", "SetCurrentProgramScene", "StartStream", "StartStream"], _obs.Commands);
    }

    [Fact]
    public async Task 場面と消音()
    {
        await Connected();
        Assert.True(Look("scene", "Game").Lit && !Look("scene", "Talk").Lit && !Look("mute", "Mic").Lit);
        Assert.Null(await Press("scene", "Talk"));
        await Until(() => Look("scene", "Talk").Lit && !Look("scene", "Game").Lit);
        Assert.Equal("not_found", await Press("scene", "無い場面"));
        Assert.Null(await Press("mute", "Mic"));
        Assert.True(Look("mute", "Mic").Lit); // 知らせを待たない
        Assert.Null(await Press("mute", "Mic"));
        Assert.False(Look("mute", "Mic").Lit || _obs.Mutes["Mic"]);
        Assert.Equal("not_found", await Press("mute", "無い入力"));
        _obs.Tell("InputMuteStateChanged", new JsonObject { ["inputName"] = "Desktop Audio", ["inputMuted"] = true }); // OBS の側で切った
        await Until(() => Look("mute", "Desktop Audio").Lit);
        Assert.DoesNotContain(_obs.Commands, c => c.StartsWith("Toggle", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(600, "not_found")]
    [InlineData(500, "launch_failed")]
    [InlineData(207, "launch_failed")]
    public async Task OBS_が断った理由(int code, string reason)
    {
        await Connected();
        _obs.Refuse["StartRecord"] = code;
        Assert.Equal(reason, await Press("record"));
    }

    [Fact]
    public async Task 一覧ごと替わる間は何も頼まず_終わってから取り直す()
    {
        await Connected();
        var before = _obs.Requests.Count;
        _obs.Tell("CurrentSceneCollectionChanging");
        await Until(() => Press("scene", "Talk") is { IsCompletedSuccessfully: true, Result: "busy" });
        before = _obs.Requests.Count;
        (_obs.Scenes[0], _obs.Scene) = ("Chat", "Chat");
        _obs.Tell("SceneCreated");
        _obs.Tell("SceneRemoved");
        await Task.Delay(50);
        Assert.Equal(before, _obs.Requests.Count);
        _obs.Tell("CurrentSceneCollectionChanged");
        await Until(() => _client.Status.Scenes is ["Chat", "Talk"] && Look("scene", "Chat").Lit);
    }

    [Fact]
    public async Task 名前の変更と増えた物で_一覧を取り直す()
    {
        await Connected();
        _obs.Mutes["Music"] = true;
        _obs.Mutes.Remove("Mic");
        _obs.Tell("InputNameChanged");
        await Until(() => _client.Status.Inputs is ["Desktop Audio", "Music"] && Look("mute", "Music").Lit);
        Assert.False(Look("mute", "Mic").Lit);
    }

    // ---- 時間

    [Fact]
    public async Task 配信の時間は始まった知らせから進み_つなぎ直している間も消えない()
    {
        await Connected();
        Assert.Equal(new ObsLook(false), Look("stream"));
        await Press("stream");
        await Until(() => Look("stream").Lit);
        Assert.Equal("0:00", Look("stream").Text);
        _clock.Advance(TimeSpan.FromMilliseconds(61_300));
        Assert.Equal(new ObsLook(true, "1:01", TimeSpan.FromMilliseconds(700)), Look("stream"));
        _obs.TellOutput("Stream", "RECONNECTING", false);
        _obs.TellOutput("Stream", "RECONNECTED", true);
        _obs.TellOutput("Stream", "STOPPING", false);
        _obs.TellOutput("Virtualcam", "STARTED", true); // ここまで読み終えた印
        await Until(() => Look("virtualCam").Lit);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal((true, "1:01:01"), (Look("stream").Lit, Look("stream").Text));
        _obs.TellOutput("Stream", "STOPPED", false);
        await Until(() => !Look("stream").Lit);
        Assert.Null(Look("stream").Text);
    }

    [Fact]
    public async Task 録画の一時停止の間は進まず_点かず_押すと止まる()
    {
        _obs["Record"] = true;
        _obs.RecordMs = 10_000;
        await Connected();
        Assert.Null(await Press("recordPause"));
        await Until(() => Look("recordPause").Lit);
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(new ObsLook(false, "0:10"), Look("record"));
        Assert.Null(await Press("recordPause"));
        await Until(() => Look("record").Lit);
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("0:12", Look("record").Text);

        // 一時停止の知らせは outputActive が偽で来る。それを「終わった」と読むと、止めるつもりの押下で始めてしまう
        await Press("recordPause");
        await Until(() => Look("recordPause").Lit);
        Assert.Null(await Press("record"));
        Assert.Equal(["PauseRecord", "ResumeRecord", "PauseRecord", "StopRecord"], _obs.Commands);
        await Until(() => Look("record").Text is null);
        Assert.Equal("launch_failed", await Press("recordPause"));
    }

    [Fact]
    public async Task 一時停止中につないでも_時間は止まったまま()
    {
        (_obs["Record"], _obs.Paused, _obs.RecordMs) = (true, true, 3_600_000);
        await Connected();
        _clock.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(new ObsLook(false, "1:00:00"), Look("record"));
        Assert.True(Look("recordPause").Lit);
    }

    // ---- 壊れた物と、秘密

    [Fact]
    public async Task 読めない枠と知らない種類は読み飛ばす()
    {
        await Connected();
        string[] bad =
        [
            "", "x", "null", "[]", "5", "{}", """{"op":"5"}""", """{"op":99,"d":{}}""", """{"op":5}""", """{"op":5,"d":[]}""", """{"op":5,"d":{"eventType":7}}""", """{"op":5,"d":{"eventType":"X"}}""",
            """{"op":5,"d":{"eventType":"StreamStateChanged"}}""", """{"op":5,"d":{"eventType":"RecordStateChanged","eventData":{"outputState":1,"outputActive":"yes"}}}""",
            """{"op":5,"d":{"eventType":"CurrentProgramSceneChanged","eventData":{"sceneName":"\ud800"}}}""", """{"op":5,"d":{"eventType":"InputMuteStateChanged","eventData":{"inputName":null,"inputMuted":1}}}""",
            """{"op":7}""", """{"op":7,"d":{"requestId":"no"}}""", """{"op":7,"d":{"requestId":3,"requestStatus":[]}}""", """{"op":0,"d":{}}""", """{"op":2,"d":{}}""", """{"op":1e999}""",
        ];
        foreach (var b in bad)
        {
            _obs.Raw(b);
        }

        Assert.Null(await Press("scene", "Talk"));
        await Until(() => Look("scene", "Talk").Lit);
        Assert.Equal((ObsLink.Connected, 1), (Link, _obs.Connects));
    }

    [Fact]
    public async Task パスワードと名前は_ログに出ない()
    {
        _obs.Password = Secret;
        _settings = _settings with { Password = "box:" + Secret };
        await Connected();
        await Press("scene", "Talk");
        await Press("mute", "Mic");
        await Press("scene", "ZqNoScene");
        Set(_settings with { Password = "box:ZqOther" });
        await Until(() => Link == ObsLink.AuthFailed);
        Assert.Equal(["obs connected", "obs auth failed"], Logs);
    }
}

/// <summary>DeskHub・PanelRunner とつないだ通し。</summary>
public sealed class ObsHubTests : IAsyncLifetime
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-obs-").FullName;
    private readonly FixedClock _clock = new();
    private readonly FakeObs _obs = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<(MessageType Type, string Json)> _sent = [];
    private readonly List<string> _logs = [];
    private readonly Channel<Frame> _in = Channel.CreateUnbounded<Frame>();
    private PanelRunner? _runner;
    private DeskHub _hub = null!;
    private ObsClient _client = null!;
    private Task _run = Task.CompletedTask, _session = Task.CompletedTask;

    public Task InitializeAsync()
    {
        var panel = Of(Button("stream", new ObsAction()), Button("talk", new ObsAction { Command = "scene", Name = "Talk" }), Button("bad", new ObsAction { Command = "scene" }),
            Button("both", new MultiAction { Steps = [new() { Action = new ObsAction { Command = "scene", Name = "Talk" } }, new() { Action = new ObsAction { Command = "record" } }] }),
            Button("panic", new AppAction { Command = "panic" }), Button("clock", new ObsAction()) with { Live = "clock" });
        void Log(string l)
        {
            lock (_logs)
            {
                _logs.Add(l);
            }
        }

        // 入力を送らないアプリが前面でも使える(入力の注入ではない)
        _hub = new DeskHub(new Settings { Panel = panel, BlockedApps = ["game.exe"], Obs = new() { Enabled = true } }, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock), new LateRunner(() => _runner!), new NoRunners(),
            new FakeKeys(), _clock, Log, () => "game.exe") { LiveEvery = TimeSpan.FromMinutes(5) }; // 見回りを待たずに届く
        _client = new ObsClient(_obs, () => _hub.Settings.Obs, _ => null, _clock, Log);
        _runner = new PanelRunner(() => _hub.Settings, new FakeOpener(), _hub.Keys, new FakeScripts(), () => "game.exe", _clock, Log, (_, _) => Task.CompletedTask) { Extras = new PanelExtras(Panic: () => _hub.SetPanicAsync(true), Obs: _client) };
        _hub.Attach(new DeskServices(Obs: _client));
        _run = Task.Run(() => _client.RunAsync(_stop.Token));
        _session = _hub.RunSessionAsync((type, payload, _) =>
        {
            lock (_sent)
            {
                _sent.Add((type, System.Text.Encoding.UTF8.GetString(payload.Span)));
            }

            return ValueTask.CompletedTask;
        }, _in.Reader, CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _in.Writer.TryComplete();
        await _session.WaitAsync(TimeSpan.FromSeconds(8));
        await _stop.CancelAsync();
        await _run.WaitAsync(TimeSpan.FromSeconds(5));
        _stop.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            await Task.Delay(10);
        }

        lock (_sent)
        {
            Assert.True(done(), what + "\n" + string.Join("\n", _sent.Select(s => s.Type + " " + s.Json)));
        }
    }

    private bool Sent(MessageType type, string part)
    {
        lock (_sent)
        {
            return _sent.Any(s => s.Type == type && s.Json.Contains(part, StringComparison.Ordinal));
        }
    }

    private void Press(string id, long pressId) => _in.Writer.TryWrite(new Frame((byte)MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(id, pressId))));

    /// <summary>ボタンの今の値(最後に送った物)。</summary>
    private JsonNode? Last(string part, string id)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == MessageType.ButtonLive).Select(s => JsonNode.Parse(s.Json)![part]?[id]).LastOrDefault(n => n is not null);
        }
    }

    [Fact]
    public async Task 押すと送り_点き_切れるとすぐ消え_その後は断る()
    {
        await Until(() => (bool?)Last("states", "talk") == false && (string?)Last("values", "stream") == "", "つながった知らせで「—」を消す");
        Press("stream", 1);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":1,\"ok\":true}") && (bool?)Last("states", "stream") == true && (string?)Last("values", "stream") == "0:00", "配信中に点く");
        Assert.NotEqual("0:00", (string?)Last("values", "clock")); // 選んである値を、時間で上書きしない
        Assert.True((bool?)Last("states", "clock"));

        _obs.Online = false;
        _obs.Drop();
        await Until(() => (bool?)Last("states", "stream") == false && (string?)Last("values", "stream") == "—", "切れたら消える");
        Press("talk", 2);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":2,\"ok\":false,\"reason\":\"obs_offline\"}"), "断る");
        lock (_logs)
        {
            Assert.Contains("button obs ok", _logs);
            Assert.Contains("button obs obs_offline", _logs);
            Assert.DoesNotContain(_logs, l => l.Contains("Talk", StringComparison.Ordinal));
        }

        Assert.Equal("button_obs", _hub.Recent.Items[0].Kind);
    }

    [Fact]
    public async Task 返事を待つ間も_非常停止のボタンが効き_その後の_OBS_は断る()
    {
        await Until(() => _client.Status.Link == ObsLink.Connected, "つながる");
        _obs.Silent.Add("StartStream");
        Press("stream", 1);
        await Until(() => _obs.Commands.Count == 1, "送る");
        Press("stream", 2);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":2,\"ok\":false,\"reason\":\"busy\"}"), "2 回目は busy");
        Press("panic", 3);
        await Until(() => _hub.Settings.Panic, "受け取りを止めない");
        Press("talk", 4);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":4,\"ok\":false,\"reason\":\"panic\"}"), "非常停止");
        Assert.Equal(["StartStream"], _obs.Commands);
        _obs.Drop();
    }

    [Fact]
    public async Task マルチの中は順に送り_手で壊した設定は送らない()
    {
        await Until(() => _client.Status.Link == ObsLink.Connected, "つながる");
        Press("both", 1);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":1,\"ok\":true}"), "まとめて");
        Assert.Equal(["SetCurrentProgramScene", "StartRecord"], _obs.Commands);
        Press("bad", 2);
        await Until(() => Sent(MessageType.ButtonResult, "{\"pressId\":2,\"ok\":false,\"reason\":\"not_found\"}"), "名前が無い");
        Assert.Equal(2, _obs.Commands.Count);
    }

    [Fact]
    public async Task 部品が無ければ_obs_offline_で_点かない()
    {
        var button = Button("s", new ObsAction());
        var s = new Settings { Panel = Of(button, Button("t", new ObsAction { Command = "scene", Name = "x" })) };
        var runner = new PanelRunner(() => s, new FakeOpener(), new FakeKeys(), new FakeScripts(), () => null, _clock, _ => { });
        Assert.Equal("obs_offline", (await runner.TryAsync("s", CancellationToken.None)).Reason);
        var live = LiveValues.Snapshot(s, _clock.UtcNow, new DeskServices());
        Assert.Equal([KeyValuePair.Create("s", "—")], live.Values);
        Assert.Equal([false, false], live.States.Values);
    }
}
