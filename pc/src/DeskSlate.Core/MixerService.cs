// 音量ミキサー卓(仕様書 FR-13〜FR-15・D-13・§10・AC-16)。セッションを exe 名でまとめた行にし、端末の MixerSet をその exe の全部のセッションに入れる。
// mixerPollMs ごとに読み直し、前回送った物と違えば MixerState を送る(送るのは DeskHub のセッションの中から)。
// 行の音量は最初のセッションの値、ミュートは全部がミュートのときだけ真、active はどれかが active(契約の決め)。
using System.Globalization;

namespace DeskSlate.Core;

/// <summary>P4 の画面に出す 1 行(端末へ送る前の、隠す・16 行の絞りをかける前の物)。</summary>
/// <param name="Key">exe 名の小文字。システム音は "system"。</param>
public sealed record MixerAppRow(string Key, string Name, int Volume, bool Muted, bool Active, bool Pinned, bool Hidden);

public sealed class MixerService : IAudioSessions
{
    /// <summary>端末へ送る行の上限(FR-13)。</summary>
    public const int MaxRows = 16;

    public const string SystemKey = "system";
    public const string MasterKey = "master";

    private readonly IAudioDevice _device;
    private readonly Func<Settings> _settings;
    private readonly Action<string> _log;
    private readonly Lock _lock = new();
    private AudioSnapshot _snapshot = AudioSnapshot.None;
    private IReadOnlyList<MixerAppRow> _all;
    private MixerStateMsg _current;
    private byte[] _currentJson;

    /// <summary>プリセットを当てた後、まだ行の無かったアプリに当て直すまでの待ち(既定の切り替えの後、アプリの音が新しいデバイスへ移るのに少しかかる)。</summary>
    private readonly IReadOnlyList<TimeSpan> _retryDelays;

    /// <param name="retryDelays">テストは [] か短い値を渡す。null なら 1.5 秒と 4 秒。</param>
    public MixerService(IAudioDevice device, Func<Settings> settings, Action<string> log, IReadOnlyList<TimeSpan>? retryDelays = null)
    {
        _device = device;
        _settings = settings;
        _log = log;
        _retryDelays = retryDelays ?? [TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4)];
        var s = settings();
        if (s.MixerPresets.FirstOrDefault(p => p.Id == s.MixerCurrentPreset) is { } current)
        {
            Remember(current.Id, current.DeviceId); // 前の起動で使っていた物を続ける
        }

