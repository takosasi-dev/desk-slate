// docs\ext-tiles.md に載せた例を、そのまま取り出して動かし、本物の見張りで結果が OK になるかを見る(追補1 FR-9・AC-11)。
// 例は環境変数 APPDATA の下へ書くので、子プロセスの APPDATA を一時フォルダに替える(本物の %APPDATA%\DeskSlate\ext には書かない)。窓は出さない。
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DeskSlate.Core;

namespace DeskSlate.Platform.Tests;

public sealed class ExtTileDocTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("deskslate-extdoc-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>文書の、その言語のただ 1 つの囲み。</summary>
    private static string Code(string lang) =>
        Assert.Single(Regex.Matches(File.ReadAllText(Path.Combine(Repo.Pc, "..", "docs", "ext-tiles.md")), $"```{lang}\r?\n(.*?)```", RegexOptions.Singleline)).Groups[1].Value;

    [Fact]
    public void 形の例は検査を通る() =>
        Assert.Equal(["today", "overdue"], ExtTileParser.Parse(Encoding.UTF8.GetBytes(Code("json")), new DateTimeOffset(2026, 11, 24, 1, 30, 0, TimeSpan.Zero)).File!.Tiles.Select(t => t.Id));

    [Theory]
    [InlineData("powershell", "uptime", ".ps1", "powershell.exe", "-ExecutionPolicy Bypass -File uptime.ps1")]
    [InlineData("python", "year", ".py", "python", "year.py")]
    [InlineData("csharp", "build", ".cs", "dotnet", "run build.cs")]
    public async Task 例はそのまま動かすと結果が_OK_になる(string lang, string source, string extension, string exe, string args)
    {
        // .ps1 だけは、文書に書いたとおり BOM 付き
        File.WriteAllText(Path.Combine(_root, source + extension), Code(lang), new UTF8Encoding(encoderShouldEmitUTF8Identifier: lang == "powershell"));
        File.WriteAllText(Path.Combine(_root, "NuGet.config"), "<configuration><packageSources><clear /></packageSources></configuration>"); // dotnet run に外へ取りに行かせない
        File.WriteAllText(Path.Combine(_root, "Directory.Build.targets"), "<Project><PropertyGroup><PublishAot>false</PublishAot></PropertyGroup></Project>"); // AOT の部品が要らない、ふつうのビルドにする
        var start = new ProcessStartInfo(exe, args) { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var name in (string[])["APPDATA", "TEMP", "TMP"])
        {
            start.Environment[name] = _root;
        }

        start.Environment["UseSharedCompilation"] = "false"; // 共有のコンパイラのサーバーがこの TEMP で立ち上がると、中の DLL を 10 分掴み、_root を消せない

        Process p;
        try
        {
            p = Process.Start(start)!;
        }
        catch (Win32Exception) when (lang == "python")
        {
            return; // この PC に Python が無い
        }

        using (p)
        {
            var error = p.StandardError.ReadToEndAsync();
            var dir = Path.Combine(_root, "DeskSlate", "ext");
            var time = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(dir, source + ".json")) && !p.HasExited && time.Elapsed < TimeSpan.FromSeconds(90))
            {
                await Task.Delay(50);
            }

            if (lang == "powershell")
            {
                p.Kill(); // 書き続ける例なので、自分で起こした物を止める
            }

            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
            if (lang == "python" && p.ExitCode == 9009)
            {
                return; // Python の代わりに Microsoft Store への案内が動いた
            }

            var store = new ExtTileStore(_ => { });
            using var watcher = new ExtTileWatcher(dir, store, () => true, SystemClock.Instance, _ => { });
            watcher.Scan();
            var row = store.Rows(DateTimeOffset.UtcNow).SingleOrDefault();
            Assert.True(row is { Result: "ok", Tiles: 2 } && row.Name == source, $"{row}\n{await error}");
        }
    }
}
