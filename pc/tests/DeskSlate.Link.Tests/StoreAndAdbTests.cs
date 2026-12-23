// 置き場の読み書き(identity、台帳、ログ FR-28。設定は DeskSlate.Core の SettingsTests)と、adb の引数(INV-10)・見回り(FR-1・FR-7)・探し方(FR-29)を確かめる。
// adb は偽の runner だけを使い、本物は呼ばない。
// TabSpan のテスト(takosasi-dev/tab-span b656208)から写した(仕様書 D-2・§8.9)。コメントとテスト名の FR・INV・AC の番号は、断りが無ければ TabSpan の仕様書の物(DeskSlate の AC-2 が指す)。
using System.Text;
using DeskSlate.Core;

namespace DeskSlate.Link.Tests;

public sealed class StoreTests
{
    [Fact]
    public void Identity_is_kept_and_a_broken_file_is_replaced()
    {
        using var dir = new TempDir();
        var clock = new FakeClock();
        var path = Path.Combine(dir.Path, "identity.bin");
        var (first, created, _) = Identity.LoadOrCreate(path, clock);
        using (first)
        {
            Assert.True(created);
            Assert.True(first.Certificate.HasPrivateKey);
            var (again, createdAgain, _) = Identity.LoadOrCreate(path, clock);
            using (again)
            {
                Assert.False(createdAgain);
                Assert.Equal(first.PcInstanceId, again.PcInstanceId);
                Assert.Equal(first.CertDer, again.CertDer);
            }
        }

        File.WriteAllBytes(path, [1, 2, 3]);
        var (fresh, recreated, brokenCopy) = Identity.LoadOrCreate(path, clock);
        using (fresh)
        {
            Assert.True(recreated);
            Assert.NotNull(brokenCopy);
            Assert.True(File.Exists(brokenCopy));
        }
    }

    [Fact]
    public void Devices_round_trip_and_broken()
    {
        using var dir = new TempDir();
        var clock = new FakeClock();
        var path = Path.Combine(dir.Path, "devices.json");
        var registry = new DeviceRegistry([]);
        registry.Upsert("dev-1", "dtab d-01J", new byte[32], clock.UtcNow);
        DeviceStore.Save(path, registry.Entries);
        Assert.Contains("\"tokenSha256\"", File.ReadAllText(path), StringComparison.Ordinal);
        var (entries, broken) = DeviceStore.Load(path, clock);
        Assert.Null(broken);
        Assert.Equal(registry.Entries, entries);

        File.WriteAllText(path, "[{]");
        (entries, broken) = DeviceStore.Load(path, clock);
        Assert.Empty(entries);
        Assert.NotNull(broken);
    }

    [Fact]
    public void Log_rotates_at_5_MB_and_keeps_14_days()
    {
        using var dir = new TempDir();
        var clock = new FakeClock { UtcNow = new DateTimeOffset(2026, 11, 24, 3, 0, 0, TimeSpan.Zero) };
        var log = new FileLog(dir.Path, clock);
        var today = clock.UtcNow.ToLocalTime();
        File.WriteAllBytes(Path.Combine(dir.Path, $"deskslate-{today:yyyyMMdd}.log"), new byte[FileLog.MaxBytes]);
        log.Write("次の行");
        Assert.Equal(2, Directory.GetFiles(dir.Path, $"deskslate-{today:yyyyMMdd}*.log").Length);

        var old15 = Path.Combine(dir.Path, $"deskslate-{today.AddDays(-15):yyyyMMdd}.log");
        var old14 = Path.Combine(dir.Path, $"deskslate-{today.AddDays(-14):yyyyMMdd}.log");
        File.WriteAllText(old15, "x");
        File.WriteAllText(old14, "x");
        log.DeleteOld();
        Assert.False(File.Exists(old15));
        Assert.True(File.Exists(old14));
    }

    [Fact]
    public void Log_deletes_old_files_when_the_day_changes_while_the_app_keeps_running()
    {
        // 何週間も常駐するので、起動の時だけだと消えない(2026-12-22 に 11-25 の分まで残っていた)
        using var dir = new TempDir();
        var clock = new FakeClock { UtcNow = new DateTimeOffset(2026, 11, 24, 3, 0, 0, TimeSpan.Zero) };
        var log = new FileLog(dir.Path, clock);
        log.Write("起動した日");
        var first = Assert.Single(Directory.GetFiles(dir.Path));
        clock.UtcNow = clock.UtcNow.AddDays(FileLog.KeepDays);
        log.Write("14 日後");
        Assert.True(File.Exists(first));
        clock.UtcNow = clock.UtcNow.AddDays(1);
        log.Write("15 日後");
        Assert.False(File.Exists(first));
    }