        _current = Build(_snapshot, s, null, out _all);
        _currentJson = MessageJson.Serialize(_current);
    }

    // ----- 今のプリセット(2026-12-05、依頼者「音量の値をリアルタイムで保存してほしい」「今何のプリセットかを見えるように」) -----
    // 最後に当てた・保存したプリセットを覚え、既定の再生デバイスがその時の物の間は、音量とミュートの変化をそのプリセットに書き戻す。
    // 書き戻しは「今の状態と保存してある中身を比べて違えば書く」形(変化の知らせに頼らない。設定を丸ごと置き換える画面の保存に消されても、次の読み直しで直る)。
    private string? _presetId;
    private string _presetDevice = "";

    /// <summary>当て直し(RetryAsync)の途中の数。0 でない間は書き戻さない(音がまだ新しいデバイスへ移っていない)。</summary>
    private int _settling;

    /// <summary>前に読んだ時の音量の並び。動かしている最中は書かず、止まってから 1 回だけ書くために比べる。</summary>
    private string _lastLevels = "";

    /// <summary>設定を書き換える口(App は DeskHub.UpdateAsync)。無ければ今のプリセットを覚えるだけで、書き戻さない。</summary>
    public Func<Func<Settings, Settings>, Task>? Save { get; init; }

    // ----- 元に戻す(2026-12-07): プリセットを当てた直後の 1 回だけ、当てる前のデバイス・音量・今のプリセットへ戻す -----

    /// <summary>当ててから戻せる間。過ぎたら戻せない(MixerState の canUndo が消える)。</summary>
    public static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(60);

    public IClock Clock { get; init; } = SystemClock.Instance;

    /// <summary>当てる前の状態。Levels は当てる前のデバイスと全部の行の音量(プリセットの形)。</summary>
    private sealed record UndoPoint(MixerPreset Levels, string? PresetId, string PresetDevice, long AtUs);

    private UndoPoint? _undo;

    /// <summary>当てる・戻すたびに増やす。前の当て直し(RetryAsync)が、後から当てた・戻した音量を上書きしないように比べる。</summary>
    private int _applyGen;

    /// <summary>戻せるか。_lock の中で呼ぶ。</summary>
    private bool CanUndo => _undo is { } u && Clock.NowUs - u.AtUs < (long)UndoWindow.TotalMicroseconds;

    /// <summary>直前に当てたプリセットの前へ戻す(1 回だけ)。成功なら null、戻せる物が無い・デバイスが無ければ not_found、切り替えられなければ write_failed。</summary>
    public string? Undo()
    {
        UndoPoint? u;
        lock (_lock)
        {
            u = CanUndo ? _undo : null;
        }

        return u is null ? Reasons.NotFound : Put(u.Levels, u);
    }

    /// <summary>
    /// 端末から(MixerPresetSave 0x64、2026-12-07): 今の音量を新しいプリセットにして足し、今のプリセットにする(PC の画面の「今の音量を保存」と同じ)。
    /// 成功なら null。名前が空(制御文字と前後の空白を除いて)は empty、8 個ある時は full、デバイスが無い時は not_found、書く口が無い時は write_failed。
    /// </summary>
    public async Task<string?> SaveNewAsync(string name)
    {
        var clean = MixerPresetLimits.Trim(new string([.. name.Where(c => !char.IsControl(c))]).Trim()).Trim();
        if (clean.Length == 0)
        {
            return Reasons.Empty;
        }

        if (Save is null)
        {
            return Reasons.WriteFailed;
        }

        if (_settings().MixerPresets.Count >= MixerPresetLimits.MaxPresets)
        {
            return Reasons.Full;
        }

        if (Capture(clean) is not { } preset)
        {
            return Reasons.NotFound;
        }

        var added = false;
        await Save(s =>
        {
            added = s.MixerPresets.Count < MixerPresetLimits.MaxPresets; // 読んでから書くまでの間に PC の画面で足したかもしれない
            return added ? s with { MixerPresets = [.. s.MixerPresets, preset], MixerCurrentPreset = preset.Id } : s;
        }).ConfigureAwait(false);
        if (!added)
        {
            return Reasons.Full;
        }

        _log("プリセット: 端末から保存した"); // 名前は書かない
        SetCurrent(preset);
        return null;
    }

    /// <summary>PC の画面で今の状態から作った・上書きしたプリセットを、今のプリセットにする。</summary>
    public void SetCurrent(MixerPreset preset)
    {
        lock (_lock)
        {
            Remember(preset.Id, preset.DeviceId);
        }

        Refresh();
    }

    /// <summary>今のプリセットを替える。デバイスごとに最後の物も覚える(自動で当てる物を選ぶため)。_lock の中で呼ぶ。</summary>
    private void Remember(string? id, string device)
    {
        _presetId = id;
        _presetDevice = device;
        if (id is not null && device.Length > 0)
        {
            _lastByDevice[device] = id;
        }
    }

    // ----- デバイスで自動切り替え(2026-12-07、依頼者の判断。設定 mixerAutoPreset、既定 偽) -----
    // 既定の再生デバイスが替わり、同じデバイスを AutoSettle(0.8 秒)の間続けて読めたら(Bluetooth のばたつきでは当てない)、そのデバイスのプリセットを当てる。
    // 同じデバイスのプリセットが何個かあれば、そのデバイスで最後に今のプリセットだった物(この起動の間)、無ければ一覧の最初の物。
    // 当てないのは: 起動して最初の読み・自分で当てた・戻した切り替え・今のプリセットのデバイスへ戻っただけ・非常停止の間・機能「ミキサー」がオフ・当て直しの途中。
    // ponytail: 読むのは Refresh の時だけ(端末がつないでいる間・PC の画面が出ている間・設定がオンの間の AppHost の見回り)。OS の知らせ(IMMNotificationClient)は使わない

    /// <summary>落ち着いたと見た既定のデバイス("" は無し)。null は起動してまだ読んでいない。</summary>
    private string? _seenDevice;

    /// <summary>替わったと読めたデバイスと、初めて読めた時刻(AutoSettle の後も同じなら当てる)。</summary>
    private string? _nextDevice;

    private long _nextSinceUs;

    /// <summary>替わったデバイスがこの間続いたら当てる(Bluetooth のばたつき・見回りが何本も重なった時に、数 ms で決めない)。</summary>
    public static readonly TimeSpan AutoSettle = TimeSpan.FromMilliseconds(800);

    private readonly Dictionary<string, string> _lastByDevice = new(StringComparer.Ordinal);

    /// <summary>自動で当てている最中なら 1(同時に 1 本だけ)。</summary>
    private int _autoBusy;

    /// <summary>自動で当てる仕事を回す口(既定は別のスレッド: PC の画面の見回りは UI のスレッドから来るが、当てるのは COM を呼ぶ。テストはその場で回す)。</summary>
    public Action<Action> Background { get; init; } = work => _ = Task.Run(work);

    /// <summary>今読んだ状態から、自動で当てるプリセットを決める(無ければ null)。_lock の中で、_snapshot を読んだ後に呼ぶ。</summary>
    private MixerPreset? AutoTarget(Settings s)
    {
        var now = _snapshot.HasDevice ? _snapshot.DeviceId : "";
        if (_seenDevice is null)
        {
            _seenDevice = now; // 起動して最初の読みでは当てない
            return null;
        }

        if (now == _seenDevice)
        {
            _nextDevice = null;
            return null;
        }

        if (now != _nextDevice)
        {
            _nextDevice = now; // 1 回目。AutoSettle の後も同じなら当てる
            _nextSinceUs = Clock.NowUs;
            return null;
        }

        if (Clock.NowUs - _nextSinceUs < (long)AutoSettle.TotalMicroseconds || _settling > 0 || Volatile.Read(ref _autoBusy) != 0)
        {
            return null; // まだ落ち着いていない・当て直しや自動の当ての途中: 捨てずに次の読みへ回す
        }

        _seenDevice = now;
        _nextDevice = null;
        if (!s.MixerAutoPreset || s.Panic || !s.Features.Mixer || now.Length == 0
            || (_presetId is { } id && _presetDevice == now && s.MixerPresets.Any(p => p.Id == id)))
        {
            return null;
        }

        var mine = s.MixerPresets.Where(p => p.DeviceId == now).ToList();
        if (mine.Count == 0 && _snapshot.DeviceName.Length > 0)
        {
            mine = [.. s.MixerPresets.Where(p => p.DeviceName == _snapshot.DeviceName)]; // Bluetooth を組み直して ID が変わった
        }

        return _lastByDevice.TryGetValue(now, out var last) && mine.FirstOrDefault(p => p.Id == last) is { } l ? l : mine.FirstOrDefault();
    }

    /// <summary>端末と画面に「今のプリセット」として見せる ID。プリセットが消えた・既定のデバイスが別の物の間は null。_lock の中で呼ぶ。</summary>
    private string? ShownPreset(AudioSnapshot snap, Settings s) =>
        _presetId is { } id && snap.HasDevice && snap.DeviceId == _presetDevice && s.MixerPresets.Any(p => p.Id == id) ? id : null;

    /// <summary>
    /// 今のプリセットに今の音量を書き戻す設定の書き換えを返す(書く事が無ければ null)。_lock の中で、_all を作った後に呼ぶ。
    /// 保存に無い行は足し、今は行の無いアプリの保存は残す。音量を入れる事はしない(当てるのは手でだけ。後から起動したアプリは、現れた時の音量をそのまま保存する)。
    /// </summary>
    private Func<Settings, Settings>? Track(AudioSnapshot snap, Settings s)
    {
        if (Save is null)
        {
            return null;
        }

        var preset = _presetId is null ? null : s.MixerPresets.FirstOrDefault(p => p.Id == _presetId);
        if (preset is null)
        {
            _presetId = null; // 消された
        }

        MixerPreset? now = null;
        if (preset is not null && _settling == 0 && snap.HasDevice && snap.DeviceId == _presetDevice)
        {
            var levels = $"{Percent(snap.MasterVolume)},{snap.MasterMuted};" + string.Join(';', _all.Select(r => $"{r.Key},{r.Volume},{r.Muted}"));
            if (levels != _lastLevels)
            {
                _lastLevels = levels; // 動いている最中。次に同じ値で読めた時に書く
            }
            else
            {
                now = Fold(preset, snap);
            }
        }

        var id = _presetId ?? "";
        var folded = now is not null && !SameLevels(now, preset!) ? now : null;
        if (folded is null && s.MixerCurrentPreset == id)
        {
            return null;
        }

        return st => st with
        {
            MixerCurrentPreset = id,
            // 名前は書く時の物を残す(読んでから書くまでの間に画面で変えたかもしれない)
            MixerPresets = folded is null ? st.MixerPresets : [.. st.MixerPresets.Select(p => p.Id == folded.Id ? folded with { Name = p.Name } : p)],
        };
    }

    private MixerPreset Fold(MixerPreset preset, AudioSnapshot snap)
    {
        var apps = preset.Apps.ToList();
        foreach (var row in _all)
        {
            var i = apps.FindIndex(a => a.Key == row.Key);
            var app = new MixerPresetApp { Key = row.Key, Volume = row.Volume, Muted = row.Muted };
            if (i >= 0)
            {
                apps[i] = app;
            }
            else if (apps.Count < MixerPresetLimits.MaxApps)
            {
                apps.Add(app);
            }
        }

        return preset with
        {
            DeviceId = snap.DeviceId, // 名前で探して当てた時(ID が変わっていた)は、ここで新しい ID になる
            DeviceName = snap.DeviceName.Length > 0 ? snap.DeviceName : preset.DeviceName,
            MasterVolume = Percent(snap.MasterVolume),
            MasterMuted = snap.MasterMuted,
            Apps = apps,
        };
    }

    private static bool SameLevels(MixerPreset a, MixerPreset b) =>
        (a.DeviceId, a.DeviceName, a.MasterVolume, a.MasterMuted) == (b.DeviceId, b.DeviceName, b.MasterVolume, b.MasterMuted) && a.Apps.SequenceEqual(b.Apps);

    /// <summary>最後に読んだ状態から作った、端末へ送る形(隠した物を除き、固定 → 音を出している → 名前順で 16 行まで)。</summary>
    public MixerStateMsg Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>P4 の画面用: 隠した物も含む全部の行(端末と同じ並び)。</summary>
    public IReadOnlyList<MixerAppRow> AllRows
    {
        get
        {
            lock (_lock)
            {
                return _all;
            }
        }
    }

    /// <summary>最後に読んだ既定の再生デバイスの ID(無ければ null。PC の画面のプリセットの選びの初期値に使う)。</summary>
    public string? DeviceId
    {
        get
        {
            lock (_lock)
            {
                return _snapshot.HasDevice ? _snapshot.DeviceId : null;
            }
        }
    }

    /// <summary>既定の再生デバイスがあるか(無ければ端末に「再生デバイスがありません」)。</summary>
    public bool HasDevice
    {
        get
        {
            lock (_lock)
            {
                return _snapshot.HasDevice;
            }
        }
    }

    /// <summary>読み直した結果、Current が前回と変わった(UI 以外のスレッドからも来る)。</summary>
    public event Action? Changed;

    /// <summary>今の状態を読み直す。Current が変わったら真(DeskHub が MixerState を送る)。</summary>
    public bool Refresh()
    {
        bool changed;
        Func<Settings, Settings>? save;
        MixerPreset? auto;
        lock (_lock)
        {
            _snapshot = _device.Read();
            var s = _settings();
            auto = AutoTarget(s);
            var next = Build(_snapshot, s, ShownPreset(_snapshot, s), out _all) with
            {
                CanUndo = CanUndo ? true : null,
                CanSave = Save is not null && _snapshot.HasDevice ? true : null,
            };
            var json = MessageJson.Serialize(next);
            changed = !json.AsSpan().SequenceEqual(_currentJson); // record の == は一覧の中身を比べないので、送る形の JSON で比べる
            _current = next;
            _currentJson = json;
            save = Track(_snapshot, s);
        }

        if (save is not null)
        {
            _ = Save!(save); // _lock の外で(設定の知らせを受けた側がここへ戻って来ても詰まらない)。保存の失敗は書く側がログに残す
        }

        if (auto is not null && Interlocked.CompareExchange(ref _autoBusy, 1, 0) == 0)
        {
            Background(() =>
            {
                try
                {
                    _log("プリセット: 再生デバイスが替わったので自動で当てる");
                    ApplyPreset(auto);
                }
                finally
                {
                    Volatile.Write(ref _autoBusy, 0);
                }
            });
        }

        if (changed)
        {
            OnChanged();
        }

        return changed;
    }

    /// <summary>InputGate を通った MixerSet だけが来る。key が master なら全体、ほかはその exe の全部のセッション。音量は 0〜100 を 0.0〜1.0 に。</summary>
    public void Apply(MixerSetMsg set)
    {
        if (set.Volume is null && set.Muted is null)
        {
            return; // 契約: 両方が無い物は捨てる
        }

        float? volume = set.Volume is { } v ? Math.Clamp(v, 0, 100) / 100f : null;
        lock (_lock)
        {
            if (set.Key == MasterKey)
            {
                _device.SetMaster(volume, set.Muted);
                return;
            }

            // Id は最後の Read のもの。入れる直前に消えていた物は Platform が何もしない(§10)
            var ids = _snapshot.Sessions.Where(s => KeyOf(s) == set.Key).Select(s => s.Id).ToList();
            if (ids.Count == 0)
            {
                _log("音量: 今は無いアプリの行への変更を捨てた");
                return;
            }

            foreach (var id in ids)
            {
                _device.SetSession(id, volume, set.Muted);
            }
        }
    }

    /// <summary>今の既定のデバイスと全部の行(隠した行も)をプリセットにする(PC の画面の「今の音量を保存」)。デバイスが無ければ null。ID は新しく作る。</summary>
    public MixerPreset? Capture(string name)
    {
        Refresh();
        lock (_lock)
        {
            if (!_snapshot.HasDevice)
            {
                return null;
            }

            return LevelsOf(_snapshot) with { Id = Guid.NewGuid().ToString("N")[..12], Name = MixerPresetLimits.Trim(name.Trim()) };
        }
    }

    /// <summary>読んだ状態のデバイスと全部の行(隠した行も、64 行まで)の音量。ID と名前は空。_lock の中で呼ぶ。</summary>
    private MixerPreset LevelsOf(AudioSnapshot snap)
    {
        Build(snap, _settings(), null, out var rows);
        return new MixerPreset
        {
            DeviceId = snap.DeviceId,
            DeviceName = snap.DeviceName,
            MasterVolume = Percent(snap.MasterVolume),
            MasterMuted = snap.MasterMuted,
            Apps = rows.Take(MixerPresetLimits.MaxApps).Select(r => new MixerPresetApp { Key = r.Key, Volume = r.Volume, Muted = r.Muted }).ToList(),
        };
    }

    /// <summary>
    /// プリセットを当てる: デバイスを ID で(無ければ同じ名前が 1 つだけの時その名前で)探し、既定でなければ切り替えてから、全体とアプリの音量・ミュートを入れる。
    /// 成功なら null、デバイスが無ければ not_found、切り替えられなければ write_failed(この時は何も変えていない)。
    /// 行がまだ無いアプリ(切り替え直後で音が移っていない)は、retryDelays の後に当て直す(その間に既定が変わったらやめる)。
    /// </summary>
    public string? ApplyPreset(MixerPreset preset) => Put(preset, null);

    /// <summary>ApplyPreset と Undo の中身。undoing が null なら当てる(戻せる点を残す)、あれば戻す(今のプリセットも当てる前の物へ)。</summary>
    private string? Put(MixerPreset preset, UndoPoint? undoing)
    {
        var outputs = _device.Outputs();
        var target = outputs.FirstOrDefault(o => o.Id == preset.DeviceId);
        if (target is null && preset.DeviceName.Length > 0 && outputs.Count(o => o.Name == preset.DeviceName) == 1)
        {
            target = outputs.First(o => o.Name == preset.DeviceName);
        }

        if (target is null)
        {
            _log("プリセット: 再生デバイスが見つからない");
            return Reasons.NotFound;
        }

        List<MixerPresetApp> missing;
        bool retry;
        int gen;
        lock (_lock)
        {
            if (undoing is not null && !ReferenceEquals(_undo, undoing))
            {
                return Reasons.NotFound; // 待つ間に別の物を当てた・もう戻した
            }

            var before = _device.Read();
            var snap = before;
            if (snap.DeviceId != target.Id)
            {
                if (!_device.SetDefault(target.Id) || (snap = _device.Read()).DeviceId != target.Id)
                {
                    _log("プリセット: 既定の再生デバイスを切り替えられなかった");
                    return Reasons.WriteFailed;
                }
            }

            // 音量を入れる前に今のプリセットを替える(同じデバイスの別のプリセットから替えた時、入れた音量が前のプリセットに書き戻されない。
            // 戻す時は当てる前の今のプリセットへ戻す。戻した音量が、当てたばかりのプリセットへ書き戻されない)
            if (undoing is null)
            {
                _undo = before.HasDevice ? new UndoPoint(LevelsOf(before), _presetId, _presetDevice, Clock.NowUs) : null;
                Remember(preset.Id, target.Id);
            }
            else
            {
                _undo = null;
                Remember(undoing.PresetId, undoing.PresetDevice);
            }

            // 自分で切り替えたデバイスを、自動切り替えの「人が替えた」と取り違えない
            _seenDevice = target.Id;
            _nextDevice = null;

            gen = ++_applyGen;
            _device.SetMaster(preset.MasterVolume / 100f, preset.MasterMuted);
            missing = ApplyApps(snap, preset.Apps);
            retry = missing.Count > 0 && _retryDelays.Count > 0;
            if (retry)
            {
                _settling++;
            }
        }

        _log($"プリセット: {(undoing is null ? "当てた" : "当てる前に戻した")}(アプリ {(preset.Apps.Count - missing.Count).ToString(CultureInfo.InvariantCulture)}/{preset.Apps.Count.ToString(CultureInfo.InvariantCulture)})");
        if (retry)
        {
            _ = RetryAsync(target.Id, missing, gen);
        }

        Refresh();
        return null;
    }

    /// <summary>行のあるアプリに入れ、行の無かったアプリを返す。_lock の中で呼ぶ。</summary>
    private List<MixerPresetApp> ApplyApps(AudioSnapshot snap, IReadOnlyList<MixerPresetApp> apps)
    {
        var missing = new List<MixerPresetApp>();
        foreach (var app in apps)
        {
            var ids = snap.Sessions.Where(s => KeyOf(s) == app.Key).Select(s => s.Id).ToList();
            if (ids.Count == 0)
            {
                missing.Add(app);
                continue;
            }

            foreach (var id in ids)
            {
                _device.SetSession(id, Math.Clamp(app.Volume, 0, 100) / 100f, app.Muted);
            }
        }

        return missing;
    }

    // IAudioDevice の本物は Core Audio の失敗を自分で捨てる(CoreAudioDevice.Use)ので、ここでは受けない
    private async Task RetryAsync(string deviceId, List<MixerPresetApp> missing, int gen)
    {
        try
        {
            foreach (var delay in _retryDelays)
            {
                await Task.Delay(delay).ConfigureAwait(false);
                lock (_lock)
                {
                    var snap = _device.Read();
                    if (snap.DeviceId != deviceId || gen != _applyGen)
                    {
                        return; // 人が別のデバイスへ切り替えた・後から別の物を当てた(戻した)
                    }

                    missing = ApplyApps(snap, missing);
                }

                if (missing.Count == 0)
                {
                    break;
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                _settling--;
            }
        }

        Refresh();
    }

    private void OnChanged() => Changed?.Invoke();

    /// <summary>システム音の表示名(言語の設定に合わせる。auto は OS の UI の言語が ja なら日本語、それ以外は英語)。</summary>
    public static string SystemName(string language) =>
        (language == "auto" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : language) == "ja" ? "システム音" : "System sounds";

    private static string? KeyOf(AudioSessionInfo s) => s.IsSystem ? SystemKey : s.Exe?.ToLowerInvariant();

    private static int Percent(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 100, MidpointRounding.AwayFromZero);

    private static MixerStateMsg Build(AudioSnapshot snap, Settings s, string? currentPreset, out IReadOnlyList<MixerAppRow> all)
    {
        IReadOnlyList<MixerPresetInfo>? presets = s.MixerPresets.Count == 0 ? null : s.MixerPresets.Select(p => new MixerPresetInfo(p.Id, p.Name, p.DeviceName)).ToList();
        if (!snap.HasDevice)
        {
            all = [];
            return new MixerStateMsg(new MixerMaster(0, false), [], NoDevice: true, Presets: presets);
        }

        var pinned = s.MixerPinned.Select(p => p.ToLowerInvariant()).ToList();
        var hidden = s.MixerHidden.Select(h => h.ToLowerInvariant()).ToHashSet();
        var systemName = SystemName(s.Language);
        all = snap.Sessions
            .Where(x => KeyOf(x) is not null) // exe 名の取れないセッションは行にできない
            .GroupBy(x => KeyOf(x)!, StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First();
                var name = g.Key == SystemKey ? systemName : Path.GetFileNameWithoutExtension(g.Key);
                return new MixerAppRow(g.Key, name, Percent(first.Volume), g.All(x => x.Muted), g.Any(x => x.Active), pinned.Contains(g.Key), hidden.Contains(g.Key));
            })
            .OrderBy(r => r.Pinned ? pinned.IndexOf(r.Key) : int.MaxValue)
            .ThenBy(r => r.Active ? 0 : 1)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Key, StringComparer.Ordinal)
            .ToList();
        var rows = all.Where(r => !r.Hidden).Take(MaxRows).Select(r => new MixerRow(r.Key, r.Name, r.Volume, r.Muted, r.Active)).ToList();
        return new MixerStateMsg(new MixerMaster(Percent(snap.MasterVolume), snap.MasterMuted), rows,
            Device: snap.DeviceName.Length == 0 ? null : snap.DeviceName, Presets: presets, CurrentPreset: currentPreset);
    }
}
