// P2P地震情報の受け取り(仕様書 D-8・§8.5・§9.7・INV-9・AC-25・AC-26)。551(地震情報)と 556(緊急地震速報(警報))だけを読み、id で重なりを除き、直近 5 件と帯を持つ。
// つなぎ方: quakeEnabled の間だけ WebSocket を 1 本、つながったら履歴を 1 回。切れたら 5 秒から倍に 300 秒まで空ける(1 分以上つながっていた後は 5 秒から)。
// 履歴は一覧(551)にだけ使い、帯と DashAlert は出さない。
using System.Globalization;
using System.Text.Json;

namespace DeskSlate.Core;

public sealed class QuakeFeed
{
    public const int Keep = 5;
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(300);
    public static readonly TimeSpan StableAfter = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan CancelShown = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Jst = TimeSpan.FromHours(9);
    private const int HistoryLimit = 20; // 556 も混ざるので 551 が 5 件残るよう多めに
    private const int SeenMax = 500;

    private static readonly string[] TimeFormats = ["yyyy/M/d H:mm:ss", "yyyy/M/d H:mm:ss.f", "yyyy/M/d H:mm:ss.ff", "yyyy/M/d H:mm:ss.fff", "yyyy/M/d H:mm"];

    private readonly IQuakeSocket _socket;
    private readonly Func<Settings> _settings;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly bool _sandbox;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Action<QuakeBanner> _warned;
    private readonly Action _changed;
    private readonly Lock _lock = new();
    private readonly List<QuakeItem> _recent = [];
    private readonly HashSet<string> _seen = [];
    private readonly Queue<string> _seenOrder = new();
    private QuakeBanner? _banner;
    private string? _bannerEvent;
    private long? _openedUs;
    private CancellationTokenSource? _conn;
    private bool _down; // 切れたとログに書いて、まだ戻っていない
    private bool _reconnectNow;

    /// <param name="delay">つなぎ直しの待ちと、オフの間の見直しの待ち。テストは偽。</param>
    /// <param name="warned">警報(取消と訓練を除く)を受けた。同じ eventId の続報では呼ばない。</param>
    public QuakeFeed(IQuakeSocket socket, Func<Settings> settings, IClock clock, Action<string> log, bool sandbox,
        Func<TimeSpan, CancellationToken, Task> delay, Action<QuakeBanner> warned, Action changed)
    {
        _socket = socket;
        _settings = settings;
        _clock = clock;
        _log = log;
        _sandbox = sandbox;
        _delay = delay;
        _warned = warned;
        _changed = changed;
    }

    public QuakeStatus Status
    {
        get
        {
            var enabled = _settings().QuakeEnabled;
            var now = _clock.UtcNow;
            lock (_lock)
            {
                var banner = _banner is { } b && b.Until > now ? b : null;
                return new(enabled, enabled && _openedUs is not null, [.. _recent], banner);
            }
        }
    }

    /// <summary>受けた報 1 件(WebSocket の 1 フレーム)。読めない・知らない code は捨てる。</summary>
    public void Accept(string json) => Handle(json, history: false);

