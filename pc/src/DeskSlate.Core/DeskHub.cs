// 今の設定を持ち、非常停止と機能のオンとオフを切り替えて保存し、つないでいる端末へ Features・Notice(panic)・PanelLayout・ShowPage・ShowTab・ButtonLive を送る(FR-2・FR-4・FR-5・FR-11)。
// 端末からの機能の枠(0x52・0x57・0x61・0x80・0x82〜0x84・0x90)を InputGate で振り分け(0x57 は HoldKeys が門番を見る)、断りは §9.3 の結果のメッセージで返し、通った物だけを実行器と Attach の部品へ渡す。セッションの間はミキサーとパッドを見回り、ダッシュボードを送る。
// ソケットは知らない(Link も Platform も参照しない)。送るのは FrameSender、受けるのは Frame の列。Trace は Probe の serve が 1 行ずつ出す。
// 2026-11-29 の目玉の 4 機能: ButtonLive の状態(states)、再生中の曲(NowPlaying・NowPlayingArt・MediaCommand)、ボタンの絵(ButtonArt と PanelButton.Art)、
// 端末で打った文(TextSend・TextResult・ClipboardGet・ClipboardText)。曲の題・クリップボードの文・打った文はログと Trace に出さない(長さだけ)。
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;

namespace DeskSlate.Core;

public delegate ValueTask FrameSender(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct);

public sealed class DeskHub
{
    public static readonly IReadOnlyList<string> FeatureNames = ["panel", "mixer", "dashboard", "scan", "pad"];

    private const long ThrottleUs = 1_000_000; // Reject と PadResult は同じ理由を 1 秒に 1 回まで(§9.3)

    private readonly SettingsStore _store;
    private readonly IActionRunner _actions;
    private readonly IAudioSessions _audio;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Func<string?> _foregroundExe;
    private readonly Lock _lock = new();
    private readonly Dictionary<(MessageType, string), long> _lastSent = [];
    private readonly List<Task> _scriptPresses = [];
    private readonly HashSet<string> _toggling = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sentArts = new(StringComparer.Ordinal); // このセッションで端末へ送ったボタンの絵の印
    private readonly TypingSlot _ownSlot = new(); // 読み取りの部品(と同じ枠を持つ実行器)が無い時の打ち込みの枠
    private Settings _settings;
    private (FrameSender Send, CancellationToken Ct)? _session;

    /// <param name="foregroundExe">前面のアプリの exe 名。取れないときは null(D-17: 入力を注入する操作は blocked_app に倒れる)。</param>
    public DeskHub(Settings settings, SettingsStore store, IActionRunner actions, IAudioSessions audio, IKeySender keys, IClock clock,
        Action<string> log, Func<string?> foregroundExe)
    {
        _settings = settings;
        _store = store;
        _actions = actions;
        _audio = audio;
        _clock = clock;
        _log = log;
        _foregroundExe = foregroundExe;
        Keys = new HeldInputs(keys, () => Settings.Panic);
    }

    public Settings Settings
    {
        get
        {
            lock (_lock)
            {
                return _settings;
            }
        }
    }

    /// <summary>実行器がキーとマウスを注入する口。押したままの物を覚え、非常停止で離す。</summary>
    public HeldInputs Keys { get; }

    /// <summary>設定が変わった(画面とトレイの更新用)。呼ぶ側のスレッドから来る。</summary>
    public event Action? Changed;

    /// <summary>送った枠と、受けた枠の type と扱いを 1 行ずつ(SENT・RECV で始まる。中身の文字は載せない。INV-11)。</summary>
    public event Action<string>? Trace;

    /// <summary>端末へ送る機能の形。typeText・typeEnter・clipRead は真の時だけ書く(偽は null。古い端末と同じ形のまま)。</summary>
    public static FeaturesMsg FeaturesOf(Settings s)
    {
        var typeText = s.Features.Pad && s.AllowKeyActions;
        return new(s.Features.Panel, s.Features.Mixer, s.Features.Dashboard, s.Features.Scan, s.Features.Pad, s.Panic,
            typeText ? true : null, typeText && s.AllowRemoteEnter ? true : null, s.Features.Pad && s.AllowClipboardRead ? true : null);
    }

    /// <summary>名前(panel・mixer・dashboard・scan・pad)の機能がオンか。知らない名前は偽。</summary>
    public static bool IsOn(Features f, string name) => name switch
    {
        "panel" => f.Panel,
        "mixer" => f.Mixer,
        "dashboard" => f.Dashboard,
        "scan" => f.Scan,
        "pad" => f.Pad,
        _ => false,
    };

    /// <summary>名前(panel・mixer・dashboard・scan・pad)の機能を反転した物。知らない名前は null。</summary>
    public static Features? Toggle(Features f, string name) => name switch
    {
        "panel" => f with { Panel = !f.Panel },
        "mixer" => f with { Mixer = !f.Mixer },
        "dashboard" => f with { Dashboard = !f.Dashboard },
        "scan" => f with { Scan = !f.Scan },
        "pad" => f with { Pad = !f.Pad },
        _ => null,
    };

    public Task SetPanicAsync(bool on) => UpdateAsync(s => s with { Panic = on });

    /// <summary>
    /// Phase 3〜5 の部品を差し込む(作る順の都合で ctor の後。部品は hub.Keys を要る)。セッションを始める前に 1 回呼ぶ。
    /// null の部品の機能は Phase 1 のまま(読み取りと写真は通っても disabled、音量は ctor の audio、パッドは何もしない)。
    /// </summary>
    public void Attach(DeskServices services) => _services = services;

    private DeskServices _services = new();

