// 音を鳴らす動作(サウンドボード。2026-12-24、依頼者「ストリームデックとかにある機能も欲しい」)と、鳴っている物の管理。
// 鳴らすのは ISoundPlayer(本物は DeskSlate.Platform の SoundPlayer)。ファイルの場所は PC の設定からだけ引き(INV-4)、手元のドライブの決まった形だけを開く(音の部品は URL も開けてしまう。INV-8)。
// 止める場面: 同じボタンをもう一度(toggle・loop)、全部止めるボタン、非常停止・機能「パネル」のオフ・端末が切れた時(DeskHub)、アプリの終了。ファイルの名前はログに書かない(INV-11)。
using System.Text.Json.Serialization;

namespace DeskSlate.Core;

/// <summary>設定に書く再生デバイス。Id は Core Audio の ID、Name は選んだ時の名前(Bluetooth を組み直すなどで ID が変わった時に、名前で探す)。</summary>
public sealed record DeviceRef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";

    /// <summary>今つながっている物の中から探す。同じ ID が無ければ、同じ名前の物が 1 つだけの時はそれ。</summary>
    public AudioOutput? In(IReadOnlyList<AudioOutput> outputs) =>
        outputs.FirstOrDefault(o => o.Id == Id) ?? (Name.Length > 0 && outputs.Where(o => o.Name == Name).ToList() is [var same] ? same : null);

    /// <summary>手で書いた null を直す。ID も名前も無い物は、選んでいないのと同じ。</summary>
    internal static DeviceRef? Clean(DeviceRef? d) =>
        d is null || (string.IsNullOrEmpty(d.Id) && string.IsNullOrEmpty(d.Name)) ? null : d with { Id = d.Id ?? "", Name = d.Name ?? "" };
}

/// <summary>
/// 音のファイルを鳴らす。Command は play・stopAll(鳴っている音を全部止める。ほかの項目は見ない)。
/// Mode は同じボタンをもう一度押した時の扱い: toggle(止める)・restart(最初から)・overlap(重ねる)・loop(終わりまで来たら最初に戻り、もう一度押すと止める)。
/// </summary>
public sealed record SoundAction : ButtonAction
{
    public static readonly IReadOnlyList<string> Modes = ["toggle", "restart", "overlap", "loop"];

    /// <summary>選べるファイル。中に URL や台本を持てる形(wma・asx・m3u など)は入れない(INV-8)。ogg も入れない: Windows の復号の部品は、拡張を入れてあっても開けなかった(0xC00D36C4)。</summary>
    public static readonly IReadOnlyList<string> Extensions = [".wav", ".mp3", ".m4a", ".aac", ".flac"];

    public string Command { get; init; } = "play";
    public string Path { get; init; } = "";
    public string Mode { get; init; } = "toggle";

    /// <summary>この音だけの音量 1〜100(PC とアプリの音量は動かさない)。</summary>
    public int Volume { get; init; } = 100;

    /// <summary>出す先。無ければ既定の再生デバイス。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceRef? Output { get; init; }

    /// <summary>もう 1 つの出す先(仮想の音声ケーブルに流して通話の相手にも聞かせる、など)。無ければ 1 か所だけ。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceRef? Output2 { get; init; }

    [JsonIgnore]
    public override Operation Op => Operation.ButtonSound;

    public override ButtonAction Normalize() => this with
    {
        Command = Command ?? "",
        Path = Path ?? "",
        Mode = Mode ?? "",
        Output = DeviceRef.Clean(Output),
        Output2 = DeviceRef.Clean(Output2),
    };

