// 前面のアプリに合わせて、端末の画面を替える・戻す決まり(docs/protocol.md「前面のアプリに合わせる」)。
// 何を送るかを決めて、伝えた行き先と「戻す」の待ちを覚えるだけ。送る事と、呼び出しを 1 つずつにする事は DeskHub がする。
// 端末は、替わる前の画面を切れても覚えている。ここの覚えはその写しなので、端末がいない間は動かさない(DeskHub が呼ばない)。
namespace DeskSlate.Core;

/// <summary>端末の行き先: ダッシュボードのページと、パネルのページ(無ければ null)。</summary>
internal readonly record struct ScreenGoal(string? Dash, string? Page)
{
    public bool None => Dash is null && Page is null;
}

/// <summary>1 回に送る物。Back は離れたら戻す決まりの行き先、Stay は替わったままの決まりの行き先。</summary>
internal readonly record struct ScreenMove(bool Restore, ScreenGoal Back, ScreenGoal Stay)
{
    public bool Nothing => !Restore && Back.None && Stay.None;
}

internal sealed class AutoScreens
{
    /// <summary>離れてから戻すまで。Alt+Tab の途中の一瞬や、すぐ戻って来た時に、端末の画面を行き来させない。</summary>
    public static readonly TimeSpan RestoreAfter = TimeSpan.FromSeconds(1.5);

    /// <summary>切れる前のこの間に伝えた物は、届いたか分からない(無線が切れても、PC が気づくのは 5〜6 秒後。それより長く)。</summary>
    public static readonly TimeSpan Unsure = TimeSpan.FromSeconds(10);

    private ScreenGoal _told; // 端末に伝えた、戻す決まりの行き先(無ければ空)
    private string? _toldTo; // それを伝えた端末。分からなければ null(本体を起動した直後と、伝えてすぐ切れた後)
    private long _toldAt; // 伝えた時刻
    private long? _restoreAt; // 「戻す」を送る時刻(待っていなければ null)

    /// <summary>
    /// 前面のアプリが変わった。違う行き先を伝えてある時と、端末の覚えが分からない時は、先に戻す(戻さずに替えると、端末は前のアプリの画面を「前の画面」と覚え直す)。
    /// </summary>
    public ScreenMove Front(Settings s, string exe, string device, long nowUs)
    {
        var (back, stay) = GoalsOf(s, exe);
        if (back.None && stay.None)
        {
            if (!_told.None)
            {
                _restoreAt ??= nowUs + (long)RestoreAfter.TotalMicroseconds; // 行き先の無いアプリを渡り歩いても延ばさない
            }

            return default;
        }

        _restoreAt = null;
        if (back == _told && (device == _toldTo || !HasBack(s)))
        {
            return new(false, default, stay); // ちょっと離れて戻った・同じ行き先の別のアプリ
        }

        var clear = !_told.None || device != _toldTo;
        (_told, _toldTo, _toldAt) = (back, device, nowUs);
        return new(clear, back, stay);
    }

    /// <summary>見回り。離れてから RestoreAfter たっていれば戻す。</summary>
    public ScreenMove Tick(string device, long nowUs)
    {
        if (_restoreAt is not { } at || nowUs < at)
        {
            return default;
        }

        (_told, _toldTo, _toldAt, _restoreAt) = (default, device, nowUs, null);
        return new(true, default, default);
    }

    /// <summary>
    /// 端末がつながった(並びを送り終えた後に 1 回)。今の画面は、伝えた物と同じでも送る(切れている間に端末が忘れたかもしれない。覚えていれば端末は何もしない)。
    /// その端末が今の画面を覚えていると分かっている時のほかは、先に戻す(前の画面や、本体を起動し直す前の古い覚えを消す)。戻す決まりが 1 つも無ければ何も足さない。
    /// </summary>
    public ScreenMove Connected(Settings s, string exe, string device, long nowUs)
    {
        if (!HasBack(s))
        {
            return default;
        }

        var back = GoalsOf(s, exe).Back;
        var clear = back.None || back != _told || device != _toldTo;
        if (clear)
        {
            (_told, _toldTo, _toldAt) = (back, device, nowUs); // 同じ物の送り直しでは時刻を動かさない(線が何度切れても、手で動かした画面を奪わない)
        }

        _restoreAt = null;
        return new(clear, back, default);
    }

    /// <summary>端末が切れた。伝えたばかりなら届いていないかもしれないので、次は先に戻す。</summary>
    public void Ended(long nowUs)
    {
        if (nowUs - _toldAt < (long)Unsure.TotalMicroseconds)
        {
            _toldTo = null;
        }
    }

    private static bool HasBack(Settings s) => s.Panel.PageRules.Any(r => r.Back) || s.Dashboard.Pages.Any(p => p.Apps?.Any(a => a.Back) == true);

    /// <summary>そのアプリの行き先を、戻す決まりの分と、替わったままの決まりの分に分ける。機能がオフの方と、ページが無いかフォルダの決まりは当たらない(フォルダは、端末のボタンで開いた時だけ出す)。</summary>
    private static (ScreenGoal Back, ScreenGoal Stay) GoalsOf(Settings s, string exe)
    {
        bool Hit(string of) => string.Equals(of, exe, StringComparison.OrdinalIgnoreCase);
        var page = s.Features.Panel ? s.Panel.PageRules.FirstOrDefault(r => Hit(r.Exe)) : null;
        if (page is not null && !s.Panel.Pages.Any(p => p.Id == page.PageId && !p.Folder))
        {
            page = null;
        }

        var dash = s.Features.Dashboard ? s.Dashboard.Pages.SelectMany(p => p.Apps ?? [], (p, a) => (p.Id, a.Exe, a.Back)).FirstOrDefault(x => Hit(x.Exe)) : default;
        return (new(dash.Back ? dash.Id : null, page is { Back: true } ? page.PageId : null), new(dash.Back ? null : dash.Id, page is { Back: false } ? page.PageId : null));
    }
}
