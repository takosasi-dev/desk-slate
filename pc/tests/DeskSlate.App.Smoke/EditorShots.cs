// パネルの編集の写真(--shots <フォルダ> panel で、これだけ): 選んでいる物ごとに、広い窓・ふつう・小さい窓・いちばん小さい窓(左の案内が縮んだ後の幅)の 4 つの大きさで写す。
// 見本のパネルは、ほかの写真の見本(SamplePanel ほか)を 1 つに並べた物と、6 行 8 列のページ。確かめの窓は開かない(重ねだけを写す)。
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>6 行 8 列のページに、色・記号・字の長さの違うボタンを 42 個。</summary>
    private static PanelPageDef FullPage()
    {
        string[] labels = ["音", "OBS", "メモ帳", "録画", "配信の画面を切り替える", "Visual Studio Code", "Discord ミュート", "画面を消す"];
        ButtonAction[] actions =
        [
            new MediaAction { Command = "playPause" }, new KeysAction { Steps = [new KeyStep { Mods = ["ctrl"], Key = "S" }] }, new OpenAction { Kind = "url", Target = "https://example.com/" },
            new AudioAction { Target = "master", Command = "up", Step = 5 }, new AppAction { Command = "openTab", Tab = "mixer" },
        ];
        return new PanelPageDef
        {
            Id = "page-full", Name = "全部入り", Rows = 6, Cols = 8,
            Buttons = [.. Enumerable.Range(0, 48).Where(i => i % 8 != 5).Select(i =>
                B(i / 8, i % 8, labels[i * 3 % labels.Length], PanelLimits.Colors[i % PanelLimits.Colors.Count], i % 7 == 6 ? null : PanelLimits.Icons[i % PanelLimits.Icons.Count], actions[i % actions.Length]) with
                {
                    Live = i % 11 == 3 ? "clock" : null,
                })],
        };
    }

    /// <summary>ページ 5 つ(作業・ゲーム・配信・アプリ・全部入り)と、切り替えの決まり。</summary>
    private static Panel EditorSamplePanel(string dir)
    {
        var work = SamplePanel(dir);
        return new Panel
        {
            Pages = [.. work.Pages, ActionSamplePanel(dir).Pages[1], HeadlineSamplePanel().Pages[0] with { Name = "アプリ" }, FullPage()],
            PageRules = [.. work.PageRules, new PageRule { Exe = "obs64.exe", PageId = "page-stream" }, new PageRule { Exe = "discord.exe", PageId = "page-stream" }, new PageRule { Exe = "chrome.exe", PageId = "page-stream" }],
        };
    }

    /// <summary>長く押した時の 3 つの形・押している間だけのキー・自分の画像・ラベルの無い鍵の大きな記号を並べたページ。</summary>
    private static Panel LongSamplePanel(string dir, PictureStore store)
    {
        var (sea, script) = (Path.Combine(dir, "sea.png"), Path.Combine(dir, "release.ps1"));
        SavePicture(new PngBitmapEncoder(), sea, DrawnPicture(640, 480, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0xB3, 0x6B), Color.FromRgb(0x5B, 0x7F, 0xD9), 90), null, new Rect(0, 0, 640, 480));
            dc.DrawEllipse(Brushes.LightYellow, null, new Point(320, 250), 70, 70);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x4E, 0x73)), null, new Rect(0, 270, 640, 210));
        }));
        File.WriteAllText(script, "exit 0\n");
        var picture = store.Save(PictureFile.Load(sea)!);
        return new Panel
        {
            Pages =
            [
                new PanelPageDef
                {
                    Id = "page-long", Name = "長押しと画像", Rows = 2, Cols = 4,
                    Buttons =
                    [
                        B(0, 0, "再生", "green", "play", new MediaAction()) with { LongAction = new MediaAction { Command = "next" } },
                        B(0, 1, "スリープ", "gray", "sleep", new PowerAction { Command = "sleep" }) with { LongOnly = true },
                        B(0, 2, "話す", "orange", "mic", new KeysAction { Hold = true, Steps = [new KeyStep { Key = "F13" }] }),
                        B(0, 3, "リリース", "blue", "web", new OpenAction { Kind = "url", Target = "https://example.com/" }) with { LongAction = new ScriptAction { Path = script, Args = ["--all"] } },
                        B(1, 0, "写真", "teal", picture, new OpenAction { Kind = "folder", Target = dir }),
                        B(1, 1, "", "teal", picture, new MediaAction()),
                        B(1, 2, "", "purple", "star", new MediaAction()) with { LongAction = new PageAction { PageId = "page-long" } },
                    ],
                },
                new PanelPageDef { Id = "page-next", Name = "次", Rows = 2, Cols = 3, Buttons = [B(0, 0, "", "blue", picture, new MediaAction()), B(1, 2, "消音", "red", "mute", new AudioAction())] },
            ],
        };
    }

    /// <summary>消した監視・ページ・音量プリセットを使っているボタン、この版では読めない動作、10 段のマルチ(手で書いたファイル)、.bat を「開く」にしたボタン。</summary>
    private static Panel GoneSamplePanel() => new()
    {
        Pages =
        [
            new PanelPageDef
            {
                Id = "page-gone", Name = "消えた物", Rows = 2, Cols = 4,
                Buttons =
                [
                    B(0, 0, "サーバの様子", "green", "monitor", new OpenAction { Kind = "url", Target = "https://example.com/" }) with { Live = "monitor:gone" },
                    B(0, 1, "ゲームのページ", "blue", "star", new PageAction { PageId = "gone" }),
                    B(0, 2, "夜の音量", "teal", "volumeUp", new AudioAction { Command = "preset", Preset = "gone" }),
                    B(0, 3, "先の版の物", "gray", null, new UnknownAction(System.Text.Json.JsonDocument.Parse("""{"type":"teleport"}""").RootElement)),
                    B(1, 0, "配信開始", "purple", "record", new MultiAction { Steps = [.. Enumerable.Range(0, 10).Select(i => new MultiStep { Action = new MediaAction { Command = i % 2 == 0 ? "playPause" : "next" }, DelayMs = i * 100 })] }),
                    B(1, 1, "控えを取る", "yellow", "file", new OpenAction { Kind = "file", Target = @"C:\Tools\backup.bat" }),
                ],
            },
        ],
    };

    /// <summary>右の欄の、その所まで送る。</summary>
    private static void See(PanelEditor ed, FrameworkElement part)
    {
        ed.UpdateLayout();
        part.BringIntoView();
        ed.UpdateLayout();
    }

    /// <param name="only">"acts" なら新しい動作の欄(EditorActShots.cs)だけ、"pin" なら固定ボタン(PinShots.cs)だけを写す。</param>
    private static void EditorShots(AppHost host, string lang, string outDir, string dir, string? only = null)
    {
        var keep = host.Settings;
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = EditorSamplePanel(dir), Monitors = [SshMonitor], AllowKeyActions = true, AllowScriptActions = true, AllowPowerActions = false, BlockedApps = [], UsbEnabled = false,
        }));
        WaitFor(() => !host.AdbMissing); // adb の案内を帯から消す
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        view.Refresh();
        view.ShowSection(MainView.PanelSection);

        // 左の案内が 64px に縮んだ時の幅は、この画面だけを置いて写す(720x460 の窓 = 656 x 412)
        var alone = new PanelEditor();
        alone.Attach(host, view.Ask);
        var small = Stage(new Window { Background = main.Background, Foreground = main.Foreground, FontFamily = main.FontFamily, FontSize = main.FontSize, Content = alone });
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        (FrameworkElement Stage, PanelEditor Editor, int Width, int Height, string Name)[] sizes =
            [(stage, view.PanelPage, 1600, 1000, "1600"), (stage, view.PanelPage, 1040, 800, "1040"), (stage, view.PanelPage, 900, 600, "900"), (small, alone, 656, 412, "720")];

        // full は、いちばん小さい窓の下までも
        void Four(string name, Action<PanelEditor> set, bool full = false)
        {
            foreach (var at in sizes)
            {
                at.Editor.Refresh(force: true);
                Shot(at.Stage, at.Width, at.Height, P(name + "-" + at.Name)); // 大きさを決めてから入れる(引く途中の絵は、升の置き場所で決まる)
                set(at.Editor);
                Pump(); // 選びの箱は、選んだ物の表示を後で入れ替える
                Shot(at.Stage, at.Width, at.Height, P(name + "-" + at.Name));
            }

            if (full)
            {
                Shot(small, 656, null, P(name + "-720-full"));
            }
        }

        string Id(string page, string label) => host.Settings.Panel.Pages.Single(p => p.Id == page).Buttons.Single(b => b.Label == label).Id;
        void On(PanelEditor ed, string page, string label)
        {
            ed.OpenPage(page);
            ed.SelectButton(Id(page, label));
        }

        void Done()
        {
            Await(host.ApplySettingsAsync(keep));
            WaitFor(() => host.AdbMissing); // 次の写真は、adb の案内の帯が出た所から
            view.Detach();
            main.AllowClose = true;
            main.Close();
        }

        if (only != "pin")
        {
            ActShots(host, view, lang, Four);
        }

        if (only != "acts")
        {
            PinShots(host, view, lang, outDir, Four);
        }

        if (only is "acts" or "pin")
        {
            Done();
            return;
        }

        Await(host.ApplySettingsAsync(host.Settings with { Panel = EditorSamplePanel(dir) }));
        view.Refresh();
        Four("ed-none", ed => ed.OpenPage("page-work"), full: true);
        Four("ed-slot", ed => ed.PickCell(1, 3), full: true);
        Four("ed-filter", ed => ed.Gallery.FilterBox.Text = lang == "ja" ? "おん" : "vol");
        Four("ed-open", ed => On(ed, "page-hl", "Discord"), full: true);
        Four("ed-keys", ed => On(ed, "page-work", "マイク"));
        Four("ed-icons", ed => ed.Inspector.IconPick.Open());
        Four("ed-script", ed => On(ed, "page-work", "デプロイ"), full: true);
        Four("ed-change", ed => ed.Fields.OpenGallery());
        Four("ed-multi", ed =>
        {
            On(ed, "page-stream", "配信開始");
            ed.SelectPart(1);
        }, full: true);
        Four("ed-toggle", ed => On(ed, "page-stream", "マイク"), full: true);
        Four("ed-lit", ed => ed.Board.LitView.IsChecked = true);
        (view.PanelPage.Board.OffView.IsChecked, alone.Board.OffView.IsChecked) = (true, true);

        Four("ed-error", ed =>
        {
            On(ed, "page-work", "QuickGate");
            ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "ftp://example.com/" } });
        });
        Four("ed-full", ed =>
        {
            ed.DiscardDraft();
            ed.OpenPage("page-full");
        }, full: true);

        // 引いている途中(写しを置く印・落ちる所)と、消した後の知らせ
        Four("ed-drag", ed =>
        {
            ed.Board.CancelDrag();
            ed.OpenPage("page-work");
            var from = ed.Board.Items.Single(c => c is { Row: 0, Col: 0 }).Box;
            var to = ed.Board.Items.Single(c => c is { Row: 1, Col: 3 }).Box;
            ed.Board.Press(new Point(from.X + (from.Width / 2), from.Y + (from.Height / 2)));
            ed.Board.DragTo(new Point(to.X + (to.Width / 2) + 8, to.Y + (to.Height / 2) + 6), copy: true);
        });
        _ = view.PanelPage.Board.CancelDrag() | alone.Board.CancelDrag();

        Four("ed-toast", ed =>
        {
            Await(host.ApplySettingsAsync(host.Settings with { Panel = EditorSamplePanel(dir) }));
            ed.Refresh();
            ed.RemovePage("page-stream");
        });
        Await(host.ApplySettingsAsync(host.Settings with { Panel = EditorSamplePanel(dir) }));
        view.Refresh();

        // 長く押した時・自分の画像(欄のその所まで送って写す)
        Await(host.ApplySettingsAsync(host.Settings with { Panel = LongSamplePanel(dir, host.Pictures) }));
        view.Refresh();
        Four("ed-long", ed =>
        {
            On(ed, "page-long", "再生");
            See(ed, ed.Inspector.LongRoot);
        }, full: true);
        Four("ed-long-choose", ed =>
        {
            LongTab(ed, LongMode.None).IsChecked = true;
            LongTab(ed, LongMode.Action).IsChecked = true; // 前の動作が戻る
            ed.Inspector.LongRoot.OpenGallery();
        });
        Four("ed-long-only", ed =>
        {
            On(ed, "page-long", "スリープ");
            See(ed, ed.Inspector.LongNote);
        });
        Four("ed-long-hold", ed =>
        {
            On(ed, "page-long", "話す");
            See(ed, ed.Inspector.LongNote);
        });
        Four("ed-long-script", ed =>
        {
            On(ed, "page-long", "リリース");
            See(ed, ed.Inspector.LongRoot);
        }, full: true);
        Four("ed-picture", ed => On(ed, "page-long", "写真"), full: true);
        Four("ed-picture-bad", ed =>
        {
            ed.Inspector.ShowPictureError(Strings.Get("Picture_Unreadable"), sideB: false);
            See(ed, ed.Inspector.IconError);
        });
        Four("ed-land", ed =>
        {
            ed.SelectNothing();
            ed.UpdateLayout();
            HandFiles(ed.Board.Host, DragDrop.DragOverEvent, HandMid(ed, 0, 1), Path.Combine(dir, "sea.png"));
        });
        foreach (var at in sizes)
        {
            HandFiles(at.Editor.Board.Host, DragDrop.DragLeaveEvent, default, Path.Combine(dir, "sea.png"));
        }

        // 消えた物を使っているボタン(下絵の印と、監視の欄の理由)・段の多すぎるマルチ・スクリプトを「開く」にした時の案内・作りかけのボタン・書きかけのある書き出し
        Await(host.ApplySettingsAsync(host.Settings with { Panel = GoneSamplePanel() }));
        view.Refresh();
        Four("ed-gone", ed =>
        {
            On(ed, "page-gone", "サーバの様子");
            See(ed, ed.Inspector.Live.LiveMonitorNote);
        }, full: true);
        Four("ed-many", ed =>
        {
            On(ed, "page-gone", "配信開始");
            See(ed, ed.Inspector.Multi.MultiError);
        }, full: true);
        Four("ed-bat", ed => On(ed, "page-gone", "控えを取る"), full: true);
        void MakeNew(PanelEditor ed)
        {
            Await(host.ApplySettingsAsync(host.Settings with { Panel = GoneSamplePanel() })); // 前の大きさで作った物を片付ける
            ed.Refresh();
            ed.CreateAt(1, 3, ActionCatalog.Get("openUrl"));
        }

        Four("ed-new", MakeNew);
        Four("ed-exported", ed =>
        {
            MakeNew(ed);
            ed.Pick = _ => Path.Combine(dir, "deskslate-panel.json");
            ed.Export();
        });

        // 読み込みの確かめ: 今の物と読み込む物を数えた表
        var file = Path.Combine(dir, "deskslate-panel.json");
        var stream = EditorSamplePanel(dir);
        File.WriteAllText(file, PanelFile.Export(stream with { Pages = [.. stream.Pages, .. host.Settings.Panel.Pages.Take(1)] }, host.Pictures.Read));
        view.PanelPage.Pick = _ => file;
        view.PanelPage.Import();
        Shot(stage, 1040, 800, P("ed-import-1040"));
        Shot(stage, 720, 460, P("ed-import-720"));
        view.ConfirmOverlay();
        Shot(stage, 1040, 800, P("ed-imported-1040"));
        Await(host.ApplySettingsAsync(host.Settings with { Panel = EditorSamplePanel(dir) }));
        view.Refresh();

        // 承認の確かめ: 長い場所と引数・小さい窓
        var many = host.Settings.Panel.Pages[0].Buttons.Single(b => b.Label == "デプロイ");
        view.PanelPage.SelectButton(many.Id);
        view.PanelPage.Apply(d => d with { Action = ((ScriptAction)d.Action) with { Args = [.. Enumerable.Range(1, 12).Select(i => $"--option-{i}=value number {i}")] } });
        view.PanelPage.AskApprove();
        Shot(stage, 1040, 800, P("ed-approve-1040"));
        Shot(stage, 720, 460, P("ed-approve-720"));
        view.CloseOverlay();

        // ページが無い
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel() }));
        view.Refresh();
        Four("ed-empty", _ => { });
        Done();
    }
}