    /// <summary>ファイルの先頭 12 バイトが、選べる形の音か(拡張子だけを変えた URL の一覧などを、音の部品へ渡さない)。</summary>
    public static bool LooksLikeSound(ReadOnlySpan<byte> head) =>
        head.Length >= 12
        && ((head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WAVE"u8))
            || head[4..8].SequenceEqual("ftyp"u8)
            || head[..4].SequenceEqual("fLaC"u8)
            || head[..3].SequenceEqual("ID3"u8)
            || (head[0] == 0xFF && (head[1] & 0xE0) == 0xE0)); // 札の無い MP3 と AAC(ADTS)の枠の頭
}

/// <param name="Gain">この音に掛ける大きさ(0.0〜1.0)。デバイスとアプリの音量は動かさない。</param>
/// <param name="Loop">終わりまで来たら最初に戻る。</param>
/// <param name="DeviceId">鳴らす再生デバイスの Core Audio の ID。null は既定(鳴っている間に既定が替わったら付いていく)。</param>
public sealed record SoundRequest(string Path, float Gain, bool Loop, string? DeviceId);

/// <summary>鳴っている音 1 つ。Dispose で止める(もう終わっていてもよい)。</summary>
public interface ISoundVoice : IDisposable
{
    /// <summary>終わりまでの残り(1 回分。くり返しの間は見ない)。分からなければ 0。</summary>
    TimeSpan Left { get; }
}

/// <summary>音のファイルを 1 つのデバイスへ鳴らす口(Platform)。最初に鳴らすまで、音のデバイスにも音の部品にも触らない。</summary>
public interface ISoundPlayer
{
    /// <summary>鳴らし始める。音のファイルでない・開けない・鳴らせないなら null。ended は、最後まで鳴ったか途中で鳴らせなくなった時に呼ぶ(中で Dispose するので、鳴らしているスレッドからは呼ばない。Dispose の後は呼んでも無視される)。</summary>
    ISoundVoice? Play(SoundRequest request, Action ended);
}

/// <summary>
/// 鳴っている音をボタンごとに覚える。Press は押下の実行器から(UI でも受け取りでもないスレッドで。ファイルを開く間だけ待つ)。
/// 押した時点で一覧に入れ、それからファイルを開く。開いている間に止められた(一覧から消えた)物は、開き終わっても鳴らさない。
/// </summary>
/// <param name="audio">出す先を選んだ音の時だけ読む(つながっている再生デバイスと、今の既定)。</param>
public sealed class SoundBoard(ISoundPlayer player, IAudioDevice audio)
{
    /// <summary>同時に鳴らす数。超えたら、いちばん前に押した物を止める(重ねるボタンの連打)。</summary>
    public const int MaxSounds = 8;

    private readonly Lock _lock = new();
    private readonly List<Playing> _playing = []; // 押した順。開いている途中の物も入る

    private sealed class Playing(string buttonId, string path, string mode)
    {
        public string ButtonId { get; } = buttonId;
        public string Path { get; } = path;
        public string Mode { get; } = mode;
        public List<ISoundVoice> Voices { get; } = [];

        /// <summary>まだ終わっていない出す先の数(_lock の中で読み書きする)。</summary>
        public int Going { get; set; }
    }

    /// <summary>鳴り始めた・終わった・止めた(別のスレッドからも来る)。</summary>
    public event Action? Changed;

    /// <summary>ボタンを押した。うまくいけば(止めるだけの時と、開いている間に止められた時も)null、ファイルか出す先が無ければ not_found、鳴らせなければ launch_failed。</summary>
    /// <param name="refused">鳴らす直前に見る門番(断る理由。よければ null)。一覧に入れた後に見るので、非常停止などを入れてから StopAll を呼べば、すれ違って鳴り出す物は無い。</param>
    public string? Press(string buttonId, SoundAction a, Func<string?>? refused = null)
    {
        if (PanelRules.CheckSound(a) is not null)
        {
            return Reasons.NotFound; // 手で直した設定などの歯止め
        }

        if (a.Command == "stopAll")
        {
            StopAll();
            return null;
        }

        List<Playing> mine;
        Playing? item = null;
        lock (_lock)
        {
            mine = a.Mode == "overlap" ? [] : _playing.FindAll(p => p.ButtonId == buttonId && p.Path == a.Path);
            if (mine.Count == 0 || a.Mode == "restart")
            {
                _playing.Add(item = new Playing(buttonId, a.Path, a.Mode));
            }
        }

        Stop(mine.Contains);
        if (item is null || (refused?.Invoke() ?? Open(item, a)) is not { } reason)
        {
            return null;
        }

        Stop(p => p == item); // 半分だけ鳴らさない
        return reason;
    }

    /// <summary>
    /// 「どれか 1 つ」(MultiAction.Random)を押した時: 前に選んだ音がまだ鳴っていれば止める(「重ねる」の音はそのまま)。
    /// 真なら、もう一度押すと止まる音だったので、次の物は選ばない。
    /// </summary>
    public bool Again(string buttonId, MultiAction any) =>
        Stop(p => p.ButtonId == buttonId && p.Mode != "overlap" && any.Steps.Any(s => s.Action is SoundAction a && a.Path == p.Path)).Exists(p => p.Mode != "restart");

