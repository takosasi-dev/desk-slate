// パネルの編集の決まりのうち、画面を持たない物: ボタンとページの写し(ID は必ず新しくする)・貼る先・動かす・消す・切り替えの決まりを足す。
// どれもパネルを受けて直したパネルを返すだけ。保存と「元に戻す」は PanelEditor が持つ。
// 写したスクリプトの承認は保つ: 場所も引数も SHA-256 も同じ物で、実行の直前に中身を照合し直すので(INV-6)、写した事で新しく動くようになる物は無い。
using System.IO;
using DeskSlate.Core;

namespace DeskSlate.App;

internal static class PanelEdit
{
    public static string NewId() => Guid.NewGuid().ToString();

    /// <summary>ボタンの写し。トグルは A の側から始める(押した事が無い)。固定にはしない(元と写しが、ほかのページの空きを取り合うだけになる)。</summary>
    public static PanelButtonDef Copy(PanelButtonDef b, int row, int col) =>
        b with { Id = NewId(), Row = row, Col = col, Pinned = false, Action = b.Action is ToggleAction t ? t with { On = false } : b.Action };

    /// <summary>
    /// 置く先: at(指されたマス)が空いていればそこ、塞がっていれば次の空のマス(右へ、次の行へ。端まで行ったら頭から)。指されていなければ、頭から探す。空きが無ければ null。
    /// 探す時は、ほかのページの固定ボタンが出るマスを後回しにする(埋めると、そのページだけ、固定が黙って消える)。
    /// </summary>
    public static (int Row, int Col)? FreeSlot(Panel panel, PanelPageDef page, (int Row, int Col)? at = null)
    {
        var taken = page.Buttons.Select(b => (b.Row, b.Col)).ToHashSet();
        var pins = panel.PinsOn(page).Where(x => x.State == PinState.Shown).Select(x => (x.Button.Row, x.Button.Col)).ToHashSet();
        var (count, from) = (page.Rows * page.Cols, at is { } a ? (a.Row * page.Cols) + a.Col : 0);
        return Enumerable.Range(0, count).Select(i => (from + i) % count).Select(i => (Row: i / page.Cols, Col: i % page.Cols)).Where(x => !taken.Contains(x))
            .OrderBy(x => x != at && pins.Contains(x)).Select(x => ((int, int)?)x).FirstOrDefault();
    }

    public static Panel ReplacePage(Panel panel, string pageId, Func<PanelPageDef, PanelPageDef> change) =>
        panel with { Pages = [.. panel.Pages.Select(p => p.Id == pageId ? change(p) : p)] };

    public static Panel AddPage(Panel panel, PanelPageDef? page) => page is null ? panel : panel with { Pages = [.. panel.Pages, page] };

    /// <summary>from のページから開くフォルダ: 同じ行と列で、左上(そこに固定ボタンが出るなら、その次)に「戻る」(端末の左上にも「戻る」は出るが、鍵の並びの中からも戻れるように)。同じ名前のページがあれば番号を付ける。</summary>
    public static PanelPageDef Folder(Panel panel, PanelPageDef from)
    {
        var (name, taken) = (Strings.Get("Act_folder"), panel.Pages.Select(p => p.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase));
        var page = new PanelPageDef
        {
            Id = NewId(),
            Name = Enumerable.Range(2, PanelLimits.MaxPages).Select(n => $"{name} {n}").Prepend(name).First(n => !taken.Contains(n)),
            Rows = from.Rows,
            Cols = from.Cols,
            Folder = true,
        };
        var (row, col) = FreeSlot(panel, page)!.Value;
        return page with { Buttons = [new PanelButtonDef { Id = NewId(), Row = row, Col = col, Label = Strings.Get("Icon_back"), Icon = "back", Action = new PageAction { PageId = from.Id } }] };
    }

    /// <summary>普段のページから、ボタンだけで行けるページ(フォルダの中のフォルダも)。固定で出るボタンも数える。入っていないフォルダは、どうやっても開けない。</summary>
    public static HashSet<string> Reachable(Panel panel)
    {
        var (seen, pages) = (panel.Pages.Where(p => !p.Folder).Select(p => p.Id).ToHashSet(StringComparer.Ordinal), panel.Shown());
        for (var next = seen.ToList(); next.Count > 0;)
        {
            next = [.. pages.Where(p => next.Contains(p.Id)).SelectMany(p => p.Buttons).SelectMany(PanelEditor.ActionsOf).SelectMany(a => a.Parts()).OfType<PageAction>().Select(a => a.PageId).Where(seen.Add)];
        }

        return seen;
    }

    public static Panel AddButton(Panel panel, string pageId, PanelButtonDef button) => ReplacePage(panel, pageId, p => p with { Buttons = [.. p.Buttons, button] });

    public static Panel RemoveButton(Panel panel, string pageId, string id) => ReplacePage(panel, pageId, p => p with { Buttons = [.. p.Buttons.Where(b => b.Id != id)] });

    /// <summary>まだ登録できない動作のボタンに、保存しておく仮の動作: 自分のページへ移る(端末で押しても何も起きない)。</summary>
    public static ButtonAction Blank(string pageId) => new PageAction { PageId = pageId };

