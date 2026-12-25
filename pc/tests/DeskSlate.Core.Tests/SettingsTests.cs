// 設定の既定値・範囲の外の値の直し・読み書き・壊れたファイルの扱いを確かめる(仕様書 §9.2、FR-30、AC-36)。
using System.Text.Json.Nodes;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    // 仕様書 §9.2 の JSON をそのまま写した物。既定値と項目の名前の正。allowPowerActions は 2026-11-26 に足した(§12 の記録。§9.2 の JSON にはまだ無い)
    // allowRemoteEnter・allowClipboardRead・nowPlayingEnabled は 2026-11-29 の目玉の 4 機能で足した(既定 偽・偽・真)。mixerPresets・mixerCurrentPreset は 2026-12-05(既定 空・"")、mixerAutoPreset は 2026-12-07(既定 偽)、counters は 2026-12-24(既定 空)
    private const string SpecDefaults = """
        {
          "schemaVersion": 1, "port": 47816, "usbEnabled": true, "lanEnabled": false, "autoLaunchAndroidApp": true, "adbPath": "",
          "features": { "panel": true, "mixer": true, "dashboard": true, "scan": true, "pad": true, "ext": true },
          "allowKeyActions": false, "allowScriptActions": false, "allowPowerActions": false,
          "allowRemoteEnter": false, "allowClipboardRead": false, "nowPlayingEnabled": true,
          "panic": false, "panicHotkey": "Ctrl+Alt+P", "blockedApps": [],
          "panel": { "pages": [], "pageRules": [] }, "counters": {},
          "scriptTimeoutSec": 60, "mixerPollMs": 500, "mixerPinned": [], "mixerHidden": [], "mixerPresets": [], "mixerCurrentPreset": "", "mixerAutoPreset": false,
          "dashboard": { "pages": [] }, "monitors": [],
          "sensorHostEnabled": false, "quakeEnabled": false, "quakeBannerSec": 180,
          "obs": { "enabled": false, "port": 4455, "password": "" },
          "weather": { "enabled": false, "name": "", "lat": null, "lon": null },
          "scanMode": "type", "scanSuffix": "enter", "scanKeyIntervalMs": 2, "photoDir": "", "photoToClipboard": false,
          "padSpeed": 1.0, "padScrollInvert": false, "startWithWindows": false, "language": "auto"
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-test-").FullName;
    private readonly FixedClock _clock = new(new DateTime(2026, 11, 24, 1, 2, 3, DateTimeKind.Utc));

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void 既定値は仕様書の_JSON_と同じ()
    {
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(SpecDefaults), JsonNode.Parse(SettingsStore.Serialize(new Settings()))));
    }

    [Fact]
    public void ファイルが無ければ既定値()
    {
        var (settings, broken) = new SettingsStore(SettingsPath, _clock).Load();
        Assert.Equal(47816, settings.Port);
        Assert.Null(broken);
    }

    [Fact]
    public void 保存して読み直すと同じ値になり_パネルの中身も保つ()
    {
        var store = new SettingsStore(SettingsPath, _clock);
        var json = JsonNode.Parse(SpecDefaults)!;
        json["port"] = 50000;
        json["blockedApps"] = new JsonArray("game.exe");
        json["panel"] = JsonNode.Parse(FullPanel);
        File.WriteAllText(SettingsPath, json.ToJsonString());

        var (loaded, _) = store.Load();
        store.Save(loaded);

        Assert.True(JsonNode.DeepEquals(json, JsonNode.Parse(File.ReadAllText(SettingsPath))));
        Assert.Contains("作業", File.ReadAllText(SettingsPath)); // 日本語を \u にしない
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    /// <summary>1 つでも読み落とすと、保存した時に既定へ戻る。項目を足した時は、ここにも既定と違う値を書くまで落ちる。</summary>
    [Fact]
    public void どの項目も_既定と違う値のまま読み直せる()
    {
        var all = new Settings
        {
            Port = 50000, UsbEnabled = false, LanEnabled = true, AutoLaunchAndroidApp = false, AdbPath = @"C:\t\adb.exe",
            Features = new Features { Panel = false, Mixer = false, Dashboard = false, Scan = false, Pad = false, Ext = false },
            AllowKeyActions = true, AllowScriptActions = true, AllowPowerActions = true, AllowRemoteEnter = true, AllowClipboardRead = true, NowPlayingEnabled = false,
            Panic = true, PanicHotkey = "Ctrl+Alt+Q", BlockedApps = ["game.exe"],
            Panel = Of(Button("k", Keys("Ctrl+F5")), Button("c", new TimerAction { Kind = "counter" })) with { PageRules = [new PageRule { Exe = "a.exe", PageId = "p1" }] },
            Counters = new Dictionary<string, int> { ["c"] = 12 },
            ScriptTimeoutSec = 61, MixerPollMs = 501, MixerPinned = ["a.exe"], MixerHidden = ["b.exe"],
            MixerPresets = [new MixerPreset { Id = "p", Name = "p", DeviceId = "d", DeviceName = "e", MasterVolume = 40, MasterMuted = true, Apps = [new MixerPresetApp { Key = "a.exe", Volume = 30, Muted = true }] }], MixerCurrentPreset = "p", MixerAutoPreset = true,
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "d", Name = "d", Tiles = [new DashTileDef { Id = "c", Kind = "clock" }] }] },
            Monitors = [new MonitorDef { Id = "m", Name = "m", Type = "ping", Host = "a" }],
            SensorHostEnabled = true, QuakeEnabled = true, QuakeBannerSec = 181, Obs = new ObsSettings { Enabled = true, Port = 4456, Password = "eA==" },
            Weather = new WeatherSettings { Enabled = true, Name = "a", Lat = 10.25, Lon = -20.5 },
            ScanMode = "clipboard", ScanSuffix = "tab", ScanKeyIntervalMs = 3, PhotoDir = @"C:\t", PhotoToClipboard = true,
            PadSpeed = 2.5, PadScrollInvert = true, StartWithWindows = true, Language = "en",
        };
        var store = new SettingsStore(SettingsPath, _clock);
        store.Save(all);
        var (saved, defaults) = (JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject(), JsonNode.Parse(SpecDefaults)!.AsObject());

        Assert.Equal(["schemaVersion"], saved.Where(p => JsonNode.DeepEquals(p.Value, defaults[p.Key])).Select(p => p.Key));
        Assert.Equal(SettingsStore.Serialize(all), SettingsStore.Serialize(store.Load().Settings));
    }

    [Theory]
    [InlineData("""{ "command": "next" }""")]
    [InlineData("""{ "type": "shell", "command": "x" }""")]
    [InlineData("""{ "type": "keys", "steps": "F5" }""")]
    [InlineData("""{ "type": "toggle", "on": true, "a": { "type": "shell", "command": "x" }, "b": { "type": "media", "command": "mute" } }""")]
    public void 読めない動作はそのボタンだけを使えなくし_ほかの設定は保って元の_JSON_のまま書き戻す(string action)
    {
        var json = JsonNode.Parse(SpecDefaults)!;
        json["port"] = 50000;
        json["panel"] = JsonNode.Parse($$"""{ "pages": [ { "id": "p", "buttons": [ { "id": "b", "action": {{action}} }, { "id": "ok", "col": 1, "action": { "type": "media", "command": "next" } } ] } ], "pageRules": [] }""");
        File.WriteAllText(SettingsPath, json.ToJsonString());
        var store = new SettingsStore(SettingsPath, _clock);

        var (settings, broken) = store.Load();

        Assert.Null(broken);
        Assert.Equal(50000, settings.Port);
        Assert.Equal(new MediaAction { Command = "next" }, settings.Panel.Find("ok")!.Value.Button.Action);
        Assert.NotNull(PanelRules.CheckAction(settings.Panel.Find("b")!.Value.Button.Action)); // 登録の判定に通らない(実行しない)

        store.Save(settings);
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(action), saved["panel"]!["pages"]![0]!["buttons"]![0]!["action"]));
    }

    [Fact]
    public async Task 同時に変えても最後の値がファイルに残る()
    {
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var store = new SettingsStore(SettingsPath, _clock);
        var none = new NoRunners();
        var hub = new DeskHub(new Settings(), store, none, none, none, _clock, logs.Enqueue, () => null);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 12; i++)
            {
                await hub.UpdateAsync(s => s with { ScriptTimeoutSec = s.ScriptTimeoutSec + 1 });
            }
        })));

        Assert.Empty(logs); // 保存できないの行が出ない
        Assert.Equal(60 + (8 * 12), hub.Settings.ScriptTimeoutSec);
        Assert.Equal(hub.Settings.ScriptTimeoutSec, store.Load().Settings.ScriptTimeoutSec);
    }

    [Fact]
    public async Task ほかのアプリが開いている間は待ってから読む()
    {
        var store = new SettingsStore(SettingsPath, _clock);
        store.Save(new Settings { Port = 50000 });
        Task<(Settings Settings, string? BrokenCopy)> load;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            load = Task.Run(store.Load);
            await Task.Delay(300);
            Assert.False(load.IsCompleted);
        }

        Assert.Equal(50000, (await load).Settings.Port);
    }

    [Fact]
    public void 壊れた_JSON_は既定値で起動して元のファイルを残す()
    {
        File.WriteAllText(SettingsPath, "{ \"port\": 50000, ");

        var (settings, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Equal(SettingsStore.Serialize(new Settings()), SettingsStore.Serialize(settings));
        Assert.Equal(Path.Combine(_dir, $"settings.broken-{_clock.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json"), broken);
        Assert.Equal("{ \"port\": 50000, ", File.ReadAllText(broken!));
        Assert.False(File.Exists(SettingsPath));
    }

    [Theory]
    [InlineData("""{ "port": 1023, "scriptTimeoutSec": 4, "mixerPollMs": 199, "quakeBannerSec": 29, "scanMode": "paste", "scanSuffix": "space", "scanKeyIntervalMs": -1, "padSpeed": 0.4, "blockedApps": null }""")]
    [InlineData("""{ "port": 65536, "scriptTimeoutSec": 601, "mixerPollMs": 2001, "quakeBannerSec": 601, "scanMode": "", "scanSuffix": null, "scanKeyIntervalMs": 51, "padSpeed": 3.1 }""")]
    public void 範囲の外の値は_下も上も表の値に直る(string json)
    {
        File.WriteAllText(SettingsPath, json);

        var (s, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Null(broken);
        Assert.Equal((47816, 60, 500, 180, "type", "enter", 2, 1.0),
            (s.Port, s.ScriptTimeoutSec, s.MixerPollMs, s.QuakeBannerSec, s.ScanMode, s.ScanSuffix, s.ScanKeyIntervalMs, s.PadSpeed));
        Assert.Empty(s.BlockedApps);
    }

    [Theory]
    [InlineData(1024, 5, 200, 30, 0, 0.5)]
    [InlineData(65535, 600, 2000, 600, 50, 3.0)]
    public void 範囲の端の値はそのまま使う(int port, int script, int poll, int banner, int interval, double speed)
    {
        File.WriteAllText(SettingsPath, SettingsStore.Serialize(new Settings { Port = port, ScriptTimeoutSec = script, MixerPollMs = poll, QuakeBannerSec = banner, ScanKeyIntervalMs = interval, PadSpeed = speed }));

        var (s, _) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Equal((port, script, poll, banner, interval, speed), (s.Port, s.ScriptTimeoutSec, s.MixerPollMs, s.QuakeBannerSec, s.ScanKeyIntervalMs, s.PadSpeed));
    }

    /// <summary>手で直した設定の、どの並びに null が混ざっても、落ちずに読める(ほかの項目も捨てない)。</summary>
    [Fact]
    public void どの並びに_null_が混ざっても読める()
    {
        var full = SettingsStore.Serialize(new Settings
        {
            PadSpeed = 2, BlockedApps = ["game.exe"], MixerPinned = ["a.exe"], MixerHidden = ["b.exe"],
            Panel = Of(
                Button("k", Keys("Ctrl+F5")),
                Button("t", new ToggleAction { A = Keys("Ctrl+A"), B = new ScriptAction { Path = "a.ps1", Args = ["x"] } }),
                Button("m", new MultiAction { Steps = [new() { Action = Keys("Ctrl+B") }] }),
                Button("o", new OpenAction { Kind = "app", Target = "a.exe", Args = ["-a"] }) with { LongAction = Keys("Ctrl+C") }) with { PageRules = [new PageRule { Exe = "a.exe", PageId = "p1" }] },
            Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "d", Name = "d", Tiles = [new DashTileDef { Id = "c", Kind = "clock" }] }] },
            Monitors = [new MonitorDef { Id = "m", Name = "m" }],
            MixerPresets = [new MixerPreset { Id = "p", Name = "p", DeviceId = "d", Apps = [new MixerPresetApp()] }],
        });
        static IEnumerable<JsonArray> Arrays(JsonNode? n) => n switch
        {
            JsonArray a => a.SelectMany(Arrays).Prepend(a),
            JsonObject o => o.SelectMany(p => Arrays(p.Value)),
            _ => [],
        };

        var count = Arrays(JsonNode.Parse(full)).Count();
        Assert.True(count >= 20, $"{count}"); // 上の見本に、並びの種類が全部入っている
        for (var i = 0; i < count; i++)
        {
            var broken = JsonNode.Parse(full)!;
            var at = Arrays(broken).ElementAt(i);
            at.Insert(0, null);
            File.WriteAllText(SettingsPath, broken.ToJsonString());
            var (read, renamed) = new SettingsStore(SettingsPath, _clock).Load();
            Assert.True(renamed is null && read.PadSpeed == 2 && SettingsStore.Serialize(read).Length > 0, at.GetPath());
            Assert.True(read.BlockedApps.Concat(read.MixerPinned).Concat(read.MixerHidden).All(x => x is not null), at.GetPath()); // 使う側(ミキサー)は、null が無いと見なしている
        }
    }

    /// <summary>
    /// 手で書いたダッシュボードと監視。どちらも ID だけで引くので、同じ ID が残ると、別のタイルやページが一緒に変わり、監視は 2 つが互いを作り直し続けて一度も終わらない。
    /// </summary>
    [Fact]
    public void ダッシュボードと監視の_ID_の無い物と重なる物には新しい_ID_を付け_欠けた文字は空にする()
    {
        File.WriteAllText(SettingsPath, """
            { "dashboard": { "pages": [
                { "id": "p", "name": "1", "tiles": [ { "id": "t", "kind": null, "title": null }, { "id": "t", "kind": "monitor", "title": "重なる", "monitorId": "m" }, { "kind": "clock" }, { "id": "p", "kind": "cpu" } ] },
                { "id": "p", "name": null, "tiles": [ { "id": "t", "kind": "memory" } ] },
                { "id": "p-2", "name": "名前が先に使われそうな物" }, { "id": null, "name": "ID が null" } ] },
              "monitors": [ { "id": "m", "name": null, "type": null }, { "id": "m", "name": "重なる", "type": "ping", "host": "a" }, { "name": "ID が無い", "type": "ping", "host": "b" } ] }
            """);
        var read = new SettingsStore(SettingsPath, _clock).Load().Settings;

        var (pages, monitors) = (read.Dashboard.Pages, read.Monitors);
        List<string> ids = [.. pages.SelectMany(p => p.Tiles.Select(t => t.Id).Prepend(p.Id))];
        Assert.DoesNotContain("", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(("p", "p-2", "t"), (pages[0].Id, pages[2].Id, pages[0].Tiles[0].Id)); // 前からある ID は、先の物が持ち続ける(作った ID が取らない)
        Assert.Equal(["m"], monitors.Select(m => m.Id).Where(id => id == "m"));
        Assert.Equal(3, monitors.Select(m => m.Id).Where(id => id.Length > 0).Distinct().Count());
        Assert.Equal(("m", "", ""), (monitors[0].Id, monitors[0].Name, monitors[0].Type)); // 監視の種類が無い物は、見回らず画面で直せる(bad_type)
        Assert.Equal("m", pages[0].Tiles[1].MonitorId);
        Assert.Equal(5, read.Dashboard.ToLayout().Pages.Sum(p => p.Tiles.Count)); // 端末へ送る形にもでき、1 つも落ちない
        Assert.Equal(SettingsStore.Serialize(read), SettingsStore.Serialize(read.Normalize())); // 直した物は、もう変わらない
    }

    [Fact]
    public void ページの行と列が無ければ_3_行_5_列にする()
    {
        File.WriteAllText(SettingsPath, """{ "panel": { "pages": [ { "id": "p1", "name": "作業" } ], "pageRules": [ { "exe": "Code.EXE", "pageId": "p1" } ] } }""");

        var (s, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Null(broken);
        var page = Assert.Single(s.Panel.Pages);
        Assert.Equal((3, 5), (page.Rows, page.Cols));
        Assert.Equal("code.exe", Assert.Single(s.Panel.PageRules).Exe);
    }

    [Fact]
    public async Task ファイルに書けない間は知らせの印を立て_書けるようになったら最後の値を書く()
    {
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var store = new SettingsStore(SettingsPath, _clock);
        store.Save(new Settings());
        var none = new NoRunners();
        var hub = new DeskHub(new Settings(), store, none, none, none, _clock, logs.Enqueue, () => null) { SaveRetry = TimeSpan.FromMilliseconds(50) };
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None)) // 同期ソフトなどが開いている
        {
            await hub.UpdateAsync(s => s with { ScriptTimeoutSec = 61 });
            await hub.UpdateAsync(s => s with { ScriptTimeoutSec = 62 });
            Assert.True(hub.SaveFailed);
            Assert.Single(logs); // 書けないの 1 行だけ
        }

        for (var i = 0; i < 100 && hub.SaveFailed; i++)
        {
            await Task.Delay(50);
        }

        Assert.False(hub.SaveFailed);
        Assert.Equal(62, store.Load().Settings.ScriptTimeoutSec);
    }

    [Fact]
    public void 形の合わない承認は未承認に戻し_type_が後ろにあっても読む()
    {
        File.WriteAllText(SettingsPath, """{ "panel": { "pages": [ { "id": "p1", "name": "a", "buttons": [ { "id": "b", "action": { "path": "D:\\s\\a.ps1", "sha256": "zz", "approvedAt": "2026-11-24T10:00:00+09:00", "type": "script" } } ] } ] } }""");

        var (s, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Null(broken);
        var action = Assert.IsType<ScriptAction>(s.Panel.Pages[0].Buttons[0].Action);
        Assert.False(action.Approved);
        Assert.Null(action.ApprovedAt);
    }

    [Fact]
    public void 端末へ送る形に動作の中身が載らない()
    {
        var panel = System.Text.Json.JsonSerializer.Deserialize<Panel>(FullPanel, SettingsStore.Options)!.Normalize();

        var json = System.Text.Encoding.UTF8.GetString(MessageJson.Serialize(panel.ToLayout()));

        foreach (var banned in new[] { "action", "target", "path", "steps", "sha256", "x.exe", "a.ps1", "kind", "command" })
        {
            Assert.DoesNotContain(banned, json, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(["b1", "b2", "b3", "b4"], panel.ToLayout().Pages[0].Buttons.Select(b => b.Id));
        Assert.Equal("作業モード", panel.ToLayout().Pages[0].Buttons[0].Label);
    }

    private const string FullPanel = """
        {
          "pages": [ { "id": "p1", "name": "作業", "rows": 3, "cols": 5, "buttons": [
            { "id": "b1", "row": 0, "col": 0, "label": "作業モード", "color": "blue", "icon": "play",
              "action": { "type": "open", "kind": "app", "target": "C:\\Tools\\x.exe", "args": ["-a"] } },
            { "id": "b2", "row": 0, "col": 1, "label": "ミュート", "color": "red", "icon": null,
              "action": { "type": "keys", "steps": [ { "mods": ["ctrl", "shift"], "key": "M" } ] } },
            { "id": "b3", "row": 1, "col": 0, "label": "再生", "color": "teal", "icon": "play",
              "action": { "type": "media", "command": "playPause" } },
            { "id": "b4", "row": 1, "col": 1, "label": "ビルド", "color": "green", "icon": null,
              "action": { "type": "script", "path": "D:\\s\\a.ps1", "args": [], "sha256": "3f9a1c0b77e2000000000000000000000000000000000000000000000000abcd", "approvedAt": "2026-11-24T10:00:00+09:00" } }
          ] } ],
          "pageRules": [ { "exe": "code.exe", "pageId": "p1" } ]
        }
        """;

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public long NowUs => 0;

        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