    public void StopAll() => Stop(_ => true);

    /// <summary>このボタンが鳴らしている音を全部止める。</summary>
    public void Stop(string buttonId) => Stop(p => p.ButtonId == buttonId);

    /// <summary>パネルから消えた音を止める(ボタンを消した・別の動作や別のファイルや別の押し方にした。押して止める物が無くなるので)。</summary>
    public void Keep(Panel panel) => Stop(p => panel.Find(p.ButtonId)?.Button is not { } b
        || !new[] { b.Action, b.LongAction }.OfType<ButtonAction>().SelectMany(a => a.Parts())
            .Any(a => (a is SoundAction s && s.Path == p.Path && s.Mode == p.Mode) || (a is TimerAction t && t.Sound == p.Path)));

    /// <summary>このボタンが鳴らしている音の残り(いちばん長い物)。鳴っていなければ null、くり返しは Timeout.InfiniteTimeSpan。</summary>
    public TimeSpan? LeftOf(string buttonId)
    {
        lock (_lock)
        {
            var mine = _playing.FindAll(p => p.ButtonId == buttonId && p.Voices.Count > 0);
            return mine.Count == 0 ? null : mine.Exists(p => p.Mode == "loop") ? Timeout.InfiniteTimeSpan : mine.SelectMany(p => p.Voices).Max(v => v.Left);
        }
    }

    // ファイルを開いて鳴らし始める。断る時は、呼んだ側が item を片付ける
    private string? Open(Playing item, SoundAction a)
    {
        if (!File.Exists(a.Path) || Targets(a) is not { } targets)
        {
            return Reasons.NotFound;
        }

        lock (_lock)
        {
            item.Going = targets.Count;
        }

        foreach (var device in targets)
        {
            if (player.Play(new SoundRequest(a.Path, a.Volume / 100f, a.Mode == "loop", device), () => Ended(item)) is not { } voice)
            {
                return Reasons.LaunchFailed;
            }

            bool on;
            lock (_lock)
            {
                if (on = _playing.Contains(item))
                {
                    item.Voices.Add(voice);
                }
            }

            if (!on) // 開いている間に止められた・もう終わった(とても短い)
            {
                voice.Dispose();
                return null;
            }
        }

        List<Playing> old;
        lock (_lock)
        {
            old = [.. _playing.Take(_playing.Count - MaxSounds)];
        }

        Stop(old.Contains);
        Changed?.Invoke();
        return null;
    }

    // 出す先の ID。選んだ物がつながっていなければ null(既定へ勝手に鳴らさない: 通話の相手だけに聞かせるつもりの音が、部屋に流れる)
    private List<string?>? Targets(SoundAction a)
    {
        var now = a.Output is null && a.Output2 is null ? [] : audio.Outputs();
        List<string?> ids = [];
        foreach (var d in a.Output2 is null ? [a.Output] : new[] { a.Output, a.Output2 })
        {
            var id = d?.In(now)?.Id;
            if (d is not null && id is null)
            {
                return null;
            }

            ids.Add(id);
        }

        // 1 つ目が既定のままで、2 つ目に選んだ物が今の既定なら 1 回(同じ所で二重に鳴らさない)
        return ids is [null, { } second] && second == audio.Read().DeviceId ? [null] : ids.Distinct().ToList();
    }

    private void Ended(Playing item)
    {
        lock (_lock)
        {
            if (--item.Going > 0)
            {
                return;
            }
        }

        Stop(p => p == item); // 鳴り終わった物の部品も放す
    }

    // 錠の外で止める: 止める側は鳴らしているスレッドの終わりを待つことがあり、そのスレッドは Ended で錠を待つ
    private List<Playing> Stop(Predicate<Playing> which)
    {
        List<Playing> gone;
        lock (_lock)
        {
            gone = _playing.FindAll(which);
            _playing.RemoveAll(gone.Contains);
        }

        if (gone.Count > 0)
        {
            gone.ForEach(p => p.Voices.ForEach(v => v.Dispose()));
            Changed?.Invoke();
        }

        return gone;
    }
}
