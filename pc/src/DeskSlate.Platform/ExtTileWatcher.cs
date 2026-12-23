// 外部タイルの口のフォルダの見張り(追補1 FR-1・FR-2・D-3・INV-2・INV-3・INV-5・§10): 変化の知らせと 5 秒ごとの見回りで、直下の <source>.json だけを読んで ExtTileStore へ渡す。
// 書くのは口のフォルダを作る 1 か所だけ。リンク(リパース ポイント)は開かず、中身に書かれた物を辿らない。ファイルの検査は Core の ExtTileParser。
using System.IO;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class ExtTileWatcher(string dir, ExtTileStore store, Func<bool> enabled, IClock clock, Action<string> log) : IDisposable
{
    /// <summary>1 つの source を続けて読む間は、短くてもこれだけ空ける(§10)。</summary>
    private const long ReadGapUs = 1_000_000;

    /// <summary>読む側が開いていても、書く側が書き換え・差し替え・削除をできるように開く。</summary>
    private const FileShare Shared = FileShare.ReadWrite | FileShare.Delete;

    /// <summary>変化の知らせは続けて来る(作る・書く・名前を変える)ので、落ち着くまで待って 1 回で見る。</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private static readonly EnumerationOptions AllFiles = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _changed = new(0);
    private readonly Dictionary<string, Stamp> _read = new(StringComparer.Ordinal);
    private FileSystemWatcher? _notify;
    private volatile bool _notifyLost;
    private volatile bool _folderFailed;

    /// <summary>最後に読んだ時のファイル。Again は、日時と大きさが同じでも次の見回りで読み直す物。</summary>
    private sealed record Stamp(DateTime Written, long Length, long ReadUs, bool Again);

    /// <summary>見回りの間隔(テストで縮める・延ばす)。</summary>
    internal TimeSpan Period { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>口のフォルダを読めない(作れない・開けない・フォルダ自身がリンク)。「外部タイル」の画面に出す。</summary>
    public bool FolderFailed => _folderFailed;

    /// <summary>ct の取り消しまで見張る。機能がオフの間はフォルダに触らず、1 秒ごとに設定だけを見る。</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var again = Scan();
                if (await _changed.WaitAsync(again ? TimeSpan.FromSeconds(1) : Period, ct).ConfigureAwait(false))
                {
                    await Task.Delay(Settle, ct).ConfigureAwait(false);
                    while (_changed.Wait(0, CancellationToken.None))
                    {
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>1 回の見回り。すぐに見直す事があれば真(1 秒に 1 回の決まりで読み残した・機能がオフ)。Probe は最初の 1 回を自分で呼ぶ。</summary>
    public bool Scan()
    {
        lock (_lock)
        {
            if (!enabled())
            {
                StopNotify();
                _read.Clear();
                store.Clear();
                return true;
            }

            var files = List();
            if (files is not null && _read.Keys.Any(s => !files.ContainsKey(s)))
            {
                // 置き換えの途中(古い方を消してから名前を変える書き方)に当たると、無いように見える
                Thread.Sleep(Settle);
                files = List();
            }

            if (_folderFailed != files is null)
            {
                _folderFailed = files is null;
                log(_folderFailed ? "外部タイルのフォルダを読めない" : "外部タイルのフォルダを読めるようになった");
            }

            var names = files?.Keys.Take(ExtLimits.MaxSources).ToList() ?? [];
            foreach (var gone in _read.Keys.Except(names).ToList())
            {
                _read.Remove(gone); // 戻って来たら、日時と大きさが同じでも読む
            }

            var again = false;
            foreach (var source in names)
            {
                again |= !TryRead(source, files![source]);
            }

            store.Seen(names, files?.Keys.Skip(ExtLimits.MaxSources).ToList() ?? []);
            return again;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            StopNotify();
        }

        _changed.Dispose();
    }

    /// <summary>口のフォルダの直下の、名前の形の合うファイル(名前順)。フォルダが無ければ作る。読めなければ null。</summary>
    private SortedDictionary<string, FileInfo>? List()
    {
        if (_notifyLost)
        {
            StopNotify(); // 消えたフォルダを掴んだままだと、同じ名前で作り直せない
            _notifyLost = false;
        }

        try
        {
            Directory.CreateDirectory(dir); // 書くのはここだけ(INV-5)
            var folder = new DirectoryInfo(dir);
            if (IsLink(folder))
            {
                StopNotify();
                return null;
            }

            StartNotify();
            var files = new SortedDictionary<string, FileInfo>(StringComparer.Ordinal);
            foreach (var f in folder.EnumerateFiles("*", AllFiles))
            {
                if (f.Name.EndsWith(".json", StringComparison.Ordinal) && f.Name[..^".json".Length] is var source && ExtTileParser.IsName(source) && !IsLink(f))
                {
                    files[source] = f;
                }
            }

            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static bool IsLink(FileSystemInfo f) => f.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>前に読んだ時と日時か大きさが違えば読む。1 秒に 1 回の決まりで読まなかった時だけ偽。</summary>
    private bool TryRead(string source, FileInfo file)
    {
        // 一覧に付いてくる日時と大きさは、書く側が閉じるまで古いことがある
        file.Refresh();
        if (!file.Exists || IsLink(file))
        {
            return true;
        }

        var (written, length, now) = (file.LastWriteTimeUtc, file.Length, clock.NowUs);
        if (_read.TryGetValue(source, out var last))
        {
            if (last.Written == written && last.Length == length && !last.Again)
            {
                return true;
            }

            if (now - last.ReadUs < ReadGapUs)
            {
                return false;
            }
        }

        try
        {
            using var f = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, Shared, bufferSize: 1);
            var check = ExtTileParser.Check(f.Length, () => ReadAll(f), clock.UtcNow);
            store.Put(source, check, clock.UtcNow);
            // 書きかけは後で続きが書かれ、先の時刻は時がたてば先でなくなる。ほかの理由は、書き直されるまで変わらない(D-3)
            _read[source] = new(written, length, now, check.Reason is "bad_json" or "bad_time");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            store.Fail(source);
            _read[source] = new(written, length, now, Again: true);
        }

        return true;
    }

    /// <summary>上限より 1 バイト多くまで読み(読んでいる間に伸びたら、超えたと分かる)、検査の前に閉じる(開いている間は、書く側の名前の変更が断られる)。</summary>
    private static ReadOnlyMemory<byte> ReadAll(FileStream f)
    {
        var buffer = new byte[ExtLimits.MaxBytes + 1];
        var length = f.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        f.Close();
        return buffer.AsMemory(0, length);
    }

    // ---- 変化の知らせ(取りこぼすことがあるので、見回りと両方。D-3) ----

    private void StartNotify()
    {
        if (_notify is not null)
        {
            return;
        }

        try
        {
            _notify = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            _notify.Changed += OnNotify;
            _notify.Created += OnNotify;
            _notify.Deleted += OnNotify;
            _notify.Renamed += OnNotify;
            _notify.Error += (_, _) =>
            {
                _notifyLost = true; // フォルダが消えた・多すぎて溢れた。次の見回りで作り直す
                Wake();
            };
            _notify.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            StopNotify(); // 知らせが使えなくても、見回りで読む
        }
    }

    private void StopNotify()
    {
        _notify?.Dispose();
        _notify = null;
    }

    private void OnNotify(object sender, FileSystemEventArgs e) => Wake();

    /// <summary>次の見回りを待たずに見る(知らせが来た・機能のオンとオフが変わった)。</summary>
    public void Wake()
    {
        try
        {
            _changed.Release();
        }
        catch (ObjectDisposedException)
        {
            // 終わった後に届いた知らせ
        }
    }
}
