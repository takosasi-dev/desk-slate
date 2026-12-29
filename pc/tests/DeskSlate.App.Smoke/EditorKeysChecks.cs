// パネルの編集を、マウスだけ・キーだけで使い切る確かめ(ページを足す → 動作を選ぶ → 直す → 並べ替える → 写す → 消す → 戻す)と、Esc・控え・引く・落とす・絞り込み・ページの一覧。
// 窓は出さない: 押す・引くは下絵の受け口(Press・DragTo・Land)、修飾キーの無いキーは本物のキーのイベント、修飾キーのある物はキーの受け口(BoardKey・RowKey・Shortcut)で渡す。
// フォーカスは論理フォーカスで見る。窓が無いと Focus() は論理フォーカスが空の時しか効かないので、外してから動かす(HandGoes)。メニューは開かずに項目を押す(Choose)。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>作業(2 行 3 列に A・B・C)・ゲーム(空)・会話(空)の 3 ページと、切り替えの決まり 3 つ。</summary>
    private static Panel HandPanel() => new()
    {
        Pages =
        [
            new PanelPageDef
            {
                Id = "work", Name = "work", Rows = 2, Cols = 3,
                Buttons =
                [
                    new PanelButtonDef { Id = "a", Row = 0, Col = 0, Label = "A", Color = "blue", Icon = "play", Action = new MediaAction() },
                    new PanelButtonDef { Id = "b", Row = 0, Col = 1, Label = "B", Color = "red", Action = new ToggleAction { On = true } },
                    new PanelButtonDef { Id = "c", Row = 1, Col = 2, Label = "C", Action = new KeysAction { Steps = [new KeyStep { Mods = ["ctrl"], Key = "C" }] } },
                ],
            },
            new PanelPageDef { Id = "game", Name = "game", Rows = 2, Cols = 2 },
            new PanelPageDef { Id = "chat", Name = "chat", Rows = 3, Cols = 3 },
        ],
        PageRules = [new PageRule { Exe = "game.exe", PageId = "game" }, new PageRule { Exe = "chat.exe", PageId = "chat" }, new PageRule { Exe = "talk.exe", PageId = "chat" }],
    };

    private static void CheckEditorHands(DataPaths paths)
    {
        var fakes = new Fakes();
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = HandPanel() }, fakes, new FakeAdb(), host =>
        {
            void Fresh(Action<AppHost, MainView, PanelEditor> check)
            {
                Await(host.ApplySettingsAsync(host.Settings with { Panel = HandPanel() }));
                var view = new MainView();
                view.Attach(host);
                view.ShowSection(MainView.PanelSection);
                Layout(view);
                check(host, view, view.PanelPage);
                view.Detach();
            }

            Fresh(CheckMouseOnly);
            Fresh(CheckKeysOnly);
            Fresh(CheckEscape);
            Fresh(CheckClip);
            Fresh(CheckPanelDrag);
            Fresh((h, v, ed) => CheckPanelDrop(h, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckGallery);
            Fresh(CheckActTurns);
            Fresh(CheckActFaces);
            Fresh(CheckFolderPlace);
            Fresh(CheckFolderSwap);
            Fresh(CheckFolderPages);
            Fresh((h, v, ed) => CheckSoundFields(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckSoundOutputs(h, v, ed, fakes));
            Fresh(CheckVolumeSlide);
            Fresh((h, v, ed) => CheckSoundDrop(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckTimerFields(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckAudioActs(h, v, ed, fakes));
            Fresh(CheckKeyDialFields);
            Fresh(CheckLiveOwn);
            Fresh((h, v, ed) => CheckCloseFields(h, v, ed, fakes));
            Fresh(CheckRandomFields);
            Fresh(CheckFolderOpen);
            Fresh(CheckActTabs);
            Fresh(CheckRefusedBack);
            Fresh(CheckPageList);
            Fresh(CheckPinSwitch);
            Fresh(CheckPinSlot);
            Fresh(CheckPinMiss);
            Fresh(CheckPinGone);
            Fresh(CheckPinFree);
            Fresh(CheckPinCopy);
            Fresh(CheckPinRedraw);
            Fresh(CheckPinLow);
            Fresh(CheckDraftUndo);
            Fresh(CheckFixDraft);
            Fresh(CheckListFocus);
            Fresh(CheckHalfDrag);
            Fresh(CheckReveal);
            Fresh(CheckPathBoxes);
            Fresh(CheckBoxesStay);
            Fresh(CheckTabOrder);
            Fresh((h, v, ed) => CheckApproveHard(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckOutside(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckLongTabs);
            Fresh(CheckLongHold);
            Fresh(CheckLongDraft);
            Fresh(CheckLongMulti);
            Fresh(CheckLongCopy);
            Fresh((h, v, ed) => CheckLongApprove(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckFieldNames);
            Fresh((h, v, ed) => CheckPicturePick(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckPictureWait(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckPictureBad(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckPictureDrop(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckIconChoices);
            Fresh((h, v, ed) => CheckImportCounts(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckImportApply(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckImportOdd(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh((h, v, ed) => CheckKeyAlone(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckBoxUndo);
            Fresh(CheckDraftWhole);
            Fresh((h, v, ed) => CheckTypedKept(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckRefusedKept);
            Fresh(CheckAppIcon);
            Fresh((h, v, ed) => CheckDropScript(h, v, ed, Path.GetDirectoryName(paths.Settings)!, fakes));
            Fresh((h, v, ed) => CheckTooManySteps(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckStepRows);
            Fresh(CheckGoneTargets);
            Fresh((h, v, ed) => CheckExportSafe(h, v, ed, Path.GetDirectoryName(paths.Settings)!));
            Fresh(CheckCopyDrafts);
            Fresh((h, v, ed) => CheckLateIcon(h, v, ed, fakes));
            Fresh(CheckStill);
            Fresh(CheckStages);
            Check(fakes.Opener.Opens == 0 && fakes.Keys.Sends == 0 && fakes.Scripts.Starts == 0, "編集の間に、開く・キー・スクリプトは 1 つも動かない");
            Check(fakes.Sounds.Played.Count == 0 && fakes.Audio.Switches.Count == 0 && fakes.Audio.Sets.Count == 0 && fakes.Mic.Sets == 0 && fakes.Focus.Calls == 0, "音・再生デバイス・音量・マイク・閉じるも、1 つも動かない");
        });
        CheckLongTry(paths);
        CheckActTry(paths);
        CheckPictureStuck(paths);
        CheckImportPictures(paths);
    }

    // ===== 道具 =====

    private static string HandState(AppHost host) => PanelFile.Export(host.Settings.Panel);

    private static PanelPageDef HandPage(AppHost host, PanelEditor ed) => host.Settings.Panel.Pages.Single(p => p.Id == ed.PageId);

    private static PanelButtonDef? HandAt(AppHost host, PanelEditor ed, int row, int col) => HandPage(host, ed).Buttons.SingleOrDefault(b => (b.Row, b.Col) == (row, col));

    private static PanelCell HandCell(PanelEditor ed, int row, int col) => ed.Board.Items.Single(c => (c.Row, c.Col) == (row, col));

    private static ListBoxItem HandItem(PanelEditor ed, int row, int col) => (ListBoxItem)ed.Board.Cells.ItemContainerGenerator.ContainerFromItem(HandCell(ed, row, col));

    /// <summary>そのマスの真ん中(下絵の中の px)。</summary>
    private static Point HandMid(PanelEditor ed, int row, int col)
    {
        var box = HandCell(ed, row, col).Box;
        return new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2));
    }

    private static void HandPress(PanelEditor ed, int row, int col)
    {
        ed.Board.Press(HandMid(ed, row, col));
        ed.Board.Land();
        ed.UpdateLayout();
    }

    private static void HandDrag(PanelEditor ed, (int Row, int Col) from, (int Row, int Col) to, bool copy = false)
    {
        ed.Board.Press(HandMid(ed, from.Row, from.Col));
        ed.Board.DragTo(HandMid(ed, to.Row, to.Col), copy);
        ed.Board.Land();
        ed.UpdateLayout();
    }

    private static object? HandFocus(MainView view) => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(view));

    /// <summary>フォーカスを外してから act をして、どこへ移ったかを返す(どこへも移らなければ null)。</summary>
    private static object? HandGoes(MainView view, Action act)
    {
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
        act();
        return HandFocus(view);
    }

    /// <summary>修飾キーの無いキーを押す(下りの受け口、使われなければ上りの受け口)。</summary>
    private static void HandType(UIElement at, Key key)
    {
        var down = KeyArgs(key, UIElement.PreviewKeyDownEvent);
        at.RaiseEvent(down);
        if (!down.Handled)
        {
            at.RaiseEvent(KeyArgs(key));
        }
    }

    /// <summary>フォーカスのある部品で押して、フォーカスの行き先を返す。動かなければ元の所に残す。</summary>
    private static object HandKey(MainView view, Key key)
    {
        var at = (UIElement)HandFocus(view)!;
        if (HandGoes(view, () => HandType(at, key)) is { } to)
        {
            return to;
        }

        FocusOn(at);
        return at;
    }

    /// <summary>動作の一覧の行のボタン(画面に並んでいる物)。</summary>
    private static Button HandRow(ActionGallery gallery, string key)
    {
        gallery.UpdateLayout();
        return FindAll<Button>(gallery).Single(b => b.DataContext is GalleryRow r && r.Item.Key == key);
    }

    /// <summary>1 つずつ操作して、その前と後を覚える。全部戻すと最初、やり直すと最後になり、途中も 1 つずつ同じ所を通る事を見る。</summary>
    private sealed class HandSteps(AppHost host, PanelEditor ed)
    {
        private readonly List<string> _states = [HandState(host)];

        public void Do(string what, Action act, Func<bool> ok)
        {
            act();
            ed.UpdateLayout();
            _states.Add(HandState(host));
            Check(_states[^1] != _states[^2] && ok(), what);
        }

        public void Back(string what, Action undo, Action redo)
        {
            for (var i = _states.Count - 2; i >= 0; i--)
            {
                undo();
                Check(HandState(host) == _states[i], $"{what}: 元に戻す {_states.Count - 1 - i} 回目");
            }

            Check(!ed.CanUndo && !ed.UndoButton.IsEnabled && ed.RedoButton.IsEnabled, $"{what}: 最初まで戻ったら、もう戻せない");
            for (var i = 1; i < _states.Count; i++)
            {
                redo();
                Check(HandState(host) == _states[i], $"{what}: やり直す {i} 回目");
            }

            Check(ed.CanUndo && !ed.RedoButton.IsEnabled, $"{what}: 最後までやり直した");
        }
    }

    // ===== 通し =====

    /// <summary>マウスだけ: 押す・引く・ボタン。</summary>
    private static void CheckMouseOnly(AppHost host, MainView view, PanelEditor ed)
    {
        var steps = new HandSteps(host, ed);
        steps.Do("マウス: ページを足す", () => Choose(ed.PagesList.AddMenu(), Strings.Get("Page_Blank")), () => host.Settings.Panel.Pages.Count == 4 && ed.PageId == host.Settings.Panel.Pages[3].Id);
        var before = HandState(host);
        HandPress(ed, 0, 1);
        Check(HandState(host) == before && ed.SlotFields.Visibility == Visibility.Visible && ed.SelectedId is null, "マウス: 空のマスを押すと「ここに作る」が出る(押しただけでは作らない)");
        steps.Do("マウス: 一覧の行を押すと、そのマスにその動作のボタンができる", () => Click(HandRow(ed.Gallery, "openUrl")),
            () => HandAt(host, ed, 0, 1) is { Color: "blue", Icon: "web" } b && b.Id == ed.SelectedId && b.Label == Strings.Get("Act_openUrl") && ed.Draft?.Action is OpenAction { Kind: "url" });
        Check(ed.DraftNote.Visibility == Visibility.Visible && HandCell(ed, 0, 1).Unsaved, "マウス: 行き先が決まるまでは書きかけ(鍵の隅にも印)");
        steps.Do("マウス: 欄に打って、ほかのマスを押すと決まる", () =>
        {
            FocusOn(ed.TargetBox);
            ed.TargetBox.Text = "https://example.com/page";
            HandPress(ed, 2, 4);
        }, () => HandAt(host, ed, 0, 1) is { Label: "example.com", Action: OpenAction { Kind: "url", Target: "https://example.com/page" } } && !HandCell(ed, 0, 1).Unsaved);
        HandPress(ed, 0, 1);
        steps.Do("マウス: 色を押す", () => ed.Inspector.ColorList.Children.OfType<RadioButton>().Single(r => r.Tag is "green").IsChecked = true, () => HandAt(host, ed, 0, 1)?.Color == "green");
        Click(ed.IconPick.ChangeButton);
        ed.UpdateLayout();
        steps.Do("マウス: 記号の格子を開いて押す", () => Click(FindAll<RadioButton>(ed.IconPick).Single(r => r.DataContext is IconChoice { Key: "star" })), () => HandAt(host, ed, 0, 1)?.Icon == "star" && ed.IconPick.IsOpen);
        Click(ed.IconPick.ChangeButton);
        Check(!ed.IconPick.IsOpen, "マウス: もう一度押すと格子を閉じる");
        steps.Do("マウス: 引いて動かす", () => HandDrag(ed, (0, 1), (2, 3)), () => HandAt(host, ed, 0, 1) is null && HandAt(host, ed, 2, 3)?.Label == "example.com" && ed.Draft is { Row: 2, Col: 3 });
        steps.Do("マウス: 「複製」で次の空のマスに写す", () => Click(ed.CopyButtonButton), () => HandAt(host, ed, 2, 4) is { Label: "example.com" } b && b.Id == ed.SelectedId && b.Id != HandAt(host, ed, 2, 3)!.Id);
        Click(ed.DeleteButtonButton);
        Check(view.Overlay.Visibility == Visibility.Visible, "マウス: 「消す」は確かめを出す");
        steps.Do("マウス: 確かめで消すと、そのボタンだけが消える", () => Click(view.OverlayOk), () => HandPage(host, ed).Buttons is [{ Row: 2, Col: 3 }] && ed.SlotFields.Visibility == Visibility.Visible);
        steps.Back("マウス", () => Click(ed.UndoButton), () => Click(ed.RedoButton));
        steps.Do("マウス: ページを消す", () => Choose(ed.PagesList.PageMenu(), Strings.Get("Panel_DeletePage")), () => host.Settings.Panel.Pages.Count == 3 && ed.Toast.Visibility == Visibility.Visible && ed.ToastUndo.Visibility == Visibility.Visible);
        Click(ed.ToastUndo);
        Check(host.Settings.Panel.Pages.Count == 4 && ed.PageId == host.Settings.Panel.Pages[3].Id && ed.Toast.Visibility != Visibility.Visible, "マウス: 知らせの「元に戻す」で、消したページが戻って開く");
    }

    /// <summary>キーだけ。フォーカスが途切れずに、次の操作の所へ行く事も見る。</summary>
    private static void CheckKeysOnly(AppHost host, MainView view, PanelEditor ed)
    {
        var steps = new HandSteps(host, ed);
        void Ctrl(Key key) => Check(ed.Board.BoardKey(key, ModifierKeys.Control), $"キー: Ctrl+{key} は下絵が受ける");
        PanelCell? Here() => (HandFocus(view) as ListBoxItem)?.DataContext as PanelCell;

        steps.Do("キー: ページを足すと、足したページの行にフォーカスがある", () => HandGoes(view, () => Choose(ed.PagesList.AddMenu(), Strings.Get("Page_Blank"))),
            () => HandFocus(view) is ListBoxItem { DataContext: PageRow row } && row.Id == host.Settings.Panel.Pages[3].Id && ed.PageId == row.Id);
        Check(HandKey(view, Key.F2) is TextBox, "キー: F2 で名前の欄へ");
        var name = (TextBox)HandFocus(view)!;
        steps.Do("キー: 名前を打って Enter", () =>
        {
            name.Text = "配信";
            name.RaiseEvent(KeyArgs(Key.Enter, UIElement.PreviewKeyDownEvent));
        }, () => HandPage(host, ed).Name == "配信" && ed.PagesList.Rows.All(r => !r.Editing));
        HandGoes(view, ed.PagesList.FocusRow);
        HandKey(view, Key.Enter);
        Check(Here() is { Row: 0, Col: 0 }, "キー: ページの行で Enter を押すと下絵へ");
        HandType(HandItem(ed, 0, 0), Key.Right);
        HandGoes(view, ed.EnterBoard); // 選んだマスへのフォーカスは、窓が無いので合わせ直す
        Check(Here() is { Row: 0, Col: 1 } && ed.SlotFields.Visibility == Visibility.Visible, "キー: 右で隣のマス(空のマスなら「ここに作る」)");
        HandKey(view, Key.Enter);
        Check(HandFocus(view) == ed.Gallery.FilterBox, "キー: 空のマスで Enter を押すと、動作の絞り込みへ");
        ed.Gallery.FilterBox.Text = Strings.Get("Act_text");
        steps.Do("キー: 絞り込んで Enter で作ると、最初に決める欄にいる", () => HandKey(view, Key.Enter), () => HandAt(host, ed, 0, 1)?.Label == Strings.Get("Act_text") && HandFocus(view) == ed.TypeBox);
        steps.Do("キー: 打って Esc で決まり、下絵のそのマスへ戻る", () =>
        {
            ed.TypeBox.Text = "おはようございます";
            Check(view.CloseOverlay(), "キー: 欄の中の Esc は窓をしまわない");
        }, () => HandAt(host, ed, 0, 1)?.Action is TextAction { Text: "おはようございます" } && Here() is { Row: 0, Col: 1 });
        HandKey(view, Key.Enter);
        Check(HandFocus(view) == ed.LabelBox, "キー: ボタンの上で Enter を押すと、欄の先頭(ラベル)へ");
        steps.Do("キー: ラベルを打って Enter", () =>
        {
            ed.LabelBox.Text = "あいさつ";
            ed.LabelBox.RaiseEvent(KeyArgs(Key.Enter));
        }, () => HandAt(host, ed, 0, 1)?.Label == "あいさつ");
        view.CloseOverlay();
        steps.Do("キー: Ctrl+下で動かす", () => HandGoes(view, () => Ctrl(Key.Down)), () => HandAt(host, ed, 1, 1)?.Label == "あいさつ" && Here() is { Row: 1, Col: 1 });
        steps.Do("キー: Ctrl+D で次の空のマスに写す", () => HandGoes(view, () => Ctrl(Key.D)), () => HandAt(host, ed, 1, 2)?.Label == "あいさつ" && Here() is { Row: 1, Col: 2 });
        Ctrl(Key.C);
        HandKey(view, Key.Home);
        Check(Here() is { Row: 0, Col: 0 }, "キー: Home で最初のマス");
        steps.Do("キー: 離れた空のマスに Ctrl+V", () => HandGoes(view, () => Ctrl(Key.V)), () => HandAt(host, ed, 0, 0)?.Label == "あいさつ" && Here() is { Row: 0, Col: 0 });

        // 消す: 確かめの最初のフォーカスは「やめる」。Tab で進む側へ行って Enter
        HandType(HandItem(ed, 0, 0), Key.Delete);
        HandGoes(view, Pump);
        Check(view.Overlay.Visibility == Visibility.Visible && HandFocus(view) == view.OverlayCancel, "キー: Delete は確かめを出し、最初は「やめる」にいる");
        HandKey(view, Key.Enter);
        Check(view.Overlay.Visibility != Visibility.Visible && HandAt(host, ed, 0, 0) is not null && Here() is { Row: 0, Col: 0 }, "キー: そのまま Enter ならやめて、元のマスへ戻る");
        HandType(HandItem(ed, 0, 0), Key.Delete);
        FocusOn(view.OverlayOk);
        steps.Do("キー: 進む側で Enter なら消えて、空いたマスにいる", () => HandKey(view, Key.Enter), () => HandAt(host, ed, 0, 0) is null && Here() is { Row: 0, Col: 0 });

        steps.Do("キー: Alt+上でページを前へ", () => HandGoes(view, () => ed.PagesList.RowKey(Key.Up, ModifierKeys.Alt)),
            () => host.Settings.Panel.Pages[2].Id == ed.PageId && HandFocus(view) is ListBoxItem { DataContext: PageRow row } && row.Id == ed.PageId);
        steps.Back("キー", () => Check(view.Shortcut(Key.Z, ModifierKeys.Control), "キー: Ctrl+Z"), () => Check(view.Shortcut(Key.Y, ModifierKeys.Control), "キー: Ctrl+Y"));

        // 隣のページ: 下絵にいたなら、替えた後も下絵にいる
        ed.OpenPage("work");
        HandGoes(view, ed.EnterBoard);
        var was = HandFocus(view);
        Check(ed.PageKey(Key.PageDown) && ed.PageId == "game" && was is ListBoxItem, "キー: Ctrl+PageDown で次のページ");
        Check(ed.PageKey(Key.PageUp) && ed.PageKey(Key.PageUp) && ed.PageId == "work", "キー: Ctrl+PageUp で前のページ(先頭ではそのまま)");
    }

    /// <summary>Esc は、内側から 1 段ずつ。する事が無ければ偽(窓をしまう)。</summary>
    private static void CheckEscape(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("a");
        ed.UpdateLayout();
        HandGoes(view, () => Click(ed.ChangeButton));
        Check(HandFocus(view) == ed.Inspector.Root.Gallery.FilterBox && ed.Inspector.Root.GalleryBox.Visibility == Visibility.Visible, "「変える」で一覧が開き、絞り込みにいる");
        Check(view.CloseOverlay() && ed.Inspector.Root.GalleryBox.Visibility != Visibility.Visible && ed.SelectedId == "a", "Esc 1 回目: 開いた一覧だけを閉じる");
        HandGoes(view, () => Click(ed.IconPick.ChangeButton));
        Check(view.CloseOverlay() && !ed.IconPick.IsOpen && ed.SelectedId == "a", "Esc: 記号の格子だけを閉じる");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "A2";
        Check(view.CloseOverlay() && Saved(host, "a")?.Label == "A2" && HandFocus(view) is ListBoxItem { DataContext: PanelCell { Id: "a" } }, "Esc: 打ちかけを決めて、下絵へ戻る");
        Check(view.CloseOverlay() && ed.SelectedId is null && ed.PageProps.Visibility == Visibility.Visible, "Esc: 選びをやめて、ページの設定を出す");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
        Check(!view.CloseOverlay(), "する事が無くなったら Esc を取らない(窓をしまう)");
        HandGoes(view, ed.PagesList.BeginRename);
        ed.PagesList.Editor(ed.PagesList.Rows[0])!.Text = "やめる名前";
        Check(view.CloseOverlay() && host.Settings.Panel.Pages[0].Name == "work" && !ed.PagesList.Rows[0].Editing, "名前を直している間の Esc は、直すのをやめる(元の名前のまま)");
    }

    // ===== 控え =====

    /// <summary>写す・切る・貼る・複製: 貼る先・新しい ID・ページをまたぐ・空きが無い時・書きかけと点灯の扱い。</summary>
    private static void CheckClip(AppHost host, MainView view, PanelEditor ed)
    {
        void Ctrl(Key key) => ed.Board.BoardKey(key, ModifierKeys.Control);
        Ctrl(Key.V);
        Check(HandPage(host, ed).Buttons.Count == 3 && !ed.CanUndo, "控えが空なら、貼っても何も起きない");
        ed.SelectButton("a");
        Ctrl(Key.C);
        Ctrl(Key.V);
        Check(HandAt(host, ed, 0, 2) is { Label: "A", Color: "blue", Icon: "play" } b && b.Id is not "a" && b.Id == ed.SelectedId, "ボタンの上で貼ると、次の空のマスに同じ見た目で置いて選ぶ(ID は新しい)");
        ed.PickCell(1, 0);
        Ctrl(Key.V);
        Check(HandAt(host, ed, 1, 0)?.Label == "A", "空のマスで貼ると、そこに置く");
        ed.SelectButton("c");
        Ctrl(Key.V);
        Check(HandAt(host, ed, 1, 1)?.Label == "A" && HandPage(host, ed).Buttons.Count == 6, "最後まで塞がっていれば、先頭から空きを探す");
        Check(HandPage(host, ed).Buttons.Select(x => x.Id).Distinct().Count() == 6, "どの写しも ID が違う");
        var full = HandState(host);
        Ctrl(Key.V);
        Check(HandState(host) == full && ed.Toast.Visibility == Visibility.Visible && ed.ToastText.Text == Strings.Get("Paste_Full"), "空きが無ければ、置かずにそう知らせる");
        ed.SelectButton("a");
        Ctrl(Key.D);
        Check(HandState(host) == full && ed.ToastText.Text == Strings.Get("Paste_Full"), "複製も同じ");

        // 点いているトグルの写しは消えた側から。切ったら消えて、別のページに貼れる
        ed.SelectButton("b");
        Ctrl(Key.X);
        Check(Saved(host, "b") is null && ed.SelectedId is null && HandCell(ed, 0, 1).IsEmpty && ed.SlotFields.Visibility == Visibility.Visible, "切ると消えて、空いたマスを選ぶ");
        ed.OpenPage("game");
        Ctrl(Key.V);
        Check(HandPage(host, ed).Buttons is [{ Row: 0, Col: 0, Label: "B", Action: ToggleAction { On: false } } t] && t.Id != "b", "別のページに貼れる。トグルの写しは消えている側から始まる");
        ed.Undo();
        ed.Undo();
        Check(Saved(host, "b")?.Action is ToggleAction { On: true } && host.Settings.Panel.Pages[1].Buttons.Count == 0, "2 回戻すと、切った物が点いたまま戻る");

        // 書きかけも写る。仮の動作は、置いたページで何も起きない形にする
        ed.OpenPage("chat");
        ed.CreateAt(0, 0, ActionCatalog.Get("openFile"));
        var made = ed.SelectedId;
        Ctrl(Key.C);
        ed.OpenPage("game");
        Ctrl(Key.V);
        Check(ed.Draft is { Action: OpenAction { Kind: "file" } } d && d.Id != made && Saved(host, ed.SelectedId)?.Action is PageAction { PageId: "game" } && ed.DraftNote.Visibility == Visibility.Visible,
            "書きかけのボタンの写しも書きかけ(押しても何も起きない)");

        // 打ちかけのまま写しても、打った字が入る
        ed.OpenPage("chat");
        ed.SelectButton(made);
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "打ちかけ";
        ed.DuplicateSelected();
        var twin = ed.Draft?.Label;
        ed.SelectButton(made);
        Check(twin == "打ちかけ" && ed.Draft?.Label == "打ちかけ" && HandAt(host, ed, 0, 1) is not null, "打ちかけの字を決めてから写す(書きかけのボタン)");
        ed.CreateAt(1, 1, ActionCatalog.Get("next"));
        made = ed.SelectedId;
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "打ちかけ 2";
        ed.DuplicateSelected();
        Check(Saved(host, made)?.Label == "打ちかけ 2" && HandAt(host, ed, 1, 2)?.Label == "打ちかけ 2", "打ちかけの字を決めてから写す");
        Check(ed.CellMenu().Items.Cast<MenuItem>().All(i => i.IsEnabled) && ed.CellMenu().Items.Count == 6, "右クリックでも、写す・切る・貼る・複製・固定・消す");
        ed.PickCell(2, 2);
        Check(ed.CellMenu().Items.Cast<MenuItem>().Count(i => i.IsEnabled) == 1, "空のマスの右クリックでは、貼るだけができる");
    }

    // ===== 引く・落とす =====

    /// <summary>引いて入れ替え・Ctrl で写し・やめる・引いている間の描き直しと元に戻す・一覧から引いて置く。打ちかけの後に押しても、字は元のボタンに入る。</summary>
    private static void CheckPanelDrag(AppHost host, MainView view, PanelEditor ed)
    {
        var bd = ed.Board;
        HandDrag(ed, (0, 0), (1, 2));
        Check(Saved(host, "a") is { Row: 1, Col: 2 } && Saved(host, "c") is { Row: 0, Col: 0 } && ed.SelectedId == "a", "ボタンの上に落とすと入れ替わる");
        ed.Undo();
        Check(Saved(host, "a") is { Row: 0, Col: 0 } && Saved(host, "c") is { Row: 1, Col: 2 }, "1 回で両方が元の所へ戻る");

        var still = HandState(host);
        bd.Press(HandMid(ed, 0, 0));
        bd.DragTo(HandMid(ed, 0, 0) + new Vector(1, 1));
        Check(!bd.IsMoving, "少し動いただけでは、引いた事にしない");
        bd.DragTo(HandMid(ed, 1, 0));
        Check(bd.IsMoving && HandCell(ed, 0, 0).Dragging && bd.LandFrame.Visibility == Visibility.Visible && Canvas.GetTop(bd.LandFrame) == HandCell(ed, 1, 0).Box.Y && bd.CopyMark.Visibility != Visibility.Visible, "引いている間は、落ちる所に点線の枠が出る");
        bd.DragTo(HandMid(ed, 1, 0), copy: true);
        Check(!HandCell(ed, 0, 0).Dragging && bd.CopyMark.Visibility == Visibility.Visible, "Ctrl を押している間は、元の鍵が残って写しの印が付く");
        view.Refresh();
        ed.Refresh(force: true);
        Check(bd.IsMoving, "引いている間に描き直しても、引くのが切れない");
        Check(!bd.BoardKey(Key.Delete, ModifierKeys.None) && view.Overlay.Visibility != Visibility.Visible, "引いている間は、キーで消さない");
        Check(view.CloseOverlay() && !bd.IsMoving && bd.Ghost.Visibility != Visibility.Visible, "引いている間の Esc は、引くのをやめる");
        bd.Land();
        Check(HandState(host) == still, "やめた後に離しても変わらない");

        HandDrag(ed, (0, 0), (1, 0), copy: true);
        Check(Saved(host, "a") is { Row: 0, Col: 0 } && HandAt(host, ed, 1, 0) is { Label: "A" } copied && copied.Id == ed.SelectedId, "Ctrl を押しながら離すと、写しを置く(元は残る)");
        HandDrag(ed, (0, 0), (0, 1), copy: true);
        Check(HandAt(host, ed, 0, 1)?.Id == "b" && HandAt(host, ed, 0, 2)?.Label == "A", "写しはボタンの上に重ねず、次の空のマスへ");

        // 引いている間に元に戻して、そのボタンが居なくなった
        bd.Press(HandMid(ed, 0, 2));
        bd.DragTo(HandMid(ed, 1, 1));
        ed.Undo();
        Check(!bd.IsMoving && HandAt(host, ed, 0, 2) is null, "引いているボタンが元に戻して消えたら、引くのをやめる");
        var after = HandState(host);
        bd.Land();
        Check(HandState(host) == after, "離しても、何も動かない");

        // 一覧の動作を引いて置く
        ed.SelectNothing();
        bd.BeginPlace(ActionCatalog.Get("lock"), new Point(-300, 40));
        Check(bd.IsMoving && bd.LandFrame.Visibility != Visibility.Visible, "一覧から引き始めた時、下絵の外では落ちる所が無い");
        bd.Land();
        Check(HandState(host) == after, "下絵の外で離せば、置かない");
        bd.BeginPlace(ActionCatalog.Get("lock"), new Point(-300, 40));
        bd.DragTo(HandMid(ed, 0, 2));
        bd.Land();
        Check(HandAt(host, ed, 0, 2) is { Action: PowerAction { Command: "lock" }, Icon: "lock" } placed && placed.Id == ed.SelectedId, "一覧から引いて、下絵のマスに置く");

        // 打っている途中に、ほかのマスを押す: 字は元のボタンに入る
        ed.SelectButton("a");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "途中の字";
        HandPress(ed, 1, 2);
        Check(Saved(host, "a")?.Label == "途中の字" && Saved(host, "c")?.Label == "C" && ed.LabelBox.Text == "C", "打ちかけでほかのボタンを押すと、字は元のボタンに入る");
        FocusOn(ed.LabelBox);
        ed.LabelBox.Text = "もう 1 つ";
        ed.OpenPage("game");
        Check(Saved(host, "c")?.Label == "もう 1 つ", "ページを替えても同じ");
    }

    /// <summary>エクスプローラーから落とす: exe・ショートカット・フォルダ・ファイル・アドレス。受けない物は置かずに理由を出す。</summary>
    private static void CheckPanelDrop(AppHost host, PanelEditor ed, string dir)
    {
        var (exe, lnk, txt, folder) = (Path.Combine(dir, "Sample Tool.exe"), Path.Combine(dir, "近道.lnk"), Path.Combine(dir, "memo.txt"), Path.Combine(dir, "配信の素材"));
        foreach (var file in new[] { exe, lnk, txt })
        {
            File.WriteAllText(file, "");
        }

        Directory.CreateDirectory(folder);
        void Drop(string format, object data, int row, int col) => ed.Board.DropData(new DataObject(format, data), HandMid(ed, row, col));
        PanelButtonDef? At(int row, int col) => HandAt(host, ed, row, col);

        ed.OpenPage("chat");
        Drop(DataFormats.FileDrop, new[] { exe }, 1, 1);
        Check(At(1, 1) is { Label: "Sample Tool", Icon: "exe", Action: OpenAction { Kind: "app", FocusIfRunning: true, Args.Count: 0 } a } b && a.Target == exe && b.Id == ed.SelectedId, "exe を落とすと「アプリを開く」(動いていれば前へ出す・アプリのアイコン)");
        Drop(DataFormats.FileDrop, new[] { lnk, folder, txt }, 1, 1);
        Check(At(1, 2) is { Label: "近道", Action: OpenAction { Kind: "file" } l } && l.Target == lnk && At(2, 0) is { Label: "配信の素材", Action: OpenAction { Kind: "folder" } } && At(2, 1) is { Label: "memo", Action: OpenAction { Kind: "file" } },
            "いくつも落とすと、そのマスから順に空いている所へ(ショートカットはファイルとして・フォルダは名前で)");
        ed.Undo();
        Check(HandPage(host, ed).Buttons.Count == 1, "1 度に落とした分は、1 回で戻る");
        Drop(DataFormats.UnicodeText, " https://example.com/watch?v=1 \r\n", 0, 0);
        Check(At(0, 0) is { Label: "example.com", Action: OpenAction { Kind: "url", Target: "https://example.com/watch?v=1" } }, "http と https のアドレスの字は「Web ページを開く」");

        var before = HandState(host);
        foreach (var text in new[] { "ftp://example.com/", "javascript:alert(1)", "file:///C:/Windows/notepad.exe", "ただの字", @"C:\Windows\System32\cmd.exe /c dir" })
        {
            Drop(DataFormats.UnicodeText, text, 0, 1);
            Check(HandState(host) == before && ed.ToastText.Text == Strings.Get("Drop_Refused") && ed.Toast.Visibility == Visibility.Visible, $"受けない字は置かない: {text}");
        }

        Drop(DataFormats.FileDrop, new[] { Path.Combine(dir, "無いファイル.exe") }, 0, 1);
        Check(HandState(host) == before, "無いファイルは置かない");
        Drop(DataFormats.FileDrop, new[] { @"\\localhost\no-such-share\tool.exe" }, 0, 1);
        Check(HandState(host) == before && ed.Toast.Visibility == Visibility.Visible, "ネットワークの場所は置かない");
    }

    // ===== 動作の一覧 =====

    /// <summary>絞り込み(名前・説明・よみ・塊)、PC でオフの印、置いた時の既定、トグルとマルチの中の一覧。</summary>
    private static void CheckGallery(AppHost host, MainView view, PanelEditor ed)
    {
        List<string> Keys() => [.. ed.Gallery.Rows.Select(r => r.Item.Key)];
        List<string> Find(string text)
        {
            ed.Gallery.FilterBox.Text = text;
            return Keys();
        }

        Check(Keys().Count == 45 && ed.Gallery.List.Items.OfType<GalleryHead>().Count() == 11, "動作の一覧は 45 行・11 個の塊");
        Check(ActionCatalog.All.All(i => i.Name.Length is > 0 and <= PanelLimits.MaxLabel && i.Line.Length > 0 && Strings.TryGet("ActYomi_" + i.Key) is { Length: > 0 }), "どの動作にも、ラベルに入る長さの名前・説明・よみがある");
        ed.UpdateLayout();
        var lines = FindAll<TextBlock>(ed.Gallery.List).Where(t => t.DataContext is GalleryRow r && t.Text == r.Line).ToList();
        Check(lines.Count == 45 && lines.All(t => t.ActualHeight is > 0 and < 20), $"どの説明も、右の欄の幅で 1 行に入る: {lines.Count} 行、割れた物: {string.Join(" | ", lines.Where(t => t.ActualHeight >= 20).Select(t => t.Text))}");
        foreach (var item in ActionCatalog.All)
        {
            Check(Find(item.Name).Contains(item.Key) && Strings.Get("ActYomi_" + item.Key).Split(' ').All(y => Find(y).Contains(item.Key)), $"名前でも、よみのどれでも見つかる: {item.Key}");
        }

        Check(Find("OBS と無関係な語").Count == 0 && ed.Gallery.None.Visibility == Visibility.Visible, "当たらなければ、無いと出す");
        Check(Find("ｃｔｒｌ").Contains("keys") && Find("CTRL").Contains("keys"), "全角・大文字でも同じ");
        ed.Gallery.FilterBox.Text = "";
        Check(Keys().Count == 45 && ed.Gallery.None.Visibility != Visibility.Visible, "空にすると全部に戻る");

        // PC でオフ: 置けるが、そう添える
        Await(host.ApplySettingsAsync(host.Settings with { AllowPowerActions = false, AllowScriptActions = false, AllowKeyActions = true }));
        view.Refresh();
        ed.SelectNothing();
        ed.UpdateLayout();
        Check(ed.Gallery.Rows.Where(r => r.Off).Select(r => r.Item.Key).SequenceEqual([.. ActionCatalog.All.Where(i => i.Kind == "obs").Select(i => i.Key), "script", "lock", "sleep"]) && ed.Gallery.Rows.Single(r => r.Item.Key == "lock").Help.Contains(Strings.Get("Gallery_Off"), StringComparison.Ordinal),
            "PC で切ってある種類の行に「今は PC でオフ」と添える(読み上げにも)");
        ed.PickCell(1, 0);
        Click(HandRow(ed.Gallery, "lock"));
        Check(HandAt(host, ed, 1, 0) is { Action: PowerAction { Command: "lock" }, Label: { } label, Color: "gray", Icon: "lock" } && label == Strings.Get("Act_lock") && ed.Fields.KindOffNote.Visibility == Visibility.Visible
            && HandCell(ed, 1, 0).Look!.Marks.Contains(Glyphs.Stop, StringComparison.Ordinal) && HandCell(ed, 1, 0).Status.Contains(Strings.Get("Gallery_Off"), StringComparison.Ordinal), "オフの種類も置ける。鍵の隅の印と言葉・欄の案内が付く");

        // どの動作も、既定の名前・色・記号で置ける
        ed.OpenPage("chat");
        var bare = HandState(host);
        foreach (var item in ActionCatalog.All)
        {
            ed.CreateAt(0, 0, item);
            var made = Saved(host, ed.SelectedId);
            Check(made?.Label == item.Label && made.Color == item.Color && made.Icon == item.Icon && made.Live == (item.Key == "output" ? "output" : null) && ActionCatalog.Of(ed.Draft?.Action, host.Settings.Panel) == item, $"置いた時の名前・色・記号・値: {item.Key}");
            ed.Undo();
            Check(HandState(host) == bare, $"元に戻す 1 回で、置く前と同じ: {item.Key}");
        }

        // 中の一覧(トグルの側)には、トグル・マルチと、押し方に自分の意味がある物と、フォルダが無い
        ed.OpenPage("work");
        ed.SelectButton("b");
        ed.Fields.OpenGallery();
        Check(ed.Fields.Gallery.Rows.Select(r => r.Item.Key).Order().SequenceEqual(ActionCatalog.All.Select(i => i.Key).Except(["toggle", "multi", "hold", "micHold", "random", "timer", "stopwatch", "counter", "volDial", "balance", "keyDial", "folder"]).Order()), "トグルの側の一覧には、入れられる物だけ");
        ed.Fields.CloseGallery();
    }

    // ===== ページ =====

    /// <summary>行の中身・引いて並べ替え・Alt+矢印・名前・写し・消して戻す・最後の 1 ページ・20 ページ・自動で出すアプリ。</summary>
    private static void CheckPageList(AppHost host, MainView view, PanelEditor ed)
    {
        var list = ed.PagesList;
        string Order() => string.Join(' ', host.Settings.Panel.Pages.Select(p => p.Name));
        Point Mid(int i) => HandPageMid(ed, i);

        Check(list.Rows.Select(r => r.Apps).SequenceEqual(["", "game.exe", Strings.Format("Page_AppsMore", "chat.exe", 1)]) && list.Rows[2].Tip.Contains("talk.exe", StringComparison.Ordinal), "行に、自動で出すアプリ(2 つ目からは数。ToolTip に全部)");
        Check(list.Rows[0].Dots is { } dots && dots.Same(PageDots.Of(host.Settings.Panel.Pages[0])) && !dots.Same(PageDots.Of(host.Settings.Panel.Pages[1])), "小さな升目の絵は、そのページのボタンの色");

        // 引いて並べ替え
        var rows = list.Rows.ToList();
        list.Drag.Press(0, Mid(0));
        list.Drag.DragTo(Mid(2));
        Check(list.Drag.Moving && Order() == "work game chat", "引いている間は、まだ並びを変えない");
        list.Drag.Drop();
        Check(Order() == "game chat work" && ed.PageId == "work" && list.Rows.SequenceEqual(rows), "離すと並べ替わる。開いているページは同じ(行の部品は作り直さない)");
        ed.UpdateLayout();
        list.Drag.Press(2, Mid(2));
        list.Drag.DragTo(Mid(0));
        Check(view.CloseOverlay() && Order() == "game chat work" && !list.Drag.Moving, "引いている間の Esc で元へ");
        ed.Undo();
        Check(Order() == "work game chat", "並べ替えも戻せる");
        Check(list.RowKey(Key.Down, ModifierKeys.Alt) && Order() == "game work chat" && list.RowKey(Key.Up, ModifierKeys.Alt) && list.RowKey(Key.Up, ModifierKeys.Alt) && Order() == "work game chat", "Alt+上下で並べ替え(端では止まる)");

        // 名前をその場で直す
        void Type(string text, Key key)
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
            list.BeginRename();
            var box = list.Editor(list.Rows[0])!;
            Check(list.Rows[0].Editing && box.Text == host.Settings.Panel.Pages[0].Name && box.SelectionLength == box.Text.Length, "名前の欄は、今の名前を全部選んで始まる");
            box.Text = text;
            box.RaiseEvent(KeyArgs(key, UIElement.PreviewKeyDownEvent));
            Check(!list.Rows[0].Editing, "Enter か Esc で終わる");
        }

        Type("  仕事  ", Key.Enter);
        Check(host.Settings.Panel.Pages[0].Name == "仕事" && list.Rows[0].Name == "仕事", "Enter で決まる(前後の空白は取る)");
        Type("だめ", Key.Escape);
        Type("   ", Key.Enter);
        Check(host.Settings.Panel.Pages[0].Name == "仕事", "Esc ならやめる。空の名前は受けない");
        list.BeginRename();
        list.Editor(list.Rows[0])!.Text = "作業";
        FocusOn(list.Editor(list.Rows[0])!);
        FocusOn(ed.UndoButton);
        Check(host.Settings.Panel.Pages[0].Name == "作業" && !list.Rows[0].Editing, "欄を離れても決まる");

        // 写し: すぐ後ろに、中身ごと。自分のページへ移るボタンは、写しのページへ
        ed.CreateAt(1, 0, ActionCatalog.Get("page"));
        ed.Apply(d => d with { Action = new PageAction { PageId = "work" } });
        Choose(list.PageMenu(), Strings.Get("Btn_Copy"));
        var copy = host.Settings.Panel.Pages[1];
        Check(copy.Id == ed.PageId && copy.Name == Strings.Format("Page_CopyName", "作業") && copy.Buttons.Count == 4 && copy.Buttons.Any(b => b.Action is PageAction p && p.PageId == copy.Id)
            && host.Settings.Panel.Pages.SelectMany(p => p.Buttons).Select(b => b.Id).Distinct().Count() == 8, "ページの写し(ボタンの ID は全部新しい)");
        ed.Undo();

        // 消す: 確かめは出さず、戻せる。決まりも一緒に戻る
        ed.OpenPage("chat");
        Check(list.RowKey(Key.Delete, ModifierKeys.None) && view.Overlay.Visibility != Visibility.Visible && Order() == "作業 game" && host.Settings.Panel.PageRules.Count == 1 && ed.PageId == "game", "Delete で、決まりごと消えて隣のページが開く");
        Check(ed.ToastText.Text == Strings.Format("Page_Deleted", "chat") && ed.ToastUndo.Visibility == Visibility.Visible, "消した事と「元に戻す」を 1 行で出す");
        Click(ed.ToastUndo);
        Check(Order() == "作業 game chat" && host.Settings.Panel.PageRules.Count == 3 && ed.PageId == "chat", "決まりごと戻って、そのページが開く");

        // 切り替えの決まり: 同じ exe はほかのページから移して、そう知らせる
        ed.SelectNothing();
        ed.RuleExeBox.Text = "GAME";
        ed.RuleExeBox.RaiseEvent(KeyArgs(Key.Enter));
        Check(host.Settings.Panel.PageRules.Count(r => r.Exe == "game.exe") == 1 && host.Settings.Panel.PageRules.Single(r => r.Exe == "game.exe").PageId == "chat" && ed.ToastText.Text == Strings.Format("Rule_Moved", "game.exe", "game") && ed.RuleExeBox.Text.Length == 0,
            "ほかのページに向いていた exe は移して、どこから移したかを知らせる");
        Check(ed.RulesList.Items.Count == 3 && list.Rows[2].Apps == Strings.Format("Page_AppsMore", "chat.exe", 2) && list.Rows[1].Apps.Length == 0, "決まりの一覧とページの行が、すぐ合う");

        // ひな形: 切り替えの決まりも足す。もう決まりのある exe なら足さない
        Choose(list.AddMenu(), Strings.Get("Template_discord"));
        Check(HandPage(host, ed).Buttons.Count == 7 && host.Settings.Panel.PageRules.Single(r => r.Exe == "discord.exe").PageId == ed.PageId, "ひな形のページに、そのアプリの切り替えの決まりも付く");
        Choose(list.AddMenu(), Strings.Get("Template_discord"));
        Check(host.Settings.Panel.PageRules.Count(r => r.Exe == "discord.exe") == 1 && host.Settings.Panel.PageRules.Single(r => r.Exe == "discord.exe").PageId == host.Settings.Panel.Pages[3].Id, "2 つ目のひな形は、決まりを奪わない");

        // 最後の 1 ページまで消す
        while (host.Settings.Panel.Pages.Count > 0)
        {
            ed.RemovePage(ed.PageId!);
        }

        Check(ed.NoPagesPanel.Visibility == Visibility.Visible && ed.PageArea.Visibility != Visibility.Visible && ed.Toast.Visibility == Visibility.Visible && ed.PageId is null, "最後のページを消すと、足す案内と「元に戻す」が出る");
        Check(HandGoes(view, () => Click(ed.FirstPageButton)) is ListBoxItem or null && host.Settings.Panel.Pages.Count == 1 && ed.PageArea.Visibility == Visibility.Visible, "案内のボタンで、最初のページを足す");
    }

    // ===== 書きかけ =====

    /// <summary>まだ登録できない動作のボタン: 端末へは何も起きない形で出る。元に戻す・やり直すは、書きかけも一緒に動く。</summary>
    private static void CheckDraftUndo(AppHost host, MainView view, PanelEditor ed)
    {
        ed.PickCell(1, 0);
        ed.CreateAt(1, 0, ActionCatalog.Get("script"));
        var id = ed.SelectedId!;
        Check(Saved(host, id)?.Action is PageAction { PageId: "work" } && ed.Draft?.Action is ScriptAction && ed.DraftNote.Visibility == Visibility.Visible && ed.DraftDiscard.Visibility != Visibility.Visible && !ed.TryButton.IsEnabled,
            "作ったばかりのスクリプトは、自分のページへ移る(= 何も起きない)形で保存し、「書きかけをやめる」は出さない");
        ed.Apply(d => d with { Label = "名前だけ" });
        Check(Saved(host, id) is { Action: PageAction } named && named.Label == Strings.Get("Act_script") && ed.Draft is { Label: "名前だけ", Action: ScriptAction }, "ラベルも書きかけ(動作が決まるまで、端末では作った時の名前)");
        ed.Undo();
        Check(ed.Draft is { Action: ScriptAction } unnamed && unnamed.Label == Strings.Get("Act_script") && HandCell(ed, 1, 0).Unsaved, "ラベルだけが戻り、書きかけは残る");
        ed.Undo();
        Check(Saved(host, id) is null && ed.SelectedId is null, "もう 1 回で、ボタンごと戻る");
        ed.Redo();
        ed.SelectButton(id);
        Check(ed.Draft?.Action is ScriptAction && ed.DraftNote.Visibility == Visibility.Visible, "やり直すと、書きかけのまま戻る");

        // 登録してある動作を書きかけにして、やめる・戻す
        ed.SelectButton("a");
        ed.SetKind("text");
        Check(Saved(host, "a")?.Action is MediaAction && ed.Draft?.Action is TextAction && ed.DraftDiscard.Visibility == Visibility.Visible, "登録できない間は、前の動作のまま動く");
        Click(ed.DraftDiscard);
        Check(ed.Draft?.Action is MediaAction && ed.DraftNote.Visibility != Visibility.Visible && !HandCell(ed, 0, 0).Unsaved, "「書きかけをやめる」で、保存してある動作に戻る");
        ed.Undo();
        Check(ed.Draft?.Action is TextAction && HandCell(ed, 0, 0).Unsaved, "やめたのも戻せる");
        ed.Undo();
        Check(ed.Draft?.Action is MediaAction && Saved(host, "a") is { Label: "A", Color: "blue" }, "動作を変えたのも戻せる(名前と色も)");

        // 動作を選び直しても、登録できるまでは名前・色・記号も前のまま(端末で、動く物と名前が食い違わない)
        var (next, url) = (ActionCatalog.Get("next"), ActionCatalog.Get("openUrl"));
        ed.PickCell(1, 1);
        ed.CreateAt(1, 1, next);
        var made = ed.SelectedId!;
        bool Looks(PanelButtonDef? b, ActionItem item, string color) => b?.Label == item.Name && b.Color == color && b.Icon == item.Icon;
        ed.SetKind("openUrl");
        Check(Looks(Saved(host, made), next, next.Color) && Looks(ed.Draft, url, url.Color) && HandCell(ed, 1, 1).Look!.Label == next.Name && ed.Inspector.Preview.Look!.Label == url.Name, "行き先が決まるまで、端末と下絵の名前・色・記号は動く方の物のまま(右の欄の鍵は書きかけの物)");
        ed.Apply(d => d with { Color = "red" });
        Check(Looks(Saved(host, made), next, next.Color) && Looks(ed.Draft, url, "red"), "手で直した色も、動作と一緒に待つ");
        Click(ed.DraftDiscard);
        Check(Looks(ed.Draft, next, next.Color) && !HandCell(ed, 1, 1).Unsaved, "書きかけをやめると、前の動作と前の名前と色に戻る");
        ed.SetKind("openUrl");
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "https://example.com/" } });
        Check(Looks(Saved(host, made), url, url.Color) && Saved(host, made)?.Action is OpenAction, "行き先が決まると、名前と色と記号も一緒に替わる");
        ed.CreateAt(1, 0, ActionCatalog.Get("script"));
        ed.SetKind("openUrl");
        var script = ActionCatalog.Get("script");
        Check(Looks(Saved(host, ed.SelectedId), script, script.Color) && Looks(ed.Draft, url, url.Color) && Saved(host, ed.SelectedId)?.Action is PageAction { PageId: "work" }, "まだ何も動かないボタンも、選び直した動作が決まるまで、作った時の名前のまま");
    }

    /// <summary>書きかけの案内の「直す所へ」: 見た目が先、トグルの側とマルチの段の中なら、そこを開く。開いた一覧は見える所へ出る。</summary>
    private static void CheckFixDraft(AppHost host, MainView view, PanelEditor ed)
    {
        ed.SelectButton("a");
        ed.Apply(d => d with { Action = new MultiAction { Steps = [new MultiStep(), new MultiStep(), new MultiStep { Action = new OpenAction { Kind = "url", Target = "ftp://example.com/" } }] } });
        ed.UpdateLayout();
        Check(HandGoes(view, () => Click(ed.DraftFix)) == ed.TargetBox && ed.SubKindCaption.Text == Strings.Format("Multi_Step", 3), "マルチの 3 段目の誤りなら、その段を開いて行き先の欄へ");
        ed.SelectButton("b");
        ed.Apply(d => d with { Action = new ToggleAction { B = new KeysAction() } });
        Check(HandGoes(view, () => Click(ed.DraftFix)) == ed.CaptureButton && ed.LooksBFields.Visibility == Visibility.Visible, "トグルの B の誤りなら、B を開いてキーの登録へ");
        ed.SelectButton("c");
        ed.Apply(d => d with { Live = "running:" });
        Check(HandGoes(view, () => Click(ed.DraftFix)) == ed.LiveRunningBox, "値の誤りなら、その欄へ");
        ed.Apply(d => d with { Label = new string('あ', 21) });
        Check(HandGoes(view, () => Click(ed.DraftFix)) == ed.LabelBox, "ラベルの誤りが先");

        // 低い窓で下の方の一覧を開いても、頭が見える
        var alone = new PanelEditor();
        alone.Attach(host, _ => { });
        alone.SelectButton("a");
        HandSize(alone, 900, 460);
        HandGoes(view, () => Click(alone.ChangeButton));
        HandSize(alone, 900, 460);
        var at = alone.Inspector.Root.GalleryBox.TranslatePoint(default, alone.SideScroll).Y;
        Check(at > -1 && at < alone.SideScroll.ViewportHeight - 60, $"開いた動作の一覧の頭が見える所にある: {at:0} / {alone.SideScroll.ViewportHeight:0}");
    }
}
