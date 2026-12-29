// 声とゲームの音のつまみ(2026-12-26): 1 つのつまみで、声のアプリとほかの音のどちらかへ寄せる。下げるだけで、元の音量より上げない。全体・マイク・消音には触らない。
// いちばん大事なのは、下げた分を必ず返す事: 元の音量を設定(mixerOwed)に書いてから下げ、真ん中に戻した時・終える時・落ちた後の起動・閉じていたアプリが現れた時・そのデバイスが既定に戻った時に返す。
// Windows は音量を、デバイス・アプリ・アプリが付けたセッションの番号の組(AudioSessionInfo.Unit)ごとに 1 つ、最後に替わった物だけを覚え、開き直したアプリは下げた後の音量で現れる。それを元の音量と思わない(思うと、開き直すたびに小さくなる)。
namespace DeskSlate.Core;

/// <summary>
/// つまみで下げて、まだ返していない 1 つ(設定 mixerOwed)。Key は exe 名と、Windows が音量を覚える単位の印(MixerService.UnitOf)、Volume は返す音量 0.0〜1.0。
/// Session は、同じアプリの 2 つを違う音量で鳴らしている時に、どちらの物かを見分ける印(それ以外は null)。
/// </summary>
public sealed record OwedVolume(string DeviceId, string Key, float Volume, string? Session = null)
{
    internal (string DeviceId, string Key) Row => (DeviceId, Key);

    public const int Max = 128;

    /// <summary>壊れた物と、同じ物の 2 つ目を捨て、範囲と数に収める。1 つも無ければ null。設定とメモリの両方がこれを通る(食い違うと、読むたびに書き直してしまう)。</summary>
    public static IReadOnlyList<OwedVolume>? Clean(IEnumerable<OwedVolume>? list)
    {
        var clean = (list ?? []).Where(o => o is { DeviceId.Length: > 0, Key.Length: > 0 } && float.IsFinite(o.Volume))
            .Select(o => o with { Volume = Math.Clamp(o.Volume, 0f, 1f) })
            .Distinct().Take(Max).ToList();
        return clean.Count == 0 ? null : clean;
    }
}

public sealed partial class MixerService
{
    private sealed record Lean(string Voice, int Pos, string DeviceId);

    /// <summary>
    /// 下げて、まだ返し終えていない 1 つのセッション。Original は割合を掛ける元、Top は越えない音量: 寄せ始めた時の音量(Home)と、人が最後に決めた音量の、大きい方。寄せている間に人が上げた物は、割り戻した Original が Top を超える事がある
    /// (2% まで下がっている時に 10% へ上げると 250%。そのまま真ん中に戻すと、いきなり 100% で鳴る)。上げ過ぎて下げ直した時の、途中の大きい音量は覚えない。
    /// </summary>
    private sealed class Held((string DeviceId, string Key) row, string? session, float home)
    {
        public (string DeviceId, string Key) Row => row;

        /// <summary>どのセッションの物か(Id の印)。前の起動の分で、書いてなければ null。</summary>
        public string? Session => session;

        public float Original { get; set; } = home;
        public float Home { get; private set; } = home;
        public float Top { get; set; } = home;

        /// <summary>今の割合。まだ何も入れていなければ null。</summary>
        public float? Share { get; set; }

        /// <summary>その割合で入れた音量(まだ何も入れていなければ、読んだ音量)。前の起動の分で、まだ見ていなければ -1。</summary>
        public float Want { get; set; } = -1;

        /// <summary>入れる直前に読んだ音量。入ったと確かめたら null(その後の読みで null でなければ、入らなかった)。</summary>
        public float? Before { get; set; }

        /// <summary>一覧に居ないと分かった時刻(前の起動の分は、ずっと前から)。居れば null。</summary>
        public long? GoneUs { get; set; } = long.MinValue;

        /// <summary>前の読みには居なくて、同じ番号でまた現れた。音量は Windows の覚え(もう片方に入れたばかりの物かもしれない)なので、違っていても人が変えたとは見ず、新しく現れた物と同じに扱う。</summary>
        public bool Again { get; set; }

        /// <summary>
        /// 音量が最後に替わったのは、これかもしれない(前の起動の分は、どれか分からないので全部)。Windows の覚えはこの音量で、次に現れる物もこの音量で現れる。閉じていても、これが下がったままなら、まだ返し終えていない。
        /// </summary>
        public bool Last { get; set; } = true;

