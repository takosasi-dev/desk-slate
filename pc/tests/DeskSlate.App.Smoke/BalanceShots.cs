// 声とゲームの音のつまみの写真(--shots <フォルダ> balance で、これだけ): 鍵の輪(位置と升の大きさごと)・動作の欄と一覧・ミキサーの帯。
// 音の口は自前の偽(DeskAudio)で、本物の音量には触らない。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void BalanceShots(string lang, string outDir)
    {
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        var item = ActionCatalog.Get("balance");
        PanelButtonDef Knob(int row, int col, string? label = null, string color = "teal", string? icon = "headphones", string voice = TalkExe) =>
            B(row, col, label ?? item.Label, color, icon, new AudioAction { Command = "balance", Target = voice });

        // 鍵だけ: 縦に位置(-100・-50・0・+50・+100)、横に升の大きさ(3 行 5 列・2 行 3 列・5 行 6 列・6 行 5 列の低い升)とラベル(ふつう・長い・無し)。右端は、比べるためのふつうの音量のつまみ
        var sheet = new StackPanel { Margin = new Thickness(12) };
        var longName = lang == "ja" ? "友だちの声とゲームの音の大きさを変える物" : "Friend voice vs game";
        foreach (var value in new[] { "-100", "-50", "0", "+50", "+100" })
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(PanelButtonDef b, double width, double height, string? shown = null)
            {
                var look = KeyLook.Of(b, lit: false, _ => null) with { Value = shown ?? value };
                line.Children.Add(new KeyFace { Look = look, Cell = new Size(width, height), Width = width, Height = height, Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Top });
            }

            Add(Knob(0, 0), 171, 149);
            Add(Knob(0, 0, longName, "purple", "mic"), 171, 149);
            Add(Knob(0, 0, "", "blue", null), 171, 149);
            Add(Knob(0, 0, color: "green"), 297, 230);
            Add(Knob(0, 0, color: "orange", icon: "game"), 143, 85);
            Add(Knob(0, 0), 171, 68);
            Add(Knob(0, 0, "", "red", null), 143, 68);
            Add(B(0, 0, Strings.Get("Act_volDial"), "teal", "volumeUp", new AudioAction { Command = "dial" }), 171, 149, "50%");
            sheet.Children.Add(line);
        }

        Shot(Backed(sheet), 1560, null, P("balance-faces"));

        // 動作の欄と一覧: 声のアプリが決まっている物・一覧に無い exe・まだ選んでいない物
        foreach (var talking in new[] { true, false })
        {
            AudioSessionInfo[] sounds = [Session("chrome.exe", 60), Session("a-very-long-application-name.exe", 45), .. talking ? [Session(TalkExe, 85)] : Array.Empty<AudioSessionInfo>()];
            var panel = new Panel
            {
                Pages =
                [
                    new PanelPageDef
                    {
                        Id = "talk", Name = lang == "ja" ? "通話" : "Calls", Rows = 3, Cols = 4,
                        Buttons = [Knob(0, 0), Knob(0, 1, longName, "purple", "mic", "a-very-long-voice-chat-client.exe"), B(0, 2, Strings.Get("Act_volDial"), "teal", "volumeUp", new AudioAction { Command = "dial" })],
                    },
                ],
            };
            WithDesk(DataPaths.Resolve(), new DeskAudio(sounds), new Fakes(), new Settings { Language = lang, UsbEnabled = false, Panel = panel }, (host, main) =>
            {
                var view = main.View;
                var ed = view.PanelPage;
                view.ShowSection(MainView.PanelSection);
                var stage = Stage(main);
                void Both(string name, Action set)
                {
                    foreach (var (width, height) in new[] { (1040, 800), (720, 460) })
                    {
                        Shot(stage, width, height, P($"{name}-{width}"));
                        set();
                        Pump();
                        Shot(stage, width, height, P($"{name}-{width}"));
                    }
                }

                void On(int col)
                {
                    ed.OpenPage("talk");
                    ed.SelectButton(host.Settings.Panel.Pages[0].Buttons.Single(b => b.Col == col).Id);
                }

                if (talking)
                {
                    Both("balance-field", () => On(0));
                    Both("balance-field-exe", () =>
                    {
                        On(1);
                        See(ed, ed.Inspector.Root.AudioNote);
                    });
                    Both("balance-list", () =>
                    {
                        ed.PickCell(1, 0);
                        ed.Gallery.FilterBox.Text = lang == "ja" ? "つまみ" : "knob";
                    });
                }
                else
                {
                    ed.OpenPage("talk");
                    ed.CreateAt(1, 0, item);
                    Both("balance-draft", () => See(ed, ed.Inspector.Root.AudioNote));
                }
            });
        }

        // ミキサーの帯
        var audio = new DeskAudio(Session("chrome.exe", 60), Session(TalkExe, 85), Session("game.exe", 45), SystemSounds(40));
        WithDesk(DataPaths.Resolve(), audio, new Fakes(), Balanced() with { Language = lang }, (host, main) =>
        {
            var stage = Stage(main);
            Check(Lean(host, 80), "写真: 声へ寄せた");
            main.View.MixerPage.Refresh();
            foreach (var (width, height) in new[] { (1040, 800), (720, 460) })
            {
                Shot(stage, width, height, P($"balance-mixer-{width}"));
            }
        });
    }
}
