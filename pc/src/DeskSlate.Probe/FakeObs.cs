// 偽の OBS(メモリの中だけ。どこにもつながない): 名乗り(パスワードも)・状態・場面 2 つ・消音・配信・録画・リプレイ・仮想カメラを持ち、頼まれた物に obs-websocket 5.x の形で答えて知らせを送る。
// serve(端末の確かめ)と、Core・Link・Smoke の試験が同じ物を使う(試験のプロジェクトへはファイルの参照で入れている)。
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DeskSlate.Core;

namespace DeskSlate.Probe;

internal sealed class FakeObs(Action<string>? output = null) : IObsSocket
{
    private readonly Lock _lock = new();
    private readonly List<(string Type, string Data)> _requests = [];
    private readonly Dictionary<string, bool> _outputs = new(StringComparer.Ordinal) { ["Stream"] = false, ["Record"] = false, ["ReplayBuffer"] = false, ["VirtualCam"] = false };
    private Channel<string>? _line; // OBS から来る 1 件ずつ
    private int? _closeCode;
    private bool _identified;

    /// <summary>偽の OBS を開いているか。偽ならつながらない。</summary>
    public bool Online { get; set; } = true;

    /// <summary>空でなければ、名乗りにパスワードを求める。</summary>
    public string Password { get; set; } = "";

    /// <summary>名乗った後、この番号で閉じる。</summary>
    public int? KickCode { get; set; }

    public List<string> Scenes { get; } = ["Game", "Talk"];
    public string Scene { get; set; } = "Game";
    public Dictionary<string, bool> Mutes { get; } = new(StringComparer.Ordinal) { ["Mic"] = false, ["Desktop Audio"] = false };

    /// <summary>音の無い入力(消音を聞くと断る)。</summary>
    public List<string> Pictures { get; } = ["Camera"];
    public bool Paused { get; set; }
    public double StreamMs { get; set; }
    public double RecordMs { get; set; }

    /// <summary>答えない要求の種類。</summary>
    public HashSet<string> Silent { get; } = [];

    /// <summary>断る要求の種類 → 状態の番号。</summary>
    public Dictionary<string, int> Refuse { get; } = new(StringComparer.Ordinal);

    /// <summary>真の間、送る側は送り終わらない(詰まった線)。</summary>
    public bool Stuck { get; set; }

    /// <summary>偽なら、出力の要求には答えるだけで、変わった知らせを送らない(知らせの遅れ)。</summary>
    public bool Tells { get; set; } = true;

    public int Connects { get; private set; }
    public List<int> Ports { get; } = [];

    /// <summary>名乗りの中身(最後の 1 回)。</summary>
    public JsonObject? Identify { get; private set; }

    public bool this[string name]
    {
        get => _outputs[name];
        set => _outputs[name] = value;
    }

    /// <summary>受けた要求(新しい物が後ろ)。</summary>
    public IReadOnlyList<(string Type, string Data)> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>受けた要求のうち、読むだけ(Get)でない物。</summary>
    public IReadOnlyList<string> Commands => [.. Requests.Select(r => r.Type).Where(t => !t.StartsWith("Get", StringComparison.Ordinal))];

    public async Task<int?> RunAsync(int port, Action<Func<string, CancellationToken, Task>> opened, Action<string> onMessage, CancellationToken ct)
    {
        var line = Channel.CreateUnbounded<string>();
        lock (_lock)
        {
            Connects++;
            Ports.Add(port);
            if (!Online)
            {
                throw new IOException("偽の OBS は開いていない");
            }

            (_line, _closeCode, _identified) = (line, null, false);
        }

        opened(ReceiveAsync);
        Raw(new JsonObject
        {
            ["op"] = 0,
            ["d"] = new JsonObject
            {
                ["obsStudioVersion"] = "30.2.2", ["obsWebSocketVersion"] = "5.5.2", ["rpcVersion"] = 1,
                ["authentication"] = Password.Length == 0 ? null : new JsonObject { ["challenge"] = Challenge, ["salt"] = Salt },
            },
        });
        await foreach (var message in line.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            onMessage(message);
        }

        return _closeCode;
    }

    private const string Challenge = "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=", Salt = "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=";

    /// <summary>線を切る(OBS を閉じた)。</summary>
    public void Drop(int? code = null)
    {
        lock (_lock)
        {
            _closeCode = code;
            _line?.Writer.TryComplete();
        }
    }

    /// <summary>知らせを 1 つ送る。</summary>
    public void Tell(string type, JsonObject? data = null) => Raw(new JsonObject { ["op"] = 5, ["d"] = new JsonObject { ["eventType"] = type, ["eventIntent"] = 1, ["eventData"] = data } });

    public void TellOutput(string name, string state, bool active) => Tell(name + "StateChanged", new JsonObject { ["outputActive"] = active, ["outputState"] = "OBS_WEBSOCKET_OUTPUT_" + state });

    public void Raw(JsonNode message) => Raw(message.ToJsonString());

    /// <summary>1 件をそのままの文字で送る(壊れた物も)。</summary>
    public void Raw(string message)
    {
        lock (_lock)
        {
            _line?.Writer.TryWrite(message);
        }
    }