        /// <summary>元の音量で鳴っていると確かめた(元が 0 の物と、人が元より大きくした物も)。</summary>
        public bool Back => Before is null && Want >= At(1);

        public float At(float share) => Math.Min(Top, Original * share);

        public void Reset(float volume) => Original = Home = Top = volume;
    }

    /// <summary>声のアプリがこの間ずっと居なければ、終えたと見て真ん中に戻す。通話の部屋を移る時や、1 回だけ読めなかった時に、下げていた音がいきなり元の大きさで鳴らないように。</summary>
    public static readonly TimeSpan VoiceGrace = TimeSpan.FromSeconds(3);

    private volatile Lean? _lean; // 真ん中なら null
    private long? _voiceGoneUs; // 寄せている声のアプリが、一覧に居ないと分かった時刻。居れば null
    private volatile IReadOnlyList<OwedVolume>? _owed; // 返していない分。動いている間は、設定よりこちらが正(設定は、画面の保存で丸ごと置き換わる事がある)
    private volatile bool _waits; // 元の音量がまだ設定に無くて、下げるのを待っている行がある
    private int _saving; // 返していない分を、今、設定に書いている数。0 になるまでは、設定に載っていても書き終えたと見ない
    private readonly List<Held> _held; // 返していない分の中身(古い順)。_lock の中で触る。外から見るのと設定に書くのは、ここから作った _owed
    private long? _movedUs; // つまみか人が最後に音量を動かした時刻
    private bool _closed;
    private volatile bool _returning; // 真ん中に戻した後、今のデバイスの物が戻るのと、つまみが止まるのを待っている
    private static readonly string? Own = Path.GetFileName(Environment.ProcessPath)?.ToLowerInvariant();

    /// <summary>今の設定をファイルに書けていない間は真(App は DeskHub.SaveFailed。DeskHub が書き直し続ける)。その間は、新しい行を下げない(落ちた時に返せない)。</summary>
    public Func<bool>? Unsaved { get; init; }

    /// <summary>つまみで寄せている間は真(PC の画面の 1 行と、見回り)。</summary>
    public bool Leaning => _lean is not null;

    /// <summary>寄せている間と、真ん中に戻してから返し終えるまでは真(見回りは 1 秒ごと)。返した行が設定に残っている間に、人が下げてから落ちると、次の起動で上げてしまうので、長引かせない。</summary>
    public bool Restless => Leaning || _returning;

    /// <summary>返していない音量がある間(閉じていたアプリや元のデバイスが現れるのを、見回りが待つ)と、返し終えた分がまだ設定に残っている間は真。</summary>
    public bool Owes => _owed is not null || _settings().MixerOwed is not null;

    private bool Still => _movedUs is not { } at || Clock.NowUs - at >= (long)LevelSettle.TotalMicroseconds;

    /// <summary>今の設定が、もうファイルにあるか(書いている最中でも、書けていない間でもない)。</summary>
    private bool Written => Volatile.Read(ref _saving) == 0 && Unsaved?.Invoke() != true;

    /// <summary>つまみの位置 0〜100(50 が真ん中、100 が声だけ、0 がほかの音だけ)。声のアプリが今は無ければ null(寄せている間は、終えたと見るまで位置のまま)。</summary>
    public int? BalanceOf(string voice) => _lean is { } l && l.Voice == voice ? l.Pos : LevelOf(voice) is null ? null : 50;

    /// <summary>つまみを動かす。別の声のアプリへ寄せていたら、そちらは真ん中に戻る。成功なら null、今は動かせなければ not_found。</summary>
    public string? Balance(string voice, int pos)
    {
        lock (_lock)
        {
            if (_closed || BalanceOf(voice) is null || (pos != 50 && !Reachable(_settings(), voice)))
            {
                return Reasons.NotFound;
            }

            _lean = pos == 50 ? null : new(voice, Math.Clamp(pos, 0, 100), _lean?.DeviceId ?? _snapshot.DeviceId); // 寄せている間は、音の口を読めなかった時も、寄せ始めたデバイスのまま
            _movedUs = Clock.NowUs;
        }

        Refresh();
        if (_waits)
        {
            Refresh(); // 今ので元の音量を設定に書いたので、下げる
        }

        return null;
    }

    /// <summary>真ん中に戻す(PC の画面のボタン)。</summary>
    public void Center()
    {
        lock (_lock)
        {
            _lean = null;
            _movedUs = null; // つまみと違って続けては動かないので、返し終えた分を、待たずに設定から消す
        }

        Refresh();
    }

