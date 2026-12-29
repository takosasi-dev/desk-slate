// serve の偽の実行器: 何も開かず、注入せず、起動しない。呼ばれたら RUN で始まる 1 行を出すだけ(中身の文字は出さない。INV-11)。
// --sample-panel の見本のパネル(8 ページとフォルダ 2 つ。開く・キー・メディア・スクリプト、3 ページ目に 2026-11-26 の 7 種とボタンに出す値、
// 4 ページ目に 2026-11-29 の状態で点くボタン・再生中の曲・アプリのアイコン、5 ページ目に 2026-12-24 のつまみ・タイマー・音・ランダム・閉じる、6〜8 ページ目にキーのつまみ・OBS・声とゲームの音のつまみ、pageRules に code.exe)と、
// Phase 3〜5 の偽の音・クリップボード、偽の音の部品(RUN sound start。鳴らさない)、偽の電源(RUN power lock)・マイク(RUN mic muted=true)、偽の再生中の曲(Sample Song)・アイコン・窓を前へ出す口もここに置く。
// ロック・スリープ・ミュート・前面の切り替えは本物を呼ばない。
using System.Globalization;
using DeskSlate.Core;

namespace DeskSlate.Probe;

internal sealed class ServeOpener(Action<string> output) : IShellOpener
{
    /// <summary>対象に missing を含むときだけ「無い」と答える(not_found を端末で確かめるため)。</summary>
    public bool Exists(string kind, string target) => !target.Contains("missing", StringComparison.OrdinalIgnoreCase);

    public bool Open(OpenAction action)
    {
        output($"RUN open kind={action.Kind}");
        return true;
    }
}

internal sealed class ServeKeys(Action<string> output) : IKeySender
{
    public void Send(IReadOnlyList<InputEvent> inputs) =>
        output(inputs switch
        {
            [{ Kind: InputKind.MouseMove }, ..] => "RUN pad move",
            [{ Kind: InputKind.Scroll }, ..] => "RUN pad scroll",
            [{ Kind: InputKind.MouseButton, Down: true }, { Kind: InputKind.MouseButton, Down: false }] => "RUN pad click",
            [{ Kind: InputKind.MouseButton }, ..] => "RUN pad button",
            [{ Kind: InputKind.Unicode }, ..] => $"RUN type chars={inputs.Count(e => e.Down).ToString(CultureInfo.InvariantCulture)}",
            [_, ..] when inputs.All(e => e.Kind == InputKind.Key && MediaKeys.Commands.Any(c => MediaKeys.TryVk(c, out var vk) && vk == e.Code)) => "RUN media",
            _ => $"RUN keys inputs={inputs.Count.ToString(CultureInfo.InvariantCulture)}",
        });
}

/// <summary>
/// 偽の音: 見本のアプリ(--apps の数。既定は browser.exe と voice-chat.exe の 2 つ)とシステム音。変えた値は覚えて次の Read に返し、RUN audio の 1 行を出す(本物の音量に触らない)。
/// ToggleActive(標準入力の a)で browser.exe の音を出す・止めるを切り替える。絵は Windows に入っているアプリのアイコンを借りる。音の高さは時計から作った波。
/// </summary>
internal sealed class ServeAudio(Action<string> output, int apps = 2) : IAudioDevice
{
    private static readonly (string Exe, string Icon, float Volume, bool Active)[] Apps =
    [
        ("browser.exe", @"C:\Windows\explorer.exe", 0.8f, true),
        ("voice-chat.exe", @"C:\Windows\System32\notepad.exe", 0.6f, true),
        ("music.exe", @"C:\Windows\System32\SndVol.exe", 0.45f, true),
        ("game.exe", @"C:\Windows\System32\Taskmgr.exe", 1f, true),
        ("video.exe", @"C:\Windows\System32\charmap.exe", 0.7f, false),
        ("recorder.exe", @"C:\Windows\System32\mmc.exe", 1f, false),
        ("meeting.exe", @"C:\Windows\System32\Magnify.exe", 0.9f, false),
        ("browser-2.exe", @"C:\Windows\System32\osk.exe", 0.3f, false),
        ("editor.exe", @"C:\Windows\regedit.exe", 0.5f, false),
        ("launcher.exe", @"C:\Windows\System32\dfrgui.exe", 0.65f, false),
        ("work-chat.exe", @"C:\Windows\System32\cleanmgr.exe", 1f, false),
        ("calls.exe", @"C:\Windows\System32\msinfo32.exe", 1f, false),
        ("a-very-long-application-name.exe", @"C:\Windows\System32\dxdiag.exe", 0.2f, false),
        ("karaoke.exe", @"C:\Windows\System32\eudcedit.exe", 0.55f, false),
        ("podcast.exe", @"C:\Windows\System32\cmd.exe", 0.75f, false),
        ("radio.exe", @"C:\Windows\System32\iexpress.exe", 0.85f, false),
        ("no-icon.exe", @"C:\missing\no-icon.exe", 0.4f, false),
    ];

