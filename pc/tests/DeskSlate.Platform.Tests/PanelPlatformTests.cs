// パネルの動作の本物(Platform)を、OS に何もさせずに確かめる: INPUT の並びと大きさ、開き方の形、exe 名の引き方、窓を出さない cmd.exe でのジョブ。
// SendInput を呼ぶ・何かを開く・前面の窓を変えるテストは書かない(Send・Open は呼ばない)。
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DeskSlate.Core;
using DeskSlate.Platform;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform.Tests;

public class PanelPlatformTests
{
    [Fact]
    public void INPUT_と_ジョブの制限の大きさは_x64_の大きさ()
    {
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(40, Marshal.SizeOf<INPUT>());
        Assert.Equal(144, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
    }

    [Fact]
    public void キーの並びは同じ順の_INPUT_になり_離す物に_KEYUP_が付く()
    {
        // Ctrl+Shift+Left: Ctrl 押す → Shift 押す → Left 押す → Left 離す → Shift 離す → Ctrl 離す
        InputEvent[] events =
        [
            new(InputKind.Key, 0x11, true), new(InputKind.Key, 0x10, true), new(InputKind.Key, 0x25, true),
            new(InputKind.Key, 0x25, false), new(InputKind.Key, 0x10, false), new(InputKind.Key, 0x11, false),
        ];
        var built = SendInputKeySender.Build(events);
        Assert.Equal(6, built.Length);
        Assert.All(built, i => Assert.Equal(InputKeyboard, i.type));
        Assert.Equal(events.Select(e => e.Code), built.Select(i => i.U.ki.wVk));
        Assert.Equal(new uint[] { 0, 0, KeyEventExtendedKey, KeyEventExtendedKey | KeyEventKeyUp, KeyEventKeyUp, KeyEventKeyUp }, built.Select(i => i.U.ki.dwFlags));
        Assert.All(built, i => Assert.NotEqual(0, i.U.ki.wScan));
    }

    [Theory]
    [InlineData(0x7C)] // F13
    [InlineData(0x7D)] // F14
    [InlineData(0x7E)] // F15
    public void キーには走査コードも入る(ushort vk)
    {
        // 走査コードが 0 のキーは、Raw Input で読むアプリ(Discord のキー割り当てなど)が拾わない事がある
        var built = SendInputKeySender.Build([new(InputKind.Key, vk, true), new(InputKind.Key, vk, false)]);
        Assert.All(built, i => Assert.NotEqual(0, i.U.ki.wScan));
        Assert.All(built, i => Assert.Equal(vk, i.U.ki.wVk));
        Assert.Equal(built[0].U.ki.wScan, built[1].U.ki.wScan);
    }

    [Theory]
    [InlineData(0xB3, true)] // 再生と一時停止
    [InlineData(0xB0, true)] // 次
    [InlineData(0xB1, true)] // 前
    [InlineData(0xAF, true)] // 音量を上げる
    [InlineData(0xAE, true)] // 音量を下げる
    [InlineData(0xAD, true)] // ミュート
    [InlineData(0x26, true)] // 上
    [InlineData(0x2E, true)] // Delete
    [InlineData(0x2C, true)] // PrintScreen
    [InlineData(0x6F, true)] // テンキーの /
    [InlineData(0x5B, true)] // 左 Win
    [InlineData(0x41, false)] // A
    [InlineData(0x0D, false)] // Enter
    [InlineData(0x70, false)] // F1
    [InlineData(0x67, false)] // テンキーの 7
    [InlineData(0x90, false)] // NumLock は拡張キーでない
    [InlineData(0x11, false)] // Ctrl(左右を問わない名前)
    public void 拡張キーの印(ushort vk, bool extended)
    {
        var down = SendInputKeySender.Build([new(InputKind.Key, vk, true)])[0];
        Assert.Equal(extended, (down.U.ki.dwFlags & KeyEventExtendedKey) != 0);
    }

    [Fact]
    public void マウスのボタンは左と右の押すと離す()
    {
        var built = SendInputKeySender.Build(
        [
            new(InputKind.MouseButton, 1, true), new(InputKind.MouseButton, 1, false),
            new(InputKind.MouseButton, 2, true), new(InputKind.MouseButton, 2, false),
        ]);
        Assert.All(built, i => Assert.Equal(InputMouse, i.type));
        Assert.Equal(new[] { MouseLeftDown, MouseLeftUp, MouseRightDown, MouseRightUp }, built.Select(i => i.U.mi.dwFlags));
        Assert.All(built, i => Assert.Equal((0, 0, 0u), (i.U.mi.dx, i.U.mi.dy, i.U.mi.mouseData)));
    }

    [Fact]
    public void 知らないマウスのボタンは並びを作らない()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SendInputKeySender.Build([new(InputKind.Key, 0x41, true), new(InputKind.MouseButton, 3, true)]));
        Assert.Empty(SendInputKeySender.Build([]));
    }

    [Theory]
    [InlineData("url", "https://example.com/a?b=c")]
    [InlineData("url", "HTTP://example.com")]
    [InlineData("file", @"C:\x\a.txt")]
    [InlineData("folder", @"C:\x")]
    public void 開き方は動詞_open_とシェル(string kind, string target)
    {
        var info = ShellOpener.StartInfoOf(new OpenAction { Kind = kind, Target = target, Args = ["--x"] });
        Assert.NotNull(info);
        Assert.Equal("open", info.Verb);
        Assert.True(info.UseShellExecute);
        Assert.Equal(target, info.FileName);
        Assert.Empty(info.ArgumentList); // 引数は app だけ
    }

    [Fact]
    public void app_には登録した引数を_1_つずつ渡す()
    {
        var info = ShellOpener.StartInfoOf(new OpenAction { Kind = "app", Target = @"C:\x\a.exe", Args = ["--new-window", "a b", "\"q\""] });
        Assert.NotNull(info);
        Assert.Equal("open", info.Verb);
        Assert.Equal(new[] { "--new-window", "a b", "\"q\"" }, info.ArgumentList);
    }

    [Theory]
    [InlineData("url", "ftp://example.com")]
    [InlineData("url", "file:///C:/Windows/System32/calc.exe")]
    [InlineData("url", "javascript:alert(1)")]
    [InlineData("url", "example.com")]
    [InlineData("url", " https://example.com")]
    [InlineData("url", "")]
    [InlineData("app", "")]
    [InlineData("file", "  ")]
    [InlineData("shell", @"C:\x\a.exe")]
    [InlineData("", "https://example.com")]
    public void 決まりの外は開かない(string kind, string target)
    {
        var action = new OpenAction { Kind = kind, Target = target };
        Assert.Null(ShellOpener.StartInfoOf(action));
        Assert.False(new ShellOpener().Open(action)); // 形で断るので何も開かない
    }

    [Fact]
    public void 無い物は開かず_Exists_は種類ごとに見る()
    {
        var opener = new ShellOpener();
        var missing = Path.Combine(Path.GetTempPath(), "deskslate-missing-" + Guid.NewGuid().ToString("N"));
        Assert.False(opener.Open(new OpenAction { Kind = "file", Target = missing + ".txt" }));
        Assert.False(opener.Open(new OpenAction { Kind = "folder", Target = missing }));
        Assert.False(opener.Open(new OpenAction { Kind = "app", Target = missing + ".exe" }));

        var exe = Environment.ProcessPath!;
        Assert.True(opener.Exists("app", exe));
        Assert.True(opener.Exists("file", exe));
        Assert.False(opener.Exists("folder", exe));
        Assert.True(opener.Exists("folder", Path.GetDirectoryName(exe)!));
        Assert.False(opener.Exists("url", "https://example.com"));
    }

    [Fact]
    public void 自分のプロセスの_exe_名が小文字で取れる()
    {
        var expected = Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant();
        Assert.Equal(expected, ExeNameOf((uint)Environment.ProcessId));
        Assert.Null(ExeNameOfWindow(IntPtr.Zero));
    }

    [Fact]
    public void 動いているアプリの一覧は小文字で重なりなく名前順で自分を含む()
    {
        var names = RunningApps.ExeNames();
        Assert.Contains(Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant(), names);
        Assert.Equal(names.Distinct().Order(StringComparer.Ordinal), names);
        Assert.All(names, n => Assert.Equal(n.ToLowerInvariant(), n));
    }

    [Fact]
    public void 窓を持つアプリの一覧は小文字で重なりなく自分を含まない()
    {
        // 中身は依頼者の画面しだいなので見ない(空でもよい)。形だけ
        var apps = RunningApps.WindowApps();
        Assert.Equal(apps.Select(a => a.Exe).Distinct(), apps.Select(a => a.Exe));
        Assert.All(apps, a => Assert.Equal(a.Exe.ToLowerInvariant(), a.Exe));
        Assert.All(apps, a => Assert.NotEmpty(a.Title));
        Assert.DoesNotContain(Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant(), apps.Select(a => a.Exe));
    }

    [Fact]
    public void 前面の見張りは作って捨てられる()
    {
        // 値は依頼者の前面しだいなので見ない。形だけ(null か exe 名)
        using var watcher = new ForegroundWatcher();
        var current = watcher.Current; // 読むたびに引き直すので 1 回だけ読む
        Assert.True(current is null || current == current.ToLowerInvariant());
    }

    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static ScriptCommand CmdOf(params string[] args) => new(Cmd, ["/d", "/c", .. args], Path.GetTempPath());

    [Fact]
    public async Task ジョブ_終了コードを返す()
    {
        using var p = new JobScriptHost().Start(CmdOf("exit", "3"));
        Assert.NotNull(p);
        Assert.Equal(3, await p.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task ジョブ_作業フォルダと出力が届く()
    {
        var dir = Path.GetTempPath().TrimEnd('\\');
        using var p = new JobScriptHost().Start(new ScriptCommand(Cmd, ["/d", "/c", "cd"], dir));
        Assert.NotNull(p);
        Assert.Equal(0, await p.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(dir + "\n", p.OutputHead, ignoreCase: true);
    }

    [Fact]
    public async Task ジョブ_出力は標準エラーと合わせて先頭_4000_文字だけ()
    {
        // 1 行 12 文字(10 文字 + 空白 + 改行)を 600 行 = 7,200 文字。半分は標準エラーへ
        using var p = new JobScriptHost().Start(CmdOf("for /l %i in (1,1,300) do @(echo 0123456789 & echo 0123456789 1>&2)"));
        Assert.NotNull(p);
        Assert.Equal(0, await p.Exited.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(JobScriptHost.MaxOutput, p.OutputHead.Length);
        Assert.StartsWith("0123456789", p.OutputHead, StringComparison.Ordinal);
    }

    // 子(ping)を起動して番号を書き出すスクリプト。子は標準出力の口を受け継いで 30 秒動く。窓は出ない
    private static ScriptCommand Parent(string then) => new(
        Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        ["-NoProfile", "-NonInteractive", "-Command", $"$p = Start-Process ping.exe -ArgumentList '-n 30 127.0.0.1' -NoNewWindow -PassThru; 'pid=' + $p.Id; {then}"],
        Path.GetTempPath());

    private static async Task<Process> ChildOf(IScriptProcess p)
    {
        for (var i = 0; i < 600; i++) // 30 秒まで。PC が混んでいると、PowerShell の起動だけで 10 秒を超える
        {
            var line = p.OutputHead.Split('\n').FirstOrDefault(l => l.StartsWith("pid=", StringComparison.Ordinal));
            if (line is not null)
            {
                return Process.GetProcessById(int.Parse(line[4..], System.Globalization.CultureInfo.InvariantCulture));
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("子の番号が出ない");
    }

    [Fact]
    public async Task ジョブ_Kill_で子まで終わる()
    {
        using var p = new JobScriptHost().Start(Parent("Start-Sleep 30"));
        Assert.NotNull(p);
        using var child = await ChildOf(p);
        Assert.False(p.Exited.IsCompleted);
        p.Kill();
        await p.Exited.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(child.WaitForExit(5000));
        p.Kill(); // 2 回目も例外にならない
    }

    [Fact]
    public async Task ジョブ_終わったスクリプトは子を待たず_子は残る()
    {
        // 「アプリを開くだけのスクリプト」のまね: 子が出力の口を持ったまま動き続ける
        var p = new JobScriptHost().Start(Parent("exit 0"));
        Assert.NotNull(p);
        using var child = await ChildOf(p);
        try
        {
            Assert.Equal(0, await p.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
            p.Dispose();
            await Task.Delay(500);
            Assert.False(child.HasExited);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    [Fact]
    public async Task ジョブ_動いている途中で閉じると子まで終わる()
    {
        var p = new JobScriptHost().Start(Parent("Start-Sleep 30"));
        Assert.NotNull(p);
        using var child = await ChildOf(p);
        p.Dispose(); // DeskSlate の終了
        Assert.True(child.WaitForExit(5000));
    }

    [Fact]
    public async Task ジョブ_標準入力は閉じてあるので待たずに進む()
    {
        using var p = new JobScriptHost().Start(CmdOf("pause"));
        Assert.NotNull(p);
        await p.Exited.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void ジョブ_起動できなければ_null()
    {
        var missing = Path.Combine(Path.GetTempPath(), "deskslate-missing-" + Guid.NewGuid().ToString("N") + ".exe");
        Assert.Null(new JobScriptHost().Start(new ScriptCommand(missing, [], Path.GetTempPath())));
    }
}