    /// <summary>アプリを終える時: 元の音量に戻し、以後は寄せない。</summary>
    public void Close()
    {
        lock (_lock)
        {
            _closed = true;
            if (!Owes)
            {
                return;
            }

            ReadCentered();
        }

        Refresh();
    }

    /// <summary>端末から、この声のアプリのつまみを動かせるか。動かせなくなったら真ん中に戻す(誰も戻せないまま下がり続けない)。非常停止は見ない(その間は動かせないだけで、位置は残す)。</summary>
    private static bool Reachable(Settings s, string voice) =>
        s.Features.Panel && s.Panel.Pages.SelectMany(p => p.Buttons).Any(b => b.Action is AudioAction { Command: "balance" } a && a.Target == voice && PanelRules.CheckAudio(a) is null);

    /// <summary>
    /// 元の音量を覚える単位: exe 名と、Windows がその音量を覚える単位の印。名前や場所だけでまとめると、名前が同じ別の物(Game.exe・javaw.exe)や、1 つのアプリが分けている別の音(通話と知らせ)が、
    /// 覚えを使い切って本人に返せなくなったり、相手の音量まで上がったりする。単位には利用者のフォルダの名前が入りうるので、そのままは設定に書かない。下げない物は null: 名前の取れない物と、自分の鳴らす音(声だけに寄せている間も、タイマーの終わりの音は聞こえないと困る)。
    /// </summary>
    private static string? UnitOf(AudioSessionInfo x) => KeyOf(x) is not { } key || key == Own ? null : x.Unit is { } unit ? $"{key}|{OutputMark(unit.ToLowerInvariant())}" : key;

    /// <summary>真ん中に戻し、返せる物を返し終えてから読む(プリセットを当てる・出力先を替える・終える前)。_lock の中で呼ぶ。</summary>
    private AudioSnapshot ReadCentered()
    {
        _lean = null;
        var snap = ReadSettled();
        _movedUs = null; // 返し終えた事は、動きが止まるのを待たずに、次の Refresh で設定へ書く
        return snap;
    }

    /// <summary>音の口を読み、寄せている分と返す分を合わせた後の状態を返す。入れたら読み直す(入れた値でなく、入った値だけを先へ渡す)。_lock の中で呼ぶ。</summary>
    private AudioSnapshot ReadSettled()
    {
        var snap = _device.Read();
        for (var i = 0; Settle(snap, _settings()) && i < 2; i++)
        {
            snap = _device.Read();
        }

        return _snapshot = snap; // 読んだ状態と覚えは、いつも一緒に替える(返し終えて忘れたのに、下げた音量の状態が残っていると、それを保存してしまう)
    }

