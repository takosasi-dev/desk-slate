// 音量ミキサー卓(仕様書 FR-13〜FR-15・D-13・§10・AC-16)。セッションを exe 名でまとめた行にし、端末の MixerSet をその exe の全部のセッションに入れる。
// mixerPollMs ごとに読み直し、前回送った物と違えば MixerState を送る(送るのは DeskHub のセッションの中から)。
// 行の音量は最初のセッションの値、ミュートは全部がミュートのときだけ真、active はどれかが active(契約の決め)。
// 2026-12-22 に、出力先の選び・マイクの消音・アプリの絵・音の高さを足した。
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DeskSlate.Core;

/// <summary>P4 の画面に出す 1 行(端末へ送る前の、隠す・16 行の絞りをかける前の物)。</summary>
/// <param name="Key">exe 名の小文字。システム音は "system"。</param>
/// <param name="Art">アプリの絵の印(中身は ArtPng)。取れなければ null。</param>
public sealed record MixerAppRow(string Key, string Name, int Volume, bool Muted, bool Active, bool Pinned, bool Hidden, string? Art = null);

public sealed partial class MixerService : IAudioSessions
{
    /// <summary>端末へ送る行の上限(FR-13)。</summary>
    public const int MaxRows = 16;

    public const string SystemKey = "system";
    public const string MasterKey = "master";

    /// <summary>MixerSet の key の 1 つ(2026-12-22): 既定の録音デバイスの消音。音量は持たない。</summary>
    public const string MicKey = "mic";

    private readonly IAudioDevice _device;
    private readonly Func<Settings> _settings;
    private readonly Action<string> _log;
    private readonly Lock _lock = new();

    // 書き替えるのは _lock の中だけ。読むだけの側(Current・AllRows・DeviceId・HasDevice・ReadPeaks)は _lock を取らない: 出力先の切り替えの間は、
    // _lock を持ったまま音の口を待つので、取ると PC の画面が止まる。どれも作った後は変えない物なので、参照を取るだけでよい
    private volatile AudioSnapshot _snapshot = AudioSnapshot.None;
    private volatile IReadOnlyList<MixerAppRow> _all;
    private volatile MixerStateMsg _current;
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

        _owed = OwedVolume.Clean(s.MixerOwed); // 前の起動で返せなかった分
        _held = [.. (_owed ?? []).Select(o => new Held(o.Row, o.Session, o.Volume))];
        _current = Build(_snapshot, s, null, out var all);
        _all = all;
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
    private long _levelsSinceUs;

    /// <summary>設定を書き換える口(App は DeskHub.UpdateAsync)。無ければ今のプリセットを覚えるだけで、書き戻さない。</summary>
    public Func<Func<Settings, Settings>, Task>? Save { get; init; }

    // ----- 元に戻す(2026-12-07): プリセットを当てた直後の 1 回だけ、当てる前のデバイス・音量・今のプリセットへ戻す -----

    /// <summary>当ててから戻せる間。過ぎたら戻せない(MixerState の canUndo が消える)。</summary>
    public static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(60);

    public IClock Clock { get; init; } = SystemClock.Instance;

    /// <summary>
    /// 当てる前の状態。Levels は当てる前のデバイスと全部の行の音量(プリセットの形)、Target は切り替えた先のデバイスの当てる前の音量(切り替えなかった時は null)。
    /// Preset は当てる前の今のプリセット(無ければ null)。戻す時に設定にある中身がこれと違えば、人が替えた物なので、今の物にしない。音量の変化が自動で保存された分には付いて行き、人が自分で保存し直したら null にする。_lock の中で触る。
    /// </summary>
    /// <remarks>Roles は当てる前の役割ごとの既定(切り替えなかった時・読めない時は null)。通信だけ別のデバイスにしている人の分も戻す。</remarks>
    private sealed record UndoPoint(MixerPreset Levels, MixerPreset? Target, string PresetDevice, long AtUs, AudioRoles? Roles)
    {
        public MixerPreset? Preset { get; set; }
    }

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