    private readonly Lock _lock = new();
    private readonly List<AudioSessionInfo> _sessions =
    [
        .. Apps.Take(apps).Select(a => new AudioSessionInfo("s-" + a.Exe, a.Exe, false, a.Volume, false, a.Active, a.Icon)),
        new("s-system", null, true, 0.5f, false, false),
    ];

    // 見本の出力デバイス 2 つ(プリセットで切り替えを見せる)。既定は Speakers。本物の既定のデバイスには触らない
    private static readonly AudioOutput[] Devices = [new("serve-speakers", "Speakers"), new("serve-headphones", "Headphones")];

    private float _master = 0.7f;
    private bool _masterMuted;
    private AudioOutput _default = Devices[0];

    public AudioSnapshot Read()
    {
        lock (_lock)
        {
            return new(true, _default.Id, _master, _masterMuted, [.. _sessions], _default.Name);
        }
    }

    public IReadOnlyList<AudioOutput> Outputs() => Devices;

    public bool SetDefault(string deviceId)
    {
        var target = Devices.FirstOrDefault(d => d.Id == deviceId);
        if (target is null)
        {
            return false;
        }

        lock (_lock)
        {
            _default = target;
        }

        output($"RUN audio default {target.Name}");
        return true;
    }

    // 役割は分けない(どれも同じ既定)
    public AudioRoles? Roles()
    {
        lock (_lock)
        {
            return new(_default.Id, _default.Id, _default.Id);
        }
    }

    public bool SetRoles(AudioRoles roles) => SetDefault(roles.Multimedia);

    public IAudioMeter? OpenMeter() => new Meter(this);

    /// <summary>音を出しているアプリだけが、それぞれの速さで揺れる。全体は、音量を掛けた後の一番高い物。</summary>
    private sealed class Meter(ServeAudio audio) : IAudioMeter
    {
        public IReadOnlyDictionary<string, float>? Read()
        {
            var t = Environment.TickCount64 / 1000.0;
            lock (audio._lock)
            {
                var peaks = audio._sessions.Select((s, i) => (s, p: s.Active ? (float)Math.Abs(Math.Sin(t * (2.1 + (i * 0.7))) * Math.Sin((t * 0.9) + i)) : 0f)).ToList();
                var all = peaks.ToDictionary(x => x.s.Id, x => x.p);
                all[""] = peaks.Max(x => x.s.Muted ? 0f : x.p * x.s.Volume);
                return all;
            }
        }

        public void Dispose()
        {
        }
    }

    public void SetMaster(float? volume, bool? muted)
    {
        lock (_lock)
        {
            _master = volume ?? _master;
            _masterMuted = muted ?? _masterMuted;
        }

        output(Line(MixerService.MasterKey, volume, muted));
    }

    public void SetSession(string id, float? volume, bool? muted)
    {
        string key;
        lock (_lock)
        {
            var i = _sessions.FindIndex(s => s.Id == id);
            if (i < 0)
            {
                return;
            }

            var s = _sessions[i];
            _sessions[i] = s with { Volume = volume ?? s.Volume, Muted = muted ?? s.Muted };
            key = s.IsSystem ? MixerService.SystemKey : s.Exe!;
        }

        output(Line(key, volume, muted));
    }

    /// <summary>browser.exe の音を出す・止めるを切り替え、切り替えた後の値を返す。</summary>
    public bool ToggleActive()
    {
        lock (_lock)
        {
            var s = _sessions[0];
            _sessions[0] = s with { Active = !s.Active };
            return !s.Active;
        }
    }