    /// <summary>パッドの押したままを見る間隔(FR-26 の 1 秒より十分短く)。</summary>
    public static readonly TimeSpan PadTickInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// 前面のアプリが変わった(IForegroundWatcher.Changed から呼ぶ)。pageRules に当たれば ShowPage を送る(FR-11・AC-14)。
    /// exe が不明(null)・つないでいない・機能「パネル」がオフ・当たる行が無い・行のページが無いときは何も送らない(D-17)。
    /// </summary>
    public async Task ForegroundChangedAsync(string? exe)
    {
        (FrameSender Send, CancellationToken Ct)? session;
        Settings s;
        lock (_lock)
        {
            session = _session;
            s = _settings;
        }

        // 入力を送らないアプリ(か不明)が前に来たら、押したままのキーとボタンをすぐ離す(INV-10。パッドの 1 秒の見張りを待たない)
        if (exe is null || s.BlockedApps.Contains(exe, StringComparer.OrdinalIgnoreCase))
        {
            _services.Hold?.Release(); // 先に離す(押したままの覚えも消す)。残りは ReleaseAll
            Keys.ReleaseAll();
        }

        if (exe is null || session is not { } live || !s.Features.Panel)
        {
            return;
        }

        var rule = s.Panel.PageRules.FirstOrDefault(r => string.Equals(r.Exe, exe, StringComparison.OrdinalIgnoreCase));
        if (rule is null || !s.Panel.Pages.Any(p => p.Id == rule.PageId))
        {
            return;
        }

        try
        {
            await live.Send(MessageType.ShowPage, MessageJson.Serialize(new ShowPageMsg(rule.PageId)), live.Ct).ConfigureAwait(false);
            Trace?.Invoke("SENT ShowPage");
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
    }

    /// <summary>
    /// 設定を変えて保存する。非常停止を入れたら、押したままの物を先に離す(INV-10)。
    /// features か panic が変わったら、つないでいる端末へ Features を送り、panic が変わったら Notice(panic) も送る。
    /// </summary>
    public async Task UpdateAsync(Func<Settings, Settings> change)
    {
        Settings before, after;
        (FrameSender Send, CancellationToken Ct)? session;
        lock (_lock)
        {
            before = _settings;
            after = _settings = change(before).Normalize();
            session = _session;
        }

        if (after.Panic && !before.Panic)
        {
            Keys.ReleaseAll();
        }

        // 押している間だけのキー: 押しているボタンが消えた・キーが変わった・非常停止・機能「パネル」やキーの動作のオフ・入力を送らないアプリの追加で離す。
        // パネルの他の所の書き換え(押している間に押したトグルの反転の保存など)では離さない(押して話すが途中で切れる)
        _services.Hold?.Recheck();

        if (after.Panic != before.Panic)
        {
            _log($"非常停止を{(after.Panic ? "入れた" : "解いた")}");
        }

        try
        {
            _store.Save(after);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"設定を保存できない: {ex.GetType().Name}"); // 今の値は覚えたまま続ける
        }

        Changed?.Invoke();
        // record の == は一覧の中身を比べないので、端末へ送る形の JSON で比べる(動作だけの変更では送らない)
        var layoutChanged = !LayoutJson(before).AsSpan().SequenceEqual(LayoutJson(after));
        var featuresChanged = FeaturesOf(after) != FeaturesOf(before); // 機能・非常停止と、端末で打つ・Enter・クリップボードを読むの許可
        if (session is not { } live || (!featuresChanged && !layoutChanged))
        {
            return;
        }

        try
        {
            if (featuresChanged)
            {
                await SendFeaturesAsync(live.Send, after, live.Ct).ConfigureAwait(false);
            }

            if (after.Panic != before.Panic)
            {
                await live.Send(MessageType.Notice, Messages.ToJson(new NoticeMsg("panic", JsonSerializer.SerializeToElement(after.Panic))), live.Ct).ConfigureAwait(false);
                Trace?.Invoke($"SENT Notice panic={Bool(after.Panic)}");
            }

            if (layoutChanged)
            {
                await SendLayoutAsync(live.Send, after, live.Ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた。次の接続の最初に Features を送る
        }
    }

    /// <summary>認証の済んだ 1 本のセッション: 最初に Features を送り、受けた枠を振り分ける。戻ったら接続を閉じてよい。</summary>
    public async Task RunSessionAsync(FrameSender send, ChannelReader<Frame> incoming, CancellationToken ct)
    {
        lock (_lock)
        {
            _session = (send, ct);
            _lastSent.Clear();
            _sentArts.Clear();
        }

        var services = _services;
        using var loops = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task[] background = [];
        try
        {
            var s = Settings;
            await SendFeaturesAsync(send, s, ct).ConfigureAwait(false);
            await SendLayoutAsync(send, s, ct).ConfigureAwait(false);
            background =
            [
                services.Mixer is { } mixer ? MixerLoopAsync(mixer, send, loops.Token) : Task.CompletedTask,
                services.Pad is not null || services.Hold is not null ? HoldLoopAsync(services, loops.Token) : Task.CompletedTask,
                services.Dashboard is { } dash ? DashLoopAsync(dash, send, loops.Token) : Task.CompletedTask,
                LiveLoopAsync(send, loops.Token),
                services.NowPlaying is { } media ? NowPlayingLoopAsync(media, send, loops.Token) : Task.CompletedTask,
            ];
            await foreach (var f in incoming.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!await HandleAsync(f, send, ct).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                _session = null;
            }

            await loops.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(background).ConfigureAwait(false);
            services.Photo?.Abort(); // §10: 途中の .part を残さない
            services.Pad?.Release(); // 押したままのボタンを離す
            services.Hold?.Reset(); // 押している間だけのキーも離す
            await WaitScriptsAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// つないだ直後に 1 回と、mixerPollMs ごとに読み直して変わったときに MixerState を送る(FR-14)。
    /// 機能「ミキサー」がオフの間は読まず送らない。オンに戻ったら、変わっていなくても 1 回送る。
    /// </summary>
    private async Task MixerLoopAsync(MixerService mixer, FrameSender send, CancellationToken ct)
    {
        // 送った物と比べる(Refresh の戻り値は、画面など別の呼び手が先に読み直すと偽になるので使わない)
        byte[]? last = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var s = Settings;
                if (!s.Features.Mixer)
                {
                    last = null;
                }
                else
                {
                    mixer.Refresh();
                    var state = mixer.Current;
                    var json = MessageJson.Serialize(state);
                    if (last is null || !json.AsSpan().SequenceEqual(last))
                    {
                        last = json;
                        await send(MessageType.MixerState, json, ct).ConfigureAwait(false);
                        Trace?.Invoke($"SENT MixerState rows={state.Rows.Count.ToString(CultureInfo.InvariantCulture)} noDevice={Bool(state.NoDevice)}");
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(s.MixerPollMs), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
    }

    /// <summary>
    /// 機能「ダッシュボード」がオンの間: つないだ直後と並びが変わった時に DashLayout、1 秒ごとに DashData(全量。D-18)、Alert で DashAlert を送る。
    /// 並びを送った直後に警報の帯が出ていれば DashAlert も送る(§10)。オフの間は何も送らず、オンに戻ったら並びから送り直す。
    /// </summary>
    private async Task DashLoopAsync(DashboardService dash, FrameSender send, CancellationToken ct)
    {
        byte[]? layout = null;
        string? traced = null;

        async Task SendAlertAsync(DashAlertMsg a)
        {
            try
            {
                await send(MessageType.DashAlert, MessageJson.Serialize(a), ct).ConfigureAwait(false);
                Trace?.Invoke($"SENT DashAlert kind={a.Kind}"); // 文は監視の名前を含むので出さない
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // 切れた
            }
        }

        void OnAlert(DashAlertMsg a)
        {
            if (Volatile.Read(ref layout) is not null && Settings.Features.Dashboard)
            {
                _ = SendAlertAsync(a);
            }
        }

        dash.Alert += OnAlert;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!Settings.Features.Dashboard)
                {
                    Volatile.Write(ref layout, null);
                }
                else
                {
                    var current = dash.Layout;
                    var json = MessageJson.Serialize(current);
                    if (layout is null || !json.AsSpan().SequenceEqual(layout))
                    {
                        var first = layout is null;
                        await send(MessageType.DashLayout, json, ct).ConfigureAwait(false);
                        Volatile.Write(ref layout, json);
                        Trace?.Invoke($"SENT DashLayout pages={current.Pages.Count.ToString(CultureInfo.InvariantCulture)} tiles={current.Pages.Sum(p => p.Tiles.Count).ToString(CultureInfo.InvariantCulture)}");
                        if (first && dash.BannerAlert() is { } banner)
                        {
                            await SendAlertAsync(banner).ConfigureAwait(false);
                        }
                    }

                    var data = dash.Snapshot();
                    await send(MessageType.DashData, MessageJson.Serialize(data), ct).ConfigureAwait(false);
                    // 毎秒の行で埋めないよう、状態の数が変わった時だけ出す
                    var line = $"SENT DashData tiles={data.Tiles.Count.ToString(CultureInfo.InvariantCulture)}"
                        + string.Concat(new[] { "ok", "warn", "bad", "unknown", "unavailable" }
                            .Select(st => (st, n: data.Tiles.Values.Count(t => t.State == st)))
                            .Where(x => x.n > 0)
                            .Select(x => $" {x.st}={x.n.ToString(CultureInfo.InvariantCulture)}"));
                    if (line != traced)
                    {
                        traced = line;
                        Trace?.Invoke(line);
                    }
                }

                await Task.Delay(DashInterval, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
        finally
        {
            dash.Alert -= OnAlert;
        }
    }

    /// <summary>DashData を送る間隔(D-18)。</summary>
    public static readonly TimeSpan DashInterval = TimeSpan.FromSeconds(1);

    // パッドの左右と、押している間だけのキーの 1 秒の見張り
    private static async Task HoldLoopAsync(DeskServices services, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(PadTickInterval, ct).ConfigureAwait(false);
                services.Pad?.Tick();
                services.Hold?.Tick();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 走っているスクリプトの押下の結果を待つ。端末が閉じた(ct の取り消し)ときは待たない(スクリプトは止めずに最後まで走らせ、記録に残す)。
    /// </summary>
    private async Task WaitScriptsAsync(CancellationToken ct)
    {
        Task[] pending;
        lock (_lock)
        {
            pending = [.. _scriptPresses];
        }

        try
        {
            await Task.WhenAll(pending).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // 絵の印(Art)を入れた後の形で比べる(exe の場所を変えて絵が変わったら送り直す)。
    // ponytail: before も今の口で作り直すので、exe のアイコンの中身だけの変化は設定を変えるまで気付かない(Platform も場所ごとに覚える)。要るなら送った並びを覚えて比べる
    // ponytail: 端末は絵を 64 枚まで覚える。65 種類目からは古い絵を送り直さない(並びの絵の数を 64 までにするなら PanelRules で)
    private byte[] LayoutJson(Settings s) => MessageJson.Serialize(LayoutOf(s).Layout);

    /// <summary>ボタンの絵 1 枚の上限(超えたら絵なし)。</summary>
    public const int MaxButtonArtBytes = 64 * 1024;

    /// <summary>
    /// 端末へ送る並びと、その中の絵(印 → PNG)。記号が exe で動作が開く・app のボタンだけ、IIconSource の PNG の SHA-256 の先頭 16 桁を Art に入れる。
    /// 取れない・64 KiB を超える絵は絵なし(記号もなし)。exe の場所は端末へ送らない。
    /// </summary>
    private (PanelLayoutMsg Layout, List<(string Mark, byte[] Png)> Arts) LayoutOf(Settings s)
    {
        var layout = s.Panel.ToLayout();
        if (_services.Icons is not { } icons)
        {
            return (layout, []);
        }

        var arts = new List<(string Mark, byte[] Png)>();
        PanelButton WithArt(PanelButton b, PanelButtonDef def)
        {
            if (def is not { Icon: PanelLimits.ExeIcon, Action: OpenAction { Kind: "app" } open } || icons.PngFor(open.Target) is not { Length: > 0 and <= MaxButtonArtBytes } png)
            {
                return b;
            }

            var mark = Convert.ToHexStringLower(SHA256.HashData(png))[..16];
            if (!arts.Exists(a => a.Mark == mark))
            {
                arts.Add((mark, png));
            }

            return b with { Art = mark };
        }

        var pages = layout.Pages.Zip(s.Panel.Pages, (p, def) => p with { Buttons = p.Buttons.Zip(def.Buttons, WithArt).ToList() }).ToList();
        return (new PanelLayoutMsg(pages), arts);
    }

    /// <summary>まだこのセッションで送っていない絵を ButtonArt([印 8 バイト][PNG])で送ってから、PanelLayout を送る。</summary>
    private async Task SendLayoutAsync(FrameSender send, Settings s, CancellationToken ct)
    {
        var (layout, arts) = LayoutOf(s);
        foreach (var (mark, png) in arts)
        {
            lock (_lock)
            {
                if (!_sentArts.Add(mark))
                {
                    continue;
                }
            }

            var payload = new byte[8 + png.Length];
            Convert.FromHexString(mark).CopyTo(payload, 0);
            png.CopyTo(payload, 8);
            await send(MessageType.ButtonArt, payload, ct).ConfigureAwait(false);
            Trace?.Invoke($"SENT ButtonArt bytes={png.Length.ToString(CultureInfo.InvariantCulture)}");
        }

        await send(MessageType.PanelLayout, MessageJson.Serialize(layout), ct).ConfigureAwait(false);
        Trace?.Invoke($"SENT PanelLayout pages={layout.Pages.Count.ToString(CultureInfo.InvariantCulture)} buttons={layout.Pages.Sum(p => p.Buttons.Count).ToString(CultureInfo.InvariantCulture)}");
    }

    private async Task SendFeaturesAsync(FrameSender send, Settings s, CancellationToken ct)
    {
        var f = FeaturesOf(s);
        await send(MessageType.Features, MessageJson.Serialize(f), ct).ConfigureAwait(false);
        var extra = (f.TypeText == true ? " typeText=true" : "") + (f.TypeEnter == true ? " typeEnter=true" : "") + (f.ClipRead == true ? " clipRead=true" : "");
        Trace?.Invoke($"SENT Features panel={Bool(f.Panel)} mixer={Bool(f.Mixer)} dashboard={Bool(f.Dashboard)} scan={Bool(f.Scan)} pad={Bool(f.Pad)}{extra} panic={Bool(f.Panic)}");
    }

    /// <summary>1 つの枠を扱う。偽を返したら接続を閉じる(認証の前の操作。AC-6)。</summary>
    private async Task<bool> HandleAsync(Frame f, FrameSender send, CancellationToken ct)
    {
        var type = (MessageType)f.Type;
        var gate = new GateState(true, Settings, _foregroundExe());
        try
        {
            return type switch
            {
                MessageType.ButtonPress => await ButtonAsync(MessageJson.Deserialize<ButtonPressMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.ButtonHold => await HoldAsync(MessageJson.Deserialize<ButtonHoldMsg>(f.Payload.Span), send, ct).ConfigureAwait(false),
                MessageType.MixerSet => await MixerAsync(MessageJson.Deserialize<MixerSetMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerPreset => await MixerOpAsync(type, PresetRun(MessageJson.Deserialize<MixerPresetMsg>(f.Payload.Span), gate.Settings), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerUndo => await MixerOpAsync(type, m => Task.FromResult(m.Undo()), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerPresetSave => await MixerOpAsync(type, SaveRun(MessageJson.Deserialize<MixerPresetSaveMsg>(f.Payload.Span)), gate, send, ct).ConfigureAwait(false),
                MessageType.ScanText => await ScanAsync(MessageJson.Deserialize<ScanTextMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.PhotoBegin => await PhotoAsync(type, MessageJson.Deserialize<PhotoBeginMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.PhotoEnd => await PhotoAsync(type, MessageJson.Deserialize<PhotoEndMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.PhotoChunk => await PhotoAsync(type, f.Payload, gate, send, ct).ConfigureAwait(false),
                MessageType.PadInput => await PadAsync(f.Payload, gate, send, ct).ConfigureAwait(false),
                MessageType.MediaCommand => await MediaCommandAsync(MessageJson.Deserialize<MediaCommandMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.TextSend => await TextSendAsync(MessageJson.Deserialize<TextSendMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.ClipboardGet => await ClipboardGetAsync(MessageJson.Deserialize<ClipboardGetMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                _ => Drop(type, "unexpected"),
            };
        }
        catch (JsonException)
        {
            // 読めない payload は捨てる。投げると LinkSession がセッションごと閉じる
            _log($"{type} の中身を読めないので捨てた");
            return Drop(type, "unreadable");
        }
    }

    private bool Drop(MessageType type, string why)
    {
        Trace?.Invoke($"RECV {type} drop {why}");
        return true;
    }

    /// <summary>通さない判定を扱う。認証の前なら閉じる(偽)、そうでなければ理由を返す。</summary>
    private string? Rejected(MessageType type, GateVerdict v, out bool close)
    {
        close = v == GateVerdict.Unauthenticated;
        if (close)
        {
            Trace?.Invoke($"RECV {type} close unauthenticated");
            return null;
        }

        var reason = InputGate.ToReason(v)!;
        Trace?.Invoke($"RECV {type} reject {reason}");
        return reason;
    }

    private async Task<bool> ButtonAsync(ButtonPressMsg press, GateState gate, FrameSender send, CancellationToken ct)
    {
        // 機能のオフと非常停止を先に見る(「開く」はそれ以外で断られない)。その後でボタンを引き、動作の種類で見直す
        // 非常停止の間も DeskSlate 自身の動作(panic のボタン)だけは引いて通す。知らないボタンは今までどおり panic で返す
        var verdict = InputGate.Decide(Operation.ButtonOpen, gate);
        Operation? kind = null;
        if (verdict == GateVerdict.Panic && _actions.KindOf(press.ButtonId) == Operation.ButtonApp)
        {
            kind = Operation.ButtonApp;
            verdict = InputGate.Decide(Operation.ButtonApp, gate);
        }
        else if (verdict == GateVerdict.Allow)
        {
            kind = _actions.KindOf(press.ButtonId);
            if (kind is null)
            {
                // 端末のパネルが古い(§10): 断ってから、今の並びを送り直す(AC-13)
                Trace?.Invoke($"RECV {MessageType.ButtonPress} reject {Reasons.UnknownButton}");
                _log($"button unknown {Reasons.UnknownButton}");
                await SendResultAsync(send, MessageType.ButtonResult, new ButtonResultMsg(press.PressId, false, Reasons.UnknownButton), ct).ConfigureAwait(false);
                await SendLayoutAsync(send, Settings, ct).ConfigureAwait(false);
                return true;
            }

            verdict = InputGate.Decide(kind.Value, gate);
        }

        if (verdict != GateVerdict.Allow)
        {
            var reason = Rejected(MessageType.ButtonPress, verdict, out var close);
            if (!close)
            {
                // 門番で断った押下も、種類と理由だけログに残す(実行器まで行った押下と同じ形。本物の実行の確かめ 2026-11-27)
                _log($"button {PanelRunner.KindName(kind ?? _actions.KindOf(press.ButtonId))} {reason}");
                await SendResultAsync(send, MessageType.ButtonResult, new ButtonResultMsg(press.PressId, false, reason), ct).ConfigureAwait(false);
            }

            return !close;
        }

        Trace?.Invoke($"RECV {MessageType.ButtonPress} allow {kind}");
        if (kind is Operation.ButtonScript or Operation.ButtonMulti or Operation.ButtonText or Operation.ButtonToggle)
        {
            // スクリプト(最長 scriptTimeoutSec)・マルチ(待ちだけで最長 35 秒)・文字・トグル(側がスクリプトのことがある)は長くかかる。
            // 受け取り(端末の panic のボタン)を止めないよう待たずに進め、実行中の 2 本目は実行器か DeskHub が busy で返す(§10)
            if (kind == Operation.ButtonToggle && !BeginToggle(press.ButtonId))
            {
                Trace?.Invoke($"RECV {MessageType.ButtonPress} reject {Reasons.Busy}");
                _log($"button toggle {Reasons.Busy}");
                await SendResultAsync(send, MessageType.ButtonResult, new ButtonResultMsg(press.PressId, false, Reasons.Busy), ct).ConfigureAwait(false);
                return true;
            }

            var run = kind == Operation.ButtonToggle ? RunTogglePressAsync(press, send, ct) : RunScriptPressAsync(press, send, ct);
            lock (_lock)
            {
                _scriptPresses.RemoveAll(t => t.IsCompleted);
                _scriptPresses.Add(run);
            }

            return true;
        }

        var result = await _actions.RunAsync(press, ct).ConfigureAwait(false);
        await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>押している間だけ押すキー(0x57)。結果を返すのは最初の down=true だけ(送り直しと離すは何も返さない)。部品が無ければ(Attach の前)disabled。</summary>
    private async Task<bool> HoldAsync(ButtonHoldMsg hold, FrameSender send, CancellationToken ct)
    {
        var result = _services.Hold is { } keys ? keys.Handle(hold) : hold.Down ? new ButtonResultMsg(hold.PressId, false, Reasons.Disabled) : null;
        if (result is not null)
        {
            Trace?.Invoke(result.Ok ? $"RECV {MessageType.ButtonHold} allow" : $"RECV {MessageType.ButtonHold} reject {result.Reason}");
            await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        }

        return true;
    }

    // 実行器は最初の await の前に同期で枠(同時 1 本)を取るので、続けて届いた押下は届いた順に busy が決まる
    private async Task RunScriptPressAsync(ButtonPressMsg press, FrameSender send, CancellationToken ct)
    {
        try
        {
            var result = await _actions.RunAsync(press, ct).ConfigureAwait(false);
            await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた。結果は実行の記録に残っている
        }
    }

    // 同じトグルの 2 回目は、1 回目の反転を保存するまで busy(同じ側を 2 回実行しない)
    private bool BeginToggle(string buttonId)
    {
        lock (_lock)
        {
            return _toggling.Add(buttonId);
        }
    }

    private async Task RunTogglePressAsync(ButtonPressMsg press, FrameSender send, CancellationToken ct)
    {
        try
        {
            // 実行器と同じ決め方で、実行する側を知る(状態を持つ Live の付いたトグルは実際の状態)
            var wasOn = Settings.Panel.Find(press.ButtonId)?.Button is { } button && PanelRunner.IsOn(button, LiveStateOf);
            var result = await _actions.RunAsync(press, ct).ConfigureAwait(false);
            if (result.Ok)
            {
                await ToggleDoneAsync(press.ButtonId, wasOn).ConfigureAwait(false);
            }

            await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
        finally
        {
            lock (_lock)
            {
                _toggling.Remove(press.ButtonId);
            }
        }
    }

    /// <summary>
    /// トグルの側を実行して成功した後に呼ぶ: On を wasOn の反対にして保存し、見た目が変わればつないでいる端末へ PanelLayout を送り直す。
    /// PC の画面の「試す」(PanelRunner.TryAsync)は DeskHub を通らないので、反転させるなら App が成功の後にこれを呼ぶ。
    /// </summary>
    public Task ToggleDoneAsync(string buttonId, bool wasOn) => UpdateAsync(s => s with { Panel = s.Panel.WithToggle(buttonId, !wasOn) });

    /// <summary>端末にページを開かせる(ボタンの「ページへ移る」。ShowPage の force = 真)。つないでいなければ何もしない。PanelRunner.Extras.ShowPage に渡す。</summary>
    public Task ShowPageAsync(string pageId) => SendNowAsync(MessageType.ShowPage, new ShowPageMsg(pageId, true), "SENT ShowPage force=true");

    /// <summary>端末にタブを開かせる(ShowTab)。つないでいなければ何もしない。PanelRunner.Extras.ShowTab に渡す。</summary>
    public Task ShowTabAsync(string tab) => SendNowAsync(MessageType.ShowTab, new ShowTabMsg(tab), $"SENT ShowTab tab={tab}");

    private async Task SendNowAsync<T>(MessageType type, T msg, string trace)
    {
        (FrameSender Send, CancellationToken Ct)? session;
        lock (_lock)
        {
            session = _session;
        }

        if (session is not { } live)
        {
            return;
        }

        try
        {
            await live.Send(type, MessageJson.Serialize(msg), live.Ct).ConfigureAwait(false);
            Trace?.Invoke(trace);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
    }

    /// <summary>ボタンの Live の今の状態(真 = 点いている)。状態を持たない元と、分からない時は null。PanelRunner.Extras.LiveState に渡す。</summary>
    public bool? LiveStateOf(string live) => LiveValues.StateOf(live, Settings, _services);

    /// <summary>
    /// 機能「パネル」がオンの間、1 秒ごとにボタンに出す値と状態を作り、前に送った物から変わったボタンだけを ButtonLive で送る(つないだ直後とオンに戻した直後は全部)。
    /// 前に送った後に Live を外した・消したボタンは値に "" を、状態を出すのをやめたボタンは状態に偽を 1 回だけ送る。何も変わらなければ送らない。
    /// </summary>
    private async Task LiveLoopAsync(FrameSender send, CancellationToken ct)
    {
        LiveSnapshot? last = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var s = Settings;
                if (!s.Features.Panel)
                {
                    last = null;
                }
                else
                {
                    var now = LiveValues.Snapshot(s, _clock.UtcNow, _services);
                    var values = Diff(now.Values, last?.Values, "");
                    var states = Diff(now.States, last?.States, false);
                    last = now;
                    if (values.Count > 0 || states.Count > 0)
                    {
                        await send(MessageType.ButtonLive, MessageJson.Serialize(new ButtonLiveMsg(values, states.Count > 0 ? states : null)), ct).ConfigureAwait(false);
                        // 値と状態は出さない(件数だけ)
                        Trace?.Invoke($"SENT ButtonLive values={values.Count.ToString(CultureInfo.InvariantCulture)}{(states.Count > 0 ? " states=" + states.Count.ToString(CultureInfo.InvariantCulture) : "")}");
                    }
                }

                await Task.Delay(LiveInterval, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
    }

    /// <summary>ButtonLive を作り直す間隔(契約: 1 秒)。再生中の曲を見る間隔も同じ。</summary>
    public static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(1);

    // 前に送った物(last が null なら全部)から変わった物と、無くなった物には gone を 1 回
    private static Dictionary<string, T> Diff<T>(Dictionary<string, T> now, Dictionary<string, T>? last, T gone)
    {
        var changed = now.Where(kv => last is null || !last.TryGetValue(kv.Key, out var v) || !EqualityComparer<T>.Default.Equals(v, kv.Value)).ToDictionary(StringComparer.Ordinal);
        foreach (var key in last?.Keys.Where(k => !now.ContainsKey(k)) ?? [])
        {
            changed[key] = gone;
        }

        return changed;
    }

    /// <summary>
    /// 再生中の曲(§2): 機能「パネル」と nowPlayingEnabled がオンの間、1 秒ごとに口を読み、変わった時だけ NowPlaying(絵が変わったら先に NowPlayingArt)を送る。
    /// つないだ直後は 1 回送る。オフの間は口を読まず送らない(オフにした時は、曲を送っていれば空の NowPlaying を 1 回)。題と歌手は Trace に出さない。
    /// </summary>
    private async Task NowPlayingLoopAsync(INowPlaying source, FrameSender send, CancellationToken ct)
    {
        var tracker = new NowPlayingTracker();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var s = Settings;
                if (!s.Features.Panel || !s.NowPlayingEnabled)
                {
                    if (tracker.Stop() is { } empty)
                    {
                        await SendNowPlayingAsync(send, empty, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    var (art, msg) = tracker.Next(source.Current, _clock.NowUs);
                    if (art is not null)
                    {
                        await send(MessageType.NowPlayingArt, art, ct).ConfigureAwait(false);
                        Trace?.Invoke($"SENT NowPlayingArt bytes={(art.Length - 4).ToString(CultureInfo.InvariantCulture)}");
                    }

                    if (msg is not null)
                    {
                        await SendNowPlayingAsync(send, msg, ct).ConfigureAwait(false);
                    }
                }

                await Task.Delay(LiveInterval, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
    }

    private async Task SendNowPlayingAsync(FrameSender send, NowPlayingMsg msg, CancellationToken ct)
    {
        await send(MessageType.NowPlaying, MessageJson.Serialize(msg), ct).ConfigureAwait(false);
        Trace?.Invoke(msg.Title.Length == 0 ? "SENT NowPlaying empty" : $"SENT NowPlaying playing={Bool(msg.Playing)} art={Bool(msg.ArtId is not null)}");
    }

    /// <summary>再生の操作(0x5A): 門番は ButtonMedia(メディアのボタンと同じキーを送る)。断った時と知らない操作は Reject(forType 0x5A)で返す(同じ理由は 1 秒に 1 回まで)。</summary>
    private async Task<bool> MediaCommandAsync(MediaCommandMsg m, GateState gate, FrameSender send, CancellationToken ct)
    {
        string reason;
        var verdict = InputGate.Decide(Operation.ButtonMedia, gate);
        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(MessageType.MediaCommand, verdict, out var close)!;
            if (close)
            {
                return false;
            }
        }
        else if (m.Command is "playPause" or "next" or "prev")
        {
            Trace?.Invoke($"RECV {MessageType.MediaCommand} allow {m.Command}");
            Keys.Send(KeyPlanner.Media(new MediaAction { Command = m.Command }));
            _log($"media {m.Command} ok");
            return true;
        }
        else
        {
            reason = Reasons.UnknownKey;
            Trace?.Invoke($"RECV {MessageType.MediaCommand} reject {reason}");
        }

        _log($"media command {reason}");
        if (Due(MessageType.MediaCommand, reason))
        {
            await SendResultAsync(send, MessageType.Reject, new RejectMsg((int)MessageType.MediaCommand, reason), ct).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// 端末で打った文(0x86、§4)。mode が clipboard なら RemoteClipboardSet、ほかは RemoteType の門番に通す。結果は TextResult。
    /// type は 1〜1000 文字(超えは too_long、空は not_typable)。改行・タブ・enter は allowRemoteEnter が偽なら全体を disabled で断り、真でも改行とタブは合わせて 20 個まで(超えは too_long)。
    /// 打つのは受け取りを止めずに進め(端末の非常停止のボタンを待たせない)、1 文字ごとに門番を見直す。打ち込みの枠が埋まっていれば busy。
    /// </summary>
    private async Task<bool> TextSendAsync(TextSendMsg m, GateState gate, FrameSender send, CancellationToken ct)
    {
        var clipboard = m.Mode == "clipboard";
        var op = clipboard ? Operation.RemoteClipboardSet : Operation.RemoteType;
        var mode = clipboard ? "clipboard" : "type"; // 端末から来た文字はログに出さない
        var verdict = InputGate.Decide(op, gate);
        string? reason;
        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(MessageType.TextSend, verdict, out var close);
            if (close)
            {
                return false;
            }
        }
        else
        {
            Trace?.Invoke($"RECV {MessageType.TextSend} allow {op}");
            reason = m.Mode is not ("type" or "clipboard") ? Reasons.NotTypable
                : clipboard ? SetClipboard(m.Text)
                : TypeProblem(m, gate.Settings);
            if (reason is null && !clipboard)
            {
                var slot = _services.Scan?.Slot ?? _ownSlot; // 実行器・読み取り・押している間だけのキーと同じ枠(AppHost が揃える)
                if (slot.TryEnter())
                {
                    var run = TypeAsync(m, slot, send, ct);
                    lock (_lock)
                    {
                        _scriptPresses.RemoveAll(t => t.IsCompleted);
                        _scriptPresses.Add(run);
                    }

                    return true;
                }

                reason = Reasons.Busy;
            }
        }

        _log($"text {mode} {reason ?? "ok"} chars={m.Text.Length.ToString(CultureInfo.InvariantCulture)}");
        await SendResultAsync(send, MessageType.TextResult, new TextResultMsg(m.SendId, reason is null, reason), ct).ConfigureAwait(false);
        return true;
    }

    private static string? TypeProblem(TextSendMsg m, Settings s)
    {
        var keys = m.Text.Count(c => c is '\n' or '\t');
        return m.Text.Length == 0 ? Reasons.NotTypable
            : m.Text.Length > TextAction.MaxLength ? Reasons.TooLong
            // 改行とタブのほか、制御文字と行・段落の区切り(U+2028・U+2029)も、Enter を許していない間は全体を断る(アプリによっては改行として効く)
            : (keys > 0 || m.Enter || m.Text.Any(c => char.IsControl(c) || c is (char)0x2028 or (char)0x2029)) && !s.AllowRemoteEnter ? Reasons.Disabled
            : keys > TextAction.MaxKeys ? Reasons.TooLong
            : null;
    }

    private string? SetClipboard(string text) =>
        text.Length == 0 ? Reasons.NotTypable
        : text.Length > TypePlanner.MaxClipboardLength ? Reasons.TooLong
        : _services.Clipboard is not { } clip ? Reasons.Disabled
        : clip.SetText(text) ? null : Reasons.WriteFailed;

    private static readonly IReadOnlyList<InputEvent> EnterPress = [new(InputKind.Key, 0x0D, true), new(InputKind.Key, 0x0D, false)];

    // 枠は呼ぶ側が取った。打ち終わったら(断っても)離す
    private async Task TypeAsync(TextSendMsg m, TypingSlot slot, FrameSender send, CancellationToken ct)
    {
        string? reason = null;
        try
        {
            try
            {
                var steps = TypePlanner.PlanText(m.Text).ToList();
                if (m.Enter)
                {
                    steps.Add(EnterPress);
                }

                var interval = TimeSpan.FromMilliseconds(Settings.ScanKeyIntervalMs);
                for (var i = 0; i < steps.Count; i++)
                {
                    if (i > 0 && interval > TimeSpan.Zero)
                    {
                        await Task.Delay(interval, ct).ConfigureAwait(false);
                    }

                    // 1 文字ごとに門番を見直す(非常停止・パッドのオフ・allowKeyActions・入力を送らないアプリ)。Enter と Tab は allowRemoteEnter も
                    ct.ThrowIfCancellationRequested();
                    var s = Settings;
                    var verdict = InputGate.Decide(Operation.RemoteType, new GateState(true, s, _foregroundExe()));
                    reason = verdict != GateVerdict.Allow ? InputGate.ToReason(verdict)
                        : steps[i] is [{ Kind: InputKind.Key }, ..] && !s.AllowRemoteEnter ? Reasons.Disabled
                        : null;
                    if (reason is not null)
                    {
                        break;
                    }

                    Keys.Send(steps[i]);
                }
            }
            finally
            {
                slot.Exit();
            }

            _log($"text type {reason ?? "ok"} chars={m.Text.Length.ToString(CultureInfo.InvariantCulture)}");
            await SendResultAsync(send, MessageType.TextResult, new TextResultMsg(m.SendId, reason is null, reason), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
    }

    /// <summary>PC のクリップボードの文を求められた(0x88)。門番は RemoteClipboardGet(allowClipboardRead)。4096 文字で切る。読めなければ not_found。</summary>
    private async Task<bool> ClipboardGetAsync(ClipboardGetMsg m, GateState gate, FrameSender send, CancellationToken ct)
    {
        ClipboardTextMsg result;
        var verdict = InputGate.Decide(Operation.RemoteClipboardGet, gate);
        if (verdict != GateVerdict.Allow)
        {
            var reason = Rejected(MessageType.ClipboardGet, verdict, out var close);
            if (close)
            {
                return false;
            }

            result = new(m.RequestId, false, Reason: reason);
        }
        else
        {
            Trace?.Invoke($"RECV {MessageType.ClipboardGet} allow");
            var text = _services.Clipboard?.GetText();
            result = _services.Clipboard is null ? new(m.RequestId, false, Reason: Reasons.Disabled)
                : text is null ? new(m.RequestId, false, Reason: Reasons.NotFound)
                : new(m.RequestId, true, CutText(text, TypePlanner.MaxClipboardLength));
        }

        _log($"clipboard read {(result.Ok ? "ok" : result.Reason)} chars={(result.Text?.Length ?? 0).ToString(CultureInfo.InvariantCulture)}");
        await SendResultAsync(send, MessageType.ClipboardText, result, ct).ConfigureAwait(false);
        return true;
    }

    // サロゲートの組の間では切らない
    private static string CutText(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    private async Task<bool> MixerAsync(MixerSetMsg set, GateState gate, FrameSender send, CancellationToken ct)
    {
        var verdict = InputGate.Decide(Operation.MixerSet, gate);
        if (verdict == GateVerdict.Allow)
        {
            Trace?.Invoke($"RECV {MessageType.MixerSet} allow");
            ((IAudioSessions?)_services.Mixer ?? _audio).Apply(set);
            return true;
        }

        // MixerSet は結果のメッセージを持たないので Reject で返す(§9.3)
        var reason = Rejected(MessageType.MixerSet, verdict, out var close);
        if (!close && Due(MessageType.MixerSet, reason!))
        {
            await SendResultAsync(send, MessageType.Reject, new RejectMsg((int)MessageType.MixerSet, reason!), ct).ConfigureAwait(false);
        }

        return !close;
    }

    /// <summary>プリセットを当てる(0x62、2026-12-05)。知らない ID は not_found。</summary>
    private static Func<MixerService, Task<string?>> PresetRun(MixerPresetMsg m, Settings s) =>
        mixer => Task.FromResult(s.MixerPresets.FirstOrDefault(p => p.Id == m.Id) is { } preset ? mixer.ApplyPreset(preset) : Reasons.NotFound);

    /// <summary>今の音量を保存する(0x64、2026-12-07)。名前はログにも Trace にも出さない。</summary>
    private static Func<MixerService, Task<string?>> SaveRun(MixerPresetSaveMsg m) => mixer => mixer.SaveNewAsync(m.Name);

    /// <summary>
    /// ミキサーのプリセットの操作(当てる 0x62・戻す 0x63・保存 0x64): 門番は MixerSet と同じ。結果のメッセージは無く、断った・失敗した時だけ Reject(forType は来た番号)。
    /// ミキサーが無ければ not_found。
    /// </summary>
    private async Task<bool> MixerOpAsync(MessageType type, Func<MixerService, Task<string?>> run, GateState gate, FrameSender send, CancellationToken ct)
    {
        string? reason;
        var verdict = InputGate.Decide(Operation.MixerSet, gate);
        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(type, verdict, out var close);
            if (close)
            {
                return false;
            }
        }
        else
        {
            reason = _services.Mixer is { } mixer ? await run(mixer).ConfigureAwait(false) : Reasons.NotFound;
        }

        Trace?.Invoke($"RECV {type} {reason ?? "allow"}");
        if (reason is not null && Due(type, reason))
        {
            await SendResultAsync(send, MessageType.Reject, new RejectMsg((int)type, reason), ct).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<bool> ScanAsync(ScanTextMsg scan, GateState gate, FrameSender send, CancellationToken ct)
    {
        var op = gate.Settings.ScanMode == "clipboard" ? Operation.ScanClipboard : Operation.ScanType;
        var verdict = InputGate.Decide(op, gate);
        if (verdict == GateVerdict.Allow)
        {
            Trace?.Invoke($"RECV {MessageType.ScanText} allow {op}");
            // 部品が無ければ(Attach の前)何もせず disabled。打つ間は受け取りを待たせる(打ち込みが重ならない。最長 256 文字 × 50 ms)
            var result = _services.Scan is { } scanner
                ? await scanner.HandleAsync(scan, ct).ConfigureAwait(false)
                : new ScanResultMsg(scan.ScanId, false, Reasons.Disabled);
            await SendResultAsync(send, MessageType.ScanResult, result, ct).ConfigureAwait(false);
            return true;
        }

        var reason = Rejected(MessageType.ScanText, verdict, out var close);
        if (close)
        {
            return false;
        }

        await SendResultAsync(send, MessageType.ScanResult, new ScanResultMsg(scan.ScanId, false, reason), ct).ConfigureAwait(false);
        return true;
    }

    /// <param name="msg">PhotoBeginMsg・PhotoEndMsg、PhotoChunk はバイナリの ReadOnlyMemory&lt;byte&gt;(かたまりごとには返さない)。</param>
    private async Task<bool> PhotoAsync(MessageType type, object msg, GateState gate, FrameSender send, CancellationToken ct)
    {
        var photoId = msg switch
        {
            PhotoBeginMsg b => b.PhotoId,
            PhotoEndMsg e => e.PhotoId,
            _ => (uint?)null,
        };
        var verdict = InputGate.Decide(Operation.Photo, gate);
        PhotoResultMsg? result;
        if (verdict == GateVerdict.Allow)
        {
            Trace?.Invoke($"RECV {type} allow");
            result = (_services.Photo, msg) switch
            {
                (null, _) => photoId is { } id ? new PhotoResultMsg(id, false, Reasons.Disabled) : null, // 部品が無ければ(Attach の前)何もしない
                ({ } p, PhotoBeginMsg b) => p.Begin(b),
                ({ } p, PhotoEndMsg e) => p.End(e),
                ({ } p, ReadOnlyMemory<byte> chunk) => ChunkTo(p, chunk),
                _ => null,
            };
        }
        else
        {
            var reason = Rejected(type, verdict, out var close);
            if (close)
            {
                return false;
            }

            _services.Photo?.Abort(); // 止めた後の残りのかたまりで壊れた写真を作らない
            result = photoId is { } id ? new PhotoResultMsg(id, false, reason) : null;
        }

        if (result is not null)
        {
            await SendResultAsync(send, MessageType.PhotoResult, result, ct).ConfigureAwait(false);
        }

        return true;
    }

    private static PhotoResultMsg? ChunkTo(PhotoReceiver photo, ReadOnlyMemory<byte> chunk)
    {
        photo.Chunk(chunk.Span);
        return null;
    }

    private async Task<bool> PadAsync(ReadOnlyMemory<byte> payload, GateState gate, FrameSender send, CancellationToken ct)
    {
        var verdict = InputGate.Decide(Operation.Pad, gate);
        if (verdict == GateVerdict.Allow)
        {
            if (PadEvent.Parse(payload.Span) is not { } e)
            {
                _log("形の合わない PadInput を捨てた"); // §9.3
                return Drop(MessageType.PadInput, "malformed");
            }

            Trace?.Invoke($"RECV {MessageType.PadInput} allow");
            // 部品が無ければ(Attach の前)通ったことだけを出す。表に無いテンキーの名前は unknown_key(1 秒に 1 回まで)
            if (_services.Pad?.Handle(e) is { } padReason)
            {
                Trace?.Invoke($"RECV {MessageType.PadInput} reject {padReason}");
                if (Due(MessageType.PadResult, padReason))
                {
                    await SendResultAsync(send, MessageType.PadResult, new PadResultMsg(false, padReason), ct).ConfigureAwait(false);
                }
            }

            return true;
        }

        var reason = Rejected(MessageType.PadInput, verdict, out var close);
        if (!close && Due(MessageType.PadResult, reason!))
        {
            await SendResultAsync(send, MessageType.PadResult, new PadResultMsg(false, reason!), ct).ConfigureAwait(false);
        }

        return !close;
    }

    /// <summary>同じ種類・同じ理由を 1 秒に 1 回までにする。</summary>
    private bool Due(MessageType kind, string reason)
    {
        var now = _clock.NowUs;
        lock (_lock)
        {
            if (_lastSent.TryGetValue((kind, reason), out var last) && now - last < ThrottleUs)
            {
                return false;
            }

            _lastSent[(kind, reason)] = now;
            return true;
        }
    }

    private async Task SendResultAsync<T>(FrameSender send, MessageType type, T msg, CancellationToken ct)
    {
        await send(type, MessageJson.Serialize(msg), ct).ConfigureAwait(false);
        Trace?.Invoke(msg switch
        {
            ButtonResultMsg b => $"SENT {type} ok={Bool(b.Ok)}{ReasonPart(b.Reason)}",
            ScanResultMsg s => $"SENT {type} ok={Bool(s.Ok)}{ReasonPart(s.Reason)}",
            PhotoResultMsg p => $"SENT {type} ok={Bool(p.Ok)}{ReasonPart(p.Reason)}",
            PadResultMsg p => $"SENT {type} ok={Bool(p.Ok)}{ReasonPart(p.Reason)}",
            TextResultMsg t => $"SENT {type} ok={Bool(t.Ok)}{ReasonPart(t.Reason)}",
            ClipboardTextMsg c => $"SENT {type} ok={Bool(c.Ok)}{ReasonPart(c.Reason)}", // 文は出さない
            RejectMsg r => $"SENT {type} forType=0x{r.ForType.ToString("X2", CultureInfo.InvariantCulture)}{ReasonPart(r.Reason)}",
            _ => $"SENT {type}",
        });
    }

    private static string ReasonPart(string? reason) => reason is null ? "" : " reason=" + reason;

    private static string Bool(bool b) => b ? "true" : "false";
}
