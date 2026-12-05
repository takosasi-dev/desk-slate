// serve の偽の実行器: 何も開かず、注入せず、起動しない。呼ばれたら RUN で始まる 1 行を出すだけ(中身の文字は出さない。INV-11)。
// --sample-panel の見本のパネル(4 ページ。開く・キー・メディア・スクリプト、3 ページ目に 2026-11-26 の 7 種とボタンに出す値、
// 4 ページ目に 2026-11-29 の状態で点くボタン・再生中の曲・アプリのアイコン、pageRules に code.exe)と、
// Phase 3〜5 の偽の音・クリップボード、偽の電源(RUN power lock)・マイク(RUN mic muted=true)、偽の再生中の曲(Sample Song)・アイコン・窓を前へ出す口もここに置く。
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
/// 偽の音: 見本のセッション 3 つ(chrome.exe と discord.exe は音あり、システム音)。変えた値は覚えて次の Read に返し、RUN audio の 1 行を出す(本物の音量に触らない)。
/// ToggleActive(標準入力の a)で chrome.exe の音を出す・止めるを切り替える。
/// </summary>
internal sealed class ServeAudio(Action<string> output) : IAudioDevice
{
    private readonly Lock _lock = new();
    private readonly List<AudioSessionInfo> _sessions =
    [
        new("s-chrome", "chrome.exe", false, 0.8f, false, true),
        new("s-discord", "discord.exe", false, 0.6f, false, true),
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

    /// <summary>chrome.exe の音を出す・止めるを切り替え、切り替えた後の値を返す。</summary>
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
    public static readonly byte[] Jpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAAIAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDgqKKK/o0/Aj//2Q==");

    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAWSURBVChTY9CoOPEfH2ZAF0DHw0MBAPH6mcFmRERzAAAAAElFTkSuQmCC");
}

/// <summary>偽の再生中の曲: "Sample Song" / "Sample Artist"(3 分の曲が頭からくり返す)。TogglePlaying(標準入力の n)で止める・再生する。</summary>
internal sealed class ServeNowPlaying(IClock clock) : INowPlaying
{
    private const long DurationMs = 180_000;
    private readonly long _startUs = clock.NowUs;
    private int _paused;
    private long _pausedAtMs;

    public NowPlayingInfo? Current
    {
        get
        {
            var paused = Volatile.Read(ref _paused) == 1;
            var pos = paused ? Volatile.Read(ref _pausedAtMs) : (clock.NowUs - _startUs) / 1000 % DurationMs;
            return new("Sample Song", "Sample Artist", !paused, pos, DurationMs, ServeImages.Jpeg);
        }
    }

    /// <summary>止める・再生するを切り替え、切り替えた後に再生中かを返す(再生に戻すと時計の位置へ飛ぶ = 端末の送り直しの確かめになる)。</summary>
    public bool TogglePlaying()
    {
        var pause = Volatile.Read(ref _paused) == 0;
        if (pause)
        {
            Volatile.Write(ref _pausedAtMs, (clock.NowUs - _startUs) / 1000 % DurationMs);
        }

        Volatile.Write(ref _paused, pause ? 1 : 0);
        return !pause;
    }
}

/// <summary>偽のアイコン: どの場所にも同じ単色の PNG(exe は読まない)。</summary>
internal sealed class ServeIcons : IIconSource
{
    public byte[]? PngFor(string exePath) => ServeImages.Png;
}

/// <summary>偽の窓を前へ出す口: 前面を変えず、RUN focus の 1 行を出して「出せた」と答える(起動しない)。</summary>
internal sealed class ServeFocus(Action<string> output) : IWindowFocus
{
    public bool Focus(string exe)
    {
        output("RUN focus");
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
    public Operation? KindOf(string buttonId) => runner().KindOf(buttonId);

    public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct) => runner().RunAsync(press, ct);
}

internal static class SamplePanel
{
    public const string ScriptName = "sample.ps1";

    /// <summary>dataDir に sample.ps1(exit 0 だけ)を作って承認し、見本のパネルを返す。</summary>
    public static Panel Create(string dataDir, DateTimeOffset now)
    {
        var path = Path.Combine(dataDir, ScriptName);
        File.WriteAllText(path, "exit 0\n");
        var script = ScriptApproval.Approve(new ScriptAction { Path = path }, ScriptApproval.Inspect(path)!, now);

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
                        B("s-url", 0, 0, "ウェブ", "blue", "web", new OpenAction { Kind = "url", Target = "https://example.com/" }),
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
                        B("s-mic", 1, 0, "マイク", "orange", "micOff", new AudioAction { Target = "mic", Command = "toggleMute" }) with { Live = "mute:mic" },
                        B("s-volume", 1, 1, "音量を上げる", "yellow", "volumeUp", new AudioAction { Target = "master", Command = "up", Step = 5 }) with { Live = "cpu" },
                        B("s-tab", 1, 2, "ミキサー", "gray", "home", new AppAction { Command = "openTab", Tab = "mixer" }) with { Live = "memory" },
                        B("s-lock", 2, 0, "ロック", "gray", "lock", new PowerAction { Command = "lock" }),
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
            ],
            PageRules = [new PageRule { Exe = "code.exe", PageId = "sample-p2" }],
        };
    }
}
