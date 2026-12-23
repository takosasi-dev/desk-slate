// Phase 2 の画面の写真(--shots): P3 パネルの編集(空・ボタンの入ったページ・キーの登録・スクリプトの承認の確かめ・誤りの文・はみ出し)と P8 安全、帯(非常停止・前面のアプリ)。
// 見本のパネルは偽の口の上で作る(スクリプトのファイルは一時フォルダ。試すのは偽の起動器だけ)。
using System.IO;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static PanelButtonDef B(int row, int col, string label, string color, string? icon, ButtonAction action) =>
        new() { Id = Guid.NewGuid().ToString(), Row = row, Col = col, Label = label, Color = color, Icon = icon, Action = action };

    /// <summary>画面設計書 §3.3 の絵に合わせた見本(作業・ゲームの 2 ページ、code.exe → 作業)。</summary>
    private static Panel SamplePanel(string dir)
    {
        var build = Path.Combine(dir, "build.ps1");
        var deploy = Path.Combine(dir, "deploy.ps1");
        File.WriteAllText(build, "Write-Output 'build ok'\nexit 0\n");
        File.WriteAllText(deploy, "exit 0\n");
        var approved = ScriptApproval.Approve(new ScriptAction { Path = build }, ScriptApproval.Inspect(build)!, new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.FromHours(9)));
        var work = new PanelPageDef
        {
            Id = "page-work", Name = "作業", Rows = 3, Cols = 5,
            Buttons =
            [
                B(0, 0, "作業モード", "blue", "code", new OpenAction { Kind = "app", Target = @"C:\Tools\code.exe" }),
                B(0, 1, "ビルド", "teal", "terminal", approved),
                B(0, 2, "デプロイ", "yellow", "power", new ScriptAction { Path = deploy }),
                B(0, 4, "資料", "gray", "folder", new OpenAction { Kind = "folder", Target = @"D:\docs" }),
                B(1, 0, "QuickGate", "purple", "web", new OpenAction { Kind = "url", Target = "https://example.com/" }),
                B(1, 1, "タブを戻す", "orange", "keyboard", new KeysAction { Steps = [new KeyStep { Mods = ["ctrl", "shift"], Key = "T" }] }),
                B(1, 2, "マイク", "red", "mic", new KeysAction { Steps = [new KeyStep { Mods = ["ctrl", "shift"], Key = "M" }, new KeyStep { Mods = [], Key = "F9" }] }),
                B(2, 0, "再生/停止", "green", "play", new MediaAction { Command = "playPause" }),
                B(2, 1, "次の曲", "green", "next", new MediaAction { Command = "next" }),
                B(2, 2, "ミュート", "red", "mute", new MediaAction { Command = "mute" }),
            ],
        };
        var game = new PanelPageDef { Id = "page-game", Name = "ゲーム", Rows = 2, Cols = 4, Buttons = [B(0, 0, "録画", "red", "camera", new MediaAction())] };
        return new Panel { Pages = [work, game], PageRules = [new PageRule { Exe = "code.exe", PageId = "page-work" }, new PageRule { Exe = "game.exe", PageId = "page-game" }] };
    }

    private static void PanelShots(AppHost host, Fakes fakes, string lang, string outDir, string dir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var ed = view.PanelPage;
        var sv = view.SafetyPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");

        // ページが無いとき
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel(), AllowKeyActions = false, AllowScriptActions = true, BlockedApps = [], UsbEnabled = false }));
        WaitFor(() => !host.AdbMissing); // adb の案内を帯から消す(Phase 2 の帯を写すため)
        view.Refresh();
        view.ShowSection(MainView.PanelSection);
        Shot(stage, W, 800, P("p3-empty"));

        Await(host.ApplySettingsAsync(host.Settings with { Panel = SamplePanel(dir), BlockedApps = ["game.exe", "valorant.exe"] }));
        view.Refresh();
        ed.Refresh(force: true);

        // ボタンの入ったページ: 承認済みのスクリプトを選ぶ
        var buttons = host.Settings.Panel.Pages[0].Buttons;
        string Id(string label) => buttons.Single(b => b.Label == label).Id;
        ed.SelectButton(Id("ビルド"));
        Await(ed.TrySelectedAsync());
        Shot(stage, W, 800, P("p3-panel"));
        Shot(stage, W, null, P("p3-panel-full"));
        Shot(stage, NarrowW, null, P("p3-panel-narrow-full"));

        // 決まり: 窓を持つアプリから選ぶ(偽の一覧)
        ed.ShowRuleApps();
        Shot(stage, W, null, P("p3-rule-apps-full"));
        Shot(stage, NarrowW, null, P("p3-rule-apps-narrow-full"));
        Part(ed.RuleAppsPanel, P("part-p3-rule-apps"));
        ed.PickRuleApp("discord.exe");
        ed.RuleExeBox.Text = "";

        // キーの登録: 2 ステップの動作、待っている間の欄
        ed.SelectButton(Id("マイク"));
        ed.CaptureButton.IsChecked = true;
        Part(ed.EditorBody, P("part-p3-keys-armed"));
        ed.CaptureButton.IsChecked = false;
        ed.AddStep(new KeyStep { Mods = ["ctrl", "alt"], Key = "Delete" });
        Part(ed.EditorBody, P("part-p3-keys-forbidden"));
        Shot(stage, W, 800, P("p3-keys"));

        // 開くの誤り(URL)
        ed.SelectButton(Id("QuickGate"));
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "ftp://example.com/" } });
        Part(ed.EditorBody, P("part-p3-open-error"));
        ed.SelectButton(Id("再生/停止"));
        ed.SelectButton(Id("QuickGate"));
        Shot(stage, W, 800, P("p3-draft")); // 書きかけの札と、盤のマスの印
        Click(ed.DraftDiscard);

        // 承認の要るスクリプトと承認の確かめ
        ed.SelectButton(Id("デプロイ"));
        Part(ed.EditorBody, P("part-p3-script-unapproved"));
        ed.AskApprove();
        Shot(stage, W, 800, P("p3-approve"));
        view.CloseOverlay();

        // はみ出し
        ed.SetSize(host.Settings.Panel.Pages[0], 2, 4);
        Shot(stage, W, 800, P("p3-overflow"));
        ed.Refresh(force: true);

        // いちばん大きい盤(6 行 8 列)を広い窓と最小の窓で
        ed.OpenPage(host.Settings.Panel.Pages[1].Id);
        ed.SetSize(host.Settings.Panel.Pages[1], 6, 8);
        Shot(stage, W, null, P("p3-8cols-full"));
        Shot(stage, NarrowW, null, P("p3-8cols-narrow-full"));
        ed.OpenPage(host.Settings.Panel.Pages[0].Id);

        // 帯: 承認の要るスクリプト(状態の画面)
        view.ShowSection(MainView.StatusSection);
        view.Refresh();
        Shot(stage, W, 800, P("main-unapproved-banner"));

        // P8 安全: 記録 2 行(承認済みは OK、未承認は承認が要ります)、今動いているアプリ
        ed.SelectButton(Id("デプロイ"));
        Await(ed.TrySelectedAsync());
        view.ShowSection(MainView.SafetySection);
        sv.Refresh();
        sv.ShowRunning();
        Shot(stage, W, 800, P("p8-safety"));
        Shot(stage, W, null, P("p8-safety-full"));
        sv.SetAllow("keys", on: true);
        Shot(stage, W, 800, P("p8-allow-confirm"));
        view.CloseOverlay();

        // 帯: 入力を送らないアプリが前面(承認の帯を消すために承認してから)、非常停止
        Await(host.ApplySettingsAsync(host.Settings with { Panel = host.Settings.Panel.WithoutApprovals() with { Pages = [host.Settings.Panel.Pages[1]] } }));
        fakes.Foreground.Set("game.exe");
        view.Refresh();
        Shot(stage, W, 800, P("p8-blocked-banner"));
        fakes.Foreground.Set("notepad.exe");
        Await(host.SetPanicAsync(true));
        view.Refresh();
        Shot(stage, W, 800, P("p8-panic"));
        view.ShowSection(MainView.StatusSection);
        Shot(stage, W, 800, P("main-panic-banner"));
        Await(host.SetPanicAsync(false));

        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
