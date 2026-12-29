// 設定の控えを確かめる: 起動の時に取る条件(1 日・版・中身)、10 個の上限、よそのファイルを消さない、同じ秒と時計の戻り、書けない・読めない時、
// 戻す時の決め(Settings の全項目を reflection で数え、戻す物か残す物のどちらかに必ず入れる)、スクリプトの承認が戻らない事。
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class SettingsBackupTests : IDisposable
{
    // 戻す時の決め(担当の紙 §4)。Settings に項目を足したら、どれかに必ず入れる
    private static readonly string[] Restored =
    [
        "Panel", "Dashboard", "Monitors", "MixerPinned", "MixerHidden", "MixerPresets",
        "ScanMode", "ScanSuffix", "ScanKeyIntervalMs", "PhotoToClipboard", "PadSpeed", "PadScrollInvert",
    ];

    private static readonly string[] Kept =
    [
        "SchemaVersion", "Port", "UsbEnabled", "LanEnabled", "AutoLaunchAndroidApp", "AdbPath", "Features",
        "AllowKeyActions", "AllowScriptActions", "AllowPowerActions", "AllowRemoteEnter", "AllowClipboardRead", "NowPlayingEnabled",
        "Panic", "PanicHotkey", "BlockedApps", "ScriptTimeoutSec", "MixerPollMs", "MixerAutoPreset", "SensorHostEnabled", "QuakeEnabled", "QuakeBannerSec", "Weather", "PhotoDir", "StartWithWindows", "Language",
        "Obs", // つなぐ先とパスワードも、許可と同じく今のまま
        "Counters", // 数えている途中の数。並びを戻しても、今の数から続ける
        "MixerOwed", // つまみで下げて、まだ返していない音量。控えの物を持って来ると、もう返した音量をまた入れてしまう
    ];

    /// <summary>戻しも残しもせず、空にする物(今の音量が書き戻されて、戻した中身が消えるため)。</summary>
    private static readonly string[] Cleared = ["MixerCurrentPreset"];

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-backup-").FullName;
    private readonly FixedClock _clock = new();
    private readonly List<string> _log = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private string Folder => Path.Combine(_dir, "backup");

    private SettingsBackup New() => new(SettingsPath, _clock, _log.Add);

    private static Settings Numbered(int n) => new() { ScriptTimeoutSec = 60 + n };

    private string[] Files() => Directory.Exists(Folder) ? [.. Directory.EnumerateFiles(Folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)] : [];

    private int Count => Files().Count(f => f.StartsWith("settings-", StringComparison.Ordinal));

    private void Start(Settings now, string version = "1.0.0")
    {
        new SettingsStore(SettingsPath, _clock).Save(now);
        New().TakeAtStart(now, version);
    }

    [Fact]
    public void 控えは設定ファイルの隣の_backup_に_settings_json_と同じ中身で入る()
    {
        var s = new Settings { Panel = Of(Button("a", Keys("F5"), "更新")), Monitors = [new MonitorDef { Id = "m", Name = "家" }], MixerPresets = [new MixerPreset { Id = "p", Name = "夜", DeviceId = "d" }] };
        Start(s);

        var name = $"settings-{_clock.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json";
        Assert.Equal([name, "version.txt"], Files());
        Assert.Equal(File.ReadAllText(SettingsPath), File.ReadAllText(Path.Combine(Folder, name)));

        var one = Assert.Single(New().List());
        Assert.Equal(new BackupInfo(name, _clock.UtcNow, new FileInfo(Path.Combine(Folder, name)).Length, new BackupCounts(1, 1, 1, 1, 0)), one);
        Assert.Equal(SettingsStore.Serialize(s), SettingsStore.Serialize(New().Read(name)!));
        Assert.Empty(_log);
    }

    [Fact]
    public void 起動の時は_1_日以上たつか版が変わっていて_中身が違う時だけ取る()
    {
        New().TakeAtStart(new Settings(), "1.0.0"); // 設定ファイルが無い(初めての起動・壊れて既定値で始めた)
        Assert.Equal(0, Count);

        Start(Numbered(1)); // 控えがまだ無い
        Assert.Equal(1, Count);

        _clock.UtcNow += TimeSpan.FromHours(23.9);
        Start(Numbered(2)); // 1 日たっていない
        Assert.Equal(1, Count);

        Start(Numbered(2), "1.0.1"); // 版が変わった
        Assert.Equal(2, Count);
        Start(Numbered(3), "1.0.1"); // 同じ版の 2 回目
        Assert.Equal(2, Count);

        _clock.UtcNow += TimeSpan.FromDays(1);
        Start(Numbered(2), "1.0.1"); // 1 日たったが中身が同じ
        Assert.Equal(2, Count);
        Start(Numbered(2), "1.0.2"); // 版が変わったが中身が同じ。版は覚える
        Assert.Equal(2, Count);
        _clock.UtcNow -= TimeSpan.FromHours(12);
        Start(Numbered(3), "1.0.2");
        Assert.Equal(2, Count);

        _clock.UtcNow += TimeSpan.FromHours(12);
        Start(Numbered(3), "1.0.2"); // 1 日ちょうど
        Assert.Equal(3, Count);
        Assert.Empty(_log);
    }

    /// <summary>時計が進んだまま 1 度だけ起動しても、直した後の控えは本当の日付で取り、1 日に 1 回のまま(古い物を早く押し出さない)。</summary>
    [Fact]
    public void 時計が_1_度進んでも_直した後は本当の日付で_1_日に_1_回だけ取る()
    {
        Start(Numbered(1));
        var real = _clock.UtcNow;
        _clock.UtcNow = real.AddYears(4);
        Start(Numbered(2));
        Assert.Equal(2, Count);

        for (var day = 1; day <= 3; day++)
        {
            _clock.UtcNow = real.AddDays(day);
            Start(Numbered(10 * day));
            Start(Numbered(10 * day + 1)); // 同じ日の 2 回目の起動。中身が違っても取らない
            Assert.Equal(2 + day, Count);
            Assert.Contains($"settings-{_clock.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json", Files());
        }
    }

    [Fact]
    public void 十個を超えたら古い物から消し_自分の形でないファイルには触らない()
    {
        Directory.CreateDirectory(Folder);
        string[] others = ["settings-20200101-000000.json.bak", "settings-abc.json", "settings-20269999-999999.json", "memo.txt", "settings.json", "xsettings-20200101-000000.json"];
        foreach (var o in others)
        {
            File.WriteAllText(Path.Combine(Folder, o), "{}");
        }

        var backup = New();
        var names = new List<string>();
        for (var i = 0; i < 13; i++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);
            names.Add(backup.Take(Numbered(i))!);
        }

        Assert.Equal(names.Skip(3).Reverse(), backup.List().Select(b => b.Name));
        Assert.Equal(names.Skip(3).Concat(others).Order(StringComparer.Ordinal), Files());
    }

    [Fact]
    public void 同じ秒に取っても_時計が戻っても_取ったばかりの控えが残る()
    {
        var backup = New();
        var names = Enumerable.Range(0, SettingsBackup.Keep).Select(i => backup.Take(Numbered(i))!).ToList(); // 全部同じ秒
        Assert.Equal(SettingsBackup.Keep, names.Distinct().Count());

        _clock.UtcNow -= TimeSpan.FromDays(30);
        var last = backup.Take(Numbered(50))!;
        Assert.Equal($"settings-{_clock.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json", last);
        Assert.Contains(last, Files()); // 日付はいちばん古いが、取ったばかりなので消さない
        Assert.Equal(SettingsBackup.Keep, Count);
        Assert.DoesNotContain(names[0], Files());

        // 時計が遅れている間に何度取っても、押し出すのは遅れた時計で取った物だけ(本物の 9 個は残る)
        for (var i = 0; i < 5; i++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);
            backup.Take(Numbered(60 + i));
        }

        Assert.Equal(SettingsBackup.Keep, Count);
        Assert.All(names.Skip(1), n => Assert.Contains(n, Files()));
    }

    [Fact]
    public void つまみで下げてまだ返していない分は_控えに書かず_違う中身とも見ない()
    {
        var owing = Numbered(1) with { MixerOwed = [new("dev", "game-name.exe|mark", 0.6f)] };
        Start(owing); // 寄せたまま落ちた後の起動は、音量を返すより先に控えを取る
        Assert.Equal(1, Count);
        Assert.DoesNotContain(Files(), f => File.ReadAllText(Path.Combine(Folder, f)).Contains("game-name", StringComparison.Ordinal));

        _clock.UtcNow += TimeSpan.FromDays(2);
        Start(owing);
        Assert.NotNull(New().Take(Numbered(1)));
        Assert.Equal(1, Count);
    }

    [Fact]
    public void 同じ中身の控えがあれば書かずにそれを返す()
    {
        var backup = New();
        var first = backup.Take(Numbered(1));
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        var second = backup.Take(Numbered(2));
        for (var i = 0; i < 20; i++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);
            Assert.Equal(first, backup.Take(Numbered(1)));
            Assert.Equal(second, backup.Take(Numbered(2)));
        }

        Assert.Equal(2, Count);
    }

    [Fact]
    public void 書けない時は例外を出さず_ログに_1_行だけ書く()
    {
        File.WriteAllText(Folder, "フォルダを作れない");
        Assert.Null(New().Take(Numbered(1)));
        Assert.Equal("設定の控えを書けない: IOException", Assert.Single(_log));
        Assert.Empty(New().List());

        _log.Clear();
        Start(Numbered(1));
        Assert.Single(_log);
        File.Delete(Folder);
        Start(Numbered(1)); // 書けるようになったら、次の起動で取る
        Assert.Equal(1, Count);
    }

    [Fact]
    public void 壊れた控えは中身の数が無く_読めず_よその名前は読まない()
    {
        var backup = New();
        var name = backup.Take(Numbered(1))!;
        var path = Path.Combine(Folder, name);
        var text = File.ReadAllText(path);
        foreach (var broken in new[] { text[..(text.Length / 2)], "", "null", "[]", """{ "panel": 3 }""" })
        {
            File.WriteAllText(path, broken);
            Assert.Null(Assert.Single(backup.List()).Counts);
            Assert.Null(backup.Read(name));
        }

        File.WriteAllText(path, text);
        Assert.NotNull(backup.Read(name));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(backup.Read(name)); // ほかのアプリが開いている。待たない
        }

        new SettingsStore(SettingsPath, _clock).Save(Numbered(5));
        foreach (var other in new[] { @"..\settings.json", SettingsPath, "", "settings-20200101-000000.json", @"..\backup\" + name })
        {
            Assert.Null(backup.Read(other));
        }
    }

    [Fact]
    public void 戻す決め_Settings_の全項目が_戻す物か残す物のどちらかに入っている()
    {
        var all = typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();
        string[] decided = [.. Restored, .. Kept, .. Cleared];
        Assert.True(!all.Except(decided).Any(), "Settings に項目が増えた。控えから戻す物か、今のまま残す物かを決めて、SettingsBackup.Restore とこの試験の一覧に足す: " + string.Join(", ", all.Except(decided)));
        Assert.Empty(decided.Except(all));
        Assert.Equal(decided.Length, decided.Distinct().Count());

        // 今と控えの全項目を違う値にして、どちらの値になったかを見る
        var (now, then) = (new Settings(), new Settings());
        foreach (var p in typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            p.SetValue(now, Other(p, p.GetValue(now), "今"));
            p.SetValue(then, Other(p, p.GetValue(now), "控え"));
            Assert.NotEqual(Json(p, now), Json(p, then));
        }

        var after = SettingsBackup.Restore(now, then);
        foreach (var p in typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var want = Restored.Contains(p.Name) ? Json(p, then) : Kept.Contains(p.Name) ? Json(p, now) : "\"\"";
            Assert.True(want == Json(p, after), $"{p.Name}: {Json(p, after)}(待っていたのは {want})");
        }
    }

    private static string Json(PropertyInfo p, Settings s) => JsonSerializer.Serialize(p.GetValue(s), p.PropertyType, SettingsStore.Options);

    private static object Other(PropertyInfo p, object? value, string mark) => value switch
    {
        bool b => !b,
        int i => i + 1,
        double d => d + 0.5,
        string s => s + mark,
        Features f => f with { Panel = !f.Panel },
        ObsSettings o => o with { Password = o.Password + mark },
        WeatherSettings w => w with { Name = w.Name + mark },
        Panel => new Panel { Pages = [new PanelPageDef { Id = mark, Name = mark, Buttons = [Button(mark, new MediaAction())] }], PageRules = [new PageRule { Exe = mark, PageId = mark }] },
        Dashboard => new Dashboard { Pages = [new DashPageDef { Id = mark, Name = mark, Tiles = [new DashTileDef { Id = mark }] }] },
        IReadOnlyDictionary<string, int> => new Dictionary<string, int> { [mark] = 1 },
        IReadOnlyList<string> => (string[])[mark],
        IReadOnlyList<MixerPreset> => (MixerPreset[])[new() { Id = mark, Name = mark, DeviceId = mark }],
        IReadOnlyList<MonitorDef> => (MonitorDef[])[new() { Id = mark, Name = mark }],
        _ when p.Name == "MixerOwed" => (OwedVolume[])[new(mark, mark, 1)], // 初めは null
        _ => throw new Xunit.Sdk.XunitException($"{p.Name}({p.PropertyType.Name}): 違う値の作り方をここに足す"),
    };

    [Fact]
    public void スクリプトは全部_未承認に戻る()
    {
        var sha = new string('a', 64);
        ScriptAction Ok(string path) => new() { Path = path, Sha256 = sha, ApprovedAt = "2026-11-25T09:00:00+09:00" };
        var future = JsonElement.Parse($$"""{ "type": "future", "x": [ { "type": "script", "path": "u.ps1", "sha256": "{{sha}}", "approvedAt" : "2026" } ], "note": "\"sha256\":\"そのまま\"" }""");
        var then = new Settings
        {
            Panel = Of(
                Button("s", Ok("a.ps1")),
                Button("t", new ToggleAction { A = Ok("b.ps1"), B = Ok("c.ps1"), On = true }),
                Button("m", new MultiAction { Steps = [new() { Action = Ok("d.ps1") }] }),
                Button("u", new UnknownAction(future)),
                Button("l", new MediaAction()) with { LongAction = new UnknownAction(future) },
                Button("k", new MediaAction()) with { LongAction = Ok("e.ps1") }),
        };
        var backup = New();
        var after = SettingsBackup.Restore(new Settings { AllowScriptActions = true }, backup.Read(backup.Take(then)!)!);

        var json = SettingsStore.Serialize(after);
        Assert.DoesNotContain(sha, json, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-11-25", json, StringComparison.Ordinal);
        Assert.Equal(7, json.Split(".ps1").Length - 1); // 場所は残る(承認し直せば使える)
        Assert.True(((ToggleAction)after.Panel.Find("t")!.Value.Button.Action).On);
        var raw = JsonNode.Parse(((UnknownAction)after.Panel.Find("u")!.Value.Button.Action).Raw.GetRawText())!;
        Assert.Equal(("", "", "\"sha256\":\"そのまま\""), ((string?)raw["x"]![0]!["sha256"], (string?)raw["x"]![0]!["approvedAt"], (string?)raw["note"]));
        Assert.True(after.AllowScriptActions);
    }
}
