// 外部タイルの source ごとの最新の中身と、値を出してよいかの判定(追補1 D-4・D-5・D-6・FR-7・§10)。通らない物に置き換わっても、直前に通った中身を古くなるまで使う。
// 書くのは見張り(Platform の ExtTileWatcher)、読むのは端末へ送る側と PC の画面なので、中で鍵を取る。時刻は渡された壁時計で見る。
// ログに出すのは source の名前と結果の種類だけ(INV-6)。
namespace DeskSlate.Core;

/// <summary>「外部タイル」の画面の 1 行(§9.3)。</summary>
/// <param name="ExpiresAt">今使っている中身が古くなる時刻。使っている物が無ければ null。</param>
/// <param name="Tiles">今値を出せるタイルの数。</param>
/// <param name="Result">ok・stale・missing・too_many・unreadable・waiting(まだ読めていない)と、検査の理由(ExtTileCheck.Reason)。</param>
public sealed record ExtSource(string Name, string? Title, DateTimeOffset? ReadAt, DateTimeOffset? ExpiresAt, int Tiles, string Result, string? Field);

/// <summary>編集の画面で選べるタイル(FR-5)。</summary>
public sealed record ExtChoice(string Source, string SourceTitle, string Id, string Title);

public sealed class ExtTileStore(Action<string> log)
{
    /// <summary>続けて何回開けなければ「読めません」とするか(§10)。</summary>
    public const int UnreadableAfter = 3;

    private readonly Lock _lock = new();
    private readonly SortedDictionary<string, Entry> _sources = new(StringComparer.Ordinal);
    private SortedSet<string> _skipped = new(StringComparer.Ordinal);
    private bool _scanned;

    private sealed class Entry
    {
        /// <summary>最後に通った中身。</summary>
        public ExtTileFile? Good { get; set; }

        public DateTimeOffset? ReadAt { get; set; }

        public string Result { get; set; } = "waiting";

        public string? Field { get; set; }

        /// <summary>続けて開けなかった回数。</summary>
        public int Failures { get; set; }
    }

    /// <summary>1 つ読んだ(通っても通らなくても)。</summary>
    public void Put(string source, ExtTileCheck check, DateTimeOffset at)
    {
        bool changed;
        lock (_lock)
        {
            var e = At(source);
            e.Good = check.File ?? e.Good;
            e.ReadAt = at;
            e.Field = check.Field;
            e.Failures = 0;
            changed = Mark(e, check.Reason ?? "ok");
        }

        Say(changed, source, check.Reason ?? "ok");
    }

    /// <summary>ほかのプログラムが開いているなどで読めなかった。3 回続くまでは前の結果のまま(§10)。</summary>
    public void Fail(string source)
    {
        bool changed;
        lock (_lock)
        {
            var e = At(source);
            changed = ++e.Failures >= UnreadableAfter && Mark(e, "unreadable");
        }

        Say(changed, source, "unreadable");
    }

    /// <summary>1 回の見回りで見えた物。前にあって今無い物は「ファイルがありません」にする。</summary>
    /// <param name="skipped">上限(16)を超えたので読まない物。</param>
    public void Seen(IReadOnlyCollection<string> names, IReadOnlyCollection<string> skipped)
    {
        List<string> missing;
        List<string> over;
        lock (_lock)
        {
            _scanned = true;
            foreach (var name in skipped)
            {
                _sources.Remove(name);
            }

            missing = _sources.Where(p => !names.Contains(p.Key) && Mark(p.Value, "missing")).Select(p => p.Key).ToList();
            var before = _skipped;
            _skipped = new(skipped, StringComparer.Ordinal);
            over = _skipped.Take(ExtLimits.MaxSources).Where(n => !before.Contains(n)).ToList();

            // 名前を変えながら置くツールがあっても、消えた物の行を溜めない(新しい物から 16 個)
            foreach (var name in _sources.Where(p => p.Value.Result == "missing").OrderByDescending(p => p.Value.ReadAt).Skip(ExtLimits.MaxSources).Select(p => p.Key).ToList())
            {
                _sources.Remove(name);
            }
        }

        missing.ForEach(n => Say(true, n, "missing"));
        over.ForEach(n => Say(true, n, "too_many"));
    }

