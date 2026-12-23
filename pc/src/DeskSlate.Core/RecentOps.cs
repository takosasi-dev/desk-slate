// 端末から来た操作の結果を、メモリの中だけに新しい順で 50 件持つ(PC の「状態」の画面の「最近の操作」)。ログにもファイルにも書かない(INV-11)。
// 続けて来た同じ物は 1 件にまとめて回数を数える(フェーダーを動かすと 1 秒に 10 件以上来る)。
// 持つのは種類・PC の側の名前・結果だけ。読んだ文字・打った文・クリップボード・写真・曲名・スクリプトの出力は受け取らない。
namespace DeskSlate.Core;

/// <summary>最近の操作の種類の名前。画面の文は Recent_&lt;名前&gt;、ボタンだけは Kind_&lt;動作の種類&gt;。</summary>
public static class RecentKinds
{
    /// <summary>ボタンの種類の頭。後ろに動作の種類(open・keys・script …、分からなければ unknown)が付く。</summary>
    public const string Button = "button_";

    public const string ConnectedUsb = "connected_usb";
    public const string ConnectedLan = "connected_lan";
    public const string Disconnected = "disconnected";
    public const string PanicOn = "panic_on";
    public const string PanicOff = "panic_off";
    public const string MasterVolume = "master_volume";
    public const string MasterMute = "master_mute";
    public const string MasterUnmute = "master_unmute";
    public const string Volume = "volume";
    public const string Mute = "mute";
    public const string Unmute = "unmute";
    public const string MicMute = "mic_mute";
    public const string MicUnmute = "mic_unmute";
    public const string Preset = "preset";
    public const string PresetUndo = "preset_undo";
    public const string PresetSave = "preset_save";
    public const string Output = "output";
    public const string Scan = "scan";
    public const string Photo = "photo";
    public const string Text = "text";
    public const string ClipboardSet = "clip_set";
    public const string ClipboardGet = "clip_get";
    public const string Media = "media";
}

/// <summary>最近の操作 1 件。</summary>
/// <param name="Id">1 件ごとの番号。まとめても変わらない(画面が行を作り直さずに書き換えるため)。</param>
/// <param name="At">いちばん新しい 1 回の時刻。</param>
/// <param name="Name">ボタンのラベル・アプリの行・プリセット・出力先・端末の名前。無ければ null。</param>
/// <param name="Result">RecentOps.Ok か仕様書 §9.3 の reason。切れた時だけは切れた理由(RecentOps.Cut*)。</param>
/// <param name="ExitCode">スクリプトの終了コード(Result が exit_code の時だけ)。</param>
/// <param name="Count">まとめた回数。</param>
public sealed record RecentOp(long Id, DateTimeOffset At, string Kind, string? Name, string Result, int? ExitCode, int Count);

public sealed class RecentOps(IClock clock)
{
    public const int Max = 50;
    public const string Ok = "ok";

    /// <summary>切れた理由: PC の画面の「切断」・「解除」・接続の設定を変えた・それ以外(端末が閉じたか、届かなくなった)。</summary>
    public const string CutUser = "cut_user", CutUnpaired = "cut_unpaired", CutSettings = "cut_settings", CutLost = "cut_lost";

    /// <summary>同じ物をまとめる間(前の 1 回から)。</summary>
    public static readonly TimeSpan MergeWithin = TimeSpan.FromSeconds(10);

    private const int MaxName = 64;

    private readonly Lock _lock = new();
    private readonly List<(RecentOp Op, long AtUs)> _items = []; // 新しい順
    private long _lastId;

    /// <summary>増えた・まとめた・消した。呼ぶ側(受け取りなど)のスレッドから、フェーダーの間は 1 秒に 20 回ほど来る。</summary>
    public event Action? Changed;

    /// <summary>新しい順の写し。</summary>
    public IReadOnlyList<RecentOp> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. _items.Select(i => i.Op)];
            }
        }
    }

    /// <param name="name">PC の設定か一覧にある名前(端末が送った文字は渡さない。端末の名前だけは別)。</param>
    /// <param name="reason">断った・失敗した理由。成功は null。</param>
    public void Add(string kind, string? name = null, string? reason = null, int? exitCode = null)
    {
        var now = clock.NowUs;
        var op = new RecentOp(0, clock.UtcNow, kind, Clean(name), reason ?? Ok, exitCode, 1);
        lock (_lock)
        {
            var i = SameAs(op, now);
            if (i >= 0)
            {
                _items[i] = (op with { Id = _items[i].Op.Id, Count = _items[i].Op.Count + 1 }, now);
            }
            else
            {
                _items.Insert(0, (op with { Id = ++_lastId }, now));
                if (_items.Count > Max)
                {
                    _items.RemoveAt(Max);
                }
            }
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
        }

        Changed?.Invoke();
    }

    // まとめるのは直前の 1 件だけ。音量だけは、頭から続く音量の並びの中も見る(2 本の指で 2 本のフェーダーを動かすと A・B・A・B と来て、50 件が 3 秒で埋まる)
    private int SameAs(RecentOp op, long now)
    {
        for (var i = 0; i < _items.Count && now - _items[i].AtUs <= (long)MergeWithin.TotalMicroseconds; i++)
        {
            var before = _items[i].Op;
            if (before with { Id = op.Id, At = op.At, Count = 1 } == op)
            {
                return i;
            }

            if (!IsVolume(op) || !IsVolume(before))
            {
                break;
            }
        }

        return -1;
    }

    private static bool IsVolume(RecentOp op) => op.Kind is RecentKinds.Volume or RecentKinds.MasterVolume;

    // 1 行に出す名前なので、改行などは空白にする
    private static string? Clean(string? name)
    {
        var clean = new string([.. (name ?? "").Take(MaxName).Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        return clean.Length == 0 ? null : clean;
    }
}
