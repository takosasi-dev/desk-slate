// パネルの編集のページ: 開く・足す(ひな形も)・写す・並べ替える・名前・行と列・消す、前面のアプリでページを切り替える決まり、書き出しと読み込み(FR-11・FR-12)。
// 消すのに確かめは出さず、消した後に「元に戻す」を添えた知らせを出す。
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

public partial class PanelEditor
{
    // ===== ページ =====

    /// <summary>ページを開く(開いているページなら、ボタンの選びをやめてページの設定を出す)。</summary>
    internal void OpenPage(string id)
    {
        CommitTyping();
        if (id != _pageId || _selectedId is not null || _slot is not null)
        {
            _pageId = id;
            Select(null, null);
        }
    }

    internal void AddPage()
    {
        if (_host is { } host && HasRoomForPage(host))
        {
            Put(new PanelPageDef { Id = PanelEdit.NewId(), Name = Strings.Format("Page_New", host.Settings.Panel.Pages.Count + 1) });
        }
    }

    private void OnAddPage(object sender, RoutedEventArgs e) => AddPage();

    private void Put(PanelPageDef page, Func<Panel, Panel>? more = null)
    {
        CommitTyping();
        Save(p => (more ?? (x => x))(PanelEdit.AddPage(p, page)));
        OpenPage(page.Id);
        PagesList.FocusRow(); // F2 で名前、Enter で下絵へ
    }

    private bool HasRoomForPage(AppHost host)
    {
        if (host.Settings.Panel.Pages.Count < PanelLimits.MaxPages)
        {
            return true;
        }

        Say(ErrorText("too_many_pages"));
        return false;
    }

    /// <summary>ページの写しを、元のすぐ後ろに足して開く(書きかけも写す。切り替えの決まりは元のページのまま)。</summary>
    internal void CopyPage(string id)
    {
        CommitTyping();
        if (_host is not { } host || host.Settings.Panel.Pages.FirstOrDefault(p => p.Id == id) is not { } page || !HasRoomForPage(host))
        {
            return;
        }

        var copy = PanelEdit.CopyPage(page, Strings.Format("Page_CopyName", page.Name));
        var drafts = _drafts;
        foreach (var (from, to) in page.Buttons.Zip(copy.Buttons))
        {
            if (_drafts.TryGetValue(from.Id, out var d))
            {
                drafts = drafts.SetItem(to.Id, PanelEdit.Retarget(PanelEdit.Copy(d, to.Row, to.Col), page.Id, copy.Id) with { Id = to.Id });
            }
        }

        Save(p => p with { Pages = [.. p.Pages.SelectMany(x => x.Id == id ? new[] { x, copy } : [x])] }, drafts);
        OpenPage(copy.Id);
    }

    internal void MovePage(int from, int to)
    {
        if (from != to)
        {
            CommitTyping();
            Save(p => PanelEdit.MovePage(p, from, to));
        }
    }

    /// <summary>名前を変える(空は受けない)。</summary>
    internal void RenamePage(string id, string name)
    {
        name = name.Trim();
        if (name.Length > 0)
        {
            Save(p => PanelEdit.ReplacePage(p, id, pg => pg with { Name = name }));
        }
    }

    /// <summary>フォルダにする・やめる。最後の普段のページは、フォルダにしない(端末に出るページが無くなる)。</summary>
    internal void SetFolder(string id, bool on)
    {
        if (!on || _host?.Settings.Panel.Pages.Any(p => !p.Folder && p.Id != id) == true)
        {
            Save(p => PanelEdit.ReplacePage(p, id, pg => pg with { Folder = on }));
        }
    }