    /// <summary>読んだ状態に、寄せている分を入れ、返す分を返す。1 つでも入れたら真。</summary>
    private bool Settle(AudioSnapshot snap, Settings s)
    {
        _voiceGoneUs = _lean is not { } now || snap.Sessions.Any(x => KeyOf(x) == now.Voice) ? null : _voiceGoneUs ?? Clock.NowUs;
        if (_lean is { } l && (_closed || (snap.HasDevice && l.DeviceId != snap.DeviceId) || _voiceGoneUs <= Clock.NowUs - (long)VoiceGrace.TotalMicroseconds || !Reachable(s, l.Voice)))
        {
            _lean = null;
            _log("つまみ: 寄せられなくなったので、真ん中に戻した");
        }

        _waits = false;
        if (_lean is null && _held.Count == 0)
        {
            return false; // ふだんはここで終わる
        }

        var (lean, set) = (_lean, false);
        var rows = snap.Sessions.Select(x => (Info: x, Mark: OutputMark(x.Id))).GroupBy(x => UnitOf(x.Info)).Where(r => r.Key is not null).ToList();
        var marks = rows.SelectMany(r => r).Select(x => x.Mark).ToHashSet(StringComparer.Ordinal);
        foreach (var h in _held.Where(h => h.Row.DeviceId == snap.DeviceId))
        {
            var here = marks.Contains(h.Session!);
            (h.Again, h.GoneUs) = (here && h is { GoneUs: not null, Want: >= 0 }, here ? null : h.GoneUs ?? Clock.NowUs);
        }

        _held.RemoveAll(h => h.Row.DeviceId == snap.DeviceId && !h.Last && Gone(h));
        HashSet<(string, string)> low = []; // 今、下げる側の行
        foreach (var row in rows)
        {
            var at = (snap.DeviceId, row.Key!);
            var share = lean is null ? 1f : Math.Min(1f, (KeyOf(row.First().Info) == lean.Voice ? lean.Pos : 100 - lean.Pos) / 50f);
            var known = _held.Where(h => h.Row == at).ToList();
            if (known.Count == 0 && share >= 1)
            {
                continue; // 下げない物は覚えない: 書いておくと、DeskSlate の居ない間に人が小さくした音量を、次の起動で上げてしまう
            }

            if (!Room(row.Count() - known.Count) && known.Count == 0)
            {
                continue; // 覚えられない物は下げない(返せなくなる)
            }

            if (share < 1)
            {
                low.Add(at);
            }

            var mine = row.Select(x => (x.Info, Held: See(at, known, x.Info, x.Mark))).ToList();
            var ready = Save is null || (Written && _held.Where(h => h.Row == at).All(h => s.MixerOwed?.Any(o => o.Row == at && o.Volume == h.At(1)) == true)); // この行の元の音量が、もう全部書いてある
            foreach (var (x, h) in mine)
            {
                var to = ready || h.Share < 1 ? share : 1;
                _waits |= to > share;
                var want = to == h.Share ? h.Want : h.At(to);
                var put = want != x.Volume && (want != h.Want || h.Before is not null);
                if (put)
                {
                    _device.SetSession(x.Id, want, null);
                    (set, h.Last) = (true, true); // 入ったかは、読み直して確かめる(See)。それまでは、前の物も Windows の覚えかもしれない
                }

                (h.Share, h.Want, h.Before) = (to, want, put ? x.Volume : null);
            }
        }

        if (Still) // 返し終えた行を忘れる。つまみが止まってから(真ん中を通るたびに書かない)
        {
            var paid = _held.GroupBy(h => h.Row).Where(r => !low.Contains(r.Key) && r.All(h => h.Back)).Select(r => r.Key).ToHashSet();
            _held.RemoveAll(h => paid.Contains(h.Row));
        }

        // どれの物かは、同じ行に違う音量がある時だけ書く(無くても返せる間は、鳴る物が替わるたびに書かない)
        _owed = OwedVolume.Clean(_held.GroupBy(h => h.Row).SelectMany(r => r.Select(h => new OwedVolume(h.Row.DeviceId, h.Row.Key, h.At(1), r.All(o => o.At(1) == h.At(1)) ? null : h.Session))));
        _returning = lean is null && _held.Any(h => !Gone(h) && h.Row.DeviceId == snap.DeviceId);
        return set;

        // 更新で場所が替わったアプリなど、二度と現れない行が溜まる。溜まったまま新しい行を断ると、つまみが効かなくなって直しようも無いので、今は鳴っていない物を古い順に忘れる(別のデバイスで下げたまま鳴っている物は、戻った時に返すので残す)
        bool Room(int count)
        {
            while (_held.Count + count > OwedVolume.Max)
            {
                if (_held.Find(h => (h.Row.DeviceId != snap.DeviceId || rows.All(r => r.Key != h.Row.Key)) && _held.All(o => o.Row != h.Row || Gone(o))) is not { Row: var old })
                {
                    return false;
                }

                _held.RemoveAll(h => h.Row == old);
                _log($"つまみ: 返していない音量が {OwedVolume.Max} 個に達したので、いちばん古い物を忘れた");
            }

            return true;
        }
    }

    /// <summary>読んだセッションを、覚え(known はこの行の、読む前の物)と突き合わせる。初めて見る物は、元の音量を決めて足す。</summary>
    private Held See((string DeviceId, string Key) at, List<Held> known, AudioSessionInfo x, string mark)
    {
        var h = known.Find(h => h.Session == mark);
        List<Held> from = h is null || (h.Again && h.At(1) < x.Volume) ? known : [h];
        if (h is null)
        {
            _held.Add(h = new(at, mark, x.Volume));
            Latest(h);
        }

        if (h.Want < 0 || (h.Again && !Near(x.Volume, h.Want) && !(h.Before is { } was && Near(x.Volume, was))))
        {
            // 元は、覚えのうち、今の音量より小さくない、いちばん小さい物(うちは下げるだけなので、元が今より小さい事は無い。どれの物か分からない時は、元より大きく鳴らさない側にする)。
            // 今の音量がどれよりも大きければ、人かアプリが上げた物で、それが元になる。下げるのは書いてから
            h.Reset(from.Select(k => k.At(1)).Where(v => v >= x.Volume).DefaultIfEmpty(x.Volume).Min());
            (h.Want, h.Before, h.Share) = (x.Volume, null, null);
        }
        else if (!Near(x.Volume, h.Want) && !(h.Before is { } b && Near(x.Volume, b))) // 入れた値でも、入れる前の値(入らなかった)でもない: 人が変えた
        {
            h.Original = h.Share is > 0 and var share ? x.Volume / share : x.Volume;
            h.Top = Math.Max(h.Home, x.Volume);
            (h.Want, h.Before) = (x.Volume, null);
            Latest(h);
            _movedUs = Clock.NowUs;
        }
        else if (h.Before is { } old && Math.Abs(x.Volume - h.Want) <= Math.Abs(x.Volume - old)) // 入った(入れる前の値の方に近ければ、入らなかった)
        {
            h.Before = null;
            Latest(h);
        }

        h.GoneUs = null;
        return h;
    }

