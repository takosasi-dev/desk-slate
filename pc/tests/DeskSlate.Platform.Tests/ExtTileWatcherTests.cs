// 外部タイルの口のフォルダの見張り(追補1 FR-1・FR-2・D-3・§10): AC-2・AC-5・AC-6 を一時フォルダの本物のファイルで、AC-9 をソースの検査で確かめる。
// 依頼者の %APPDATA%\DeskSlate\ext には触らない。
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using DeskSlate.Core;
using Microsoft.Win32.SafeHandles;

namespace DeskSlate.Platform.Tests;

public sealed partial class ExtTileWatcherTests : IDisposable
{
    private sealed class Clock : IClock
    {
        public long NowUs { get; set; } = 10_000_000;

        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 22, 1, 0, 0, TimeSpan.Zero);

        public void Advance(double seconds)
        {
            NowUs += (long)(seconds * 1_000_000);
            UtcNow = UtcNow.AddSeconds(seconds);
        }
    }

    private readonly string _root = Directory.CreateTempSubdirectory("deskslate-ext-").FullName;
    private readonly string _dir;
    private readonly Clock _clock = new();
    private readonly List<string> _logs = [];
    private readonly ExtTileStore _store;
    private bool _on = true;

    public ExtTileWatcherTests()
    {
        _dir = Path.Combine(_root, "ext");
        _store = new ExtTileStore(Log);
    }

    public void Dispose()
    {
        // 口のフォルダがリンクの試験で、先の物を消さない
        if (Directory.Exists(_dir) && new DirectoryInfo(_dir).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            Directory.Delete(_dir);
        }

        Directory.Delete(_root, recursive: true);
    }

    private void Log(string line)
    {
        lock (_logs)
        {
            _logs.Add(line);
        }
    }

    private ExtTileWatcher Watcher(TimeSpan? period = null) => new(_dir, _store, () => _on, _clock, Log) { Period = period ?? TimeSpan.FromHours(1) };

    private string Json(string title = "T", int ttlSec = 600, string tile = "a") =>
        $$"""{"schema":1,"title":"{{title}}","updatedAt":"{{_clock.UtcNow:yyyy-MM-ddTHH:mm:sszzz}}","ttlSec":{{ttlSec}},"tiles":[{"id":"{{tile}}","title":"A","text":"{{title}}"}]}""";

    /// <summary>docs\ext-tiles.md のとおり、一時ファイルに書いてから名前を変える。</summary>
    private string Put(string name, string content)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path + ".tmp", content);
        File.Move(path + ".tmp", path, overwrite: true);
        return path;
    }

    private string? Text(string source) => _store.Look(source, "a", _clock.UtcNow).Item?.Text;

    private List<(string, string)> Rows() => _store.Rows(_clock.UtcNow).Select(r => (r.Name, r.Result)).ToList();

    [Fact]
    public void FR1_フォルダが無ければ作り_置かれた物を読む_オフの間は触らない()
    {
        using var w = Watcher();
        _on = false;
        Assert.True(w.Scan()); // すぐに設定を見直す
        Assert.False(Directory.Exists(_dir));
        Assert.Equal((null, null), _store.Look("s", "a", _clock.UtcNow));

        _on = true;
        Assert.False(w.Scan());
        Assert.True(Directory.Exists(_dir));
        Assert.Equal((null, "missing"), _store.Look("s", "a", _clock.UtcNow));

        Put("s.json", Json("一"));
        w.Scan();
        Assert.Equal("一", Text("s"));
        _on = false;
        w.Scan();
        Assert.Empty(Rows());
        _on = true;
        w.Scan(); // 日時と大きさが同じでも、オンに戻したら読む
        Assert.Equal("一", Text("s"));
    }

    [Fact]
    public void AC5_名前の形が違う物と下のフォルダとリンクを読まない_画面にも出さない()
    {
        Put("ok-1.json", Json());
        foreach (var name in new[] { "Bad Name.json", "Upper.json", "a.txt", "b.JSON", "c.json.bak", ".json", "d_e.json", "あ.json", new string('a', 33) + ".json" })
        {
            Put(name, Json());
        }

        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "sub", "a.json"), Json());
        Directory.CreateDirectory(Path.Combine(_dir, "folder.json"));
        var target = Path.Combine(_root, "outside.json");
        File.WriteAllText(target, Json("外"));
        LinkFile(Path.Combine(_dir, "link.json"), target);
        Put(new string('b', 32) + ".json", Json());

        using var w = Watcher();
        for (var i = 0; i < 4; i++)
        {
            w.Scan();
            _clock.Advance(5);
        }

        Assert.Equal([(new string('b', 32), "ok"), ("ok-1", "ok")], Rows());
        Assert.Equal(0, _store.Unlisted);
        Assert.All(_logs, l => Assert.DoesNotContain("link", l, StringComparison.Ordinal));
    }

    [Fact]
    public void INV2_口のフォルダ自身がリンクなら読まない()
    {
        var real = Path.Combine(_root, "real");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "s.json"), Json());
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{_dir}\" \"{real}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
        {
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }

        Assert.True(File.Exists(Path.Combine(_dir, "s.json"))); // リンクの先は見えている
        using var w = Watcher();
        w.Scan();
        Assert.True(w.FolderFailed);
        Assert.Empty(Rows());
        Assert.Equal((null, "missing"), _store.Look("s", "a", _clock.UtcNow));
    }

    [Fact]
    public void AC2_64KiB_を_1_バイト超えるファイルは_too_large()
    {
        var text = Json();
        Put("big.json", text + new string(' ', ExtLimits.MaxBytes + 1 - Encoding.UTF8.GetByteCount(text)));
        Put("just.json", text + new string(' ', ExtLimits.MaxBytes - Encoding.UTF8.GetByteCount(text)));
        using var w = Watcher();
        w.Scan();
        Assert.Equal([("big", "too_large"), ("just", "ok")], Rows());
    }

    [Fact]
    public void AC6_名前順の_16_個だけを読み_空きができたら_17_個目も読む()
    {
        for (var i = 1; i <= 17; i++)
        {
            Put($"s{i:00}.json", Json());
        }

        using var w = Watcher();
        w.Scan();
        Assert.Equal([.. Enumerable.Range(1, 16).Select(i => ($"s{i:00}", "ok")), ("s17", "too_many")], Rows());
        Assert.Equal((null, "too_many"), _store.Look("s17", "a", _clock.UtcNow));

        File.Delete(Path.Combine(_dir, "s03.json"));
        w.Scan();
        Assert.Contains(("s03", "missing"), Rows());
        Assert.Contains(("s17", "ok"), Rows());

        Put("s03.json", Json()); // 戻すと 17 個目はまた読まない。その後に空けると、変わっていないファイルでも読む
        w.Scan();
        Assert.Contains(("s17", "too_many"), Rows());
        File.Delete(Path.Combine(_dir, "s04.json"));
        w.Scan();
        Assert.Contains(("s17", "ok"), Rows());
    }

    [Fact]
    public void D3_日時と大きさが同じなら読み直さず_違えば読む_続けては_1_秒空ける()
    {
        var path = Put("s.json", Json("一"));
        using var w = Watcher();
        w.Scan();
        var stamp = File.GetLastWriteTimeUtc(path);
        _clock.Advance(5);
        Put("s.json", Json("二"));
        File.SetLastWriteTimeUtc(path, stamp);
        w.Scan();
        Assert.Equal("一", Text("s"));

        File.SetLastWriteTimeUtc(path, stamp.AddSeconds(1));
        Assert.False(w.Scan());
        Assert.Equal("二", Text("s"));

        Put("s.json", Json("三"));
        File.SetLastWriteTimeUtc(path, stamp.AddSeconds(2));
        _clock.Advance(0.9);
        Assert.True(w.Scan()); // 読み残しがあるので、すぐ見直す
        Assert.Equal("二", Text("s"));
        _clock.Advance(0.1);
        Assert.False(w.Scan());
        Assert.Equal("三", Text("s"));
    }

    [Fact]
    public void 書きかけは直前の中身を使い_次の見回りで読み直す()
    {
        var path = Put("s.json", Json("一"));
        using var w = Watcher();
        w.Scan();
        _clock.Advance(5);
        var whole = Json("二");
        var stamp = DateTime.UtcNow;
        File.WriteAllText(path, whole[..^4] + "    ");
        File.SetLastWriteTimeUtc(path, stamp);
        w.Scan();
        Assert.Equal([("s", "bad_json")], Rows());
        Assert.Equal("一", Text("s"));

        // 日時の刻みの中で書き終わると、日時も大きさも変わらない
        File.WriteAllText(path, whole);
        File.SetLastWriteTimeUtc(path, stamp);
        _clock.Advance(5);
        w.Scan();
        Assert.Equal([("s", "ok")], Rows());
        Assert.Equal("二", Text("s"));
    }

    [Fact]
    public void 先の時刻のファイルは_時がたてば読める()
    {
        var text = Json();
        _clock.Advance(-360);
        Put("s.json", text);
        using var w = Watcher();
        w.Scan();
        Assert.Equal([("s", "bad_time")], Rows());
        _clock.Advance(60);
        w.Scan();
        Assert.Equal([("s", "ok")], Rows());
    }

    [Fact]
    public void ほかのプログラムが開いていて読めない間は飛ばし_3_回続いたら読めませんとする()
    {
        var path = Put("s.json", Json("一"));
        using var w = Watcher();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            for (var i = 0; i < 2; i++)
            {
                w.Scan();
                _clock.Advance(5);
            }

            Assert.Equal([("s", "waiting")], Rows());
            w.Scan();
            Assert.Equal([("s", "unreadable")], Rows());
        }

        _clock.Advance(5);
        w.Scan();
        Assert.Equal([("s", "ok")], Rows());
    }

    [Fact]
    public void フォルダが消えたら作り直し_全部をファイルがありませんにする()
    {
        Put("s.json", Json());
        Put("t.json", Json());
        using var w = Watcher();
        w.Scan();
        Directory.Delete(_dir, recursive: true);
        w.Scan();
        // 消えた知らせが届く前に作り直そうとして断られても、次の見回りでは作れる
        for (var i = 0; i < 50 && !Directory.Exists(_dir); i++)
        {
            Thread.Sleep(20);
            w.Scan();
        }

        Assert.True(Directory.Exists(_dir));
        Assert.Equal([("s", "missing"), ("t", "missing")], Rows());
        Put("s.json", Json("戻った"));
        w.Scan();
        Assert.Equal("戻った", Text("s"));
    }

    [Fact]
    public void INV5_置かれた物に触らない()
    {
        Put("ok.json", Json());
        Put("broken.json", "{");
        Put("Bad Name.json", "x");
        (string, long, DateTime, string)[] Files() => [.. new DirectoryInfo(_dir).EnumerateFiles().OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => (f.Name, f.Length, f.LastWriteTimeUtc, File.ReadAllText(f.FullName)))];
        var before = Files();
        using var w = Watcher();
        for (var i = 0; i < 3; i++)
        {
            w.Scan();
            _clock.Advance(5);
        }

        Assert.Equal(before, Files());
    }

    [Fact]
    public async Task 変化の知らせで_見回りを待たずに読む()
    {
        using var w = Watcher(TimeSpan.FromHours(1));
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => w.RunAsync(cts.Token));
        await Until(() => Directory.Exists(_dir));
        await Task.Delay(100); // 知らせを聞き始めるまで
        Put("s.json", Json("一"));
        await Until(() => Text("s") == "一");
        _clock.Advance(5);
        Put("s.json", Json("二"));
        await Until(() => Text("s") == "二");
        File.Delete(Path.Combine(_dir, "s.json"));
        await Until(() => _store.Look("s", "a", _clock.UtcNow).Why == "missing");
        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task 知らせが無くても_決めた間隔で見回る()
    {
        var looks = 0;
        using var w = new ExtTileWatcher(_dir, _store, () => Interlocked.Increment(ref looks) > 0, _clock, Log) { Period = TimeSpan.FromMilliseconds(30) };
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => w.RunAsync(cts.Token));
        await Until(() => Volatile.Read(ref looks) >= 5);
        await cts.CancelAsync();
        await run;
        using var usual = new ExtTileWatcher(_dir, _store, () => true, _clock, Log);
        Assert.Equal(TimeSpan.FromSeconds(5), usual.Period);
    }

    private static async Task Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "時間内に変わらなかった");
            await Task.Delay(20);
        }
    }

    // ---- AC-9 ----

    [GeneratedRegex(@"\bProcess(StartInfo)?\b|ShellExecute|IShellOpener|OpenAction|Launcher|Hyperlink|\bNavigate|HttpClient|Socket|KeySender|SendInput"
        + @"|\bFile\.(?!GetAttributes|Exists|OpenRead|OpenHandle)\w+|FileMode\.(?!Open\b)|FileAccess\.(?!Read\b)|StreamWriter|BinaryWriter|\bDirectory\.(?!CreateDirectory|Exists|Enumerate|Get)\w+|\.(Delete|MoveTo|CopyTo|Create|SetLength|Encrypt)\(")]
    private static partial Regex ActsOnTheWorld();

    [Fact]
    public void AC9_ExtTile_の名の付いたソースに_起動_書き込み_削除_URL_を開く呼び出しが無い()
    {
        IEnumerable<string> Code(string file) => File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal));
        var src = Path.Combine(Repo.Pc, "src");
        var files = Directory.EnumerateFiles(src, "*ExtTile*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".cs" or ".xaml"
            && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(files.Count >= 3, string.Join(", ", files));
        var hits = files.SelectMany(f => Code(f).Where(l => ActsOnTheWorld().IsMatch(l)).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}")).ToList();
        Assert.True(hits.Count == 0, string.Join("\n", hits));
        Assert.Single(files.SelectMany(Code), l => l.Contains("CreateDirectory", StringComparison.Ordinal));

        // 検査そのものが効いていること
        Assert.Contains(Code(Path.Combine(src, "DeskSlate.Platform", "ShellOpener.cs")), l => ActsOnTheWorld().IsMatch(l));
        Assert.Contains(Code(Path.Combine(src, "DeskSlate.Core", "AtomicFile.cs")), l => ActsOnTheWorld().IsMatch(l));
    }

    // ---- リンクを作る ----

    /// <summary>シンボリック リンクは権限が要るので、作れなければ同じ「リンクの印」(WSL の形)を付けたファイルで代える。</summary>
    private static void LinkFile(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            const uint lxSymlink = 0xA000001D;
            const uint setReparsePoint = 0x000900A4;
            var path = Encoding.UTF8.GetBytes(target);
            byte[] data = [.. BitConverter.GetBytes(lxSymlink), .. BitConverter.GetBytes((ushort)(path.Length + 4)), 0, 0, 2, 0, 0, 0, .. path];
            using var h = File.OpenHandle(link, FileMode.CreateNew, FileAccess.ReadWrite);
            Assert.True(DeviceIoControl(h, setReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero), $"印を付けられない: {Marshal.GetLastPInvokeError()}");
        }

        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