    /// <summary>ページを、そのページへの切り替えの決まりごと消す。隣のページが開く(最後の 1 つなら、足す案内になる)。残りがフォルダだけになれば、最初の 1 つが普段のページになる(Panel.Normalize)。</summary>
    internal void RemovePage(string id)
    {
        CommitTyping();
        if (_host?.Settings.Panel.Pages.FirstOrDefault(p => p.Id == id) is not { } page)
        {
            return;
        }

        var gone = ShownElsewhere(x => x.From.Id == id);
        if (!Save(p => PanelEdit.RemovePage(p, id)))
        {
            return; // 外で並びが変わっていて、消さなかった
        }

        Select(null, null);
        SayDeleted(page.Name, gone);
        if (_pageId is null)
        {
            FirstPageButton.Focus(); // 一覧が消えたので、足すボタンへ
        }
    }

    /// <summary>行と列を変える。はみ出るボタンがあれば変えずに文を出す(画面設計書 §3.3)。</summary>
    internal void SetSize(PanelPageDef page, int rows, int cols)
    {
        var over = PanelRules.Overflow(page, rows, cols);
        PageProps.ShowSizeError(over > 0 ? Strings.Format("Panel_Overflow", over) : null);
        if (over > 0)
        {
            Refresh(force: true); // 選びを元に戻す
            return;
        }

        Save(p => PanelEdit.ReplacePage(p, page.Id, pg => pg with { Rows = rows, Cols = cols }));
    }

    // ===== ページの切り替えの決まり =====

    /// <summary>exe が前面に来たらこのページを出す決まりを足す。ほかのページに向いていた決まりは「戻す」の設定ごと移して、そう知らせる(1 つの exe は 1 つのページ)。</summary>
    internal bool AddRule(string text, string pageId)
    {
        var exe = NormalizeExe(text);
        if (exe.Length == 0 || _host is not { } host)
        {
            return false;
        }

        var was = host.Settings.Panel.PageRules.FirstOrDefault(r => r.Exe == exe);
        Save(p => WithBack(PanelEdit.PutRule(p, exe, pageId), exe, was?.Back == true));
        if (was?.PageId != pageId && host.Settings.Panel.Pages.FirstOrDefault(p => p.Id == was?.PageId) is { } from)
        {
            Say(Strings.Format("Rule_Moved", exe, from.Name));
        }

        return true;
    }

    /// <summary>そのアプリから離れた時に、前の画面へ戻すか。</summary>
    internal void SetRuleBack(string exe, bool back) => Save(p => WithBack(p, exe, back));

    private static Panel WithBack(Panel p, string exe, bool back) => p with { PageRules = [.. p.PageRules.Select(r => r.Exe == exe ? r with { Back = back } : r)] };

    internal void RemoveRule(string exe) => Save(p => p with { PageRules = [.. p.PageRules.Where(r => r.Exe != exe)] });

    // ===== 書き出す・読み込む(FR-12) =====

    private void OnMore(object sender, RoutedEventArgs e) => MixerDesk.Open(FileMenu(), MoreButton);

    /// <summary>「⋯」の中身。</summary>
    internal System.Windows.Controls.ContextMenu FileMenu()
    {
        var menu = MixerDesk.Menu((Glyphs.Export, Strings.Get("Panel_Export"), true, Export), (Glyphs.Import, Strings.Get("Panel_Import"), true, Import));
        menu.ToolTip = Strings.Get("Panel_FileNote");
        return menu;
    }

