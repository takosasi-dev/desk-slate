// 音量プリセット(2026-12-05)の確かめと写真: P4 ミキサーの「今の音量を保存」と札(当てる・名前を変える・上書き・消す・8 個まで)。元に戻すの細かい確かめは MixerDeskChecks。
// 音の口は偽(FakeAudio: Speakers と Headphones の 2 つ。既定の切り替えは覚えるだけ)。本物の CoreAudioDevice は呼ばない(依頼者の本物の出力を切り替えてしまう)。
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskSlate.Core;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static MixerPreset FakePreset(string id, string name, string deviceId, string deviceName, int apps) => new()
    {
        Id = id, Name = name, DeviceId = deviceId, DeviceName = deviceName, MasterVolume = 60,
        Apps = [.. Enumerable.Range(0, apps).Select(i => new MixerPresetApp { Key = $"app{i}.exe", Volume = 50 })],
    };

    /// <summary>札(消した直後の「元に戻す」の物は数えない)。</summary>
    private static List<MixerPresetRow> Cards(MixerView mv) => [.. mv.PresetList.Items.Cast<MixerPresetRow>().Where(c => !c.Deleted)];

    private static MixerPresetRow PresetRowAt(MixerView mv, int index) => Cards(mv)[index];

    private static void CheckPresets(AppHost host, MainView view, Fakes fakes)
    {
        var mv = view.MixerPage;
        var audio = fakes.Audio;
        audio.Reset();
        view.ShowSection(MainView.MixerSection);
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [], MixerPinned = [], MixerHidden = [] }));
        host.RefreshMixer();
        mv.Refresh();
        Layout(view);

        // 棚の「今の音量を保存…」で名前の欄が開く・空の文・名前が空なら保存できない
        Check(mv.SaveOpenButton.ActualWidth > 0 && mv.SavePanel.Visibility != Visibility.Visible, "「今の音量を保存…」は棚にあり、名前の欄は押すまで出さない");
        Click(mv.SaveOpenButton);
        Layout(view);
        Check(mv.SaveButton.ActualWidth > 0 && mv.PresetNameBox.ActualWidth > 0 && mv.PresetNameBox.MaxLength == MixerPresetLimits.MaxName, "押すと名前の欄が出て、20 文字まで");
        Check(mv.PresetNone.Visibility == Visibility.Visible && mv.PresetList.Items.Count == 0, "プリセットが無ければ空の文");
        Check(!mv.SaveButton.IsEnabled && mv.SaveNote.Visibility != Visibility.Visible, "名前が空なら保存できない(理由の文は出さない)");
        mv.PresetNameBox.Text = "   ";
        Check(!mv.SaveButton.IsEnabled && !mv.SavePreset(), "空白だけの名前は保存できない");
        mv.PresetNameBox.Text = "Desk";
        Check(mv.SaveButton.IsEnabled, "名前を入れると保存できる");

        // デバイスが無ければ保存できない
        mv.ShowRows([], hasDevice: false);
        Check(!mv.SaveButton.IsEnabled && mv.SaveNote.Visibility == Visibility.Visible && mv.SaveNote.Text == Strings.Get("Mixer_PresetNoDevice") && !mv.SavePreset(),
            "再生デバイスが無ければ保存できず、理由の文が出る");
        mv.Refresh();
        Check(mv.SaveButton.IsEnabled && mv.SaveNote.Visibility != Visibility.Visible, "デバイスが戻れば保存できる");

        // 保存: 今の既定のデバイスと全部の行が設定に入る
        mv.PresetNameBox.Text = "スピーカー";
        Check(mv.SavePreset() && WaitFor(() => host.Settings.MixerPresets.Count == 1), "「今の音量を保存」で設定の mixerPresets に 1 件入る");
        mv.Refresh();
        var p1 = host.Settings.MixerPresets[0];
        Check(p1 is { Name: "スピーカー", DeviceId: "fake-speakers", DeviceName: "Speakers", MasterVolume: 72 } && p1.Apps.Count == 3 && p1.Id.Length > 0, $"保存した中身(名前・デバイス・全体の音量・アプリ 3 行): {p1.Name}/{p1.DeviceName}/{p1.Apps.Count}");
        Check(mv.PresetNameBox.Text.Length == 0 && !mv.SaveButton.IsEnabled && mv.SavePanel.Visibility != Visibility.Visible && mv.PresetNone.Visibility != Visibility.Visible && mv.PresetList.Items.Count == 1
            && PresetRowAt(mv, 0) is { Name: "スピーカー", Device: "Speakers" } r0 && r0.Apps == Strings.Format("Mixer_PresetApps", 3) && mv.QuickStatus.Text == Strings.Format("Mixer_Saved", "スピーカー"),
            $"保存すると欄が空に戻って閉じ、札に名前・デバイス名・アプリの数が、棚に「保存しました」が出る: {mv.QuickStatus.Text}");
        Check(PresetRowAt(mv, 0).Current && host.Settings.MixerCurrentPreset == p1.Id && host.Mixer!.Current.CurrentPreset == p1.Id,
            "保存した物が今のプリセットになり(設定の mixerCurrentPreset・端末へ送る currentPreset)、行に「使用中」の印");

        // もう 1 つ(今度はヘッドホンを既定にして)
        Check(audio.SetDefault("fake-headphones"), "(偽の)既定のデバイスを Headphones にする");
        host.RefreshMixer();
        mv.PresetNameBox.Text = "ヘッドホン";
        Check(mv.SavePreset() && WaitFor(() => host.Settings.MixerPresets.Count == 2), "2 つ目を保存する");
        mv.Refresh();
        var p2 = host.Settings.MixerPresets[1];
        Check(p2 is { DeviceId: "fake-headphones", DeviceName: "Headphones" }, $"2 つ目は Headphones: {p2.DeviceName}");
        Check(!PresetRowAt(mv, 0).Current && PresetRowAt(mv, 1).Current && host.Settings.MixerCurrentPreset == p2.Id, "2 つ目を保存すると、印は 2 つ目へ移る");

        // 当てる: 別のスレッドで既定のデバイスを切り替え、音量を入れ、結果の文が行に出る
        var ui = Environment.CurrentManagedThreadId;
        audio.Sets.Clear();
        Await(mv.ApplyPresetAsync(p1.Id));
        Check(audio.Default.Id == "fake-speakers" && audio.Switches.Last() == "fake-speakers" && audio.SwitchThread != ui,
            $"「当てる」は既定のデバイスを Speakers に切り替える(画面と別のスレッド: {audio.SwitchThread} / {ui})");
        Check(audio.Sets.Contains("master") && audio.Sets.Contains("s-chrome") && audio.Sets.Contains("s-discord") && audio.Sets.Contains("s-system"), $"全体とアプリの音量も入れる: {string.Join(",", audio.Sets)}");
        Check(PresetRowAt(mv, 0) is { Status: var ok, StatusError: false } && ok == Strings.Get("Mixer_PresetApplied") && PresetRowAt(mv, 1).Status.Length == 0, "成功すると「当てました」が行の中に出る");
        Check(PresetRowAt(mv, 0).Current && !PresetRowAt(mv, 1).Current && WaitFor(() => host.Settings.MixerCurrentPreset == p1.Id), "当てた物が今のプリセットになる(印が 1 つ目へ戻る)");
        var cardsBefore = Cards(mv);
        audio.Master = 0.5f; // 人が音量を変えた
        host.RefreshMixer();
        host.RefreshMixer();
        Check(WaitFor(() => host.Settings.MixerPresets[0].MasterVolume == 50) && host.Settings.MixerPresets[1].MasterVolume == 72,
            $"音量を変えると、今のプリセットだけに自動で保存される: {host.Settings.MixerPresets[0].MasterVolume}/{host.Settings.MixerPresets[1].MasterVolume}");
        mv.Refresh();
        Check(Cards(mv).SequenceEqual(cardsBefore), "音量の書き戻しで設定が変わっても、札を作り直さない(押している最中のボタンが外れない)");
        audio.Master = 0.72f;
        host.RefreshMixer();
        host.RefreshMixer();
        Check(WaitFor(() => host.Settings.MixerPresets[0].MasterVolume == 72), "戻すと保存も戻る");

        // 切り替えられない
        audio.FailSwitch = true;
        Await(mv.ApplyPresetAsync(p2.Id));
        Check(audio.Default.Id == "fake-speakers" && PresetRowAt(mv, 1) is { StatusError: true } r1 && r1.Status == Strings.Get("Mixer_PresetWriteFailed") && PresetRowAt(mv, 0).Status.Length == 0,
            "切り替えられなければ「再生デバイスを切り替えられませんでした」(前の結果の文は消える)");
        audio.FailSwitch = false;

        // 見つからない
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [.. host.Settings.MixerPresets, FakePreset("gone", "外したデバイス", "usb-x", "Gone", 2)] }));
        mv.Refresh();
        Await(mv.ApplyPresetAsync("gone"));
        Check(PresetRowAt(mv, 2) is { StatusError: true } r2 && r2.Status == Strings.Get("Mixer_PresetNotFound") && audio.Default.Id == "fake-speakers", "デバイスが無ければ「見つかりません」で、既定は変えない");

        // 名前を変える(札の中で)
        Layout(view);
        mv.BeginRename(p1.Id);
        var renaming = PresetRowAt(mv, 0);
        var box = (TextBox)mv.PartOf(renaming, "RenameBox")!;
        Check(renaming.Renaming && box.Visibility == Visibility.Visible && box.Text == "スピーカー", "「名前を変える」で札の中に欄が出て、今の名前が入る");
        box.Text = "  ";
        Check(!mv.CommitRename() && renaming is { Renaming: true, CanRename: false } && host.Settings.MixerPresets[0].Name == "スピーカー", "空の名前には変えない(欄は開いたまま)");
        box.Text = "机のスピーカーの名前をとても長くしてみる実験";
        Check(mv.CommitRename() && WaitFor(() => host.Settings.MixerPresets[0].Name.StartsWith("机の", StringComparison.Ordinal)), "名前を変えると設定に入る");
        Check(host.Settings.MixerPresets[0].Name.Length <= MixerPresetLimits.MaxName && host.Settings.MixerPresets[0].Id == p1.Id && host.Settings.MixerPresets[0].DeviceId == p1.DeviceId,
            "名前は 20 文字までで、ほかの中身は変わらない");
        mv.Refresh();
        Check(!PresetRowAt(mv, 0).Renaming && box.Visibility != Visibility.Visible && PresetRowAt(mv, 0).Name == host.Settings.MixerPresets[0].Name, "決めたら欄が閉じて、札の名前も変わる");

        // 消す
        mv.BeginRename("gone");
        mv.DeletePreset("gone");
        Check(WaitFor(() => host.Settings.MixerPresets.Count == 2) && host.Settings.MixerPresets.All(p => p.Id != "gone") && mv.PresetList.Items.Cast<MixerPresetRow>().All(c => !c.Renaming),
            "消すと設定から消える(名前を変えている最中の物なら欄も閉じる)");
        mv.Refresh();
        Check(Cards(mv).Count == 2, "消すと札も消える(戻せる間は、その所に「元に戻す」だけが残る)");

        // 上書き保存: 今の既定のデバイスと音量で中身を置き換え、Id と名前は残す(確認の窓は出さない)
        var stale = host.Settings.MixerPresets[1] with { DeviceId = "old-id", DeviceName = "Old", MasterVolume = 10, Apps = [] };
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [host.Settings.MixerPresets[0], stale] }));
        Check(audio.SetDefault("fake-headphones"), "(偽の)既定のデバイスを Headphones にして");
        host.RefreshMixer();
        mv.Refresh();
        var before0 = host.Settings.MixerPresets[0];
        Check(PresetRowAt(mv, 1).CanOverwrite && mv.OverwritePreset(stale.Id) && WaitFor(() => host.Settings.MixerPresets[1].DeviceId == "fake-headphones"), "「今の音量で上書き」で今のデバイスに置き換わる");
        var over = host.Settings.MixerPresets[1];
        Check(over.Id == stale.Id && over.Name == stale.Name && over.DeviceName == "Headphones" && over.MasterVolume == 72 && over.Apps.Count == 3 && host.Settings.MixerPresets.Count == 2,
            $"Id と名前は残り、全体の音量とアプリ 3 行が今の物になる: {over.Id}/{over.Name}/{over.MasterVolume}/{over.Apps.Count}");
        Check(host.Settings.MixerPresets[0] is var after0 && (after0.Id, after0.Name, after0.DeviceId, after0.MasterVolume, after0.Apps.Count) == (before0.Id, before0.Name, before0.DeviceId, before0.MasterVolume, before0.Apps.Count),"ほかのプリセットは変わらない");
        Check(PresetRowAt(mv, 1) is { Status: var done, StatusError: false } && done == Strings.Get("Mixer_PresetOverwritten") && PresetRowAt(mv, 0).Status.Length == 0
            && view.Overlay.Visibility != Visibility.Visible, "札の中に「上書きしました」が出て、確認の窓は出ない");
        Check(audio.SetDefault("fake-speakers"), "既定を Speakers に戻す");
        host.RefreshMixer();
        mv.ShowRows([], hasDevice: false);
        var beforeNoDevice = host.Settings.MixerPresets;
        Check(!PresetRowAt(mv, 0).CanOverwrite && !mv.OverwritePreset(p1.Id) && ReferenceEquals(host.Settings.MixerPresets, beforeNoDevice), "再生デバイスが無ければ上書きできない(「…」の項目も押せない)");
        mv.Refresh();
        Check(PresetRowAt(mv, 0).CanOverwrite && !mv.OverwritePreset("no-such-id"), "デバイスが戻れば押せる。無い Id は何もしない");

        // 8 個まで
        MixerPreset[] eight = [.. Enumerable.Range(0, MixerPresetLimits.MaxPresets).Select(i => FakePreset($"p{i}", $"preset {i}", "fake-speakers", "Speakers", 1))];
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = eight }));
        mv.Refresh();
        mv.PresetNameBox.Text = "ninth";
        Check(host.Settings.MixerPresets.Count == 8 && !mv.SaveButton.IsEnabled && mv.SaveNote.Visibility == Visibility.Visible
            && mv.SaveNote.Text == Strings.Format("Mixer_PresetFull", MixerPresetLimits.MaxPresets) && !mv.SavePreset() && host.Settings.MixerPresets.Count == 8,
            "8 個あると保存できず、理由の文が出る");
        mv.DeletePreset("p7");
        Check(WaitFor(() => host.Settings.MixerPresets.Count == 7), "1 つ消す");
        mv.Refresh();
        Check(mv.SaveButton.IsEnabled && mv.SaveNote.Visibility != Visibility.Visible, "7 個なら、また保存できる");

        // 後始末: 後の確かめに設定と偽の音の口を持ち越さない
        mv.PresetNameBox.Clear();
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        audio.Reset();
        host.RefreshMixer();
        mv.Refresh();
    }

    /// <summary>ミキサーの画面の上にある「プリセットを当てる」の 1 行(選び + 当てる)。偽の音の口だけを動かす。終わったら設定と偽の口を戻す。</summary>
    private static void CheckQuickApply(AppHost host, MainView view, Fakes fakes)
    {
        var mv = view.MixerPage;
        var audio = fakes.Audio;
        audio.Reset();
        view.ShowSection(MainView.MixerSection);
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [], MixerPinned = [], MixerHidden = [] }));
        host.RefreshMixer();
        mv.Refresh();
        Layout(view);
        Check(mv.QuickPanel.Visibility != Visibility.Visible && mv.QuickBox.Items.Count == 0, "プリセットが無ければ「プリセットを当てる」の行は出ない");

        MixerPreset desk = FakePreset("qa", "机のスピーカー", "fake-speakers", "Speakers", 2);
        MixerPreset night = FakePreset("qb", "夜のヘッドホン", "fake-headphones", "Headphones", 0);
        MixerPreset night2 = FakePreset("qc", "二つ目のヘッドホン", "fake-headphones", "Headphones", 0);
        MixerPreset far = FakePreset("qd", "遠い部屋", "usb-x", "", 1); // デバイス名なし
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [desk, night, night2] }));
        mv.Refresh();
        Layout(view);
        Check(mv.QuickPanel.Visibility == Visibility.Visible && mv.QuickPanel.ActualWidth > 0 && mv.QuickBox.ActualWidth > 0 && Strings.Get("Mixer_QuickLabel") == "プリセットを当てる",
            "プリセットがあれば行が出る(見出しは「プリセットを当てる」)");
        Check(Tags(mv.QuickBox).SequenceEqual(["qa", "qb", "qc"]) && mv.QuickBox.Items.Cast<ComboBoxItem>().All(i => i.Content is string)
            && ComboText(mv.QuickBox, 0) == "机のスピーカー (Speakers)" && ComboText(mv.QuickBox, 1) == "夜のヘッドホン (Headphones)", "項目は「名前 (デバイス名)」の文字(部品ではない)");
        Check(TagOf(mv.QuickBox) == "qa" && mv.QuickApply.IsEnabled && mv.QuickStatus.Text.Length == 0, "今の既定(Speakers)のプリセットを選んである");

        // 既定がヘッドホンで、同じデバイスのプリセットが 2 つなら最初の物
        Check(audio.SetDefault("fake-headphones"), "(偽の)既定を Headphones にして");
        host.RefreshMixer();
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        mv.Refresh();
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [desk, night, night2] }));
        mv.Refresh();
        Check(TagOf(mv.QuickBox) == "qb", $"同じデバイスが 2 つなら最初の物: {TagOf(mv.QuickBox)}");

        // どれも合わない: 空で、当てるは押せない
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [far] }));
        mv.Refresh();
        Check(TagOf(mv.QuickBox) is null && !mv.QuickApply.IsEnabled && ComboText(mv.QuickBox, 0) == "遠い部屋", "既定に合う物が無ければ何も選ばず、当てるは押せない(デバイス名が無ければ名前だけ)");

        // 選んで当てる: 別のスレッドで切り替え、結果が行の下に出る。当てている間は押せない
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [desk, night, night2] }));
        mv.Refresh();
        Pick(mv.QuickBox, "qa");
        Check(TagOf(mv.QuickBox) == "qa" && audio.Default.Id == "fake-headphones", "人が選ぶと選んだ物になる(まだ当てない)");
        var ui = Environment.CurrentManagedThreadId;
        mv.QuickApply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(!mv.QuickApply.IsEnabled && mv.QuickStatus.Text == Strings.Get("Mixer_PresetApplying"), "当てている間は押せず、「当てています」");
        Check(WaitFor(() => mv.QuickApply.IsEnabled && mv.QuickStatus.Text == Strings.Get("Mixer_PresetApplied")), "終わると押せて、「当てました」が出る");
        Check(audio.Default.Id == "fake-speakers" && audio.SwitchThread != ui && PresetRowAt(mv, 0).Status == Strings.Get("Mixer_PresetApplied") && TagOf(mv.QuickBox) == "qa",
            "既定が Speakers に切り替わり(別のスレッド)、選んだ物のまま、行ごとの「当てる」にも同じ結果が出る");

        // 元に戻す(2026-12-07): 当てた後だけ出て、押すと当てる前のデバイスへ戻り、消える
        Layout(view);
        Check(mv.QuickUndo.Visibility == Visibility.Visible && mv.QuickUndo.IsEnabled && mv.QuickUndo.ActualWidth > 0 && host.Mixer!.Current.CanUndo == true,
            "当てた後は「元に戻す」が出る(端末へ送る canUndo も真)");
        mv.QuickUndo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(WaitFor(() => mv.QuickStatus.Text == Strings.Get("Mixer_Undone")) && audio.Default.Id == "fake-headphones" && audio.SwitchThread != ui,
            $"「元に戻す」で当てる前の Headphones へ戻り(別のスレッド)、「当てる前に戻しました」: {mv.QuickStatus.Text}");
        Check(mv.QuickUndo.Visibility != Visibility.Visible && host.Mixer!.Current.CanUndo is null, "戻した後は「元に戻す」が消える(1 回だけ)");
        Await(mv.UndoAsync());
        Check(mv.QuickError.Text == Strings.Get("Mixer_UndoGone") && mv.QuickStatus.Text.Length == 0 && audio.Default.Id == "fake-headphones", "もう一度は戻せない(文だけ出す)");
        Pick(mv.QuickBox, "qa");
        Await(mv.ApplyPresetAsync("qa"));
        Check(audio.Default.Id == "fake-speakers", "(続きのため)もう一度 Speakers を当てる");

        // 失敗の文は赤い側
        audio.FailSwitch = true;
        Pick(mv.QuickBox, "qb");
        Check(mv.QuickStatus.Text.Length == 0 && mv.QuickError.Visibility != Visibility.Visible, "選び直すと、前の結果の文は出さない(別のプリセットの結果)");
        mv.QuickApply.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(WaitFor(() => mv.QuickApply.IsEnabled) && mv.QuickError is { Visibility: Visibility.Visible } && mv.QuickError.Text == Strings.Get("Mixer_PresetWriteFailed") && audio.Default.Id == "fake-speakers", "切り替えられなければ失敗の文");
        audio.FailSwitch = false;

        // 名前を変えても、選んだ物は残る
        Pick(mv.QuickBox, "qc");
        mv.BeginRename("qc");
        PresetRowAt(mv, 2).NewName = "新しい名前";
        Check(mv.CommitRename() && WaitFor(() => host.Settings.MixerPresets[2].Name == "新しい名前"), "名前を変える");
        mv.Refresh();
        Check(TagOf(mv.QuickBox) == "qc" && ComboText(mv.QuickBox, 2) == "新しい名前 (Headphones)" && mv.QuickBox.SelectedItem is ComboBoxItem { Content: "新しい名前 (Headphones)" },
            "名前を変えても選んだ物は残り、欄の文字も新しい名前");

        // 選んだ物を消すと、既定の物(Speakers)に選び直す。全部消すと行も消える
        mv.DeletePreset("qc");
        Check(WaitFor(() => host.Settings.MixerPresets.Count == 2), "選んでいた物を消す");
        mv.Refresh();
        Check(TagOf(mv.QuickBox) == "qa" && Tags(mv.QuickBox).SequenceEqual(["qa", "qb"]), "消えたら今の既定(Speakers)の物を選ぶ");
        mv.DeletePreset("qa");
        mv.DeletePreset("qb");
        Check(WaitFor(() => host.Settings.MixerPresets.Count == 0), "残りも消す");
        mv.Refresh();
        Check(mv.QuickPanel.Visibility != Visibility.Visible && mv.QuickBox.Items.Count == 0 && TagOf(mv.QuickBox) is null, "最後の 1 つを消すと行も消える");

        // デバイスで自動切り替え(2026-12-07): 既定はオフ。オンにすると、端末も画面の見回りも無くても AppHost が 1 秒ごとに読み、替わったデバイスのプリセットを当てる
        Layout(view);
        Check(mv.AutoCheck.IsChecked == false && !host.Settings.MixerAutoPreset && mv.AutoCheck.ActualWidth > 0, "「再生デバイスが替わったら…自動で当てる」が出て、既定はオフ");
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [desk, night] }));
        Check(audio.SetDefault("fake-speakers"), "(偽の)既定を Speakers にして");
        host.RefreshMixer();
        host.RefreshMixer();
        mv.SetAutoPreset(true);
        Check(WaitFor(() => host.Settings.MixerAutoPreset), "チェックで設定 mixerAutoPreset が真になる");
        mv.Refresh();
        Check(mv.AutoCheck.IsChecked == true, "描き直してもチェックのまま");
        audio.Sets.Clear();
        var switches = audio.Switches.Count;
        Check(audio.SetDefault("fake-headphones"), "(偽の)既定を Headphones にする(人が替えた)");
        Check(WaitFor(() => host.Mixer!.Current.CurrentPreset == "qb") && audio.Sets.Contains("master") && audio.Switches.Count == switches + 1,
            $"1 秒ごとの見回りで気づき、Headphones のプリセットを当てる(既定は切り替え直さない): {host.Mixer!.Current.CurrentPreset}");
        mv.SetAutoPreset(false);
        Check(WaitFor(() => !host.Settings.MixerAutoPreset), "オフに戻す");
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        mv.Refresh();

        // 英語
        Strings.UseLanguage("en");
        Check(Strings.Get("Mixer_QuickLabel") == "Apply a preset" && Strings.Get("Mixer_PresetApply") == "Apply" && Strings.Get("Mixer_Undo") == "Undo" && Strings.Get("Mixer_AutoPreset").StartsWith("When the playback device changes", StringComparison.Ordinal), "英語の文言");
        Strings.UseLanguage("ja");

        audio.Reset();
        host.RefreshMixer();
        mv.Refresh();
    }

    private static string ComboText(ComboBox box, int index) =>
        (string)((ComboBoxItem)box.Items[index]).Content;

    /// <summary>パネルのボタンの「音量とマイク」に足した「音量プリセットを当てる」。偽の音の口だけを動かす(本物の既定のデバイスは切り替えない)。終わったら設定を戻す。</summary>
    private static void CheckPresetAction(AppHost host, MainView view, Fakes fakes)
    {
        var keep = host.Settings;
        var ed = view.PanelPage;
        var audio = fakes.Audio;
        audio.Reset();
        view.ShowSection(MainView.PanelSection);
        MixerPreset desk = FakePreset("pa", "机のスピーカー", "fake-speakers", "Speakers", 2);
        MixerPreset night = FakePreset("pb", "夜のヘッドホン", "fake-headphones", "Headphones", 0); // アプリの行が無い(当て直しの待ちが入らない)
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel { Pages = [new PanelPageDef { Id = "pre-a", Name = "作業" }] }, MixerPresets = [desk, night] }));
        ed.Refresh(force: true);
        ed.CreateAt(0, 0);
        var id = ed.SelectedId;
        ed.SetKind("audio");
        Check(Tags(ed.AudioCommandBox).SequenceEqual(["toggleMute", "up", "down", "preset"]) && Strings.Get("Audio_preset") == "音量プリセットを当てる"
            && ed.AudioPresetPanel.Visibility != Visibility.Visible && ed.AudioTargetPanel.Visibility == Visibility.Visible, "操作に「音量プリセットを当てる」が増える(選ぶまで欄は出さない)");

        // 操作を選ぶ: 対象と量が消え、プリセットの選びが出る。選ぶまでは保存せず、誤りの文を出す
        Pick(ed.AudioCommandBox, "preset");
        Check(ed.AudioPresetPanel.Visibility == Visibility.Visible && ed.AudioTargetPanel.Visibility != Visibility.Visible && ed.AudioStepPanel.Visibility != Visibility.Visible,
            "対象と量の欄は隠れ、プリセットの選びが出る");
        Check(Tags(ed.AudioPresetBox).SequenceEqual(["pa", "pb"]) && ComboText(ed.AudioPresetBox, 0) == "机のスピーカー (Speakers)" && ComboText(ed.AudioPresetBox, 1) == "夜のヘッドホン (Headphones)"
            && TagOf(ed.AudioPresetBox) is null && ed.AudioPresetNote.Visibility != Visibility.Visible, "選びは「名前 (デバイス名)」で、最初は空");
        Check(ed.AudioError.Text == Strings.Get("Err_audio_preset") && Saved(host, id)!.Action is AudioAction { Command: "toggleMute" }, $"選ぶまでは保存せず、誤りの文: {ed.AudioError.Text}");
        Check(Strings.Get("Err_audio_preset") == "当てる音量プリセットを選んでください" && PanelEditor.ErrorText("audio_preset") == Strings.Get("Err_audio_preset"), "Err_audio_preset の文(ja)");

        // 選ぶ: ID が保存され、ラベルが初期のままならプリセットの名前になる
        Pick(ed.AudioPresetBox, "pb");
        Check(Saved(host, id) is { Label: "夜のヘッドホン", Action: AudioAction { Command: "preset", Preset: "pb" } } && ed.AudioError.Text.Length == 0 && TagOf(ed.AudioPresetBox) == "pb",
            "選んだ物の Id を保存し、ラベルを名前にする");
        Pick(ed.AudioPresetBox, "pa");
        Check(Saved(host, id) is { Label: "夜のヘッドホン", Action: AudioAction { Preset: "pa" } }, "選び直しても、決まったラベルは変えない");
        Pick(ed.AudioPresetBox, "pb");

        // 試す: 既存の道(PanelRunner)で、偽の口に既定のデバイスの切り替えと音量が届く
        var ui = Environment.CurrentManagedThreadId;
        audio.Sets.Clear();
        Await(ed.TrySelectedAsync());
        Check(audio.Default.Id == "fake-headphones" && audio.Switches.Last() == "fake-headphones" && audio.Sets.Contains("master") && ed.TryResultText.Text == Strings.Get("Result_ok")
            && ed.TryResultChip.Visibility == Visibility.Visible, $"「試す」で Headphones に切り替えて音量を入れる: {ed.TryResultText.Text} / {audio.Default.Name} / UI {ui}");

        // 操作を戻すと、プリセットの Id は残さない
        Pick(ed.AudioCommandBox, "down");
        Check(Saved(host, id)!.Action is AudioAction { Command: "down", Preset: null } && ed.AudioTargetPanel.Visibility == Visibility.Visible && ed.AudioPresetPanel.Visibility != Visibility.Visible,
            "ほかの操作に変えると Preset は消え、対象の欄が戻る");
        Pick(ed.AudioCommandBox, "preset");
        Check(Saved(host, id)!.Action is AudioAction { Command: "down" } && ed.AudioError.Text == Strings.Get("Err_audio_preset"), "もう一度プリセットにすると、また選ぶまで保存しない");
        Pick(ed.AudioPresetBox, "pa");
        Check(Saved(host, id)!.Action is AudioAction { Command: "preset", Preset: "pa" }, "選び直して保存");

        // 消えたプリセット: 空のまま「消えています」。保存した動作は残り、試すと見つからない
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [night] }));
        ed.Refresh();
        Check(TagOf(ed.AudioPresetBox) is null && ed.AudioPresetNote.Visibility == Visibility.Visible && ed.AudioPresetNote.Text == Strings.Get("Audio_PresetGone")
            && ed.AudioError.Text.Length == 0 && Saved(host, id)!.Action is AudioAction { Preset: "pa" }, $"消えたプリセットは空で「消えています」: {ed.AudioPresetNote.Text}");
        Await(ed.TrySelectedAsync());
        Check(ed.TryResultText.Text == PanelEditor.ResultText(Reasons.NotFound, null), $"消えたプリセットを試すと見つからない: {ed.TryResultText.Text}");

        // 一覧が空: 案内の文
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        ed.Refresh();
        Check(ed.AudioPresetBox.Items.Count == 0 && ed.AudioPresetNote.Text.Contains(Strings.Get("Audio_PresetNone"), StringComparison.Ordinal), "プリセットが無ければ「ミキサーの画面で…選べます」");
        ed.CreateAt(0, 1);
        var empty = ed.SelectedId;
        ed.SetKind("audio");
        Pick(ed.AudioCommandBox, "preset");
        Check(Saved(host, empty)!.Action is AudioAction { Command: "toggleMute" } && ed.AudioError.Text == Strings.Get("Err_audio_preset") && ed.AudioPresetNote.Text == Strings.Get("Audio_PresetNone"),
            "プリセットが無いと保存せず、誤りの文と案内を出す");
        Check(Strings.Get("Audio_PresetNone") == "ミキサーの画面で音量プリセットを保存すると選べます", "案内の文(ja)");

        // 文の要約(マルチのステップの並び)
        var panel = host.Settings.Panel;
        Check(PanelEditor.Summary(new AudioAction { Command = "preset", Preset = "pb" }, panel, [desk, night]) == "プリセット: 夜のヘッドホン"
            && PanelEditor.Summary(new AudioAction { Command = "preset", Preset = "gone" }, panel, [desk, night]) == "プリセット: -"
            && PanelEditor.Summary(new AudioAction { Target = "mic", Command = "toggleMute" }, panel, []) == $"{Strings.Get("Audio_mic")} {Strings.Get("Audio_toggleMute")}",
            "要約は「プリセット: 名前」(消えた物は -)、ほかの操作は今まで通り");
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [desk, night] }));
        ed.Refresh();
        ed.CreateAt(0, 2);
        var multi = ed.SelectedId;
        ed.SetKind("multi");
        ed.SetSubKind("audio");
        Pick(ed.AudioCommandBox, "preset");
        Pick(ed.AudioPresetBox, "pa");
        Check(Saved(host, multi)!.Action is MultiAction { Steps: [{ Action: AudioAction { Command: "preset", Preset: "pa" } }] }
            && ed.MultiRows.Single().Summary == "プリセット: 机のスピーカー", "マルチのステップの並びにも「プリセット: 名前」が出る");

        // 英語
        Strings.UseLanguage("en");
        Check(Strings.Get("Audio_preset") == "Apply a volume preset" && Strings.Get("Err_audio_preset").Length > 0 && Strings.Format("Audio_PresetSummary", "Desk") == "Preset: Desk"
            && Strings.Get("Mixer_PresetOverwrite") == "Overwrite with current volumes", "英語の文言");
        Strings.UseLanguage("ja");

        audio.Reset();
        Await(host.ApplySettingsAsync(keep));
        ed.Refresh(force: true);
    }

    /// <summary>音量プリセットの写真(日本語・英語。空・2 つ+見つからない物・当てた結果・名前を変える)。作り物の値だけ。</summary>
    private static void PresetShots(AppHost host, Fakes fakes, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var mv = view.MixerPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        var ja = lang == "ja";

        fakes.Audio.Reset(); // 既定は Speakers(「プリセットを当てる」の先選びの写真のため)
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [], MixerPinned = [], MixerHidden = [] }));
        view.Refresh();
        view.ShowSection(MainView.MixerSection);
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, null, P("p4-presets-empty"));

        Await(host.ApplySettingsAsync(host.Settings with
        {
            MixerPresets =
            [
                FakePreset("a", ja ? "机のスピーカー" : "Desk speakers", "fake-speakers", "Speakers", 5),
                FakePreset("b", ja ? "夜のヘッドホン" : "Night headphones", "fake-headphones", "Headphones", 3),
                FakePreset("c", ja ? "テレビ(HDMI)" : "TV (HDMI)", "usb-x", "Sample HDMI Output", 4),
            ],
        }));
        mv.Refresh();
        mv.ShowRows(SampleRows(), hasDevice: true);
        Click(mv.SaveOpenButton);
        mv.PresetNameBox.Text = ja ? "ゲーム用" : "Gaming";
        Shot(stage, W, null, P("p4-presets"));
        Shot(stage, NarrowW, null, P("p4-presets-narrow"));
        Click(mv.SaveOpenButton);

        // 画面の上の「プリセットを当てる」の 1 行(既定は Speakers → 机のスピーカーが選んである。閉じた欄に選んだ物の文字が出る)
        Shot(stage, W, 300, P("p4-quick"));
        Shot(stage, NarrowW, 300, P("p4-quick-narrow"));
        Pick(mv.QuickBox, "b");
        Shot(stage, NarrowW, 300, P("p4-quick-headphones-narrow"));
        Pick(mv.QuickBox, "c");
        Await(mv.ApplyPresetAsync("c")); // 見つからない
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, NarrowW, 300, P("p4-quick-notfound-narrow"));
        Pick(mv.QuickBox, "a");
        Await(mv.ApplyPresetAsync("a"));
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, 300, P("p4-quick-applied"));

        Await(mv.ApplyPresetAsync("c")); // 見つからない
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, NarrowW, null, P("p4-presets-notfound-narrow"));
        Await(mv.ApplyPresetAsync("a"));
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, null, P("p4-presets-applied"));

        mv.BeginRename("b");
        Shot(stage, W, null, P("p4-presets-rename"));
        mv.CommitRename();
        Check(mv.OverwritePreset("b"), "上書き保存の写真の準備");
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, null, P("p4-presets-overwritten"));
        Shot(stage, NarrowW, null, P("p4-presets-overwritten-narrow"));
        mv.ShowRows([], hasDevice: false);
        Shot(stage, W, null, P("p4-presets-nodevice"));
        mv.ShowRows(SampleRows(), hasDevice: true);

        // パネルの編集: 「音量プリセットを当てる」(選ぶ前・選んだ後・プリセットが消えた後・一覧が空)
        var ed = view.PanelPage;
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel { Pages = [new PanelPageDef { Id = "pre-a", Name = ja ? "作業" : "Work", Rows = 3, Cols = 5 }] } }));
        view.ShowSection(MainView.PanelSection);
        view.Refresh();
        ed.Refresh(force: true);
        ed.CreateAt(0, 0);
        ed.SetKind("audio");
        Pick(ed.AudioCommandBox, "preset");
        Shot(stage, W, 800, P("p3-audio-preset-empty"));
        Pick(ed.AudioPresetBox, "a");
        Shot(stage, W, 800, P("p3-audio-preset"));
        Shot(stage, NarrowW, 800, P("p3-audio-preset-narrow"));
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [.. host.Settings.MixerPresets.Where(p => p.Id != "a")] }));
        ed.Refresh();
        Part(ed.EditorBody, P("part-p3-audio-preset-gone"));
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        ed.Refresh();
        Part(ed.EditorBody, P("part-p3-audio-preset-none"));

        view.ShowSection(MainView.MixerSection);
        mv.PresetNameBox.Clear();
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        view.Refresh();
        fakes.Audio.Reset();
    }
}
