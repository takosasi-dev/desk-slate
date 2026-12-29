// 今の設定を持ち、非常停止と機能のオンとオフを切り替えて保存し、つないでいる端末へ Features・Notice(panic)・PanelLayout・AutoScreen・ShowPage・ShowTab・ButtonLive を送る(FR-2・FR-4・FR-5・FR-11)。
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

    /// <summary>位置を移すのをアプリが受けてから、実物の位置を送り直すまで。</summary>
    private const long SongSettleUs = 2_500_000;

    private const long ThrottleUs = 1_000_000; // Reject と PadResult は同じ理由を 1 秒に 1 回まで(§9.3)

    private readonly SettingsStore _store;
    private readonly IActionRunner _actions;
    private readonly IAudioSessions _audio;
    private readonly IClock _clock;
    private readonly Action<string> _log;
    private readonly Func<string?> _foregroundExe;
    private readonly Lock _lock = new();
    private readonly Dictionary<(MessageType, string), long> _lastSent = [];
    private long _songAgainUs; // この時刻を過ぎたら、曲の知らせを 1 回送り直す(0 = なし)
    private readonly List<Task> _scriptPresses = [];
    private readonly HashSet<(string Id, bool Long)> _pressing = []; // 実行の途中のボタン(トグルと開く。2 回目は busy。普段の動作と長く押した時の動作は別に数える)
    private volatile bool _mixerWatch; // 端末がミキサーを出している(MixerWatch。接続のたびに偽から)
    private uint? _notedPhoto; // 最近の操作に入れた写真(1 枚を 1 回だけ。接続のたびに無しから)
    private readonly TypingSlot _ownSlot = new(); // 読み取りの部品(と同じ枠を持つ実行器)が無い時の打ち込みの枠
    private readonly Lock _saveLock = new();
    private readonly AutoScreens _screens = new(); // _lock の中で使う
    private Settings _settings;
    private Tablet? _session;
    private Task _scans = Task.CompletedTask; // バーコードの打ち込みの列(受け取りの順に 1 つずつ)
    private Task _saveRetry = Task.CompletedTask;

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
        Recent = new RecentOps(clock);
    }

    /// <summary>
    /// つないでいる端末 1 本と、そこへ最後に送った物。機能と並びは、1 つずつ順番に「今の設定が、最後に送った物と違えば送る」。
    /// 変えた時の設定をそのまま送ると、絵を送っている間に次の直しが追い越し、端末に古い方が残る。機能は、絵を待たずに届くよう別の順番にする。
    /// </summary>
    private sealed class Tablet(FrameSender send, CancellationToken ct, string device)
    {
        public FrameSender Send { get; } = send;

        public CancellationToken Ct { get; } = ct;

        public string Device { get; } = device;

        public SemaphoreSlim FeaturesTurn { get; } = new(1, 1);

        public FeaturesMsg? Features { get; set; }

        public SemaphoreSlim LayoutTurn { get; } = new(1, 1);

        /// <summary>頼まれている並びの見直し(0 = 無し、1 = 違えば送る、2 = 同じでも送る)。</summary>
        public int LayoutAsked;

        public byte[]? Layout { get; set; }

        /// <summary>送った絵(ボタンとミキサーの行)の印。</summary>
        public HashSet<string> Arts { get; } = new(StringComparer.Ordinal);

        /// <summary>つないだ直後の DashLayout を送り終えた(機能がオフなら、送る物が無いと分かった)。</summary>
        public volatile bool DashTold;

        /// <summary>つないだ直後の画面の切り替えを、送る列に入れた(前面のアプリがまだ分からなければ、待たない事にした)。知らせは、この後に送る。</summary>
        public TaskCompletionSource Greeted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>画面の切り替え(AutoScreen と ShowPage)の列の最後。_lock の中で読み書きする。</summary>
        public Task Screens { get; set; } = Task.CompletedTask;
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

    /// <summary>端末から来た操作の結果(PC の画面の「最近の操作」。メモリの中だけ)。結果を送る前に入れる(送る途中で端末が切れても残す)。</summary>
    public RecentOps Recent { get; }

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

    /// <summary>今の設定をファイルに書けていない(画面の知らせ用)。SaveRetry ごとに書き直し、書けたら偽に戻って Changed を出す。</summary>
    public bool SaveFailed { get; private set; }

    internal TimeSpan SaveRetry { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>今の設定を書く。続けて変わった時に古い値で上書きしないよう、錠の中で今の値を読む。</summary>
    private void SaveLatest()
    {
        lock (_saveLock)
        {
            try
            {
                _store.Save(Settings);
                if (SaveFailed)
                {
                    _log("設定を保存できた");
                }

                SaveFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!SaveFailed)
                {
                    _log($"設定を保存できない: {ex.GetType().Name}"); // 今の値は覚えたまま続ける
                }

                SaveFailed = true;
                if (_saveRetry.IsCompleted)
                {
                    _saveRetry = RetrySaveAsync();
                }
            }
        }
    }

    /// <summary>まだ書けていなければ、待たずにもう 1 回書く(終了の時)。</summary>
    public void SaveIfFailed()
    {
        if (SaveFailed)
        {
            SaveLatest();
        }
    }

    private async Task RetrySaveAsync()
    {
        while (true)
        {
            await Task.Delay(SaveRetry).ConfigureAwait(false);
            SaveIfFailed();
            if (!SaveFailed)
            {
                Changed?.Invoke();
                return;
            }
        }
    }

    /// <summary>
    /// Phase 3〜5 の部品を差し込む(作る順の都合で ctor の後。部品は hub.Keys を要る)。セッションを始める前に 1 回呼ぶ。
    /// null の部品の機能は Phase 1 のまま(読み取りと写真は通っても disabled、音量は ctor の audio、パッドは何もしない)。
    /// </summary>
    public void Attach(DeskServices services)
    {
        _services = services;
        if (services.Sounds is { } sounds)
        {
            sounds.Changed += WakeLive;
        }

        if (services.Obs is { } obs)
        {
            obs.Changed += WakeLive; // 切れた時も、前の状態を次の 1 秒まで出し続けない
        }

        if (services.Timers is { } timers)
        {
            timers.Changed += WakeLive;
            timers.Finished += id => _ = TimerDoneAsync(id);
            timers.RingOver += id => services.Sounds?.Stop(id); // 音も、長くて点滅の間だけ(後から止めようと押すと、新しく始まってしまう)
        }
    }

    private DeskServices _services = new();

    /// <summary>カウンターのボタンに足して保存する(add が null なら 0 に戻す)。PanelRunner.Extras.Count に渡す。</summary>
    public Task CountAsync(string buttonId, int? add) => UpdateAsync(s => TimerAction.Count(s, buttonId, add));

    /// <summary>タイマーの時間になった: 決めてある音を鳴らし(門番は、音を鳴らすボタンと同じ)、端末へ知らせる。ボタンの動作は何も実行しない(INV-17)。</summary>
    private Task TimerDoneAsync(string buttonId)
    {
        var s = Settings;
        if (s.Panel.Find(buttonId)?.Button.Action is not TimerAction t)
        {
            return Task.CompletedTask;
        }

        if (t.Sound is { } path && _services is { Sounds: { } sounds, Timers: { } timers })
        {
            // ファイルを開く間、見回りを止めない。鳴らす前に、もう押して止めていないかも見る
            _ = Task.Run(() => sounds.Press(buttonId, new SoundAction { Path = path, Mode = "restart" }, () =>
                InputGate.ToReason(InputGate.Decide(Operation.ButtonSound, new GateState(true, Settings, _foregroundExe()))) ?? (timers.Ringing.Contains(buttonId) ? null : Reasons.Timeout)));
        }

        return s.Features.Panel ? SendNowAsync(MessageType.TimerDone, new TimerDoneMsg(buttonId), "SENT TimerDone") : Task.CompletedTask;
    }

    /// <summary>パッドの押したままを見る間隔(FR-26 の 1 秒より十分短く)。</summary>
    public static readonly TimeSpan PadTickInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// 前面のアプリが変わった(IForegroundWatcher.Changed から呼ぶ)。決まりに当たれば端末の画面を替え、離れたら戻す(AutoScreens。FR-11・AC-14)。
    /// exe が不明(null)の時は、画面はそのまま(D-17)。
    /// </summary>
    public async Task ForegroundChangedAsync(string? exe)
    {
        // 入力を送らないアプリ(か不明)が前に来たら、押したままのキーとボタンをすぐ離す(INV-10。パッドの 1 秒の見張りを待たない)
        if (exe is null || Settings.BlockedApps.Contains(exe, StringComparer.OrdinalIgnoreCase))
        {
            _services.Hold?.Recheck(exe); // 先に離す(押したままの覚えも消す)。残りは ReleaseAll。押している間だけ切っているマイクは、入力ではないのでそのまま
            Keys.ReleaseAll();
        }

        if (exe is not null)
        {
            await SwitchScreenAsync((s, device) => _screens.Front(s, exe, device, _clock.NowUs)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 端末の画面を替える・戻す。前面の知らせと見回りは別のスレッドから来るので、_lock の中で決めて、決めた順に 1 つずつ送る。
    /// 端末がつながっていなければ決めない(覚えだけを進めると、端末が覚えている物とずれる)。今の画面は、つないだ直後に送る。
    /// </summary>
    private Task SwitchScreenAsync(Func<Settings, string, ScreenMove> decide)
    {
        lock (_lock)
        {
            if (_session is not { } live)
            {
                return Task.CompletedTask;
            }

            var move = decide(_settings, live.Device);
            return move.Nothing ? Task.CompletedTask : live.Screens = SendScreenAsync(live, move, live.Screens);
        }
    }

    private async Task SendScreenAsync(Tablet to, ScreenMove move, Task before)
    {
        // _lock の中から呼ばれるので、前の分がもう済んでいても、続きは必ず外で動かす
        await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            if (move.Restore)
            {
                await Say(MessageType.AutoScreen, new AutoScreenMsg(Restore: true), " restore=true").ConfigureAwait(false);
            }

            if ((move.Back.Dash ?? move.Stay.Dash) is { } dash)
            {
                bool? back = move.Back.Dash is null ? null : true;
                await Say(MessageType.AutoScreen, new AutoScreenMsg(dash, back), back is null ? "" : " back=true").ConfigureAwait(false);
            }

            if ((move.Back.Page ?? move.Stay.Page) is { } page)
            {
                bool? back = move.Back.Page is null ? null : true;
                await Say(MessageType.ShowPage, new ShowPageMsg(page, Back: back), back is null ? "" : " back=true").ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた。戻す決まりの分は、つなぎ直した時に送り直す
        }

        async Task Say<T>(MessageType type, T msg, string how)
        {
            await to.Send(type, MessageJson.Serialize(msg), to.Ct).ConfigureAwait(false);
            Trace?.Invoke($"SENT {type}{how}");
        }
    }

    /// <summary>
    /// 設定を変えて保存する。非常停止を入れたら、押したままの物を先に離す(INV-10)。
    /// つないでいる端末には、変わった分だけ(機能と許可と非常停止・並び)を知らせる。
    /// </summary>
    public async Task UpdateAsync(Func<Settings, Settings> change)
    {
        Settings before, after;
        Tablet? session;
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

        // タイマーを先に忘れる(音より後だと、消えたタイマーの終わりの音が、すれ違って鳴り出す)
        _services.Timers?.Keep(after.Panel);

        // 鳴っている音は、非常停止と機能「パネル」のオフで止める(ほかの変更では、消えたボタンの分だけ)
        if (after.Panic || !after.Features.Panel)
        {
            _services.Sounds?.StopAll();
        }
        else
        {
            _services.Sounds?.Keep(after.Panel);
        }

        WakeLive();

        if (after.Panic != before.Panic)
        {
            _log($"非常停止を{(after.Panic ? "入れた" : "解いた")}");
            Recent.Add(after.Panic ? RecentKinds.PanicOn : RecentKinds.PanicOff);
        }

        SaveLatest();
        Changed?.Invoke();
        if (session is not { } live)
        {
            return;
        }

        try
        {
            await TellFeaturesAsync(live).ConfigureAwait(false);
            await TellLayoutAsync(live).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた。次の接続の最初に Features を送る
        }
    }

    /// <summary>認証の済んだ 1 本のセッション: 最初に Features を送り、受けた枠を振り分ける。戻ったら接続を閉じてよい。</summary>
    /// <param name="device">端末の ID。前につないだ端末と同じかを見るだけ(画面を戻す決まりの覚えは、端末ごとに違う)。</param>
    public async Task RunSessionAsync(FrameSender send, ChannelReader<Frame> incoming, CancellationToken ct, string device = "")
    {
        var live = new Tablet(send, ct, device);
        lock (_lock)
        {
            _session = live;
            _lastSent.Clear();
        }

        _mixerWatch = false;
        _notedPhoto = null;
        var services = _services;
        _scans = Task.CompletedTask;
        using var loops = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task[] background = [];
        try
        {
            await TellFeaturesAsync(live).ConfigureAwait(false);
            await TellLayoutAsync(live).ConfigureAwait(false);
            foreach (var id in Settings.Features.Panel ? services.Timers?.Ringing ?? [] : [])
            {
                await send(MessageType.TimerDone, MessageJson.Serialize(new TimerDoneMsg(id)), ct).ConfigureAwait(false); // つないでいない間に時間になって、まだ点滅している物
            }

            background =
            [
                services.Mixer is { } mixer ? MixerLoopAsync(mixer, live, loops.Token) : Task.CompletedTask,
                HoldLoopAsync(services, live, loops.Token),
                services.Dashboard is { } dash ? DashLoopAsync(dash, live, loops.Token) : Task.CompletedTask,
                LiveLoopAsync(send, loops.Token),
                services.NowPlaying is { } media ? NowPlayingLoopAsync(media, send, loops.Token) : Task.CompletedTask,
            ];
            await foreach (var f in incoming.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!await HandleAsync(f, live).ConfigureAwait(false))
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
                _screens.Ended(_clock.NowUs);
            }

            // 先に離す(INV-10)。下の見回りの終わりを待つ間は、音のデバイスなどが返らないと長くなる
            services.Pad?.Release(); // 押したままのボタン
            services.Hold?.Reset(); // 押している間だけの動作
            services.Sounds?.StopAll(); // 止めるボタンが手元に無くなる
            await loops.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(background).ConfigureAwait(false);
            services.Photo?.Abort(); // §10: 途中の .part を残さない
            await WaitScriptsAsync(ct).ConfigureAwait(false);
            services.Sounds?.StopAll(); // 切れる直前に押されて、今鳴り始めた物(ct を取り消して切れた時は、実行器が鳴らさない)
        }
    }

    /// <summary>
    /// つないだ直後に 1 回と、mixerPollMs ごとに読み直して変わったときに MixerState を送る(FR-14)。
    /// 機能「ミキサー」がオフの間は読まず送らない。オンに戻ったら、変わっていなくても 1 回送る。
    /// 端末がミキサーを出している間(MixerWatch)は、待つ間に約 80 ms ごとに音の高さを読み、変わった時だけ MixerLevels を送る(並びは最後に送った MixerState の行)。
    /// </summary>
    private async Task MixerLoopAsync(MixerService mixer, Tablet live, CancellationToken ct)
    {
        const int LevelMs = 80;
        var send = live.Send;

        // 送った物と比べる(Refresh の戻り値は、画面など別の呼び手が先に読み直すと偽になるので使わない)
        byte[]? last = null;
        byte[]? levels = null;
        IReadOnlyList<MixerRow> rows = [];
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
                        rows = state.Rows;
                        await SendArtsAsync(live, rows.Where(r => r.Art is not null).Select(r => (r.Art!, mixer.ArtPng(r.Art!)!)), ct).ConfigureAwait(false);
                        await send(MessageType.MixerState, json, ct).ConfigureAwait(false);
                        Trace?.Invoke($"SENT MixerState rows={state.Rows.Count.ToString(CultureInfo.InvariantCulture)} noDevice={Bool(state.NoDevice)}");
                        levels = levels is null ? null : []; // 行の並びが変わったかもしれないので、同じ高さでも送り直す
                    }
                }

                for (var left = s.MixerPollMs; left > 0;)
                {
                    var watching = _mixerWatch && last is not null;
                    if (watching)
                    {
                        var now = MixerService.EncodeLevels(rows, mixer.ReadPeaks());
                        if (levels is null || !levels.AsSpan().SequenceEqual(now))
                        {
                            await send(MessageType.MixerLevels, now, ct).ConfigureAwait(false);
                            if (levels is null)
                            {
                                Trace?.Invoke($"SENT MixerLevels rows={rows.Count.ToString(CultureInfo.InvariantCulture)}"); // 始めた時だけ(毎秒 12 行で埋めない)
                            }

                            levels = now;
                        }
                    }
                    else if (levels is not null)
                    {
                        levels = null;
                        mixer.CloseMeter();
                    }

                    var step = watching ? Math.Min(left, LevelMs) : left;
                    left -= step;
                    await Task.Delay(step, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
        finally
        {
            mixer.CloseMeter();
        }
    }

    /// <summary>
    /// 機能「ダッシュボード」がオンの間: つないだ直後と並びが変わった時に DashLayout、1 秒ごとに DashData(全量。D-18)、Alert で DashAlert を送る。
    /// 並びを送った直後に警報の帯が出ていれば DashAlert も送る(§10)。オフの間は何も送らず、オンに戻ったら並びから送り直す。
    /// 端末は、後に届いた方の画面を出す。DashAlert は、先に決めた画面の切り替え(つないだ直後の分も)を送り終えてから送る(追い越すと、開いた知らせのページがすぐ替わる)。
    /// </summary>
    private async Task DashLoopAsync(DashboardService dash, Tablet live, CancellationToken ct)
    {
        var send = live.Send;
        byte[]? layout = null;
        string? traced = null;

        var alerts = Task.CompletedTask; // 知らせの列の最後。つないだ直後に待たせている分も、起きた順に送る

        void Alert(DashAlertMsg a)
        {
            lock (_lock)
            {
                alerts = SendAlertAsync(a, alerts);
            }
        }

        async Task SendAlertAsync(DashAlertMsg a, Task before)
        {
            await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                await live.Greeted.Task.WaitAsync(ct).ConfigureAwait(false);
                Task screens;
                lock (_lock)
                {
                    screens = live.Screens;
                }

                await screens.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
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
                Alert(a);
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
                            Alert(banner); // 送るのは待たない。待つと、この先の DashTold が立たず、画面の切り替えも始まらない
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

                live.DashTold = true;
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

    // パッドの左右と、押している間だけのキーの 1 秒の見張り。端末の画面を戻す待ちと、つないだ直後に今の画面へ替えるのも、ここで見る。
    // 画面の切り替えは、送り終わるのを待たない(遅い線で、押したままを離す見張りを止めない)
    private async Task HoldLoopAsync(DeskServices services, Tablet live, CancellationToken ct)
    {
        var greeted = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(PadTickInterval, ct).ConfigureAwait(false);
                services.Pad?.Tick();
                services.Hold?.Tick();
                if (greeted)
                {
                    _ = SwitchScreenAsync((_, device) => _screens.Tick(device, _clock.NowUs));
                }
                else if (live.Layout is not null && (live.DashTold || services.Dashboard is null)) // 端末は、まだ知らないページへの切り替えを読み飛ばす
                {
                    _ = SwitchScreenAsync((s, device) =>
                    {
                        if (_foregroundExe() is not { } exe)
                        {
                            return default; // 前面のアプリが不明の間は、分かるまで待つ(D-17。次の見回りで見直す)
                        }

                        greeted = true;
                        return _screens.Connected(s, exe, device, _clock.NowUs);
                    });
                    live.Greeted.TrySetResult();
                }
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

    /// <summary>ボタンの絵 1 枚の上限(超えたら絵なし)。</summary>
    public const int MaxButtonArtBytes = 64 * 1024;

    /// <summary>
    /// 端末へ送る並びと、その中の絵(印 → PNG)。記号が exe で動作が開く・app のボタンは IIconSource の PNG、自分の画像(img:)はしまってある PNG の、SHA-256 の先頭 16 桁を Art(状態が真の間の物は OnArt)に入れる。
    /// 取れない・64 KiB を超える絵は絵なし(記号もなし)。exe の場所は端末へ送らない。
    /// </summary>
    private (PanelLayoutMsg Layout, List<(string Mark, byte[] Png)> Arts) LayoutOf(Settings s)
    {
        var layout = s.Panel.ToLayout();
        var arts = new List<(string Mark, byte[] Png)>();
        string? Art(string? icon, ButtonAction action)
        {
            var png = icon == PanelLimits.ExeIcon ? action is OpenAction { Kind: "app" } open ? _services.Icons?.PngFor(open.Target) : null
                : PanelLimits.PictureOf(icon) is { } picture ? _services.Pictures?.Invoke(picture) : null;
            if (png is not { Length: > 0 and <= MaxButtonArtBytes })
            {
                return null;
            }

            var mark = PictureStore.MarkOf(png);
            if (!arts.Exists(a => a.Mark == mark))
            {
                arts.Add((mark, png));
            }

            return mark;
        }

        PanelButton WithArt(PanelButton b, PanelButtonDef def)
        {
            var (icon, on) = Panel.IconsOf(def);
            return b with { Art = Art(icon, def.Action), OnArt = Art(on, def.Action) };
        }

        var pages = layout.Pages.Zip(s.Panel.Shown(), (p, def) => p with { Buttons = p.Buttons.Zip(def.Buttons, WithArt).ToList() }).ToList();
        return (new PanelLayoutMsg(pages), arts);
    }

    /// <summary>
    /// 今の並びが最後に送った物と違えば(again なら同じでも)、まだ送っていない絵を ButtonArt([印 8 バイト][PNG])で送ってから、PanelLayout を送る。
    /// 比べるのは端末へ送る形の JSON なので、動作だけの変更では送らない。絵の印も入っているので、アイコンの中身だけが変わった時も、次に設定を変えた時に送る。
    /// ほかの誰かが送っている最中なら、頼むだけで戻る(送っている側が、続けて今の設定で見直す)。遅い線で絵を送る間、設定を変えた側(LAN を切るなど)と端末の次の操作を待たせない。
    /// </summary>
    // ponytail: 端末は絵を 128 枚まで覚える。129 種類目からは古い絵を送り直さない(並びの絵の数を 128 までにするなら PanelRules で)
    private async Task TellLayoutAsync(Tablet to, bool again = false)
    {
        if (again)
        {
            Interlocked.Exchange(ref to.LayoutAsked, 2);
        }
        else
        {
            Interlocked.CompareExchange(ref to.LayoutAsked, 1, 0);
        }

        // 番を放してから見直すので、放す直前に頼まれた分も、どちらかが必ず送る
        while (Volatile.Read(ref to.LayoutAsked) != 0 && await to.LayoutTurn.WaitAsync(0).ConfigureAwait(false))
        {
            try
            {
                var force = Interlocked.Exchange(ref to.LayoutAsked, 0) == 2; // 設定を読む前に下ろす
                var (layout, arts) = LayoutOf(Settings);
                var json = MessageJson.Serialize(layout);
                if (!force && to.Layout is { } last && json.AsSpan().SequenceEqual(last))
                {
                    continue;
                }

                await SendArtsAsync(to, arts, to.Ct).ConfigureAwait(false);
                await to.Send(MessageType.PanelLayout, json, to.Ct).ConfigureAwait(false);
                to.Layout = json;
                Trace?.Invoke($"SENT PanelLayout pages={layout.Pages.Count.ToString(CultureInfo.InvariantCulture)} buttons={layout.Pages.Sum(p => p.Buttons.Count).ToString(CultureInfo.InvariantCulture)}");
            }
            finally
            {
                to.LayoutTurn.Release();
            }
        }
    }

    // ボタンとミキサーの行で同じ覚えを使う(同じアプリの絵を 2 回送らない)
    private async Task SendArtsAsync(Tablet to, IEnumerable<(string Mark, byte[] Png)> arts, CancellationToken ct)
    {
        foreach (var (mark, png) in arts)
        {
            lock (to.Arts)
            {
                if (!to.Arts.Add(mark))
                {
                    continue;
                }
            }

            var payload = new byte[8 + png.Length];
            Convert.FromHexString(mark).CopyTo(payload, 0);
            png.CopyTo(payload, 8);
            await to.Send(MessageType.ButtonArt, payload, ct).ConfigureAwait(false);
            Trace?.Invoke($"SENT ButtonArt bytes={png.Length.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>機能・許可・非常停止が、最後に送った物と違えば Features を送る。非常停止が変わっていれば Notice(panic) も送る。</summary>
    private async Task TellFeaturesAsync(Tablet to)
    {
        await to.FeaturesTurn.WaitAsync(to.Ct).ConfigureAwait(false);
        try
        {
            var (last, f) = (to.Features, FeaturesOf(Settings));
            if (f == last)
            {
                return;
            }

            await to.Send(MessageType.Features, MessageJson.Serialize(f), to.Ct).ConfigureAwait(false);
            to.Features = f;
            var extra = (f.TypeText == true ? " typeText=true" : "") + (f.TypeEnter == true ? " typeEnter=true" : "") + (f.ClipRead == true ? " clipRead=true" : "");
            Trace?.Invoke($"SENT Features panel={Bool(f.Panel)} mixer={Bool(f.Mixer)} dashboard={Bool(f.Dashboard)} scan={Bool(f.Scan)} pad={Bool(f.Pad)}{extra} panic={Bool(f.Panic)}");
            if (last is not null && last.Panic != f.Panic)
            {
                await to.Send(MessageType.Notice, Messages.ToJson(new NoticeMsg("panic", JsonSerializer.SerializeToElement(f.Panic))), to.Ct).ConfigureAwait(false);
                Trace?.Invoke($"SENT Notice panic={Bool(f.Panic)}");
            }
        }
        finally
        {
            to.FeaturesTurn.Release();
        }
    }

    /// <summary>1 つの枠を扱う。偽を返したら接続を閉じる(認証の前の操作。AC-6)。</summary>
    private async Task<bool> HandleAsync(Frame f, Tablet live)
    {
        var (send, ct) = (live.Send, live.Ct);
        var type = (MessageType)f.Type;
        var gate = new GateState(true, Settings, _foregroundExe());
        try
        {
            return type switch
            {
                MessageType.ButtonPress => await ButtonAsync(MessageJson.Deserialize<ButtonPressMsg>(f.Payload.Span), gate, live).ConfigureAwait(false),
                MessageType.ButtonHold => await HoldAsync(MessageJson.Deserialize<ButtonHoldMsg>(f.Payload.Span), send, ct).ConfigureAwait(false),
                MessageType.DialSet => await DialAsync(MessageJson.Deserialize<DialSetMsg>(f.Payload.Span), gate, live).ConfigureAwait(false),
                MessageType.DialTurn => await TurnAsync(MessageJson.Deserialize<DialTurnMsg>(f.Payload.Span), gate, live).ConfigureAwait(false),
                MessageType.MixerSet => await MixerAsync(MessageJson.Deserialize<MixerSetMsg>(f.Payload.Span), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerPreset => await MixerOpAsync(type, PresetRun(MessageJson.Deserialize<MixerPresetMsg>(f.Payload.Span), gate.Settings), gate, send, ct, PresetName(f, gate.Settings)).ConfigureAwait(false),
                MessageType.MixerUndo => await MixerOpAsync(type, m => Task.FromResult(m.Undo()), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerPresetSave => await MixerOpAsync(type, SaveRun(MessageJson.Deserialize<MixerPresetSaveMsg>(f.Payload.Span)), gate, send, ct).ConfigureAwait(false),
                MessageType.MixerOutput => await MixerOpAsync(type, OutputRun(MessageJson.Deserialize<MixerOutputMsg>(f.Payload.Span)), gate, send, ct, OutputName(f)).ConfigureAwait(false),
                MessageType.MixerWatch => Watch(MessageJson.Deserialize<MixerWatchMsg>(f.Payload.Span)),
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

    private async Task<bool> ButtonAsync(ButtonPressMsg press, GateState gate, Tablet live)
    {
        var (send, ct) = (live.Send, live.Ct);
        // 機能のオフと非常停止を先に見る(「開く」はそれ以外で断られない)。その後でボタンを引き、動作の種類で見直す
        // 非常停止の間も DeskSlate 自身の動作(panic のボタン)だけは引いて通す。知らないボタンは今までどおり panic で返す
        var verdict = InputGate.Decide(Operation.ButtonOpen, gate);
        var longPress = press.Long == true;
        Operation? kind = null;
        if (verdict == GateVerdict.Panic && _actions.KindOf(press.ButtonId, longPress) == Operation.ButtonApp)
        {
            kind = Operation.ButtonApp;
            verdict = InputGate.Decide(Operation.ButtonApp, gate);
        }
        else if (verdict == GateVerdict.Allow)
        {
            kind = _actions.KindOf(press.ButtonId, longPress);
            if (kind is null)
            {
                // 端末のパネルが古い(§10): 断ってから、今の並びを送り直す(AC-13)
                Trace?.Invoke($"RECV {MessageType.ButtonPress} reject {Reasons.UnknownButton}");
                _log($"button unknown {Reasons.UnknownButton}");
                NoteButton(press.ButtonId, longPress, new ButtonResultMsg(press.PressId, false, Reasons.UnknownButton));
                await SendResultAsync(send, MessageType.ButtonResult, new ButtonResultMsg(press.PressId, false, Reasons.UnknownButton), ct).ConfigureAwait(false);
                await TellLayoutAsync(live, again: true).ConfigureAwait(false);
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
                _log($"button {PanelRunner.KindName(kind ?? _actions.KindOf(press.ButtonId, longPress))} {reason}");
                NoteButton(press.ButtonId, longPress, new ButtonResultMsg(press.PressId, false, reason));
                await SendResultAsync(send, MessageType.ButtonResult, new ButtonResultMsg(press.PressId, false, reason), ct).ConfigureAwait(false);
            }

            return !close;
        }

        Trace?.Invoke($"RECV {MessageType.ButtonPress} allow {kind}");
        if (kind is Operation.ButtonScript or Operation.ButtonMulti or Operation.ButtonText or Operation.ButtonToggle or Operation.ButtonOpen or Operation.ButtonSound or Operation.ButtonObs)
        {
            // スクリプト(最長 scriptTimeoutSec)・マルチ(待ちだけで最長 35 秒)・文字・トグル(側がスクリプトのことがある)・開く(応答しない共有フォルダ)・音(ファイルとデバイスを開く間)・OBS(返事を 5 秒まで待つ)は長くかかる。
            // 受け取り(端末の panic のボタン)を止めないよう待たずに進め、実行中の 2 本目は実行器か DeskHub が busy で返す(§10)
            if (kind is Operation.ButtonToggle or Operation.ButtonOpen && !BeginPress(press))
            {
                Trace?.Invoke($"RECV {MessageType.ButtonPress} reject {Reasons.Busy}");
                _log($"button {PanelRunner.KindName(kind)} {Reasons.Busy}");
                NoteButton(press.ButtonId, longPress, new ButtonResultMsg(press.PressId, false, Reasons.Busy));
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
        NoteButton(press.ButtonId, longPress, result);
        await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        return true;
    }

    // 名前は今の並びのラベル(端末から来た ID は、並びに無ければ何も出さない)。Detail は終了コードの数字の時だけ
    private void NoteButton(string buttonId, bool longPress, ButtonResultMsg r)
    {
        var button = Settings.Panel.Find(buttonId)?.Button;
        var action = button?.ActionFor(longPress);
        Recent.Add(RecentKinds.Button + PanelRunner.KindName(action is null or UnknownAction ? null : action.Op), button?.Label, r.Ok ? null : r.Reason,
            r.Reason == Reasons.ExitCode && int.TryParse(r.Detail, CultureInfo.InvariantCulture, out var code) ? code : null);
        WakeLive(); // 押して変わった値と状態(消音・タイマー・カウンター)を、次の 1 秒を待たずに送る
    }

    /// <summary>押している間だけの動作(0x57)。結果を返すのは最初の down=true だけ(送り直しと離すは何も返さない)。部品が無ければ(Attach の前)disabled。</summary>
    private async Task<bool> HoldAsync(ButtonHoldMsg hold, FrameSender send, CancellationToken ct)
    {
        var result = _services.Hold is { } keys ? keys.Handle(hold) : hold.Down ? new ButtonResultMsg(hold.PressId, false, Reasons.Disabled) : null;
        if (result is not null)
        {
            Trace?.Invoke(result.Ok ? $"RECV {MessageType.ButtonHold} allow" : $"RECV {MessageType.ButtonHold} reject {result.Reason}");
            NoteButton(hold.ButtonId, false, result);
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
            NoteButton(press.ButtonId, press.Long == true, result);
            await SendResultAsync(send, MessageType.ButtonResult, result, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた。結果は実行の記録に残っている
        }
        finally
        {
            EndPress(press);
        }
    }

    // 同じトグルの 2 回目は、1 回目の反転を保存するまで busy(同じ側を 2 回実行しない)。同じ「開く」の 2 回目は、1 回目が返るまで busy
    private bool BeginPress(ButtonPressMsg press)
    {
        lock (_lock)
        {
            return _pressing.Add((press.ButtonId, press.Long == true));
        }
    }

    private void EndPress(ButtonPressMsg press)
    {
        lock (_lock)
        {
            _pressing.Remove((press.ButtonId, press.Long == true));
        }
    }

    private async Task RunTogglePressAsync(ButtonPressMsg press, FrameSender send, CancellationToken ct)
    {
        try
        {
            // 実行器と同じ決め方で、実行する側を知る(状態を持つ Live の付いたトグルは実際の状態)
            var wasOn = Settings.Panel.Find(press.ButtonId)?.Button is { } button && PanelRunner.IsOn(button, LiveStateOf);
            var result = await _actions.RunAsync(press, ct).ConfigureAwait(false);
            NoteButton(press.ButtonId, press.Long == true, result);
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
            EndPress(press);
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
        Tablet? session;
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

    private readonly SemaphoreSlim _liveWake = new(0, 1);

    /// <summary>ボタンに出す値を、次の見回りを待たずに見直す。</summary>
    private void WakeLive()
    {
        lock (_liveWake)
        {
            if (_liveWake.CurrentCount == 0)
            {
                _liveWake.Release();
            }
        }
    }

    /// <summary>
    /// 機能「パネル」がオンの間、1 秒ごと(と、ボタンを押した・タイマーの字が変わる時)にボタンに出す値と状態を作り、前に送った物から変わったボタンだけを ButtonLive で送る(つないだ直後とオンに戻した直後は全部)。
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
                var wait = LiveEvery;
                if (!s.Features.Panel)
                {
                    last = null;
                }
                else
                {
                    var now = LiveValues.Snapshot(s, _clock.UtcNow, _services);
                    if (now.Next + LiveMargin is { } next && next < wait)
                    {
                        wait = next;
                    }

                    var values = Diff(now.Values, last?.Values, "");
                    var states = Diff(now.States, last?.States, false);
                    var levels = Diff(now.Levels, last?.Levels, LiveValues.NoLevel);
                    last = now;
                    if (values.Count > 0 || states.Count > 0 || levels.Count > 0)
                    {
                        await send(MessageType.ButtonLive, MessageJson.Serialize(new ButtonLiveMsg(values, states.Count > 0 ? states : null, levels.Count > 0 ? levels : null)), ct).ConfigureAwait(false);
                        // 値と状態は出さない(件数だけ)
                        Trace?.Invoke($"SENT ButtonLive values={values.Count.ToString(CultureInfo.InvariantCulture)}{(states.Count > 0 ? " states=" + states.Count.ToString(CultureInfo.InvariantCulture) : "")}");
                    }
                }

                await _liveWake.WaitAsync(wait, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 切れた
        }
    }

    /// <summary>ボタンに出す値を見回る間隔。テストは長くして、見回りを待たずに届くことを確かめる。</summary>
    internal TimeSpan LiveEvery { get; init; } = LiveInterval;

    // 字の変わる時刻より少し後に見る(時計の刻みより早く起きて、前と同じ字を読んで 1 秒待たないように)
    private static readonly TimeSpan LiveMargin = TimeSpan.FromMilliseconds(20);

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
                    if (Interlocked.Read(ref _songAgainUs) is > 0 and var at && _clock.NowUs >= at)
                    {
                        Interlocked.Exchange(ref _songAgainUs, 0);
                        tracker.Again();
                    }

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

    /// <summary>
    /// 再生の操作(0x5A): 門番は ButtonMedia(メディアのボタンと同じキーを送る)。入力を送らないアプリが前面の時と、位置を移す時(seek)は、キーを送らず再生中のアプリへ直に頼む。
    /// 断った時と知らない操作は Reject(forType 0x5A)で返す(同じ理由は 1 秒に 1 回まで)。
    /// </summary>
    private async Task<bool> MediaCommandAsync(MediaCommandMsg m, GateState gate, FrameSender send, CancellationToken ct)
    {
        string reason;
        var verdict = InputGate.Decide(Operation.ButtonMedia, gate);
        var seek = m is { Command: "seek", PositionMs: >= 0 };
        var known = seek || m.Command is "playPause" or "next" or "prev";
        if (known && (verdict == GateVerdict.BlockedApp || (seek && verdict == GateVerdict.Allow)) && _services.NowPlaying is { } media)
        {
            Trace?.Invoke($"RECV {MessageType.MediaCommand} ask {m.Command}");
            var run = AskPlayerAsync(media, m, send, ct); // アプリの返事を待つ間、受け取りを止めない(端末の非常停止のボタンを待たせない)
            lock (_lock)
            {
                _scriptPresses.RemoveAll(t => t.IsCompleted);
                _scriptPresses.Add(run);
            }

            return true;
        }

        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(MessageType.MediaCommand, verdict, out var close)!;
            if (close)
            {
                return false;
            }
        }
        else if (known && !seek)
        {
            Trace?.Invoke($"RECV {MessageType.MediaCommand} allow {m.Command}");
            Keys.Send(KeyPlanner.Media(new MediaAction { Command = m.Command }));
            _log($"media {m.Command} ok");
            Recent.Add(RecentKinds.Media);
            return true;
        }
        else
        {
            reason = Reasons.UnknownKey;
            Trace?.Invoke($"RECV {MessageType.MediaCommand} reject {reason}");
        }

        _log($"media command {reason}");
        await RejectMediaAsync(reason, send, ct).ConfigureAwait(false);
        return true;
    }

    private Task RejectMediaAsync(string reason, FrameSender send, CancellationToken ct)
    {
        Recent.Add(RecentKinds.Media, reason: reason);
        return Due(MessageType.MediaCommand, reason) ? SendResultAsync(send, MessageType.Reject, new RejectMsg((int)MessageType.MediaCommand, reason), ct) : Task.CompletedTask;
    }

    /// <summary>再生中のアプリへ直に頼む。受けないアプリなら、位置は not_found、ほかは今までどおり blocked_app で断る。</summary>
    private async Task AskPlayerAsync(INowPlaying media, MediaCommandMsg m, FrameSender send, CancellationToken ct)
    {
        try
        {
            var ok = await Task.Run(() => media.ControlAsync(m.Command, m.PositionMs ?? 0), ct).ConfigureAwait(false); // 固まったアプリへの問い合わせは、呼んだ所で止まることがある
            _log($"media {m.Command} asked {(ok ? "ok" : "refused")}");
            if (m.Command == "seek")
            {
                // 端末は動かした位置を先に出している。アプリが動くのを待って、実物の位置を 1 回送り直す(受けないアプリなら、すぐ元へ戻す)
                Interlocked.Exchange(ref _songAgainUs, Math.Max(1, _clock.NowUs + (ok ? SongSettleUs : 0)));
            }

            if (ok)
            {
                Recent.Add(RecentKinds.Media);
            }
            else
            {
                await RejectMediaAsync(m.Command == "seek" ? Reasons.NotFound : Reasons.BlockedApp, send, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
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
        Recent.Add(clipboard ? RecentKinds.ClipboardSet : RecentKinds.Text, reason: reason);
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
            Recent.Add(RecentKinds.Text, reason: reason);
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
        Recent.Add(RecentKinds.ClipboardGet, reason: result.Ok ? null : result.Reason);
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
            NoteMixer(set, null);
            return true;
        }

        // MixerSet は結果のメッセージを持たないので Reject で返す(§9.3)
        var reason = Rejected(MessageType.MixerSet, verdict, out var close);
        if (!close)
        {
            NoteMixer(set, reason);
        }

        if (!close && Due(MessageType.MixerSet, reason!))
        {
            await SendResultAsync(send, MessageType.Reject, new RejectMsg((int)MessageType.MixerSet, reason!), ct).ConfigureAwait(false);
        }

        return !close;
    }

    /// <summary>
    /// 音量のつまみ(0x5D、2026-12-24)。来るのはボタンの ID と音量だけで、相手は設定から引く(D-12)。門番はボタンの「音量とマイク」と同じ(ミキサーの画面をオフにしていても動く)。
    /// 結果のメッセージは無く、断った・動かせなかった時だけ Reject。つまみでないボタン(並びが古い端末)なら、今の並びも送り直す。
    /// </summary>
    private async Task<bool> DialAsync(DialSetMsg dial, GateState gate, Tablet live)
    {
        string? reason = null;
        var knob = (gate.Settings.Panel.Find(dial.ButtonId)?.Button.Action as AudioAction) is { Dial: true } a ? a : null;
        var target = knob?.Target;
        var verdict = InputGate.Decide(Operation.ButtonAudio, gate);
        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(MessageType.DialSet, verdict, out var close);
            if (close)
            {
                return false;
            }
        }
        else if (target is null)
        {
            reason = Reasons.UnknownButton;
        }
        else if (knob!.Command == "balance")
        {
            reason = _services.Mixer is { } mixer ? mixer.Balance(target, dial.Volume) : Reasons.NotFound; // 来たのは位置で、target の音量ではない
        }
        else if (_services.Mixer?.LevelOf(target) is null)
        {
            reason = Reasons.NotFound;
        }
        else
        {
            _services.Mixer.Apply(new MixerSetMsg(target, Volume: Math.Clamp(dial.Volume, 0, 100)));
        }

        Trace?.Invoke($"RECV {MessageType.DialSet} {reason ?? "allow"}");
        if (target is not null)
        {
            NoteMixer(new MixerSetMsg(target, Volume: dial.Volume), reason);
        }

        return await DialRejectAsync(MessageType.DialSet, reason, live).ConfigureAwait(false);
    }

    /// <summary>
    /// キーのつまみ(0x5E、2026-12-25)。来るのはボタンの ID と段の数だけで、キーは設定から引く(D-12)。送るのは実行器がその場で済ませる(待たない)。
    /// 返事は音量のつまみと同じ(断った時だけ Reject)。
    /// </summary>
    private async Task<bool> TurnAsync(DialTurnMsg turn, GateState gate, Tablet live)
    {
        string? reason;
        var verdict = InputGate.Decide(Operation.ButtonKeys, gate);
        if (verdict != GateVerdict.Allow)
        {
            reason = Rejected(MessageType.DialTurn, verdict, out var close);
            if (close)
            {
                return false;
            }
        }
        else
        {
            reason = _actions.Turn(turn.ButtonId, turn.Steps);
        }

        Trace?.Invoke($"RECV {MessageType.DialTurn} {reason ?? "allow"}");
        if (Settings.Panel.Find(turn.ButtonId)?.Button is { Action: KeyDialAction } button)
        {
            Recent.Add(RecentKinds.Button + PanelRunner.KindName(Operation.ButtonKeys), button.Label, reason);
        }

        return await DialRejectAsync(MessageType.DialTurn, reason, live).ConfigureAwait(false);
    }

    private async Task<bool> DialRejectAsync(MessageType type, string? reason, Tablet live)
    {
        if (reason is not null && Due(type, reason))
        {
            await SendResultAsync(live.Send, MessageType.Reject, new RejectMsg((int)type, reason), live.Ct).ConfigureAwait(false);
            if (reason == Reasons.UnknownButton)
            {
                await TellLayoutAsync(live, again: true).ConfigureAwait(false);
            }
        }

        return true;
    }

    // 名前は PC の行の物(端末から来た key は出さない)。Apply は結果を返さないので、今は無いアプリと、切り替わらなかったマイクをここで見分ける
    private void NoteMixer(MixerSetMsg set, string? reason)
    {
        var (master, mic) = (set.Key == MixerService.MasterKey, set.Key == MixerService.MicKey);
        if (set.Muted is null && (mic || set.Volume is null))
        {
            return; // Apply が何もしない物
        }

        var row = _services.Mixer?.AllRows.FirstOrDefault(r => r.Key == set.Key);
        if (reason is null && _services.Mixer is { } mixer && !master)
        {
            reason = mic ? (mixer.Mic?.Muted == set.Muted ? null : Reasons.WriteFailed) : row is null ? Reasons.NotFound : null;
        }

        Recent.Add(set.Muted switch
        {
            null => master ? RecentKinds.MasterVolume : RecentKinds.Volume,
            true => mic ? RecentKinds.MicMute : master ? RecentKinds.MasterMute : RecentKinds.Mute,
            false => mic ? RecentKinds.MicUnmute : master ? RecentKinds.MasterUnmute : RecentKinds.Unmute,
        }, row?.Name, reason);
    }

    /// <summary>プリセットを当てる(0x62、2026-12-05)。知らない ID は not_found。</summary>
    private static Func<MixerService, Task<string?>> PresetRun(MixerPresetMsg m, Settings s) =>
        mixer => Task.FromResult(s.MixerPresets.FirstOrDefault(p => p.Id == m.Id) is { } preset ? mixer.ApplyPreset(preset) : Reasons.NotFound);

    private static string? PresetName(Frame f, Settings s) =>
        s.MixerPresets.FirstOrDefault(p => p.Id == MessageJson.Deserialize<MixerPresetMsg>(f.Payload.Span).Id)?.Name;

    private string? OutputName(Frame f) =>
        _services.Mixer?.Current.Outputs?.FirstOrDefault(o => o.Id == MessageJson.Deserialize<MixerOutputMsg>(f.Payload.Span).Id)?.Name;

    /// <summary>今の音量を保存する(0x64、2026-12-07)。名前はログにも Trace にも出さない。</summary>
    private static Func<MixerService, Task<string?>> SaveRun(MixerPresetSaveMsg m) => mixer => mixer.SaveNewAsync(m.Name);

    /// <summary>出力先を選ぶ(0x66、2026-12-22)。</summary>
    private static Func<MixerService, Task<string?>> OutputRun(MixerOutputMsg m) => mixer => Task.FromResult(mixer.SetOutput(m.Id));

    // 送る量を決めるだけで PC の何も変えないので、門番は要らない(機能がオフの間は MixerLoopAsync が読まず送らない)
    private bool Watch(MixerWatchMsg m)
    {
        _mixerWatch = m.On;
        Trace?.Invoke($"RECV {MessageType.MixerWatch} on={Bool(m.On)}");
        return true;
    }

    /// <summary>
    /// ミキサーの、結果のメッセージの無い操作(プリセットを当てる 0x62・戻す 0x63・保存 0x64・出力先 0x66): 門番は MixerSet と同じ。結果のメッセージは無く、断った・失敗した時だけ Reject(forType は来た番号)。
    /// ミキサーが無ければ not_found。
    /// </summary>
    /// <param name="name">最近の操作に出す名前(PC の設定と一覧から引いた物)。</param>
    private async Task<bool> MixerOpAsync(MessageType type, Func<MixerService, Task<string?>> run, GateState gate, FrameSender send, CancellationToken ct, string? name = null)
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
        Recent.Add(type switch
        {
            MessageType.MixerPreset => RecentKinds.Preset,
            MessageType.MixerUndo => RecentKinds.PresetUndo,
            MessageType.MixerPresetSave => RecentKinds.PresetSave,
            _ => RecentKinds.Output,
        }, name, reason);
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
            // 打つ間(最長 256 文字 × 50 ms)も受け取りを止めない(端末の非常停止を待たせない)。続けて届いた分は、前の物を打ち終えてから順に打つ
            _scans = RunScanAsync(_scans, scan, send, ct);
            lock (_lock)
            {
                _scriptPresses.RemoveAll(t => t.IsCompleted);
                _scriptPresses.Add(_scans);
            }

            return true;
        }

        var reason = Rejected(MessageType.ScanText, verdict, out var close);
        if (close)
        {
            return false;
        }

        Recent.Add(RecentKinds.Scan, reason: reason);
        await SendResultAsync(send, MessageType.ScanResult, new ScanResultMsg(scan.ScanId, false, reason), ct).ConfigureAwait(false);
        return true;
    }

    private async Task RunScanAsync(Task previous, ScanTextMsg scan, FrameSender send, CancellationToken ct)
    {
        await previous.ConfigureAwait(false);
        try
        {
            // 部品が無ければ(Attach の前)何もせず disabled。順番を待った後と 1 文字ごとに門番を見直す
            var result = _services.Scan is { } scanner
                ? await scanner.HandleAsync(scan, ct, op => InputGate.ToReason(InputGate.Decide(op, new GateState(true, Settings, _foregroundExe())))).ConfigureAwait(false)
                : new ScanResultMsg(scan.ScanId, false, Reasons.Disabled);
            Recent.Add(RecentKinds.Scan, reason: result.Ok ? null : result.Reason);
            await SendResultAsync(send, MessageType.ScanResult, result, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 端末が切れた
        }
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
            if (_notedPhoto != result.PhotoId) // 始まりで断った写真の終わりが、後から届くことがある
            {
                Recent.Add(RecentKinds.Photo, reason: result.Ok ? null : result.Reason);
            }

            _notedPhoto = result.PhotoId;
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