    /// <summary>閉じた(前の起動の分なら、まだ現れていない)。本物の読みは、読めなかったセッションを 1 つずつ飛ばすので、続けて居なくて初めてそう見る。</summary>
    private bool Gone(Held h) => h.GoneUs <= Clock.NowUs - (long)LevelSettle.TotalMicroseconds;

    /// <summary>
    /// この単位の Windows の覚えは、この音量になった。もう片方が下がったまま閉じていても、その音量ではもう現れないので、忘れる(次の読みまで残すと、設定に書いた後で落ちた時に残り続ける)。
    /// </summary>
    private void Latest(Held h)
    {
        foreach (var other in _held.Where(o => o.Row == h.Row))
        {
            other.Last = other == h;
        }

        _held.RemoveAll(o => o.Row == h.Row && !o.Last && Gone(o));
    }

    // 人が変えたと見る幅。Windows の音量は 1% きざみ
    private static bool Near(float a, float b) => Math.Abs(a - b) < 0.005f;

    /// <summary>返していない分を設定に書く時か: 下げるのを待っている行と、設定に無い行があればすぐ、減った分と人が変えた分は、動きが止まってから。_lock の中で呼ぶ。</summary>
    private bool OwedChanged(Settings s) => Save is not null
        && ((_waits && Written) // 書けない間は、書き直す側に任せる(ここからも書くと、つまみが動くたびに失敗する)
            || _owed?.Any(o => s.MixerOwed?.Any(x => x.Row == o.Row) != true) == true
            || (Still && !(_owed ?? []).ToHashSet().SetEquals(s.MixerOwed ?? []))); // 並びだけが替わっても書かない

    /// <summary>_lock の外で呼ぶ(Refresh の保存と同じ)。</summary>
    private void WriteOwed()
    {
        Interlocked.Increment(ref _saving);
        try
        {
            _ = Save!(s => s with { MixerOwed = _owed }); // 待たなくても、戻った時には 1 回書いてある(DeskHub.UpdateAsync は、先にファイルへ書いてから端末へ送る)
        }
        finally
        {
            Interlocked.Decrement(ref _saving);
        }
    }

    /// <summary>このセッションの覚え。下げていなければ null。</summary>
    private Held? Of(string id)
    {
        if (_held.Count == 0)
        {
            return null;
        }

        var mark = OutputMark(id);
        return _held.Find(h => h.Session == mark);
    }

    /// <summary>下げる前の音量で見た状態(保存するプリセットと「元に戻す」の控え)。_lock の中で呼ぶ。</summary>
    private AudioSnapshot Originals(AudioSnapshot snap) =>
        snap with { Sessions = [.. snap.Sessions.Select(x => Of(x.Id) is { } h ? x with { Volume = h.At(1) } : x)] };

    /// <summary>今のプリセットへ書き戻してよいか(寄せている間と、まだ返っていない行がある間は、下げた音量を保存してしまう)。_lock の中で呼ぶ。</summary>
    private bool Untouched(AudioSnapshot snap) => _lean is null && snap.Sessions.All(x => Of(x.Id) is not { Back: false });

    /// <summary>プリセットの音量を入れるセッションが寄せている間の物なら、その音量を元として覚え、割合を掛けた物を返す。_lock の中で呼ぶ。</summary>
    private float Shared(string id, float volume)
    {
        if (Of(id) is not { } h)
        {
            return volume;
        }

        h.Reset(volume);
        (h.Before, h.Want) = (h.Before ?? h.Want, volume * h.Share!.Value); // 読んだ物は、もう突き合わせてある(ReadSettled)。入れるのは呼んだ側で、入ったかは次の読みで確かめる
        return h.Want;
    }
}
