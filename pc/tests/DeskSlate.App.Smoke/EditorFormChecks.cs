// パネルの編集の確かめの残り: 承認の確かめの強さ(INV-6)・毎秒の描き直しで部品を作り直さない・幅の 3 段と低い窓・ページの札の送り・8 列 6 行のページを開く時間。
// 道具(Hand…)は EditorKeysChecks.cs にある。スクリプトは一時フォルダに書くだけで、動かさない。
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>この大きさに並べる(窓の代わり)。</summary>
    private static void HandSize(FrameworkElement root, double width, double height)
    {
        root.InvalidateMeasure();
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        Pump();
        root.UpdateLayout();
    }

    private static Rect HandBounds(FrameworkElement element, UIElement within) => new(element.TranslatePoint(default, within), element.RenderSize);

    /// <summary>
    /// 承認の確かめ: 最初のフォーカスは「やめる」・進む側は 1 秒押せない・場所と引数を全部見せる・出している間に何かが変わったら承認しない・小さい窓でもボタンが切れない・閉じたら元の所へ。
    /// </summary>
    private static void CheckApproveHard(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var path = Path.Combine(dir, "承認の見本 1.ps1");
        var other = Path.Combine(dir, "other.ps1");
        File.WriteAllText(path, "Write-Output 1");
        File.WriteAllText(other, "Write-Output 1"); // 中身が同じでも、場所が違えば別の物
        string[] args = [.. Enumerable.Range(1, 14).Select(i => $"--option-{i}=value number {i}")];
        ed.CreateAt(1, 0, ActionCatalog.Get("script"));
        var id = ed.SelectedId!;
        void Put(string file)
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null); // 欄に居たままだと、打ちかけの方が残る
            ed.Apply(d => d with { Action = new ScriptAction { Path = file, Args = args } });
        }

        ScriptAction Now() => (ScriptAction)Saved(host, id)!.Action;
        Put(path);
        Check(Now() is { Approved: false } && ed.Fields.ApproveScriptButton.IsEnabled && HandCell(ed, 1, 0).NeedsApproval && ed.PagesList.Rows[0].Approvals == 1, "未承認の印が、鍵の隅とページの行に付く");

        // 出した所
        var from = ed.Fields.ApproveScriptButton;
        FocusOn(from);
        var watch = Stopwatch.StartNew();
        Click(from);
        Check(view.Overlay.Visibility == Visibility.Visible && !view.OverlayOk.IsEnabled && view.OverlayCancel.IsEnabled, "承認の確かめ: 出した直後は「承認する」を押せない");
        Check(HandGoes(view, Pump) == view.OverlayCancel, "承認の確かめ: 最初のフォーカスは「やめる」");
        var facts = view.OverlayFacts.ItemsSource.Cast<Fact>().ToList();
        Check(facts[0].Value == path && facts[1].Value == PanelEditor.JoinArgs(args) && facts.Count == 5, "承認の確かめ: 場所と引数を 1 文字も省かずに出す");
        Check(WaitFor(() => view.OverlayOk.IsEnabled) && watch.ElapsedMilliseconds >= 900, $"承認の確かめ: 1 秒たつと押せる({watch.ElapsedMilliseconds} ms)");
        HandGoes(view, () => view.CloseOverlay());
        Check(HandFocus(view) == from && !Now().Approved, "承認の確かめ: やめると、出したボタンへ戻る(承認しない)");
        ed.AskApprove();
        watch.Restart();
        WaitFor(() => watch.ElapsedMilliseconds > 600);
        view.CloseOverlay();
        ed.AskApprove();
        watch.Restart();
        Check(WaitFor(() => view.OverlayOk.IsEnabled) && watch.ElapsedMilliseconds >= 900, $"承認の確かめ: 閉じてすぐ出し直しても、1 秒を数え直す({watch.ElapsedMilliseconds} ms)");
        view.CloseOverlay();

        // 小さい窓 + 多い引数: 事実の表だけが送れて、ボタンはカードの中に残る
        HandSize(view, 720, 460);
        ed.AskApprove();
        HandSize(view, 720, 460);
        var card = HandBounds(view.OverlayCard, view);
        var facing = FindAll<ScrollViewer>(view.OverlayFacts).Single(s => s.Name == "FactsScroll");
        Check(card.Top >= 0 && card.Bottom <= 460 && card.Left >= 0 && card.Right <= 720, $"承認の確かめ: 720x460 に収まる({card})");
        Check(card.Contains(HandBounds(view.OverlayCancel, view)) && card.Contains(HandBounds(view.OverlayOk, view)), "承認の確かめ: 「やめる」「承認する」が切れない");
        Check(facing.ScrollableHeight > 0 && facing.Focusable && facing.ViewportHeight > 60, $"承認の確かめ: 長い引数は、表を送って全部読める({facing.ScrollableHeight:0} / {facing.ViewportHeight:0})");
        var line = FindAll<TextBlock>(view.OverlayFacts).Single(t => t.Text == PanelEditor.JoinArgs(args));
        Check(line.TextTrimming == TextTrimming.None && line.TextWrapping != TextWrapping.NoWrap, "承認の確かめ: 引数は「…」で切らずに折り返す");
        view.CloseOverlay();
        Layout(view);

        // 出している間に変わったら、承認しない
        foreach (var (what, change) in new (string, Action)[]
        {
            ("場所", () => Put(other)),
            ("引数", () => ed.Apply(d => d with { Action = (ScriptAction)d.Action with { Args = [.. args, "--more"] } })),
            ("ファイルの中身", () => File.WriteAllText(path, "Write-Output 2")),
            ("選んでいるボタン", () => ed.SelectButton("a")),
            ("動作", () => ed.SetKind("media")),
        })
        {
            File.WriteAllText(path, "Write-Output 1");
            ed.SelectButton(id);
            Put(path);
            ed.AskApprove();
            change();
            view.ConfirmOverlay();
            Check(Saved(host, id)?.Action is not ScriptAction { Approved: true } && ed.ToastText.Text == Strings.Get("Approve_Stale") && ed.Toast.Visibility == Visibility.Visible, $"承認の確かめ: 出している間に{what}が変わったら承認せず、そう知らせる");
        }

        File.WriteAllText(path, "Write-Output 1");
        ed.SelectButton(id);
        Put(path);
        ed.AskApprove();
        view.ConfirmOverlay();
        Check(Now().Approved && PanelEditor.StatusOf(Now()) == ScriptStatus.Approved && !HandCell(ed, 1, 0).NeedsApproval && ed.PagesList.Rows[0].Approvals == 0, "何も変わらなければ承認できる(印も消える)");

        // 写しは承認も同じ(場所・引数・中身が同じ物)。引数を直したら、その写しだけが未承認に戻る
        ed.DuplicateSelected();
        var copied = ed.SelectedId!;
        Check(copied != id && Saved(host, copied)?.Action is ScriptAction { Approved: true }, "写したスクリプトは承認も写る(動く物は同じ)");
        FocusOn(ed.Fields.ScriptArgsBox);
        ed.Fields.ScriptArgsBox.Text = "--other";
        FocusOn(ed.LabelBox);
        Check(Saved(host, copied)?.Action is ScriptAction { Approved: false, Args: ["--other"] } && Now().Approved, "引数を直すと、直した方だけが未承認に戻る");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
    }

    /// <summary>1 秒ごとの描き直し・ほかの設定の保存・端末でのトグルの切り替えで、部品を作り直さず、変わった鍵だけを描く。</summary>
    private static void CheckStill(AppHost host, MainView view, PanelEditor ed)
    {
        foreach (var (what, set) in new (string, Action)[]
        {
            ("何も選んでいない", () => ed.SelectNothing()),
            ("空のマス", () => ed.PickCell(1, 0)),
            ("ボタン", () => ed.SelectButton("c")),
            ("動作の一覧を開いた", () => ed.Fields.OpenGallery()),
            ("長く押した時がマルチ", () =>
            {
                ed.SelectButton("a");
                ed.ApplyCurrent(new MultiAction { Steps = [new MultiStep(), new MultiStep { Action = new KeysAction { Steps = [new KeyStep { Key = "F5" }] } }] }, isLong: true);
                ed.SelectPart(1, isLong: true);
            }),
            ("長く押した時の動作を選んでいる", () =>
            {
                ed.SelectButton("c");
                LongPick(ed, LongMode.Action);
            }),
        })
        {
            set();
            Layout(view);
            var parts = FindAll<FrameworkElement>(ed).ToList();
            var drawn = FindAll<KeyFace>(ed).Sum(f => f.Drawn);
            for (var i = 0; i < 5; i++)
            {
                view.Refresh();
                view.UpdateLayout();
                Pump();
            }

            Await(host.ApplySettingsAsync(host.Settings with { ScriptTimeoutSec = host.Settings.ScriptTimeoutSec + 1 }));
            view.Refresh();
            view.UpdateLayout();
            Check(FindAll<FrameworkElement>(ed).SequenceEqual(parts), $"{what}: 描き直しても、部品は 1 つも作り直さない({parts.Count} 個)");
            Check(FindAll<KeyFace>(ed).Sum(f => f.Drawn) == drawn, $"{what}: 変わらない鍵は描かない");
        }

        // 端末がトグルを押した: 選んでいない間は、点いた鍵の 1 枚だけが変わる
        ed.SelectNothing();
        Layout(view);
        var all = FindAll<FrameworkElement>(ed.Board).ToList();
        var changed = 0;
        foreach (var cell in ed.Board.Items)
        {
            cell.PropertyChanged += (_, e) => changed += e.PropertyName == nameof(PanelCell.Look) ? 1 : 0;
        }

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = PanelEdit.ReplacePage(host.Settings.Panel, "work", p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == "b" ? b with { Color = "green" } : b)] }),
        }));
        view.Refresh();
        view.UpdateLayout();
        Check(changed == 1 && FindAll<FrameworkElement>(ed.Board).SequenceEqual(all), $"1 つのボタンの色が変わったら、その鍵だけが変わる: {changed}");

        // 一覧を引き寄せて作った絵: ページを替えても、升の数が同じなら部品は同じ
        ed.OpenPage("chat");
        Layout(view);
        all = [.. FindAll<FrameworkElement>(ed.Board)];
        ed.CopyPage("chat");
        Layout(view);
        Check(ed.PageId != "chat" && FindAll<FrameworkElement>(ed.Board).SequenceEqual(all), "同じ行と列のページへ替えても、升の部品は使い回す");
    }

    /// <summary>幅の 3 段(並び・はみ出し・選びと打ちかけが残る)、下絵の比、低い窓のキーの案内、ページの札の送り、8 列 6 行。</summary>
    private static void CheckStages(AppHost host, MainView view, PanelEditor _)
    {
        var ed = new PanelEditor();
        ed.Attach(host, _ => { });
        ed.SelectButton("a");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "打っている途中";
        var cell = ed.Board.Items[0];
        foreach (var (stage, width, height) in new[] { ("広い", 1400.0, 900.0), ("広いの端", 1000, 700), ("中", 999, 800), ("中の端", 760, 700), ("狭い", 759, 700), ("いちばん狭い", 640, 412), ("また広い", 1400, 900) })
        {
            HandSize(ed, width, height);
            var (pages, board, side, frame) = (HandBounds(ed.PagesList, ed), HandBounds(ed.Board, ed), HandBounds(ed.Side, ed), HandBounds(ed.Board.Host, ed));
            var where = width switch
            {
                >= 1000 => pages.Right <= board.Left && board.Right <= side.Left && pages.Width == 180 && side.Width == 320 && side.Bottom <= height,
                >= 760 => pages.Bottom <= board.Top && board.Right <= side.Left && side.Top == pages.Top && side.Width == 320 && side.Bottom <= height,
                _ => pages.Bottom <= board.Top && board.Bottom <= side.Top && ed.Scroll.ScrollableHeight > 0,
            };
            Check(where && pages.Left >= 0 && side.Right <= width && ed.Scroll.ExtentWidth <= width, $"{stage}({width}): ページ・下絵・欄の並び(ページ {pages} 下絵 {board} 欄 {side})");
            Check(frame.Left >= board.Left && frame.Right <= board.Right && Math.Abs((frame.Width / frame.Height) - (916.0 / 472)) < 0.02, $"{stage}: 下絵は端末と同じ比で、はみ出さない({frame.Width}x{frame.Height})");
            Check(ed.SelectedId == "a" && ed.LabelBox.Text == "打っている途中" && ed.Board.Items[0] == cell && HandItem(ed, 0, 0).IsSelected, $"{stage}: 選びと打ちかけが残る");
        }

        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(ed), null);
        HandSize(ed, 900, 1000);
        var tall = ed.Board.Keys.Visibility == Visibility.Visible;
        HandSize(ed, 900, 440);
        Check(tall && ed.Board.Keys.Visibility != Visibility.Visible && HandBounds(ed.Board.OffView, ed).Bottom <= 440, "低い窓では、キーの案内を畳んで下絵に場所を空ける(切り替えは残る)");

        // 知らせの札は下に重なる: 案内に半分かかる高さでは、出ている間だけ案内を畳む
        var heights = Enumerable.Range(0, 28).Select(i => 1000.0 - (20 * i)).ToList();
        (bool Keys, Rect Board) At(double height)
        {
            HandSize(ed, 900, height);
            return (Shown(ed.Board.Keys), HandBounds(ed.Board.Host, ed));
        }

        var plain = heights.ConvertAll(At);
        ed.Say("知らせ", undo: true);
        var told = heights.ConvertAll(h =>
        {
            var at = At(h);
            return (at.Keys, at.Board, Clear: !at.Keys || HandBounds(ed.Board.Keys, ed).Bottom <= HandBounds(ed.Toast, ed).Top);
        });
        var (shows, keeps) = (plain.Count(p => p.Keys), told.Count(t => t.Keys));
        Check(told.All(t => t.Clear) && keeps > 0 && keeps < shows, $"知らせの札が、キーの案内に半分かからない(案内の出る高さ {shows} → {keeps} / {heights.Count})");
        Check(told.Select(t => t.Board).SequenceEqual(plain.Select(p => p.Board)), "知らせの札が出ても、下絵は動かない");
        Click(FindAll<Button>(ed.Toast).Single(b => b != ed.ToastUndo));
        Check(heights.ConvertAll(At).SequenceEqual(plain), "札を閉じると、案内が戻る");

        // ページの札: 幅で列の数が決まり、開いているページが送りの外に隠れない。縦の列でも
        var many = Enumerable.Range(1, 20).Select(i => new PanelPageDef { Id = "p" + i, Name = "ページ " + i }).ToList();
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new DeskSlate.Core.Panel { Pages = [.. many.Skip(1), FullPage()] } }));
        ed.Refresh();
        foreach (var (width, columns) in new[] { (1400.0, 1), (900.0, 2), (656.0, 3) })
        {
            HandSize(ed, width, 700);
            Check(ed.PagesList.List.Tag is int n && n == columns, $"札の列の数({width}): {ed.PagesList.List.Tag}");
            foreach (var id in new[] { "p20", "p2", "p11" })
            {
                ed.OpenPage(id);
                HandSize(ed, width, 700);
                var row = (ListBoxItem)ed.PagesList.List.ItemContainerGenerator.ContainerFromItem(ed.PagesList.Rows.Single(r => r.Id == id));
                var top = row.TranslatePoint(default, ed.PagesList.Scroll).Y;
                Check(top > -1 && top + row.ActualHeight < ed.PagesList.Scroll.ViewportHeight + 1, $"開いているページの行が見える({width}, {id}): {top:0} / {ed.PagesList.Scroll.ViewportHeight:0}");
            }
        }

        Check(!ed.PagesList.AddButton.IsEnabled, "20 ページあれば、足すボタンは押せない");

        // 8 列 6 行(42 個)のページを開く: 鍵は 1 枚に 1 回だけ描く。かかった時間は報告のために出す(機械で揺れるので、試験の合否には使わない)
        HandSize(ed, 1400, 900);
        ed.OpenPage("p2");
        HandSize(ed, 1400, 900);
        var times = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var watch = Stopwatch.StartNew();
            ed.OpenPage("page-full");
            ed.UpdateLayout();
            times.Add(watch.Elapsed.TotalMilliseconds);
            if (i == 0)
            {
                var faces = FindAll<KeyFace>(ed.Board.Cells).ToList();
                Check(faces.Count == 48 && faces.All(f => f.Drawn == 1), $"8 列 6 行を開くと、鍵は 1 枚に 1 回だけ描く: {faces.Count} 枚・{faces.Sum(f => f.Drawn)} 回");
                Check(faces.All(f => VisualTreeHelper.GetDrawing(f) is not null || f.Look is null), "ボタンのある鍵には絵がある");
            }

            ed.OpenPage("p2");
            HandSize(ed, 1400, 900);
        }

        Console.WriteLine($"INFO 8x6 のページを開く: 1 回目 {times[0]:0} ms、2〜6 回目の中央 {times.Skip(1).Order().ElementAt(2):0} ms");
    }
}
