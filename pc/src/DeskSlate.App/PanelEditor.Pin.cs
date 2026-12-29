// パネルの編集の、固定ボタン(端末のどのページでも、同じマスに出すボタン): 固定にする・やめる、ほかのページの空きのマスに薄く見せる絵、出ないページの訳、元のボタンを開く。
// どのページに出るかを決めるのは PanelPins(端末へ送る並びと同じ物)。ここは、それを言葉と絵にするだけ。
using System.Windows;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PanelEditor
{
    /// <summary>選んだボタンを固定にする・やめる(欄のスイッチと、右クリックの一覧)。まだ登録できないボタンなら、登録できた時に一緒に入る。</summary>
    internal void SetPinned(bool on)
    {
        CommitTyping(); // メニューを開いても、欄からフォーカスは移らない
        Apply(d => d with { Pinned = on });
    }

    /// <summary>この固定ボタンが出ないページとその訳と、出ても押す場所がずれるページ(行と列の数が違う)。訳ごとに 1 行。固定でないか、どのページでも同じ場所に出るなら空。書きかけの間は、登録するとどうなるか。</summary>
    internal string PinMisses(PanelButtonDef d)
    {
        if (!d.Pinned || _host is not { } host || _pageId is not { } pageId)
        {
            return "";
        }

        var panel = PanelEdit.ReplacePage(host.Settings.Panel, pageId, p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == d.Id ? d : b)] });
        return string.Join('\n', panel.Pages.SelectMany(p => panel.PinsOn(p)).Where(x => x.Button.Id == d.Id).GroupBy(Why).Where(g => g.Key is not null)
            .Select(g => Strings.Format(g.Key!, string.Join(Strings.Get("Pin_Join"), g.Select(x => x.To.Name)))));

        static string? Why(PinPlace x) => x.State != PinState.Shown ? "Pin_" + x.State : (x.To.Rows, x.To.Cols) != (x.From.Rows, x.From.Cols) ? "Pin_Moves" : null;
    }

    /// <summary>下絵の空きのマスに薄く見せる、ほかのページの固定ボタン(端末に出る物なので、見た目は保存してある物)。ID を入れないので、マスは空きのまま。</summary>
    private CellInfo FaintOf(PinPlace pin) =>
        new(null, KeyLook.Of(pin.Button, Board.Lit, icon => ArtOf(pin.Button, icon)), Strings.Get("Cell_Empty"), Strings.Get("Cell_EmptyTip"), HereText(pin), "");

    private static string HereText(PinPlace pin) => Strings.Format("Pin_Here", LabelOf(pin.Button), pin.From.Name);

    private static string LabelOf(PanelButtonDef b) => b.Label.Length > 0 ? b.Label : Strings.Get("Btn_NoLabel");

    /// <summary>この固定ボタンの開くフォルダに、このページへ移る鍵(フォルダと一緒に作った「戻る」)があれば、そう言う 1 行(無ければ空)。どのページから開いても、来たページへは戻らない。</summary>
    internal string PinBack(PanelButtonDef d)
    {
        if (!d.Pinned || _host is not { } host || CurrentPage is not { } page)
        {
            return "";
        }

        var opens = ActionsOf(d).SelectMany(Parts).OfType<PageAction>().Select(a => a.PageId).ToList();
        var back = host.Settings.Panel.Pages.Where(p => p.Folder && p.Id != page.Id && opens.Contains(p.Id)).SelectMany(p => p.Buttons).FirstOrDefault(b => b.Action is PageAction a && a.PageId == page.Id);
        return back is null ? "" : Strings.Format("Pin_Back", LabelOf(back), page.Name);
    }

    /// <summary>選んでいる空きのマスに出る、ほかのページの固定ボタン(無ければ null)。</summary>
    private PinPlace? PinHere() => _slot is { } at && _host is { } host && CurrentPage is { } page
        ? host.Settings.Panel.PinsOn(page).FirstOrDefault(x => x.State == PinState.Shown && (x.Button.Row, x.Button.Col) == at) : null;

    /// <summary>空きのマスの欄: ここに出る固定ボタンと、置くとどうなるか。</summary>
    private void ShowPinHere()
    {
        var pin = PinHere();
        if (pin is null)
        {
            FieldKit.LeaveFor(SlotPin, SlotAppButton);
        }

        FieldKit.Show(SlotPin, pin is not null);
        SlotPinText.Text = pin is null ? "" : HereText(pin) + "\n" + Strings.Get("Pin_HereNote");
    }

    private void OnOpenPin(object sender, RoutedEventArgs e)
    {
        if (PinHere() is { } pin)
        {
            OpenPage(pin.From.Id);
            SelectButton(pin.Button.Id);
            Board.FocusCell(); // 押したボタンは、開いたページには無い
        }
    }

    /// <summary>which の固定ボタンが、今、ほかのページにも出ているか(消す前に聞いて、消した知らせに 1 言添える)。</summary>
    private bool ShownElsewhere(Func<PinPlace, bool> which) =>
        _host?.Settings.Panel is { } panel && panel.Pages.SelectMany(p => panel.PinsOn(p)).Any(x => x.State == PinState.Shown && which(x));

    /// <summary>消した知らせ(元に戻す付き)。gone は、固定ボタンがほかのページからも消えたか。</summary>
    private void SayDeleted(string name, bool gone) =>
        Say(Strings.Format("Page_Deleted", name) + (gone ? "\n" + Strings.Get("Pin_Gone") : ""), undo: true, glyph: Glyphs.Delete);
}
