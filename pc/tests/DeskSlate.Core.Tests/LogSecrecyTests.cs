// AC-37(FR-31・INV-11): 6 種の動作を 1 回ずつ通し、捕まえたログの全文に中身が出ないことを確かめる。
// App(AppHost)と同じく、DeskHub・PanelRunner・ScanService・PhotoReceiver・DashboardService に 1 本のログを渡す。口は全部偽(注入・クリップボード・起動・ネットに触らない)。
// ボタンだけ・監視だけの検査は PanelRunnerTests と MonitorTests にある。ここは全部を 1 つのログに通す。
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class LogSecrecyTests : IDisposable
{
    // 決まった文とぶつからない印(どれもログの定型文に出てこない綴り)
    private const string ScriptName = "ZqScriptMark.ps1";
    private const string OutputMark = "ZqOutputMark";
    private const string TypedMark = "ZqTypedMark";
    private const string ClipMark = "ZqClipMark";
    private const string PhotoMark = "ZqPhotoMark";
    private const string MonitorUrl = "https://example.com/zq?token=abc";

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-logs-").FullName;
    private readonly TempScript _script = new(ScriptName);
    private readonly FixedClock _clock = new();
    private readonly FakeKeys _keys = new();
    private readonly FakeScripts _scripts = new() { ExitAtOnce = true, OutputHead = OutputMark };
    private readonly FakeClipboard _clipboard = new();
    private readonly List<string> _log = [];
    private readonly List<string> _trace = [];
    private readonly List<(MessageType Type, string Json)> _sent = [];

    public void Dispose()
    {
        _script.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void Log(string line)
    {
        lock (_log)
        {
            _log.Add(line);
        }
    }

    private PanelRunner? _runner;

    private DeskHub Hub(Settings settings)
    {
        var none = new NoRunners();
        var hub = new DeskHub(settings with { PhotoDir = Path.Combine(_dir, "photos") }, new SettingsStore(Path.Combine(_dir, "settings.json"), _clock),
            new LateRunner(() => _runner!), none, _keys, _clock, Log, () => "notepad.exe");
        _runner = new PanelRunner(() => hub.Settings, new FakeOpener(), hub.Keys, _scripts, () => "notepad.exe", _clock, Log, (_, _) => Task.CompletedTask);
        hub.Attach(new DeskServices(
            Scan: new ScanService(hub.Keys, _clipboard, () => hub.Settings, Log, (_, _) => Task.CompletedTask),
            Photo: new PhotoReceiver(() => hub.Settings, _clipboard, _clock, Log)));
        hub.Trace += t =>
        {
            lock (_trace)
            {
                _trace.Add(t);
            }
        };
        return hub;
    }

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

    private ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((type, Encoding.UTF8.GetString(payload.Span)));
        }

        return ValueTask.CompletedTask;
    }

    private static Frame Json<T>(MessageType type, T msg) => new((byte)type, MessageJson.Serialize(msg));

    private bool Logged(string line)
    {
        lock (_log)
        {
            return _log.Contains(line);
        }
    }

    [Fact]
    public async Task AC37_スクリプト_キー_打ち込み_クリップボード_写真_監視を通してもログに中身が出ない()
    {
        // スクリプトとキー(ボタンから)
        var panel = Of(Button("script", _script.Approved(), "スクリプト"), Button("keys", Keys("ctrl+shift+PrintScreen", "NumMultiply"), "キー"));
        await Session(Hub(new Settings { Panel = panel, AllowKeyActions = true, AllowScriptActions = true }),
            Json(MessageType.ButtonPress, new ButtonPressMsg("script", 1)),
            Json(MessageType.ButtonPress, new ButtonPressMsg("keys", 2)));
        for (var i = 0; i < 250 && !Logged("button script ok exit=0"); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(Logged("button script ok exit=0"), string.Join("\n", _log.Concat(_trace)));

        Assert.Contains(_runner!.Recent, r => r.OutputHead == OutputMark); // 出力は実行の記録(画面)にだけ残る

        // 打ち込みとクリップボード(読み取りから。どちらにするかは PC 側の設定)
        await Session(Hub(new Settings()), Json(MessageType.ScanText, new ScanTextMsg(1, "QR_CODE", TypedMark)));
        await Session(Hub(new Settings { ScanMode = "clipboard" }), Json(MessageType.ScanText, new ScanTextMsg(2, "QR_CODE", ClipMark)));

        // 写真(中身に印を入れた JPEG もどき)
        byte[] photo = [0xFF, 0xD8, 0xFF, 0xE0, .. Encoding.ASCII.GetBytes(PhotoMark)];
        var sha = Convert.ToHexStringLower(SHA256.HashData(photo));
        var chunk = new byte[8 + photo.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, 7);
        photo.CopyTo(chunk, 8);
        await Session(Hub(new Settings()),
            Json(MessageType.PhotoBegin, new PhotoBeginMsg(7, photo.Length, sha)),
            new Frame((byte)MessageType.PhotoChunk, chunk),
            Json(MessageType.PhotoEnd, new PhotoEndMsg(7)));

        // 監視(URL の ? より後ろに token)
        var http = new MonitorDef { Id = "h", Name = "サイト", Type = "http", Url = MonitorUrl, IntervalSec = 10, FailThreshold = 1 };
        using var rig = new DashRig(new Settings { Monitors = [http] });
        rig.Probes.Results["サイト"] = new(false, "status 503");
        rig.Service.MonitorTick(CancellationToken.None);

        // 偽の口には中身が届いた(届いていなければ、ログに出ないのは当たり前で検査にならない)
        Assert.Contains(_scripts.Started, c => c.Args.Append(c.FileName).Any(a => a.Contains(ScriptName, StringComparison.Ordinal)));
        Assert.Equal([ClipMark], _clipboard.Texts);
        Assert.Equal(photo, File.ReadAllBytes(Directory.EnumerateFiles(Path.Combine(_dir, "photos")).Single()));
        Assert.True(_keys.Calls.Count > TypedMark.Length, "打ち込みとキーの注入が偽の口に届いていない");

        // 動作ごとの「種類と結果」の行はある
        List<string> all;
        lock (_log)
        {
            all = [.. _log, .. rig.Logs];
        }

        foreach (var line in new[] { "button script ok exit=0", "button keys ok", $"scan type ok chars={TypedMark.Length}", $"scan clipboard ok chars={ClipMark.Length}", $"photo saved bytes={photo.Length}" })
        {
            Assert.Contains(line, all);
        }

        Assert.Contains(all, l => l.Contains("サイト", StringComparison.Ordinal) && l.Contains("status 503", StringComparison.Ordinal));

        // 中身は 1 つも出ない
        var text = string.Join("\n", all);
        string[] secrets =
        [
            _script.Path, ScriptName, Path.GetDirectoryName(_script.Path)!, OutputMark,
            "PrintScreen", "NumMultiply", "shift",
            TypedMark, ClipMark, PhotoMark, sha,
            "token=abc", "example.com",
        ];
        foreach (var s in secrets)
        {
            Assert.False(text.Contains(s, StringComparison.OrdinalIgnoreCase), $"ログに「{s}」が出た:\n{text}");
        }

        // Probe の serve が標準出力に出す Trace も同じ(ログのファイルには入らないが、画面に残る)
        string trace;
        lock (_trace)
        {
            trace = string.Join("\n", _trace);
        }

        foreach (var s in secrets)
        {
            Assert.False(trace.Contains(s, StringComparison.OrdinalIgnoreCase), $"Trace に「{s}」が出た:\n{trace}");
        }
    }
}
