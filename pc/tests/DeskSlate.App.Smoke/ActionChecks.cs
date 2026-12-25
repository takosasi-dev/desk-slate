// 動作の種類の追加の確かめと写真: P3 の 7 種類(文字・トグル・マルチ・ページ・音量とマイク・DeskSlate・電源)の欄とボタンに値を出す欄、P8 の電源のスイッチ、AppHost の Extras。
// 新しい種類は「試す」を走らせない(合流の後は本当に動く側へ流れる)。電源とマイクは偽の口で、呼ばれた数が 0 のままであることも見る。
// 保存の確かめは、合流の前(判定の逃げ)と後(Core の PanelRules)で同じ結果になる所だけにした。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static readonly string[] NewErrorCodes =
    [
        "text_too_long", "text_empty", "toggle_nested", "multi_too_many", "multi_empty", "multi_nested", "multi_delay", "page_missing",
        "audio_target", "audio_command", "audio_step", "app_command", "app_tab", "power_command", "live_source",
        // 2026-12-24
        "sound_command", "sound_path", "sound_type", "sound_mode", "sound_volume", "timer_kind", "timer_length", "timer_step", "timer_nested", "hold_nested",
        "long_timer", "long_dial", "dial_empty", "dial_nested", "audio_device", "audio_level", "close_exe", "close_store",
    ];

    /// <summary>電源の偽: 呼ばれた数を数えるだけ(本当にロック・スリープしない)。</summary>
    private sealed class FakePower : IPowerControl
    {
        public int Calls { get; private set; }

        public bool Lock()
        {
            Calls++;
            return true;
        }

        public bool Sleep()
        {
            Calls++;
            return true;
        }
    }

    /// <summary>マイクの偽: 書かれた数を数えるだけ(本物のマイクに触らない)。</summary>
    private sealed class FakeMic : IMicrophone
    {
        public bool? Muted { get; private set; } = false;

        public int Sets { get; private set; }

        public bool SetMuted(bool muted)
        {
            Sets++;
            Muted = muted;
            return true;
        }
    }

    private static string? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private static void Pick(ComboBox box, string tag) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == tag);

    private static void Pick(IconPicker icons, string key) => icons.Pick(icons.Choices.Single(c => c.Key == key && c.CanUse).Key);

    private static List<string> Tags(ComboBox box) => [.. box.Items.OfType<ComboBoxItem>().Select(i => (string)i.Tag)];

    private static void Commit(TextBox box, string text)
    {
        box.Text = text;
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
    }

    /// <summary>P3 の新しい 7 種類・ボタンに値を出す・P8 の電源・AppHost の口。終わったら設定を戻す。</summary>
    private static void CheckActions(AppHost host, MainView view, Fakes fakes, string dir)
    {
        var keep = host.Settings;
        var ed = view.PanelPage;
        view.ShowSection(MainView.PanelSection);
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = new Panel { Pages = [new PanelPageDef { Id = "act-a", Name = "作業" }, new PanelPageDef { Id = "act-b", Name = "配信" }] },
            AllowKeyActions = false, AllowPowerActions = false, Monitors = [SshMonitor, BotMonitor],
        }));
        ed.Refresh(force: true);
        Check(ed.PageId == "act-a", "見本のページを開く");

        // 文言と記号
        foreach (var lang in new[] { "ja", "en" })
        {
            Strings.UseLanguage(lang);
            Check(NewErrorCodes.All(c => PanelEditor.ErrorText(c) != Strings.Get("Err_Generic")), $"[{lang}] 誤りの符号のどれにも文がある: {string.Join(' ', NewErrorCodes.Where(c => PanelEditor.ErrorText(c) == Strings.Get("Err_Generic")))}");
            Check(new[] { "text", "toggle", "multi", "page", "audio", "app", "power", "sound", "timer", "close", "keyDial", "obs" }.All(k => Strings.TryGet("Kind_" + k) is not null), $"[{lang}] 後から足した種類 12 個の名前");
            Check(PanelLimits.Icons.SequenceEqual(Glyphs.Symbols.Value.Keys) && PanelLimits.Icons.All(i => Strings.TryGet("Icon_" + i) is not null && Glyphs.SymbolOf(i) is { IsFrozen: true, Bounds.IsEmpty: false }), $"[{lang}] 記号 57 個の名前と、端末から書き出した絵");
        }

        Strings.UseLanguage("ja");
        string[] kinds = ["open", "keys", "media", "script", "text", "toggle", "multi", "page", "audio", "app", "power", "sound", "timer", "close", "keyDial", "obs"];
        var rows = ed.Gallery.Rows.ToList();
        var folder = new Panel { Pages = [new PanelPageDef { Id = "act-a", Folder = true }] }; // 「フォルダ」だけは、行き先のページで「ページへ移る」と見分ける
        Check(rows.Count == 44 && rows.Select(r => r.Item.Kind).ToHashSet().SetEquals(kinds) && rows.All(r => PanelEditor.KindName(r.Item.Make("act-a")) == r.Item.Kind
            && ActionCatalog.Of(r.Item.Make("act-a"), r.Item.Key == "folder" ? folder : null) == r.Item), $"動作の一覧に 16 種類の全部がある({rows.Count} 行)");

        // 文字を打つ: 複数行・\r を捨てる・1000 文字まで・キーの動作に従う
        ed.CreateAt(0, 0);
        ed.Inspector.SideFields.OpenGallery();
        var inner = ed.Inspector.SideFields.Gallery.Rows.Select(r => r.Item).ToList();
        ed.Inspector.SideFields.CloseGallery();
        Check(inner.Select(i => i.Kind).ToHashSet().SetEquals(kinds.Except(["toggle", "multi", "timer", "keyDial"])) && inner.All(i => PanelRules.CheckAction(new ToggleAction { A = i.Make("act-a") }) is not { } code || !code.EndsWith("_nested", StringComparison.Ordinal)),
            "中に入れる種類にトグル・マルチ・タイマーと「押している間だけ」が無い(Core が中に入れない物は 1 つも出さない)");
        var textId = ed.SelectedId;
        ed.SetKind("text");
        Check(ed.TextFields.Visibility == Visibility.Visible && ed.KindOffNote.Visibility == Visibility.Visible && ed.OpenFields.Visibility != Visibility.Visible,
            "文字の欄が出て、キーの動作がオフなら『安全』の文");
        ed.SetTypedText("こんにちは\r\nworld\tX");
        Check(Saved(host, textId)!.Action is TextAction { Text: "こんにちは\nworld\tX" } && ed.TextCount.Text == "13/1000", $"改行は \\n で保存し、数える: {ed.TextCount.Text}");
        ed.SetTypedText(new string('a', 1001));
        Check(ed.TextError.Text == Strings.Get("Err_text_too_long") && Saved(host, textId)!.Action is TextAction { Text.Length: 13 }, "1001 文字は保存せずに文");
        Commit(ed.TypeBox, new string('b', 1001));
        Check(ed.TypeBox.Text.Length == 1001 && ed.TextCount.Text == "1001/1000" && ed.TextError.Text == Strings.Get("Err_text_too_long") && Saved(host, textId)!.Action is TextAction { Text.Length: 13 }, "長すぎる文は欄に残る(数も打った物。保存はしない)");
        Commit(ed.TypeBox, "abc\r\n");
        Check(Saved(host, textId)!.Action is TextAction { Text: "abc\n" }, "欄を離れると保存する");
        Await(host.ApplySettingsAsync(host.Settings with { AllowKeyActions = true }));
        ed.Refresh();
        Check(ed.KindOffNote.Visibility != Visibility.Visible, "キーの動作をオンにすると『安全』の文が消える");
        Check(ed.CellGrid.Items.Cast<PanelCell>().First().KindGlyph == Glyphs.Text, "盤のマスの隅に文字の印");

        // トグル: A と B、B の側の見た目、中にトグルとマルチを入れない
        ed.CreateAt(0, 1);
        var toggleId = ed.SelectedId;
        ed.SetKind("toggle");
        Check(Saved(host, toggleId)!.Action is ToggleAction && ed.ToggleFields.Visibility == Visibility.Visible && ed.Fields == ed.Inspector.SideFields && ed.Fields.Visibility == Visibility.Visible
            && ed.SideA.IsChecked == true && ed.LooksBFields.Visibility != Visibility.Visible && ed.SubKindCaption.Text == Strings.Format("Field_SideAction", "A")
            && ed.ToggleNextText.Text == Strings.Format("Toggle_Next", "A"), $"トグルは A から直す: {ed.SubKindCaption.Text}");
        ed.SetSubKind("toggle");
        Check(Saved(host, toggleId)!.Action is ToggleAction { A: MediaAction }, "A にトグルは入れない");
        ed.SelectPart(1);
        ed.SetSubKind("power");
        Check(Saved(host, toggleId)!.Action is ToggleAction { A: MediaAction, B: PowerAction { Command: "lock" } } && ed.PowerFields.Visibility == Visibility.Visible
            && ed.KindOffNote.Visibility == Visibility.Visible && ed.LooksBFields.Visibility == Visibility.Visible, "B を電源にすると電源の欄、電源の動作がオフなら『安全』の文");
        Commit(ed.LabelBBox, "ミュート中");
        ed.ColorBList.Children.OfType<RadioButton>().First(r => (string)r.Tag == "red").IsChecked = true;
        Pick(ed.IconBPick, "micOff");
        Check(Saved(host, toggleId)!.Action is ToggleAction { LabelB: "ミュート中", ColorB: "red", IconB: "micOff" }, "B の側のラベル・色・記号を保存する");
        ed.ColorBList.Children.OfType<RadioButton>().First(r => (string)r.Tag == "").IsChecked = true;
        Check(Saved(host, toggleId)!.Action is ToggleAction { ColorB: null }, "B の色を「A と同じ」に戻す");
        Commit(ed.LabelBBox, new string('x', 21));
        Check(ed.ToggleError.Text == Strings.Get("Err_label_too_long") && ed.LabelBBox.Text.Length == 21 && Saved(host, toggleId)!.Action is ToggleAction { LabelB: "ミュート中" },
            "B のラベルも 20 文字まで(欄に残して文)");
        Commit(ed.LabelBBox, "ミュート中");
        Check(ed.ToggleError.Visibility != Visibility.Visible && ed.DraftNote.Visibility != Visibility.Visible && ed.Draft?.Action is ToggleAction { LabelB: "ミュート中" }, "短くすると文が消えて、書きかけでなくなる");
        // On は Core が押下の成功で変える。外で変わった On を、画面の編集が古い値で書き戻さない
        var savedToggle = Saved(host, toggleId)!;
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = host.Settings.Panel with
            {
                Pages = [.. host.Settings.Panel.Pages.Select(p => p with { Buttons = [.. p.Buttons.Select(b => b.Id == toggleId ? b with { Action = ((ToggleAction)b.Action) with { On = true } } : b)] })],
            },
        }));
        ed.Refresh();
        Check(ed.ToggleNextText.Text == Strings.Format("Toggle_Next", "B"), $"外で On になると札が B: {ed.ToggleNextText.Text}");
        Commit(ed.LabelBox, "マイク2");
        Check(Saved(host, toggleId) is { Label: "マイク2", Action: ToggleAction { On: true } } && savedToggle.Action is ToggleAction { On: false }, "ラベルを直しても On は真のまま");
        ed.SelectPart(1);
        ed.ColorBList.Children.OfType<RadioButton>().First(r => (string)r.Tag == "blue").IsChecked = true;
        Check(Saved(host, toggleId)!.Action is ToggleAction { On: true, ColorB: "blue" }, "B の色を直しても On は真のまま");

        // マルチ: 8 つまで・選んだステップを下の欄で直す・待ち・上下・最後の 1 つは消せない
        ed.CreateAt(0, 2);
        var multiId = ed.SelectedId;
        ed.SetKind("multi");
        Check(Saved(host, multiId)!.Action is MultiAction { Steps.Count: 1 } && ed.MultiRows.Count == 1 && !ed.StepRemoveButton.IsEnabled, "マルチは 1 ステップから(最後の 1 つは消せない)");
        for (var i = 0; i < 8; i++)
        {
            ed.AddMultiStep();
        }

        Check(Saved(host, multiId)!.Action is MultiAction { Steps.Count: 8 } && !ed.AddMultiStepButton.IsEnabled && ed.SubKindCaption.Text == Strings.Format("Multi_Step", 8),
            $"8 つで止まり、足したステップを選ぶ: {ed.SubKindCaption.Text}");
        ed.SelectPart(2);
        ed.SetSubKind("open");
        Check(ed.OpenError.Text == Strings.Get("Err_empty_target") && Saved(host, multiId)!.Action is MultiAction m0 && m0.Steps[2].Action is MediaAction, "空の開くステップは保存しない");
        Commit(ed.TargetBox, "https://example.com/");
        Check(Saved(host, multiId)!.Action is MultiAction m1 && m1.Steps[2].Action is OpenAction { Target: "https://example.com/" }, "ステップ 3 を開くにして保存する");
        ed.SetDelay("300");
        Check(Saved(host, multiId)!.Action is MultiAction m2 && m2.Steps[2].DelayMs == 300 && ed.MultiRows[2].Delay == "+300 ms", "待ち 300 ms を保存して並びに出す");
        Commit(ed.DelayBox, "6000");
        Check(ed.MultiError.Text == Strings.Get("Err_multi_delay") && Saved(host, multiId)!.Action is MultiAction m3 && m3.Steps[2].DelayMs == 300 && ed.DelayBox.Text == "6000",
            "5000 を超える待ちは保存しない(欄には残す)");
        ed.SetDelay("x");
        Check(ed.MultiError.Text == Strings.Get("Err_multi_delay") && Saved(host, multiId)!.Action is MultiAction m7 && m7.Steps[2].DelayMs == 300, "数字でない待ちも保存しない");
        Commit(ed.DelayBox, "300");
        Check(ed.MultiError.Visibility != Visibility.Visible && ed.DraftNote.Visibility != Visibility.Visible, "範囲の中の数に直すと文が消えて、書きかけでなくなる");
        ed.MoveMultiStep(2, 1);
        Check(Saved(host, multiId)!.Action is MultiAction m4 && m4.Steps[1].Action is OpenAction && ed.SubKindCaption.Text.Contains('2', StringComparison.Ordinal), "上へ動かすと選びも付いていく");
        ed.SelectPart(0);
        ed.SetSubKind("script");
        var script = Path.Combine(dir, "step.ps1");
        File.WriteAllText(script, "exit 0\n");
        Commit(ed.ScriptPathBox, script);
        Check(Saved(host, multiId)!.Action is MultiAction m5 && m5.Steps[0].Action is ScriptAction { Approved: false } && PanelEditor.NeedsApproval(host.Settings.Panel) == 1
            && ed.CellGrid.Items.Cast<PanelCell>().Single(c => c.Id == multiId).NeedsApproval, "ステップのスクリプトも承認が要る(帯の数と盤の印)");
        ed.SelectPart(1);
        ed.SelectFirstUnapproved();
        Check(ed.SubKindCaption.Text == Strings.Format("Multi_Step", 1), "帯の「パネルを開く」で承認の要るステップを開く");
        ed.AskApprove();
        view.ConfirmOverlay();
        Check(Saved(host, multiId)!.Action is MultiAction m6 && m6.Steps[0].Action is ScriptAction { Approved: true } && PanelEditor.NeedsApproval(host.Settings.Panel) == 0, "ステップのスクリプトを承認する");
        while (Saved(host, multiId)!.Action is MultiAction { Steps.Count: > 1 })
        {
            ed.RemoveMultiStep();
        }

        ed.RemoveMultiStep();
        Check(Saved(host, multiId)!.Action is MultiAction { Steps.Count: 1 }, "消していくと 1 つ残る");

        // ページへ移る
        ed.CreateAt(0, 3);
        var pageId = ed.SelectedId;
        ed.SetKind("page");
        Check(Saved(host, pageId)!.Action is PageAction { PageId: "act-b" } && ed.PageTargetBox.Items.Count == 2, "ページへ移るは別のページから");
        ed.PageTargetBox.SelectedIndex = 0;
        Check(Saved(host, pageId)!.Action is PageAction { PageId: "act-a" }, "移るページを選ぶ");

        // 音量とマイク: 対象(全体・マイク・音を出しているアプリ・exe 名)・操作・量
        ed.CreateAt(0, 4);
        var audioId = ed.SelectedId;
        ed.SetKind("audio");
        Check(Saved(host, audioId)!.Action is AudioAction { Target: "master", Command: "toggleMute" } && ed.AudioStepPanel.Visibility != Visibility.Visible
            && ed.AudioExeBox.Visibility != Visibility.Visible, "音量は全体のミュートの切り替えから(量の欄は出さない)");
        var targets = Tags(ed.AudioTargetBox);
        Check(targets.Count == 5 && targets[0] == "master" && targets[1] == "mic" && targets[^1] == "*" && targets.Contains("chrome.exe") && targets.Contains("discord.exe"),
            $"対象: 全体・マイク・音を出しているアプリ(システム音を除く)・exe 名: {string.Join(",", targets)}");
        Pick(ed.AudioTargetBox, "discord.exe");
        Pick(ed.AudioCommandBox, "up");
        Check(Saved(host, audioId)!.Action is AudioAction { Target: "discord.exe", Command: "up", Step: 5 } && ed.AudioStepPanel.Visibility == Visibility.Visible, "アプリの音量を上げる、量の欄が出る");
        Commit(ed.AudioStepBox, "30");
        Check(ed.AudioError.Text == Strings.Get("Err_audio_step") && Saved(host, audioId)!.Action is AudioAction { Step: 5 } && ed.AudioStepBox.Text == "30", "量 30 は保存しない(欄には残す)");
        Commit(ed.AudioStepBox, "10");
        Check(Saved(host, audioId)!.Action is AudioAction { Step: 10 }, "量 10 を保存する");
        Pick(ed.AudioTargetBox, "mic");
        Check(Saved(host, audioId)!.Action is AudioAction { Target: "mic", Command: "toggleMute" }, "マイクにするとミュートの切り替えになる");
        Pick(ed.AudioTargetBox, "*");
        Check(ed.AudioExeBox.Visibility == Visibility.Visible && TagOf(ed.AudioTargetBox) == "*", "「exe 名を入れる」で欄が出る");
        Commit(ed.AudioExeBox, "OBS64");
        Check(Saved(host, audioId)!.Action is AudioAction { Target: "obs64.exe" } && ed.AudioExeBox.Text == "obs64.exe" && TagOf(ed.AudioTargetBox) == "*",
            "手で入れた exe 名は小文字と .exe で保存し、欄に残す");

        // DeskSlate の操作: タブを開く・非常停止
        ed.CreateAt(1, 0);
        var appId = ed.SelectedId;
        ed.SetKind("app");
        Check(Saved(host, appId)!.Action is AppAction { Command: "openTab", Tab: "panel" } && ed.AppTabPanel.Visibility == Visibility.Visible && Tags(ed.AppTabBox).Count == 5, "DeskSlate はパネルのタブを開くから");
        Pick(ed.AppTabBox, "mixer");
        Check(Saved(host, appId)!.Action is AppAction { Tab: "mixer" }, "開くタブを選ぶ");
        Pick(ed.AppCommandBox, "panic");
        Check(Saved(host, appId)!.Action is AppAction { Command: "panic", Tab: null } && ed.AppPanicNote.Visibility == Visibility.Visible && ed.AppTabPanel.Visibility != Visibility.Visible,
            "非常停止を入れる(解く操作は無い)");
        Check(Tags(ed.AppCommandBox).SequenceEqual(["openTab", "panic"]), "DeskSlate の操作は 2 つだけ");

        // 電源: ロック・スリープだけ、P8 のスイッチ
        ed.CreateAt(1, 1);
        var powerId = ed.SelectedId;
        ed.SetKind("power");
        Check(Saved(host, powerId)!.Action is PowerAction { Command: "lock" } && ed.KindOffNote.Visibility == Visibility.Visible && Tags(ed.PowerCommandBox).SequenceEqual(["lock", "sleep"]),
            "電源はロックとスリープだけ、オフの間は『安全』の文");
        Pick(ed.PowerCommandBox, "sleep");
        Check(Saved(host, powerId)!.Action is PowerAction { Command: "sleep" }, "スリープを選ぶ");
        var sv = view.SafetyPage;
        sv.SetAllow("power", on: true);
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayBody.Text == Strings.Get("Allow_PowerBody") && !host.Settings.AllowPowerActions,
            $"電源の動作をオンにする時は確かめ(まだオフ): {view.OverlayBody.Text}");
        view.ConfirmOverlay();
        ed.Refresh();
        Check(host.Settings.AllowPowerActions && sv.PowerActionsCheck.IsChecked == true && ed.KindOffNote.Visibility != Visibility.Visible, "「オンにする」でオン、P3 の文が消える");
        sv.SetAllow("power", on: false);
        Check(!host.Settings.AllowPowerActions && view.Overlay.Visibility != Visibility.Visible && sv.PowerActionsCheck.IsChecked == false, "オフはすぐ");

        // ボタンに値を出す
        Check(ed.LiveMonitorPanel.Visibility != Visibility.Visible && ed.LiveMutePanel.Visibility != Visibility.Visible && ed.LiveNote.Visibility != Visibility.Visible, "値は「なし」から");
        Pick(ed.LiveBox, "clock");
        Check(Saved(host, powerId)!.Live == "clock" && ed.LiveNote.Visibility == Visibility.Visible, "時計");
        Pick(ed.LiveBox, "monitor");
        Check(Saved(host, powerId)!.Live == "monitor:" + SshMonitor.Id && ed.LiveMonitorBox.Items.Count == 2, "監視は最初の対象から");
        ed.LiveMonitorBox.SelectedIndex = 1;
        Check(Saved(host, powerId)!.Live == "monitor:" + BotMonitor.Id, "監視の対象を選ぶ");
        Pick(ed.LiveBox, "mute");
        Check(Saved(host, powerId)!.Live == "mute:master" && ed.LiveMutePanel.Visibility == Visibility.Visible, "消音の状態は全体から");
        Pick(ed.LiveMuteBox, "mic");
        Check(Saved(host, powerId)!.Live == "mute:mic", "消音の状態: マイク");
        Pick(ed.LiveMuteBox, "*");
        Commit(ed.LiveExeBox, "Discord");
        Check(Saved(host, powerId)!.Live == "mute:discord.exe", "消音の状態: 手で入れた exe 名");
        Pick(ed.LiveBox, "");
        Check(Saved(host, powerId)!.Live is null, "「なし」で消す");
        Await(host.ApplySettingsAsync(host.Settings with { Monitors = [] }));
        ed.Refresh();
        Check(ed.LiveBox.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag == "monitor").IsEnabled == false, "監視の対象が無いと「監視」は選べない");

        // AppHost の口: 偽の電源とマイク・ミキサー・非常停止(入れるだけ)
        var extras = host.Runner.Extras;
        Check(ReferenceEquals(extras.Power, fakes.Power) && ReferenceEquals(extras.Mic, fakes.Mic) && ReferenceEquals(extras.Mixer, host.Mixer) && extras.Panic is not null
            && extras.ShowPage is not null && extras.ShowTab is not null, "Extras に偽の電源・偽のマイク・ミキサー・ページ・タブ・非常停止の口");
        Await(extras.ShowPage!("act-a"));
        Await(extras.ShowTab!("mixer"));
        Await(extras.Panic!());
        Check(host.Settings.Panic, "非常停止の口で止まる");
        Await(host.SetPanicAsync(false));
        Check(fakes.Power.Calls == 0 && fakes.Mic.Sets == 0, "電源とマイクには(偽にも)触らない");

        Await(host.ApplySettingsAsync(keep with { Panic = false }));
        ed.SelectButton(null);
        ed.Refresh(force: true);
    }

    /// <summary>押している間だけ押すキーのスイッチ(UI オートメーションの切り替えでも保存に入る)と、Discord のひな形。「試す」は走らせない。終わったら設定を戻す。</summary>
    private static void CheckHold(AppHost host, MainView view)
    {
        var keep = host.Settings;
        var ed = view.PanelPage;
        view.ShowSection(MainView.PanelSection);

        // 文言: 誤りの符号 2 つと、ひな形のラベルが今の言語で入る
        foreach (var (lang, talk) in new[] { ("ja", "押して話す"), ("en", "Push to talk") })
        {
            Strings.UseLanguage(lang);
            Check(new[] { "hold_steps", "hold_nested" }.All(c => PanelEditor.ErrorText(c) != Strings.Get("Err_Generic")), $"[{lang}] hold の誤りの符号 2 つに文がある");
            var (tpl, exe) = PanelEditor.TemplatePage("discord");
            Check(exe == "discord.exe" && tpl.Name == "Discord" && tpl.Buttons.Count == 7 && tpl.Buttons[0].Label == talk
                && PanelRules.CheckPanel(new Panel { Pages = [tpl] }).Count == 0, $"[{lang}] Discord のひな形は今の言語のラベルで、登録できる形: {tpl.Buttons[0].Label}");
        }

        Strings.UseLanguage("ja");
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = new Panel { Pages = [new PanelPageDef { Id = "hold-a", Name = "作業" }] },
            AllowKeyActions = true,
        }));
        ed.Refresh(force: true);

        // スイッチ: 既定はオフ。オンでステップが 2 つなら保存せずに文、1 つなら保存する。オンの間は 2 つ目を足せない
        ed.CreateAt(0, 0);
        var id = ed.SelectedId;
        ed.SetKind("keys");
        ed.AddStep(new KeyStep { Key = "F13" });
        ed.AddStep(new KeyStep { Key = "F14" });
        Check(ed.HoldCheck.Visibility == Visibility.Visible && ed.HoldCheck.IsChecked == false && ed.KeysNote.Visibility == Visibility.Visible
            && ed.HoldNote.Visibility != Visibility.Visible && Saved(host, id)!.Action is KeysAction { Hold: false, Steps.Count: 2 }, "キーの欄に「押している間だけ押す」(オフ)");
        UiaToggle(ed.HoldCheck);
        Pump();
        Check(ed.HoldCheck.IsChecked == true && ed.KeysError.Text == Strings.Get("Err_hold_steps") && Saved(host, id)!.Action is KeysAction { Hold: false },
            $"ステップが 2 つでオンにすると保存せずに文: {ed.KeysError.Text}");
        UiaToggle(ed.HoldCheck);
        Pump();
        Check(ed.HoldCheck.IsChecked == false && ed.KeysError.Visibility != Visibility.Visible, "オフに戻すと文が消える");
        ed.ApplyCurrent(new KeysAction { Steps = [new KeyStep { Key = "F13" }] });
        UiaToggle(ed.HoldCheck);
        Pump();
        Check(Saved(host, id)!.Action is KeysAction { Hold: true, Steps.Count: 1 } && ed.HoldNote.Visibility == Visibility.Visible && ed.KeysNote.Visibility != Visibility.Visible,
            "UI オートメーションの切り替えでオンが保存に入り、注意の文が替わる");
        Check(host.Settings.Panel.ToLayout().Pages[0].Buttons[0].Hold == true, "端末へ送る並びに hold");
        ed.AddStep(new KeyStep { Key = "F14" });
        Check(ed.KeysError.Text == Strings.Get("Err_hold_steps") && Saved(host, id)!.Action is KeysAction { Steps.Count: 1 }, "オンの間は 2 つ目を足せない");

        // トグルの側には出さない(hold_nested)
        ed.CreateAt(0, 1);
        ed.SetKind("toggle");
        ed.SetSubKind("keys");
        Check(ed.KeysFields.Visibility == Visibility.Visible && ed.HoldCheck.Visibility != Visibility.Visible, "トグルの側のキーには「押している間だけ押す」を出さない");

        // ひな形: 今のページは変えずに末尾へ足して選ぶ。切り替えの決まりは 1 回だけ足す
        var before = host.Settings.Panel.Pages[0];
        var add = ed.PagesList.AddMenu();
        Check(add.Items.Cast<MenuItem>().Select(i => (string)i.Header).SequenceEqual([Strings.Get("Page_Blank"), Strings.Get("Template_discord")]), "「ページを足す」の中身は、空のページと Discord のひな形");
        Choose(add, Strings.Get("Template_discord"));
        var pages = host.Settings.Panel.Pages;
        Check(pages.Count == 2 && PanelFile.Export(new Panel { Pages = [pages[0]] }) == PanelFile.Export(new Panel { Pages = [before] }) && pages[1].Name == "Discord" && ed.PageId == pages[1].Id
            && host.Settings.Panel.PageRules.SingleOrDefault(r => r.Exe == "discord.exe")?.PageId == pages[1].Id, "Discord のひな形を足して選び、discord.exe の切り替えの決まりを足す");
        var ptt = pages[1].Buttons.Single(b => b.Row == 0 && b.Col == 0);
        Check(ptt.Action is KeysAction { Hold: true, Steps: [{ Key: "F13" }] } && pages[1].Buttons.Any(b => b.Live == "mute:discord.exe")
            && PanelRules.CheckPanel(host.Settings.Panel).Count == 0, "押して話すは F13 の hold、Discord 消音は値を出す");
        Choose(ed.PagesList.AddMenu(), Strings.Get("Template_discord"));
        pages = host.Settings.Panel.Pages;
        Check(pages.Count == 3 && host.Settings.Panel.PageRules.Count(r => r.Exe == "discord.exe") == 1 && host.Settings.Panel.PageRules.Single().PageId == pages[1].Id
            && pages.Select(p => p.Id).Distinct().Count() == 3, "2 回目は決まりを足さない(ID は重ならない)");

        // ページが無い時の入口と、20 ページの時
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel() }));
        ed.Refresh(force: true);
        Check(ed.NoPagesPanel.Visibility == Visibility.Visible, "ページが無い時の案内");
        Click(ed.FirstPages.Children.OfType<Button>().Single(b => b.Content is string t && t == Strings.Get("Template_discord")));
        Check(host.Settings.Panel.Pages.Count == 1 && ed.PageArea.Visibility == Visibility.Visible, "ページが無い時もひな形から足せる");
        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = new Panel { Pages = [.. Enumerable.Range(0, PanelLimits.MaxPages).Select(i => new PanelPageDef { Id = "full-" + i, Name = "P" + i })] },
        }));
        ed.Refresh(force: true);
        ed.AddTemplatePage("discord");
        Check(host.Settings.Panel.Pages.Count == PanelLimits.MaxPages && ed.ToastText.Text == Strings.Get("Err_too_many_pages") && ed.Toast.Visibility == Visibility.Visible && !ed.PagesList.AddButton.IsEnabled,
            "20 ページなら足さずに文");

        Await(host.ApplySettingsAsync(keep));
        ed.SelectButton(null);
        ed.Refresh(force: true);
    }

    /// <summary>写真用の見本: 新しい種類を 1 つずつ並べたページ。</summary>
    private static Panel ActionSamplePanel(string dir)
    {
        var obs = Path.Combine(dir, "obs-scene.ps1");
        File.WriteAllText(obs, "exit 0\n");
        var scene = ScriptApproval.Approve(new ScriptAction { Path = obs }, ScriptApproval.Inspect(obs)!, new DateTimeOffset(2026, 11, 26, 9, 0, 0, TimeSpan.FromHours(9)));
        var stream = new PanelPageDef
        {
            Id = "page-stream", Name = "配信", Rows = 3, Cols = 5,
            Buttons =
            [
                B(0, 0, "あいさつ", "teal", "text", new TextAction { Text = "こんばんは、配信を始めます。\n今日もよろしくお願いします。" }),
                B(0, 1, "マイク", "green", "mic", new ToggleAction
                {
                    A = new AudioAction { Target = "mic", Command = "toggleMute" }, B = new AudioAction { Target = "mic", Command = "toggleMute" },
                    LabelB = "ミュート中", ColorB = "red", IconB = "micOff",
                }) with { Live = "mute:mic" },
                B(0, 2, "配信開始", "purple", "layers", new MultiAction
                {
                    Steps =
                    [
                        new MultiStep { Action = scene, DelayMs = 500 },
                        new MultiStep { Action = new KeysAction { Steps = [new KeyStep { Mods = ["ctrl", "shift"], Key = "F9" }] }, DelayMs = 300 },
                        new MultiStep { Action = new AudioAction { Target = "discord.exe", Command = "down", Step = 10 } },
                        new MultiStep { Action = new AppAction { Command = "openTab", Tab = "mixer" } },
                    ],
                }),
                B(0, 3, "作業へ", "blue", "pages", new PageAction { PageId = "page-work" }),
                B(0, 4, "音量 +", "orange", "volumeUp", new AudioAction { Target = "master", Command = "up", Step = 5 }) with { Live = "clock" },
                B(1, 0, "ミキサー", "gray", "home", new AppAction { Command = "openTab", Tab = "mixer" }) with { Live = "cpu" },
                B(1, 1, "止める", "red", "power", new AppAction { Command = "panic" }),
                B(1, 2, "ロック", "yellow", "lock", new PowerAction { Command = "lock" }) with { Live = "monitor:" + SshMonitor.Id },
                B(1, 3, "スリープ", "gray", "sleep", new PowerAction { Command = "sleep" }) with { Live = "memory" },
            ],
        };
        return new Panel { Pages = [new PanelPageDef { Id = "page-work", Name = "作業" }, stream] };
    }

    /// <summary>P3 の新しい種類の欄(1 つずつ)・トグルの B の側・マルチのステップ・誤りの文・狭い窓、P8 の電源のスイッチと確かめ。名前は act- で始める。</summary>
    private static void ActionShots(AppHost host, string lang, string outDir, string dir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var ed = view.PanelPage;
        string P(string name) => Path.Combine(outDir, $"act-{name}-{lang}.png");

        // 選びの箱は選んだ物の表示を後で入れ替えるので、一度回してから写す(回さないと選びが空に写ることがある)
        static void Snap(FrameworkElement element, string path)
        {
            Pump();
            Part(element, path);
        }

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Panel = ActionSamplePanel(dir), Monitors = [SshMonitor, BotMonitor], AllowKeyActions = true, AllowScriptActions = true, AllowPowerActions = false, BlockedApps = [],
        }));
        view.Refresh();
        view.ShowSection(MainView.PanelSection);
        ed.OpenPage(host.Settings.Panel.Pages[1].Id);
        var buttons = host.Settings.Panel.Pages[1].Buttons;
        string Id(string label) => buttons.Single(b => b.Label == label).Id;

        ed.SelectButton(Id("あいさつ"));
        Shot(stage, W, 800, P("p3-text"));
        Snap(ed.EditorBody, P("part-text"));

        ed.SelectButton(Id("マイク"));
        Snap(ed.EditorBody, P("part-toggle-a"));
        ed.SelectPart(1);
        Snap(ed.EditorBody, P("part-toggle-b"));
        Shot(stage, W, null, P("p3-toggle-full"));

        ed.SelectButton(Id("配信開始"));
        Snap(ed.EditorBody, P("part-multi"));
        ed.SelectPart(2);
        Snap(ed.EditorBody, P("part-multi-step3"));
        Shot(stage, W, null, P("p3-multi-full"));
        Shot(stage, NarrowW, null, P("p3-multi-narrow-full"));
        ed.AddMultiStep();
        ed.SetSubKind("open");
        ed.SetDelay("9000");
        Snap(ed.EditorBody, P("part-multi-errors"));

        ed.SelectButton(Id("作業へ"));
        Snap(ed.EditorBody, P("part-page"));

        ed.SelectButton(Id("音量 +"));
        Snap(ed.EditorBody, P("part-audio"));
        ed.SetAudioStep("40");
        Snap(ed.EditorBody, P("part-audio-error"));

        ed.SelectButton(Id("ミキサー"));
        Snap(ed.EditorBody, P("part-app-tab"));
        ed.SelectButton(Id("止める"));
        Snap(ed.EditorBody, P("part-app-panic"));

        ed.SelectButton(Id("ロック"));
        Snap(ed.EditorBody, P("part-power-off"));
        Shot(stage, W, 800, P("p3-power"));

        // P8: 電源のスイッチと、オンにする時の確かめ
        view.ShowSection(MainView.SafetySection);
        view.SafetyPage.Refresh();
        Shot(stage, W, 800, P("p8-safety"));
        view.SafetyPage.SetAllow("power", on: true);
        Shot(stage, W, 800, P("p8-power-confirm"));
        view.CloseOverlay();

        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
