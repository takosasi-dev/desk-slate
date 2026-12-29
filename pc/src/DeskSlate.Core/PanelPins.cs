// 固定ボタン(PanelButtonDef.Pinned)を、ほかのページの同じマスにも出す決まり。端末の並び(Panel.ToLayout・DeskHub の絵の印)、編集の画面の薄い絵、「このページには出ません」の知らせが、どれもここだけを見る。
// 設定にあるのは元のページの 1 つだけ: 押下・値・検査は、足す前の形のまま ID で引く。
namespace DeskSlate.Core;

public static class PanelPins
{
    /// <summary>端末に出る形のページ: どのページ(フォルダも)にも、ほかのページの固定ボタンを同じ行と列に足した物(自分のボタンの後ろ。ID は元のまま)。固定が 1 つも無ければ、元の物をそのまま返す。</summary>
    public static IReadOnlyList<PanelPageDef> Shown(this Panel panel) => !panel.Pages.Any(p => p.Buttons.Any(b => b.Pinned)) ? panel.Pages
        : [.. panel.Pages.Select(p => p with { Buttons = [.. p.Buttons, .. panel.PinsOn(p).Where(x => x.State == PinState.Shown).Select(x => x.Button)] })];

    /// <summary>ほかのページの固定ボタン(ページの並び順)と、このページに出るか・出ない訳。</summary>
    public static IReadOnlyList<PinPlace> PinsOn(this Panel panel, PanelPageDef page)
    {
        var own = page.Buttons.Select(b => (b.Row, b.Col)).ToHashSet();
        var filled = new HashSet<(int Row, int Col)>();
        return [.. panel.Pages.Where(p => p.Id != page.Id).SelectMany(p => p.Buttons.Where(b => b.Pinned), (from, b) => new PinPlace(from, b, page,
            b.Row >= page.Rows || b.Col >= page.Cols ? PinState.NoCell
            : own.Contains((b.Row, b.Col)) ? PinState.Taken
            : filled.Add((b.Row, b.Col)) ? PinState.Shown : PinState.Earlier))];
    }
}

/// <param name="From">固定ボタンの置いてあるページ。</param>
/// <param name="To">出る先のページ。</param>
public sealed record PinPlace(PanelPageDef From, PanelButtonDef Button, PanelPageDef To, PinState State);

public enum PinState
{
    /// <summary>空いているマスなので、出る。</summary>
    Shown,

    /// <summary>そのページには、同じ行と列のマスが無い。</summary>
    NoCell,

    /// <summary>そのページの自分のボタンがある。</summary>
    Taken,

    /// <summary>並びが先のページの固定ボタンが、同じマスに出る。</summary>
    Earlier,
}