    /// <summary>PC の画面で今の状態から作った・上書きしたプリセットを、今のプリセットにする。空の物を渡すと、今のプリセットは無し(設定を控えに戻す時。プリセットが丸ごと替わる)。</summary>
    public void SetCurrent(MixerPreset preset)
    {
        lock (_lock)
        {
            if (_undo is { Preset: { } p } u && p.Id == preset.Id)
            {
                u.Preset = null; // 中身が同じでも、人が残した物。この後に動かした分も、「元に戻す」で消さない
            }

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
            || (_presetDevice == now && PresetOf(s) is not null))
        {
            return null;
        }

        var mine = s.MixerPresets.Where(p => p.DeviceId == now).ToList();
        if (mine.Count == 0 && _snapshot.DeviceName.Length > 0)
        {
            // Bluetooth を組み直して ID が変わった。元のデバイスがまだ使えるなら同じ名前の別の機器なので、当てない(当てると元の方へ引き戻してしまう)
            var here = _device.Outputs().Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
            mine = [.. s.MixerPresets.Where(p => p.DeviceName == _snapshot.DeviceName && !here.Contains(p.DeviceId))];
        }

        return _lastByDevice.TryGetValue(now, out var last) && mine.FirstOrDefault(p => p.Id == last) is { } l ? l : mine.FirstOrDefault();
    }

    /// <summary>今のプリセットの、設定にある中身(無い・消された時は null)。_lock の中で呼ぶ。</summary>
    private MixerPreset? PresetOf(Settings s) => _presetId is { } id ? s.MixerPresets.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>端末と画面に「今のプリセット」として見せる ID。プリセットが消えた・既定のデバイスが別の物の間は null。_lock の中で呼ぶ。</summary>
    private string? ShownPreset(AudioSnapshot snap, Settings s) =>
        snap.HasDevice && snap.DeviceId == _presetDevice ? PresetOf(s)?.Id : null;

    /// <summary>音量がこの間変わらなければ、動かし終わったと見て今のプリセットに書き戻す(端末のフェーダーとつまみは 80 ミリ秒ごとに送る)。</summary>
    public static readonly TimeSpan LevelSettle = TimeSpan.FromMilliseconds(200);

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

        var preset = PresetOf(s); // 消されていれば null。覚えは残す: 消したのを取り消したら、また今の物になる(その間に別の物を当てた・元に戻したら、ならない)
        MixerPreset? now = null;
        if (preset is not null && _settling == 0 && snap.HasDevice && snap.DeviceId == _presetDevice && Untouched(snap))
        {
            var levels = $"{Percent(snap.MasterVolume)},{snap.MasterMuted};" + string.Join(';', _all.Select(r => $"{r.Key},{r.Volume},{r.Muted}"));
            if (levels != _lastLevels)
            {
                (_lastLevels, _levelsSinceUs) = (levels, Clock.NowUs); // 動いている最中
            }
            else if (Clock.NowUs - _levelsSinceUs >= (long)LevelSettle.TotalMicroseconds)
            {
                now = Fold(preset, snap);
            }
        }

        var id = preset?.Id ?? "";
        var folded = now is not null && !SameLevels(now, preset!) ? now : null;
        if (folded is null && s.MixerCurrentPreset == id)
        {
            return null;
        }

