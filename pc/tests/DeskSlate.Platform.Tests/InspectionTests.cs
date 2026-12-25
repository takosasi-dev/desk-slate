// ソースの検査: AC-38(HTTP と WebSocket のクライアントは Platform の Monitors と Quake の外に 0 件)、
// AC-20 の検査の部分と INV-2(SensorHost が Link と Platform を参照せず、ネット・ファイルの書き込み・プロセスの起動の呼び出しが無い)、AC-40 の SensorHost の分(requireAdministrator)と、App と SensorHost の exe に埋め込んだマニフェスト。
using System.IO;
using System.Text.RegularExpressions;

namespace DeskSlate.Platform.Tests;

public partial class InspectionTests
{
    [GeneratedRegex(@"\b(HttpClient|HttpClientHandler|SocketsHttpHandler|HttpMessageInvoker|HttpWebRequest|WebRequest|WebClient|ClientWebSocket)\b|System\.Net\.(Http|WebSockets)\b")]
    private static partial Regex HttpOrWebSocketClient();

    [Fact]
    public void AC38_HTTP_と_WebSocket_のクライアントは_Monitors_と_Quake_と_Obs_と_Weather_の外に無い()
    {
        string[] allowed =
        [
            Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Monitors") + Path.DirectorySeparatorChar,
            Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Quake") + Path.DirectorySeparatorChar,
            Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Obs") + Path.DirectorySeparatorChar, // この PC の中の OBS だけ(ObsPlatformTests が住所を見張る)
            Path.Combine(Repo.Pc, "src", "DeskSlate.Platform", "Weather") + Path.DirectorySeparatorChar,
        ];
        var hits = Sources(Path.Combine(Repo.Pc, "src"))
            .Where(f => !allowed.Any(a => f.StartsWith(a, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(f => CodeLines(f).Where(l => HttpOrWebSocketClient().IsMatch(l.Text)).Select(l => $"{Path.GetRelativePath(Repo.Pc, f)}:{l.No}: {l.Text.Trim()}"))
            .ToList();
        Assert.True(hits.Count == 0, string.Join("\n", hits));

        // 検査そのものが効いていること(許したフォルダの中には実際にある)
        Assert.Contains(Sources(allowed[0]).Concat(Sources(allowed[1])), f => CodeLines(f).Any(l => HttpOrWebSocketClient().IsMatch(l.Text)));
    }

    [Fact]
    public void AC20_SensorHost_は_Link_と_Platform_を参照しない()
    {
        var csproj = File.ReadAllText(Path.Combine(Repo.Pc, "src", "DeskSlate.SensorHost", "DeskSlate.SensorHost.csproj"));
        Assert.DoesNotContain("DeskSlate.Link", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("DeskSlate.Platform", csproj, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("System.Net")]
    [InlineData("File.Write")]
    [InlineData("Process.Start")]
    [InlineData("HttpClient")]
    [InlineData("Socket")]
    public void AC20_INV2_SensorHost_のソースに禁じた呼び出しが無い(string forbidden)
    {
        var files = Sources(Path.Combine(Repo.Pc, "src", "DeskSlate.SensorHost")).ToList();
        Assert.NotEmpty(files);
        var hits = files.Where(f => File.ReadAllText(f).Contains(forbidden, StringComparison.Ordinal)).Select(f => Path.GetFileName(f)).ToList();
        Assert.True(hits.Count == 0, string.Join(", ", hits));
    }

    [Fact]
    public void INV2_SensorHost_のパイプは書くだけ()
    {
        var program = File.ReadAllText(Path.Combine(Repo.Pc, "src", "DeskSlate.SensorHost", "Program.cs"));
        Assert.Contains("PipeDirection.Out", program, StringComparison.Ordinal);
        Assert.DoesNotContain("PipeDirection.In", program, StringComparison.Ordinal);
        Assert.DoesNotContain(".Read(", program, StringComparison.Ordinal);
    }

    [Fact]
    public void AC40_SensorHost_のマニフェストは_requireAdministrator()
    {
        var dir = Path.Combine(Repo.Pc, "src", "DeskSlate.SensorHost");
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", File.ReadAllText(Path.Combine(dir, "DeskSlate.SensorHost.csproj")), StringComparison.Ordinal);
        Assert.Contains("""level="requireAdministrator" uiAccess="false" """.TrimEnd(), File.ReadAllText(Path.Combine(dir, "app.manifest")), StringComparison.Ordinal);
    }

    [GeneratedRegex(@"requestedExecutionLevel\s+level=""(\w+)""")]
    private static partial Regex ExecutionLevel();

    /// <summary>AC-40(INV-1): ソースの app.manifest でなく、できた exe に埋め込まれた物を読む。exe は sln を同じ構成でビルドしたときの bin から引く。配る dist の分は tools\check_manifest.ps1 が見る。</summary>
    [Theory]
    [InlineData("DeskSlate.App", "asInvoker")]
    [InlineData("DeskSlate.SensorHost", "requireAdministrator")]
    public void AC40_exe_に埋め込んだマニフェストの権限(string project, string level)
    {
        var sep = Path.DirectorySeparatorChar;
        var config = AppContext.BaseDirectory.Contains($"{sep}Debug{sep}", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
        var exe = Path.Combine(Repo.Pc, "src", project, "bin", config, "net10.0-windows10.0.19041.0", "win-x64", project + ".exe");
        Assert.True(File.Exists(exe), $"{exe} が無い(DeskSlate.sln を {config} でビルドしてから流す)");
        var levels = ExecutionLevel().Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(exe))).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal([level], levels);
    }

    private static IEnumerable<string> Sources(string dir) =>
        Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).Where(f =>
            !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

    // 行の頭が // の行(説明の文)は数えない
    private static IEnumerable<(int No, string Text)> CodeLines(string file) =>
        File.ReadLines(file).Select((t, i) => (No: i + 1, Text: t)).Where(l => !l.Text.TrimStart().StartsWith("//", StringComparison.Ordinal));
}
