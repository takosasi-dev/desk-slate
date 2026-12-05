// 音量プリセット(2026-12-05)の確かめと写真: P4 ミキサーの「音量プリセット」の組(保存・当てる・名前を変える・削除・8 個まで)。
// 音の口は偽(FakeAudio: Speakers と Headphones の 2 つ。既定の切り替えは覚えるだけ)。本物の CoreAudioDevice は呼ばない(依頼者の本物の出力を切り替えてしまう)。
using System.IO;
using System.Windows;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static MixerPreset FakePreset(string id, string name, string deviceId, string deviceName, int apps) => new()
    {
        Id = id, Name = name, DeviceId = deviceId, DeviceName = deviceName, MasterVolume = 60,
        Apps = [.. Enumerable.Range(0, apps).Select(i => new MixerPresetApp { Key = $"app{i}.exe", Volume = 50 })],
    };

    private static MixerPresetRow PresetRowAt(MixerView mv, int index) => mv.PresetList.Items.Cast<MixerPresetRow>().ElementAt(index);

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

        // 組が描かれる・空の文・名前が空なら保存できない
        Check(mv.SaveButton.ActualWidth > 0 && mv.PresetNameBox.ActualWidth > 0 && mv.PresetNameBox.MaxLength == MixerPresetLimits.MaxName,
            "「音量プリセット」の組が描かれ、名前の欄は 20 文字まで");
        Check(mv.PresetNone.Visibility == Visibility.Visible && mv.PresetList.Items.Count == 0 && mv.RenamePanel.Visibility != Visibility.Visible, "プリセットが無ければ空の文");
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
        Check(mv.PresetNameBox.Text.Length == 0 && !mv.SaveButton.IsEnabled && mv.PresetNone.Visibility != Visibility.Visible && mv.PresetList.Items.Count == 1
            && PresetRowAt(mv, 0) is { Name: "スピーカー" } r0 && r0.Detail.Contains("Speakers", StringComparison.Ordinal) && r0.Detail.Contains(Strings.Format("Mixer_PresetApps", 3), StringComparison.Ordinal),
            "保存すると欄が空に戻り、一覧に名前・デバイス名・アプリの数が出る");

        // もう 1 つ(今度はヘッドホンを既定にして)
        Check(audio.SetDefault("fake-headphones"), "(偽の)既定のデバイスを Headphones にする");
        host.RefreshMixer();
        mv.PresetNameBox.Text = "ヘッドホン";
        Check(mv.SavePreset() && WaitFor(() => host.Settings.MixerPresets.Count == 2), "2 つ目を保存する");
        mv.Refresh();
        var p2 = host.Settings.MixerPresets[1];
        Check(p2 is { DeviceId: "fake-headphones", DeviceName: "Headphones" }, $"2 つ目は Headphones: {p2.DeviceName}");

        // 当てる: 別のスレッドで既定のデバイスを切り替え、音量を入れ、結果の文が行に出る
        var ui = Environment.CurrentManagedThreadId;
        audio.Sets.Clear();
        Await(mv.ApplyPresetAsync(p1.Id));
        Check(audio.Default.Id == "fake-speakers" && audio.Switches.Last() == "fake-speakers" && audio.SwitchThread != ui,
            $"「当てる」は既定のデバイスを Speakers に切り替える(画面と別のスレッド: {audio.SwitchThread} / {ui})");
        Check(audio.Sets.Contains("master") && audio.Sets.Contains("s-chrome") && audio.Sets.Contains("s-discord") && audio.Sets.Contains("s-system"), $"全体とアプリの音量も入れる: {string.Join(",", audio.Sets)}");
        Check(PresetRowAt(mv, 0) is { Status: var ok, StatusError: false } && ok == Strings.Get("Mixer_PresetApplied") && PresetRowAt(mv, 1).Status.Length == 0, "成功すると「当てました」が行の中に出る");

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

        // 名前を変える(この画面の中で)
        mv.BeginRename(p1.Id);
        Check(mv.RenamePanel.Visibility == Visibility.Visible && mv.RenameBox.Text == "スピーカー", "「名前を変える」でその場の欄が出て、今の名前が入る");
        mv.RenameBox.Text = "  ";
        Check(!mv.CommitRename() && mv.RenamePanel.Visibility == Visibility.Visible && host.Settings.MixerPresets[0].Name == "スピーカー", "空の名前には変えない(欄は開いたまま)");
        mv.RenameBox.Text = "机のスピーカーの名前をとても長くしてみる実験";
        Check(mv.CommitRename() && WaitFor(() => host.Settings.MixerPresets[0].Name.StartsWith("机の", StringComparison.Ordinal)), "名前を変えると設定に入る");
        Check(host.Settings.MixerPresets[0].Name.Length <= MixerPresetLimits.MaxName && host.Settings.MixerPresets[0].Id == p1.Id && host.Settings.MixerPresets[0].DeviceId == p1.DeviceId,
            "名前は 20 文字までで、ほかの中身は変わらない");
        mv.Refresh();
        Check(mv.RenamePanel.Visibility != Visibility.Visible && PresetRowAt(mv, 0).Name == host.Settings.MixerPresets[0].Name, "決めたら欄が閉じて、一覧の名前も変わる");

        // 削除
        mv.BeginRename("gone");
        mv.DeletePreset("gone");
        Check(WaitFor(() => host.Settings.MixerPresets.Count == 2) && host.Settings.MixerPresets.All(p => p.Id != "gone") && mv.RenamePanel.Visibility != Visibility.Visible,
            "削除すると設定から消える(名前を変えている最中の物なら欄も閉じる)");
        mv.Refresh();
        Check(mv.PresetList.Items.Count == 2, "削除すると一覧からも消える");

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

    /// <summary>音量プリセットの写真(日本語・英語。空・2 つ+見つからない物・当てた結果・名前を変える)。作り物の値だけ。</summary>
    private static void PresetShots(AppHost host, Fakes fakes, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var mv = view.MixerPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        var ja = lang == "ja";

        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [], MixerPinned = [], MixerHidden = [] }));
        view.Refresh();
        view.ShowSection(MainView.MixerSection);
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, 520, P("p4-presets-empty"));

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
        mv.PresetNameBox.Text = ja ? "ゲーム用" : "Gaming";
        Shot(stage, W, 640, P("p4-presets"));
        Shot(stage, NarrowW, 640, P("p4-presets-narrow"));

        Await(mv.ApplyPresetAsync("c")); // 見つからない
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, NarrowW, 640, P("p4-presets-notfound-narrow"));
        Await(mv.ApplyPresetAsync("a"));
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, 640, P("p4-presets-applied"));

        mv.BeginRename("b");
        Shot(stage, W, 700, P("p4-presets-rename"));
        mv.PresetNameBox.Clear();
        Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [] }));
        view.Refresh();
        fakes.Audio.Reset();
    }
}