        if (folded is not null && _undo is { Preset: { } p } u && p.Id == id)
        {
            u.Preset = folded; // 今の物を当て直した後の、音量の変化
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

    /// <summary>最後に読んだ状態から作った、端末へ送る形(隠した物を除き、固定 → 5 分以内に音を出した → 名前順で 16 行まで)。</summary>
    public MixerStateMsg Current => _current;

    /// <summary>P4 の画面用: 隠した物も含む全部の行(端末と同じ並び)。</summary>
    public IReadOnlyList<MixerAppRow> AllRows => _all;

    /// <summary>最後に読んだ既定の再生デバイスの ID(無ければ null。PC の画面のプリセットの選びの初期値に使う)。</summary>
    public string? DeviceId => _snapshot is { HasDevice: true } s ? s.DeviceId : null;

    /// <summary>既定の再生デバイスがあるか(無ければ端末に「再生デバイスがありません」)。</summary>
    public bool HasDevice => _snapshot.HasDevice;

    /// <summary>読み直した結果、Current が前回と変わった(UI 以外のスレッドからも来る)。</summary>
    public event Action? Changed;

    // ----- 出力先とマイク(2026-12-22) -----

    /// <summary>既定の録音デバイス(App は PanelExtras・DeskServices と同じ物)。無ければ端末に出さない。</summary>
    public IMicrophone? Mic { get; init; }

    /// <summary>使える再生デバイスの一覧を読み直す間隔(抜き差しはそう起きないので、毎回は読まない)。既定が替わった時はすぐ読み直す。</summary>
    public static readonly TimeSpan OutputsEvery = TimeSpan.FromSeconds(5);

    private volatile IReadOnlyList<AudioOutput> _outputs = [];
    private string? _outputsFor;
    private long _outputsAtUs;

    /// <summary>端末と画面に見せる再生デバイスの印: 本当の ID の SHA-256 の先頭 12 桁。</summary>
    public static string OutputMark(string deviceId) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId)))[..12];

    /// <summary>_lock の中で、_snapshot を読んだ後に呼ぶ。</summary>
    private void ReadOutputs()
    {
        var now = Clock.NowUs;
        if (_outputsFor != _snapshot.DeviceId || now - _outputsAtUs >= (long)OutputsEvery.TotalMicroseconds)
        {
            _outputs = _device.Outputs();
            _outputsFor = _snapshot.DeviceId;
            _outputsAtUs = now;
        }
    }

    /// <summary>
    /// 既定の再生デバイスを選ぶ(MixerOutput 0x66 と PC の画面)。印を今の一覧と突き合わせ、OS へは一覧の側の ID を渡す(INV-4)。
    /// 音量は動かさない(人が Windows で替えたのと同じ扱い: 設定 mixerAutoPreset がオンなら、そのデバイスのプリセットが当たる)。
    /// 成功なら null、一覧に無ければ not_found、切り替えられなければ write_failed。
    /// </summary>
    public string? SetOutput(string mark) => Switch(outputs => outputs.FirstOrDefault(o => OutputMark(o.Id) == mark));

    /// <summary>
    /// 出力先を切り替えるボタン(2026-12-24): first にする。second があれば、今が first の時は second にする(押すたびに行き来する)。
    /// つながっていない物は not_found(もう片方へ黙って替えない)。音量は動かさない。成功なら null。
    /// </summary>
    public string? SwitchOutput(DeviceRef first, DeviceRef? second) => Switch(outputs =>
        second is not null && first.In(outputs) is { } at && at.Id == _device.Read().DeviceId ? second.In(outputs) : first.In(outputs));

    /// <summary>今の既定の再生デバイスの名前(出力先の一覧の物)。無ければ null。</summary>
    public string? OutputName => DeviceId is { } id ? _outputs.FirstOrDefault(o => o.Id == id)?.Name : null;

    /// <summary>今の既定の再生デバイスか(出力先を切り替えるボタンを点ける)。</summary>
    public bool IsOutput(DeviceRef device) => DeviceId is { } id && device.In(_outputs)?.Id == id;

    private string? Switch(Func<IReadOnlyList<AudioOutput>, AudioOutput?> choose)
    {
        AudioOutput? target;
        bool ok;
        lock (_lock)
        {
            target = choose(_device.Outputs());
            if (_owed is not null && target is not null && target.Id != _snapshot.DeviceId)
            {
                ReadCentered(); // つまみで下げた音量を返せるのは、既定の間だけ
            }

            ok = target is not null && _device.SetDefault(target.Id);
            _outputsFor = null; // 抜いた直後だった時も、一覧を今の物にする
        }

        _log($"出力先: {(ok ? "切り替えた" : target is null ? "見つからない" : "切り替えられなかった")}"); // 名前は書かない
        Refresh();
        return ok ? null : target is null ? Reasons.NotFound : Reasons.WriteFailed;
    }

    // ----- アプリの絵(2026-12-22) -----
    // exe の場所からアイコンを引くのは重い(1 個で数十 ms)ので、初めて見た場所だけ、_lock の外の Background で読む。読めたら Refresh をもう 1 回。
    // ponytail: 起動の間に見た exe の数だけ覚える(1 個 64 KiB まで。IIconSource も場所ごとに覚える)

    /// <summary>exe のアイコンの口(DeskServices と同じ物)。無ければ絵を付けない。</summary>
    public IIconSource? Icons { get; init; }

    private readonly Dictionary<string, string?> _artOf = new(StringComparer.OrdinalIgnoreCase); // 場所 → 印(取れなかった物は null)
    private readonly ConcurrentDictionary<string, byte[]> _artPng = new(StringComparer.Ordinal);

    /// <summary>行の Art の印の中身(PNG)。知らない印は null。</summary>
    public byte[]? ArtPng(string mark) => _artPng.GetValueOrDefault(mark);

    /// <summary>まだ引いていない場所(引いた事にして返す)。_lock の中で呼ぶ。</summary>
    private List<string> NewArts()
    {
        var paths = Icons is null ? [] : _snapshot.Sessions.Select(x => x.ExePath).OfType<string>().Where(p => !_artOf.ContainsKey(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        paths.ForEach(p => _artOf[p] = null);
        return paths;
    }

    private void LoadArts(List<string> paths)
    {
        var got = false;
        foreach (var path in paths)
        {
            if (Icons!.PngFor(path) is not { Length: > 0 and <= DeskHub.MaxButtonArtBytes } png)
            {
                continue;
            }

            var mark = PictureStore.MarkOf(png);
            lock (_lock)
            {
                _artPng[mark] = png;
                _artOf[path] = mark;
            }

            got = true;
        }

        if (got)
        {
            Refresh();
        }
    }

    // ----- 音の高さ(2026-12-22) -----
    private readonly Lock _meterLock = new();
    private IAudioMeter? _meter;
    private AudioSnapshot? _meterFor;

    /// <summary>
    /// 行の Key(全体は MasterKey)ごとの、音量を掛ける前のピーク(0.0〜1.0。同じ exe の中では一番高い物)。読めなければ null。
    /// 口は初めて呼ばれた時に開いて持ち続け、デバイスかセッションが入れ替わったら開き直す。読むのをやめる時は CloseMeter。
    /// COM を何度も呼ぶので、UI のスレッドから呼ばない。
    /// </summary>
    public IReadOnlyDictionary<string, float>? ReadPeaks()
    {
        var snap = _snapshot;
        lock (_meterLock)
        {
            if (!ReferenceEquals(snap, _meterFor)) // 読み直しが来た時だけ見る(失敗した口も、ここでだけ開き直す)
            {
                if (_meter is null || snap.DeviceId != _meterFor?.DeviceId || !snap.Sessions.Select(x => x.Id).SequenceEqual(_meterFor.Sessions.Select(x => x.Id)))
                {
                    _meter?.Dispose();
                    _meter = snap.HasDevice ? _device.OpenMeter() : null;
                }

                _meterFor = snap;
            }

            if (_meter?.Read() is not { } raw)
            {
                _meter?.Dispose();
                _meter = null;
                return null;
            }

            var peaks = new Dictionary<string, float>(StringComparer.Ordinal) { [MasterKey] = raw.GetValueOrDefault("") };
            foreach (var x in snap.Sessions)
            {
                if (KeyOf(x) is { } key)
                {
                    peaks[key] = Math.Max(peaks.GetValueOrDefault(key), raw.GetValueOrDefault(x.Id));
                }
            }

            return peaks;
        }
    }

    /// <summary>音の高さの口を閉じる(何度呼んでもよい。次に ReadPeaks を呼べばまた開く)。</summary>
    public void CloseMeter()
    {
        lock (_meterLock)
        {
            _meter?.Dispose();
            _meter = null;
            _meterFor = null;
        }
    }

    /// <summary>MixerLevels(0x65)の中身: [全体][行の数][行ごと]、高さはどれも 0〜255。読めない間(null)は全部 0。</summary>
    public static byte[] EncodeLevels(IReadOnlyList<MixerRow> rows, IReadOnlyDictionary<string, float>? peaks)
    {
        byte Of(string key) => (byte)Math.Round(Math.Clamp(peaks?.GetValueOrDefault(key) ?? 0f, 0f, 1f) * 255, MidpointRounding.AwayFromZero);
        return [Of(MasterKey), (byte)rows.Count, .. rows.Select(r => Of(r.Key))];
    }

    /// <summary>今の状態を読み直す。Current が変わったら真(DeskHub が MixerState を送る)。</summary>
    public bool Refresh()
    {
        bool changed;
        Func<Settings, Settings>? save;
        MixerPreset? auto;
        List<string> arts;
        bool owed;
        var mic = Mic?.Muted;
        lock (_lock)
        {
            ReadSettled();
            var s = _settings();
            auto = AutoTarget(s);
            ReadOutputs();
            arts = NewArts();
            var next = Build(_snapshot, s, ShownPreset(_snapshot, s), out var all) with
            {
                CanUndo = CanUndo ? true : null,
                CanSave = Save is not null && _snapshot.HasDevice ? true : null,
                Outputs = _outputs.Count == 0 ? null : _outputs.Select(o => new MixerOutputInfo(OutputMark(o.Id), o.Name)).ToList(),
                Output = _snapshot.HasDevice && _outputs.Any(o => o.Id == _snapshot.DeviceId) ? OutputMark(_snapshot.DeviceId) : null,
                Mic = mic is { } off ? new MixerMic(off) : null,
            };
            var json = MessageJson.Serialize(next);
            changed = !json.AsSpan().SequenceEqual(_currentJson); // record の == は一覧の中身を比べないので、送る形の JSON で比べる
            _all = all;
            _current = next;
            _currentJson = json;
            save = Track(_snapshot, s);
            owed = OwedChanged(s);
        }

        if (owed)
        {
            WriteOwed();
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

        if (arts.Count > 0)
        {
            Background(() => LoadArts(arts));
        }

        return changed;
    }

    /// <summary>InputGate を通った MixerSet だけが来る。key が master なら全体、ほかはその exe の全部のセッション。音量は 0〜100 を 0.0〜1.0 に。</summary>
    /// <summary>今の音量と消音(master か exe 名)。デバイスが無い・今は無いアプリなら null。最後の Refresh の物で答える。</summary>
    public (int Volume, bool Muted)? LevelOf(string target) =>
        target == MasterKey ? (HasDevice ? (Current.Master.Volume, Current.Master.Muted) : null)
        : AllRows.FirstOrDefault(r => r.Key == target) is { } row ? (row.Volume, row.Muted) : null;

    public void Apply(MixerSetMsg set)
    {
        if (set.Volume is null && set.Muted is null)
        {
            return; // 契約: 両方が無い物は捨てる
        }

        if (set.Key == MicKey)
        {
            if (set.Muted is { } off && Mic?.SetMuted(off) != true)
            {
                _log("マイク: 消音を切り替えられなかった");
            }

            return;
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
        Build(Originals(snap), _settings(), null, out var rows);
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
        if (new DeviceRef { Id = preset.DeviceId, Name = preset.DeviceName }.In(_device.Outputs()) is not { } target)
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

            var before = ReadCentered(); // つまみで寄せていれば、先に元の音量へ戻す
            var was = LevelsOf(before);
            var snap = before;
            var roles = undoing is null && before.DeviceId != target.Id ? _device.Roles() : null; // 当てる前の役割ごとの既定
            if (snap.DeviceId != target.Id || undoing?.Roles is not null)
            {
                var leaving = undoing?.Target is { } t && t.DeviceId == before.DeviceId ? t : null;
                if (leaving is not null)
                {
                    SetLevels(before, leaving); // 切り替えた先の音量も、当てる前に戻してから離れる(入れられるのは既定の間だけ)
                    ReadSettled(); // つまみの覚えが残っていれば、入った事を確かめてから離れる(離れると確かめられず、設定に残り続ける)
                }

                var switched = (undoing?.Roles is { } back && _device.SetRoles(back)) || _device.SetDefault(target.Id);
                if (!switched || (snap = ReadCentered()).DeviceId != target.Id)
                {
                    if (leaving is not null)
                    {
                        SetLevels(before, was);
                    }

                    _log("プリセット: 既定の再生デバイスを切り替えられなかった");
                    return Reasons.WriteFailed;
                }
            }

            // 音量を入れる前に今のプリセットを替える(同じデバイスの別のプリセットから替えた時、入れた音量が前のプリセットに書き戻されない。
            // 戻す時は当てる前の今のプリセットへ戻す。戻した音量が、当てたばかりのプリセットへ書き戻されない)
            if (undoing is null)
            {
                _undo = before.HasDevice
                    ? new UndoPoint(was, snap.DeviceId == before.DeviceId ? null : LevelsOf(snap), _presetDevice, Clock.NowUs, roles) { Preset = PresetOf(_settings()) }
                    : null;
                Remember(preset.Id, target.Id);
            }
            else
            {
                _undo = null;
                Remember(undoing.Preset?.Id, undoing.PresetDevice);
                // 今の物にすると、そのデバイスの音量が中身へ書き戻される。中身と合わなくなった時は、今の物にしない: 当てた後に人が中身を替えた(上書き・その取り消し・消す・控えに戻す)、
                // 人が先にデバイスを替えたので、そこの音量は当てた物のまま
                if (PresetOf(_settings()) is not { } back || !SameLevels(back, undoing.Preset!) || (undoing.Target?.DeviceId == undoing.PresetDevice && before.DeviceId != undoing.PresetDevice))
                {
                    _presetId = null;
                }
            }

            // 自分で切り替えたデバイスを、自動切り替えの「人が替えた」と取り違えない
            _seenDevice = target.Id;
            _nextDevice = null;

            gen = ++_applyGen;
            missing = SetLevels(snap, preset);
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

    /// <summary>今の既定のデバイスに、全体とアプリの音量・ミュートを入れる。行の無かったアプリを返す。_lock の中で呼ぶ。</summary>
    private List<MixerPresetApp> SetLevels(AudioSnapshot snap, MixerPreset levels)
    {
        _device.SetMaster(levels.MasterVolume / 100f, levels.MasterMuted);
        return ApplyApps(snap, levels.Apps);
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
                _device.SetSession(id, Shared(id, Math.Clamp(app.Volume, 0, 100) / 100f), app.Muted);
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
                    var snap = ReadSettled();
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

    /// <summary>システム音の表示名(言語の設定に合わせる)。</summary>
    public static string SystemName(string language) => Japanese(language) ? "システム音" : "System sounds";

    /// <summary>端末に出す字を日本語にするか。auto は OS の UI の言語が ja なら日本語、それ以外は英語。</summary>
    internal static bool Japanese(string language) => (language == "auto" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : language) == "ja";

    private static string? KeyOf(AudioSessionInfo s) => s.IsSystem ? SystemKey : s.Exe?.ToLowerInvariant();

    private static int Percent(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 100, MidpointRounding.AwayFromZero);

    /// <summary>音が止まってからこの間は「音を出している」側に並べておく(2026-12-22)。曲の間や通知のたびに行が入れ替わると、触る直前に別のアプリのフェーダーになる。</summary>
    public static readonly TimeSpan HeardFor = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, long> _heardAt = new(StringComparer.Ordinal);

    /// <summary>コンストラクタの外では _lock の中で呼ぶ(_heardAt と _artOf を見る)。</summary>
    private MixerStateMsg Build(AudioSnapshot snap, Settings s, string? currentPreset, out IReadOnlyList<MixerAppRow> all)
    {
        var now = Clock.NowUs;
        foreach (var key in snap.Sessions.Where(x => x.Active).Select(KeyOf).OfType<string>())
        {
            _heardAt[key] = now;
        }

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
                var art = g.Select(x => x.ExePath is { } path ? _artOf.GetValueOrDefault(path) : null).FirstOrDefault(m => m is not null);
                return new MixerAppRow(g.Key, name, Percent(first.Volume), g.All(x => x.Muted), g.Any(x => x.Active), pinned.Contains(g.Key), hidden.Contains(g.Key), art);
            })
            .OrderBy(r => r.Pinned ? pinned.IndexOf(r.Key) : int.MaxValue)
            .ThenBy(r => _heardAt.TryGetValue(r.Key, out var at) && now - at < (long)HeardFor.TotalMicroseconds ? 0 : 1)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Key, StringComparer.Ordinal)
            .ToList();
        var rows = all.Where(r => !r.Hidden).Take(MaxRows).Select(r => new MixerRow(r.Key, r.Name, r.Volume, r.Muted, r.Active, r.Art)).ToList();
        return new MixerStateMsg(new MixerMaster(Percent(snap.MasterVolume), snap.MasterMuted), rows,
            Device: snap.DeviceName.Length == 0 ? null : snap.DeviceName, Presets: presets, CurrentPreset: currentPreset);
    }
}
