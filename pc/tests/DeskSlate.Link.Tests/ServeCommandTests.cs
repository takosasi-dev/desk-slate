// Probe の serve を通しで確かめる: 127.0.0.1 の空いたポートで待ち、偽の端末でペアリング(標準入力の 6 桁)→ Hello → Features、
// f mixer → Features と MixerSet の Reject、p → Features と Notice(panic)、ButtonPress の panic、q で Bye。Phase 2 の --sample-panel と k s w b e(3 ページ目の 7 種・ButtonLive・ShowTab・ShowPage(force) と o も)、Phase 3〜5 の偽の音・パッド・読み取り・写真と a m、Phase 6〜7 の --sample-dashboard --sensors --quake-file と r も通す。
// 出力の行の形(報告に書く物)をここで裏付ける。データは一時フォルダ(DESKSLATE_DATA_DIR をこのテストの間だけ差し替える)。偽の実行器なので何も開かず注入しない。
using System.Security.Cryptography;
using System.Threading.Channels;
using DeskSlate.Core;
using DeskSlate.Probe;

namespace DeskSlate.Link.Tests;

public sealed class ServeCommandTests
{
    private sealed class LineReader(ChannelReader<string> lines) : TextReader
    {
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
            await lines.WaitToReadAsync(cancellationToken) && lines.TryRead(out var line) ? line : null;
    }

    private sealed class LineWriter : TextWriter
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();

