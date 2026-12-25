// パネルの編集の手触りの確かめ: 一覧を閉じた後のフォーカス・引いている途中の保存と「元に戻す」・欄とマルチの段の送り・場所の欄(引用符と末尾)・選びの箱の使い回し・Tab の順・書きかけの案内で欄が動かない。
// 道具(Hand…)は EditorKeysChecks.cs と EditorFormChecks.cs にある。窓が無いと MoveFocus は動かないので、Tab の順は WPF の決めどおりに木から並べて見る。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>この画面だけを、決めた大きさに並べた物(低い窓・狭い窓の確かめのため)。</summary>
    private static PanelEditor HandAlone(AppHost host, string select, double width, double height)
    {
        var ed = new PanelEditor();
        ed.Attach(host, _ => { });
        ed.SelectButton(select);
        HandSize(ed, width, height);
        return ed;
    }

    /// <summary>並んだ行の i 番目の真ん中(within の中の px)。</summary>
    private static Point HandCenter(FrameworkElement row, UIElement within) => row.TranslatePoint(new Point(row.ActualWidth / 2, row.ActualHeight / 2), within);

    private static Point HandPageMid(PanelEditor ed, int i) => HandCenter((ListBoxItem)ed.PagesList.List.ItemContainerGenerator.ContainerFromIndex(i), ed.PagesList.Host);

    private static Point HandStepMid(PanelEditor ed, int i) => HandCenter(ed.Inspector.Multi.Cards[i], ed.Inspector.Multi.Host);

    /// <summary>a をマルチにして、段を count 個にする。</summary>
    private static void HandMulti(PanelEditor ed, int count)
    {
        ed.SelectButton("a");
        ed.ChangeAction(ActionCatalog.Get("multi"), inner: false);
        while (ed.MultiRows.Count < count)
        {
            ed.AddMultiStep();
        }

        ed.UpdateLayout();
    }

    /// <summary>開いた一覧を閉じたら、中にあったフォーカスは出したボタンへ戻る(消える部品に残ると、次のキーがどこにも効かない)。外にいたなら動かさない。</summary>
    private static void CheckListFocus(AppHost host, MainView view, PanelEditor ed)
    {
        void Leaves(string what, UIElement from, Action open, Func<IInputElement> inside)
        {
            FocusOn(from);
            open();
            ed.UpdateLayout();
            FocusOn(inside());
            Check(view.CloseOverlay() && HandFocus(view) == from, $"{what}を Esc で閉じると、出したボタンへ戻る");
        }

        ed.SelectButton("a");
        ed.ChangeAction(ActionCatalog.Get("openApp"), inner: false);
        ed.UpdateLayout();
        Leaves("動作の一覧", ed.ChangeButton, () => Click(ed.ChangeButton), () => ed.Fields.Gallery.FilterBox);
        Leaves("記号の格子", ed.IconPick.ChangeButton, () => Click(ed.IconPick.ChangeButton), () => ed.IconPick.FilterBox);
        Leaves("開いているアプリの一覧", ed.Fields.FromAppButton, ed.ShowOpenApps, () => ed.OpenAppsPanel.CloseButton);
        ed.PickCell(1, 0);
        Leaves("空のマスのアプリの一覧", ed.SlotAppButton, ed.ShowSlotApps, () => ed.SlotApps.CloseButton);
        ed.SelectNothing();
        Leaves("切り替えの決まりのアプリの一覧", ed.PageProps.RulePickButton, ed.ShowRuleApps, () => ed.RuleAppsPanel.CloseButton);

        ed.SelectButton("a");
        ed.Fields.OpenGallery();
        FocusOn(ed.LabelBox);
        ed.Fields.CloseGallery();
        Check(HandFocus(view) == ed.LabelBox, "ほかの欄にいる間に閉じても、フォーカスは動かさない");
    }

    /// <summary>引いている途中に、保存か「元に戻す」が来た: 引くのをやめる。行が減っても落ちず、その後に動かして離しても何も起きない。</summary>
    private static void CheckHalfDrag(AppHost host, MainView view, PanelEditor ed)
    {
        void Half(string what, RowDrag drag, (int Row, Point At) from, Point to, Action change)
        {
            drag.Press(from.Row, from.At);
            drag.DragTo(to);
            var moving = drag.Moving;
            change();
            ed.UpdateLayout();
            Check(moving && !drag.Moving, $"{what}: 引くのをやめる");
            var now = HandState(host);
            drag.DragTo(to);
            drag.Drop();
            Check(HandState(host) == now && !drag.Moving, $"{what}: その後に動かして離しても、何も動かない");
        }

        ed.AddPage();
        ed.UpdateLayout();
        Half("足したページの行を引いている間に「元に戻す」", ed.PagesList.Drag, (3, HandPageMid(ed, 3)), HandPageMid(ed, 0), ed.Undo);
        Check(host.Settings.Panel.Pages.Count == 3 && ed.PagesList.Rows.Count == 3, "足したページは消えている");
        ed.OpenPage("work");
        ed.SelectButton("a");
        ed.UpdateLayout();
        Half("ページの行を引いている間にボタンを直した", ed.PagesList.Drag, (0, HandPageMid(ed, 0)), HandPageMid(ed, 2), () => ed.Apply(d => d with { Label = "直した" }));
        Check(Saved(host, "a")?.Label == "直した" && string.Join(' ', host.Settings.Panel.Pages.Select(p => p.Id)) == "work game chat", "直した方は残り、ページの並びはそのまま");

        HandMulti(ed, 3);
        Half("足した段を引いている間に「元に戻す」", ed.Inspector.Multi.Drag, (2, HandStepMid(ed, 2)), HandStepMid(ed, 0), ed.Undo);
        Check(ed.MultiRows.Count == 2 && ed.Inspector.Multi.Open.Visibility == Visibility.Visible, "段は 2 つに戻り、畳んだ欄が開き直す");

        var before = HandState(host);
        ed.Board.Press(HandMid(ed, 0, 0));
        ed.Board.DragTo(HandMid(ed, 1, 1));
        ed.Apply(d => d with { Color = "teal" });
        Check(!ed.Board.IsMoving && HandState(host) != before, "下絵で引いている間に直しても、引くのをやめる");
        ed.Board.Land();
        Check(Saved(host, "a") is { Row: 0, Col: 0, Color: "teal" }, "離しても、ボタンは元のマス");

        // マウスを押しただけ(まだ引いていない)の間に、キーでその物が消えた: 引いたつもりの動きと、離した事では何も起きない
        void Gone(string what, FrameworkElement at, Action press, Action change, Action drag, Func<bool> moving)
        {
            var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent };
            foreach (var pull in new[] { true, false })
            {
                press();
                change();
                ed.UpdateLayout();
                var (now, page, ok) = (HandState(host), ed.PageId, true);
                try
                {
                    if (pull)
                    {
                        drag();
                    }

                    ok = !moving();
                    at.RaiseEvent(up);
                }
                catch (Exception ex) when (ex is NullReferenceException or ArgumentException)
                {
                    ok = false;
                }

                Check(ok && HandState(host) == now && ed.PageId == page, $"{what}: {(pull ? "動かして離しても" : "そのまま離しても")}、何も起きない");
                ed.Undo();
                ed.UpdateLayout();
            }
        }

        var (board, pages, multi) = (ed.Board, ed.PagesList, ed.Inspector.Multi);
        Gone("押したボタンを Ctrl+X で切った", board.Host, () => board.Press(HandMid(ed, 0, 0)), () => board.BoardKey(Key.X, ModifierKeys.Control), () => board.DragTo(HandMid(ed, 1, 1)), () => board.IsMoving);
        Check(Saved(host, "a") is { Row: 0, Col: 0 }, "切ったボタンは戻せる");
        board.Press(HandMid(ed, 0, 0));
        board.BoardKey(Key.Delete, ModifierKeys.None);
        board.DragTo(HandMid(ed, 1, 1));
        Check(!board.IsMoving && view.CloseOverlay() && Saved(host, "a") is { Row: 0, Col: 0 }, "押したまま Delete を押したら、消す確かめの裏では引かない");
        Gone("押した行より上のページを Delete で消した", pages.Host, () => pages.Drag.Press(2, HandPageMid(ed, 2)), () => pages.RowKey(Key.Delete, ModifierKeys.None), () => pages.Drag.DragTo(HandPageMid(ed, 0)), () => pages.Drag.Moving);
        ed.OpenPage("work");
        ed.SelectButton("a");
        ed.UpdateLayout();
        Gone("押した段を消した", multi.Host, () => multi.Drag.Press(1, HandStepMid(ed, 1)), () => ed.RemoveMultiStep(), () => multi.Drag.DragTo(HandStepMid(ed, 0)), () => multi.Drag.Moving);
    }

    /// <summary>低い窓で欄へ移ると、下の赤い文まで見える。マルチの段を開いても、押した札は同じ高さに残り、下に隠れる段は欄ごと見える。書きかけの案内が出入りしても、欄は動かない。</summary>
    private static void CheckReveal(AppHost host, MainView view, PanelEditor _)
    {
        var ed = HandAlone(host, "a", 1040, 430);
        ed.SetKind("open");
        HandSize(ed, 1040, 430);
        ed.SideScroll.ScrollToTop();
        HandSize(ed, 1040, 430);
        var hidden = HandBounds(ed.OpenError, ed.SideScroll);
        FocusOn(ed.TargetBox);
        ed.TargetBox.BringIntoView(); // フォーカスが入った時に WPF がするのと同じ頼み方
        HandSize(ed, 1040, 430);
        var error = HandBounds(ed.OpenError, ed.SideScroll);
        Check(hidden.Bottom > ed.SideScroll.ViewportHeight && ed.OpenError.Visibility == Visibility.Visible && error.Height > 10 && error.Bottom <= ed.SideScroll.ViewportHeight + 1 && HandBounds(ed.TargetBox, ed.SideScroll).Top > 0,
            $"キーで行き先の欄へ移ると、下の赤い文まで見える: {error} / {ed.SideScroll.ViewportHeight:0}");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(ed), null);

        // マルチ: 上の段の長い欄が畳まれても、押した札は動かない
        HandMulti(ed, 8);
        ed.SelectPart(0);
        ed.SetSubKind("text");
        HandSize(ed, 1040, 900);
        var cards = ed.Inspector.Multi.Cards;
        double Top(int i) => HandBounds(cards[i], ed.SideScroll).Top;
        ed.SideScroll.ScrollToVerticalOffset(ed.SideScroll.VerticalOffset + Top(2) - 120);
        HandSize(ed, 1040, 900);
        var was = Top(2);
        var part = ed.Inspector.Multi.Open.ActualHeight;
        cards[2].IsChecked = true;
        HandSize(ed, 1040, 900);
        Check(part > 150 && ed.SubKindCaption.Text == Strings.Format("Multi_Step", 3) && Math.Abs(Top(2) - was) < 1.5, $"段を開いても、押した札は同じ高さに残る: {was:0} → {Top(2):0}(畳まれた欄 {part:0})");

        ed.SideScroll.ScrollToVerticalOffset(ed.SideScroll.VerticalOffset + Top(6) - ed.SideScroll.ViewportHeight + 40);
        HandSize(ed, 1040, 900);
        cards[6].IsChecked = true;
        HandSize(ed, 1040, 900);
        var open = HandBounds(ed.Inspector.Multi.Open, ed.SideScroll);
        Check(Top(6) >= -1 && open.Bottom <= ed.SideScroll.ViewportHeight + 1, $"下の端の札を開くと、開いた欄まで見える: 札 {Top(6):0}、欄の下 {open.Bottom:0} / {ed.SideScroll.ViewportHeight:0}");

        // 書きかけの案内は足元に出るので、欄は動かない
        ed.SelectButton("b");
        HandSize(ed, 1040, 900);
        FrameworkElement[] parts = [ed.LabelBox, ed.IconPick, ed.LiveBox, ed.ChangeButton, ed.Inspector.SideA];
        List<double> Tops() => [.. parts.Select(p => HandBounds(p, ed).Top)];
        var still = Tops();
        ed.Apply(d => d with { Action = new ToggleAction { A = new OpenAction { Kind = "url", Target = "ftp://example.com/" } } });
        HandSize(ed, 1040, 900);
        Check(ed.DraftNote.Visibility == Visibility.Visible && Tops().SequenceEqual(still), "書きかけの案内が出ても、欄は 1 px も動かない");
        ed.DiscardDraft();
        HandSize(ed, 1040, 900);
        Check(ed.DraftNote.Visibility != Visibility.Visible && Tops().SequenceEqual(still), "消えても動かない");
    }

    /// <summary>場所の欄: 「パスのコピー」の引用符を外す。長い場所は末尾(ファイルの名前)を見せ、全文は ToolTip に出す。</summary>
    private static void CheckPathBoxes(AppHost host, MainView view, PanelEditor ed)
    {
        const string file = @"C:\Users\sample-user\Documents\とても長いフォルダの名前の例\2026\配信の素材と控え\memo-for-streaming.txt";
        ed.SelectButton("a");
        ed.ChangeAction(ActionCatalog.Get("openFile"), inner: false);
        ed.UpdateLayout();
        FocusOn(ed.TargetBox);
        ed.TargetBox.Text = $"  \"{file}\" ";
        FocusOn(ed.LabelBox);
        Check(Saved(host, "a")?.Action is OpenAction { Kind: "file" } o && o.Target == file && ed.TargetBox.Text == file, "行き先の前後の引用符と空白は外す");
        void Tail(TextBox box, string text)
        {
            Layout(view);
            Pump();
            Check(box.ExtentWidth > box.ViewportWidth && box.HorizontalOffset + box.ViewportWidth >= box.ExtentWidth - 1, $"{box.Name}: 長い場所は末尾を見せる({box.HorizontalOffset:0} + {box.ViewportWidth:0} / {box.ExtentWidth:0})");
            Check((string?)box.ToolTip == text, $"{box.Name}: 全文は ToolTip");
        }

        Tail(ed.TargetBox, file);
        ed.ChangeAction(ActionCatalog.Get("script"), inner: false);
        ed.UpdateLayout();
        Check(ed.ScriptPathBox.ToolTip is null, "空の欄に ToolTip は無い");
        const string script = @"C:\Users\sample-user\Documents\とても長いフォルダの名前の例\2026\配信の素材と控え\backup-everything.ps1";
        FocusOn(ed.ScriptPathBox);
        ed.ScriptPathBox.Text = $"\"{script}\"";
        FocusOn(ed.LabelBox);
        Check(Saved(host, "a")?.Action is ScriptAction s && s.Path == script && ed.ScriptPathBox.Text == script, "スクリプトの場所の引用符も外す");
        Tail(ed.ScriptPathBox, script);

        ed.ChangeAction(ActionCatalog.Get("sound"), inner: false);
        ed.UpdateLayout();
        const string sound = @"C:\Users\sample-user\Documents\とても長いフォルダの名前の例\2026\配信の素材と控え\applause-long-version.mp3";
        FocusOn(ed.Fields.SoundPathBox);
        ed.Fields.SoundPathBox.Text = $"\"{sound}\"";
        FocusOn(ed.LabelBox);
        Check(Saved(host, "a")?.Action is SoundAction a && a.Path == sound && ed.Fields.SoundPathBox.Text == sound, "音の場所の引用符も外す");
        Tail(ed.Fields.SoundPathBox, sound);
        ed.ChangeAction(ActionCatalog.Get("script"), inner: false);
        ed.UpdateLayout();

        FocusOn(ed.Fields.ScriptArgsBox);
        ed.Fields.ScriptArgsBox.Text = "\"a b\" c";
        FocusOn(ed.LabelBox);
        Check(Saved(host, "a")?.Action is ScriptAction { Args: ["a b", "c"] }, "引数の引用符は、区切りとしてそのまま使う");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);
    }

    /// <summary>選びの箱: 選んでも、項目を作り直さない(閉じた欄に選んだ字が出たまま)。並びが替わった時だけ入れ直し、選んだ物の字も新しくなる。</summary>
    private static void CheckBoxesStay(AppHost host, MainView view, PanelEditor ed)
    {
        Await(host.ApplySettingsAsync(host.Settings with
        {
            MixerPresets = [FakePreset("p1", "配信", "dev-a", "ヘッドホン", 1), FakePreset("p2", "通話", "dev-b", "スピーカー", 1)],
            Monitors = [SshMonitor, BotMonitor],
        }));
        view.Refresh();
        void Stays(string what, ComboBox box, Func<bool> saved)
        {
            ed.UpdateLayout();
            var items = box.Items.Cast<object>().ToList();
            box.SelectedIndex = 1;
            Check(items.Count > 1 && saved() && box.Items.Cast<object>().SequenceEqual(items) && box.SelectedIndex == 1 && Equals(box.SelectionBoxItem, ((ComboBoxItem)items[1]).Content), $"{what}: 選んでも項目は同じ物で、閉じた欄に選んだ字が出る({box.SelectionBoxItem})");
        }

        ed.SelectButton("a");
        ed.SetKind("audio");
        Stays("音量の対象", ed.AudioTargetBox, () => Saved(host, "a")?.Action is AudioAction { Target: "mic" });
        ed.ChangeAction(ActionCatalog.Get("preset"), inner: false);
        Stays("音量プリセット", ed.AudioPresetBox, () => Saved(host, "a")?.Action is AudioAction { Preset: "p2" });
        ed.ChangeAction(ActionCatalog.Get("output"), inner: false);
        Stays("切り替える先", ed.Fields.AudioDeviceBox, () => Saved(host, "a")?.Action is AudioAction { Device.Id: Headphones });
        ed.ChangeAction(ActionCatalog.Get("sound"), inner: false);
        ed.Fields.SetSound(@"C:\音\ベル.wav");
        Stays("音の出す先", ed.Fields.SoundOutputBox, () => Saved(host, "a")?.Action is SoundAction { Output.Id: Speakers });
        ed.ChangeAction(ActionCatalog.Get("page"), inner: false);
        Stays("行き先のページ", ed.PageTargetBox, () => Saved(host, "a")?.Action is PageAction { PageId: "game" });
        ed.LiveBox.SelectedItem = ed.LiveBox.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag == "monitor");
        Stays("監視の対象", ed.LiveMonitorBox, () => Saved(host, "a")?.Live == "monitor:" + BotMonitor.Id);
        ed.LiveBox.SelectedItem = ed.LiveBox.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag == "mute");
        Stays("消音の状態の対象", ed.LiveMuteBox, () => Saved(host, "a")?.Live == "mute:mic");

        var old = ed.PageTargetBox.Items.Cast<object>().ToList();
        ed.RenamePage("game", "ゲーム中");
        Check(!ed.PageTargetBox.Items.Cast<object>().SequenceEqual(old) && Equals(ed.PageTargetBox.SelectionBoxItem, "ゲーム中"), $"ページの名前が変わったら、項目も閉じた欄の字も新しくなる({ed.PageTargetBox.SelectionBoxItem})");
    }

    /// <summary>
    /// Tab で回る順(WPF の決め): Continue の入れ物は通り抜け、Local・Cycle・Contained は 1 つの組として中を TabIndex の順に回り、Once は組の中の 1 つ(選んである物か、最初の物)だけ。None は回らない。
    /// </summary>
    private static List<Control> HandTabs(DependencyObject group)
    {
        var stops = new List<(int Index, DependencyObject At, bool Group)>();
        void Walk(DependencyObject at)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is UIElement { Visibility: not Visibility.Visible } or UIElement { IsEnabled: false })
                {
                    continue;
                }

                if (KeyboardNavigation.GetTabNavigation(child) != KeyboardNavigationMode.Continue)
                {
                    stops.Add((KeyboardNavigation.GetTabIndex(child), child, true));
                }
                else
                {
                    if (child is Control { Focusable: true, IsTabStop: true })
                    {
                        stops.Add((KeyboardNavigation.GetTabIndex(child), child, false));
                    }

                    Walk(child);
                }
            }
        }

        Walk(group);
        var found = new List<Control>();
        foreach (var (_, at, isGroup) in stops.OrderBy(s => s.Index))
        {
            var inside = isGroup ? KeyboardNavigation.GetTabNavigation(at) == KeyboardNavigationMode.None ? [] : HandTabs(at) : [];
            if (at is Control { Focusable: true, IsTabStop: true } self)
            {
                found.Add(self);
            }

            found.AddRange(isGroup && KeyboardNavigation.GetTabNavigation(at) == KeyboardNavigationMode.Once ? inside.Take(1) : inside);
        }

        return found;
    }

    /// <summary>Tab は見た目の順: 右の欄の中では上から下、同じ行なら左から右。画面全体では ページ → 下絵 → 欄 → 足元(試す・複製・消す)。</summary>
    private static void CheckTabOrder(AppHost host, MainView view, PanelEditor ed)
    {
        void Reads(string what, FrameworkElement within)
        {
            Layout(view);
            var tabs = HandTabs(within);
            var bad = new List<string>();
            for (var i = 1; i < tabs.Count; i++)
            {
                var (a, b) = (HandBounds(tabs[i - 1], view), HandBounds(tabs[i], view));
                var sameLine = a.Top < b.Bottom - 6 && b.Top < a.Bottom - 6;
                if (sameLine ? b.Left < a.Right - 6 : b.Top < a.Top)
                {
                    bad.Add($"{tabs[i - 1].Name}/{tabs[i - 1].GetType().Name} → {tabs[i].Name}/{tabs[i].GetType().Name}");
                }
            }

            Check(tabs.Count > 1 && bad.Count == 0, $"{what}: Tab は上から下・左から右({tabs.Count} 個){string.Join(", ", bad)}");
        }

        ed.SelectNothing();
        Reads("ページの設定と動作の一覧", ed.SideBody);
        ed.PickCell(1, 0);
        Reads("空のマス", ed.SideBody);
        ed.SelectButton("a");
        foreach (var key in new[] { "openApp", "openFile", "keys", "text", "volUp", "page", "script", "sound", "soundStop", "timer", "counter", "volDial", "keyDial", "volSet", "output", "micHold", "close", "random", "folder" })
        {
            ed.ChangeAction(ActionCatalog.Get(key), inner: false);
            Reads($"ボタン({key})", ed.SideBody);
        }

        HandMulti(ed, 4);
        ed.SelectPart(2);
        Reads("マルチの 3 段目", ed.SideBody);
        var tabs = HandTabs(ed.Side);
        Check(tabs.OfType<RadioButton>().Count(r => r.DataContext is MultiRow) == 1 && tabs.IndexOf(ed.StepRemoveButton) == tabs.IndexOf(ed.Inspector.Multi.StepUpButton) + 2, "段の札で止まるのは開いている 1 枚だけで、次は 上へ・下へ・消す");
        ed.SelectButton("b");
        ed.SelectPart(1);
        Reads("トグルの B", ed.SideBody);
        ed.ApplyCurrent(new OpenAction { Kind = "url", Target = "ftp://example.com/" });
        Reads("足元(書きかけの案内と、試す・複製・消す)", ed.ButtonFoot);
        Check(HandTabs(ed.Inspector.ColorList).Count == 8 && HandTabs(ed.Side).OfType<RadioButton>().Count(r => ed.Inspector.ColorList.Children.Contains(r)) == 1, "色の 8 つは、Tab では 1 つの止まり所");

        // 長く押した時の組は、欄のいちばん下
        ed.OpenPage("game");
        ed.CreateAt(0, 0, ActionCatalog.Get("playPause"));
        ed.ApplyCurrent(new MediaAction { Command = "next" }, isLong: true);
        Reads("足元(試すが 2 つ)", ed.ButtonFoot);
        foreach (var key in new[] { "openApp", "keys", "volUp", "script", "sound", "volSet", "output", "close", "multi" })
        {
            ed.ChangeAction(ActionCatalog.Get(key), inner: false, isLong: true);
            Reads($"長く押した時の {key}", ed.SideBody);
        }

        tabs = HandTabs(ed.Side);
        Check(tabs.OfType<RadioButton>().Count(r => ed.Inspector.LongModes.Children.Contains(r)) == 1 && tabs.IndexOf(ed.Inspector.LongMulti.Fields.ChangeButton) > tabs.FindIndex(t => ed.Inspector.LongModes.Children.Contains(t as UIElement)),
            "長く押した時の札 3 つは、Tab では 1 つの止まり所で、その動作の欄が後に続く");

        ed.OpenPage("work");
        ed.SelectButton("c"); // 書きかけの間は「試す」が押せず、止まり所にならない
        Layout(view);
        tabs = HandTabs(ed);
        int At(Control c) => tabs.IndexOf(c);
        Check(tabs[0] == ed.MoreButton || (At(ed.MoreButton) >= 0 && At(ed.MoreButton) < At(ed.PagesList.AddButton)), "先頭は、上の 元に戻す・やり直す・その他");
        Check(At(ed.PagesList.AddButton) < tabs.FindIndex(t => FieldKit.Up(t).Contains(ed.Board)) && tabs.FindLastIndex(t => FieldKit.Up(t).Contains(ed.Board)) < At(ed.LabelBox) && At(ed.LabelBox) < At(ed.TryButton) && At(ed.TryButton) < At(ed.CopyButtonButton) && At(ed.CopyButtonButton) < At(ed.DeleteButtonButton),
            $"ページ → 下絵 → 欄 → 試す・複製・消す: {At(ed.PagesList.AddButton)} {At(ed.LabelBox)} {At(ed.TryButton)} {At(ed.CopyButtonButton)} {At(ed.DeleteButtonButton)}");
        ed.RemovePage("chat");
        Layout(view);
        tabs = HandTabs(ed.Toast);
        Check(tabs.Count == 2 && tabs[0] == ed.ToastUndo, "知らせの札は「元に戻す」が先で、閉じるが後");
    }
}