    private static string Line(string key, float? volume, bool? muted) =>
        $"RUN audio {key}"
        + (volume is { } v ? " volume=" + ((int)Math.Round(v * 100, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) : "")
        + (muted is { } m ? " muted=" + (m ? "true" : "false") : "");
}

/// <summary>偽の音の部品: 鳴らさず、RUN sound の行だけを出す。どのファイルも 1 回 4 秒とみなし、終われば ended を呼ぶ(くり返しは止めるまで続く)。</summary>
internal sealed class ServeSounds(Action<string> output) : ISoundPlayer
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(4);

    public ISoundVoice? Play(SoundRequest request, Action ended)
    {
        output($"RUN sound start volume={((int)Math.Round(request.Gain * 100, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)} loop={(request.Loop ? "true" : "false")} device={request.DeviceId ?? "default"}");
        return new Voice(output, request.Loop, ended);
    }

    private sealed class Voice : ISoundVoice
    {
        private readonly Action<string> _output;
        private readonly long _start = Environment.TickCount64;
        private readonly Timer? _end;
        private int _stopped;

        public Voice(Action<string> output, bool loop, Action ended)
        {
            _output = output;
            _end = loop ? null : new Timer(_ => ended(), null, Length, Timeout.InfiniteTimeSpan);
        }

        public TimeSpan Left => TimeSpan.FromMilliseconds(Math.Max(0, Length.TotalMilliseconds - (Environment.TickCount64 - _start)));

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopped, 1) == 0)
            {
                _end?.Dispose();
                _output("RUN sound stop");
            }
        }
    }
}

/// <summary>偽のクリップボード: 書かずに、長さだけを RUN の 1 行で出す(中身は出さない。INV-11)。</summary>
internal sealed class ServeClipboard(Action<string> output) : IClipboard
{
    public bool SetText(string text)
    {
        output($"RUN clipboard text len={text.Length.ToString(CultureInfo.InvariantCulture)}");
        return true;
    }

    public bool SetImage(byte[] jpeg)
    {
        output($"RUN clipboard image bytes={jpeg.Length.ToString(CultureInfo.InvariantCulture)}");
        return true;
    }

    /// <summary>偽の文を返す(PC のクリップボードは読まない)。</summary>
    public string? GetText()
    {
        output("RUN clipboard read");
        return "Sample clipboard text";
    }
}

/// <summary>偽の絵(単色 8×8 の JPEG と PNG)。依頼者のジャケットやアイコンではない。</summary>
internal static class ServeImages
{
    /// <summary>README の絵を撮る時に、見本の絵を差し替えるためのファイル。無ければ null。</summary>
    public static byte[]? ReadOrNull(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;

    public static readonly byte[] Jpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAAIAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDgqKKK/o0/Aj//2Q==");

    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAWSURBVChTY9CoOPEfH2ZAF0DHw0MBAPH6mcFmRERzAAAAAElFTkSuQmCC");
}

/// <summary>偽の再生中の曲: "Sample Song" / "Sample Artist"(3 分の曲が頭からくり返す)。ジャケットは cover(無ければ 8×8 の見本)。TogglePlaying(標準入力の n)で止める・再生する。直に頼まれたら RUN player の 1 行を出して従う。</summary>
internal sealed class ServeNowPlaying(IClock clock, Action<string> output, byte[]? cover = null) : INowPlaying
{
    private const long DurationMs = 180_000;
    private long _startUs = clock.NowUs;
    private int _paused;
    private long _pausedAtMs;

    public NowPlayingInfo? Current
    {
        get
        {
            var paused = Volatile.Read(ref _paused) == 1;
            var pos = paused ? Volatile.Read(ref _pausedAtMs) : (clock.NowUs - Volatile.Read(ref _startUs)) / 1000 % DurationMs;
            return new("Sample Song", "Sample Artist", !paused, pos, DurationMs, cover ?? ServeImages.Jpeg, CanSeek: true);
        }
    }

    public Task<bool> ControlAsync(string command, long positionMs)
    {
        output($"RUN player {command}{(command == "seek" ? $" sec={(positionMs / 1000).ToString(CultureInfo.InvariantCulture)}" : "")}");
        if (command == "playPause")
        {
            TogglePlaying();
        }
        else
        {
            var to = command == "seek" ? Math.Min(positionMs, DurationMs) : 0;
            Volatile.Write(ref _pausedAtMs, to);
            Volatile.Write(ref _startUs, clock.NowUs - (to * 1000));
        }

        return Task.FromResult(true);
    }

