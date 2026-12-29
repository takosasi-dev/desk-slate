// ダッシュボードの編集(下絵・引いて並べ替える・キーボード・元に戻す・選んだタイルの欄・種類の一覧)の確かめと写真。
// 部品だけで決まる所(値の書き方・升の置き場所・行き先)は、画面を作らずに見る。
// 窓を出さないので、マウスは Press・DragTo・DropTile、キーは BoardKey と作った KeyEventArgs で送る(本物のマウスとキーボードには触らない)。
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckDashEditor(AppHost host, MainView view, Fakes fakes)
    {
        CheckDashFace();
        CheckTileBoard();
        var dv = view.DashboardPage;
        view.ShowSection(MainView.DashboardSection);
        CheckBoardDrag(host, view, dv);
        CheckBoardKeys(host, view, dv);
        CheckDashUndo(host, view, dv);
        CheckDashFields(host, view, dv);
        CheckExtTile(host, view, dv);
        CheckPalette(host, view, dv);
        CheckDashA11y(host, view, dv);
        CheckPageApps(host, view, dv);
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard(), Monitors = [] }));
    }

    private static DashTileDef Tile(string id, string kind, string? size = null) => new() { Id = id, Kind = kind, Title = id, Size = size };

    /// <summary>1 ページだけのダッシュボードにして、画面を並べる。</summary>
    private static void SetTiles(AppHost host, MainView view, params DashTileDef[] tiles)
    {
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "board", Name = "机", Tiles = tiles }] } }));
        view.Refresh();
        Layout(view);
    }

    /// <summary>並びを ID の字で(ID は 1 文字にしてある)。</summary>
    private static string Order(AppHost host) => string.Concat(Tiles(host).Select(t => t.Id));

    private static DashTileCell Cell(DashboardView dv, string id) => dv.Tiles.First(c => c.Id == id);

    private static Point Mid(DashboardView dv, string id) => Cell(dv, id).Box is var r ? new(r.X + (r.Width / 2), r.Y + (r.Height / 2)) : default;

    private static ListBoxItem Item(DashboardView dv, string id) => (ListBoxItem)dv.Board.ItemContainerGenerator.ContainerFromItem(Cell(dv, id));

    // ===== 部品 =====

    /// <summary>タイルに出す字が、端末の書き方(DashLogic.kt の DashFormat.face と、DashTiles.kt の札・確認中)と同じ。</summary>
    private static void CheckDashFace()
    {
        var now = new DateTime(2026, 12, 22, 20, 5, 0);
        DashFace F(string kind, DashTileData? d, string? unit = null, string title = "題") => DashFace.Of(new DashTile("x", kind, title, unit), d, now);
        Check(F("cpu", new("ok", 22.5)) is { Title: "題", Big: "23", Unit: "%", Lines: "", Meter: 0.225, State: "ok", StateText: "" }, "割合: 整数に丸めて %、棒の長さ");
        Check(F("memory", new("warn", 91.2, "29.2 / 32.0 GB")) is { Big: "91", Lines: "29.2 / 32.0 GB", State: "warn", StateText: "注意" }, "注意には、色のほかに札の字");
        Check(F("disk", new("bad", 3.1, "15 GB 空き")) is { Big: "3", Lines: "15 GB 空き", State: "bad", StateText: "異常" }, "異常の札");
        Check(F("cpuTemp", new("ok", 61.4), "\u2103") is { Big: "61", Unit: "\u2103", Meter: null } && F("cpuTemp", new("ok", -0.4)) is { Big: "0", Unit: "\u2103" }, "温度");
        Check(F("fan", new("ok", 1234)) is { Big: "1234", Unit: "rpm", Meter: null }, "ファン");
        Check(F("net", new("ok", Text: "↑ 1.2 MB/s ↓ 3.4 MB/s")) is { Big: null, Lines: "↑ 1.2 MB/s\n↓ 3.4 MB/s" }, "通信は 2 行");
        Check(F("clock", null) is { Big: "20:05", Unit: null, Lines: "12/22 火" }, "時計は値を待たずに今の時刻");
        Check(F("monitor", new("bad", Text: "異常\ntimeout")) is { Big: "異常", Unit: null, Lines: "timeout", StateText: "" } && F("monitor", new("unknown", Text: "不明")) is { Big: "不明", Lines: "" },
            "監視は 1 行目の言葉を大きく(札は重ねない)");
        Check(F("quakeList", new("ok", Text: "a\n\n b ")) is { Big: null, Lines: "a\nb" } && F("media", new("unknown", Text: "題 — 歌手")) is { Big: null, Lines: "題 — 歌手", StateText: "" }, "地震の一覧と曲は文だけ");
        Check(F("quakeBanner", new("bad", Text: "緊急")) is { Lines: "緊急", StateText: "" } && F("quakeBanner", new("ok")).Lines == Strings.Get("KindLine_quakeBanner"), "帯: 出ている間はその文、無い間はいつ出るか");
        Check(new[] { "cpu", "disk", "monitor", "ext" }.All(k => F(k, null) is { Big: null, Lines: "確認中" } && F(k, new("unknown")) is { Lines: "確認中" }), "まだ値が無ければ「確認中」");
        Check(F("cpuTemp", new("unavailable", Text: "無効")) is { Big: null, Unit: null, Lines: "無効", StateText: "" }, "出せない時は理由の文だけ");
        Check(F("ext", new("ok", 59.94, "1080p"), "fps") is { Big: "59.9", Unit: "fps", Lines: "1080p" } && F("ext", new("ok", 60), "fps") is { Big: "60" }
            && F("ext", new("warn", Text: "録画中"), "fps") is { Big: null, Unit: null, Lines: "録画中", StateText: "注意" }, "外部タイル: 値は大きく(整数はそのまま・ほかは小数 1 桁)、文は下に。文だけなら単位も出さない");
        Check(F("cpu", new("ok", 5), title: "") is { Title: "CPU" } && F("cpu", new("ok", 250)) is { Meter: 1 }, "題が無ければ種類の名前、棒は振り切れない");
        Strings.UseLanguage("en");
        Check(F("clock", null) is { Lines: "12/22 Tue" } && F("cpu", null) is { Lines: "Checking" } && F("cpu", new("warn", 95)) is { StateText: "Warning" }, $"英語: {F("clock", null).Lines} / {F("cpu", null).Lines}");
        Strings.UseLanguage("ja");
    }

    /// <summary>下絵の置き場所(端末と同じ詰め方を縮めた物)と、引いた時・矢印を押した時の行き先。</summary>
    private static void CheckTileBoard()
    {
        static (string Kind, string? Size)[] Cpus(int n) => [.. Enumerable.Repeat(("cpu", (string?)null), n)];
        (string Kind, string? Size)[] mixed = [("clock", null), ("quakeBanner", null), ("cpu", "large"), ("quakeList", null), ("disk", "wide"), ("media", "small"), ("net", null)];
        foreach (var tiles in new[] { Cpus(1), Cpus(3), Cpus(5), Cpus(7), Cpus(24), mixed })
        {
            foreach (var width in new[] { 462.0, 900.0 })
            {
                var plan = TileBoard.Arrange(tiles, width);
                var (cells, _) = DashPacking.Place(tiles, DashPacking.Columns(tiles, TileBoard.ScreenWidth, TileBoard.ScreenHeight));
                var inside = plan.Boxes.All(b => b is { X: >= 0, Y: >= 0, Width: > 60, Height: >= 30 } && b.Right <= width + 0.5 && b.Bottom <= plan.Height + 0.5);
                var pairs = Enumerable.Range(0, tiles.Length).SelectMany(i => Enumerable.Range(i + 1, tiles.Length - i - 1).Select(j => (i, j))).ToList();
                var apart = pairs.All(p => Rect.Intersect(plan.Boxes[p.i], plan.Boxes[p.j]).IsEmpty);
                var alike = pairs.All(p => cells[p.i] is not { } a || cells[p.j] is not { } b
                    || (Math.Sign(a.X - b.X) == Math.Sign(plan.Boxes[p.i].X - plan.Boxes[p.j].X) && Math.Sign(a.Y - b.Y) == Math.Sign(plan.Boxes[p.i].Y - plan.Boxes[p.j].Y)));
                Check(inside && apart && alike, $"下絵 {tiles.Length} 個・幅 {width}: はみ出さない {inside}・重ならない {apart}・端末の升と同じ並び {alike}");
            }
        }

        Check(TileBoard.Arrange(Cpus(2), 916).Boxes is [{ Height: 560, Width: var left }, { Height: 560, Width: var right }] && Math.Abs(left - right) <= 1, "2 個なら半分ずつ(列の数は、端末と同じく数から決める)");
        Check(TileBoard.Arrange(Cpus(7), 916) is { Fold: null, Height: 560 } && TileBoard.Arrange(Cpus(24), 916) is { Fold: 474, Height: > 900 }, "24 個は端末の 1 画面に入らない: 入り切る 3 段の下に線を引く");
        Check(new[] { 916.0, 554, 462 }.All(w => TileBoard.Arrange([("quakeBanner", null), .. Cpus(24)], w) is { Fold: { } fold } p && p.Boxes.All(b => b.Bottom < fold || b.Top > fold)), "その線は、どのタイルにもかからない");
        var strip = TileBoard.Arrange(mixed, 462).Boxes;
        Check(strip[1] == new Rect(0, 0, 462, TileBoard.StripHeight) && strip.Where((_, i) => i != 1).All(b => b.Top >= TileBoard.StripHeight + TileBoard.StripGap), "緊急地震速報の帯は升目の上");

        Rect[] homes = [new(0, 0, 100, 50), Rect.Empty, new(110, 0, 100, 50), new(0, 60, 210, 50)];
        (Point P, int To)[] drops = [(new(50, 25), 0), (new(104, 25), 0), (new(107, 25), 2), (new(500, 25), 2), (new(300, 500), 3), (new(50, -20), 0)];
        Check(drops.All(d => TileBoard.Nearest(homes, d.P) == d.To), $"落とす先は一番近い升(帯は選ばない): {string.Join(",", drops.Select(d => TileBoard.Nearest(homes, d.P)))}");

        // 上の行に A B(幅広)、真ん中に C と、下の行まで続く D、下の行に E F
        Rect[] seen = [new(0, 0, 100, 50), new(110, 0, 250, 50), new(0, 60, 210, 50), new(220, 60, 140, 110), new(0, 120, 100, 50), new(110, 120, 100, 50)];
        (int From, Key Key, int To)[] moves =
        [
            (0, Key.Right, 1), (1, Key.Right, 2), (3, Key.Right, 4), (5, Key.Right, 5), (2, Key.Left, 1), (0, Key.Left, 0),
            (0, Key.Down, 2), (1, Key.Down, 3), (2, Key.Down, 4), (3, Key.Down, 3), (5, Key.Up, 2), (3, Key.Up, 1), (0, Key.Up, 0), (4, Key.Home, 0), (0, Key.End, 5),
        ];
        var wrong = moves.Where(m => TileBoard.Toward(seen, m.From, m.Key) != m.To).Select(m => $"{m.From} {m.Key} → {TileBoard.Toward(seen, m.From, m.Key)}").ToList();
        Check(wrong.Count == 0, "矢印の行き先: " + string.Join(", ", wrong));
    }

    // ===== 下絵の上の操作 =====

    /// <summary>押して選ぶ・引いて並べ替える・Esc でやめる・引いている間の描き直し。</summary>
    private static void CheckBoardDrag(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view, Tile("a", "clock"), Tile("b", "cpu"), Tile("c", "quakeBanner"), Tile("d", "memory"), Tile("e", "net"), Tile("f", "battery"));
        dv.SelectTile(null);
        var item = Item(dv, "a");
        Check(dv.BoardHost.ActualWidth > 400 && dv.Tiles.All(c => (Item(dv, c.Id).TranslatePoint(new Point(), dv.BoardHost) - c.Box.TopLeft).Length < 0.6 && Item(dv, c.Id).ActualWidth > 60),
            $"タイルが決めた所に並ぶ(幅 {dv.BoardHost.ActualWidth})");
        var net = FindAll<TextBlock>(Item(dv, "e")).Single(t => t.Name == "Lines");
        Check(net.TranslatePoint(new Point(), Item(dv, "e")).Y is > 15 and < 32, $"大きな値の無いタイルの文は、題のすぐ下から: {net.TranslatePoint(new Point(), Item(dv, "e")).Y}");
        Check(dv.FoldLine.Visibility != Visibility.Visible && dv.BoardHint.Visibility == Visibility.Visible, "1 画面に入る間は、下の端の線を出さない");

        Check(dv.Press(Mid(dv, "a")) && dv.SelectedId == "a" && dv.EditForm.Visibility == Visibility.Visible, "押すと選ぶ");
        dv.DragTo(Mid(dv, "a") + new Vector(1, 1));
        Check(!Cell(dv, "a").Dragging, "1 px の揺れでは引き始めない");
        dv.DropTile();
        Check(Order(host) == "abcdef" && !dv.CanUndo && !dv.UndoButton.IsEnabled, "押して離しただけでは、並びも「元に戻す」も変わらない");

        var home = Cell(dv, "e").Box;
        var before = Cell(dv, "b").Box;
        dv.Press(Mid(dv, "a"));
        dv.DragTo(Mid(dv, "e"));
        Check(Cell(dv, "a").Dragging && dv.LandFrame.Visibility == Visibility.Visible && new Point(Canvas.GetLeft(dv.LandFrame), Canvas.GetTop(dv.LandFrame)) == home.TopLeft
            && Cell(dv, "b").Box != before && Order(host) == "abcdef", "引いている間は、落ちる所を枠で見せてほかのタイルが空ける(設定はまだ変えない)");
        dv.DropTile();
        Check(Order(host) == "bcdeaf" && Cell(dv, "a").Box.TopLeft == home.TopLeft && !Cell(dv, "a").Dragging && dv.LandFrame.Visibility != Visibility.Visible && dv.CanUndo, "離すと並びの順に書く");
        Check(ReferenceEquals(Item(dv, "a"), item) && dv.Tiles.Select(c => c.Number).SequenceEqual([1, 2, 3, 4, 5, 6]), "並べ替えてもタイルの部品は同じ物(フォーカスが外れない)、番号は新しい順");
        var store = new SettingsStore(DeskSlate.Link.DataPaths.Resolve().Settings, SystemClock.Instance).Load().Settings;
        Check(string.Concat(store.Dashboard.Pages[0].Tiles.Select(t => t.Id)) == "bcdeaf", "settings.json にも残る");

        Check(!dv.Press(Mid(dv, "c")) && dv.SelectedId == "c" && dv.SizeField.Visibility != Visibility.Visible && dv.LaterButton.Visibility != Visibility.Visible, "帯は選べるが、引けない(大きさと前後も無い)");
        dv.DragTo(Mid(dv, "f"));
        Check(!Cell(dv, "c").Dragging, "帯は付いてこない");
        Check(!dv.Press(new Point(-5, -5)) && dv.SelectedId is null && dv.Palette.Visibility == Visibility.Visible, "空いている所を押すと選びを外す");

        // Esc・離す前の描き直し
        var boxes = dv.Tiles.Select(c => c.Box).ToList();
        dv.Press(Mid(dv, "b"));
        dv.DragTo(Mid(dv, "f"));
        var at = Cell(dv, "b").Box;
        view.RefreshDashboard();
        view.Refresh();
        Check(Cell(dv, "b").Dragging && Cell(dv, "b").Box == at, "引いている間の 1 秒ごとの描き直しで、引くのが切れない");
        Check(!dv.BoardKey(Key.Delete, ModifierKeys.None) && Order(host) == "bcdeaf", "引いている間は、キーで外さない");
        Check(view.CloseOverlay() && !Cell(dv, "b").Dragging && dv.Tiles.Select(c => c.Box).SequenceEqual(boxes), "引いている間の Esc は、引くのをやめて元の所へ");
        dv.DropTile();
        Check(Order(host) == "bcdeaf" && !view.CloseOverlay(), "やめた後に離しても変わらない。引いていなければ Esc を取らない");
        dv.Press(Mid(dv, "b"));
        dv.DragTo(Mid(dv, "f"));
        SetTiles(host, view, Tile("b", "cpu"), Tile("d", "memory"));
        Check(!Cell(dv, "b").Dragging && dv.LandFrame.Visibility != Visibility.Visible, "引いている間に並びが変わったら、引くのをやめる");
        dv.DropTile();
        Check(Order(host) == "bd" && !dv.CanUndo, "離しても、変わった後の並びのまま");

        // イベントのつなぎ(窓が無いので、場所は左上の角になる)
        dv.SelectTile(null);
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
        dv.BoardHost.RaiseEvent(down);
        Check(down.Handled && dv.SelectedId == "b", "押した事は下絵が受ける(一覧の部品に渡すと、引いた時に選びが動く)");
        dv.BoardHost.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        dv.DragTo(Mid(dv, "d"));
        Check(!Cell(dv, "b").Dragging, "離した後は付いてこない");

        // 動き: 前の場所から滑る(Windows の設定で切れていれば何もしない)
        Motion.Off = false;
        dv.MoveTile("b", 1);
        Check(!SystemParameters.ClientAreaAnimation || Item(dv, "d").RenderTransform is TranslateTransform, "並べ替えると滑る");
        dv.MoveTile("b", 0);
        Pump();
        Motion.Off = true;
        Check(Order(host) == "bd", "滑っている間に並べ替えても、並びは最後の物");
    }

    /// <summary>マウスを使わない操作: 矢印・Home・End・Ctrl+矢印・Delete・Enter。</summary>
    private static void CheckBoardKeys(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view, Tile("a", "clock"), Tile("b", "cpu"), Tile("c", "quakeBanner"), Tile("d", "memory"), Tile("e", "net"));
        dv.SelectTile(null);
        Check(dv.BoardKey(Key.Down, ModifierKeys.None) && dv.SelectedId == "a", "何も選んでいない時の矢印は、先頭のタイルから");
        Check(dv.BoardKey(Key.Right, ModifierKeys.None) && dv.SelectedId == "b" && dv.Board.SelectedItem == Cell(dv, "b"), "右で次のタイル");
        dv.BoardKey(Key.End, ModifierKeys.None);
        Check(dv.SelectedId == "e", "End で最後");
        dv.BoardKey(Key.Home, ModifierKeys.None);
        Check(dv.SelectedId == "c", "Home で一番上(帯)");
        dv.SelectTile("b");
        dv.BoardKey(Key.Right, ModifierKeys.Control);
        Check(Order(host) == "acdbe" && dv.SelectedId == "b", $"Ctrl+右で後ろへ 1 つ(帯は飛ばす): {Order(host)}");
        dv.BoardKey(Key.Down, ModifierKeys.Control);
        Check(Order(host) == "acdeb", "Ctrl+下も後ろへ");
        Check(dv.BoardKey(Key.Right, ModifierKeys.Control) && Order(host) == "acdeb", "最後では動かない");
        dv.BoardKey(Key.Left, ModifierKeys.Control);
        dv.BoardKey(Key.Up, ModifierKeys.Control);
        dv.BoardKey(Key.Left, ModifierKeys.Control);
        Check(Order(host) == "bacde", $"Ctrl+左と上で前へ: {Order(host)}");
        dv.SelectTile("c");
        dv.BoardKey(Key.Right, ModifierKeys.Control);
        Check(Order(host) == "bacde", "帯は動かさない");

        dv.SelectTile("d");
        Check(dv.BoardKey(Key.Delete, ModifierKeys.None) && Order(host) == "bace" && dv.SelectedId == "e", "Delete で外し、同じ番号に来たタイルを選ぶ(続けて外せる)");
        dv.BoardKey(Key.Delete, ModifierKeys.None);
        Check(Order(host) == "bac" && dv.SelectedId == "c", "最後のタイルを外したら 1 つ前");
        Check(!dv.BoardKey(Key.Delete, ModifierKeys.Shift) && !dv.BoardKey(Key.A, ModifierKeys.None) && Order(host) == "bac", "ほかのキーは取らない");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(dv.TitleBox), null);
        Check(dv.BoardKey(Key.Enter, ModifierKeys.None) && dv.TitleBox.IsFocused | FocusManager.GetFocusedElement(FocusManager.GetFocusScope(dv.TitleBox)) == dv.TitleBox, "Enter で見出しの欄へ");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(dv.TitleBox), null);

        dv.SelectTile("b");
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.End) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        Item(dv, "b").RaiseEvent(key);
        Check(key.Handled && dv.SelectedId == "a", "キーは下絵が受ける(一覧の部品に渡さない)");
        var tab = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Tab) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        Item(dv, "b").RaiseEvent(tab);
        Check(!tab.Handled, "Tab は取らない(次の部品へ行ける)");
    }

    /// <summary>元に戻す・やり直す: 足す・外す・並べ替え・見出し・大きさ・ページ、打ちかけの欄、Ctrl+Z の受け渡し、ほかの画面が変えた時。</summary>
    private static void CheckDashUndo(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view, Tile("a", "cpu"), Tile("b", "memory"), Tile("c", "net"));
        dv.SelectTile(null);
        Check(!dv.CanUndo && !dv.CanRedo && !dv.UndoButton.IsEnabled && !dv.RedoButton.IsEnabled, "ほかの画面(ここでは設定の入れ替え)が並びを変えたら、控えを捨てる");
        string State() => System.Text.Json.JsonSerializer.Serialize(host.Settings.Dashboard, SettingsStore.Options);
        void Round(string what, Action change, Func<bool> after, Func<bool>? undone = null)
        {
            var was = State();
            change();
            var now = State();
            Check(now != was && after() && dv.UndoButton.IsEnabled, $"{what}: 変わる");
            Click(dv.UndoButton);
            Check(State() == was && dv.RedoButton.IsEnabled && (undone?.Invoke() ?? true), $"{what}: 元に戻す(選び = {dv.SelectedId})");
            Click(dv.RedoButton);
            Check(State() == now && after() && !dv.RedoButton.IsEnabled, $"{what}: やり直す(選び = {dv.SelectedId})");
            dv.Undo();
            Check(State() == was, $"{what}: もう一度戻す");
        }

        Round("足す", () => dv.AddTile("battery"), () => Tiles(host) is [_, _, _, { Kind: "battery" }] && dv.SelectedId == Tiles(host)[3].Id, () => dv.SelectedId is null);
        Round("外す", () => dv.RemoveTile("b"), () => Order(host) == "ac", () => dv.SelectedId == "b" && dv.EditForm.Visibility == Visibility.Visible);
        Round("並べ替え", () => dv.MoveTile("a", 2), () => Order(host) == "bca");
        dv.SelectTile("a");
        var sizes = dv.SizeBox.Children.OfType<RadioButton>().ToList();
        Round("大きさ", () => sizes.Single(r => r.Tag is "large").IsChecked = true, () => Tiles(host)[0].Size == "large" && sizes.Single(r => r.IsChecked == true).Tag is "large",
            () => sizes.Single(r => r.IsChecked == true).Tag is "");
        Round("見出し", () =>
        {
            dv.TitleBox.Text = "速さ";
            dv.Commit();
        }, () => Tiles(host)[0].Title == "速さ" && dv.TitleBox.Text == "速さ", () => dv.TitleBox.Text == "a");
        Round("ページを足す", dv.AddPage, () => host.Settings.Dashboard.Pages.Count == 2 && dv.NoTiles.Visibility == Visibility.Visible, () => dv.Tiles.Count == 3);
        Round("ページを消す", () => dv.DeletePage("board"), () => dv.NoPagesPanel.Visibility == Visibility.Visible && dv.PageBar.Visibility == Visibility.Visible && dv.PageTools.Visibility != Visibility.Visible,
            () => dv.Tiles.Count == 3 && dv.NoPagesPanel.Visibility != Visibility.Visible);

        // 打ちかけの欄は、それだけが 1 回分として戻る
        SetTiles(host, view, Tile("a", "cpu"), Tile("b", "memory"));
        dv.MoveTile("a", 1);
        dv.SelectTile("b");
        dv.TitleBox.Text = "打ちかけ";
        dv.Undo();
        Check(Order(host) == "ba" && Tiles(host)[0].Title == "b" && dv.TitleBox.Text == "b", "打ちかけのまま元に戻すと、欄だけが戻る");
        dv.Undo();
        Check(Order(host) == "ab", "もう一度で、その前の並べ替え");
        dv.Redo();
        dv.Redo();
        Check(Order(host) == "ba" && Tiles(host)[0].Title == "打ちかけ", "やり直すと、打ちかけだった字も戻る");
        dv.MoveTile("a", 0);
        Check(!dv.CanRedo, "新しく変えたら、やり直す物は無くなる");

        // Ctrl+Z・Ctrl+Y: この画面にいて、文字の欄の外の時だけ
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(dv.TitleBox), null);
        Check(view.Shortcut(Key.Z, ModifierKeys.Control) && Order(host) == "ba" && view.Shortcut(Key.Y, ModifierKeys.Control) && Order(host) == "ab", "Ctrl+Z・Ctrl+Y");
        FocusOn(dv.TitleBox);
        Check(!view.Shortcut(Key.Z, ModifierKeys.Control) && Order(host) == "ab", "文字の欄の中の Ctrl+Z は、欄に譲る");
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(dv.TitleBox), null);
        dv.ShowTab(ext: true);
        Check(!view.Shortcut(Key.Z, ModifierKeys.Control) && Order(host) == "ab", "「外部タイル」を出している間は、見えない並びを戻さない");
        dv.ShowTab(ext: false);

        // ほかの設定の保存では控えを捨てない。並びを変えた時は捨てる
        Await(host.ApplySettingsAsync(host.Settings with { ScriptTimeoutSec = 62 }));
        view.Refresh();
        Check(dv.CanUndo, "ほかの設定を変えても、控えは残る");
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = host.Settings.Dashboard with { Pages = [.. host.Settings.Dashboard.Pages, new DashPageDef { Id = "p2", Name = "2" }] } }));
        view.Refresh();
        Check(!dv.CanUndo && !dv.UndoButton.IsEnabled && dv.PageTabs.Items.Count == 2, "ほかの所で並びが変わったら、控えを捨てる(戻すと、そこで消した物が生き返る)");
        for (var i = 0; i < 60; i++)
        {
            dv.MoveTile("a", i % 2 == 0 ? 1 : 0);
        }

        var steps = 0;
        while (dv.CanUndo && steps < 100)
        {
            dv.Undo();
            steps++;
        }

        Check(steps == 50, $"控えは 50 回分: {steps}");
        dv.MoveTile("a", 0);
        dv.MoveTile("nobody", 0);
        dv.SetSize(null);
        Check(!dv.CanUndo, "何も変わらない操作は控えに積まない");
    }

    /// <summary>選んだタイルの欄: いつ書くか・打ちかけを消さないこと・画面の切り替え・ページの札。</summary>
    private static void CheckDashFields(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view, Tile("a", "disk") with { Drive = "C:", Size = "wide" }, Tile("b", "cpuTemp"), Tile("c", "fan") with { Fan = "fan:3" });
        dv.SelectTile("a");
        Check(dv.DriveField.Visibility == Visibility.Visible && dv.FanField.Visibility != Visibility.Visible && dv.WarnField.Visibility != Visibility.Visible && dv.MonitorField.Visibility != Visibility.Visible
            && dv.ExtField.Visibility != Visibility.Visible && dv.KindText.Text == Strings.Get("Kind_disk") && dv.KindNote.Text == Strings.Get("KindNote_disk")
            && dv.TitleNote.Text == Strings.Format("Dash_TitleDefault", Strings.Format("Dash_DiskTitle", "C:")), $"種類の欄だけが出る: {dv.TitleNote.Text}");

        // 打ちかけは、描き直し・ほかの設定の保存で消えない
        dv.TitleBox.Text = "打ちかけ";
        view.RefreshDashboard();
        dv.Refresh(force: true);
        Await(host.ApplySettingsAsync(host.Settings with { ScriptTimeoutSec = 63 }));
        view.Refresh();
        Check(dv.TitleBox.Text == "打ちかけ" && Tiles(host)[0].Title == "a", "打ちかけの欄を、描き直しで戻さない");
        FocusOn(dv.TitleBox);
        FocusOn(dv.DriveBox);
        Check(Tiles(host)[0] is { Title: "打ちかけ", Size: "wide", Drive: "C:" }, "欄を離れると書く(大きさとドライブはそのまま)");
        dv.DriveBox.Text = "e";
        dv.DriveBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        Check(Tiles(host)[0].Drive == "E:" && dv.DriveBox.Text == "E:" && Tiles(host)[0].Title == "打ちかけ", "Enter で書いて、E: の形にそろえる");

        // 誤りのある欄があっても、ほかの欄は書く
        dv.DriveBox.Text = "??";
        dv.TitleBox.Text = "見出しだけ";
        dv.Commit();
        Check(Tiles(host)[0] is { Title: "見出しだけ", Drive: "E:" } && dv.DriveError.Visibility == Visibility.Visible && dv.DriveBox.Text == "??", "誤りのある欄は前の値のまま、ほかの欄は書く");
        dv.SelectTile("b");
        dv.SelectTile("a");
        Check(dv.DriveBox.Text == "E:" && dv.DriveError.Visibility != Visibility.Visible, "選び直すと、設定の値に戻る");
        dv.MoveTile("a", 2);
        dv.DriveBox.Text = "??";
        dv.Undo();
        Check(Order(host) == "abc" && dv.SelectedId == "a" && dv.DriveBox.Text == "E:" && dv.DriveError.Visibility != Visibility.Visible,
            "誤りのある欄のまま元に戻すと、欄も設定の値に戻る(戻っていないように見えない)");

        // 既定のままの題は、対象に付いていく
        dv.SelectTile("c");
        dv.TitleBox.Text = "";
        dv.Commit();
        dv.FanBox.Text = "04";
        dv.Commit();
        Check(Tiles(host)[2] is { Fan: "fan:4" } fan && fan.Title == Strings.Format("Dash_FanTitle", "4") && dv.FanBox.Text == "4", $"ファンの番号を変えると、既定のままの見出しも変わる: {Tiles(host)[2].Title}");
        dv.SelectTile("b");
        dv.Commit();
        Check(Tiles(host)[1].WarnAt is null && dv.WarnBox.Text == "85", "しきい値の無いタイル(前の版)は、触らなければ書き足さない");

        // 大きさ: UI オートメーション(読み上げソフト)の「選ぶ」でも変わる
        dv.SelectTile("a");
        var large = dv.SizeBox.Children.OfType<RadioButton>().Single(r => r.Tag is "large");
        ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(large).GetPattern(PatternInterface.SelectionItem)).Select();
        Check(Tiles(host)[0] is { Size: "large", Title: "見出しだけ" }, "大きさを選ぶと、すぐ書く");
        dv.SelectTile("b");
        Check(Tiles(host)[1].Size is null && Tiles(host)[0].Size == "large", "選び替えた時に、大きさを書き写さない");

        // 画面の切り替えで書く
        dv.TitleBox.Text = "離れる";
        FocusOn(dv.TitleBox);
        view.ShowSection(MainView.StatusSection);
        Check(Tiles(host)[1].Title == "離れる", "打ちかけのまま左の一覧で移っても書く");
        view.ShowSection(MainView.DashboardSection);
        dv.TitleBox.Text = "切り替え";
        dv.ShowTab(ext: true);
        dv.ShowTab(ext: false);
        Check(Tiles(host)[1].Title == "切り替え", "「外部タイル」へ移る時も書く");

        // ページの札
        dv.TitleBox.Text = "ページを足す";
        dv.AddPage();
        Check(Tiles(host)[1].Title == "ページを足す" && dv.SelectedId is null && dv.Tiles.Count == 0, "ページを足す時も書く。新しいページは選びなし");
        Layout(view);
        var tabs = FindAll<RadioButton>(dv.PageTabs).ToList();
        Check(tabs.Count == 2 && tabs[1].IsChecked == true && tabs[0].IsChecked == false, "開いているページの札に印");
        ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(tabs[0]).GetPattern(PatternInterface.SelectionItem)).Select();
        Check(dv.Tiles.Count == 3 && tabs[0].IsChecked == true && tabs[1].IsChecked == false, "札を選ぶとそのページが開く");
        dv.Undo();
        Check(host.Settings.Dashboard.Pages.Count == 1 && dv.Tiles.Count == 3, "戻すと、足したページが消える");

        // 名前を変える・消す(確かめの重ね)
        var tools = FindAll<Button>(dv.PageTools).ToList();
        Click(tools[1]);
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayInput.Text == "机", "名前を変える欄に今の名前");
        view.OverlayInput.Text = " 書斎 ";
        view.ConfirmOverlay();
        Check(host.Settings.Dashboard.Pages[0].Name == "書斎" && dv.PageTabs.Items.Cast<DashPageTab>().Single().Name == "書斎", "ページの名前を変える");
        Click(tools[2]);
        Check(view.OverlayBody.Text == Strings.Format("Dash_DeletePageBody", 3) && host.Settings.Dashboard.Pages.Count == 1, "消す前に、消えるタイルの数を出して確かめる");
        view.ConfirmOverlay();
        Check(host.Settings.Dashboard.Pages.Count == 0 && dv.NoPagesPanel.Visibility == Visibility.Visible && dv.UndoButton.IsEnabled, "消した後も、元に戻せる");
        dv.Undo();
        Check(Tiles(host).Count == 3, "ページとタイルが戻る");
    }

    /// <summary>外部タイル(追補1 FR-5・FR-6): 選び・題・同じページに 2 枚は置けない・ファイルが変わった時・オフ。</summary>
    private static void CheckExtTile(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view);
        ClearExt(host);
        Check(WaitFor(() => host.Ext.Choices.Count == 0), "口のフォルダが空");
        dv.AddTile("ext");
        Check(Tiles(host).Count == 0 && dv.PageMessageText.Text == Strings.Get("Dash_NoExt") && dv.PageMessageGo.Content as string == Strings.Get("Dash_GoExt"), "置いてある物が無ければ、足さずに行き先を出す");
        Click(dv.PageMessageGo);
        Check(dv.ExtPage.Visibility == Visibility.Visible, "行き先は「外部タイル」の画面");
        dv.ShowTab(ext: false);

        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = "録画", text = "録画中" }, new { id = "fps", title = "FPS", value = 59.9, unit = "fps", state = "warn" }));
        Check(WaitFor(() => host.Ext.Choices.Count == 2), "置いたタイルが選べる");
        dv.AddTile("ext");
        Check(Tiles(host) is [{ Kind: "ext", Source: "obs", ExtId: "rec", Title: "", Unit: null }] && dv.ExtField.Visibility == Visibility.Visible && dv.ExtBox.Items.Count == 2
            && dv.ExtBox.SelectedItem is DashExtPick { Text: "OBS / 録画" } && dv.TitleNote.Text == Strings.Format("Dash_TitleDefault", "録画") && dv.ExtError.Visibility != Visibility.Visible,
            "足すと最初の物。見出しは空のまま(ファイルの題を使う)");
        Check(dv.Tiles[0].V is { Title: "録画", Big: null, Lines: "録画中" }, $"下絵にファイルの題と値: {dv.Tiles[0].V}");
        dv.ExtBox.SelectedItem = dv.ExtBox.Items.Cast<DashExtPick>().Single(p => p.Id == "fps");
        Check(Tiles(host) is [{ Source: "obs", ExtId: "fps" }] && dv.Tiles[0].V is { Title: "FPS", Big: "59.9", Unit: "fps", StateText: "注意" }, $"選び替えると、すぐ書いて下絵も変わる: {dv.Tiles[0].V}");
        dv.AddTile("ext");
        Check(Tiles(host) is [_, { ExtId: "rec" }] && dv.ExtBox.Items.Cast<DashExtPick>().Single().Id == "rec", "2 枚目は残りの物。もう置いてある物は選びに出さない");
        dv.AddTile("ext");
        Check(Tiles(host).Count == 2 && dv.PageMessageText.Text == Strings.Get("Dash_ExtUsed"), "全部置いてあれば足さない");
        dv.AddPage();
        dv.AddTile("ext");
        Check(host.Settings.Dashboard.Pages[1].Tiles is [{ ExtId: "rec" }], "別のページには、同じ物を置ける");

        // ファイルが外で変わる
        dv.TitleBox.Text = "打ちかけ ";
        var saved = host.Settings.Dashboard;
        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = "録画", text = "止まっています" }, new { id = "fps", title = "FPS", value = 30 }, new { id = "drop", title = "落ちた数", value = 1 }));
        Check(WaitFor(() =>
        {
            dv.Refresh();
            return dv.ExtBox.Items.Count == 3;
        }) && dv.ExtBox.SelectedItem is DashExtPick { Id: "rec" } && dv.TitleBox.Text == "打ちかけ " && ReferenceEquals(host.Settings.Dashboard, saved), "選んでいる間にファイルが増えたら候補も増える(選びと打ちかけはそのまま、何も書かない)");
        dv.TitleBox.Text = "";
        dv.Commit();
        File.Delete(Path.Combine(host.ExtFolder, "obs.json"));
        Check(WaitFor(() =>
        {
            dv.Refresh();
            return dv.ExtError.Visibility == Visibility.Visible;
        }) && dv.ExtError.Text == TileBuilder.ExtText("missing", english: false) && dv.Tiles[0].V.Lines == dv.ExtError.Text && dv.ExtBox.SelectedItem is DashExtPick { Id: "rec", Text: "obs / rec" },
            $"ファイルが消えたら、下絵にも欄にも理由。選んである物は名前で残る: {dv.ExtError.Text}");
        dv.Commit();
        Check(ReferenceEquals(host.Settings.Dashboard, saved), "消えていても、設定は変えない");

        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Ext = false } }));
        view.Refresh();
        Check(dv.ExtError.Text == TileBuilder.ExtText("off", english: false), "オフの間の理由");
        dv.AddTile("ext");
        Check(dv.PageMessageText.Text == Strings.Get("Dash_Off_ext") && dv.PageMessageGo.Visibility == Visibility.Visible, "オフの間は足さずに、オンにする所を出す");
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Ext = true } }));
    }

    /// <summary>種類の一覧: 16 種類、何が出るかの 1 行、元になる物がオフの種類はその事。</summary>
    private static void CheckPalette(AppHost host, MainView view, DashboardView dv)
    {
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [], SensorHostEnabled = false, QuakeEnabled = false, NowPlayingEnabled = true }));
        SetTiles(host, view);
        dv.SelectTile(null);
        List<DashKindRow> Rows() => [.. dv.Palette.Items.Cast<DashKindRow>()];
        Check(Rows().Select(r => r.Kind).SequenceEqual(DashLimits.Kinds) && Rows().All(r => r.Name.Length > 0 && r.Line.Length > 0 && r.Glyph.Length == 1), "16 種類の名前・記号・説明");
        Check(Rows().Where(r => r.Off).Select(r => r.Kind).SequenceEqual(["cpuTemp", "gpuTemp", "fan", "monitor", "quakeList", "quakeBanner", "weather"])
            && Rows().Single(r => r.Kind == "fan").Line == Strings.Get("Dash_Off_sensor") && Rows().Single(r => r.Kind == "quakeList").Line == Strings.Get("Dash_Off_quake"),
            $"元になる物がまだ使えない種類: {string.Join(",", Rows().Where(r => r.Off).Select(r => r.Kind))}");
        var first = Rows()[0];
        view.Refresh();
        Check(ReferenceEquals(Rows()[0], first), "変わらない間は作り直さない(押している最中に部品が消えない)");
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [SshMonitor], SensorHostEnabled = true, QuakeEnabled = true, NowPlayingEnabled = false, Features = host.Settings.Features with { Ext = false } }));
        view.Refresh();
        Check(Rows().Where(r => r.Off).Select(r => (r.Kind, r.Line)).SequenceEqual([("media", Strings.Get("Dash_Off_media")), ("ext", Strings.Get("Dash_Off_ext")), ("weather", Strings.Get("Dash_Off_weather"))]), "オンにすると説明に戻る");
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [], SensorHostEnabled = false, QuakeEnabled = false, NowPlayingEnabled = true, Features = host.Settings.Features with { Ext = true } }));
        view.Refresh();
        Layout(view);
        var fan = FindAll<Button>(dv.Palette).Single(b => b.Tag is "fan");
        Click(fan);
        Check(Tiles(host) is [{ Kind: "fan", Fan: "fan:1" }] && dv.SelectedId == Tiles(host)[0].Id && dv.EditForm.Visibility == Visibility.Visible, "押すと足して選ぶ(オフの種類も足せる)");
        Check(dv.Tiles[0].V.Lines == "無効", $"下絵には、端末と同じ理由の文: {dv.Tiles[0].V.Lines}");

        // 狭い時は 2 列にして、下絵の下へ
        dv.SelectTile(null);
        view.Measure(new Size(NarrowW, 900));
        view.Arrange(new Rect(0, 0, NarrowW, 900));
        view.UpdateLayout();
        Check(Grid.GetRow(dv.Side) == 1 && Grid.GetColumn(dv.Side) == 0 && dv.PaletteColumns == 2 && ReferenceEquals(dv.Cards.Parent, dv.CardsBelow) && dv.BoardHost.ActualWidth > 400,
            $"狭い窓では、横の欄が下絵の下へ(下絵の幅 {dv.BoardHost.ActualWidth})");
        Layout(view);
        Check(Grid.GetRow(dv.Side) == 0 && Grid.GetColumn(dv.Side) == 2 && dv.PaletteColumns == 1 && ReferenceEquals(dv.Cards.Parent, dv.CardsBeside), "広げると右に戻る");
    }

    /// <summary>読み上げソフトから見た下絵: 名前(題と種類)・状態・何番目・選ぶ。種類の一覧とページの札の名前。</summary>
    private static void CheckDashA11y(AppHost host, MainView view, DashboardView dv)
    {
        SetTiles(host, view, Tile("a", "cpu") with { Title = "CPU" }, Tile("b", "cpuTemp") with { Title = "机の温度" }, Tile("c", "clock") with { Title = "時計" });
        dv.SelectTile(null);
        Layout(view);
        var board = UIElementAutomationPeer.CreatePeerForElement(dv.Board);
        board.ResetChildrenCache();
        var tiles = board.GetChildren() ?? [];
        Check(board.GetName() == Strings.Get("Dash_Board") && tiles.Select(p => p.GetName()).SequenceEqual(["CPU", $"机の温度, {Strings.Get("Kind_cpuTemp")}", "時計"]), $"下絵とタイルの名前: {string.Join("/", tiles.Select(p => p.GetName()))}");
        Check(tiles.Select(p => (p.GetPositionInSet(), p.GetSizeOfSet())).SequenceEqual([(1, 3), (2, 3), (3, 3)]) && tiles[1].GetItemStatus() == "無効", $"何番目かと状態: {tiles[1].GetItemStatus()}");
        dv.MoveTile("c", 0);
        Layout(view);
        Check(tiles.Select(p => p.GetPositionInSet()).SequenceEqual([2, 3, 1]), $"並べ替えた後は、新しい順の番号を読む(部品の順ではない): {string.Join(",", tiles.Select(p => p.GetPositionInSet()))}");
        dv.Undo();
        ((ISelectionItemProvider)tiles[1].GetPattern(PatternInterface.SelectionItem)).Select();
        Check(dv.SelectedId == "b" && dv.TitleBox.Text == "机の温度", "読み上げソフトの「選ぶ」で選べる");
        dv.SelectTile(null);
        Layout(view);
        var root = UIElementAutomationPeer.CreatePeerForElement(dv);
        // 触れる部品の名前。窓が無いので IsVisible と IsKeyboardFocusable は使えない
        List<string> Names(Func<UIElement, bool> where) => [.. Peers(root, fresh: true).OfType<UIElementAutomationPeer>()
            .Where(p => p.Owner is ButtonBase or TextBox or ComboBox && p.Owner is not RepeatButton && where(p.Owner)).Select(p => p.GetName())];
        var names = Names(Shown);
        Check(names.All(n => n.Length > 0) && names.Contains("机") && names.Contains(Strings.Get("Panel_Undo")) && names.Any(n => n.StartsWith(Strings.Get("Kind_battery"), StringComparison.Ordinal)),
            $"押せる物に全部名前がある: {string.Join(" | ", names)}");
        dv.SelectTile("b");
        Layout(view);
        names = Names(e => e.IsDescendantOf(dv.EditForm)); // 畳んである種類ごとの欄も見る
        Check(names.Count == 14 && names.All(n => n.Length > 0 && !n.Any(c => c is >= '\uE000' and <= '\uF8FF')), $"欄の部品に名前がある(記号ではない): {string.Join(" | ", names)}");
    }

    /// <summary>畳んだ物の中に入っていない部品か。</summary>
    private static bool Shown(DependencyObject? d)
    {
        for (; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    // ===== 写真 =====

    /// <summary>いろいろな種類の n 個(先頭から順に使う。24 個まで)。</summary>
    private static DashTileDef[] ManyTiles(int n)
    {
        string[] kinds = ["clock", "cpu", "memory", "disk", "net", "gpu", "monitor", "cpuTemp", "fan", "quakeList", "media", "battery"];
        return [.. Enumerable.Range(0, n).Select(i => kinds[i % kinds.Length] is var k
            ? new DashTileDef { Id = $"m{i}", Kind = k, Title = i < kinds.Length ? DashboardView.KindName(k) : $"{DashboardView.KindName(k)} 2", Unit = k is "cpu" or "memory" or "disk" or "gpu" or "battery" ? "%" : k == "cpuTemp" ? "\u2103" : k == "fan" ? "rpm" : null, MonitorId = "m-ssh", Drive = "C:", Fan = "fan:1" }
            : null!)];
    }

    /// <summary>ダッシュボードの編集の写真: 空・1・7・24 個、選んだ時、引いている所、外部タイル、足せない理由、ページ 10 枚、広い窓。</summary>
    private static void DashShots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var dv = view.DashboardPage;
        var ja = lang == "ja";
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        void Put(params DashTileDef[] tiles)
        {
            Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "p-shot", Name = ja ? "机" : "Desk", Tiles = tiles }] } }));
            dv.SelectTile(null);
            view.Refresh();
            WaitFor(() => host.Dashboard.LastSample is not null);
            dv.Refresh();
        }

        // 値は作り物(温度の注意・ディスクの異常・監視・地震・曲)。画面の部品に直接入れる(窓が無いので、1 秒ごとの描き直しは来ない)
        void Fill()
        {
            foreach (var c in dv.Tiles)
            {
                c.V = c.Kind switch
                {
                    "disk" => c.V with { Big = "4", Unit = "%", Lines = ja ? "20 GB 空き" : "20 GB free", Meter = 0.04, State = "bad", StateText = Strings.Get("Dash_State_bad") },
                    "cpuTemp" => c.V with { Big = "91", Unit = "\u2103", Lines = "", State = "warn", StateText = Strings.Get("Dash_State_warn") },
                    "fan" => c.V with { Big = "1240", Unit = "rpm", Lines = "", State = "ok" },
                    "gpu" => c.V with { Big = "100", Unit = "%", Lines = "", Meter = 1, State = "ok" },
                    "battery" => c.V with { Big = "87", Unit = "%", Lines = ja ? "充電中" : "Charging", Meter = 0.87, State = "ok" },
                    "monitor" => c.V with { Big = ja ? "正常" : "Up", Unit = null, Lines = "", State = "ok" },
                    "quakeList" => c.V with { Big = null, Lines = "11/25 21:04 宮古島近海 M4.0 最大震度 1\n11/25 18:22 福島県沖 M4.8 最大震度 3\n11/24 03:10 — M— 最大震度 —", State = "ok" },
                    "media" => c.V with { Big = null, Lines = ja ? "夜明けの前の長い長い曲の名前 — とある歌手" : "A long song name before the dawn — Some Artist", State = "ok" },
                    _ => c.V,
                };
            }
        }

        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [SshMonitor], SensorHostEnabled = true, QuakeEnabled = true }));
        view.ShowSection(MainView.DashboardSection);
        Put();
        Shot(stage, W, null, P("dash-0-full"));
        Shot(stage, NarrowW, null, P("dash-0-narrow-full"));
        Put(ManyTiles(1));
        Shot(stage, W, null, P("dash-1-full"));
        Shot(stage, NarrowW, null, P("dash-1-narrow-full"));
        Put(ManyTiles(7));
        Fill();
        Shot(stage, W, 800, P("dash-7"));
        Shot(stage, NarrowW, null, P("dash-7-narrow-full"));
        dv.SelectTile("m3");
        Fill();
        Shot(stage, W, null, P("dash-select-full"));
        Shot(stage, NarrowW, null, P("dash-select-narrow-full"));
        Shot(stage, 1500, null, P("dash-select-wide-full"));

        // 引いている所(2 番目のタイルを 5 番目へ)
        Shot(stage, W, 800, P("dash-drag"));
        dv.Press(Mid(dv, "m1"));
        dv.DragTo(Mid(dv, "m1") + new Vector(30, 24));
        dv.DragTo(Mid(dv, "m4") + new Vector(-14, 10));
        Fill();
        Shot(stage, W, 800, P("dash-drag"));
        dv.CancelDrag();

        Put([.. ManyTiles(12), new DashTileDef { Id = "strip", Kind = "quakeBanner", Title = DashboardView.KindName("quakeBanner") }]);
        Fill();
        Shot(stage, W, null, P("dash-12-full"));
        Shot(stage, NarrowW, null, P("dash-12-narrow-full"));
        Put(ManyTiles(24));
        Fill();
        Shot(stage, W, null, P("dash-24-full"));
        Shot(stage, NarrowW, null, P("dash-24-narrow-full"));
        dv.AddTile("cpu");
        Shot(stage, NarrowW, 800, P("dash-toomany-narrow"));

        // 外部タイル: 選んだ時、ファイルが消えた時
        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = ja ? "録画" : "Recording", text = ja ? "録画中" : "On air", state = "ok" }, new { id = "fps", title = "FPS", value = 59.9, unit = "fps", text = ja ? "目標は 60" : "Target 60", state = "warn" }));
        PutExt(host, "specstatus", ExtJson(ja ? "仕様書の進み" : "Spec progress", TimeSpan.Zero, 600, new { id = "done", title = ja ? "済んだ仕様書" : "Done", value = 42 }));
        WaitFor(() => host.Ext.Choices.Count == 3);
        Put([.. ManyTiles(3), .. host.Ext.Choices.Select((c, i) => new DashTileDef { Id = $"x{i}", Kind = "ext", Source = c.Source, ExtId = c.Id })]);
        dv.SelectTile("x1");
        Fill();
        Shot(stage, W, null, P("dash-ext-full"));
        Shot(stage, NarrowW, null, P("dash-ext-narrow-full"));
        File.Delete(Path.Combine(host.ExtFolder, "obs.json"));
        WaitFor(() =>
        {
            dv.Refresh();
            return dv.ExtError.Visibility == Visibility.Visible;
        });
        Shot(stage, W, null, P("dash-ext-missing-full"));
        Shot(stage, NarrowW, null, P("dash-ext-missing-narrow-full"));
        ClearExt(host);

        // 監視の対象が無い・ページ 10 枚(長い名前)
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [] }));
        Put(ManyTiles(2));
        dv.AddTile("monitor");
        Shot(stage, W, 800, P("dash-nomonitor"));
        Shot(stage, NarrowW, 800, P("dash-nomonitor-narrow"));
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Dashboard = new Dashboard { Pages = [.. Enumerable.Range(1, DashLimits.MaxPages).Select(i => new DashPageDef { Id = $"tp{i}", Name = i == 3 ? (ja ? "とても長い名前を付けたページの札" : "A page with a really long name on it") : $"{(ja ? "ページ" : "Page")} {i}", Tiles = ManyTiles(i) })] },
            SensorHostEnabled = false,
            QuakeEnabled = false,
        }));
        view.Refresh();
        dv.OpenPage("tp3");
        Shot(stage, NarrowW, null, P("dash-tabs-narrow-full"));
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard() }));
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
