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
        _current = Build(_snapshot, settings(), out _all);
        _currentJson = MessageJson.Serialize(_current);
    }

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
        lock (_lock)
        {
            _snapshot = _device.Read();
            var next = Build(_snapshot, _settings(), out _all);
            var json = MessageJson.Serialize(next);
            changed = !json.AsSpan().SequenceEqual(_currentJson); // record の == は一覧の中身を比べないので、送る形の JSON で比べる
            _current = next;
            _currentJson = json;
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

            return new MixerPreset
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Name = MixerPresetLimits.Trim(name.Trim()),
                DeviceId = _snapshot.DeviceId,
                DeviceName = _snapshot.DeviceName,
                MasterVolume = Percent(_snapshot.MasterVolume),
                MasterMuted = _snapshot.MasterMuted,
                Apps = _all.Take(MixerPresetLimits.MaxApps).Select(r => new MixerPresetApp { Key = r.Key, Volume = r.Volume, Muted = r.Muted }).ToList(),
            };
        }
    }

    /// <summary>
    /// プリセットを当てる: デバイスを ID で(無ければ同じ名前が 1 つだけの時その名前で)探し、既定でなければ切り替えてから、全体とアプリの音量・ミュートを入れる。
    /// 成功なら null、デバイスが無ければ not_found、切り替えられなければ write_failed(この時は何も変えていない)。
    /// 行がまだ無いアプリ(切り替え直後で音が移っていない)は、retryDelays の後に当て直す(その間に既定が変わったらやめる)。
    /// </summary>
    public string? ApplyPreset(MixerPreset preset)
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
        lock (_lock)
        {
            var snap = _device.Read();
            if (snap.DeviceId != target.Id)
            {
                if (!_device.SetDefault(target.Id) || (snap = _device.Read()).DeviceId != target.Id)
                {
                    _log("プリセット: 既定の再生デバイスを切り替えられなかった");
                    return Reasons.WriteFailed;
                }
            }

            _device.SetMaster(preset.MasterVolume / 100f, preset.MasterMuted);
            missing = ApplyApps(snap, preset.Apps);
        }

        _log($"プリセット: 当てた(アプリ {(preset.Apps.Count - missing.Count).ToString(CultureInfo.InvariantCulture)}/{preset.Apps.Count.ToString(CultureInfo.InvariantCulture)})");
        if (missing.Count > 0 && _retryDelays.Count > 0)
        {
            _ = RetryAsync(target.Id, missing);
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
    private async Task RetryAsync(string deviceId, List<MixerPresetApp> missing)
    {
        foreach (var delay in _retryDelays)
        {
            await Task.Delay(delay).ConfigureAwait(false);
            lock (_lock)
            {
                var snap = _device.Read();
                if (snap.DeviceId != deviceId)
                {
                    return; // 人が別のデバイスへ切り替えた
                }

                missing = ApplyApps(snap, missing);
            }

            if (missing.Count == 0)
            {
                break;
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

    private static MixerStateMsg Build(AudioSnapshot snap, Settings s, out IReadOnlyList<MixerAppRow> all)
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
            Device: snap.DeviceName.Length == 0 ? null : snap.DeviceName, Presets: presets);
    }
}
