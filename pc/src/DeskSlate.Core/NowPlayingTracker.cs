// 再生中の曲(NowPlaying 0x58・NowPlayingArt 0x59)を「変わった時だけ」送るための覚え(目玉の 4 機能 §2)。DeskHub がセッションごとに 1 つ作り、1 秒ごとに Next を呼ぶ。
// 位置だけの進みでは送らない(端末が自分の時計で進める)。前に送った位置から時計で進めた見込みと 2 秒より大きくずれたら送り直す(シーク・一時停止の間の動き)。
// 端末が位置を動かした時は、アプリが受けたかどうかに関わらず 1 回送り直す(Again。端末は動かした位置を先に出しているので、受けないアプリなら元へ戻る)。
// 絵は中身が変わった時だけ、番号(artId)を 1 つ増やして NowPlaying より先に送る。番号はセッションの間 1 から増やし、オフにしても戻さない。
using System.Buffers.Binary;

namespace DeskSlate.Core;

public sealed class NowPlayingTracker
{
    public const int MaxText = 200;
    public const int MaxArtBytes = 64 * 1024;
    public const long DriftMs = 2000;

    /// <summary>再生の情報が無い時の形(端末は帯を出さない)。</summary>
    public static readonly NowPlayingMsg Empty = new("", "", false);

    private NowPlayingMsg? _last;
    private long _lastUs;
    private byte[]? _art;
    private uint _artId;
    private bool _again;

    /// <summary>次の Next は、変わっていなくても送る。</summary>
    public void Again() => _again = true;

    /// <summary>
    /// 今の情報から、送る物を決める。Art は NowPlayingArt の payload([artId u32 BE][JPEG])で、Message より先に送る。どちらも無ければ送らない。
    /// 64 KiB を超える絵は無い物として扱う。題と歌手は 200 文字で切る。
    /// </summary>
    public (byte[]? Art, NowPlayingMsg? Message) Next(NowPlayingInfo? info, long nowUs)
    {
        byte[]? artFrame = null;
        var art = info is { Title.Length: > 0, Art: { Length: > 0 and <= MaxArtBytes } a } ? a : null;
        if (art is null)
        {
            _art = null;
        }
        else if (_art is null || !art.AsSpan().SequenceEqual(_art))
        {
            _art = art;
            _artId++;
            artFrame = new byte[4 + art.Length];
            BinaryPrimitives.WriteUInt32BigEndian(artFrame, _artId);
            art.CopyTo(artFrame, 4);
        }

        var msg = info is not { Title.Length: > 0 }
            ? Empty
            : new NowPlayingMsg(Cut(info.Title), Cut(info.Artist), info.Playing, info.PositionMs, info.DurationMs, _art is null ? null : _artId, info.CanSeek ? true : null);
        if (!_again && _last is { } last && artFrame is null && Same(last, msg, nowUs))
        {
            return (null, null);
        }

        _again = false;
        _last = msg;
        _lastUs = nowUs;
        return (artFrame, msg);
    }

    /// <summary>送るのをやめる(設定 nowPlayingEnabled か機能「パネル」をオフにした)。前に曲を送っていたら、空の NowPlaying を 1 回返す。</summary>
    public NowPlayingMsg? Stop()
    {
        var sent = _last is { Title.Length: > 0 };
        _last = null;
        _art = null;
        return sent ? Empty : null;
    }

    private bool Same(NowPlayingMsg last, NowPlayingMsg now, long nowUs)
    {
        if (last with { PositionMs = null } != now with { PositionMs = null })
        {
            return false;
        }

        if (last.PositionMs is not { } before || now.PositionMs is not { } pos)
        {
            return last.PositionMs == now.PositionMs;
        }

        var expected = before + (last.Playing ? (nowUs - _lastUs) / 1000 : 0);
        return Math.Abs(pos - expected) <= DriftMs;
    }

    // サロゲートの組の間では切らない
    private static string Cut(string s) => s.Length <= MaxText ? s : s[..(char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText)];
}