    internal void Export()
    {
        CommitTyping();
        if (_host is not { } host || Pick(PickKind.Export) is not { } path)
        {
            return;
        }

        try
        {
            AtomicFile.Write(path, Encoding.UTF8.GetBytes(PanelFile.Export(host.Settings.Panel, host.Pictures.Read))); // 途中で失敗しても、前に書き出した物は残る
            Say(Strings.Format("Export_Done", Path.GetFileName(path)) + (_drafts.IsEmpty ? "" : "\n" + Strings.Format("Export_Drafts", _drafts.Count)), ok: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RemoveTemp(path);
            Say(Strings.Get("Export_Failed"));
        }
    }

    /// <summary>AtomicFile が置き換えられなかった時に残る物を片付ける(利用者が選んだフォルダに、知らないファイルを残さない)。</summary>
    private static void RemoveTemp(string path)
    {
        try
        {
            File.Delete(path + ".tmp");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 消せなければ残る(中身は、今書き出そうとした物)
        }
    }

    /// <summary>読み込み: 読めたら、何が動くようになって何がなくなるかを数えた確かめを出す。進めたら画像をしまい、パネルを置き換える(スクリプトは未承認になる)。</summary>
    internal void Import()
    {
        CommitTyping(); // メニューを開いても、欄からフォーカスは移らない
        if (_host is not { } host || Pick(PickKind.Import) is not { } path)
        {
            return;
        }

        Panel loaded;
        IReadOnlyList<byte[]> pictures;
        try
        {
            var json = File.ReadAllText(path);
            loaded = PanelFile.Import(json);
            pictures = PanelFile.PicturesIn(json, loaded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Say(Strings.Get("Import_Failed"));
            return;
        }

        var now = host.Settings.Panel;
        _ask(new Confirmation(Glyphs.Import, Strings.Get("Import_Title"),
            Strings.Format("Import_Body", now.Pages.Count, now.Pages.Sum(p => p.Buttons.Count), loaded.Pages.Count, loaded.Pages.Sum(p => p.Buttons.Count)), Strings.Get("Import_Ok"), _ =>
            {
                DropIfChanged(host); // 確かめの間に外で並びが変わっていても、全部置き換えるので進める
                TakeIn(host.Pictures, pictures); // 端末へ並びを送る前に
                (_pageId, _pageAt) = (null, 0);
                var changed = Save(_ => loaded, _drafts.Clear());
                Select(null, null);
                var missing = loaded.Pictures().Count(mark => host.Pictures.Read(mark) is null);
                Say(missing == 0 ? Strings.Get("Import_Done") : Strings.Format("Import_NoPictures", missing), undo: changed, ok: missing == 0); // 今と同じ中身だった時に添えると、1 つ前の別の直しが戻る
            }, Facts: ImportFacts(now, loaded), Danger: true));
    }

    /// <summary>
    /// 読み込みの確かめの表: 読み込む物で動く動作を、押した時と長く押した時に分けて種類ごとに数えた物と、今のパネルからなくなる動作。
    /// 「開く」やキーは承認なしで動くので、トグルの A・B もマルチの段も、使われていない長い方も、1 つずつ数えて隠さない。
    /// </summary>
    internal static IReadOnlyList<Fact> ImportFacts(Panel now, Panel loaded)
    {
        static IEnumerable<ButtonAction> Of(Panel panel, bool isLong) => panel.Pages.SelectMany(p => p.Buttons)
            .SelectMany(b => new[] { b.NeedsLongPress == isLong ? b.Action : null, isLong ? b.LongAction : null }).OfType<ButtonAction>().SelectMany(Parts);
        var kinds = ActionCatalog.All.Select(i => i.Kind).Distinct().ToList();
        string Count(IEnumerable<ButtonAction> actions) // 3 つずつで改行する(任せると、種類の名前の途中で折れる)
        {
            var counts = actions.CountBy(KindName).OrderBy(k => kinds.IndexOf(k.Key)).Select(k => $"{Strings.Get("Kind_" + k.Key)} {k.Value}").ToList();
            return counts.Count == 0 ? Strings.Get("Long_None") : string.Join("\n", counts.Chunk(3).Select(line => string.Join(" / ", line)));
        }

        // 同じ中身の動作が読み込む物にもあれば、なくならない(承認は読み込むと外れるので、外して比べる)
        static string Content(ButtonAction a) => Json(new PanelButtonDef { Action = a });
        List<ButtonAction> press = [.. Of(loaded, false)], held = [.. Of(loaded, true)];
        var stays = press.Concat(held).CountBy(Content).ToDictionary();
        var before = now.WithoutApprovals();
        var lost = Of(before, false).Concat(Of(before, true)).GroupBy(Content).SelectMany(g => g.Skip(stays.GetValueOrDefault(g.Key)));
        return [new(Strings.Get("Import_Press"), Count(press)), new(Strings.Get("Import_Long"), Count(held)), new(Strings.Get("Import_Lost"), Count(lost))];
    }
}