    [Theory]
    [InlineData("devices.json")]
    [InlineData("identity.bin")]
    public async Task Startup_waits_while_another_app_holds_the_file(string name)
    {
        // Windows の起動の直後は、バックアップやウイルス対策が開いていることがある。読めないまま落ちると常駐が始まらない
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, name);
        var clock = new FakeClock();
        var devices = name == "devices.json";
        if (devices)
        {
            DeviceStore.Save(path, [new DeviceEntry("dev-1", "dtab", new string('a', 64), clock.UtcNow, clock.UtcNow)]);
        }
        else
        {
            Identity.LoadOrCreate(path, clock).Identity.Dispose();
        }

        Task<int> load;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            load = Task.Run(() =>
            {
                if (devices)
                {
                    return DeviceStore.Load(path, clock).Entries.Count;
                }

                var (identity, created, broken) = Identity.LoadOrCreate(path, clock);
                identity.Dispose();
                return created || broken is not null ? 0 : 1;
            });
            await Task.Delay(300);
            Assert.False(load.IsCompleted);
        }

        Assert.Equal(1, await load.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Log_never_breaks_the_caller_when_the_file_cannot_be_written()
    {
        // 書けない(別のソフトが握っている・ディスクがいっぱい)時に例外が上がると、呼んだ側の見回りのループが止まってしまう
        using var dir = new TempDir();
        var clock = new FakeClock();
        var log = new FileLog(dir.Path, clock);
        log.Write("1");
        var path = Assert.Single(Directory.GetFiles(dir.Path));
        var seen = new List<string>();
        log.Written += seen.Add;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            log.Write("2");
        }

        log.Write("3");
        Assert.Equal(2, seen.Count);
        Assert.Equal(2, File.ReadAllLines(path).Length);
    }
}

public sealed class AdbTests
{
    private sealed class FakeRunner(Func<string, IReadOnlyList<string>, AdbResult> answer) : IAdbRunner
    {
        public List<(string Path, string[] Args)> Calls { get; } = [];

