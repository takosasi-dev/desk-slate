// パネルの編集の記号の確かめ: 自分の画像(選ぶ・エクスプローラーから落とす・待つ間に移る・読めない・しまえない・ファイルが無い)、記号 57 個、ラベルの無い鍵の大きな記号、長く押す印。
// 画像は全部ここで作る(依頼者のファイルは読まない)。選ぶ窓は偽の選び口、落とすのは本物の DragOver・Drop のイベントを部品に渡す。
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>単色の画像のファイル。</summary>
    private static string PictureAt(string dir, string name, Brush color, int w = 200, int h = 200)
    {
        var path = Path.Combine(dir, name);
        SavePicture(new PngBitmapEncoder(), path, DrawnPicture(w, h, dc => dc.DrawRectangle(color, null, new Rect(0, 0, w, h))));
        return path;
    }

    /// <summary>自分の画像の記号の、真ん中の色(画像でなければ null)。</summary>
    private static Color? PictureColor(PanelEditor ed, string? icon) => ed.PictureOf(icon) is { } p ? PicturePixel(p, p.PixelWidth / 2, p.PixelHeight / 2) : null;

    /// <summary>エクスプローラーから引いてきたふり(本物の OLE は使わず、WPF のイベントを直接出す)。at は部品の中の点。</summary>
    private static DragEventArgs HandFiles(UIElement target, RoutedEvent kind, Point at, params string[] files)
    {
        var data = new DataObject(DataFormats.FileDrop, files);
        var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
            [data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, target, at], null)!;
        e.RoutedEvent = kind;
        target.RaiseEvent(e);
        return e;
    }

    /// <summary>「画像を選ぶ…」から記号になるまで: 画面を止めない・絵がどこにも出る・描き直しで作り直さない・外す・元に戻す・写し。</summary>
    private static void CheckPicturePick(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (pick, green) = (ed.Inspector.IconPick, PictureAt(dir, "pick-green.png", Brushes.Lime));
        PickKind? asked = null;
        ed.Pick = kind =>
        {
            asked = kind;
            return green;
        };
        ed.SelectButton("a");
        Layout(view);
        var first = HandState(host);
        Click(pick.PictureButton);
        Check(asked == PickKind.Picture && pick.NowName.Text == Strings.Get("Picture_Reading") && HandState(host) == first, "「画像を選ぶ…」: 読むのは画面の外で、読んでいる間はそう出す");
        Check(WaitFor(() => PanelLimits.PictureOf(Saved(host, "a")!.Icon) is not null), "読み終わると記号になる");
        ed.UpdateLayout();
        var icon = Saved(host, "a")!.Icon!;
        var cell = HandCell(ed, 0, 0);
        Check(PictureColor(ed, icon) == Colors.Lime && host.Pictures.Read(PanelLimits.PictureOf(icon)!) is { } png && PictureStore.IsUsable(png), "しまった絵は、選んだ画像の物で、端末へ送ってよい形");
        Check(cell.Look is { Art: { } art, Symbol: null } && ReferenceEquals(art, ed.Inspector.Preview.Look!.Art) && ReferenceEquals(art, ed.PagesList.Rows[0].Dots!.Arts[0]) && ReferenceEquals(art, pick.NowArt.Source),
            "下絵・右の欄の鍵・ページの升目・記号の欄に、同じ絵が出る");
        Check(pick.NowName.Text == Strings.Get("Picture_Own") && Shown(pick.NowArt) && !Shown(pick.NowMark) && Shown(pick.RemoveButton) && !Shown(ed.Inspector.IconError), "記号の欄は「自分の画像」と小さな絵、「外す」");

        var (look, dots, drawn) = (cell.Look!, ed.PagesList.Rows[0].Dots, FindAll<KeyFace>(ed).Sum(f => f.Drawn));
        for (var i = 0; i < 5; i++)
        {
            ed.Refresh(force: true);
            ed.UpdateLayout();
        }

        Check(ReferenceEquals(cell.Look!.Art, look.Art) && ReferenceEquals(dots, ed.PagesList.Rows[0].Dots) && FindAll<KeyFace>(ed).Sum(f => f.Drawn) == drawn, "描き直しても、絵は作り直さず、鍵も描かない");

        // 動作を替えても、行き先のアプリを選んでも、自分で選んだ画像は残る
        ed.SetKind("openApp");
        ed.Fields.MakeFromApp("game.exe", Path.Combine(dir, "game.exe"));
        Check(Saved(host, "a") is { Action: OpenAction { Kind: "app" } } b && b.Icon == icon, "アプリを選んでも、自分の画像はアプリのアイコンに替わらない");
        ed.DuplicateSelected();
        Check(Saved(host, ed.SelectedId)!.Icon == icon && ed.SelectedId != "a", "複製にも写る");
        ed.Undo();
        ed.SelectButton("a");
        ed.Undo();
        ed.Undo();
        Check(Saved(host, "a") is { Action: MediaAction } c && c.Icon == icon, "動作だけを元に戻す");
        ed.Undo();
        Check(HandState(host) == first && cell.Look is { Art: null, Symbol: not null }, "もう 1 回で、前の記号へ");
        ed.Redo();
        Check(Saved(host, "a")!.Icon == icon && cell.Look.Art is not null, "やり直せる");

        Check(HandGoes(view, () =>
        {
            pick.RemoveButton.Focus();
            Click(pick.RemoveButton);
        }) == pick.PictureButton && Saved(host, "a")!.Icon is null && !Shown(pick.RemoveButton) && pick.NowName.Text == Strings.Get("Icon_None"), "「外す」と記号なしになり、フォーカスは消えたボタンに残らない");
        ed.Pick = _ => null;
        Click(pick.PictureButton);
        Check(!ed.IsReading("a", sideB: false) && Saved(host, "a")!.Icon is null, "選ぶ窓でやめれば、何も変わらない");
    }

    /// <summary>読んでいる間に: ほかのボタン・ほかのページへ移る・消す・記号を選び直す・別の画像を頼む・トグルでなくする・外で並びが変わる。</summary>
    private static void CheckPictureWait(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (red, blue) = (PictureAt(dir, "wait-red.png", Brushes.Red, 1600, 1600), PictureAt(dir, "wait-blue.png", Brushes.Blue));
        ed.SelectButton("a");
        var read = ed.UsePictureAsync("a", sideB: false, red);
        ed.SelectButton("c");
        Check(!ed.IsReading("c", sideB: false) && ed.Inspector.IconPick.NowName.Text != Strings.Get("Picture_Reading"), "ほかのボタンへ移ると、読んでいる印は付いてこない");
        Await(read);
        Check(PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Red && PanelLimits.PictureOf(Saved(host, "c")!.Icon) is null && ed.SelectedId == "c", "待つ間にほかのボタンへ移っても、頼んだボタンに入る(選びは動かない)");
        ed.Undo();

        read = ed.UsePictureAsync("a", sideB: false, blue);
        ed.OpenPage("chat");
        Await(read);
        Check(PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Blue && ed.PageId == "chat", "ほかのページを開いていても入る");
        ed.OpenPage("work");

        // 続けて 2 つ頼む: 後の方だけが入り、「元に戻す」も 1 回分
        var before = HandState(host);
        read = ed.UsePictureAsync("a", sideB: false, red);
        var second = ed.UsePictureAsync("a", sideB: false, PictureAt(dir, "wait-gold.png", Brushes.Gold));
        Await(Task.WhenAll(read, second));
        Check(PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Gold, "続けて別の画像を頼むと、後の方が残る");
        ed.Undo();
        Check(HandState(host) == before, "先に頼んだ方は、途中でも入らない(1 回で戻る)");

        ed.SelectButton("a");
        read = ed.UsePictureAsync("a", sideB: false, red);
        Pick(ed.IconPick, "star");
        Await(read);
        Check(Saved(host, "a")!.Icon == "star" && !ed.IsReading("a", sideB: false), "待つ間に記号を選び直したら、そちらを残す");

        read = ed.UsePictureAsync("a", sideB: false, red);
        ed.CutSelected();
        before = HandState(host);
        Await(read);
        Check(HandState(host) == before && !Shown(ed.Toast), "待つ間に消したボタンの分は、黙って捨てる");
        ed.Undo();

        // トグルの B の側
        ed.SelectButton("b");
        ed.SelectPart(1);
        Await(ed.UsePictureAsync("b", sideB: true, blue));
        Check(Saved(host, "b") is { Icon: null, Action: ToggleAction { On: true } t } && PictureColor(ed, t.IconB) == Colors.Blue && ed.Inspector.IconBPick.NowName.Text == Strings.Get("Picture_Own") && Shown(ed.Inspector.IconBPick.RemoveButton), "B の側の記号にもできる(A の側は変わらない)");
        Click(ed.Inspector.IconBPick.RemoveButton);
        Check(Saved(host, "b") is { Action: ToggleAction { IconB: null } }, "B の側の「外す」は「A と同じ」に");
        read = ed.UsePictureAsync("b", sideB: true, blue);
        ed.SetKind("next");
        before = HandState(host);
        Await(read);
        Check(HandState(host) == before, "待つ間にトグルでなくなったら、捨てる");

        // 画面の外で並びが変わった
        var kept = host.Backups.Take(host.Settings)!;
        ed.SelectButton("a");
        ed.Apply(d => d with { Label = "直した" });
        var then = host.Backups.Read(kept)!;
        lock (host.Pictures) // しまう手前で待たせる(機械が混んでいると、控えに戻す前に読み終わる)
        {
            read = ed.UsePictureAsync("a", sideB: false, blue);
            _ = host.ApplySettingsAsync(s => SettingsBackup.Restore(s, then)); // RestoreAsync の中身。待つと読み終わりが先に来うるので、待たない
            view.Refresh();
            before = HandState(host);
            Check(Saved(host, "a")!.Label == "A" && !read.IsCompleted, "読み終わる前に、控えに戻っている");
        }

        Await(read);
        Check(HandState(host) == before, "待つ間に設定の控えに戻したら、捨てる");
    }

    /// <summary>読めない・しまえない・ファイルが無い: どれも前の記号のまま、言葉で知らせる。</summary>
    private static void CheckPictureBad(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (side, bad) = (ed.Inspector, Path.Combine(dir, "bad.png"));
        File.WriteAllText(bad, "これは画像ではない");
        ed.SelectButton("a");
        Layout(view);
        var first = HandState(host);
        Await(ed.UsePictureAsync("a", sideB: false, bad));
        Check(HandState(host) == first && Shown(side.IconError) && side.IconError.Text == Strings.Get("Picture_Unreadable") && !Shown(ed.Toast) && side.IconPick.NowName.Text == Strings.Get("Icon_play"), $"読めない画像は、記号の欄の下に赤い文: {side.IconError.Text}");
        ed.Refresh(force: true);
        Check(Shown(side.IconError), "描き直しても、文は消えない");
        ed.Apply(d => d with { Color = "red" });
        Check(!Shown(side.IconError), "次に何かを直すと消える");
        Await(ed.UsePictureAsync("a", sideB: false, bad));
        ed.SelectButton("c");
        Check(!Shown(side.IconError), "ほかのボタンには出さない");
        var read = ed.UsePictureAsync("a", sideB: false, bad);
        Await(read);
        Check(!Shown(side.IconError) && Shown(ed.Toast) && ed.ToastText.Text == Strings.Get("Picture_Unreadable"), "ほかのボタンへ移っていれば、画面の下に出す");

        // 書きかけの「直す所へ」は、画像の文があっても、誤りのある所へ行く
        ed.SelectButton("a");
        ed.SetKind("openUrl");
        Await(ed.UsePictureAsync("a", sideB: false, bad));
        Check(Shown(side.IconError) && HandGoes(view, () => Click(ed.DraftFix)) == side.Root.TargetBox, "画像の文が出ていても、「直す所へ」は行き先の欄へ");
        ed.DiscardDraft();

        // トグルの B の側の欄
        ed.SelectButton("b");
        ed.SelectPart(1);
        Await(ed.UsePictureAsync("b", sideB: true, bad));
        Check(Shown(side.IconBError) && !Shown(side.IconError), "B の側の文は、B の記号の欄の下");
        ed.SelectPart(0);
        Await(ed.UsePictureAsync("b", sideB: true, bad));
        Check(!Shown(side.IconError) && Shown(ed.Toast), "B の側の欄を出していなければ、画面の下に出す");

        // ファイルが無い(消された・ほかの PC の設定を写した)
        ed.SelectButton("c");
        ed.Apply(d => d with { Icon = "img:0123456789abcdef" });
        Layout(view);
        Check(Saved(host, "c")!.Icon == "img:0123456789abcdef" && HandCell(ed, 1, 2).Look is { Art: null, Symbol: null } && side.IconError.Text == Strings.Get("Picture_Missing") && Shown(side.IconError) && ed.TryButton.IsEnabled && !Shown(ed.DraftNote),
            "ファイルの無い画像は、記号なしで出して、そう知らせる(ほかは使える)");
        Click(side.IconPick.RemoveButton);
        Check(Saved(host, "c")!.Icon is null && !Shown(side.IconError), "「外す」で片付く");
    }

    /// <summary>画像をしまえない(置き場に書けない)。</summary>
    private static void CheckPictureStuck(DataPaths paths)
    {
        var dir = Path.GetDirectoryName(paths.Settings)!;
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = HandPanel() }, new Fakes(), new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.PanelSection);
            var ed = view.PanelPage;
            var aside = paths.Icons + ".aside";
            if (Directory.Exists(paths.Icons))
            {
                Directory.Move(paths.Icons, aside);
            }

            File.WriteAllText(paths.Icons, ""); // フォルダの名前のファイルがあると、作れない
            try
            {
                ed.SelectButton("a");
                var first = HandState(host);
                Await(ed.UsePictureAsync("a", sideB: false, PictureAt(dir, "stuck.png", Brushes.Teal)));
                Check(HandState(host) == first && Shown(ed.Inspector.IconError) && ed.Inspector.IconError.Text == Strings.Get("Picture_NotSaved"), $"しまえない時は、そう出して前の記号のまま: {ed.Inspector.IconError.Text}");
            }
            finally
            {
                File.Delete(paths.Icons);
                if (Directory.Exists(aside))
                {
                    Directory.Move(aside, paths.Icons);
                }
            }

            view.Detach();
        });
    }

    /// <summary>エクスプローラーから落とす: ボタンの上なら記号、空のマスなら「開く」のボタン。落とす前に、どちらになるかの札を出す。右の欄の鍵と記号の欄にも落とせる。</summary>
    private static void CheckPictureDrop(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (red, blue, memo) = (PictureAt(dir, "drop-red.PNG", Brushes.Red), PictureAt(dir, "drop-blue.png", Brushes.Blue), Path.Combine(dir, "drop-memo.txt"));
        File.WriteAllText(memo, "");
        var (board, side) = (ed.Board, ed.Inspector);
        ed.SelectNothing();
        Layout(view);
        (string? Text, Rect Box) Over(int row, int col, params string[] files)
        {
            var e = HandFiles(board.Host, DragDrop.DragOverEvent, HandMid(ed, row, col), files);
            board.UpdateLayout();
            Check(e.Handled && e.Effects == (Shown(board.LandMark) ? DragDropEffects.Link : DragDropEffects.None), "落とせる時だけ、落とせる矢印を出す(元のファイルは動かさない)");
            return (Shown(board.LandMark) ? board.LandMark.Text : null, new Rect(Canvas.GetLeft(board.LandFrame), Canvas.GetTop(board.LandFrame), board.LandFrame.Width, board.LandFrame.Height));
        }

        var (symbol, button) = (Strings.Get("Drop_AsSymbol"), Strings.Get("Drop_AsButton"));
        Check(Over(0, 0, red) == (symbol, HandCell(ed, 0, 0).Box), "画像がボタンの上に来たら「記号にする」と、そのマスの枠");
        var mark = new Rect(Canvas.GetLeft(board.LandMark), Canvas.GetTop(board.LandMark), board.LandMark.ActualWidth, board.LandMark.ActualHeight);
        Check(mark.Width > 20 && new Rect(board.Host.RenderSize).Contains(mark) && mark.IntersectsWith(HandCell(ed, 0, 0).Box), $"札は、枠の中の、そのマスの上に出る: {mark}");
        Check(Over(1, 0, red) == (button, HandCell(ed, 1, 0).Box), "空のマスの上なら「開く」のボタン");
        Check(Over(0, 0, memo) == (button, HandCell(ed, 0, 2).Box) && Over(0, 0, red, blue) == (button, HandCell(ed, 0, 2).Box), "画像でない物と、2 つ以上の画像は、次の空のマスに「開く」のボタン");
        HandFiles(board.Host, DragDrop.DragLeaveEvent, default, red);
        Check(!Shown(board.LandMark) && board.LandFrame.Visibility != Visibility.Visible, "離れると、札と枠は消える");

        Over(0, 0, red);
        HandFiles(board.Host, DragDrop.DropEvent, HandMid(ed, 0, 0), red);
        Check(!Shown(board.LandMark) && ed.SelectedId == "a" && (ed.IsReading("a", sideB: false) || PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Red), "落とすと、そのボタンを選んで読み始める(もう読み終わっていてもよい)");
        Check(WaitFor(() => PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Red) && Saved(host, "a") is { Label: "A", Action: MediaAction } && HandPage(host, ed).Buttons.Count == 3, "落とした画像が、そのボタンの記号になる(動作とラベルは変わらない)");
        HandFiles(board.Host, DragDrop.DropEvent, HandMid(ed, 1, 0), blue);
        Check(HandAt(host, ed, 1, 0) is { Action: OpenAction { Kind: "file" } open } && open.Target == blue, "空のマスに落とした画像は、今までどおり「開く」のボタン");
        HandFiles(board.Host, DragDrop.DropEvent, HandMid(ed, 0, 0), memo);
        Check(PictureColor(ed, Saved(host, "a")!.Icon) == Colors.Red && HandAt(host, ed, 0, 2) is { Action: OpenAction { Kind: "file" } }, "ボタンの上でも、画像でない物は「開く」のボタン(記号は変わらない)");

        // 満員のページでも、ボタンの上の画像は受ける
        ed.OpenPage("game");
        for (var i = 0; i < 4; i++)
        {
            ed.CreateAt(i / 2, i % 2);
        }

        Layout(view);
        Check(Over(1, 1, red).Text == symbol && Over(1, 1, memo).Text is null, "空きの無いページでは、ボタンの上の画像だけを受ける");
        HandFiles(board.Host, DragDrop.DragLeaveEvent, default, red);

        // トグル: 下絵で見えている側へ
        ed.OpenPage("work");
        board.LitView.IsChecked = true;
        Layout(view);
        HandFiles(board.Host, DragDrop.DropEvent, HandMid(ed, 0, 1), blue);
        Check(WaitFor(() => Saved(host, "b")?.Action is ToggleAction { IconB: { } b } && PictureColor(ed, b) == Colors.Blue) && Saved(host, "b")!.Icon is null && Shown(side.LooksBFields), "「点いている時」を見ていれば、B の側の記号になる(B の欄が開く)");
        board.OffView.IsChecked = true;

        // 右の欄: 鍵の絵の上と、記号の欄の上
        ed.SelectButton("c");
        Layout(view);
        foreach (var (what, target, shown, path, color) in new (string, FrameworkElement, DropMark, string, Color)[] { ("鍵の絵", side.Stage, side.StageMark, red, Colors.Red), ("記号の欄", side.IconPick.NowRow, side.IconPick.PictureMark, blue, Colors.Blue) })
        {
            var mid = new Point(target.ActualWidth / 2, target.ActualHeight / 2);
            Check(HandFiles(target, DragDrop.DragOverEvent, mid, path) is { Handled: true, Effects: DragDropEffects.Link } && Shown(shown) && shown.Text == symbol, $"{what}: 画像が上に来たら「記号にする」");
            Check(HandFiles(target, DragDrop.DragOverEvent, mid, memo).Effects == DragDropEffects.None && !Shown(shown) && HandFiles(target, DragDrop.DragOverEvent, mid, red, blue).Effects == DragDropEffects.None && !Shown(shown), $"{what}: 画像でない物と、2 つ以上は受けない");
            HandFiles(target, DragDrop.DragEnterEvent, mid, path);
            HandFiles(target, DragDrop.DragLeaveEvent, mid, path);
            Check(!Shown(shown), $"{what}: 離れると札は消える");
            HandFiles(target, DragDrop.DropEvent, mid, memo);
            HandFiles(target, DragDrop.DropEvent, mid, path);
            Check(WaitFor(() => PictureColor(ed, Saved(host, "c")!.Icon) == color) && !Shown(shown), $"{what}: 落とすと記号になる");
        }

        ed.SelectButton("b");
        ed.SelectPart(1);
        Layout(view);
        HandFiles(side.Stage, DragDrop.DropEvent, new Point(20, 20), red);
        Check(WaitFor(() => Saved(host, "b")?.Action is ToggleAction t && PictureColor(ed, t.IconB) == Colors.Red) && Saved(host, "b")!.Icon is null, "B の側を直している間は、鍵の絵の上でも B の記号になる");
        HandFiles(side.IconPick.NowRow, DragDrop.DropEvent, new Point(20, 10), blue);
        Check(WaitFor(() => PictureColor(ed, Saved(host, "b")!.Icon) == Colors.Blue) && Saved(host, "b")?.Action is ToggleAction a && PictureColor(ed, a.IconB) == Colors.Red, "A の記号の欄に落とせば A の記号に");
    }

    /// <summary>記号の一覧: 57 個が名前と字形付きで並び、新しい名前でも絞り込める。</summary>
    private static void CheckIconChoices(AppHost host, MainView view, PanelEditor ed)
    {
        var (pick, pickB) = (ed.Inspector.IconPick, ed.Inspector.IconBPick);
        ed.SelectButton("a");
        pick.Open();
        Layout(view);
        Check(PanelLimits.Icons.Count == 57 && pick.Choices.Count == 59 && pickB.Choices.Count == 58 && pick.Choices.All(c => (c.Glyph.Length == 1) == c.Symbol is null && c.Name.Length > 0 && c.Name != c.Key) && pick.Choices.Select(c => c.Name).Distinct().Count() == 59, "記号は 57 個(と、なし・アプリのアイコン)。どれにも名前と字形がある");
        foreach (var key in new[] { "monitor", "headphones", "chat", "calendar", "trash", "game", "image", "bolt" })
        {
            pick.FilterBox.Text = Strings.Get("Icon_" + key);
            Check(pick.Cells.Items.Cast<IconChoice>().Any(c => c.Key == key), $"{key} を名前で絞り込める");
            Pick(pick, key);
            Check(Saved(host, "a")!.Icon == key && HandCell(ed, 0, 0).Look!.Symbol == Glyphs.SymbolOf(key) && pick.NowSymbol.Data == Glyphs.SymbolOf(key), $"{key} を選べて、鍵に端末と同じ絵が出る");
        }
    }

    /// <summary>ラベルも値も無い鍵の記号は、端末と同じ大きさ(KeyFit.Alone)。長く押す印・押している間だけの印は、面の右上の決まった所だけに出る。</summary>
    private static void CheckKeyAlone(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        ed.SelectButton("a");
        Layout(view);
        var cell = HandCell(ed, 0, 0);
        var fit = KeyFit.Of((float)cell.Dp.Width, (float)cell.Dp.Height);
        KeyFace OnBoard() => FindAll<KeyFace>(HandItem(ed, 0, 0)).Single();
        bool Drew(double width, double height)
        {
            Layout(view);
            return new[] { OnBoard(), ed.Inspector.Preview }.All(f => Math.Abs(f.Inside.Width - width) < 0.01 && Math.Abs(f.Inside.Height - height) < 0.01);
        }

        Check(OnBoard().Inside.Height > fit.Icon && OnBoard().Inside.Height < fit.Alone(), "ラベルがあれば、記号は小さいまま");
        foreach (var label in new[] { "", "   " })
        {
            ed.Apply(d => d with { Label = label });
            Check(Drew(fit.Alone(), fit.Alone()) && fit.Alone() > fit.Icon * 1.5, $"ラベルの無い鍵(「{label}」)の記号は大きい: {OnBoard().Inside}");
        }

        ed.LabelBox.Text = "打";
        Layout(view);
        Check(ed.Inspector.Preview.Inside.Width < fit.Alone() * 0.7, $"ラベルを打ち始めると、右の欄の鍵の記号はすぐに元の大きさ: {ed.Inspector.Preview.Inside}");
        ed.LabelBox.Text = "   ";
        Await(ed.UsePictureAsync("a", sideB: false, PictureAt(dir, "alone.png", Brushes.Lime, 600, 600)));
        Check(Drew(fit.Alone(192), fit.Alone(192)) && fit.Alone(192) > fit.Alone(), $"絵なら、面いっぱいの近くまで: {OnBoard().Inside}");
        ed.Apply(d => d with { Live = "clock" });
        Layout(view);
        Check(OnBoard().Inside.Height < fit.Alone(), "値を出すと、元の大きさ");

        // 押し方の印: 有る時と無い時で違う画素は、面の右上の決まった四角の中だけ
        var (w, h) = KeyFit.Cell(2, 3);
        var plain = new KeyLook("A", "blue", Glyphs.SymbolOf("play"), null, null, Lit: false, Hold: false);
        foreach (var (what, look, size, tall) in new[] { ("長く押すと動く物がある", plain with { Long = true }, 22, false), ("押している間だけ", plain with { Hold = true }, 14, true) })
        {
            var diff = Changed(FaceBits(plain, w, h), FaceBits(look, w, h), (int)w);
            var box = new Rect(w - KeyFit.Pad - size, 13 - (size / 2.0), size, size);
            Check(!diff.IsEmpty && Rect.Inflate(box, 1.5, 1.5).Contains(diff) && diff.Width > size * 0.5, $"{what}の印は、面の右上の {size} dp の四角の中: {diff}");
            Check(diff.Height > diff.Width * 0.4 == tall, $"{what}の印の形(横並びの点 3 つは平たく、下向きの矢は高い): {diff}");
        }

        // 輪の入らない低い升のつまみ: 端末と同じく、下の縁に音量の線(左右 12・下 5・太さ 3 dp、見本は半分)
        var (lw, lh) = KeyFit.Cell(6, 5);
        var dial = new KeyLook("音量", "teal", Glyphs.SymbolOf("volUp"), null, "50%", Lit: false, Hold: false, Dial: true);
        Check(DialFit.Of(KeyFit.Of((float)lw, (float)lh), true) is null, $"この升には輪が入らない: {lw}×{lh}");
        var low = FaceBits(dial, lw, lh);
        var ink = ((SolidColorBrush)Application.Current.FindResource("BtnTealInk")).Color;
        var y = (int)(lh - 4 - 5 - 1.5);
        bool Teal(double x) => (int)(((y * (int)lw) + (int)x) * 4) is var i && Math.Abs(low[i] - ink.B) + Math.Abs(low[i + 1] - ink.G) + Math.Abs(low[i + 2] - ink.R) < 24;
        Check(Teal(lw * 0.2) && Teal(lw * 0.45) && !Teal(lw * 0.6) && !Teal(6), $"低い升のつまみの、下の縁の線: y={y}");
    }

    /// <summary>鍵 1 つを等倍で描いた画素。</summary>
    private static byte[] FaceBits(KeyLook look, double w, double h)
    {
        var face = new KeyFace { Look = look, Cell = new Size(w, h) };
        var size = new Size(w, h);
        face.Measure(size);
        face.Arrange(new Rect(size));
        var picture = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(face);
        var bits = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(bits, picture.PixelWidth * 4, 0);
        return bits;
    }

    /// <summary>違う画素の全部を囲む四角。</summary>
    private static Rect Changed(byte[] a, byte[] b, int width)
    {
        var box = Rect.Empty;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (!a.AsSpan(i, 4).SequenceEqual(b.AsSpan(i, 4)))
            {
                box.Union(new Rect(i / 4 % width, i / 4 / width, 1, 1));
            }
        }

        return box;
    }
}
