// 設定の既定値・範囲の外の値の直し・読み書き・壊れたファイルの扱いを確かめる(仕様書 §9.2、FR-30、AC-36)。
using System.Text.Json.Nodes;

namespace DeskSlate.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    // 仕様書 §9.2 の JSON をそのまま写した物。既定値と項目の名前の正。allowPowerActions は 2026-11-26 に足した(§12 の記録。§9.2 の JSON にはまだ無い)
    // allowRemoteEnter・allowClipboardRead・nowPlayingEnabled は 2026-11-29 の目玉の 4 機能で足した(既定 偽・偽・真)。mixerPresets・mixerCurrentPreset は 2026-12-05(既定 空・"")、mixerAutoPreset は 2026-12-07(既定 偽)
    private const string SpecDefaults = """
        {
          "schemaVersion": 1, "port": 47816, "usbEnabled": true, "lanEnabled": false, "autoLaunchAndroidApp": true, "adbPath": "",
          "features": { "panel": true, "mixer": true, "dashboard": true, "scan": true, "pad": true },
          "allowKeyActions": false, "allowScriptActions": false, "allowPowerActions": false,
          "allowRemoteEnter": false, "allowClipboardRead": false, "nowPlayingEnabled": true,
          "panic": false, "panicHotkey": "Ctrl+Alt+P", "blockedApps": [],
          "panel": { "pages": [], "pageRules": [] },
          "scriptTimeoutSec": 60, "mixerPollMs": 500, "mixerPinned": [], "mixerHidden": [], "mixerPresets": [], "mixerCurrentPreset": "", "mixerAutoPreset": false,
          "dashboard": { "pages": [] }, "monitors": [],
          "sensorHostEnabled": false, "quakeEnabled": false, "quakeBannerSec": 180,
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

    [Theory]
    [InlineData("""{ "command": "next" }""")]
    [InlineData("""{ "type": "shell", "command": "x" }""")]
    public void type_の無い_知らない動作の設定は壊れたファイルとして既定値で読む(string action)
    {
        var json = JsonNode.Parse(SpecDefaults)!;
        json["panel"] = JsonNode.Parse($$"""{ "pages": [ { "id": "p", "buttons": [ { "id": "b", "action": {{action}} } ] } ], "pageRules": [] }""");
        File.WriteAllText(SettingsPath, json.ToJsonString());

        var (settings, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Empty(settings.Panel.Pages);
        Assert.NotNull(broken);
        Assert.True(File.Exists(broken));
    }

    [Fact]
    public void 壊れた_JSON_は既定値で起動して元のファイルを残す()
    {
        File.WriteAllText(SettingsPath, "{ \"port\": 50000, ");

        var (settings, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Equal(47816, settings.Port);
        Assert.Equal(Path.Combine(_dir, $"settings.broken-{_clock.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json"), broken);
        Assert.Equal("{ \"port\": 50000, ", File.ReadAllText(broken!));
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void 範囲の外の値は表の値に直る()
    {
        File.WriteAllText(SettingsPath, """
            { "port": 80, "scriptTimeoutSec": 4, "mixerPollMs": 2001, "quakeBannerSec": 29, "scanMode": "paste",
              "scanSuffix": "space", "scanKeyIntervalMs": 51, "padSpeed": 3.1, "blockedApps": null }
            """);

        var (s, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Null(broken);
        Assert.Equal((47816, 60, 500, 180, "type", "enter", 2, 1.0),
            (s.Port, s.ScriptTimeoutSec, s.MixerPollMs, s.QuakeBannerSec, s.ScanMode, s.ScanSuffix, s.ScanKeyIntervalMs, s.PadSpeed));
        Assert.Empty(s.BlockedApps);
    }

    [Fact]
    public void 範囲の端の値はそのまま使う()
    {
        File.WriteAllText(SettingsPath, """{ "port": 1024, "scriptTimeoutSec": 600, "mixerPollMs": 200, "padSpeed": 0.5, "scanKeyIntervalMs": 0 }""");

        var (s, _) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.Equal((1024, 600, 200, 0.5, 0), (s.Port, s.ScriptTimeoutSec, s.MixerPollMs, s.PadSpeed, s.ScanKeyIntervalMs));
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
    public void 知らない種類の動作があればファイル全体を壊れているとして扱う()
    {
        File.WriteAllText(SettingsPath, """{ "panel": { "pages": [ { "id": "p1", "name": "a", "buttons": [ { "id": "b", "action": { "type": "shell", "cmd": "x" } } ] } ] } }""");

        var (s, broken) = new SettingsStore(SettingsPath, _clock).Load();

        Assert.NotNull(broken);
        Assert.Empty(s.Panel.Pages);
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