    /// <summary>止める・再生するを切り替え、切り替えた後に再生中かを返す(再生に戻すと時計の位置へ飛ぶ = 端末の送り直しの確かめになる)。</summary>
    public bool TogglePlaying()
    {
        var pause = Volatile.Read(ref _paused) == 0;
        if (pause)
        {
            Volatile.Write(ref _pausedAtMs, (clock.NowUs - Volatile.Read(ref _startUs)) / 1000 % DurationMs);
        }

        Volatile.Write(ref _paused, pause ? 1 : 0);
        return !pause;
    }
}

/// <summary>見本のアイコン。folder に「exe の名前.png」があればその絵、無ければ 8×8 の見本(本物の絵を読む部品は WinForms が要るので使わない)。</summary>
internal sealed class ServeIcons(string folder) : IIconSource
{
    public byte[]? PngFor(string exePath) => ServeImages.ReadOrNull(Path.Combine(folder, Path.GetFileNameWithoutExtension(exePath) + ".png")) ?? ServeImages.Png;
}

/// <summary>偽の窓を前へ出す口: 前面を変えず、RUN focus の 1 行を出して「出せた」と答える(起動しない)。</summary>
internal sealed class ServeFocus(Action<string> output) : IWindowFocus
{
    public bool Focus(string exe)
    {
        output("RUN focus");
        return true;
    }

    public bool? Close(string exe)
    {
        output("RUN close");
        return true;
    }
}

/// <summary>偽の電源: ロックもスリープもせず、RUN power の 1 行を出して成功を返す。</summary>
internal sealed class ServePower(Action<string> output) : IPowerControl
{
    public bool Lock()
    {
        output("RUN power lock");
        return true;
    }

    public bool Sleep()
    {
        output("RUN power sleep");
        return true;
    }
}

/// <summary>偽のマイク: 消音の状態を覚えるだけ(最初は消音でない)。変えたら RUN mic の 1 行を出す。</summary>
internal sealed class ServeMic(Action<string> output) : IMicrophone
{
    private int _muted;

    public bool? Muted => Volatile.Read(ref _muted) == 1;

    public bool SetMuted(bool muted)
    {
        Volatile.Write(ref _muted, muted ? 1 : 0);
        output($"RUN mic muted={(muted ? "true" : "false")}");
        return true;
    }
}

internal sealed class ServeScripts(Action<string> output) : IScriptHost
{
    public IScriptProcess? Start(ScriptCommand command)
    {
        output("RUN script");
        return new Process();
    }

    /// <summary>起動せず、200 ms 後に 0 で終わる。</summary>
    private sealed class Process : IScriptProcess
    {
        public Task<int> Exited { get; } = Task.Delay(200).ContinueWith(_ => 0, TaskScheduler.Default);

        public string OutputHead => "";

        public void Kill()
        {
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>DeskHub と PanelRunner はお互いを要る(設定と Keys・実行器)ので、後から作った実行器へ回す。</summary>
internal sealed class LateRunner(Func<IActionRunner> runner) : IActionRunner
{
    public Operation? KindOf(string buttonId, bool longPress = false) => runner().KindOf(buttonId, longPress);

    public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) => runner().RunAsync(press, ct);

    public string? Turn(string buttonId, int steps) => runner().Turn(buttonId, steps);
}

internal static class SamplePanel
{
    public const string ScriptName = "sample.ps1";
    public const string SoundName = "sample.wav";