        public Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct)
        {
            lock (Calls)
            {
                Calls.Add((adbPath, [.. args]));
            }

            return Task.FromResult(answer(adbPath, args));
        }
    }

    [Fact]
    public void Commands_have_the_table_shapes_and_the_serial_stays_one_argument()
    {
        const string serial = "AB 12;&rm -rf";
        Assert.Equal(["version"], AdbCommands.Version());
        Assert.Equal(["devices"], AdbCommands.Devices());
        Assert.Equal(["-s", serial, "reverse", "tcp:47816", "tcp:47816"], AdbCommands.Reverse(serial, 47816));
        Assert.Equal(["-s", serial, "reverse", "tcp:47816", "tcp:50123"], AdbCommands.Reverse(serial, 50123)); // PC の番号を変えても、端末のアプリがつなぐ先は同じ
        Assert.Equal(["-s", serial, "reverse", "--remove", "tcp:47816"], AdbCommands.ReverseRemove(serial));
        Assert.Equal(["-s", serial, "shell", "am", "start", "-n", "io.github.takosasidev.deskslate/.MainActivity"], AdbCommands.AmStart(serial));
    }

    [Fact]
    public async Task Watcher_reverses_once_launches_once_and_removes_at_exit()
    {
        const string serial = "DE 12;&x";
        var devicesOutput = $"List of devices attached\r\n{serial}\tdevice\r\nUN99\tunauthorized\r\n\r\n";
        var runner = new FakeRunner((_, args) => args[0] == "devices" ? new AdbResult(0, devicesOutput) : new AdbResult(0, ""));
        var logs = new List<string>();
        var watcher = new AdbWatcher(runner, "adb.exe", 47816, () => true, logs.Add);

        await watcher.PollOnceAsync(CancellationToken.None);
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.Equal([serial], watcher.Reversed);
        Assert.Equal(["UN99"], watcher.Unauthorized);

        devicesOutput = "List of devices attached\r\n\r\n"; // 抜いた
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.Empty(watcher.Reversed);
        devicesOutput = $"List of devices attached\r\n{serial}\tdevice\r\n"; // 挿し直した
        await watcher.PollOnceAsync(CancellationToken.None);
        await watcher.RemoveAllAsync(CancellationToken.None);

        string[][] expected =
        [
            ["devices"], AdbCommands.Reverse(serial, 47816), AdbCommands.AmStart(serial),
            ["devices"],
            ["devices"],
            ["devices"], AdbCommands.Reverse(serial, 47816), AdbCommands.AmStart(serial),
            AdbCommands.ReverseRemove(serial),
        ];
        Assert.Equal(expected, runner.Calls.Select(c => c.Args));
        Assert.DoesNotContain(logs, l => l.Contains(serial, StringComparison.Ordinal));
    }

    /// <summary>
    /// 端末 1 台の偽物。reverse は端末側が持ち、USB の抜き差し・スリープ・adb サーバの終了で消える(一覧の見た目が変わらない事もある)。
    /// </summary>
    private sealed class FakeTablet : IAdbRunner
    {
        public const string Serial = "TAB1";

        public bool Reversed { get; set; }

        public bool ServerDown { get; set; }

        public int Launches { get; private set; }

        public int ReverseCalls { get; private set; }

        public Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct)
        {
            if (ServerDown)
            {
                return Task.FromResult(new AdbResult(1, "error"));
            }

            if (args.Contains("reverse"))
            {
                ReverseCalls++;
                Reversed = !args.Contains("--remove");
            }

            Launches += args.Contains("am") ? 1 : 0;
            return Task.FromResult(new AdbResult(0, args[0] == "devices" ? $"List of devices attached\n{Serial}\tdevice\n" : ""));
        }
    }

    [Fact]
    public async Task Watcher_restores_a_reverse_that_was_lost_between_two_polls()
    {
        // スリープや一瞬の抜き差し: 端末側の reverse は消えるが、次に見た一覧には同じ端末が device のまま載っている(2026-12-13 から USB で 1 度もつながらなかった原因)
        var tablet = new FakeTablet();
        var clock = new FakeClock();
        var watcher = new AdbWatcher(tablet, "adb.exe", 47816, () => true, _ => { }, () => false, clock);
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.True(tablet.Reversed);

        tablet.Reversed = false;
        clock.NowUs += (long)AdbWatcher.ReassertEvery.TotalMicroseconds;
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.True(tablet.Reversed);
        Assert.Equal(1, tablet.Launches); // 張り直しではアプリを前に出さない(端末を別の用に使っているかもしれない)
    }

    [Fact]
    public async Task Watcher_does_not_touch_the_reverse_while_a_tablet_is_connected()
    {
        var tablet = new FakeTablet();
        var clock = new FakeClock();
        var connected = false;
        var watcher = new AdbWatcher(tablet, "adb.exe", 47816, () => true, _ => { }, () => connected, clock);
        await watcher.PollOnceAsync(CancellationToken.None);
        connected = true;
        for (var i = 0; i < 5; i++)
        {
            clock.NowUs += (long)AdbWatcher.ReassertEvery.TotalMicroseconds;
            await watcher.PollOnceAsync(CancellationToken.None);
        }

        Assert.Equal(1, tablet.ReverseCalls);
        connected = false; // 切れた: 次の見回りで確かめ直す
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.Equal(2, tablet.ReverseCalls);
    }

    [Fact]
    public async Task Watcher_forgets_when_adb_fails_and_logs_the_failure_once()
    {
        var tablet = new FakeTablet();
        var logs = new List<string>();
        var watcher = new AdbWatcher(tablet, "adb.exe", 47816, () => true, logs.Add, () => false, new FakeClock());
        await watcher.PollOnceAsync(CancellationToken.None);
        (tablet.ServerDown, tablet.Reversed) = (true, false); // adb サーバが落ちると、端末側の待ち受けも消える
        for (var i = 0; i < 4; i++)
        {
            await watcher.PollOnceAsync(CancellationToken.None);
        }

        Assert.Empty(watcher.Reversed);
        Assert.Single(logs, l => l.Contains("失敗", StringComparison.Ordinal)); // 3 秒ごとに同じ行を書かない
        tablet.ServerDown = false;
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.True(tablet.Reversed);
        Assert.Equal(1, tablet.Launches);
    }

    [Fact]
    public async Task Watcher_starts_over_after_the_pc_wakes_up()
    {
        var tablet = new FakeTablet();
        var watcher = new AdbWatcher(tablet, "adb.exe", 47816, () => true, _ => { }, () => false, new FakeClock());
        await watcher.PollOnceAsync(CancellationToken.None);
        tablet.Reversed = false;
        watcher.StartOver();
        await watcher.PollOnceAsync(CancellationToken.None);
        await watcher.PollOnceAsync(CancellationToken.None);
        Assert.True(tablet.Reversed);
        Assert.Equal(2, tablet.Launches); // 復帰ごとに 1 回だけ
    }

    /// <summary>一覧を押し出してくる偽の adb サーバ(host:track-devices)。End で切れる。</summary>
    private sealed class PushingServer : IAdbRunner
    {
        private Action<string>? _push;
        private TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<string[]> _calls = [];

        public string List { get; set; } = "TAB1\tdevice\n";

        public int Follows { get; private set; }

        public int Count(Func<string[], bool> what)
        {
            lock (_calls)
            {
                return _calls.Count(what);
            }
        }

        public int Devices => Count(c => c[0] == "devices");

        public int Reverses(string serial) => Count(c => c.Length == 5 && c[1] == serial && c[2] == "reverse" && c[3] != "--remove");

        public void Push(string list) => _push!(List = list);

        public void End() => Interlocked.Exchange(ref _end, new(TaskCreationOptions.RunContinuationsAsynchronously)).SetException(new IOException("切れた(偽)"));

        /// <summary>コマンドの途中で起きる事(サーバが終わる など)。</summary>
        public Func<IReadOnlyList<string>, Task>? During { get; set; }

        public async Task<AdbResult> RunAsync(string adbPath, IReadOnlyList<string> args, CancellationToken ct)
        {
            lock (_calls)
            {
                _calls.Add([.. args]);
            }

            await (During?.Invoke(args) ?? Task.CompletedTask);
            return new AdbResult(0, args[0] == "devices" ? "List of devices attached\n" + List : "");
        }

        public async Task FollowAsync(Action<string> onList, CancellationToken ct)
        {
            Follows++;
            _push = onList;
            onList(List);
            await _end.Task.WaitAsync(ct);
        }
    }

    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(done(), what);
    }

    [Fact]
    public async Task Watcher_follows_the_server_instead_of_running_adb_every_poll()
    {
        // 3 秒ごとに adb devices を起動すると 1 日 28,800 回になる(2026-12-22)
        var server = new PushingServer();
        using var stop = new CancellationTokenSource();
        var watcher = new AdbWatcher(server, "adb.exe", 47816, () => false, _ => { }, () => false, new FakeClock());
        var run = watcher.RunAsync(TimeSpan.FromMilliseconds(20), stop.Token);
        await Until(() => server.Reverses("TAB1") == 1, "見つけた端末に張る");
        await Task.Delay(300); // 15 回ぶんの見回り
        Assert.Equal((1, 1), (server.Devices, server.Reverses("TAB1")));

        server.Push("TAB1\tdevice\nTAB2\tdevice\n");
        await Until(() => server.Reverses("TAB2") == 1, "増えた端末に張る");
        // 見回りの間に消えて戻っても見逃さない(一覧の見た目は前と同じ)
        server.Push("TAB2\tdevice\n");
        server.Push("TAB1\tdevice\nTAB2\tdevice\n");
        await Until(() => server.Reverses("TAB1") == 2, "戻った端末に張り直す");
        Assert.Equal((1, 1), (server.Devices, server.Reverses("TAB2")));

        server.End(); // adb サーバが終わった: 端末側の待ち受けも消えている
        await Until(() => server.Follows == 2, "サーバを起こして、また聞きに行く");
        await Until(() => server.Reverses("TAB1") == 3 && server.Reverses("TAB2") == 2, "全部張り直す");
        Assert.Equal(2, server.Devices);

        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Watcher_starts_the_server_again_before_following_even_if_it_ended_in_the_middle_of_a_poll()
    {
        var server = new PushingServer();
        using var stop = new CancellationTokenSource();
        var watcher = new AdbWatcher(server, "adb.exe", 47816, () => false, _ => { }, () => false, new FakeClock());
        var run = watcher.RunAsync(TimeSpan.FromMilliseconds(20), stop.Token);
        await Until(() => server.Follows == 1 && server.Reverses("TAB1") == 1, "聞き始める");
        server.During = async args =>
        {
            if (args.Contains("TAB2"))
            {
                server.During = null;
                server.End();
                await Task.Delay(100); // 聞いていた側が、終わった事に気付くまで
            }
        };
        server.Push("TAB1\tdevice\nTAB2\tdevice\n");
        await Until(() => server.Follows == 2, "また聞きに行く");
        Assert.Equal(2, server.Devices); // サーバを起こすのは adb devices(聞きに行くだけでは起きない)

        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Stopping_the_watcher_still_removes_the_reverse()
    {
        // 「USB でつなぐ」を切る・アプリを終わる: 見回りを止めてから、張った分を外す
        var server = new PushingServer();
        using var stop = new CancellationTokenSource();
        var watcher = new AdbWatcher(server, "adb.exe", 47816, () => false, _ => { }, () => false, new FakeClock());
        var run = watcher.RunAsync(TimeSpan.FromMilliseconds(20), stop.Token);
        await Until(() => server.Reverses("TAB1") == 1, "見つけた端末に張る");
        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        await watcher.RemoveAllAsync(CancellationToken.None);
        Assert.Equal(1, server.Count(c => c.SequenceEqual(AdbCommands.ReverseRemove("TAB1"))));
    }

    [Fact]
    public async Task Tracker_reads_the_lists_the_adb_server_pushes()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        async Task<string> Serve(params string[] parts)
        {
            using var c = await listener.AcceptTcpClientAsync();
            var ask = new byte[22];
            await c.GetStream().ReadExactlyAsync(ask);
            foreach (var part in parts)
            {
                await c.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(part));
                await Task.Delay(20); // 途中で切れて届く
            }

            return System.Text.Encoding.ASCII.GetString(ask);
        }

        var lists = new List<string>();
        var asked = Serve("OKAY", "00", "0cTAB1\tde", "vice", "\n", "0000", "000dTAB1\toffline\n");
        await Assert.ThrowsAnyAsync<IOException>(() => AdbServer.FollowAsync(port, lists.Add, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("0012host:track-devices", await asked);
        Assert.Equal(["TAB1\tdevice\n", "", "TAB1\toffline\n"], lists);

        foreach (var bad in new[] { "FAIL0004nope", "OKAYzzzz" })
        {
            lists.Clear();
            asked = Serve(bad);
            await Assert.ThrowsAnyAsync<IOException>(() => AdbServer.FollowAsync(port, lists.Add, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)));
            await asked;
            Assert.Empty(lists);
        }
    }

    [Fact]
    public async Task Watcher_reports_three_reverse_failures()
    {
        var runner = new FakeRunner((_, args) => args[0] == "devices" ? new AdbResult(0, "List of devices attached\nX1\tdevice\n") : new AdbResult(1, "error"));
        var watcher = new AdbWatcher(runner, "adb.exe", 47816, () => false, _ => { });
        for (var i = 0; i < 3; i++)
        {
            Assert.False(watcher.ReverseFailing);
            await watcher.PollOnceAsync(CancellationToken.None);
        }

        Assert.True(watcher.ReverseFailing);
        Assert.DoesNotContain(runner.Calls, c => c.Args.Contains("am"));
    }

    [Fact]
    public async Task Locator_order_and_skipping()
    {
        using var dir = new TempDir();
        string Make(string sub)
        {
            var p = Path.Combine(dir.Path, sub, "adb.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, "");
            return p;
        }

        var configured = Make("configured");
        var onPath = Make("onpath");
        var local = Path.Combine(dir.Path, "local");
        var older = Make(@"local\Microsoft\WinGet\Packages\Google.PlatformTools_A\platform-tools");
        var newer = Make(@"local\Microsoft\WinGet\Packages\Google.PlatformTools_B\platform-tools");
        File.SetLastWriteTimeUtc(older, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newer, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var path = $@"C:\nowhere;""{Path.GetDirectoryName(onPath)}""";

        Assert.Equal([configured, onPath, newer, older], AdbLocator.Candidates(configured, path, local));

        var failing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { configured, onPath };
        var runner = new FakeRunner((p, _) => new AdbResult(failing.Contains(p) ? 1 : 0, ""));
        Assert.Equal(newer, await AdbLocator.FindAsync(configured, path, local, runner, CancellationToken.None));
        Assert.All(runner.Calls, c => Assert.Equal(["version"], c.Args));

        failing.Add(newer);
        failing.Add(older);
        Assert.Null(await AdbLocator.FindAsync(configured, path, local, runner, CancellationToken.None));
        Assert.Null(await AdbLocator.FindAsync("", null, Path.Combine(dir.Path, "none"), runner, CancellationToken.None));
    }

    [Fact]
    public void Parse_devices_matches_the_real_output_shape()
    {
        var parsed = AdbWatcher.ParseDevices(Encoding.UTF8.GetString("List of devices attached\r\nDE0123\tdevice\r\n\r\n"u8));
        Assert.Equal([("DE0123", "device")], parsed);
    }
}
