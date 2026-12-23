// スクリプトの承認(SHA-256・状態・起動のしかた)とパネルの書き出しと読み込みを確かめる(AC-10・AC-12・FR-12)。
// ファイルは一時フォルダに作る。スクリプトは起動しない。
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public class ScriptApprovalTests
{
    [Fact]
    public void 事実は大きさと小文字の_SHA_256()
    {
        using var s = new TempScript(content: "exit 0\n");
        var facts = ScriptApproval.Inspect(s.Path)!;

        Assert.Equal(s.Path, facts.Path);
        Assert.Equal(7, facts.Bytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("exit 0\n"))), facts.Sha256);
        Assert.Equal(File.GetLastWriteTimeUtc(s.Path), facts.LastWriteUtc.UtcDateTime);
        Assert.Null(ScriptApproval.Inspect(s.Path + ".none"));
    }

    [Fact]
    public void 承認すると_sha256_と_approvedAt_を書く_別の場所の事実では承認しない()
    {
        using var s = new TempScript();
        var approved = s.Approved();

        Assert.True(approved.Approved);
        Assert.Equal(ScriptApproval.Inspect(s.Path)!.Sha256, approved.Sha256);
        Assert.Equal("2026-11-25T09:00:00+09:00", approved.ApprovedAt);
        Assert.Throws<ArgumentException>(() => ScriptApproval.Approve(new ScriptAction { Path = @"C:\other.ps1" }, ScriptApproval.Inspect(s.Path)!, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void AC10_状態は毎回読み直す()
    {
        using var s = new TempScript();
        var approved = s.Approved();
        Assert.Equal(ScriptStatus.Unapproved, ScriptApproval.StatusOf(new ScriptAction { Path = s.Path }));
        Assert.Equal(ScriptStatus.Approved, ScriptApproval.StatusOf(approved));

        s.AppendByte();
        Assert.Equal(ScriptStatus.Changed, ScriptApproval.StatusOf(approved));
        Assert.Equal(ScriptStatus.Approved, ScriptApproval.StatusOf(s.Approved()));

        File.Delete(s.Path);
        Assert.Equal(ScriptStatus.Missing, ScriptApproval.StatusOf(approved));
        Assert.Equal(ScriptStatus.Missing, ScriptApproval.StatusOf(new ScriptAction { Path = s.Path }));
    }

    [Fact]
    public void AC12_ps1_は_NoProfile_NonInteractive_File_場所_引数の順で_ExecutionPolicy_を付けない()
    {
        var cmd = ScriptApproval.CommandOf(new ScriptAction { Path = @"D:\scripts\a b.ps1", Args = ["-Name", "x y"] });

        Assert.Equal(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), cmd.FileName);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-File", @"D:\scripts\a b.ps1", "-Name", "x y"], cmd.Args);
        Assert.DoesNotContain(cmd.Args, a => a.Contains("ExecutionPolicy", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(@"D:\scripts", cmd.WorkingDirectory);
    }

    [Fact]
    public void bat_cmd_は_cmd_の_d_c_exe_は直接()
    {
        var bat = ScriptApproval.CommandOf(new ScriptAction { Path = @"C:\s\a.BAT" });
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), bat.FileName);
        Assert.Equal(["/d", "/c", @"C:\s\a.BAT"], bat.Args);

        var exe = ScriptApproval.CommandOf(new ScriptAction { Path = @"C:\Tools\x.exe", Args = ["--y"] });
        Assert.Equal((@"C:\Tools\x.exe", @"C:\Tools"), (exe.FileName, exe.WorkingDirectory));
        Assert.Equal(["--y"], exe.Args);

        Assert.Throws<ArgumentException>(() => ScriptApproval.CommandOf(new ScriptAction { Path = @"C:\s\a.vbs" }));
    }

    [Fact]
    public void 書き出して読み込むと同じパネルで_スクリプトは未承認になる()
    {
        using var s = new TempScript();
        var panel = Of(Button("b1", s.Approved("x")), Button("b2", Keys("ctrl+shift+M"), "日本語のラベル"), Button("b3", new OpenAction { Kind = "app", Target = @"C:\Tools\x.exe", Args = ["-a"] })) with
        {
            PageRules = [new PageRule { Exe = "code.exe", PageId = "p1" }],
        };

        var json = PanelFile.Export(panel);
        var back = PanelFile.Import(json);

        Assert.Contains("日本語のラベル", json, StringComparison.Ordinal); // \u にしない
        Assert.Contains("\"type\": \"script\"", json, StringComparison.Ordinal);
        var script = Assert.IsType<ScriptAction>(back.Pages[0].Buttons[0].Action);
        Assert.False(script.Approved);
        Assert.Null(script.ApprovedAt);
        Assert.Equal(["x"], script.Args);
        Assert.Equal(PanelFile.Export(panel.WithoutApprovals()), PanelFile.Export(back));
        Assert.Equal("code.exe", Assert.Single(back.PageRules).Exe);
    }

    [Theory]
    [InlineData("""{ "pages": [ { "id": "p", "buttons": [ { "id": "b", "action": { "type": "shell", "command": "x" } } ] } ] }""")]
    [InlineData("""{ "pages": [ { "id": "p", "buttons": [ { "id": "b", "action": { "command": "x" } } ] } ] }""")]
    [InlineData("{ not json")]
    [InlineData("null")]
    public void 読めない_知らない種類の動作があるファイルは_JsonException(string json) =>
        Assert.ThrowsAny<JsonException>(() => PanelFile.Import(json));

    [Fact]
    public void 読み込みは範囲の外を直す()
    {
        var back = PanelFile.Import("""{ "pages": [ { "id": "p", "name": "x", "rows": 9, "cols": 1, "buttons": [ { "id": "b", "color": "pink", "action": { "type": "media", "command": "next" } } ] } ], "pageRules": [ { "exe": "Code.EXE", "pageId": "p" } ] }""");

        Assert.Equal((6, 2), (back.Pages[0].Rows, back.Pages[0].Cols)); // 近い方の端
        Assert.Equal("gray", back.Pages[0].Buttons[0].Color);
        Assert.Equal("code.exe", back.PageRules[0].Exe);
    }
}
