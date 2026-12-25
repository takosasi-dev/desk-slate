// Phase 3〜5 の確かめと写真: P4 ミキサー(並び・固定・隠す・戻す・デバイスなし。卓を動かす確かめは MixerDeskChecks)、P7 読み取りとパッド(各項目の保存と誤りの文)、写真の保存の通知の間引き。
// 音量とクリップボードは偽の口(見本のセッション 3 つ、書かれた数を数えるだけ)。行は作り物の MixerAppRow を ShowRows に渡す(Core の中身が無くても写る)。
// Core の MixerService が中身を持つ(合流の後)ときだけ、偽の音の口から読んだ行の確かめも走らせる。
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>
    /// 音量の偽: 見本のセッション 3 つ(chrome.exe 音あり、discord.exe 音あり、システム音)と、出力デバイス 2 つ(Speakers・Headphones)。
    /// 書き込みと既定の切り替えは覚えるだけ(本物の既定のデバイスに触らない)。
    /// </summary>
    private sealed class FakeAudio : IAudioDevice
    {
        private static readonly AudioOutput[] Devices = [new("fake-speakers", "Speakers"), new("fake-headphones", "Headphones")];

        public List<string> Sets { get; } = [];

        /// <summary>SetDefault に来たデバイスの ID。</summary>
        public List<string> Switches { get; } = [];

        /// <summary>最後の SetDefault を呼んだスレッドの番号(画面を止めない別のスレッドで呼ばれるかの確かめ)。</summary>
        public int SwitchThread { get; private set; }

        public AudioOutput Default { get; private set; } = Devices[0];

        /// <summary>真なら SetDefault が失敗する(write_failed の確かめ)。</summary>
        public bool FailSwitch { get; set; }

        /// <summary>全体の音量(人が Windows の側で変えた事にする時に書き換える)。</summary>
        public float Master { get; set; } = 0.72f;

        public AudioSnapshot Read() => new(true, Default.Id, Master, false,
        [
            new AudioSessionInfo("s-chrome", "chrome.exe", false, 0.30f, false, true),
            new AudioSessionInfo("s-discord", "discord.exe", false, 0.85f, false, true),
            new AudioSessionInfo("s-system", null, true, 0.40f, false, false),
        ], Default.Name);

        public void SetMaster(float? volume, bool? muted) => Sets.Add("master");

        public void SetSession(string id, float? volume, bool? muted) => Sets.Add(id);

        /// <summary>今つながっている再生デバイス(抜き差しの確かめで入れ替える。ミキサーのスレッドも読むので、中身は書き換えない)。</summary>
        public AudioOutput[] Plugged { get; set; } = Devices;

        public IReadOnlyList<AudioOutput> Outputs() => Plugged;

        public bool SetDefault(string deviceId)
        {
            Switches.Add(deviceId);
            SwitchThread = Environment.CurrentManagedThreadId;
            if (FailSwitch || Devices.FirstOrDefault(d => d.Id == deviceId) is not { } target)
            {
                return false;
            }

            Default = target;
            return true;
        }

        public void Reset()
        {
            Default = Devices[0];
            Master = 0.72f;
            FailSwitch = false;
            Sets.Clear();
            Switches.Clear();
        }
    }

    /// <summary>クリップボードの偽: 書かれた数を数えるだけ(本物のクリップボードに触らない)。</summary>
    private sealed class FakeClipboard : IClipboard
    {
        public int Writes { get; private set; }

        public bool SetText(string text)
        {
            Writes++;
            return true;
        }

        public bool SetImage(byte[] jpeg)
        {
            Writes++;
            return true;
        }
    }

    /// <summary>画面設計書 §4.3 の絵に合わせた見本の行(並びは Core の決めた順の形: 音を出している物 → 名前)。</summary>
    private static MixerAppRow[] SampleRows() =>
    [
        new("chrome.exe", "chrome", 30, true, true, false, false),
        new("discord.exe", "discord", 85, false, true, false, false),
        new("game.exe", "game", 70, false, true, false, false),
        new("spotify.exe", "spotify", 60, false, false, false, false),
        new("system", Strings.Get("Mixer_SystemSounds"), 40, false, false, false, false),
    ];

    private static List<string> Keys(MixerView mv) => [.. mv.Strips.Select(s => s.Key)];

    private static MixerStrip StripOf(MixerView mv, string key) => mv.Strips.Single(s => s.Key == key);

    /// <summary>P4: 並び(Core のまま)・固定・隠す・戻す・固定しただけの exe・デバイスなし・行なし・16 本の注意・機能オフ。</summary>
    private static void CheckMixer(AppHost host, MainView view, Fakes fakes)
    {
        var mv = view.MixerPage;
        view.ShowSection(MainView.MixerSection);
        Check(mv.Visibility == Visibility.Visible, "左の一覧で「ミキサー」を選ぶと P4 が出る");
        Await(host.ApplySettingsAsync(host.Settings with { MixerPinned = [], MixerHidden = [] }));

        mv.ShowRows([.. Enumerable.Reverse(SampleRows())], hasDevice: true);
        Check(Keys(mv).SequenceEqual(["system", "spotify.exe", "game.exe", "discord.exe", "chrome.exe"]), $"並びは渡された順のまま(Core が決める。画面では並べ替えない): {string.Join(",", Keys(mv))}");
        var chrome = StripOf(mv, "chrome.exe");
        Check(chrome is { Volume: 30, Muted: true } && chrome.Number.Text == "30" && chrome.MuteText.Text == Strings.Get("Mixer_Muted"), "音量は数とつまみ、消音は文字でも出す");
        mv.ShowRows(SampleRows(), hasDevice: true);
        var strips = mv.Strips.ToList();
        Check(Keys(mv).SequenceEqual(["chrome.exe", "discord.exe", "game.exe", "spotify.exe", "system"]) && ReferenceEquals(strips[0], chrome), "並びが変わっても、同じアプリのチャンネルは作り直さない");
        mv.ShowRows(SampleRows(), hasDevice: true); // 別の配列で同じ中身(見回りで読み直した形)
        Check(mv.Strips.SequenceEqual(strips), "中身が同じなら、そのまま(見回りのたびに押している鍵を外さない)");

        mv.SetPinned("spotify.exe", true);
        Check(host.Settings.MixerPinned.SequenceEqual(["spotify.exe"]) && Keys(mv)[0] == "spotify.exe", "先頭に固定すると mixerPinned に入り、音を出していなくても先頭");
        mv.SetHidden("game.exe", true);
        Check(host.Settings.MixerHidden.SequenceEqual(["game.exe"]) && !Keys(mv).Contains("game.exe")
            && mv.HiddenList.Items.Cast<MixerHiddenRow>().Single() is { Key: "game.exe", Name: "game" } && mv.HiddenNone.Visibility != Visibility.Visible,
            "隠すと行が消えて「隠しているアプリ」に移る");
        mv.SetPinned("obs64.exe", true);
        Check(Keys(mv).Take(2).SequenceEqual(["spotify.exe", "obs64.exe"]) && StripOf(mv, "obs64.exe") is { Pinned: true } obs && obs.NameText.Text == "obs64"
            && obs.Number.Text == Strings.Get("Mixer_NotRunning") && !obs.Fader.IsEnabled && !obs.MuteKey.IsEnabled && obs.MoreButton.IsEnabled,
            "固定したのにセッションの無い exe も固定の順で出す(「動いていません」。動かせないが、固定は外せる)");
        mv.SetHidden("system", true);
        Check(mv.HiddenList.Items.Cast<MixerHiddenRow>().Any(r => r is { Key: "system", Name: var n } && n == Strings.Get("Mixer_SystemSounds")), "システム音を隠すと「システム音」の名前で出る");
        mv.SetHidden("game.exe", false);
        mv.SetHidden("system", false);
        mv.SetPinned("obs64.exe", false);
        Check(host.Settings.MixerHidden.Count == 0 && host.Settings.MixerPinned.SequenceEqual(["spotify.exe"]) && Keys(mv).Count == 5 && mv.HiddenNone.Visibility == Visibility.Visible,
            "戻すと元の並びに戻り、固定を外すと消える");

        mv.ShowRows([], hasDevice: false);
        Check(mv.NoDevicePanel.Visibility == Visibility.Visible && Keys(mv).Count == 0 && mv.MasterSlot.Visibility != Visibility.Visible && mv.EmptyPanel.Visibility != Visibility.Visible, "再生デバイスが無いときの文(全体も出さない)");
        Await(host.ApplySettingsAsync(host.Settings with { MixerPinned = [] }));
        mv.ShowRows([], hasDevice: true);
        Check(mv.EmptyPanel.Visibility == Visibility.Visible && mv.NoDevicePanel.Visibility != Visibility.Visible, "行が無いときの文");
        mv.ShowRows([.. Enumerable.Range(0, 17).Select(i => new MixerAppRow($"app{i:00}.exe", $"app{i:00}", 50, false, true, false, false))], hasDevice: true);
        Check(mv.LimitText.Visibility == Visibility.Visible && mv.LimitText.Text == Strings.Format("Mixer_Limit", MixerService.MaxRows), "17 本あれば「端末に出るのは左から 16 本」の注意");

        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Mixer = false } }));
        view.Refresh();
        Check(mv.FeatureOff.Visibility == Visibility.Visible, "機能「音量ミキサー」がオフなら、その旨の文");
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Mixer = true } }));
        view.Refresh();

        // 合流の後(Core の MixerService に中身があるとき)だけ: 偽の音の口から読んだ行
        if (host.Mixer is null)
        {
            Console.WriteLine("SKIP 合流まで: MixerService が NotImplementedException なので、偽の音の口から読んだ P4 の行は確かめていない");
        }
        else
        {
            host.RefreshMixer();
            mv.Refresh();
            var keys = Keys(mv);
            Check(mv.NoDevicePanel.Visibility != Visibility.Visible && keys.Count == 3 && keys.Contains("chrome.exe") && keys.Contains("discord.exe") && keys.Contains("system"),
                $"偽の音の口のセッション 3 つが P4 の 3 行になる: {string.Join(",", keys)}");
        }

        Check(fakes.Audio.Sets.Count == 0, "P4 は、描くだけでは音量を書かない");
    }

    /// <summary>P7: 既定値・渡し方・末尾のキー・打つ間隔・保存先(参照)・クリップボード・速さ・スクロール・機能オフ・描き直しで打ちかけの文字を消さない。</summary>
    private static void CheckScanPad(AppHost host, MainView view)
    {
        var sp = view.ScanPadPage;
        view.ShowSection(MainView.ScanPadSection);
        Check(sp.Visibility == Visibility.Visible, "左の一覧で「読み取りとパッド」を選ぶと P7 が出る");
        Check(sp.ModeType.IsChecked == true && sp.SuffixEnter.IsChecked == true && sp.IntervalBox.Text == "2" && sp.PhotoDirBox.Text.Length == 0
            && sp.PhotoDirNote.Visibility == Visibility.Visible && sp.SpeedText.Text == "1.0x" && sp.ScrollInvertCheck.IsChecked == false && sp.PhotoClipboardCheck.IsChecked == false
            && sp.ModeNote.Text == Strings.Get("Scan_ModeTypeNote"), "P7 の欄に既定値(打つ・Enter・2 ms・保存先は空・1.0x)");

        sp.ModeClipboard.IsChecked = true;
        Check(host.Settings.ScanMode == "clipboard" && sp.ModeNote.Text == Strings.Get("Scan_ModeClipboardNote"), "渡し方をクリップボードにすると保存し、補足の文が変わる");
        sp.SuffixTab.IsChecked = true;
        Check(host.Settings.ScanSuffix == "tab", "末尾のキーを Tab に");
        sp.SuffixNone.IsChecked = true;
        Check(host.Settings.ScanSuffix == "none", "末尾のキーを なし に");

        sp.IntervalBox.Text = "51";
        sp.CommitInterval();
        Check(host.Settings.ScanKeyIntervalMs == 2 && sp.IntervalError.Visibility == Visibility.Visible, "打つ間隔 51 は保存せず文を出す");
        sp.IntervalBox.Text = " 7 ";
        sp.CommitInterval();
        Check(host.Settings.ScanKeyIntervalMs == 7 && sp.IntervalError.Visibility != Visibility.Visible && sp.IntervalBox.Text == "7", "打つ間隔 7 を保存する");

        sp.PhotoDirBox.Text = "photos";
        sp.CommitPhotoDir();
        Check(host.Settings.PhotoDir.Length == 0 && sp.PhotoDirError.Visibility == Visibility.Visible, "ドライブから始まらない保存先は保存しない");
        var picked = Path.Combine(Path.GetTempPath(), "DeskSlate写真");
        sp.PickFolder = _ => picked;
        sp.Browse();
        Check(host.Settings.PhotoDir == picked && sp.PhotoDirBox.Text == picked && sp.PhotoDirError.Visibility != Visibility.Visible && sp.PhotoDirNote.Visibility != Visibility.Visible,
            "「参照」(差し替えの口)で選んだ場所を保存する");
        sp.PickFolder = _ => null;
        sp.Browse();
        Check(host.Settings.PhotoDir == picked, "参照でやめたら変えない");

        sp.PhotoClipboardCheck.IsChecked = true;
        sp.PhotoClipboardCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        sp.ScrollInvertCheck.IsChecked = true;
        sp.ScrollInvertCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(host.Settings.PhotoToClipboard && host.Settings.PadScrollInvert, "写真をクリップボードにも入れる・スクロールを逆にする を保存");

        sp.SpeedSlider.Value = 2.34;
        Check(Math.Abs(host.Settings.PadSpeed - 2.3) < 1e-9 && sp.SpeedText.Text == "2.3x", $"カーソルの速さは 0.1 きざみで保存: {host.Settings.PadSpeed}");
        sp.SpeedSlider.Value = 9;
        Check(Math.Abs(host.Settings.PadSpeed - 3.0) < 1e-9, "3.0 より上には行かない");

        var store = new SettingsStore(DeskSlate.Link.DataPaths.Resolve().Settings, SystemClock.Instance).Load().Settings;
        Check(store is { ScanMode: "clipboard", ScanSuffix: "none", ScanKeyIntervalMs: 7, PhotoToClipboard: true, PadScrollInvert: true } && store.PhotoDir == picked && Math.Abs(store.PadSpeed - 3.0) < 1e-9,
            "P7 の値が settings.json に残る");

        // 描き直し(前面のアプリが変わるたびに来る)で、打っている途中の文字を消さない・保存しない
        sp.IntervalBox.Text = "1";
        view.Refresh();
        Check(sp.IntervalBox.Text == "1" && host.Settings.ScanKeyIntervalMs == 7, "描き直しで打ちかけの欄を上書きしない");

        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Scan = false, Pad = false } }));
        view.Refresh();
        Check(sp.ScanOff.Visibility == Visibility.Visible && sp.PadOff.Visibility == Visibility.Visible, "機能「読み取り」「パッド」がオフならその旨の文");

        Await(host.ApplySettingsAsync(host.Settings with
        {
            Features = host.Settings.Features with { Scan = true, Pad = true },
            ScanMode = "type", ScanSuffix = "enter", ScanKeyIntervalMs = 2, PhotoDir = "", PhotoToClipboard = false, PadSpeed = 1.0, PadScrollInvert = false,
        }));
        sp.LoadFields();
        sp.Refresh();
        Check(sp.ModeType.IsChecked == true && sp.SpeedText.Text == "1.0x" && sp.IntervalBox.Text == "2", "設定を戻すと欄も戻る");
    }

    /// <summary>写真を保存した通知(画面設計書 §5): 同じ種類は 60 秒に 1 回まで。</summary>
    private static void CheckNotice(AppHost host)
    {
        var got = new List<string>();
        host.Notice += got.Add;
        host.OnPhotoSaved("DeskSlate_20261125_210000.jpg");
        host.OnPhotoSaved("DeskSlate_20261125_210001.jpg");
        Check(got.SequenceEqual([Strings.Format("Notify_PhotoSaved", "DeskSlate_20261125_210000.jpg")]), $"写真の保存の通知は 60 秒に 1 回まで: {string.Join(" | ", got)}");
        Check(host.Notify("other", "x") && got.Count == 2, "別の種類の通知は別に数える");
        host.Notice -= got.Add;
        Check(host.Mixer is not null, "MixerService を DeskHub に付けている");
    }

    /// <summary>P4・P7 の写真。</summary>
    private static void P345Shots(AppHost host, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var mv = view.MixerPage;
        var sp = view.ScanPadPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");

        // P4: 固定 1 つ(音なし)・隠す 2 つ・消音 1 つ
        Await(host.ApplySettingsAsync(host.Settings with { MixerPinned = ["spotify.exe"], MixerHidden = ["steamwebhelper.exe", "game.exe"] }));
        view.Refresh();
        host.RefreshMixer(); // 全体・出力先・マイクも出る形で撮る
        view.ShowSection(MainView.MixerSection);
        mv.ShowRows(SampleRows(), hasDevice: true);
        Shot(stage, W, 800, P("p4-mixer"));
        Shot(stage, W, null, P("p4-mixer-full"));
        Shot(stage, NarrowW, null, P("p4-mixer-narrow-full"));
        mv.ShowRows([], hasDevice: false);
        Shot(stage, W, 800, P("p4-nodevice"));
        Await(host.ApplySettingsAsync(host.Settings with { MixerPinned = [], MixerHidden = [], Features = host.Settings.Features with { Mixer = false } }));
        mv.ShowRows([], hasDevice: true);
        Shot(stage, W, 800, P("p4-empty-off"));
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Mixer = true } }));

        // P7: 既定値
        view.ShowSection(MainView.ScanPadSection);
        sp.LoadFields();
        view.Refresh();
        Shot(stage, W, 800, P("p7-scanpad"));
        Shot(stage, W, null, P("p7-scanpad-full"));
        Shot(stage, NarrowW, null, P("p7-scanpad-narrow-full"));

        // P7: クリップボード・Tab・保存先あり・速さ 1.8・逆・パッドはオフ、打つ間隔と保存先の誤りの文
        Await(host.ApplySettingsAsync(host.Settings with
        {
            ScanMode = "clipboard", ScanSuffix = "tab", ScanKeyIntervalMs = 10, PhotoDir = @"D:\DeskSlate\写真", PhotoToClipboard = true, PadSpeed = 1.8, PadScrollInvert = true,
            Features = host.Settings.Features with { Pad = false },
        }));
        sp.LoadFields();
        view.Refresh();
        Shot(stage, W, null, P("p7-scanpad-changed-full"));
        sp.IntervalBox.Text = "80";
        sp.CommitInterval();
        sp.PhotoDirBox.Text = "写真";
        sp.CommitPhotoDir();
        Shot(stage, W, null, P("p7-scanpad-errors-full"));

        Await(host.ApplySettingsAsync(host.Settings with
        {
            ScanMode = "type", ScanSuffix = "enter", ScanKeyIntervalMs = 2, PhotoDir = "", PhotoToClipboard = false, PadSpeed = 1.0, PadScrollInvert = false,
            Features = host.Settings.Features with { Pad = true },
        }));
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