    private Task ReceiveAsync(string text, CancellationToken ct)
    {
        if (Stuck)
        {
            return Task.Delay(Timeout.Infinite, ct);
        }

        var root = JsonNode.Parse(text)!;
        var d = root["d"]!.AsObject();
        if ((int)root["op"]! == 1)
        {
            Identify = d;
            var secret = Hash(Hash(Password + Salt) + Challenge);
            if (Password.Length > 0 && (string?)d["authentication"] != secret)
            {
                Drop(4009);
                return Task.CompletedTask;
            }

            _identified = true;
            Raw(new JsonObject { ["op"] = 2, ["d"] = new JsonObject { ["negotiatedRpcVersion"] = 1 } });
            if (KickCode is { } code)
            {
                Drop(code);
            }

            return Task.CompletedTask;
        }

        if (!_identified)
        {
            Drop(4007); // 名乗る前に頼むのは決まり違反
            return Task.CompletedTask;
        }

        var (type, data) = ((string)d["requestType"]!, d["requestData"] as JsonObject);
        lock (_lock)
        {
            _requests.Add((type, data?.ToJsonString() ?? ""));
        }

        if (Silent.Contains(type))
        {
            return Task.CompletedTask;
        }

        var (status, reply, after) = Refuse.TryGetValue(type, out var refused) ? (refused, null, null) : Answer(type, data);
        Raw(new JsonObject
        {
            ["op"] = 7,
            ["d"] = new JsonObject
            {
                ["requestType"] = type, ["requestId"] = (string)d["requestId"]!,
                ["requestStatus"] = new JsonObject { ["result"] = status == 100, ["code"] = status }, ["responseData"] = reply,
            },
        });
        after?.Invoke();
        if (!type.StartsWith("Get", StringComparison.Ordinal))
        {
            output?.Invoke($"RUN obs {type} {(status == 100 ? "ok" : status.ToString(System.Globalization.CultureInfo.InvariantCulture))}"); // 名前は出さない
        }

        return Task.CompletedTask;
    }

    private (int Status, JsonObject? Reply, Action? After) Answer(string type, JsonObject? data)
    {
        (int, JsonObject?, Action?) Turn(string name, bool on)
        {
            if (_outputs[name] == on)
            {
                return (on ? 500 : 501, null, null);
            }

            return (100, null, () =>
            {
                if (!Tells)
                {
                    return;
                }

                (_outputs[name], Paused) = (on, name != "Record" && Paused);
                var told = name == "VirtualCam" ? "Virtualcam" : name;
                TellOutput(told, on ? "STARTING" : "STOPPING", false);
                TellOutput(told, on ? "STARTED" : "STOPPED", on);
            });
        }

        (int, JsonObject?, Action?) Pause(bool on) => !_outputs["Record"] ? (501, null, null) : Paused == on ? (on ? 502 : 503, null, null)
            : (100, null, () =>
            {
                Paused = on;
                TellOutput("Record", on ? "PAUSED" : "RESUMED", !on);
            });

        var input = (string?)data?["inputName"] ?? "";
        switch (type)
        {
            case "GetStreamStatus":
                return (100, new JsonObject { ["outputActive"] = _outputs["Stream"], ["outputDuration"] = StreamMs }, null);
            case "GetRecordStatus":
                return (100, new JsonObject { ["outputActive"] = _outputs["Record"], ["outputPaused"] = Paused, ["outputDuration"] = RecordMs }, null);
            case "GetReplayBufferStatus":
                return (100, new JsonObject { ["outputActive"] = _outputs["ReplayBuffer"] }, null);
            case "GetVirtualCamStatus":
                return (100, new JsonObject { ["outputActive"] = _outputs["VirtualCam"] }, null);
            case "GetSceneList":
                return (100, new JsonObject { ["currentProgramSceneName"] = Scene, ["scenes"] = new JsonArray([.. Scenes.Select((s, i) => new JsonObject { ["sceneIndex"] = i, ["sceneName"] = s })]) }, null);
            case "GetInputList":
                return (100, new JsonObject { ["inputs"] = new JsonArray([.. Mutes.Keys.Concat(Pictures).Select(n => new JsonObject { ["inputName"] = n })]) }, null);
            case "GetInputMute":
                return Mutes.TryGetValue(input, out var muted) ? (100, new JsonObject { ["inputMuted"] = muted }, null) : (Pictures.Contains(input) ? 604 : 600, null, null);
            case "SetInputMute":
                if (!Mutes.ContainsKey(input))
                {
                    return (600, null, null);
                }

                Mutes[input] = (bool)data!["inputMuted"]!;
                return (100, null, () => Tell("InputMuteStateChanged", new JsonObject { ["inputName"] = input, ["inputMuted"] = Mutes[input] }));
            case "SetCurrentProgramScene":
                if ((string?)data?["sceneName"] is not { } scene || !Scenes.Contains(scene))
                {
                    return (600, null, null);
                }

                Scene = scene;
                return (100, null, () => Tell("CurrentProgramSceneChanged", new JsonObject { ["sceneName"] = scene }));
            case "PauseRecord":
                return Pause(true);
            case "ResumeRecord":
                return Pause(false);
            case "SaveReplayBuffer":
                return _outputs["ReplayBuffer"] ? (100, null, () => _ = SavedAsync()) : (501, null, null);
        }

        foreach (var name in _outputs.Keys)
        {
            if (type == "Start" + name || type == "Stop" + name)
            {
                return Turn(name, type.StartsWith("Start", StringComparison.Ordinal));
            }
        }

        return (204, null, null);
    }

    /// <summary>リプレイを書き終えた知らせ。本物と同じく、頼まれてから少し後に、保存先のパスを付けて来る。</summary>
    private async Task SavedAsync()
    {
        await Task.Delay(300).ConfigureAwait(false);
        if (Tells)
        {
            Tell("ReplayBufferSaved", new JsonObject { ["savedReplayPath"] = @"C:\Videos\sample-replay.mkv" });
        }
    }

    private static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