    /// <summary>今の接続か、つなぎ直しの待ちを切り上げて、すぐつなぎ直す(スリープからの復帰。§10)。</summary>
    public void Reconnect()
    {
        CancellationTokenSource? conn;
        lock (_lock)
        {
            _reconnectNow = true;
            conn = _conn;
        }

        // 取り消しの続きはその場で走るので、ロックの外で。閉じた後なら何もしない
        try
        {
            conn?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var wait = FirstWait;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!_settings().QuakeEnabled)
                {
                    wait = FirstWait;
                    await _delay(Poll, ct).ConfigureAwait(false);
                    continue;
                }

                var openedFor = await ConnectOnceAsync(ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (openedFor >= StableAfter)
                {
                    wait = FirstWait; // 10 分で切られるのは普通のこと
                }

                if (_settings().QuakeEnabled)
                {
                    wait = await PauseAsync(wait, ct).ConfigureAwait(false) ? FirstWait : wait * 2 > MaxWait ? MaxWait : wait * 2;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>つなぎ直すまで待つ。スリープからの復帰(Reconnect)なら切り上げて真。</summary>
    private async Task<bool> PauseAsync(TimeSpan wait, CancellationToken ct)
    {
        using var pause = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_lock)
        {
            if (_reconnectNow)
            {
                _reconnectNow = false;
                return true;
            }

            _conn = pause;
        }

        try
        {
            await _delay(wait, pause.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }

        lock (_lock)
        {
            _conn = null;
            var now = _reconnectNow;
            _reconnectNow = false;
            return now;
        }
    }

    /// <summary>1 回つなぎ、閉じるまで待つ。つながっていた長さを返す(つながらなければ 0)。</summary>
    private async Task<TimeSpan> ConnectOnceAsync(CancellationToken ct)
    {
        using var conn = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_lock)
        {
            _conn = conn;
            _openedUs = null;
        }

        var (ws, api) = QuakeEndpoints.Pick(_sandbox);
        Task? history = null;
        void Opened()
        {
            bool back;
            lock (_lock)
            {
                if (_openedUs is not null || conn.IsCancellationRequested)
                {
                    return;
                }

                _openedUs = _clock.NowUs;
                history = FetchHistoryAsync(api, conn.Token);
                back = _down;
                _down = false;
            }

            if (back)
            {
                _log("地震の受信が戻った");
            }

            _changed();
        }

        Task run;
        try
        {
            run = _socket.RunAsync(ws, Opened, json =>
            {
                Accept(json);
                return Task.CompletedTask;
            }, conn.Token);
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            run = Task.FromException(ex);
        }

        while (!run.IsCompleted && !conn.IsCancellationRequested)
        {
            await Task.WhenAny(run, Task.Delay(Poll, conn.Token)).ConfigureAwait(false);
            if (!run.IsCompleted && !_settings().QuakeEnabled)
            {
                await conn.CancelAsync().ConfigureAwait(false);
            }
        }

        try
        {
            await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (conn.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            bool first;
            lock (_lock)
            {
                first = !_down;
                _down = true;
            }

            if (first)
            {
                _log($"地震の受信が切れた: {ex.GetType().Name}"); // 例外の文はアドレスを含むことがあるので型名だけ。戻るまでは 1 行だけ
            }
        }

        long? opened;
        lock (_lock)
        {
            _conn = null;
            opened = _openedUs;
            _openedUs = null;
        }

        if (history is not null)
        {
            await history.ConfigureAwait(false);
        }

        _changed();
        return opened is { } o ? TimeSpan.FromMicroseconds(_clock.NowUs - o) : TimeSpan.Zero;
    }

    private async Task FetchHistoryAsync(Uri api, CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            var text = await _socket.HistoryAsync(api, HistoryLimit, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    Handle(e.GetRawText(), history: true);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (DashboardService.PortFailed(ex))
        {
            _log($"地震の履歴を取れない: {ex.GetType().Name}");
        }
    }

    private void Handle(string json, bool history)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(json);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            _log("地震の報を読めないので捨てた");
            return;
        }

        if (root.ValueKind != JsonValueKind.Object || Int(root, "code") is not (551 or 556) || (history && Int(root, "code") != 551))
        {
            return; // 知らない code は捨てる。履歴の 556 は使わない(古い警報で帯を出さない)
        }

        // WebSocket は _id、REST は id(ShindoAtlas の P2pEnvelope と同じ読み)。出所で id が振り直されることがあるので、
        // 同じ報の組(ShindoAtlas の E-17: code・issue.time・issue.type・earthquake.time。556 は eventId・serial・取消)でも除く
        var id = Str(root, "id") ?? Str(root, "_id");
        var key = ReportKey(root);
        lock (_lock)
        {
            if ((id is not null && _seen.Contains(id)) || (key is not null && _seen.Contains(key)))
            {
                return;
            }

            foreach (var k in new[] { id, key }.OfType<string>())
            {
                _seen.Add(k);
                _seenOrder.Enqueue(k);
            }

            while (_seenOrder.Count > SeenMax)
            {
                _seen.Remove(_seenOrder.Dequeue());
            }
        }

        if (Int(root, "code") == 551)
        {
            AddQuake(id ?? "", root);
        }
        else
        {
            Warning(root);
        }
    }

    private void AddQuake(string id, JsonElement root)
    {
        var eq = Obj(root, "earthquake");
        var hypo = eq is { } e ? Obj(e, "hypocenter") : null;
        var magnitude = hypo is { } h ? Num(h, "magnitude") : null;
        var scale = eq is { } e2 ? Num(e2, "maxScale") : null;
        var item = new QuakeItem(
            id,
            ParseJst(eq is { } e3 ? Str(e3, "time") : null),
            hypo is { } h2 && Str(h2, "name") is { Length: > 0 } name ? name : null,
            magnitude is >= 0 ? magnitude : null,
            scale is >= 0 ? (int)scale.Value : null);
        lock (_lock)
        {
            _recent.Add(item);
            // 新しい順(時刻の無い物は後ろ)。同じ地震の続報(震度速報 → 震源・震度)も別の 1 件として並ぶ
            var sorted = _recent.OrderByDescending(q => q.Time ?? DateTimeOffset.MinValue).Take(Keep).ToList();
            _recent.Clear();
            _recent.AddRange(sorted);
        }

        _changed();
    }

    private void Warning(JsonElement root)
    {
        if (Bool(root, "test"))
        {
            _log("緊急地震速報(警報)の訓練・試験の報を受けた(帯は出さない)");
            return;
        }

        var now = _clock.UtcNow;
        var issue = Obj(root, "issue");
        var issuedAt = ParseJst(issue is { } i ? Str(i, "time") : null) ?? now;
        var eventId = issue is { } i2 ? Str(i2, "eventId") : null;
        QuakeBanner banner;
        var alert = false;
        if (Bool(root, "cancelled"))
        {
            bool another;
            lock (_lock)
            {
                another = _banner is { Cancelled: false } shown && shown.Until > now && eventId is not null && _bannerEvent is not null && eventId != _bannerEvent;
            }

            if (another)
            {
                _log("別の地震の取消を受けた(出ている警報はそのまま)");
                return;
            }

            banner = new(issuedAt, null, true, now + CancelShown);
        }
        else
        {
            var hypo = Obj(root, "earthquake") is { } eq ? Obj(eq, "hypocenter") : null;
            var epicenter = hypo is { } h && Str(h, "name") is { Length: > 0 } name ? name : null;
            banner = new(issuedAt, epicenter, false, now + TimeSpan.FromSeconds(_settings().QuakeBannerSec));
            lock (_lock)
            {
                // 同じ地震の続報(serial が増える)では知らせ直さない
                alert = _banner is not { Cancelled: false } shown || shown.Until <= now || eventId is null || eventId != _bannerEvent;
            }
        }

        lock (_lock)
        {
            _banner = banner;
            _bannerEvent = banner.Cancelled ? null : eventId;
        }

        _changed();
        if (alert)
        {
            _warned(banner);
        }
    }

    /// <summary>id に頼らない同じ報の組。issue が無ければ null(id だけで除く)。</summary>
    private static string? ReportKey(JsonElement root)
    {
        if (Obj(root, "issue") is not { } issue)
        {
            return null;
        }

        return Int(root, "code") == 551
            ? $"k:551|{Str(issue, "time")}|{Str(issue, "type")}|{(Obj(root, "earthquake") is { } eq ? Str(eq, "time") : null)}"
            : $"k:556|{Str(issue, "time")}|{Str(issue, "eventId")}|{Str(issue, "serial")}|{Bool(root, "cancelled")}";
    }

    /// <summary>P2P の時刻(日本時間・タイムゾーンの表記なし)を +09:00 で読む。読めなければ null。</summary>
    public static DateTimeOffset? ParseJst(string? text) =>
        DateTime.TryParseExact(text?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? new DateTimeOffset(t, Jst) : null;

    /// <summary>表示は PC のタイムゾーンに関係なく日本時間。</summary>
    public static string FormatJst(DateTimeOffset t, string format) => t.ToOffset(Jst).ToString(format, CultureInfo.InvariantCulture);

    private static JsonElement? Obj(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
