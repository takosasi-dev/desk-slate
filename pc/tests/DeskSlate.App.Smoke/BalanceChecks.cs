// 声とゲームの音のつまみの確かめ: AppHost の見回りと片付け(元の音量を返す)・動作の欄・下絵の輪・ミキサーの帯。
// 音の口は自前の偽(DeskAudio: 書いた値が次の読みに出る)。本物の音量・出力先・マイクには触らない。
using System.IO;
using System.Windows;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private const string TalkExe = "discord.exe";

    private static void CheckBalance(DataPaths paths)
    {
        CheckBalanceBack(paths);
        CheckBalanceWatch(paths);
        CheckBalanceFaces();
        CheckBalanceFields(paths);
        CheckBalanceDraft(paths);
        CheckBalanceBar(paths);
        CheckBalanceTyping(paths);
    }

    /// <summary>声のアプリ(discord.exe)のつまみが 1 つある設定。</summary>
    private static Settings Balanced() => new()
    {
        Panel = new Panel
        {
            Pages =
            [
                new PanelPageDef
                {
                    Id = "talk", Name = "通話", Rows = 3, Cols = 3,
                    Buttons = [new PanelButtonDef { Id = "mid", Label = "ゲーム ↔ 声", Action = new AudioAction { Command = "balance", Target = TalkExe } }],
                },
            ],
        },
    };

    private static int LevelIn(DeskAudio audio, string exe) => (int)Math.Round(audio.Read().Sessions.Single(s => s.Exe == exe).Volume * 100);

    /// <summary>画面と同じく、音の口へは UI でないスレッドから。</summary>
    private static bool Lean(AppHost host, int pos)
    {
        var turn = Task.Run(() =>
        {
            host.RefreshMixer();
            return host.Mixer!.Balance(TalkExe, pos);
        });
        return WaitFor(() => turn.IsCompleted) && turn.Result is null;
    }

    /// <summary>前に落ちた時の続き: 端末も画面も無くても、起動したら元の音量を返す。</summary>
    private static void CheckBalanceBack(DataPaths paths)
    {
        var audio = new DeskAudio(Session(TalkExe, 80), Session("game.exe", 12));
        var before = Balanced() with { MixerOwed = [new("dev-a", "game.exe", 0.9f), new("dev-b", "game.exe", 0.4f)] };
        WithDesk(paths, audio, new Fakes(), before, (host, _) =>
        {
            Check(WaitFor(() => LevelIn(audio, "game.exe") == 90) && LevelIn(audio, TalkExe) == 80, $"つまみ: 落ちた後の起動で、元の音量を返す: {LevelIn(audio, "game.exe")}");
            Check(WaitFor(() => host.Settings.MixerOwed is [{ DeviceId: "dev-b" }]), "つまみ: 返した分だけを忘れ、今は無いデバイスの分は残す");

            // 寄せて、つまみで真ん中に戻す。返した行が設定に残っている間に人が下げてから落ちると、次の起動で上げてしまう
            var seen = audio.Reads;
            var turned = (WaitFor(() => audio.Reads > seen) || WaitFor(() => audio.Reads > seen)) && Lean(host, 100) && Lean(host, 50); // 5 秒に 1 回の見回りが来た直後から始める
            var since = Environment.TickCount64;
            Check(turned && WaitFor(() => host.Settings.MixerOwed is [{ DeviceId: "dev-b" }]) && Environment.TickCount64 - since < 3000, $"つまみ: 真ん中に戻したら、返した分は 5 秒に 1 回の見回りを待たずに設定から消える: {turned} {Environment.TickCount64 - since} ミリ秒");

            // 残りの分は、そのデバイスが既定になった時に。寄せていない間の見回りは 5 秒に 1 回
            audio.Change(s => s with { DeviceId = "dev-b", Sessions = [new("s-game-b", "game.exe", false, 0.1f, false, true)] });
            Check((WaitFor(() => LevelIn(audio, "game.exe") == 40) || WaitFor(() => LevelIn(audio, "game.exe") == 40)) && WaitFor(() => host.Settings.MixerOwed is null),
                $"つまみ: 元のデバイスが既定に戻ったら、そこで下げた分も返す: {LevelIn(audio, "game.exe")}");
            var reads = audio.Reads;
            Thread.Sleep(1300);
            Check(audio.Reads == reads, "つまみ: 返し終えたら、見回りは音の口を読まない");
        });
        Check(!audio.WroteOnUi, "つまみ: 返す時、画面のスレッドからは書かない");
    }

    /// <summary>寄せている間に現れたアプリも下げ、アプリを終える時に全部返す。</summary>
    private static void CheckBalanceWatch(DataPaths paths)
    {
        var audio = new DeskAudio(Session(TalkExe, 80), Session("game.exe", 60));
        WithDesk(paths, audio, new Fakes(), Balanced(), (host, _) =>
        {
            Check(Lean(host, 100) && LevelIn(audio, "game.exe") == 0 && LevelIn(audio, TalkExe) == 80 && host.Mixer!.Leaning, $"つまみ: 声だけへ寄せる: {LevelIn(audio, "game.exe")}/{LevelIn(audio, TalkExe)}");
            Check(File.ReadAllText(paths.Settings).Contains("mixerOwed", StringComparison.Ordinal), "つまみ: 寄せている間は、元の音量が設定のファイルにある");
            audio.Change(s => s with { Sessions = [.. s.Sessions, Session("late.exe", 50)] });
            Check(WaitFor(() => LevelIn(audio, "late.exe") == 0), $"つまみ: 寄せている間に鳴り出したアプリも、端末が無くても下がる: {LevelIn(audio, "late.exe")}");
            var reads = audio.Reads;
            Check(WaitFor(() => audio.Reads >= reads + 3), $"つまみ: 寄せている間の見回りは 1 秒ごと(5 秒ごとだと、鳴り出したアプリが 10 秒近く下がらない): {audio.Reads - reads}");

            using (new FileStream(paths.Settings, FileMode.Open, FileAccess.Read, FileShare.Read)) // ほかのアプリが開いていて、置き換えられない
            {
                audio.Change(s => s with { Sessions = [.. s.Sessions, Session("held.exe", 40)] });
                var failed = WaitFor(() => host.SaveFailed);
                reads = audio.Reads;
                Check(failed && WaitFor(() => audio.Reads >= reads + 2) && LevelIn(audio, "held.exe") == 40, $"つまみ: 設定のファイルに書けない間は、鳴り出したアプリを下げない(落ちた時に返せない): {failed} {LevelIn(audio, "held.exe")}");
            }

            Check(WaitFor(() => LevelIn(audio, "held.exe") == 0) || WaitFor(() => LevelIn(audio, "held.exe") == 0), $"つまみ: 書けるようになったら下げる: {LevelIn(audio, "held.exe")}"); // 書き直しは 5 秒ごと
        });
        Check(LevelIn(audio, "game.exe") == 60 && LevelIn(audio, "late.exe") == 50 && LevelIn(audio, "held.exe") == 40 && LevelIn(audio, TalkExe) == 80, $"つまみ: アプリを終える時に、元の音量へ戻す: {LevelIn(audio, "game.exe")}/{LevelIn(audio, "late.exe")}");
        Check(!File.ReadAllText(paths.Settings).Contains("mixerOwed", StringComparison.Ordinal) && !audio.WroteOnUi, "つまみ: 終えた後の設定に、返す分は残らない(画面のスレッドからは書かない)");
    }

    /// <summary>下絵: 真ん中のある輪(真ん中から動かした側へ点く)と、値の見本。点く見た目は無い。</summary>
    private static void CheckBalanceFaces()
    {
        static KeyLook Look(string command, bool lit = false, string? live = null) =>
            KeyLook.Of(new PanelButtonDef { Label = "x", Live = live, Action = new AudioAction { Command = command, Target = TalkExe } }, lit, _ => null);
        static string Ring(double share, bool mid = true) => string.Concat(Enumerable.Range(0, 25).Select(i => KeyFace.TickLit(mid, share, i, 25) ? '#' : '.'));

        Check(Look("balance", lit: true, live: "mute:master") is { Dial: true, Mid: true, Turn: false, Value: "0", Lit: false, Long: false, Hold: false } && Look("dial", lit: true) is { Mid: false, Value: "50%", Lit: true }, "真ん中のあるつまみ: 見本は 0(真ん中)で、点く見た目は無い");
        Check(Ring(0.5) == "............#............" && Ring(1) == "............#############" && Ring(0) == "#############............" && Ring(0.75) == "............#######......" && Ring(0.25) == "......#######............",
            $"真ん中のあるつまみの輪: 真ん中から、動かした側へ点く: {Ring(0.5)} {Ring(0.75)} {Ring(0.25)}");
        Check(Ring(0.5, mid: false) == "#############............" && Ring(0, mid: false) == "........................." && Ring(1, mid: false) == "#########################", "ふつうのつまみの輪は、今までどおり左から");

        foreach (var command in new[] { "balance", "dial" })
        {
            KeyFace Named(string label) => Arranged(new KeyFace { Look = Look(command) with { Label = label }, Cell = new Size(171, 149) }, 171, 149);
            var (few, many) = (Named("声").Inside, Named("友だちの声とゲームの音の大きさ").Inside);
            Check(many.Width > few.Width * 1.2 && many.Left >= 0 && many.Right <= 171, $"つまみ({command})の長いラベルの幅も「描いた所」に入る(右下の種類の印を重ねない): {few} {many}");
        }

        // 輪の入る升と、入らない低い升(下の縁の線)。符号の付いた値で落ちない
        foreach (var value in new[] { "-100", "-50", "0", "+50", "+100" })
        {
            foreach (var cell in new[] { new Size(204, 149), new Size(140, 64) })
            {
                var face = Arranged(new KeyFace { Look = Look("balance") with { Value = value }, Cell = cell }, cell.Width, cell.Height);
                Check(face.Drawn == 1 && face.Inside is { IsEmpty: false, Top: >= 0 } at && at.Bottom <= cell.Height, $"真ん中のあるつまみ({value}・{cell}): 鍵の中に収まる: {face.Inside}");
            }
        }
    }

    /// <summary>動作の欄: 置いた時のラベルと声のアプリの見当・選べる物・ほかの動作と替えた時。</summary>
    private static void CheckBalanceFields(DataPaths paths)
    {
        var audio = new DeskAudio(Session("chrome.exe", 30), Session(TalkExe, 85));
        WithDesk(paths, audio, new Fakes(), new Settings { Panel = HandPanel() }, (host, main) =>
        {
            var view = main.View;
            view.ShowSection(MainView.PanelSection);
            Layout(view);
            var (ed, label) = (view.PanelPage, Strings.Get("ActLabel_balance"));
            var f = ed.Inspector.Root;
            PanelButtonDef B() => Saved(host, ed.SelectedId)!;
            AudioAction A() => (AudioAction)B().Action;
            void Turn(string key) => ed.ChangeAction(ActionCatalog.Get(key), inner: false);

            Check(ActNew(view, ed, "balance") == ed.LabelBox && A() is { Command: "balance", Target: TalkExe } && B() is { Color: "teal", Icon: "headphones", Live: null } && B().Label == label && label == "ゲーム ↔ 声" && !Shown(ed.DraftNote),
                $"声とゲームのつまみ: Discord が鳴っていれば、置いた時から声のアプリに入る: {B()}");
            Check(Shown(f.AudioTargetPanel) && !Shown(f.AudioCommandPanel) && !Shown(f.AudioLevelPanel) && !Shown(f.AudioExeBox) && !Shown(f.AudioError) && Tags(f.AudioTargetBox).SequenceEqual(["chrome.exe", TalkExe, "*"])
                && f.AudioTargetCaption.Text == Strings.Get("Field_Voice") && NameOf(f.AudioTargetBox) == f.AudioTargetCaption.Text && f.AudioNote.Text == Strings.Get("Audio_BalanceNote") && f.KindText.Text == Strings.Get("Act_balance"),
                $"声とゲームのつまみ: 選ぶのは声のアプリだけ(全体とマイクは無い): {string.Join(' ', Tags(f.AudioTargetBox))}");
            Pick(f.AudioTargetBox, "chrome.exe");
            ActReopen(ed);
            Check(A() is { Command: "balance", Target: "chrome.exe" } && TagOf(f.AudioTargetBox) == "chrome.exe" && B().Label == label, "声のアプリを替えても、つまみのまま(ラベルも)");
            Pick(f.AudioTargetBox, "*");
            Commit(f.AudioExeBox, "Talk");
            ActReopen(ed);
            Check(A() is { Command: "balance", Target: "talk.exe" } && TagOf(f.AudioTargetBox) == "*" && Shown(f.AudioExeBox) && f.AudioExeBox.Text == "talk.exe", "一覧に無い声のアプリは、exe の名前を打つ。開き直しても同じ");

            Turn("volDial");
            Check(A() is { Command: "dial", Target: "talk.exe" } && B().Label == Strings.Get("Act_volDial") && f.AudioTargetCaption.Text == Strings.Get("Field_AudioTarget") && Tags(f.AudioTargetBox).Contains("master"), $"音量のつまみに替えると、名前と欄が替わり、対象は残る: {B().Label}");
            Turn("balance");
            Check(A() is { Command: "balance", Target: "talk.exe" } && B().Label == label, $"戻しても、対象は残る: {B().Label}");
            ActNew(view, ed, "volDial", col: 1);
            Turn("balance");
            Check(A() is { Command: "balance", Target: TalkExe }, "全体のつまみから替えた時も、Discord が入る");
            Commit(ed.LabelBox, "自分の名前");
            Turn("mute");
            Check(A() is { Command: "toggleMute", Target: TalkExe } && B().Label == "自分の名前", "手で直したラベルは、替えても変えない");

            Check(new[] { "ばらんす", "DISCORD", "つうわ つまみ", "声" }.All(w => ActionCatalog.Search(ActionCatalog.All, w).Any(i => i.Key == "balance")) && !ActionCatalog.Long.Concat(ActionCatalog.Inner).Any(i => i.Key == "balance"),
                "一覧: 言い換えでも見つかり、長く押した時・トグル・マルチの中には出ない");
        });
    }

    /// <summary>Discord が居ない時: 声のアプリを選ぶまでは書きかけで、選ぶ所へ。</summary>
    private static void CheckBalanceDraft(DataPaths paths)
    {
        WithDesk(paths, new DeskAudio(Session("chrome.exe", 30)), new Fakes(), new Settings { Panel = HandPanel() }, (host, main) =>
        {
            var view = main.View;
            view.ShowSection(MainView.PanelSection);
            Layout(view);
            var ed = view.PanelPage;
            var f = ed.Inspector.Root;
            Check(ActNew(view, ed, "balance") == f.AudioTargetBox && f.AudioTargetBox.SelectedItem is null && !Shown(f.AudioExeBox) && Shown(f.AudioError) && f.AudioError.Text == Strings.Get("Err_audio_voice") && Shown(ed.DraftNote) && Saved(host, ed.SelectedId)!.Action is not AudioAction,
                $"声とゲームのつまみ: 声のアプリを選ぶまでは書きかけで、選ぶ所へ: {f.AudioError.Text}");
            Pick(f.AudioTargetBox, "*");
            Check(Shown(f.AudioExeBox) && f.AudioExeBox.Text.Length == 0 && f.FirstNeed() == f.AudioExeBox, "「exe 名を入れる」なら、その欄へ");
            Pick(f.AudioTargetBox, "chrome.exe");
            Check(Saved(host, ed.SelectedId)!.Action is AudioAction { Command: "balance", Target: "chrome.exe" } && !Shown(ed.DraftNote) && !Shown(f.AudioError), "選ぶと保存される");
        });
    }

    /// <summary>PC のミキサーの帯: 寄せている間だけ出て、押すと元の音量に戻る。つまみを引いている間は出し入れしない。</summary>
    private static void CheckBalanceBar(DataPaths paths)
    {
        var audio = new DeskAudio(Session("chrome.exe", 30), Session(TalkExe, 85));
        WithDesk(paths, audio, new Fakes(), Balanced(), (host, main) =>
        {
            var mv = main.View.MixerPage;
            Layout(Stage(main)); // 窓の中だと「窓が前に無い」になり、フォーカスを動かさない
            Check(Lean(host, 50), "真ん中のつまみ");
            mv.Refresh();
            Check(!Shown(mv.LeanBar) && Shown(mv.Master), "ミキサー: 寄せていない間、帯は無い");
            Check(Lean(host, 100), "声だけへ");
            mv.Refresh();
            Check(Shown(mv.LeanBar) && LevelIn(audio, "chrome.exe") == 0, "ミキサー: 寄せている間だけ、帯が出る");

            var fader = mv.Strips.First().Fader;
            fader.Grab(fader.CenterOf(fader.Value));
            Check(Lean(host, 50), "真ん中へ");
            mv.Refresh();
            Check(Shown(mv.LeanBar), "ミキサー: つまみを引いている間は、帯を出し入れしない(卓がずれて、音量が跳ぶ)");
            fader.LetGo();
            mv.Refresh();
            Check(!Shown(mv.LeanBar), "ミキサー: 離した後の読み直しで消える");

            Check(Lean(host, 0) && LevelIn(audio, TalkExe) == 0, "ほかの音だけへ");
            mv.Refresh();
            Layout(main.View);
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(mv), mv.LeanCenter);
            Click(mv.LeanCenter);
            Check(WaitFor(() => !Shown(mv.LeanBar)) && !host.Mixer!.Leaning && LevelIn(audio, TalkExe) == 85 && LevelIn(audio, "chrome.exe") == 30, $"ミキサー: 「真ん中に戻す」で、元の音量に戻り、帯が消える: {LevelIn(audio, TalkExe)}/{LevelIn(audio, "chrome.exe")}");
            Check(FocusedIn(mv) == mv.Master.FirstStop && !audio.WroteOnUi, $"ミキサー: 押したボタンが消えても、フォーカスは卓に残る(画面のスレッドからは書かない): {FocusedIn(mv)}");
        });
    }

    /// <summary>元の音量を設定に書いた時に、PC の画面の打ちかけを消さない。</summary>
    private static void CheckBalanceTyping(DataPaths paths)
    {
        var audio = new DeskAudio(Session("chrome.exe", 30), Session(TalkExe, 85));
        WithDesk(paths, audio, new Fakes(), Balanced(), (host, main) =>
        {
            var view = main.View;
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            host.Changed += () => ui.BeginInvoke(view.Refresh); // App.OnStartup と同じつなぎ方
            view.ShowSection(MainView.PanelSection);
            Layout(view);
            var ed = view.PanelPage;
            ed.OpenPage("talk");
            ed.SelectButton("mid");
            Layout(view);
            FocusOn(ed.LabelBox);
            ed.LabelBox.Text = "打ちかけ";
            Check(Lean(host, 100) && host.Settings.MixerOwed is not null, "寄せて、元の音量を設定に書いた");
            Pump();
            Check(ed.LabelBox.Text == "打ちかけ" && ed.SelectedId == "mid", $"設定に書いても、打ちかけのラベルは残る: {ed.LabelBox.Text}");
            Check(Lean(host, 50) && WaitFor(() => host.Settings.MixerOwed is null), "戻して、設定からも消えた");
            Pump();
            Check(ed.LabelBox.Text == "打ちかけ" && ed.SelectedId == "mid", $"消した時も残る: {ed.LabelBox.Text}");
        });
    }
}