    /// <summary>saved のボタンの動作 action が、押しても何も起きない物か(自分のページ pageId へ移る)。固定ボタンなら違う: ほかのページから戻る道になる(仮の動作のボタンは、登録できるまで固定にならない)。</summary>
    public static bool IsBlank(PanelButtonDef saved, ButtonAction action, string pageId) => !saved.Pinned && action is PageAction p && p.PageId == pageId;

    /// <summary>ページの写し(ボタンの並びは元と同じ順)。ID は全部新しく、自分のページへ移るボタンは写しのページへ向ける。</summary>
    public static PanelPageDef CopyPage(PanelPageDef page, string name)
    {
        var id = NewId();
        return page with { Id = id, Name = name, Buttons = [.. page.Buttons.Select(b => Retarget(Copy(b, b.Row, b.Col), page.Id, id))] };
    }

    /// <summary>from のページへ移る動作を(トグル・マルチの中も、長く押した時も)to へ向ける。</summary>
    public static PanelButtonDef Retarget(PanelButtonDef b, string from, string to) =>
        b with { Action = Retarget(b.Action, from, to), LongAction = b.LongAction is { } l ? Retarget(l, from, to) : null };

    private static ButtonAction Retarget(ButtonAction action, string from, string to) => action switch
    {
        PageAction p when p.PageId == from => p with { PageId = to },
        ToggleAction t => t with { A = Retarget(t.A, from, to), B = Retarget(t.B, from, to) },
        MultiAction m => m with { Steps = [.. m.Steps.Select(s => s with { Action = Retarget(s.Action, from, to) })] },
        _ => action,
    };

    /// <summary>ページを消す。そのページへの切り替えの決まりも外す。</summary>
    public static Panel RemovePage(Panel panel, string pageId) =>
        panel with { Pages = [.. panel.Pages.Where(p => p.Id != pageId)], PageRules = [.. panel.PageRules.Where(r => r.PageId != pageId)] };

    public static Panel MovePage(Panel panel, int from, int to) => panel with { Pages = Move(panel.Pages, from, to) };

    public static List<T> Move<T>(IEnumerable<T> items, int from, int to)
    {
        var list = items.ToList();
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
        return list;
    }

    /// <summary>exe が前面に来たらこのページを出す決まり。同じ exe の決まりは置き換える(1 つの exe は 1 つのページ)。</summary>
    public static Panel PutRule(Panel panel, string exe, string pageId) =>
        panel with { PageRules = [.. panel.PageRules.Where(r => r.Exe != exe), new PageRule { Exe = exe, PageId = pageId }] };

    /// <summary>
    /// エクスプローラーから落とした物(ファイル・フォルダ・http か https のアドレス)の動作。exe はアプリ(動いていれば前へ出す)、音のファイルは鳴らす、ほかはそのまま開く。
    /// .ps1・.bat・.cmd は未承認の「スクリプト」にする(「開く」は承認なしで動くので、落としただけで動く物を作らない)。
    /// ショートカット(.lnk)はそのファイルとして開く(引数や作業フォルダを、作った人の決めた通りに使う)。受けられない物は null。
    /// </summary>
    public static ButtonAction? ActionOf(string text)
    {
        text = text.Trim();
        return PanelRules.IsHttpUrl(text) ? Uri.TryCreate(text, UriKind.Absolute, out _) ? new OpenAction { Kind = "url", Target = text } : null
            : Directory.Exists(text) ? new OpenAction { Kind = "folder", Target = text }
            : !File.Exists(text) ? null
            : IsScript(text) ? new ScriptAction { Path = text }
            : SoundAction.Extensions.Contains(Path.GetExtension(text), StringComparer.OrdinalIgnoreCase) ? new SoundAction { Path = text }
            : text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new OpenAction { Kind = "app", Target = text, FocusIfRunning = true }
            : new OpenAction { Kind = "file", Target = text };
    }

    /// <summary>「スクリプト」で動かす方が安全なファイル(中身が変わると動かなくなる)。</summary>
    public static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ps1" or ".bat" or ".cmd";

    /// <summary>決めた物の名前(ラベルの案): ファイル・スクリプト・音は拡張子を取った名前、フォルダは名前、アドレスはサイトの名前、閉じるアプリは「○○を閉じる」、OBS は場面か入力の名前。ほかは空。</summary>
    public static string NameOf(ButtonAction action) => PanelEditor.TrimLabel(action switch
    {
        OpenAction { Kind: "url" } o => Uri.TryCreate(o.Target, UriKind.Absolute, out var uri) ? uri.Host : o.Target,
        OpenAction { Kind: "folder" } o => Path.GetFileName(Path.TrimEndingDirectorySeparator(o.Target)) is { Length: > 0 } name ? name : o.Target,
        OpenAction o => Path.GetFileNameWithoutExtension(o.Target),
        ScriptAction s => Path.GetFileNameWithoutExtension(s.Path),
        SoundAction s => Path.GetFileNameWithoutExtension(s.Path),
        ObsAction { Name: { } name } => name,
        CloseAction { Exe.Length: > 0 } c => Strings.Format("Close_Label", PanelEditor.TrimLabel(Path.GetFileNameWithoutExtension(c.Exe), PanelLimits.MaxLabel - Strings.Format("Close_Label", "").Length)), // 長い時は、名前の方を切る
        KeyDialAction d => KeyDialFields.NameOf(d),
        _ => "",
    });
}