    /// <summary>dataDir に sample.ps1(exit 0 だけ)を作って承認し、sample.wav(中身の無い印だけ。鳴らさない)も置いて、見本のパネルを返す。</summary>
    public static Panel Create(string dataDir, DateTimeOffset now)
    {
        var path = Path.Combine(dataDir, ScriptName);
        File.WriteAllText(path, "exit 0\n");
        var script = ScriptApproval.Approve(new ScriptAction { Path = path }, ScriptApproval.Inspect(path)!, now);
        var sound = new SoundAction { Path = Path.Combine(dataDir, SoundName) };
        File.WriteAllBytes(sound.Path, "RIFF\0\0\0\0WAVE"u8.ToArray());

        static PanelButtonDef B(string id, int row, int col, string label, string color, string? icon, ButtonAction action) =>
            new() { Id = id, Row = row, Col = col, Label = label, Color = color, Icon = icon, Action = action };

        return new Panel
        {
            Pages =
            [
                new PanelPageDef
                {
                    Id = "sample-p1", Name = "作業",
                    Buttons =
                    [
                        B("s-url", 0, 0, "ウェブ", "blue", "web", new OpenAction { Kind = "url", Target = "https://example.com/" }) with
                        {
                            LongAction = new OpenAction { Kind = "folder", Target = @"C:\Windows" }, // 長く押すと別の物を開く(RUN open kind=folder)
                        },
                        B("s-app", 0, 1, "メモ帳", "teal", "file", new OpenAction { Kind = "app", Target = @"C:\Windows\System32\notepad.exe" }),
                        B("s-missing", 0, 2, "無いアプリ", "red", null, new OpenAction { Kind = "app", Target = @"C:\missing\app.exe" }),
                        B("s-keys", 1, 0, "Ctrl+Shift+M", "purple", "keyboard", new KeysAction { Steps = [new KeyStep { Mods = ["ctrl", "shift"], Key = "M" }] }),
                        B("s-media", 1, 1, "再生/停止", "green", "play", new MediaAction { Command = "playPause" }),
                        B("s-script", 2, 0, "見本のスクリプト", "orange", "terminal", script),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-p2", Name = "コード", Rows = 2, Cols = 4,
                    Buttons =
                    [
                        B("s-f5", 0, 0, "実行", "yellow", "code", new KeysAction { Steps = [new KeyStep { Key = "F5" }] }),
                        B("s-next", 0, 1, "次の曲", "gray", "next", new MediaAction { Command = "next" }),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-p3", Name = "いろいろ",
                    Buttons =
                    [
                        B("s-text", 0, 0, "あいさつ", "blue", "text", new TextAction { Text = "おはようございます\n" }),
                        B("s-toggle", 0, 1, "消音する", "green", "mute", new ToggleAction
                        {
                            A = new MediaAction { Command = "mute" }, B = new MediaAction { Command = "mute" }, LabelB = "消音を戻す", ColorB = "red", IconB = "volumeUp",
                        }),
                        B("s-multi", 0, 2, "まとめて", "purple", "layers", new MultiAction
                        {
                            Steps = [new MultiStep { Action = new KeysAction { Steps = [new KeyStep { Mods = ["ctrl"], Key = "S" }] }, DelayMs = 500 }, new MultiStep { Action = new MediaAction { Command = "playPause" } }],
                        }),
                        B("s-page", 0, 3, "作業へ", "teal", "pages", new PageAction { PageId = "sample-p1" }) with { Live = "clock" },
                        B("s-mic", 1, 0, "マイク", "orange", "micOff", new AudioAction { Target = "mic", Command = "toggleMute" }) with { Live = "mute:mic", Pinned = true }, // 固定: 2 行 1 列目の空いているページにも出る
                        B("s-volume", 1, 1, "音量を上げる", "yellow", "volumeUp", new AudioAction { Target = "master", Command = "up", Step = 5 }) with { Live = "cpu" },
                        B("s-tab", 1, 2, "ミキサー", "gray", "home", new AppAction { Command = "openTab", Tab = "mixer" }) with { Live = "memory" },
                        B("s-lock", 2, 0, "ロック", "gray", "lock", new PowerAction { Command = "lock" }) with { LongOnly = true },
                        B("s-panic", 2, 4, "非常停止", "red", "power", new AppAction { Command = "panic" }),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-p4", Name = "目玉",
                    Buttons =
                    [
                        // 再生中の曲を出し、再生中は点く
                        B("s-song", 0, 0, "曲", "green", "play", new MediaAction { Command = "playPause" }) with { Live = "media" },
                        // 状態で点くトグル: 全体のミュートの実際の状態で側を決め、点いている間は B の見た目
                        B("s-mute", 0, 1, "消音する", "blue", "volumeUp", new ToggleAction
                        {
                            A = new AudioAction { Target = "master", Command = "toggleMute" }, B = new AudioAction { Target = "master", Command = "toggleMute" },
                            LabelB = "消音中", ColorB = "red", IconB = "mute",
                        }) with { Live = "mute:master" },
                        // アプリのアイコン付き: 動いていれば点き、押すと窓を前へ出す(偽は RUN focus)
                        B("s-notepad", 0, 2, "notepad", "gray", PanelLimits.ExeIcon,
                            new OpenAction { Kind = "app", Target = @"C:\Windows\System32\notepad.exe", FocusIfRunning = true }) with { Live = "running:notepad.exe" },
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-p5", Name = "机",
                    Buttons =
                    [
                        // なぞる音量のつまみ(3 つ目は、いつも居ないアプリ = 動かせない)と、出力先・せき払い
                        B("s-dial", 0, 0, "全体", "teal", "sound", new AudioAction { Command = "dial" }),
                        B("s-dial-app", 0, 1, "ブラウザ", "blue", "web", new AudioAction { Command = "dial", Target = "browser.exe" }),
                        B("s-dial-gone", 0, 2, "居ないアプリ", "purple", "game", new AudioAction { Command = "dial", Target = "no-such-app.exe" }),
                        B("s-output", 0, 3, "ヘッドホン", "gray", "headphones", new AudioAction
                        {
                            Command = "output", Device = new DeviceRef { Id = "serve-speakers", Name = "Speakers" }, Device2 = new DeviceRef { Id = "serve-headphones", Name = "Headphones" },
                        }),
                        B("s-cough", 0, 4, "せき払い", "red", "micOff", new AudioAction { Target = "mic", Command = "hold" }),

                        // タイマー(短い方は、終わると音も鳴る)・ストップウォッチ・カウンター・決めた音量
                        B("s-tea", 1, 0, "お茶", "green", "timer", new TimerAction { Kind = "countdown", Seconds = 5, Sound = sound.Path }),
                        B("s-noodle", 1, 1, "カップ麺", "orange", "timer", new TimerAction { Kind = "countdown", Seconds = 180 }),
                        B("s-watch", 1, 2, "作業時間", "teal", "stopwatch", new TimerAction { Kind = "stopwatch" }),
                        B("s-count", 1, 3, "倒した数", "yellow", "plus", new TimerAction { Kind = "counter" }),
                        B("s-set", 1, 4, "30 にする", "gray", "volumeDown", new AudioAction { Command = "set", Level = 30 }),

                        B("s-sound", 2, 0, "拍手", "orange", "sound", sound),
                        B("s-loop", 2, 1, "待機の曲", "purple", "music", sound with { Mode = "loop", Volume = 40 }),
                        B("s-random", 2, 2, "ランダム", "gray", "shuffle", new MultiAction
                        {
                            Random = true,
                            Steps = [new MultiStep { Action = new MediaAction { Command = "next" } }, new MultiStep { Action = new MediaAction { Command = "prev" } }],
                        }),
                        B("s-folder", 2, 3, "効果音", "orange", "folder", new PageAction { PageId = "sample-f1" }),
                        B("s-close", 2, 4, "メモ帳を閉じる", "red", "close", new CloseAction { Exe = "notepad.exe" }),
                    ],
                },
                new PanelPageDef
                {
                    // キーのつまみ(なぞった分だけ RUN keys が出る)。3 つ目は、軽く押しても何もしない
                    Id = "sample-p6", Name = "編集", Rows = 2, Cols = 3,
                    Buttons =
                    [
                        B("s-zoom", 0, 0, "拡大・縮小", "orange", "search", new KeyDialAction
                        {
                            Up = new KeyStep { Mods = ["ctrl"], Key = "NumAdd" }, Down = new KeyStep { Mods = ["ctrl"], Key = "NumSubtract" }, Press = new KeyStep { Mods = ["ctrl"], Key = "0" },
                        }),
                        B("s-jog", 0, 1, "タイムライン", "purple", "keyboard", new KeyDialAction { Up = new KeyStep { Key = "Right" }, Down = new KeyStep { Key = "Left" }, Press = new KeyStep { Key = "Space" } }),
                        B("s-undo", 0, 2, "戻す・やり直す", "teal", "back", new KeyDialAction { Up = new KeyStep { Mods = ["ctrl"], Key = "Y" }, Down = new KeyStep { Mods = ["ctrl"], Key = "Z" } }),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-p7", Name = "OBS",
                    Buttons =
                    [
                        // 偽の OBS(FakeObs)が持つ場面と入力。最後の 2 つは無い名前(not_found)。u で OBS を閉じると、どれも obs_offline
                        B("s-obs-stream", 0, 0, "配信", "red", "web", new ObsAction { Command = "stream" }),
                        B("s-obs-record", 0, 1, "録画", "red", "record", new ObsAction { Command = "record" }),
                        B("s-obs-pause", 0, 2, "一時停止", "yellow", "pause", new ObsAction { Command = "recordPause" }),
                        B("s-obs-replay", 0, 3, "リプレイ", "purple", "refresh", new ObsAction { Command = "replay" }),
                        B("s-obs-save", 0, 4, "リプレイを残す", "purple", "save", new ObsAction { Command = "replaySave" }),
                        B("s-obs-game", 1, 0, "ゲーム", "blue", "game", new ObsAction { Command = "scene", Name = "Game" }),
                        B("s-obs-talk", 1, 1, "雑談", "teal", "chat", new ObsAction { Command = "scene", Name = "Talk" }),
                        B("s-obs-mic", 1, 2, "マイク", "orange", "micOff", new ObsAction { Command = "mute", Name = "Mic" }),
                        B("s-obs-cam", 1, 3, "仮想カメラ", "green", "monitor", new ObsAction { Command = "virtualCam" }),
                        B("s-obs-no-scene", 2, 0, "無い場面", "gray", null, new ObsAction { Command = "scene", Name = "Gone" }),
                        B("s-obs-no-input", 2, 1, "無い入力", "gray", null, new ObsAction { Command = "mute", Name = "Gone" }),
                    ],
                },
                new PanelPageDef
                {
                    // 声とゲームの音のつまみ(寄せられるのは 1 つずつ。3 つ目は、いつも居ないアプリ)。下の段は、寄せた時にどう動くかを見るための、ふつうの音量のつまみ
                    Id = "sample-p8", Name = "声とゲーム", Rows = 2, Cols = 3,
                    Buttons =
                    [
                        B("s-balance", 0, 0, "ゲーム ↔ 声", "teal", "headphones", new AudioAction { Command = "balance", Target = "voice-chat.exe" }),
                        B("s-balance-web", 0, 1, "ほか ↔ ブラウザ", "blue", "web", new AudioAction { Command = "balance", Target = "browser.exe" }),
                        B("s-balance-gone", 0, 2, "居ないアプリ", "purple", "game", new AudioAction { Command = "balance", Target = "no-such-app.exe" }),
                        B("s-voice", 1, 0, "声", "green", "chat", new AudioAction { Command = "dial", Target = "voice-chat.exe" }),
                        B("s-web", 1, 1, "ブラウザ", "blue", "web", new AudioAction { Command = "dial", Target = "browser.exe" }),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-f1", Name = "効果音", Rows = 2, Cols = 3, Folder = true,
                    Buttons =
                    [
                        B("s-fx1", 0, 0, "正解", "yellow", "sound", sound),
                        B("s-fx2", 0, 1, "不正解", "purple", "sound", sound with { Mode = "restart" }),
                        B("s-fx3", 0, 2, "太鼓", "orange", "sound", sound with { Mode = "overlap" }),
                        B("s-stop", 1, 0, "音を止める", "red", "stop", new SoundAction { Command = "stopAll" }),
                        B("s-deep", 1, 2, "もっと", "gray", "folder", new PageAction { PageId = "sample-f2" }),
                    ],
                },
                new PanelPageDef
                {
                    Id = "sample-f2", Name = "もっと", Rows = 1, Cols = 2, Folder = true,
                    Buttons = [B("s-fx4", 0, 0, "雷", "blue", "sound", sound), B("s-home", 0, 1, "作業へ", "teal", "home", new PageAction { PageId = "sample-p1" })],
                },
            ],
            PageRules = [new PageRule { Exe = "code.exe", PageId = "sample-p2" }, new PageRule { Exe = "editor.exe", PageId = "sample-p6", Back = true }], // editor.exe は、離れると前の画面へ戻る
        };
    }
}