        public List<string> All { get; } = [];

        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value)
        {
            lock (All)
            {
                All.Add(value ?? "");
            }

            _lines.Writer.TryWrite(value ?? "");
        }

        /// <summary>prefix で始まる行が来るまで読む(既定 5 秒)。</summary>
        public async Task<string> WaitAsync(string prefix, int seconds = 5)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            while (true)
            {
                string line;
                try
                {
                    line = await _lines.Reader.ReadAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    throw new Xunit.Sdk.XunitException($"「{prefix}」の行が来ない。来た行:\n{string.Join("\n", All)}");
                }

                if (line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return line;
                }
            }
        }
    }

    [Fact]
    public async Task serve_の通し()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: "notepad.exe"), new LineReader(input.Reader), output, CancellationToken.None);
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal("STATE panic=off foreground=notepad.exe devices=0", await output.WaitAsync("STATE "));
            await output.WaitAsync("PAIRING OPEN 120");

            // ペアリング: 端末に出る 6 桁を標準入力に入れる
            const string deviceId = "6f1c2d4e-0000-4000-8000-000000000009";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                var code = PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce));
                Assert.Equal($"PAIRING CODE {code}", await output.WaitAsync("PAIRING CODE "));
                await input.Writer.WriteAsync(code);
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                await output.WaitAsync("CONNECTED usb");
                Assert.Equal("SENT Features panel=true mixer=true dashboard=true scan=true pad=true panic=false", await output.WaitAsync("SENT Features"));
                await HubOverLinkTests.NextAsync(d, MessageType.Features);

                await input.Writer.WriteAsync("f mixer");
                Assert.Equal("SENT Features panel=true mixer=false dashboard=true scan=true pad=true panic=false", await output.WaitAsync("SENT Features"));
                await output.WaitAsync("FEATURE mixer off");
                await d.SendAsync(MessageType.MixerSet, MessageJson.Serialize(new MixerSetMsg("master", Volume: 10)));
                await output.WaitAsync("RECV MixerSet reject disabled");
                await output.WaitAsync("SENT Reject forType=0x61 reason=disabled");

                await input.Writer.WriteAsync("p");
                Assert.EndsWith("panic=true", await output.WaitAsync("SENT Features"), StringComparison.Ordinal);
                await output.WaitAsync("SENT Notice panic=true");
                await output.WaitAsync("PANIC on");
                await d.SendAsync(MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg("b-secret", 4)));
                await output.WaitAsync("RECV ButtonPress reject panic");
                await output.WaitAsync("SENT ButtonResult ok=false reason=panic");

                await input.Writer.WriteAsync("f camera");
                await output.WaitAsync("ERROR unknown command");
                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
                await output.WaitAsync("DISCONNECTED");
            }

            Assert.Equal("BYE", output.All[^1]);
            Assert.DoesNotContain(output.All, l => l.Contains("b-secret", StringComparison.Ordinal)); // INV-11: 中身の文字は出さない
            var saved = new SettingsStore(Path.Combine(dir.Path, "settings.json"), SystemClock.Instance).Load().Settings;
            Assert.True(saved.Panic);
            Assert.False(saved.Features.Mixer);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Fact]
    public async Task serve_の見本のパネルと_Phase_2_の命令()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: "notepad.exe", SamplePanel: true), new LineReader(input.Reader), output, CancellationToken.None);
            Assert.Equal("SAMPLE panel pages=10 buttons=61", await output.WaitAsync("SAMPLE "));
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await output.WaitAsync("PAIRING OPEN");

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000a";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE "); // 出る前に入れると、番号ではなく命令として読まれる
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var pressId = 0L;
                async Task Press(string buttonId, bool? longPress = null) => await d.SendAsync(MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(buttonId, ++pressId, longPress)));

                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                await output.WaitAsync("SENT Features");
                // アプリのアイコン付きボタンの絵は、並びより先に 1 回([印 8 バイト][PNG])
                Assert.StartsWith("SENT ButtonArt bytes=", await output.WaitAsync("SENT ButtonArt"), StringComparison.Ordinal);
                Assert.Equal("SENT PanelLayout pages=10 buttons=65", await output.WaitAsync("SENT PanelLayout")); // 固定の s-mic が、ほかの 4 ページにも入る
                var art = (await HubOverLinkTests.NextAsync(d, MessageType.ButtonArt)).Payload.ToArray();
                var layout = MessageJson.Deserialize<PanelLayoutMsg>((await HubOverLinkTests.NextAsync(d, MessageType.PanelLayout)).Payload.Span);
                Assert.Equal(["sample-p1", "sample-p2", "sample-p3", "sample-p4", "sample-p5", "sample-p6", "sample-p7", "sample-p8", "sample-f1", "sample-f2"], layout.Pages.Select(p => p.Id));
                Assert.Equal(["sample-p2", "sample-p3", "sample-p4", "sample-p6", "sample-f2"], layout.Pages.Where(p => p.Buttons.Any(b => b is { Id: "s-mic", Row: 1, Col: 0 })).Select(p => p.Id)); // 2 行 1 列目の空いているページ
                var notepad = layout.Pages[3].Buttons.Single(b => b.Id == "s-notepad");
                Assert.Equal(Convert.ToHexStringLower(art[..8]), notepad.Art);
                Assert.Equal([0x89, 0x50, 0x4E, 0x47], art[8..12]); // PNG
                Assert.Null(notepad.Icon); // 記号の exe は送らない
                Assert.Equal(new PanelButton("s-mute", 0, 1, "消音する", "blue", "volumeUp", OnLabel: "消音中", OnColor: "red", OnIcon: "mute"), layout.Pages[3].Buttons.Single(b => b.Id == "s-mute"));
                // つないだ直後はボタンに出す値と状態を全部送る(時計・マイクの消音・cpu・memory・曲の題・全体の消音、状態は消音・曲・動いているアプリ)
                var live = MessageJson.Deserialize<ButtonLiveMsg>((await HubOverLinkTests.NextAsync(d, MessageType.ButtonLive)).Payload.Span);
                Assert.Equal(["s-balance", "s-balance-gone", "s-balance-web", "s-count", "s-dial", "s-dial-app", "s-dial-gone", "s-mic", "s-mute", "s-noodle", "s-page", "s-song", "s-tab", "s-tea", "s-voice", "s-volume", "s-watch", "s-web"], live.Values.Keys.Order(StringComparer.Ordinal));
                Assert.Equal("ON", live.Values["s-mic"]);
                Assert.Equal("Sample Song", live.Values["s-song"]);
                Assert.Equal(["s-notepad", "s-obs-game", "s-song"], live.States!.Where(x => x.Value).Select(x => x.Key).Order(StringComparer.Ordinal)); // ほかは消えている
                // 再生中の曲(偽): 絵を先に、変わった時だけ
                await output.WaitAsync("SENT NowPlayingArt bytes=");
                await output.WaitAsync("SENT NowPlaying playing=true art=true");

                await Press("s-url");
                await output.WaitAsync("RUN open kind=url");
                await output.WaitAsync("SENT ButtonResult ok=true");
                await Press("s-missing");
                await output.WaitAsync("SENT ButtonResult ok=false reason=not_found");

                await Press("s-keys"); // 既定はキーの動作がオフ
                await output.WaitAsync("SENT ButtonResult ok=false reason=disabled");
                await input.Writer.WriteAsync("k");
                await output.WaitAsync("ALLOW keys on");
                await Press("s-keys");
                await output.WaitAsync("RUN keys inputs=6");
                await output.WaitAsync("SENT ButtonResult ok=true");
                await Press("s-media");
                await output.WaitAsync("RUN media");

                await input.Writer.WriteAsync("b notepad.exe");
                await output.WaitAsync("BLOCKED notepad.exe on");
                await Press("s-keys");
                await output.WaitAsync("SENT ButtonResult ok=false reason=blocked_app");
                await input.Writer.WriteAsync("b notepad.exe");
                await output.WaitAsync("BLOCKED notepad.exe off");

                await input.Writer.WriteAsync("s");
                await output.WaitAsync("ALLOW scripts on");
                await Press("s-script");
                await output.WaitAsync("RUN script");
                await output.WaitAsync("SENT ButtonResult ok=true");
                await input.Writer.WriteAsync("e");
                await output.WaitAsync("SAMPLE edited");
                await Press("s-script");
                await output.WaitAsync("SENT ButtonResult ok=false reason=not_approved");

                await input.Writer.WriteAsync("w code.exe");
                await output.WaitAsync("FOREGROUND code.exe");
                await output.WaitAsync("SENT ShowPage");
                Assert.Equal("sample-p2", MessageJson.Deserialize<ShowPageMsg>((await HubOverLinkTests.NextAsync(d, MessageType.ShowPage)).Payload.Span).PageId);
                await input.Writer.WriteAsync("w editor.exe"); // 離れたら戻す決まり
                await output.WaitAsync("SENT ShowPage back=true");
                Assert.Equal(new ShowPageMsg("sample-p6", Back: true), MessageJson.Deserialize<ShowPageMsg>((await HubOverLinkTests.NextAsync(d, MessageType.ShowPage)).Payload.Span));
                await input.Writer.WriteAsync("w -");
                await output.WaitAsync("FOREGROUND unknown");
                await Press("s-keys");
                await output.WaitAsync("SENT ButtonResult ok=false reason=blocked_app");

                await Press("gone");
                await output.WaitAsync("SENT ButtonResult ok=false reason=unknown_button");
                await output.WaitAsync("SENT PanelLayout pages=10 buttons=65");

                // 2026-11-26 の 7 種(3 ページ目)。前面は不明のまま
                await Press("s-text"); // 文字を打つは入力を送らないアプリ(不明)で断る
                await output.WaitAsync("SENT ButtonResult ok=false reason=blocked_app");
                await input.Writer.WriteAsync("w notepad.exe");
                await output.WaitAsync("FOREGROUND notepad.exe");
                await Press("s-text");
                await output.WaitAsync("RUN type chars=1");
                await output.WaitAsync("RUN keys inputs=2"); // 改行は Enter
                await output.WaitAsync("SENT ButtonResult ok=true");

                await Press("s-page");
                await output.WaitAsync("SENT ShowPage force=true");
                var show = MessageJson.Deserialize<ShowPageMsg>((await HubOverLinkTests.NextAsync(d, MessageType.ShowPage)).Payload.Span);
                Assert.Equal(new ShowPageMsg("sample-p1", true), show);
                await output.WaitAsync("SENT ButtonResult ok=true");

                await Press("s-mic");
                await output.WaitAsync("RUN mic muted=true");
                await Press("s-volume");
                await output.WaitAsync("RUN audio master volume=75");
                await Press("s-tab");
                await output.WaitAsync("SENT ShowTab tab=mixer");
                Assert.Equal("mixer", MessageJson.Deserialize<ShowTabMsg>((await HubOverLinkTests.NextAsync(d, MessageType.ShowTab)).Payload.Span).Tab);

                Assert.True(layout.Pages.SelectMany(p => p.Buttons).Single(b => b.Id == "s-lock").Long);
                await Press("s-lock", true); // 既定は電源の動作がオフ
                await output.WaitAsync("SENT ButtonResult ok=false reason=disabled");
                await input.Writer.WriteAsync("o");
                await output.WaitAsync("ALLOW power on");
                await Press("s-lock"); // 長く押した時だけ動くボタン: 短い押下では動かない
                await output.WaitAsync("SENT ButtonResult ok=false reason=long_press");
                await Press("s-lock", true);
                await output.WaitAsync("RUN power lock");
                await output.WaitAsync("SENT ButtonResult ok=true");

                await Press("s-toggle"); // A を実行して On にし、B の見た目で並びを送り直す
                await output.WaitAsync("RUN media");
                await output.WaitAsync("SENT PanelLayout pages=10 buttons=65");
                var toggled = MessageJson.Deserialize<PanelLayoutMsg>((await HubOverLinkTests.NextAsync(d, MessageType.PanelLayout)).Payload.Span);
                Assert.Equal("red", toggled.Pages[2].Buttons.Single(b => b.Id == "s-toggle").Color);
                await output.WaitAsync("SENT ButtonResult ok=true");

                await Press("s-multi");
                await output.WaitAsync("RUN keys inputs=4");
                await output.WaitAsync("RUN media");
                await output.WaitAsync("SENT ButtonResult ok=true");

                // 目玉の 4 機能(4 ページ目と新しいメッセージ)。前面は notepad.exe、キーの動作はオン
                await Press("s-notepad"); // 窓があれば起動せずに前へ出す(偽)
                await output.WaitAsync("RUN focus");
                await output.WaitAsync("SENT ButtonResult ok=true");
                await d.SendAsync(MessageType.MediaCommand, MessageJson.Serialize(new MediaCommandMsg("next")));
                await output.WaitAsync("RECV MediaCommand allow next");
                await output.WaitAsync("RUN media");
                await d.SendAsync(MessageType.TextSend, MessageJson.Serialize(new TextSendMsg(1, "ab", "type")));
                await output.WaitAsync("RUN type chars=1");
                await output.WaitAsync("SENT TextResult ok=true");
                await d.SendAsync(MessageType.TextSend, MessageJson.Serialize(new TextSendMsg(2, "ab", "type", Enter: true))); // Enter は既定で断る
                await output.WaitAsync("SENT TextResult ok=false reason=disabled");
                await d.SendAsync(MessageType.TextSend, MessageJson.Serialize(new TextSendMsg(3, "ab", "clipboard")));
                await output.WaitAsync("RUN clipboard text len=2");
                await output.WaitAsync("SENT TextResult ok=true");
                await d.SendAsync(MessageType.ClipboardGet, MessageJson.Serialize(new ClipboardGetMsg(4))); // 読むのは既定で断る
                await output.WaitAsync("SENT ClipboardText ok=false reason=disabled");
                await input.Writer.WriteAsync("c");
                Assert.Equal("SENT Features panel=true mixer=true dashboard=true scan=true pad=true typeText=true clipRead=true panic=false", await output.WaitAsync("SENT Features"));
                await output.WaitAsync("ALLOW clipread on");
                await d.SendAsync(MessageType.ClipboardGet, MessageJson.Serialize(new ClipboardGetMsg(5)));
                await output.WaitAsync("RUN clipboard read");
                await output.WaitAsync("SENT ClipboardText ok=true");
                await input.Writer.WriteAsync("n");
                await output.WaitAsync("MEDIA playing=false");
                await output.WaitAsync("SENT NowPlaying playing=false art=true");

                await Press("s-panic");
                await output.WaitAsync("SENT Notice panic=true");
                await output.WaitAsync("SENT ButtonResult ok=true");
                await Press("s-panic"); // 非常停止の間も押せる
                await output.WaitAsync("SENT ButtonResult ok=true");
                await Press("s-tab");
                await output.WaitAsync("SENT ButtonResult ok=false reason=panic");

                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            // INV-11: ラベル・URL・スクリプトの場所・打つ文字を出さない(LOG の行も含む)
            Assert.DoesNotContain(output.All, l => l.Contains("example.com", StringComparison.Ordinal) || l.Contains("sample.ps1", StringComparison.Ordinal) || l.Contains("見本", StringComparison.Ordinal)
                || l.Contains("おはよう", StringComparison.Ordinal) || l.Contains("消音を戻す", StringComparison.Ordinal)
                || l.Contains("Sample Song", StringComparison.Ordinal) || l.Contains("Sample Artist", StringComparison.Ordinal) || l.Contains("Sample clipboard", StringComparison.Ordinal)
                || l.Contains("notepad.exe\"", StringComparison.Ordinal) || l.Contains(@"System32\notepad", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(output.All, l => l == "LOG button script ok exit=0" || l.EndsWith("button script ok exit=0", StringComparison.Ordinal));
            var saved = new SettingsStore(Path.Combine(dir.Path, "settings.json"), SystemClock.Instance).Load().Settings;
            Assert.True(saved.AllowKeyActions && saved.AllowScriptActions && saved.AllowPowerActions && saved.Panic);
            Assert.True(((ToggleAction)saved.Panel.Find("s-toggle")!.Value.Button.Action).On); // トグルの On は保存する
            Assert.Empty(saved.BlockedApps);
            Assert.Equal(ScriptStatus.Changed, ScriptApproval.StatusOf((ScriptAction)saved.Panel.Find("s-script")!.Value.Button.Action));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    /// <summary>2026-12-24 の動作(つまみ・タイマー・カウンター・音・フォルダ・出力先・せき払い・閉じる)が、TLS の接続ごしに往復する。</summary>
    [Fact]
    public async Task serve_のつまみ_タイマー_音_フォルダ()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: "notepad.exe", SamplePanel: true), new LineReader(input.Reader), output, CancellationToken.None);
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await output.WaitAsync("PAIRING OPEN");

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000d";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE ");
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var pressId = 0L;
                var waiting = new List<Frame>(); // 先に届いた別の種類も、捨てずに取っておく(値と結果は、どちらが先でもよい)
                async Task<T> Next<T>(MessageType type)
                {
                    for (var i = 0; ; i++)
                    {
                        while (i == waiting.Count)
                        {
                            var read = await d.ReadAsync() ?? throw new Xunit.Sdk.XunitException($"{type} を待っていたが閉じられた");
                            if (read.Type == (byte)MessageType.Ping)
                            {
                                await d.SendAsync(MessageType.Pong, Messages.Pong(Messages.ParsePing(read.Payload.Span), 0)); // 返さないと 5 秒で閉じられる
                                continue;
                            }

                            waiting.Add(read);
                        }

                        if (waiting[i].Type == (byte)type)
                        {
                            var f = waiting[i];
                            waiting.RemoveAt(i);
                            return MessageJson.Deserialize<T>(f.Payload.Span);
                        }
                    }
                }

                async Task<string?> Press(string buttonId, bool? longPress = null)
                {
                    await d.SendAsync(MessageType.ButtonPress, MessageJson.Serialize(new ButtonPressMsg(buttonId, ++pressId, longPress)));
                    var r = await Next<ButtonResultMsg>(MessageType.ButtonResult);
                    Assert.Equal(pressId, r.PressId);
                    return r.Ok ? null : r.Reason;
                }

                // ボタンの値が、その形になるまで読む(1 秒ごとに、変わった物だけ届く)
                async Task Live(Func<ButtonLiveMsg, bool> until)
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    while (!until(await Next<ButtonLiveMsg>(MessageType.ButtonLive).WaitAsync(limit.Token)))
                    {
                    }
                }

                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                var layout = await Next<PanelLayoutMsg>(MessageType.PanelLayout);
                Assert.Equal(["sample-f1", "sample-f2"], layout.Pages.Where(p => p.Folder == true).Select(p => p.Id));
                var desk = layout.Pages.Single(p => p.Id == "sample-p5").Buttons.ToDictionary(b => b.Id);
                Assert.Equal(["s-dial", "s-dial-app", "s-dial-gone"], desk.Values.Where(b => b.Dial == true).Select(b => b.Id));
                Assert.True(desk["s-cough"].Hold);
                Assert.True(desk["s-tea"].Long);

                var first = await Next<ButtonLiveMsg>(MessageType.ButtonLive);
                Assert.Equal((70, 80, -1), (first.Levels!["s-dial"], first.Levels["s-dial-app"], first.Levels["s-dial-gone"]));
                Assert.Equal(("0:05", "3:00", "0:00", "0"), (first.Values["s-tea"], first.Values["s-noodle"], first.Values["s-watch"], first.Values["s-count"]));

                // つまみ: なぞると PC の音量が動き、新しい値が戻る。押すと消音。居ないアプリは断る
                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-dial", 30)));
                await output.WaitAsync("RUN audio master volume=30");
                await Live(m => m.Levels?.GetValueOrDefault("s-dial", -9) == 30);
                Assert.Null(await Press("s-dial"));
                await output.WaitAsync("RUN audio master muted=true");
                await Live(m => m.States?.GetValueOrDefault("s-dial") == true);
                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-dial-gone", 30)));
                Assert.Equal(new RejectMsg((int)MessageType.DialSet, Reasons.NotFound), await Next<RejectMsg>(MessageType.Reject));

                // キーのつまみ: なぞった数だけキーを送り(上と下で別のキー)、押すと決めたキー。軽く押す時のキーが無ければ、何も送らずに成功
                Assert.True(layout.Pages.Single(p => p.Id == "sample-p6").Buttons.Where(b => b.Id != "s-mic").All(b => b.Turn == true && b.Dial is null)); // s-mic は、固定でほかのページから来る
                await d.SendAsync(MessageType.DialTurn, MessageJson.Serialize(new DialTurnMsg("s-zoom", 2)));
                Assert.Equal(new RejectMsg((int)MessageType.DialTurn, Reasons.Disabled), await Next<RejectMsg>(MessageType.Reject)); // 既定では、キーを送らない
                await input.Writer.WriteAsync("k");
                await output.WaitAsync("ALLOW keys on");
                await d.SendAsync(MessageType.DialTurn, MessageJson.Serialize(new DialTurnMsg("s-zoom", 2)));
                await output.WaitAsync("RUN keys inputs=4");
                await output.WaitAsync("RUN keys inputs=4");
                await d.SendAsync(MessageType.DialTurn, MessageJson.Serialize(new DialTurnMsg("s-jog", -1)));
                await output.WaitAsync("RUN keys inputs=2");
                Assert.Null(await Press("s-undo"));
                await d.SendAsync(MessageType.DialTurn, MessageJson.Serialize(new DialTurnMsg("s-dial", 1)));
                Assert.Equal(new RejectMsg((int)MessageType.DialTurn, Reasons.UnknownButton), await Next<RejectMsg>(MessageType.Reject));

                // タイマー: 走ると残りの割合が付き、終わると音が鳴って知らせが来る。もう一度押すと初めに戻る
                Assert.Null(await Press("s-tea"));
                await Live(m => m.Levels?.GetValueOrDefault("s-tea", -9) is > 0 and <= 100);
                Assert.Equal(new TimerDoneMsg("s-tea"), await Next<TimerDoneMsg>(MessageType.TimerDone).WaitAsync(TimeSpan.FromSeconds(15)));
                await output.WaitAsync("RUN sound start volume=100 loop=false device=default");
                Assert.Null(await Press("s-tea"));
                await Live(m => m.Values.GetValueOrDefault("s-tea") == "0:05");

                Assert.Null(await Press("s-count"));
                Assert.Null(await Press("s-count"));
                await Live(m => m.Values.GetValueOrDefault("s-count") == "2");
                Assert.Null(await Press("s-count", longPress: true));
                await Live(m => m.Values.GetValueOrDefault("s-count") == "0");

                // 音: もう一度押すと止まる。くり返しは、全部止めるボタンで止まる
                Assert.Null(await Press("s-loop"));
                await output.WaitAsync("RUN sound start volume=40 loop=true device=default");
                await Live(m => m.States?.GetValueOrDefault("s-loop") == true);
                Assert.Null(await Press("s-stop"));
                await output.WaitAsync("RUN sound stop");

                // 声とゲームの音のつまみ: 上で声(ほかの行が下がる)・下でほかの音。別の声のアプリのつまみを動かすと、前のは真ん中へ。軽く押すと真ん中。居ないアプリは断る
                Assert.Equal(["s-balance", "s-balance-web", "s-balance-gone"], layout.Pages.Single(p => p.Id == "sample-p8").Buttons.Where(b => b is { Dial: true, Mid: true }).Select(b => b.Id));
                Assert.Equal((50, "0", -1, "—"), (first.Levels["s-balance"], first.Values["s-balance"], first.Levels["s-balance-gone"], first.Values["s-balance-gone"]));
                var levels = new Dictionary<string, int>(first.Levels); // 届くのは変わった分だけなので、重ねて見る
                Task Levels(params (string Id, int Level)[] want) => Live(m =>
                {
                    m.Levels?.ToList().ForEach(x => levels[x.Key] = x.Value);
                    return want.All(w => levels[w.Id] == w.Level);
                });

                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-balance", 75)));
                await output.WaitAsync("RUN audio browser.exe volume=40");
                await output.WaitAsync("RUN audio system volume=25");
                await Levels(("s-balance", 75), ("s-web", 40));
                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-balance-web", 0)));
                await output.WaitAsync("RUN audio browser.exe volume=0");
                await output.WaitAsync("RUN audio system volume=50");
                await Levels(("s-balance", 50), ("s-balance-web", 0), ("s-web", 0));
                Assert.Null(await Press("s-balance-web"));
                await output.WaitAsync("RUN audio browser.exe volume=80");
                await Levels(("s-balance-web", 50), ("s-web", 80));
                Assert.Equal(Reasons.NotFound, await Press("s-balance-gone"));
                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-balance-gone", 30)));
                Assert.Equal(new RejectMsg((int)MessageType.DialSet, Reasons.NotFound), await Next<RejectMsg>(MessageType.Reject));
                Assert.DoesNotContain(output.All, l => l.StartsWith("RUN audio voice-chat.exe", StringComparison.Ordinal)); // 声の側は、上へ寄せても別のつまみでも、動いていない

                // OBS(偽): 時間と点灯・場面・消音・無い名前。閉じるとすぐ断り、値は「—」、点いていた物は消える。開き直してもためた命令は走らない
                Assert.Equal(11, layout.Pages.Single(p => p.Id == "sample-p7").Buttons.Count);
                Assert.Contains(output.All, l => l.EndsWith("obs connected", StringComparison.Ordinal));
                Assert.Null(await Press("s-obs-stream"));
                await output.WaitAsync("RUN obs StartStream ok");
                await Live(m => m.States?.GetValueOrDefault("s-obs-stream") == true);
                await Live(m => m.Values.GetValueOrDefault("s-obs-stream") is { } t && t.StartsWith("0:0", StringComparison.Ordinal) && t != "0:00");
                Assert.Null(await Press("s-obs-talk"));
                await output.WaitAsync("RUN obs SetCurrentProgramScene ok");
                await Live(m => m.States?.GetValueOrDefault("s-obs-talk") == true);
                Assert.Null(await Press("s-obs-mic"));
                await output.WaitAsync("RUN obs SetInputMute ok");
                Assert.Equal(Reasons.NotFound, await Press("s-obs-no-scene"));
                Assert.Equal(Reasons.NotFound, await Press("s-obs-no-input"));
                Assert.Equal(Reasons.LaunchFailed, await Press("s-obs-save")); // リプレイが止まっている間は OBS が断る
                Assert.Null(await Press("s-obs-replay"));
                await Live(m => m.States?.GetValueOrDefault("s-obs-replay") == true);
                Assert.Null(await Press("s-obs-save")); // 少し後に「残った」の知らせが来て、点いて時刻と数が出る(言葉は PC の言語)
                await Live(m => m.States?.GetValueOrDefault("s-obs-save") == true && m.Values.GetValueOrDefault("s-obs-save") is { } saved && (saved.EndsWith("・1 本", StringComparison.Ordinal) || saved.EndsWith("1 saved", StringComparison.Ordinal)));
                Assert.DoesNotContain(output.All, l => l.Contains("sample-replay", StringComparison.Ordinal)); // 保存先のパスは、どこにも出ない

                await input.Writer.WriteAsync("u");
                await output.WaitAsync("OBS off");
                await Live(m => m.Values.GetValueOrDefault("s-obs-stream") == "—");
                Assert.Equal(Reasons.ObsOffline, await Press("s-obs-record"));
                await input.Writer.WriteAsync("u");
                await output.WaitAsync("OBS on");
                await Live(m => m.States?.GetValueOrDefault("s-obs-talk") == true);
                Assert.DoesNotContain(output.All, l => l.Contains("RUN obs StartRecord", StringComparison.Ordinal));

                // フォルダへ移る・ランダム・出力先・決めた音量・アプリを閉じる
                Assert.Null(await Press("s-folder"));
                Assert.Equal(new ShowPageMsg("sample-f1", true), await Next<ShowPageMsg>(MessageType.ShowPage));
                Assert.Null(await Press("s-random"));
                await output.WaitAsync("RUN media");
                Assert.Null(await Press("s-output"));
                await output.WaitAsync("RUN audio default Headphones");
                Assert.Null(await Press("s-set"));
                await output.WaitAsync("RUN audio master volume=30");
                Assert.Null(await Press("s-close"));
                await output.WaitAsync("RUN close");

                // せき払い: 押している間だけ切れ、離すと戻る。押したまま切れても戻る
                await d.SendAsync(MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("s-cough", ++pressId, true)));
                await output.WaitAsync("RUN mic muted=true");
                Assert.Equal(new ButtonResultMsg(pressId, true), await Next<ButtonResultMsg>(MessageType.ButtonResult));
                await d.SendAsync(MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("s-cough", pressId, false)));
                await output.WaitAsync("RUN mic muted=false");
                await d.SendAsync(MessageType.ButtonHold, MessageJson.Serialize(new ButtonHoldMsg("s-cough", ++pressId, true)));
                await output.WaitAsync("RUN mic muted=true");
                Assert.Equal(new ButtonResultMsg(pressId, true), await Next<ButtonResultMsg>(MessageType.ButtonResult));
                await d.SendAsync(MessageType.DialSet, MessageJson.Serialize(new DialSetMsg("s-balance", 75))); // 寄せたまま切れて、そのまま終わる
                await output.WaitAsync("RUN audio browser.exe volume=40");
                Assert.Null(await Press("s-loop"));
                await output.WaitAsync("RUN sound start volume=40 loop=true");
            }

            // 端末が切れたら、鳴っている音を止め、切ったマイクを戻す(どちらが先でもよい)。PC が終わる時は、つまみで下げた音量を戻す
            await output.WaitAsync("DISCONNECTED");
            await input.Writer.WriteAsync("q");
            Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            var tail = output.All.Skip(output.All.FindLastIndex(l => l.StartsWith("RUN sound start", StringComparison.Ordinal))).ToList();
            Assert.Contains("RUN sound stop", tail);
            Assert.Contains("RUN mic muted=false", tail);
            Assert.Equal("RUN audio browser.exe volume=80", tail.FindLast(l => l.StartsWith("RUN audio browser.exe", StringComparison.Ordinal)));

            // INV-11: ラベル・ファイルの場所・閉じるアプリの名前を出さない
            Assert.DoesNotContain(output.All, l => l.Contains("sample.wav", StringComparison.Ordinal) || l.Contains("お茶", StringComparison.Ordinal) || l.Contains("効果音", StringComparison.Ordinal) || l.Contains("Talk", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Fact]
    public async Task serve_の偽の音_パッド_読み取り_写真と_a_m_の命令()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: "notepad.exe"), new LineReader(input.Reader), output, CancellationToken.None);
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await output.WaitAsync("PAIRING OPEN");

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000b";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE ");
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);

                // ミキサー: つないだ直後に 1 回。変えたら次の見回りで送り直す
                Assert.Equal("SENT MixerState rows=3 noDevice=false", await output.WaitAsync("SENT MixerState"));
                var state = MessageJson.Deserialize<MixerStateMsg>((await HubOverLinkTests.NextAsync(d, MessageType.MixerState)).Payload.Span);
                Assert.Equal(["browser.exe", "voice-chat.exe", "system"], state.Rows.Select(r => r.Key));
                await d.SendAsync(MessageType.MixerSet, MessageJson.Serialize(new MixerSetMsg("voice-chat.exe", Volume: 40)));
                await output.WaitAsync("RUN audio voice-chat.exe volume=40");
                await output.WaitAsync("SENT MixerState");
                await d.SendAsync(MessageType.MixerSet, MessageJson.Serialize(new MixerSetMsg("master", Muted: true)));
                await output.WaitAsync("RUN audio master muted=true");
                await input.Writer.WriteAsync("a");
                await output.WaitAsync("AUDIO browser.exe active=false");
                await output.WaitAsync("SENT MixerState");

                // パッド
                await d.SendAsync(MessageType.PadInput, [1, 0, 10, 0xFF, 0xFC]);
                await output.WaitAsync("RUN pad move");
                await d.SendAsync(MessageType.PadInput, [4, 2]);
                await output.WaitAsync("RUN pad click");
                await d.SendAsync(MessageType.PadInput, [5, 3, (byte)'F', (byte)'2', (byte)'5']);
                await output.WaitAsync("SENT PadResult ok=false reason=unknown_key");

                // 読み取り: 打つ → クリップボード
                await d.SendAsync(MessageType.ScanText, MessageJson.Serialize(new ScanTextMsg(1, "CODE_128", "ABC-123")));
                await output.WaitAsync("RUN type chars=1");
                await output.WaitAsync("RUN keys inputs=2"); // 末尾の Enter
                await output.WaitAsync("SENT ScanResult ok=true");
                await input.Writer.WriteAsync("m clipboard");
                await output.WaitAsync("SCANMODE clipboard");
                await d.SendAsync(MessageType.ScanText, MessageJson.Serialize(new ScanTextMsg(2, "CODE_128", "ABC-123")));
                await output.WaitAsync("RUN clipboard text len=7");
                await output.WaitAsync("SENT ScanResult ok=true");

                // 写真: 本物の PhotoReceiver で DESKSLATE_DATA_DIR\photos へ
                byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 9, 8, 7];
                await d.SendAsync(MessageType.PhotoBegin, MessageJson.Serialize(new PhotoBeginMsg(1, jpeg.Length, Convert.ToHexStringLower(SHA256.HashData(jpeg)))));
                await d.SendAsync(MessageType.PhotoChunk, [0, 0, 0, 1, 0, 0, 0, 0, .. jpeg]);
                await d.SendAsync(MessageType.PhotoEnd, MessageJson.Serialize(new PhotoEndMsg(1)));
                var saved = (await output.WaitAsync("PHOTO saved "))["PHOTO saved ".Length..];
                await output.WaitAsync("SENT PhotoResult ok=true");
                Assert.Equal(jpeg, File.ReadAllBytes(Path.Combine(dir.Path, "photos", saved)));

                await input.Writer.WriteAsync("m nope");
                await output.WaitAsync("ERROR unknown command");
                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            Assert.DoesNotContain(output.All, l => l.Contains("ABC-123", StringComparison.Ordinal)); // INV-11
            var settings = new SettingsStore(Path.Combine(dir.Path, "settings.json"), SystemClock.Instance).Load().Settings;
            Assert.Equal("clipboard", settings.ScanMode);
            Assert.Equal("", settings.PhotoDir); // serve は photoDir を書き換えない
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Fact]
    public async Task serve_の見本のダッシュボードと偽の監視_センサー_地震と_r_の命令()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            // §8.5 の形の報を 1 行ずつ(地震情報・知らない code・緊急地震速報(警報))
            var quakeFile = Path.Combine(dir.Path, "quake.jsonl");
            File.WriteAllLines(quakeFile,
            [
                """{"_id":"q-1","code":551,"earthquake":{"time":"2026/11/25 21:04:00","hypocenter":{"name":"宮古島近海","magnitude":4.0},"maxScale":10}}""",
                """{"_id":"x-1","code":555}""",
                """{"_id":"e-1","code":556,"cancelled":false,"issue":{"time":"2026/11/25 21:04:30","eventId":"1"},"earthquake":{"hypocenter":{"name":"宗谷地方北部"}}}""",
            ]);
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var options = new ServeCommand.Options(0, Pair: true, Foreground: null, SampleDashboard: true, Sensors: true, QuakeFile: quakeFile);
            var run = ServeCommand.RunAsync(options, new LineReader(input.Reader), output, CancellationToken.None);
            Assert.Equal("SAMPLE dashboard pages=2 tiles=14 monitors=2", await output.WaitAsync("SAMPLE "));
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await output.WaitAsync("ALERT quake"); // 端末がつながる前に受けた警報

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000c";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE ");
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                Assert.Equal("SENT DashLayout pages=2 tiles=14", await output.WaitAsync("SENT DashLayout"));
                await output.WaitAsync("SENT DashAlert kind=quake"); // 帯が出ている間につないだ(§10)
                var layout = MessageJson.Deserialize<DashLayoutMsg>((await HubOverLinkTests.NextAsync(d, MessageType.DashLayout)).Payload.Span);
                Assert.Equal("d-banner", layout.Pages[0].Tiles[0].Id);
                var alert = MessageJson.Deserialize<DashAlertMsg>((await HubOverLinkTests.NextAsync(d, MessageType.DashAlert)).Payload.Span);
                Assert.Equal(new DashAlertMsg("d-banner", "quake", "緊急地震速報(警報) 21:04 宗谷地方北部 参考の情報です"), alert);

                // 前面のアプリに合わせる: 前面が分かったら 1 回戻し(端末に残った古い覚えを消す)、ゲームが前に出ると 2 枚目へ、離れると戻す
                async Task<AutoScreenMsg> Auto() => MessageJson.Deserialize<AutoScreenMsg>((await HubOverLinkTests.NextAsync(d, MessageType.AutoScreen)).Payload.Span);
                await input.Writer.WriteAsync("w notepad.exe");
                Assert.Equal(new AutoScreenMsg(Restore: true), await Auto());
                await input.Writer.WriteAsync("w game.exe");
                await output.WaitAsync("SENT AutoScreen back=true");
                Assert.Equal(new AutoScreenMsg(layout.Pages[1].Id, Back: true), await Auto());
                await input.Writer.WriteAsync("w notepad.exe");
                await output.WaitAsync("SENT AutoScreen restore=true");
                Assert.Equal(new AutoScreenMsg(Restore: true), await Auto());

                // 落ちた見本の監視が異常になり(0〜5 秒ずらして始める)、センサーの値が来るまで DashData を読む。
                // 異常になるのが並びを送る前なら端末への DashAlert は出ない(ALERT の行だけ)ので、ここでは DashData で見る
                // 5 秒を超えて待つことがあるので Ping に Pong を返す(返さないとセッションが閉じられる)
                DashDataMsg data;
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (true)
                {
                    Assert.True(DateTime.UtcNow < deadline, "20 秒たっても監視の異常とセンサーの値がそろわない");
                    var f = await d.ReadAsync() ?? throw new Xunit.Sdk.XunitException("DashData を待っていたが閉じられた");
                    if (f.Type == (byte)MessageType.Ping)
                    {
                        await d.SendAsync(MessageType.Pong, Messages.Pong(Messages.ParsePing(f.Payload.Span), 0));
                    }
                    else if (f.Type == (byte)MessageType.DashData)
                    {
                        data = MessageJson.Deserialize<DashDataMsg>(f.Payload.Span);
                        if (data.Tiles["d-down"].State == "bad" && data.Tiles["d-temp"].Value is not null)
                        {
                            break;
                        }
                    }
                }

                Assert.Equal(new DashTileData("ok", 23), data.Tiles["d-cpu"]);
                Assert.Equal(new DashTileData("ok", 28.4, "9.1 / 32.0 GB"), data.Tiles["d-mem"]);
                Assert.Equal(new DashTileData("ok", 24, "120 GB 空き"), data.Tiles["d-disk"]);
                Assert.Equal("↑ 1.2 MB/s ↓ 3.4 MB/s", data.Tiles["d-net"].Text);
                Assert.Equal(new DashTileData("ok", 52), data.Tiles["d-temp"]);
                Assert.Equal("異常\nrefused", data.Tiles["d-down"].Text);
                Assert.Equal("11/25 21:04 宮古島近海 M4.0 最大震度 1", data.Tiles["d-quake"].Text);
                Assert.Equal("bad", data.Tiles["d-banner"].State);
                bool Has(string line)
                {
                    lock (output.All)
                    {
                        return output.All.Contains(line);
                    }
                }

                for (var i = 0; i < 100 && !Has("ALERT monitor"); i++)
                {
                    await Task.Delay(20); // 異常の知らせは DashData の値の直後に出る
                }

                Assert.True(Has("ALERT monitor"));
                Assert.True(Has("RUN probe tcp refused"));

                await input.Writer.WriteAsync("r");
                await output.WaitAsync("RESUME");
                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            // 監視の宛先と地震の中身は出さない(監視の名前はログに出る)
            Assert.DoesNotContain(output.All, l => l.Contains("127.0.0.1:1", StringComparison.Ordinal) || l.Contains("宗谷", StringComparison.Ordinal) || l.Contains("宮古島", StringComparison.Ordinal));
            var saved = new SettingsStore(Path.Combine(dir.Path, "settings.json"), SystemClock.Instance).Load().Settings;
            Assert.Equal(10, saved.Dashboard.Pages[0].Tiles.Count);
            Assert.Equal(2, saved.Monitors.Count);
            Assert.False(saved.QuakeEnabled); // serve は地震とセンサーのオンを設定に書かない
            Assert.False(saved.SensorHostEnabled);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    /// <summary>追補1 の AC-1・AC-2・AC-10 を、本物の待ち受けと見張りで: 置いたファイルが端末の並びと値に出て、置き換えると 10 秒以内に変わり、消すと理由が出る。</summary>
    [Fact]
    public async Task serve_の外部タイル()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var extDir = Path.Combine(dir.Path, "口");
            Directory.CreateDirectory(extDir);
            void Put(string text)
            {
                var temp = Path.Combine(extDir, "obs.json.tmp");
                File.WriteAllText(temp, $$$"""
                    {"schema":1,"title":"OBS の中身","updatedAt":"{{{DateTimeOffset.Now:yyyy-MM-dd'T'HH:mm:sszzz}}}","ttlSec":120,
                     "tiles":[{"id":"rec","title":"録画","text":"{{{text}}}","state":"warn"},{"id":"fps","title":"FPS","value":144.5,"unit":"fps"}]}
                    """);
                File.Move(temp, Path.Combine(extDir, "obs.json"), overwrite: true);
            }

            Put("止まっている");
            File.WriteAllText(Path.Combine(extDir, "bad.json"), "{");
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: null, SampleDashboard: true, Ext: extDir), new LineReader(input.Reader), output, CancellationToken.None);
            Assert.Equal("SAMPLE dashboard pages=3 tiles=16 monitors=2", await output.WaitAsync("SAMPLE "));
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000d";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE ");
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                var layout = MessageJson.Deserialize<DashLayoutMsg>((await HubOverLinkTests.NextAsync(d, MessageType.DashLayout)).Payload.Span);
                Assert.Equal([new DashTile("ext:obs:rec", "ext", "録画"), new DashTile("ext:obs:fps", "ext", "FPS", "fps")], layout.Pages[2].Tiles);

                async Task<DashDataMsg> Until(Func<DashTileData, bool> done)
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (true)
                    {
                        Assert.True(DateTime.UtcNow < deadline, "10 秒たっても変わらない");
                        var f = await d.ReadAsync() ?? throw new Xunit.Sdk.XunitException("DashData を待っていたが閉じられた");
                        if (f.Type == (byte)MessageType.Ping)
                        {
                            await d.SendAsync(MessageType.Pong, Messages.Pong(Messages.ParsePing(f.Payload.Span), 0));
                        }
                        else if (f.Type == (byte)MessageType.DashData && MessageJson.Deserialize<DashDataMsg>(f.Payload.Span) is var m && done(m.Tiles["ext:obs:rec"]))
                        {
                            return m;
                        }
                    }
                }

                var data = await Until(t => t.State != "unknown");
                Assert.Equal(new DashTileData("warn", null, "止まっている"), data.Tiles["ext:obs:rec"]);
                Assert.Equal(new DashTileData("ok", 144.5), data.Tiles["ext:obs:fps"]);
                Put("録画中");
                Assert.Equal(144.5, (await Until(t => t.Text == "録画中")).Tiles["ext:obs:fps"].Value);
                File.Delete(Path.Combine(extDir, "obs.json"));
                Assert.Equal("ファイルがありません", (await Until(t => t.State == "unavailable")).Tiles["ext:obs:rec"].Text);

                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            // 出すのは source の名前と結果の種類だけ(INV-6)。値を 3 桁にするのは、行の時刻(16:49:59.903 など)に当たらないように
            Assert.Contains(output.All, l => l.StartsWith("LOG ", StringComparison.Ordinal) && l.EndsWith("外部タイル obs: ok", StringComparison.Ordinal));
            Assert.Contains(output.All, l => l.EndsWith("外部タイル bad: bad_json", StringComparison.Ordinal));
            Assert.DoesNotContain(output.All, l => l.Contains("録画", StringComparison.Ordinal) || l.Contains("OBS", StringComparison.Ordinal) || l.Contains("144.5", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    /// <summary>作り物の天気: 3 つの大きさのページと、取れた値・取れない理由が端末へ届く。設定には書かない。</summary>
    [Theory]
    [InlineData("ok")]
    [InlineData("fail")]
    public async Task serve_の天気(string mode)
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var input = Channel.CreateUnbounded<string>();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: true, Foreground: null, SampleDashboard: true, Weather: mode), new LineReader(input.Reader), output, CancellationToken.None);
            Assert.Equal("SAMPLE dashboard pages=3 tiles=17 monitors=2", await output.WaitAsync("SAMPLE "));
            var port = int.Parse((await output.WaitAsync("LISTEN 127.0.0.1:"))["LISTEN 127.0.0.1:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await output.WaitAsync(mode == "ok" ? "RUN weather ok" : "RUN weather timeout");

            const string deviceId = "6f1c2d4e-0000-4000-8000-00000000000e";
            byte[] token;
            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                var clientNonce = RandomNumberGenerator.GetBytes(16);
                await d.SendJsonAsync(MessageType.PairRequest, new PairRequestMsg(1, deviceId, "偽の端末", Convert.ToBase64String(clientNonce)));
                var challenge = await d.ReadJsonAsync<PairChallengeMsg>(MessageType.PairChallenge);
                await output.WaitAsync("PAIRING CODE ");
                await input.Writer.WriteAsync(PairingCode.Compute(d.CertDer, deviceId, clientNonce, Convert.FromBase64String(challenge.ServerNonce)));
                token = Convert.FromBase64String((await d.ReadJsonAsync<PairAcceptMsg>(MessageType.PairAccept)).Token);
                await output.WaitAsync("PAIRING ok");
            }

            await using (var d = await FakeDevice.ConnectAsync(port))
            {
                await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello(deviceId, token));
                Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
                var layout = MessageJson.Deserialize<DashLayoutMsg>((await HubOverLinkTests.NextAsync(d, MessageType.DashLayout)).Payload.Span);
                Assert.Equal([("d-weather-small", "small"), ("d-weather-wide", "wide"), ("d-weather-large", "large")], layout.Pages[2].Tiles.Select(t => (t.Id, t.Size!)));
                // つないだ直後の 1 枚目は、天気が届く前の値のことがある(次の 1 秒で追いつく)
                DashTileData tile;
                do
                {
                    tile = MessageJson.Deserialize<DashDataMsg>((await HubOverLinkTests.NextAsync(d, MessageType.DashData)).Payload.Span).Tiles["d-weather-large"];
                }
                while (tile.Text == "まだ取れていません");
                if (mode == "ok")
                {
                    Assert.True(tile is { State: "ok", Value: not null, Text: "晴れ時々くもり", Weather: { Now: "partly", Hi: 22, Lo: 12, Pop: 40, Place: "見本の町", Hours.Count: 4, Days.Count: 3 } }, tile.ToString());
                }
                else
                {
                    Assert.Equal(new DashTileData("unavailable", Text: "天気を取れていません"), tile);
                }

                await input.Writer.WriteAsync("q");
                Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            Assert.Equal(new WeatherSettings(), new SettingsStore(Path.Combine(dir.Path, "settings.json"), SystemClock.Instance).Load().Settings.Weather); // オンも場所も、設定に書かない(App が本物につながないように)
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Fact]
    public async Task 無い地震のファイルは_ERROR_で_2()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            var output = new LineWriter();
            var code = await ServeCommand.RunAsync(new ServeCommand.Options(0, false, null, QuakeFile: Path.Combine(dir.Path, "none.jsonl")), TextReader.Null, output, CancellationToken.None);
            Assert.Equal(2, code);
            Assert.Contains("ERROR quake file not found", output.All);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Fact]
    public void ダッシュボードの引数を読む() =>
        Assert.Equal(new ServeCommand.Options(47900, false, null, SampleDashboard: true, Sensors: true, QuakeFile: "q.jsonl"),
            ServeCommand.Parse(["--sample-dashboard", "--sensors", "--quake-file", "q.jsonl", "--port", "47900"]));

    [Fact]
    public void 外部タイルのフォルダは渡した時だけ()
    {
        Assert.Null(ServeCommand.Parse(["--sample-dashboard"])!.Ext); // 既定では本物の口も読まない
        Assert.Equal(new ServeCommand.Options(47816, false, null, Ext: "x"), ServeCommand.Parse(["--ext", "x"]));
        Assert.Equal(new ServeCommand.Options(47816, false, null, Name: "PC"), ServeCommand.Parse(["--name", "PC"]));
        Assert.Equal(new ServeCommand.Options(47816, false, null, Weather: "fail"), ServeCommand.Parse(["--weather", "fail"]));
        Assert.Null(ServeCommand.Parse(["--weather"]));
        Assert.Null(ServeCommand.Parse(["--weather", "real"]));
    }

    [Fact]
    public async Task 標準入力が終わっても待ち受けを続け_取り消しで_BYE_を出して_0_で終わる()
    {
        using var dir = new TempDir();
        var before = Environment.GetEnvironmentVariable(DataPaths.OverrideVariable);
        Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, dir.Path);
        try
        {
            using var cts = new CancellationTokenSource();
            var output = new LineWriter();
            var run = ServeCommand.RunAsync(new ServeCommand.Options(0, Pair: false, Foreground: null), TextReader.Null, output, cts.Token);
            await output.WaitAsync("LISTEN 127.0.0.1:");
            Assert.Equal("STATE panic=off foreground=unknown devices=0", await output.WaitAsync("STATE "));
            await Task.Delay(300);
            Assert.False(run.IsCompleted); // EOF では終わらない

            await cts.CancelAsync();
            Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("BYE", output.All[^1]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DataPaths.OverrideVariable, before);
        }
    }

    [Theory]
    [InlineData(new string[0], 47816, false, null)]
    [InlineData(new[] { "--port", "50000", "--pair", "--foreground", "Game.EXE" }, 50000, true, "game.exe")]
    public void 引数を読む(string[] args, int port, bool pair, string? foreground) =>
        Assert.Equal(new ServeCommand.Options(port, pair, foreground), ServeCommand.Parse(args));

    [Fact]
    public void sample_panel_を読む() =>
        Assert.Equal(new ServeCommand.Options(47900, false, null, SamplePanel: true), ServeCommand.Parse(["--sample-panel", "--port", "47900"]));

    [Theory]
    [InlineData("--port")]
    [InlineData("--port", "70000")]
    [InlineData("--port", "-1")]
    [InlineData("--lan")]
    [InlineData("--foreground")]
    [InlineData("--quake-file")]
    [InlineData("--ext")]
    public void 読めない引数は_null(params string[] args) => Assert.Null(ServeCommand.Parse(args));
}
