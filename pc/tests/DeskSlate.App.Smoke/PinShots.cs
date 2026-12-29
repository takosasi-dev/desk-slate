// 固定ボタンの写真(--shots <フォルダ> pin で、これだけ)。大きさと写し方は EditorShots.cs の Four。
// 見本は、出ない訳の 3 つ(先の固定がある・自分のボタンがある・マスが無い)・行と列の数が違うページ・長いページ名・フォルダとそれを開く固定・6 行 8 列の小さい鍵・つまみ・字の無い鍵が、1 度に見える並び。
using System.IO;
using System.Reflection;
using System.Windows;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static Panel PinSamplePanel()
    {
        static PanelButtonDef Pin(PanelButtonDef b) => b with { Pinned = true };
        var url = new OpenAction { Kind = "url", Target = "https://example.com/" };
        var mute = new AudioAction { Target = "mic", Command = "toggleMute" };
        var full = FullPage();
        return new Panel
        {
            Pages =
            [
                new PanelPageDef { Id = "pin-first", Name = "いつもの", Rows = 4, Cols = 8, Buttons = [Pin(B(2, 4, "止める", "red", "power", new AppAction { Command = "panic" })), Pin(B(0, 5, "録画", "red", "record", url)), Pin(B(3, 5, "メモ帳", "gray", "file", url))] },
                new PanelPageDef
                {
                    Id = "pin-main", Name = "メイン", Rows = 3, Cols = 5,
                    Buttons =
                    [
                        B(0, 0, "再生", "green", "play", new MediaAction()) with { LongAction = new MediaAction { Command = "next" } },
                        Pin(B(0, 1, "全体の音量", "teal", "volumeUp", new AudioAction { Command = "dial" })),
                        Pin(B(0, 4, "マイク", "green", "mic", new ToggleAction { A = mute, B = mute, LabelB = "ミュート中", ColorB = "red", IconB = "micOff" }) with { Live = "mute:mic" }),
                        Pin(B(1, 4, "", "purple", "star", new MediaAction())),
                        Pin(B(2, 4, "配信の画面を切り替える", "blue", "web", url) with { LongAction = new MediaAction() }),
                    ],
                },
                new PanelPageDef { Id = "pin-game", Name = "ゲーム", Rows = 2, Cols = 4, Buttons = [B(0, 1, "OBS", "blue", "record", url)] },
                new PanelPageDef { Id = "pin-talk", Name = "会話", Rows = 3, Cols = 5, Buttons = [B(1, 1, "Discord", "blue", "web", url), B(1, 2, "ロック", "yellow", "lock", new PowerAction { Command = "lock" })] },
                new PanelPageDef { Id = "pin-stream", Name = "配信の準備と片付け(土曜日の夜の回)", Rows = 3, Cols = 5, Buttons = [B(0, 4, "配信開始", "purple", "layers", url), Pin(B(2, 0, "始める前に確かめる事の一覧を開く", "orange", "file", url)), Pin(B(1, 0, "道具", "yellow", "folder", new PageAction { PageId = "pin-tools" }))] },
                new PanelPageDef { Id = "pin-tools", Name = "配信の道具", Rows = 3, Cols = 5, Folder = true, Buttons = [B(0, 0, "戻る", "gray", "back", new PageAction { PageId = "pin-stream" })] },
                full with { Buttons = [.. full.Buttons.Select(b => (b.Row, b.Col) == (4, 2) ? b with { Pinned = true, Action = new AudioAction { Command = "dial" } } : b with { Pinned = b.Row >= 3 && (b.Row + b.Col) % 3 == 0 })] },
            ],
        };
    }

    /// <summary>マウスを乗せた時の見た目にする・戻す(本物のマウスは動かさない)。</summary>
    private static void PinHover(UIElement item, bool on) =>
        item.SetValue((DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!, on);

    private static void PinShots(AppHost host, MainView view, string lang, string outDir, Action<string, Action<PanelEditor>, bool> four)
    {
        void Fresh()
        {
            Await(host.ApplySettingsAsync(host.Settings with { Panel = PinSamplePanel() }));
            view.Refresh();
        }

        void At(PanelEditor ed, string page, (int Row, int Col)? cell = null)
        {
            ed.OpenPage(page);
            ed.SelectNothing();
            if (cell is (var row, var col))
            {
                ed.PickCell(row, col);
            }

            See(ed, ed.Board); // 小さい窓では、前の場面で送った所のまま
        }

        Fresh();
        four("pin-on", ed =>
        {
            At(ed, "pin-main", (2, 4));
            See(ed, ed.Inspector.PinMiss);
        }, true);
        Shot(view.PanelPage.CellMenu(), 300, null, Path.Combine(outDir, $"pin-menu-on-{lang}.png"));
        four("pin-off", ed =>
        {
            At(ed, "pin-main", (0, 0));
            See(ed, ed.Inspector.PinCheck);
        }, false);
        Shot(view.PanelPage.CellMenu(), 300, null, Path.Combine(outDir, $"pin-menu-off-{lang}.png"));

        // 欄の、押す場所がずれるページの行と、固定にしたフォルダの行
        foreach (var (name, page, row, col) in new[] { ("pin-moves", "pin-main", 0, 4), ("pin-folder", "pin-stream", 1, 0) })
        {
            four(name, ed =>
            {
                At(ed, page, (row, col));
                See(ed, ed.Inspector.PinMiss);
            }, true);
        }

        // ほかのページから来る薄い絵(消えている時・点いている時・マウスを乗せた時・選んだ時・上へ引いた時)と、小さい鍵の印
        four("pin-faint", ed => At(ed, "pin-talk"), false);
        four("pin-lit", ed => ed.Board.LitView.IsChecked = true, false);
        four("pin-hover", ed =>
        {
            ed.Board.OffView.IsChecked = true;
            At(ed, "pin-talk");
            PinHover(HandItem(ed, 0, 4), on: true);
        }, false);
        four("pin-slot", ed =>
        {
            At(ed, "pin-talk", (0, 4));
            PinHover(HandItem(ed, 0, 4), on: false);
        }, true);
        four("pin-slot-long", ed => At(ed, "pin-talk", (2, 0)), true);
        four("pin-drag", ed =>
        {
            ed.Board.CancelDrag();
            At(ed, "pin-talk");
            ed.Board.Press(HandMid(ed, 1, 1));
            var to = HandMid(ed, 0, 4);
            ed.Board.DragTo(new Point(to.X + 8, to.Y + 6));
        }, false);
        four("pin-full", ed =>
        {
            ed.Board.CancelDrag();
            At(ed, "page-full");
        }, false);

        four("pin-gone", ed =>
        {
            Fresh();
            ed.Refresh();
            ed.RemovePage("pin-main");
        }, false);
    }
}
