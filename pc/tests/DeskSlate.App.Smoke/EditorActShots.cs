// 2026-12-24 に足した動作の欄とフォルダの写真(--shots <フォルダ> acts で、これと記号の一覧だけ)。大きさと写し方は EditorShots.cs の Four。
// 音のファイルは場所の字だけ(無い所を指す。鳴らさない)。再生デバイスは偽の 2 つ(Speakers・Headphones)と、つながっていない 1 つ。
using System.Windows;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private const string Bell = @"C:\Sounds\ベル.wav";

    /// <summary>足した動作の全部を 1 枚に並べたページと、ボタンから開くフォルダ、開くボタンの無いフォルダ。</summary>
    private static Panel ActsSamplePanel()
    {
        PanelButtonDef A(int row, int col, string key, ButtonAction? action = null, string? label = null)
        {
            var item = ActionCatalog.Get(key);
            return B(row, col, label ?? item.Name, item.Color, item.Icon, action ?? item.Make("acts-tools")) with { Live = item.Live };
        }

        var clap = @"C:\Sounds\拍手と歓声 (長い方).mp3";
        var lost = new DeviceRef { Id = "fake-usb", Name = "USB ヘッドセット (2- Sample Audio Device)" };
        var steps = new[] { Bell, clap }.Select(path => new MultiStep { Action = new SoundAction { Path = path } });
        return new Panel
        {
            Pages =
            [
                new PanelPageDef
                {
                    Id = "acts", Name = "配信", Rows = 3, Cols = 5,
                    Buttons =
                    [
                        A(0, 0, "sound", new SoundAction { Path = clap, Volume = 80 }), A(0, 1, "soundStop"), A(0, 2, "timer", new TimerAction { Seconds = 330, Sound = Bell }), A(0, 3, "stopwatch"), A(0, 4, "counter"),
                        A(1, 0, "volDial"), A(1, 1, "volSet", new AudioAction { Target = "discord.exe", Command = "set", Level = 35 }),
                        A(1, 2, "output", new AudioAction { Command = "output", Device = new DeviceRef { Id = Speakers, Name = "Speakers" }, Device2 = lost }), A(1, 3, "micHold"), A(1, 4, "close", new CloseAction { Exe = "obs64.exe" }),
                        A(2, 0, "random", new MultiAction { Random = true, Steps = [.. steps, new MultiStep { Action = new TextAction { Text = "gg" } }] }), A(2, 1, "folder"), A(2, 3, "keyDial", KeyDialFields.Sets[0].Action, KeyDialFields.NameOf(KeyDialFields.Sets[0].Action)) with { Icon = "search" },
                        A(2, 2, "sound", new SoundAction { Path = Bell, Mode = "loop", Volume = 30, Output = lost, Output2 = new DeviceRef { Id = Headphones, Name = "Headphones" } }, "ベル") with { LongAction = new SoundAction { Command = "stopAll" } },
                    ],
                },
                new PanelPageDef { Id = "acts-game", Name = "ゲーム", Rows = 2, Cols = 4, Buttons = [A(0, 0, "playPause")] },
                new PanelPageDef { Id = "acts-tools", Name = "配信の道具", Rows = 3, Cols = 5, Folder = true, Buttons = [B(0, 0, Strings.Get("Icon_back"), "gray", "back", new PageAction { PageId = "acts" }), A(0, 1, "mute"), A(0, 2, "volUp")] },
                new PanelPageDef { Id = "acts-lost", Name = "前の道具", Rows = 2, Cols = 3, Folder = true, Buttons = [A(0, 0, "mute")] },
            ],
            PageRules = [new PageRule { Exe = "obs64.exe", PageId = "acts" }],
        };
    }

    private static void ActShots(AppHost host, MainView view, string lang, Action<string, Action<PanelEditor>, bool> four)
    {
        Await(host.ApplySettingsAsync(host.Settings with { Panel = ActsSamplePanel() }));
        view.Refresh();
        void On(PanelEditor ed, string label, string page = "acts")
        {
            ed.OpenPage(page);
            ed.SelectButton(host.Settings.Panel.Pages.Single(p => p.Id == page).Buttons.Single(b => b.Label == label).Id);
        }

        void Of(PanelEditor ed, string key) => On(ed, ActionCatalog.Get(key).Name);
        void Page(PanelEditor ed, string page)
        {
            ed.OpenPage(page);
            ed.SelectNothing();
        }

        // 一覧と、欄(動作ごと)
        four("act-slot", ed =>
        {
            ed.OpenPage("acts");
            ed.PickCell(2, 4);
        }, true);
        four("act-filter", ed => ed.Gallery.FilterBox.Text = lang == "ja" ? "音" : "sound", false);
        four("act-sound", ed =>
        {
            ed.Gallery.FilterBox.Text = "";
            Of(ed, "sound");
        }, true);
        four("act-sound-gone", ed =>
        {
            On(ed, "ベル");
            See(ed, ed.Inspector.Root.SoundOutput2Box);
        }, true);
        four("act-sound-drop", ed =>
        {
            Of(ed, "sound");
            ed.UpdateLayout();
            HandFiles(ed.Inspector.Root.SoundFileFields, DragDrop.PreviewDragOverEvent, default, Bell);
        }, false);
        four("act-timer", ed =>
        {
            HandFiles(ed.Inspector.Root.SoundFileFields, DragDrop.PreviewDragLeaveEvent, default, Bell);
            Of(ed, "timer");
        }, true);
        four("act-stopwatch", ed => Of(ed, "stopwatch"), false);
        four("act-counter", ed => Of(ed, "counter"), true);
        four("act-dial", ed => Of(ed, "volDial"), true);
        four("act-keydial", ed => On(ed, KeyDialFields.NameOf(KeyDialFields.Sets[0].Action)), true);
        four("act-set", ed => Of(ed, "volSet"), true);
        four("act-output", ed => Of(ed, "output"), true);
        four("act-hold", ed => Of(ed, "micHold"), false);
        four("act-close", ed => Of(ed, "close"), true);
        four("act-close-pick", ed =>
        {
            Of(ed, "close");
            ed.Inspector.Root.ShowCloseApps();
        }, true);
        four("act-random", ed => Of(ed, "random"), true);
        four("act-long", ed =>
        {
            On(ed, "ベル");
            See(ed, ed.Inspector.LongRoot);
        }, false);

        // 赤い文(2 つある時・閉じられないアプリ)と、選ぶ前の出力先
        four("act-bad-sound", ed =>
        {
            Of(ed, "sound");
            ed.Apply(d => d with { Action = new SoundAction { Path = @"\\nas\share\拍手.mp3", Volume = 0 } });
        }, true);
        four("act-bad-close", ed =>
        {
            Of(ed, "close");
            ed.Apply(d => d with { Action = new CloseAction { Exe = "applicationframehost.exe" } });
        }, true);
        four("act-new-output", ed =>
        {
            Await(host.ApplySettingsAsync(host.Settings with { Panel = ActsSamplePanel() })); // 前の大きさの時に置いた物と、書きかけを消す
            ed.Refresh(force: true);
            ed.OpenPage("acts");
            ed.CreateAt(2, 3, ActionCatalog.Get("output"));
        }, true);
        four("act-bad-timer", ed =>
        {
            Of(ed, "timer");
            ed.Apply(d => d with { Action = new TimerAction { Seconds = 0 } });
        }, false);

        // フォルダ: 開くボタン・中のページ・開くボタンの無いフォルダ・普段のページ(フォルダにする)
        four("act-folder", ed => Of(ed, "folder"), true);
        four("act-folder-page", ed => Page(ed, "acts-tools"), true);
        four("act-folder-lost", ed => Page(ed, "acts-lost"), true);
        four("act-page", ed => Page(ed, "acts-game"), true);
    }
}