    /// <summary>機能がオフになった。オンに戻ったら読み直す。</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _sources.Clear();
            _skipped.Clear();
            _scanned = false;
        }
    }

    /// <summary>今出してよい中身。出せなければ理由(stale・missing・bad_form・no_tile・too_many・unreadable)。まだ分からなければ両方 null。</summary>
    public (ExtTileItem? Item, string? Why) Look(string? source, string? id, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (source is null || !_sources.TryGetValue(source, out var e))
            {
                return (null, source is not null && _skipped.Contains(source) ? "too_many" : _scanned ? "missing" : null);
            }

            if (Alive(e, now) is { } file)
            {
                return file.Tiles.FirstOrDefault(t => t.Id == id) is { } item ? (item, null) : (null, "no_tile");
            }

            return (null, e.Result switch
            {
                "missing" => "missing",
                "waiting" => null,
                "ok" => "stale",
                "unreadable" => e.Good is null ? "unreadable" : "stale",
                _ => "bad_form",
            });
        }
    }

    /// <summary>最後に見た中身(古くなった・消えた後も)。題と単位に使う。</summary>
    public ExtTileItem? Find(string? source, string? id)
    {
        lock (_lock)
        {
            return source is not null && _sources.TryGetValue(source, out var e) ? e.Good?.Tiles.FirstOrDefault(t => t.Id == id) : null;
        }
    }

    /// <summary>ページに足せる物。source の名前順、その中はファイルの並び。</summary>
    public IReadOnlyList<ExtChoice> Choices
    {
        get
        {
            lock (_lock)
            {
                return _sources.Where(p => p.Value is { Good: not null, Result: not "missing" })
                    .SelectMany(p => p.Value.Good!.Tiles.Select(t => new ExtChoice(p.Key, p.Value.Good.Title, t.Id, t.Title))).ToList();
            }
        }
    }

    /// <summary>「外部タイル」の画面の行。名前順。多すぎて読まない物は 16 行まで(残りは Unlisted)。</summary>
    public IReadOnlyList<ExtSource> Rows(DateTimeOffset now)
    {
        lock (_lock)
        {
            return _sources.Select(p => Alive(p.Value, now) is { } file
                    ? new ExtSource(p.Key, file.Title, p.Value.ReadAt, file.ExpiresAt, file.Tiles.Count, p.Value.Result, p.Value.Field)
                    : new ExtSource(p.Key, p.Value.Good?.Title, p.Value.ReadAt, null, 0, p.Value.Result == "ok" ? "stale" : p.Value.Result, p.Value.Field))
                .Concat(_skipped.Take(ExtLimits.MaxSources).Select(n => new ExtSource(n, null, null, null, 0, "too_many", null)))
                .OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Rows に出していない、多すぎて読まない物の数。</summary>
    public int Unlisted
    {
        get
        {
            lock (_lock)
            {
                return Math.Max(0, _skipped.Count - ExtLimits.MaxSources);
            }
        }
    }

    private static ExtTileFile? Alive(Entry e, DateTimeOffset now) => e.Result != "missing" && e.Good is { } g && now <= g.ExpiresAt ? g : null;

    private static bool Mark(Entry e, string result)
    {
        var changed = e.Result != result;
        e.Result = result;
        return changed;
    }

    private Entry At(string source)
    {
        if (!_sources.TryGetValue(source, out var e))
        {
            _sources[source] = e = new Entry();
        }

        return e;
    }

    /// <summary>鍵の外で呼ぶ(ログの先が画面でも、値を読む側を止めない)。</summary>
    private void Say(bool changed, string source, string result)
    {
        if (changed)
        {
            log($"外部タイル {source}: {result}");
        }
    }
}
