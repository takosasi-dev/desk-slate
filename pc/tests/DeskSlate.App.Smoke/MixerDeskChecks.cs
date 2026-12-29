// ミキサーの卓(2026-12-22)の確かめ: 音の高さの柱・フェーダーの間引き・つまみの操作。時刻は引数で渡すので、待たずに確かめられる。
// 音の口は自前の偽(DeskAudio: 書いた値が次の読みに出る)。本物の音量・出力先・マイクには触らない。
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private static void CheckMixerDesk(DataPaths paths)
    {
        CheckMeter();
        CheckThrottle();
        CheckFader();
        CheckStrip();

        // 画面ごと: 自前の音の口(DeskAudio)の AppHost で
        var clock = MixerStrip.Clock;
        var undo = MixerView.UndoFor;
        Check(undo == TimeSpan.FromSeconds(8), "「元に戻す」は 8 秒");
        try
        {
            CheckDeskWrites(paths);
            MixerStrip.Clock = clock;
            CheckDeskOrder(paths);
            CheckDeskOutputs(paths);
            CheckDeskUndo(paths);
            CheckDeskMeters(paths);
            CheckDeskKeys(paths);
        }
        finally
        {
            MixerStrip.Clock = clock;
            MixerView.UndoFor = undo;
        }
    }

    private static bool Near(double a, double b, double by = 0.0005) => Math.Abs(a - b) <= by;

    /// <summary>
    /// 書いた値が次の読みに出る偽の音の口(FakeAudio は書かれた事を数えるだけ)。セッション・デバイス・音の高さは確かめの側が入れ替える。
    /// 本物と同じく別のスレッドから呼ばれるので、状態は 1 つの鍵で守る。
    /// </summary>
    private sealed class DeskAudio(params AudioSessionInfo[] sessions) : IAudioDevice
    {
        private readonly Lock _gate = new();
        private readonly int _ui = Environment.CurrentManagedThreadId;
        private AudioSnapshot _now = new(true, "dev-a", 0.72f, false, sessions, "Speakers (Realtek Audio)");
        private int _reads, _opened, _closed, _peakReads;

        public IReadOnlyList<AudioOutput> Devices { get; set; } =
            [new("dev-a", "Speakers (Realtek Audio)"), new("dev-b", "Headphones (USB DAC)"), new("dev-c", "TV (NVIDIA High Definition Audio)")];

        /// <summary>来た書き(「s-chrome 40」「s-chrome mute」「default dev-b」)。</summary>
        public ConcurrentQueue<string> Writes { get; } = new();

        /// <summary>UI のスレッドから書かれた(COM は画面を止めるので、あってはいけない)。</summary>
        public bool WroteOnUi { get; private set; }

        /// <summary>切り替えられないデバイスの ID。</summary>
        public string? Broken { get; set; }

        /// <summary>閉じている間、書き(音量・消音・既定の切り替え)がそこで待つ(遅いデバイスのふり)。</summary>
        public ManualResetEventSlim Door { get; } = new(true);

        /// <summary>音の高さ("" は全体、ほかはセッションの Id)。null はデバイスごと読めない。</summary>
        public IReadOnlyDictionary<string, float>? Peaks { get; set; } = new Dictionary<string, float>();

        public string Default
        {
            get
            {
                lock (_gate)
                {
                    return _now.DeviceId;
                }
            }
        }

        public int Reads => _reads;

        /// <summary>音の高さを読まれた回数。</summary>
        public int PeakReads => _peakReads;

        public int Opened => _opened;

        public int Closed => _closed;

        /// <summary>外(Windows・アプリの側)で変わった事にする。</summary>
        public void Change(Func<AudioSnapshot, AudioSnapshot> change)
        {
            lock (_gate)
            {
                _now = change(_now);
            }
        }

        public void ChangeSession(string id, Func<AudioSessionInfo, AudioSessionInfo> change) => Change(s => s with { Sessions = [.. s.Sessions.Select(x => x.Id == id ? change(x) : x)] });

        public AudioSnapshot Read()
        {
            Interlocked.Increment(ref _reads);
            lock (_gate)
            {
                return _now with { }; // 本物と同じく、読むたびに別の物
            }
        }

        public void SetMaster(float? volume, bool? muted)
        {
            Note("master", volume, muted);
            Change(s => s with { MasterVolume = volume ?? s.MasterVolume, MasterMuted = muted ?? s.MasterMuted });
        }

        public void SetSession(string id, float? volume, bool? muted)
        {
            Note(id, volume, muted);
            ChangeSession(id, x => x with { Volume = volume ?? x.Volume, Muted = muted ?? x.Muted });
        }

        private void Note(string id, float? volume, bool? muted)
        {
            WroteOnUi |= Environment.CurrentManagedThreadId == _ui;
            Writes.Enqueue($"{id} {(volume is { } v ? $"{Math.Round(v * 100)}" : "")}{(muted is { } m ? m ? "mute" : "unmute" : "")}");
            Door.Wait(TimeSpan.FromSeconds(10));
        }

        public IReadOnlyList<AudioOutput> Outputs() => Devices;

        public bool SetDefault(string deviceId)
        {
            WroteOnUi |= Environment.CurrentManagedThreadId == _ui;
            Writes.Enqueue("default " + deviceId);
            Door.Wait(TimeSpan.FromSeconds(10));
            if (deviceId == Broken || Devices.FirstOrDefault(d => d.Id == deviceId) is not { } to)
            {
                return false;
            }

            Change(s => s with { HasDevice = true, DeviceId = to.Id, DeviceName = to.Name });
            return true;
        }

        public IAudioMeter? OpenMeter()
        {
            Interlocked.Increment(ref _opened);
            return new DeskMeter(this);
        }

        private sealed class DeskMeter(DeskAudio owner) : IAudioMeter
        {
            public IReadOnlyDictionary<string, float>? Read()
            {
                Interlocked.Increment(ref owner._peakReads);
                return owner.Peaks;
            }

            public void Dispose() => Interlocked.Increment(ref owner._closed);
        }
    }

    private static AudioSessionInfo Session(string exe, int volume, bool muted = false, bool active = true, bool art = false) =>
        new("s-" + Path.GetFileNameWithoutExtension(exe), exe, false, volume / 100f, muted, active, art ? $@"C:\SampleApps\{exe}" : null);

    private static AudioSessionInfo SystemSounds(int volume) => new("s-system", null, true, volume / 100f, false, false);

    /// <summary>自前の音の口で AppHost と(出さない)窓を作り、ミキサーの画面で run を回して閉じる。ほかの口も全部偽(null を渡すと本物が作られる)。</summary>
    private static void WithDesk(DataPaths paths, DeskAudio audio, Fakes f, Settings settings, Action<AppHost, MainWindow> run)
    {
        File.WriteAllText(paths.Settings, SettingsStore.Serialize(settings with { Port = FreePort(), MixerPollMs = 200 }));
        var host = new AppHost(new FakeRunKey(), new FakeAdb(), new FakeHotKeys().Register, null, f.Opener, f.Keys, f.Scripts, f.Foreground, f.Running,
            audio, f.Clipboard, f.Metrics, f.Probes, f.Sensors, f.SensorTask, f.Quake, f.Resume.Watch, f.Power, f.Mic, f.Windows, f.NowPlaying, f.Icons, f.Focus, f.Sounds, f.Obs, f.Weather);
        var main = new MainWindow(host);
        try
        {
            main.View.ShowSection(MainView.MixerSection);
            run(host, main);
        }
        finally
        {
            main.View.MixerPage.SetLive(false);
            main.View.Detach();
            main.AllowClose = true;
            main.Close();
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "卓の確かめの AppHost を 30 秒以内に閉じる");
        }
    }

    /// <summary>柱の高さの計算と、見せている高さの動き(端末の Meter・MeterBoard と同じ決め)。</summary>
    private static void CheckMeter()
    {
        Check(Meter.Height(1f, 100) == 1f && Meter.Height(0f, 100) == 0f && Meter.Height(1f, 0) == 0f, "柱: いっぱいの音は 1、無音と音量 0 は底");
        Check(Near(Meter.Height(0.5f, 100), 1 - (6.0206 / 48)) && Near(Meter.Height(1f, 50), Meter.Height(0.5f, 100)) && Near(Meter.Height(0.5f, 50), 1 - (12.0412 / 48)),
            $"柱: ピーク × 音量を dB に直す(半分で 6 dB 下がる): {Meter.Height(0.5f, 100)}");
        Check(Meter.Height(0.0039f, 100) == 0f && Meter.Height(0.0041f, 100) > 0f, "柱: -48 dB より小さい音は底");
        Check(Meter.Height(1.5f, 130) == 1f && Meter.Height(-1f, 50) == 0f && Meter.Height(float.NaN, 50) == 0f, "柱: 範囲の外と数でない値で壊れない");
        Check(LevelMeter.LitOf(0) == 0 && LevelMeter.LitOf(1) == 24 && LevelMeter.LitOf(0.5f) == 12, "柱: 24 段");
        var colors = Enumerable.Range(0, LevelMeter.Segments).Select(LevelMeter.TokenOf).ToList();
        Check(colors.Take(18).All(c => c == "AccentBrush") && colors.Skip(18).Take(4).All(c => c == "WarningBrush") && colors.Skip(22).All(c => c == "DangerBrush"),
            $"柱: 下から 75 % まで Accent、94 % まで Warning、その上は Danger: {string.Join(",", colors.Skip(16))}");

        Check(Paint.Of("AccentBrush").IsFrozen && Paint.Line("AccentBrush", 1).IsFrozen && ReferenceEquals(Paint.Of("AccentBrush"), Paint.Of("AccentBrush")), "柱: 毎コマ描くブラシとペンは、凍らせた 1 つを使い回す");

        var board = new MeterBoard();
        Check(board.Still && board.Shown("a") == 0, "柱: 初めは底で止まっている");
        board.Push(new Dictionary<string, float> { ["a"] = 0.5f, ["b"] = 0.2f });
        Check(!board.Still, "柱: 届いたら動き出す");
        board.Advance(1000);
        Check(board.Shown("a") == 0.5f && board.Shown("b") == 0.2f && board.Still, "柱: 上がる時はすぐ。着いたら止まる");
        board.Push(new Dictionary<string, float> { ["a"] = 0f, ["b"] = 0.9f });
        board.Advance(1050);
        Check(Near(board.Shown("a"), 0.5 - (50 * 0.0012)) && board.Shown("b") == 0.9f && !board.Still, $"柱: 下がる時は 1 ms に 0.0012: {board.Shown("a")}");
        board.Advance(9000);
        Check(Near(board.Shown("a"), 0.5 - (150 * 0.0012)), $"柱: 描き手が止まっていた後も、1 回に進むのは 100 ms まで: {board.Shown("a")}");
        for (var t = 9000; t <= 9500; t += 50)
        {
            board.Advance(t);
        }

        Check(board.Shown("a") == 0 && board.Still, "柱: 底まで下がったら止まる(描き直しも止める)");
        board.Push(new Dictionary<string, float> { ["a"] = 0.4f });
        Check(board.Shown("b") == 0, "柱: 消えた行の高さは持たない");
    }

    /// <summary>フェーダーの書きの間引き(端末の FaderThrottle と同じ決め)。</summary>
    private static void CheckThrottle()
    {
        var t = new FaderThrottle();
        Check(!t.Holding(0) && t.Release(0) is null && !t.Waiting, "間引き: 動かしていなければ何も書かず、手元の値も持たない");
        Check(t.Move(10, 1000) == 10 && t.Holding(1000), "間引き: 1 つ目はすぐ書く");
        Check(t.Move(20, 1020) is null && t.Move(30, 1049) is null && t.Waiting && t.Flush(1049) is null, "間引き: 50 ms の間に来た値はためる");
        Check(t.Flush(1050) == 30 && !t.Waiting && t.Flush(1100) is null, "間引き: 50 ms たったら、ためた最後の値だけを書く");
        Check(t.Move(40, 1100) == 40 && t.Move(41, 1110) is null && t.Release(1115) == 41 && !t.Waiting, "間引き: 離したら、待たずに最後の値を書く");
        Check(t.Holding(2114) && !t.Holding(2115), "間引き: 離して 1 秒は手元の値のまま");

        var k = new FaderThrottle();
        Check(k.Step(50, 0) == 50 && k.Step(52, 30) is null && k.Flush(50) == 52 && !k.Dragging && k.Holding(1029) && !k.Holding(1030), "間引き: キーの 1 押しも同じ間隔で書き、最後に動かしてから 1 秒は手元の値");
    }

    private static KeyEventArgs KeyArgs(Key key, RoutedEvent? e = null) => new(Keyboard.PrimaryDevice, new NoSource(), 0, key) { RoutedEvent = e ?? UIElement.KeyDownEvent };

    /// <summary>つまみの操作: 引く・溝を押す・キー・読み上げソフト。ホイールでは動かない。外から来た値は人の操作にしない。</summary>
    private static void CheckFader()
    {
        var f = new Fader { Width = 46, Height = 168 };
        f.Measure(new Size(200, 400));
        f.Arrange(new Rect(0, 0, 46, 168));
        var moved = new List<double>();
        var drops = 0;
        f.Moved += () => moved.Add(f.Value);
        f.Dropped += () => drops++;

        f.Follow(50);
        Check(f.Value == 50 && moved.Count == 0, "つまみ: 外から来た値へ付いて行く(人の操作にしない)");
        var y50 = f.CenterOf(50);
        f.Grab(y50 + 6); // つまみの端の方
        Check(f.Dragging && f.Value == 50 && moved.Count == 0, "つまみ: 触れただけでは跳ばない");
        f.DragTo(f.CenterOf(70) + 6);
        Check(f.Value == 70 && moved.SequenceEqual([70]), $"つまみ: 引いた分だけ動く(つかんだ所からのずれを保つ): {f.Value}");
        f.DragTo(-500);
        Check(f.Value == 100, "つまみ: 上の外へ出ても 100 で止まる");
        f.DragTo(900);
        Check(f.Value == 0, "つまみ: 下の外へ出ても 0 で止まる");
        f.LetGo();
        Check(!f.Dragging && drops == 1, "つまみ: 離した知らせは 1 回");
        f.LetGo();
        Check(drops == 1, "つまみ: もう離した後の知らせは無い");
        moved.Clear();
        f.Grab(f.CenterOf(80));
        Check(f.Value == 80 && moved.SequenceEqual([80]), $"溝: 押した所へつまみが動く: {f.Value}");
        f.DragTo(f.CenterOf(85));
        Check(f.Value == 85, "溝: 押したまま続けて引ける");
        f.LetGo();

        moved.Clear();
        (Key Key, double Want)[] keys = [(Key.Up, 87), (Key.Right, 89), (Key.Down, 87), (Key.Left, 85), (Key.PageUp, 95), (Key.PageDown, 85), (Key.End, 100), (Key.Home, 0)];
        foreach (var (key, want) in keys)
        {
            var e = KeyArgs(key);
            f.RaiseEvent(e);
            Check(e.Handled && f.Value == want, $"つまみ: {key} で {want}: {f.Value}");
        }

        Check(moved.Count == keys.Length, "つまみ: キーで動かしたのも人の操作");
        var tab = KeyArgs(Key.Tab);
        f.RaiseEvent(tab);
        Check(!tab.Handled, "つまみ: ほかのキーは取らない(Tab で次へ行ける)");

        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent };
        f.RaiseEvent(wheel);
        Check(!wheel.Handled && f.Value == 0, "つまみ: ホイールでは動かず、ページの巻きに渡す");

        var peer = UIElementAutomationPeer.CreatePeerForElement(f);
        var range = (IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue);
        moved.Clear();
        range.SetValue(33);
        Check(peer.GetAutomationControlType() == AutomationControlType.Slider && f.Value == 33 && moved.SequenceEqual([33]) && range is { Minimum: 0, Maximum: 100, SmallChange: 2, LargeChange: 10 },
            "つまみ: 読み上げソフトからはスライダーに見え、値を変えられる");
    }

    /// <summary>1 つの部品を、窓なしで並べる(中身の大きさのまま)。</summary>
    private static T Arranged<T>(T e, double width = double.PositiveInfinity, double height = double.PositiveInfinity)
        where T : FrameworkElement
    {
        e.Measure(new Size(width, height));
        e.Arrange(new Rect(0, 0, double.IsInfinity(width) ? e.DesiredSize.Width : width, double.IsInfinity(height) ? e.DesiredSize.Height : height));
        e.UpdateLayout();
        return e;
    }

    private static string NameOf(DependencyObject e) => AutomationProperties.GetName(e);

    /// <summary>「…」のメニューを開かずに(開くと窓ができる)、項目を押す。</summary>
    private static void Choose(ContextMenu menu, string text) =>
        menu.Items.Cast<MenuItem>().Single(i => (string)i.Header == text).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    /// <summary>チャンネル 1 本: 間引いて書く・触っている間は戻さない・消音・固定・動いていないアプリ・読み上げの名前・「…」。</summary>
    private static void CheckStrip()
    {
        var keep = MixerStrip.Clock;
        long now = 10_000;
        MixerStrip.Clock = () => now;
        try
        {
            var sets = new List<MixerSetMsg>();
            var row = new MixerAppRow("chrome.exe", "chrome", 30, false, true, false, false);
            var s = new MixerStrip(StripKind.App, row.Key);
            s.Write += sets.Add;
            s.Show(row, present: true, row.Key);
            Arranged(s);
            Check(s.ActualWidth == 104 && s.ActualHeight is > 300 and < 340 && s.Number.Text == "30" && s.Volume == 30 && sets.Count == 0, $"チャンネル: 幅 104・高さおよそ 320、読んだ音量を見せる(書かない): {s.ActualHeight}");

            // 引く: 50 ms に 1 回まで書き、読み直した値で戻さず、離したら最後の値を書く
            s.Fader.Grab(s.Fader.CenterOf(30));
            Check(s.Busy && sets.Count == 0, "チャンネル: 触れただけでは書かない(触っている印は立つ)");
            s.Show(row with { Volume = 90 }, present: true, row.Key);
            Check(s.Volume == 30, "チャンネル: 触れている間は、外で変わってもつまみを動かさない");
            s.Fader.DragTo(s.Fader.CenterOf(40));
            now += 10;
            s.Fader.DragTo(s.Fader.CenterOf(50));
            now += 10;
            s.Fader.DragTo(s.Fader.CenterOf(60));
            s.FlushVolume();
            Check(sets.SequenceEqual([new MixerSetMsg("chrome.exe", Volume: 40)]) && s.Number.Text == "60", $"チャンネル: 引いている間は 50 ms に 1 回まで書く(数字は手元の値): {string.Join(",", sets.Select(x => x.Volume))}");
            now += 30;
            s.FlushVolume();
            Check(sets.Count == 2 && sets[1].Volume == 60, "チャンネル: 引いたまま止まっても、ためた最後の値を書く");
            s.Show(row, present: true, row.Key);
            Check(s.Volume == 60, "チャンネル: 引いている間は、読み直した古い値で戻さない");
            now += 10;
            s.Fader.DragTo(s.Fader.CenterOf(61));
            s.Fader.LetGo();
            Check(sets.Count == 3 && sets[2] == new MixerSetMsg("chrome.exe", Volume: 61) && !s.Busy, "チャンネル: 離したら、待たずに最後の値を書く");
            now += 999;
            s.Show(row, present: true, row.Key);
            Check(s.Volume == 61, "チャンネル: 離して 1 秒は、読み直した値で戻さない");
            now += 1;
            s.Show(row with { Volume = 35 }, present: true, row.Key);
            Check(s.Volume == 35 && s.Number.Text == "35" && sets.Count == 3, "チャンネル: 1 秒たてば、外の音量に付いて行く(書き返さない)");

            // キー: 1 押しで書き、続けて押した間はためる
            now += 5000;
            s.Fader.RaiseEvent(KeyArgs(Key.Up));
            now += 20;
            s.Fader.RaiseEvent(KeyArgs(Key.Up));
            Check(sets.Count == 4 && sets[3].Volume == 37 && s.Volume == 39, "チャンネル: キーでも動いて書く");
            now += 30;
            s.FlushVolume();
            s.Show(row, present: true, row.Key);
            Check(sets.Count == 5 && sets[4].Volume == 39 && s.Volume == 39, "チャンネル: キーの最後の値も書き、しばらく戻さない");

            // 外で変わった音量へは滑る(値はすぐ、つまみの絵だけが追いかける)
            Check(Fader.Glide.TimeSpan.TotalMilliseconds == 180, "つまみ: 滑るのは 180 ms");
            s.Fader.Follow(80, glide: true);
            Check(s.Fader.Value == 80 && s.Fader.HasAnimatedProperties && s.Fader.Shown < 80, $"つまみ: 外で変わった音量へは滑る: {s.Fader.Shown}");
            s.Fader.Follow(10);
            Check(!s.Fader.HasAnimatedProperties && s.Fader.Shown == 10, "つまみ: 動きを切っている時は、すぐそこへ");
            s.Fader.Follow(80, glide: true);
            s.Fader.Grab(s.Fader.CenterOf(80));
            Check(!s.Fader.HasAnimatedProperties && s.Fader.Shown == 80 && s.Volume == 80, "つまみ: 滑っている途中でつかんだら、そこで止まる");
            s.Fader.LetGo();

            // 消音: 字でも分かる。書いてから 1 秒は、読み直した古い値で戻さない
            sets.Clear();
            now += 5000;
            Check(!s.Muted && s.MuteText.Text == Strings.Get("Mixer_Mute") && !s.Fader.Dim, "消音: 押す前は「消音」");
            UiaToggle(s.MuteKey);
            Check(s.Muted && sets.SequenceEqual([new MixerSetMsg("chrome.exe", Muted: true)]) && s.MuteText.Text == Strings.Get("Mixer_Muted") && s.Fader.Dim, "消音: 押すと消音だけを書き、「消音中」になる");
            now += 999;
            s.Show(row, present: true, row.Key);
            Check(s.Muted, "消音: 書いて 1 秒は、読み直した古い値で戻さない");
            now += 1;
            s.Show(row, present: true, row.Key);
            Check(!s.Muted && sets.Count == 1, "消音: 書けていなければ、本当の状態に戻る(書き返さない)");

            // 読み上げの名前・音を出していない・固定の印
            Check(NameOf(s.Fader) == Strings.Format("Mixer_VolumeOf", "chrome") && NameOf(s.MuteKey) == Strings.Format("Mixer_MuteOf", "chrome") && NameOf(s.MoreButton) == Strings.Format("Mixer_MoreOf", "chrome")
                && (string)s.NameText.ToolTip == "chrome\nchrome.exe", $"読み上げの名前とツールチップにアプリの名前: {NameOf(s.Fader)}");
            Check(s.ArtBox.Opacity == 1 && s.PinMark.Visibility != Visibility.Visible && s.Mark.Text == "C", "音を出しているアプリは濃く、絵が無ければ頭文字");
            s.Show(row with { Active = false, Pinned = true }, present: true, row.Key);
            Check(NameOf(s.Fader).Contains(Strings.Get("Mixer_Quiet"), StringComparison.Ordinal) && s.ArtBox.Opacity is < 1 and >= 0.5 && s.PinMark.Visibility == Visibility.Visible && s.Fader.IsEnabled,
                $"音を出していないアプリは少し薄く、読み上げの名前にも足す。固定の印: {NameOf(s.Fader)}");

            // 絵
            var png = SolidImage(new PngBitmapEncoder(), 96);
            var art = MixerDesk.Decode(png);
            s.Show(row, present: true, row.Key, art);
            Check(art is { IsFrozen: true } && s.ArtImage.Visibility == Visibility.Visible && ReferenceEquals(s.ArtImage.Source, art) && s.Disc.Visibility != Visibility.Visible && MixerDesk.Decode([1, 2, 3]) is null && MixerDesk.Decode(null) is null,
                "アプリの絵が取れたら絵、壊れた絵は無しと同じ");

            // 動いていないアプリ(固定しただけ): 動かせないが、「…」は押せる
            s.Show(new MixerAppRow("obs64.exe", "obs64", 0, false, false, true, false), present: false, "obs64.exe");
            Check(!s.Fader.IsEnabled && !s.MuteKey.IsEnabled && s.MoreButton.IsEnabled && s.Number.Text == Strings.Get("Mixer_NotRunning") && NameOf(s.Fader).Contains(Strings.Get("Mixer_NotRunning"), StringComparison.Ordinal),
                "動いていないアプリは音量と消音を動かせず、「動いていません」");

            // 「…」: 固定・外す・隠す
            var pins = new List<bool>();
            var hides = 0;
            s.PinChanged += pins.Add;
            s.HideChosen += () => hides++;
            Choose(s.BuildMenu(), Strings.Get("Mixer_Unpin"));
            s.Show(row, present: true, row.Key);
            Choose(s.BuildMenu(), Strings.Get("Mixer_Pin"));
            Choose(s.BuildMenu(), Strings.Get("Mixer_Hide"));
            Check(pins.SequenceEqual([false, true]) && hides == 1, "「…」から固定・外す・隠す");

            // 全体とマイク
            var master = new MixerStrip(StripKind.Master, MixerService.MasterKey);
            master.Show(new MixerAppRow(MixerService.MasterKey, "全体", 72, true, true, false, false), present: true, "Speakers");
            Arranged(master);
            Check(master.MoreButton.Visibility != Visibility.Visible && master.Number.Text == "72" && master.Muted && master.Mark.Text == Glyphs.Volume, "全体: 音量と消音だけ(「…」は無い)");
            var mic = new MixerStrip(StripKind.Mic, MixerService.MicKey);
            sets.Clear();
            mic.Write += sets.Add;
            mic.Show(new MixerAppRow(MixerService.MicKey, "マイク", 0, false, true, false, false), present: true, "");
            Arranged(mic);
            Check(mic.FaderRow.Visibility != Visibility.Visible && mic.Number.Visibility != Visibility.Visible && mic.MicText.Text == Strings.Get("Mixer_MicOn") && mic.ActualHeight == master.ActualHeight, "マイク: フェーダーは無く、入っているかを出す。高さは全体とそろう");
            UiaToggle(mic.MuteKey);
            Check(sets.SequenceEqual([new MixerSetMsg(MixerService.MicKey, Muted: true)]) && mic.MicText.Text == Strings.Get("Mixer_Muted") && mic.MicGlyph.Text == Glyphs.PanelIcons["micOff"], "マイク: 消音にすると、字と記号が変わる");

            // キーで来たらチャンネルを丸ごと見せる。押している間は流さない(指した所がずれて音量が跳ぶ)
            var rail = new StackPanel { Orientation = Orientation.Horizontal };
            var far = new MixerStrip(StripKind.App, "far.exe");
            rail.Children.Add(new Border { Width = 300 });
            rail.Children.Add(far);
            var scroll = Arranged(new ScrollViewer { Content = rail, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }, 200, 340);
            far.Fader.Grab(0);
            far.Fader.BringIntoView();
            scroll.UpdateLayout();
            Check(scroll.HorizontalOffset == 0, $"つまみを引いている間は、横に流さない: {scroll.HorizontalOffset}");
            far.Fader.LetGo();
            far.Fader.BringIntoView();
            scroll.UpdateLayout();
            Check(Near(scroll.HorizontalOffset, 204, 1), $"キーで来たら、チャンネルの右端まで見せる: {scroll.HorizontalOffset}");
        }
        finally
        {
            MixerStrip.Clock = keep;
        }
    }

    /// <summary>窓の代わりの入れ物: 中の部品が「見えている」ことになり(IsVisible・Loaded)、Tab の順も歩ける。OS の窓は作らない。</summary>
    private sealed class Headless : PresentationSource, IDisposable
    {
        private Visual? _root;

        public Headless(Visual root)
        {
            AddSource();
            RootVisual = root;
        }

        public override Visual RootVisual
        {
            get => _root!;
            set
            {
                var old = _root;
                _root = value;
                RootChanged(old, value);
            }
        }

        public override bool IsDisposed => _root is null;

        protected override CompositionTarget GetCompositionTargetCore() => null!;

        public void Dispose()
        {
            RootVisual = null!;
            RemoveSource();
        }
    }

    private static IInputElement? FocusedIn(DependencyObject e) => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(e));

    /// <summary>from の次から、Tab で止まる物を順に(窓が無いとキーのフォーカスは動かないので、論理のフォーカスで歩く)。Headless の中で使う。</summary>
    private static List<FrameworkElement> TabStops(FrameworkElement from, int most)
    {
        var scope = FocusManager.GetFocusScope(from);
        var stops = new List<FrameworkElement>();
        for (var at = from; stops.Count < most;)
        {
            FocusManager.SetFocusedElement(scope, null);
            at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            if (FocusManager.GetFocusedElement(scope) is not FrameworkElement next || stops.Contains(next))
            {
                break;
            }

            stops.Add(at = next);
        }

        return stops;
    }

    /// <summary>卓で動かした音量と消音が、音の口まで届く(別のスレッドから・間引いて・最後の値まで)。引いている間は戻されず、外の変化には付いて行く。</summary>
    private static void CheckDeskWrites(DataPaths paths)
    {
        long now = 100_000;
        MixerStrip.Clock = () => now;
        var f = new Fakes();
        var audio = new DeskAudio(Session("chrome.exe", 30), Session("discord.exe", 85), SystemSounds(40));
        WithDesk(paths, audio, f, new Settings(), (host, main) =>
        {
            var mv = main.View.MixerPage;
            void Read()
            {
                host.RefreshMixer();
                mv.Refresh();
            }

            mv.Refresh();
            Check(mv.NoDevicePanel.Visibility != Visibility.Visible, "卓: まだ音の口を読んでいない間は「再生デバイスがありません」と言わない");
            Read();
            Layout(main.View);
            MixerStrip chrome = StripOf(mv, "chrome.exe"), discord = StripOf(mv, "discord.exe");
            Check(Keys(mv).SequenceEqual(["chrome.exe", "discord.exe", "system"]) && mv.Master.Volume == 72 && discord.Volume == 85 && !mv.Mic.Muted && mv.MicSlot.Visibility == Visibility.Visible && audio.Writes.IsEmpty,
                "卓: 全体・アプリ・マイクに今の状態が出る(描くだけでは書かない)");

            // 10 ms に 1 ずつ引く: 書くのは 50 ms に 1 回まで、離したら最後の値
            chrome.Fader.Grab(chrome.Fader.CenterOf(30));
            for (var v = 31; v <= 48; v++)
            {
                chrome.Fader.DragTo(chrome.Fader.CenterOf(v));
                now += 10;
                WaitFor(() => audio.Writes.Count == ((v - 31) / 5) + 1);
            }

            audio.ChangeSession("s-chrome", x => x with { Volume = 0.05f });
            Read();
            Check(chrome.Volume == 48, $"卓: 引いている間は、読み直した値で戻さない: {chrome.Volume}");
            chrome.Fader.LetGo();
            Check(WaitFor(() => audio.Writes.LastOrDefault() == "s-chrome 48") && audio.Writes.SequenceEqual(["s-chrome 31", "s-chrome 36", "s-chrome 41", "s-chrome 46", "s-chrome 48"]) && !audio.WroteOnUi,
                $"卓: 引いた音量は 50 ms に 1 回まで、押した順に、最後の値まで音の口に届く(画面のスレッドでは書かない): {string.Join(", ", audio.Writes)}");

            now += 999;
            audio.ChangeSession("s-chrome", x => x with { Volume = 0.12f });
            Read();
            Check(chrome.Volume == 48, "卓: 離して 1 秒は戻さない");
            now += 1;
            audio.ChangeSession("s-discord", x => x with { Volume = 0.2f, Muted = true });
            audio.Change(x => x with { MasterVolume = 0.4f });
            Read();
            Check(chrome.Volume == 12 && discord is { Volume: 20, Muted: true } && mv.Master.Volume == 40 && audio.Writes.Count == 5, "卓: 外(Windows・端末・アプリ)で変わった音量と消音に付いて行き、書き返さない");

            // 音の口が遅くて書きが溜まったら、間の値は飛ばす(離した後に、音量が遅れて動き続けない)。最後の値は必ず書く
            now += 5000;
            audio.Writes.Clear();
            audio.Door.Reset();
            chrome.Fader.Grab(chrome.Fader.CenterOf(12));
            foreach (var v in new[] { 50, 60, 70, 80, 90 })
            {
                chrome.Fader.DragTo(chrome.Fader.CenterOf(v));
                now += 60;
                WaitFor(() => audio.Writes.Count == 1);
            }

            chrome.Fader.LetGo();
            audio.Door.Set();
            Check(WaitFor(() => audio.Writes.LastOrDefault() == "s-chrome 90") && audio.Writes.SequenceEqual(["s-chrome 50", "s-chrome 90"]), $"卓: 書きが溜まったら間の値を飛ばし、最後の値は必ず書く: {string.Join(", ", audio.Writes)}");

            // 全体・消音・マイク
            now += 5000;
            audio.Writes.Clear();
            mv.Master.Fader.RaiseEvent(KeyArgs(Key.PageDown));
            UiaToggle(mv.Master.MuteKey);
            UiaToggle(discord.MuteKey);
            Check(WaitFor(() => audio.Writes.Count == 3) && audio.Writes.SequenceEqual(["master 30", "master mute", "s-discord unmute"]), $"卓: 全体の音量と消音、アプリの消音を解く: {string.Join(", ", audio.Writes)}");
            UiaToggle(mv.Mic.MuteKey);
            Check(WaitFor(() => f.Mic.Muted == true) && audio.Writes.Count == 3, "卓: マイクの消音は録音デバイスだけに書く");
            now += 5000;
            Read();
            Check(mv.Master is { Volume: 30, Muted: true } && !discord.Muted && mv.Mic.Muted && mv.Mic.MicText.Text == Strings.Get("Mixer_Muted"), "卓: 書いた後に読み直しても、そのまま");
            f.Mic.SetMuted(false);
            Read();
            Check(!mv.Mic.Muted && mv.Mic.MicText.Text == Strings.Get("Mixer_MicOn"), "卓: マイクの消音も、外で変わったら付いて行く");
        });
    }

    /// <summary>並びが変わってもチャンネルを使い回す。触っている間は並べ替えず外さない。フォーカスは同じチャンネルに残り、消えたら隣へ。</summary>
    private static void CheckDeskOrder(DataPaths paths)
    {
        var audio = new DeskAudio(Session("chrome.exe", 30), Session("discord.exe", 85), Session("vlc.exe", 50), SystemSounds(40));
        WithDesk(paths, audio, new Fakes(), new Settings(), (host, main) =>
        {
            var mv = main.View.MixerPage;
            var stage = Stage(main);
            using var shown = new Headless(stage); // ここから、画面が自分で読み直す(200 ms ごと)
            Layout(stage);
            var scope = FocusManager.GetFocusScope(mv);
            bool Order(params string[] want) => WaitFor(() => Keys(mv).SequenceEqual(want));

            Check(Order("chrome.exe", "discord.exe", "vlc.exe", "system"), $"並び: 画面が見えたら自分で読む: {string.Join(",", Keys(mv))}");
            MixerStrip discord = StripOf(mv, "discord.exe"), vlc = StripOf(mv, "vlc.exe");
            FocusManager.SetFocusedElement(scope, discord.Fader);
            var flips = 0;
            discord.IsVisibleChanged += (_, _) => flips++;

            audio.Change(x => x with { Sessions = [.. x.Sessions, Session("aimp.exe", 10)] });
            mv.SetPinned("vlc.exe", true);
            Check(Order("vlc.exe", "aimp.exe", "chrome.exe", "discord.exe", "system") && ReferenceEquals(StripOf(mv, "vlc.exe"), vlc) && ReferenceEquals(StripOf(mv, "discord.exe"), discord),
                $"並び: 固定と新しいアプリで並びが替わっても、チャンネルを作り直さない: {string.Join(",", Keys(mv))}");
            Check(flips == 0 && FocusedIn(mv) == discord.Fader, "並び: フォーカスのあるチャンネルは、並べ替えの間も画面から外れない");

            discord.Fader.Grab(discord.Fader.CenterOf(85));
            audio.Change(x => x with { Sessions = [.. x.Sessions.Where(s => s.Id is not ("s-discord" or "s-chrome")), Session("abc.exe", 20)] });
            Check(Order("vlc.exe", "aimp.exe", "chrome.exe", "discord.exe", "system", "abc.exe") && flips == 0, $"並び: 引いている間は並べ替えず、終わったアプリも外さない(増えた物は後ろ): {string.Join(",", Keys(mv))}");
            discord.Fader.LetGo();
            Check(Order("vlc.exe", "abc.exe", "aimp.exe", "system"), $"並び: 離したら正しい並びに直り、終わったアプリは消える: {string.Join(",", Keys(mv))}");
            Check(FocusedIn(mv) == StripOf(mv, "system").Fader, "並び: フォーカスのあったチャンネルが消えたら、同じ所に来たチャンネルへ");

            // 固定したアプリが終わる: 残る(動かせないが、「…」で外せる)
            audio.Change(x => x with { Sessions = [.. x.Sessions.Where(s => s.Id != "s-vlc")] });
            Check(WaitFor(() => vlc.Number.Text == Strings.Get("Mixer_NotRunning")) && Keys(mv)[0] == "vlc.exe" && vlc.FirstStop == vlc.MoreButton, "並び: 固定したアプリが終わっても残り、フォーカスは「…」で受ける");

            // 隠す・戻す
            var aimp = StripOf(mv, "aimp.exe");
            FocusManager.SetFocusedElement(scope, aimp.MoreButton);
            Choose(aimp.BuildMenu(), Strings.Get("Mixer_Hide"));
            Check(Keys(mv).SequenceEqual(["vlc.exe", "abc.exe", "system"]) && host.Settings.MixerHidden is ["aimp.exe"] && FocusedIn(mv) == StripOf(mv, "system").Fader, "隠す: 「…」から隠すと卓から消え、フォーカスは隣へ");
            Layout(stage);
            var unhide = Descendants(mv.HiddenList).OfType<Button>().Single();
            Check(NameOf(unhide) == Strings.Format("Mixer_UnhideOf", "aimp"), $"隠す: 「戻す」の読み上げの名前にアプリの名前: {NameOf(unhide)}");
            Click(unhide);
            Check(Keys(mv).Contains("aimp.exe") && host.Settings.MixerHidden.Count == 0 && FocusedIn(mv) == StripOf(mv, "aimp.exe").Fader, "隠す: 「戻す」で卓に戻り、フォーカスはそのチャンネルへ");

            mv.SetPinned("vlc.exe", false);
            audio.Change(x => x with { Sessions = [] });
            Check(Order() && mv.EmptyPanel.Visibility == Visibility.Visible && FocusedIn(mv) == mv.Master.Fader, "並び: アプリが全部終わったら空の文、フォーカスは全体へ");
        });
    }

    /// <summary>出力先: 選ぶと切り替わる。失敗したら理由を出して本当の出力先へ戻る。読み直しで選びが変わっても切り替えを走らせない。</summary>
    private static void CheckDeskOutputs(DataPaths paths)
    {
        long now = 100_000;
        MixerStrip.Clock = () => now;
        var audio = new DeskAudio(Session("chrome.exe", 30));
        WithDesk(paths, audio, new Fakes(), new Settings(), (host, main) =>
        {
            var mv = main.View.MixerPage;
            string a = MixerService.OutputMark("dev-a"), b = MixerService.OutputMark("dev-b"), c = MixerService.OutputMark("dev-c");
            void Read()
            {
                host.RefreshMixer();
                mv.Refresh();
            }

            Read();
            Layout(main.View);
            Check(mv.OutputPanel.Visibility == Visibility.Visible && Tags(mv.OutputBox).SequenceEqual([a, b, c]) && TagOf(mv.OutputBox) == a && ComboText(mv.OutputBox, 1) == "Headphones (USB DAC)" && audio.Writes.IsEmpty,
                "出力先: 使えるデバイスの名前が並び、今の物が選んである(切り替えは走らない)");
            Pick(mv.OutputBox, b);
            Check(WaitFor(() => audio.Default == "dev-b") && !audio.WroteOnUi, "出力先: 選ぶと、既定の再生デバイスが替わる(画面のスレッドでは呼ばない)");
            Linger(200); // 結果が画面に戻るまで
            Read();
            Read();
            Check(TagOf(mv.OutputBox) == b && audio.Writes.SequenceEqual(["default dev-b"]) && mv.QuickError.Visibility != Visibility.Visible, $"出力先: 読み直しても切り替えは 1 回だけ: {string.Join(", ", audio.Writes)}");
            audio.Change(x => x with { DeviceId = "dev-c", DeviceName = "TV (NVIDIA High Definition Audio)" });
            Read();
            Check(TagOf(mv.OutputBox) == c && audio.Writes.Count == 1, "出力先: Windows の側で替わったら、選びだけが付いて行く(切り替えを走らせない)");

            // 失敗: 理由を出し、選びは本当の出力先へ
            audio.Broken = "dev-a";
            Pick(mv.OutputBox, a);
            Check(WaitFor(() => mv.QuickError.Visibility == Visibility.Visible) && mv.QuickError.Text == Strings.Get("Mixer_PresetWriteFailed") && TagOf(mv.OutputBox) == c && audio.Default == "dev-c" && audio.Writes.Count == 2,
                $"出力先: 切り替えられなければ理由を出し、選びは元へ戻る(戻す時に切り替えを走らせない): {mv.QuickError.Text}");
            Await(mv.SetOutputAsync(b));
            Check(mv.QuickError.Visibility != Visibility.Visible && TagOf(mv.OutputBox) == b, "出力先: 次に切り替えられたら、前の理由は消える");
            audio.Devices = [.. audio.Devices.Where(d => d.Id != "dev-c")];
            Pick(mv.OutputBox, c); // 一覧は 5 秒ごとにしか読まないので、抜いた直後はまだ選べる
            Check(WaitFor(() => mv.QuickError.Text == Strings.Get("Mixer_PresetNotFound")) && TagOf(mv.OutputBox) == b && Tags(mv.OutputBox).SequenceEqual([a, b]), "出力先: 抜いた直後の物を選んだら「見つかりません」で、一覧からも消える");

            // 遅い切り替えの間に、続けて選び直す: 1 つ目の失敗は一瞬も見せず、最後の結果だけ
            var texts = new List<string>();
            void Note(object? sender, EventArgs e) => texts.Add(mv.QuickError.Text);
            var watch = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
            watch.AddValueChanged(mv.QuickError, Note);
            audio.Writes.Clear();
            audio.Door.Reset();
            Pick(mv.OutputBox, a);
            Pick(mv.OutputBox, b);
            Check(TagOf(mv.OutputBox) == b, "出力先: 切り替えの途中でも、選び直せる");
            Check(WaitFor(() => audio.Writes.Count == 1), "出力先: 1 つ目の切り替えの途中");
            var from = Environment.TickCount64;
            mv.Refresh();
            mv.PresetNameBox.Text = "途中";
            Check(!mv.SaveButton.IsEnabled && !mv.SavePreset() && host.Settings.MixerPresets.Count == 0, "出力先: 切り替えの途中は、今の音量を保存できない(読むと画面が止まる)");
            Check(Environment.TickCount64 - from < 2000, $"出力先: 切り替えの途中に描き直しや保存が来ても、画面は待たされない: {Environment.TickCount64 - from} ms");
            audio.Door.Set();
            Check(WaitFor(() => audio.Writes.Count == 2 && mv.QuickError.Visibility != Visibility.Visible) && audio.Writes.SequenceEqual(["default dev-a", "default dev-b"]) && TagOf(mv.OutputBox) == b && texts is [""],
                $"出力先: 続けて選んだら順に切り替え、最後の物の結果だけを見せる: {string.Join(", ", audio.Writes)} / {string.Join(" | ", texts)}");
            watch.RemoveValueChanged(mv.QuickError, Note);
            Check(mv.SaveButton.IsEnabled, "出力先: 切り替えが済んだら、また保存できる");
            mv.PresetNameBox.Clear();

            // 切り替えの前に動かした音量は、後で同じつまみを動かしても飛ばさない(前の出力先に入らなくなる)
            audio.Broken = null;
            audio.Writes.Clear();
            audio.Door.Reset();
            Pick(mv.OutputBox, a);
            mv.Master.Fader.RaiseEvent(KeyArgs(Key.Home));
            now += 1000;
            Pick(mv.OutputBox, b);
            mv.Master.Fader.RaiseEvent(KeyArgs(Key.End));
            audio.Door.Set();
            Check(WaitFor(() => audio.Writes.LastOrDefault() == "master 100") && audio.Writes.SequenceEqual(["default dev-a", "master 0", "default dev-b", "master 100"]), $"出力先: 切り替えの前に動かした音量は前の出力先へ、後の分は新しい方へ: {string.Join(", ", audio.Writes)}");
            Linger(200);

            audio.Change(_ => AudioSnapshot.None);
            audio.Devices = [];
            Read();
            Check(mv.OutputPanel.Visibility != Visibility.Visible && mv.NoDevicePanel.Visibility == Visibility.Visible && mv.MicSlot.Visibility == Visibility.Visible && Near(mv.Shelf.RowDefinitions[0].MinHeight, 53),
                "出力先: デバイスが無ければ選びも出さない(マイクは動かせる)");
        });
    }

    /// <summary>しばらく、画面の時計と知らせを回し続ける(「何も起きない」ことを見る前に)。</summary>
    private static void Linger(int ms)
    {
        var until = Environment.TickCount64 + ms;
        WaitFor(() => Environment.TickCount64 >= until);
    }

    private static List<DependencyObject> Descendants(DependencyObject root)
    {
        var all = new List<DependencyObject>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            all.Add(child);
            all.AddRange(Descendants(child));
        }

        return all;
    }

    private static bool Same(MixerPreset x, MixerPreset y) =>
        (x.Id, x.Name, x.DeviceId, x.DeviceName, x.MasterVolume, x.MasterMuted) == (y.Id, y.Name, y.DeviceId, y.DeviceName, y.MasterVolume, y.MasterMuted) && x.Apps.SequenceEqual(y.Apps);

    /// <summary>上書きと消すの「元に戻す」: 同じ札に出て、時間で下がる。中身・並び・使用中だった物まで戻り、その後の読み直しで Core が書き戻さない。</summary>
    private static void CheckDeskUndo(DataPaths paths)
    {
        MixerPreset a = FakePreset("a", "机", "dev-a", "Speakers (Realtek Audio)", 1), b = FakePreset("b", "夜", "dev-b", "Headphones (USB DAC)", 3), c = FakePreset("c", "映画", "dev-c", "TV", 2);
        var audio = new DeskAudio(Session("chrome.exe", 30), Session("discord.exe", 85));
        WithDesk(paths, audio, new Fakes(), new Settings { MixerPresets = [a, b, c], MixerCurrentPreset = "a" }, (host, main) =>
        {
            var mv = main.View.MixerPage;
            var stage = Stage(main); // 窓の中だと「窓が前に無い」になり、フォーカスを動かさない
            var scope = FocusManager.GetFocusScope(mv);
            void Read(int times = 1)
            {
                for (var i = 0; i < times; i++)
                {
                    host.RefreshMixer();
                }

                Pump();
                mv.Refresh();
            }

            MixerPreset Saved(string id) => host.Settings.MixerPresets.Single(p => p.Id == id);
            MixerPresetRow Card(string id) => mv.PresetList.Items.Cast<MixerPresetRow>().Single(r => r.Id == id);
            FrameworkElement Part(string id, string name) => (FrameworkElement)mv.PartOf(Card(id), name)!;
            string Ids() => string.Join(",", host.Settings.MixerPresets.Select(p => p.Id));
            string Shown() => string.Join(",", mv.PresetList.Items.Cast<MixerPresetRow>().Select(r => r.Deleted ? $"({r.Id})" : r.Id));

            double Tall(string id) // 札が要る高さ(並んだ高さは、同じ段の隣の札に引き伸ばされる)
            {
                Layout(stage);
                return Part(id, "Card").DesiredSize.Height;
            }

            MixerView.UndoFor = TimeSpan.FromMinutes(1);
            Read(3);
            var height = Tall("b");
            Check(Tall("a") == height && height > 80, $"札: 「使用中」の印があっても高さは同じ: {height}");
            Check(Shown() == "a,b,c" && Card("a").Current && Part("b", "ApplyButton").IsVisible == Part("b", "UndoButton").IsVisible && Part("b", "UndoButton").Visibility != Visibility.Visible, "札: 3 枚。「元に戻す」はまだ無い");

            // 上書き → 元に戻す
            Choose(mv.BuildPresetMenu("b"), Strings.Get("Mixer_PresetOverwrite"));
            Layout(stage);
            Check(Saved("b") is { MasterVolume: 72, DeviceId: "dev-a", Name: "夜" } && host.Settings.MixerCurrentPreset == "b" && Card("b") is { Current: true, CanUndo: true, StatusError: false } && Card("b").Status == Strings.Get("Mixer_PresetOverwritten")
                && Part("b", "UndoButton").Visibility == Visibility.Visible && Part("b", "ApplyButton").Visibility != Visibility.Visible && Part("b", "MoreButton").Visibility == Visibility.Visible,
                "上書き: 今の音量になり、同じ札の「当てる」の所に「元に戻す」が出る");
            Check(Tall("b") == height, $"上書き: 札の高さは変わらない(下の物が動かない): {height} → {Tall("b")}");
            Click((Button)Part("b", "UndoButton"));
            Check(Same(Saved("b"), b) && host.Settings.MixerCurrentPreset == "a" && Card("a").Current && !Card("b").CanUndo && Card("b").Status == Strings.Get("Mixer_PutBack") && Part("b", "ApplyButton").Visibility == Visibility.Visible,
                $"上書き: 「元に戻す」で中身と、使用中だった物が戻る: {Saved("b").MasterVolume}/{host.Settings.MixerCurrentPreset}");
            audio.Change(x => x with { MasterVolume = 0.5f });
            Check(WaitFor(() => { Read(); return Saved("a").MasterVolume == 50; }) && Same(Saved("b"), b), "上書き: 戻した後に音量を変えても、戻した物へは書き戻されない(使用中の物だけに保存される)");

            // 2 度上書き・間に名前を変えた
            Check(mv.OverwritePreset("b"), "上書き 1 回目");
            audio.Change(x => x with { MasterVolume = 0.1f });
            Check(mv.OverwritePreset("b") && Saved("b").MasterVolume == 10, "上書き 2 回目");
            mv.BeginRename("b");
            Check(Tall("b") == height, $"名前: 変えている間も札の高さは同じ: {height} → {Tall("b")}");
            Card("b").NewName = "夜 2";
            Check(mv.CommitRename() && Card("b") is { CanUndo: true, Name: "夜 2" }, "上書きの後に名前を変えても、まだ戻せる");
            Check(mv.RestorePreset("b") && Same(Saved("b"), b with { Name = "夜 2" }) && !mv.RestorePreset("b"), "上書き: 続けて上書きした時は最初の中身へ。名前は今の物のまま。戻せるのは 1 回");
            Await(host.ApplySettingsAsync(s => s with { MixerPresets = [a, b, c] }));
            Read();

            // 消す → 元に戻す
            FocusManager.SetFocusedElement(scope, Part("b", "MoreButton"));
            Choose(mv.BuildPresetMenu("b"), Strings.Get("Mixer_PresetDelete"));
            Layout(stage);
            Check(Ids() == "a,c" && Shown() == "a,(b),c" && Card("b").Status == Strings.Format("Mixer_Deleted", "夜") && Part("b", "GoneText").Visibility == Visibility.Visible && Part("b", "Live").Visibility != Visibility.Visible
                && Part("b", "MoreButton").Visibility != Visibility.Visible, $"消す: 設定から消え、同じ所に「消しました」と「元に戻す」だけが残る: {Shown()}");
            Check(Tall("b") == height, $"消す: 札の高さは同じ: {height} → {Tall("b")}");
            Check(FocusedIn(mv) == Part("b", "UndoButton"), "消す: フォーカスは「元に戻す」へ");
            Click((Button)Part("b", "UndoButton"));
            Check(Ids() == "a,b,c" && Shown() == "a,b,c" && Same(Saved("b"), b) && Card("b").Status == Strings.Get("Mixer_PutBack") && FocusedIn(mv) == Part("b", "MoreButton"), "消す: 「元に戻す」で元の並びへ戻り、フォーカスは同じ札の「…」へ");
            mv.DeletePreset("a");
            mv.DeletePreset("b");
            Check(Shown() == "(a),(b),c" && mv.RestorePreset("b") && Ids() == "b,c" && mv.RestorePreset("a") && Ids() == "a,b,c", $"消す: 続けて消しても、それぞれ元の所へ戻せる: {Ids()}");

            // 使用中の物を消す → 戻すと、また使用中
            Read(2);
            Check(Card("a").Current, "使用中は a");
            mv.DeletePreset("a");
            Read(2);
            Check(WaitFor(() => host.Settings.MixerCurrentPreset.Length == 0) && host.Mixer!.Current.CurrentPreset is null, "使用中の物を消すと、使用中は無しになる");
            Check(mv.RestorePreset("a") && WaitFor(() => host.Settings.MixerCurrentPreset == "a"), "戻すと、また使用中になる");
            Read();
            Check(Card("a").Current, "札の印も戻る");

            // 使用中の物が無い所から当てて消し、音量を当てる前へ戻してから、消した物も戻す: 使用中にはしない(今の音量が、戻した中身へ書き戻される)
            host.Mixer!.SetCurrent(new MixerPreset());
            audio.Change(x => x with { MasterVolume = 0.11f });
            var gone = Saved("a");
            Check(host.Mixer.ApplyPreset(gone) is null && WaitFor(() => host.Settings.MixerCurrentPreset == "a"), "当てる");
            mv.DeletePreset("a");
            Read();
            Check(host.Mixer.Undo() is null && mv.RestorePreset("a"), "音量を戻し、消した物も戻す");
            Linger(300);
            Read(2);
            Check(Same(Saved("a"), gone) && host.Settings.MixerCurrentPreset.Length == 0 && !Card("a").Current, $"戻した中身は変わらず、使用中にもならない: {Saved("a").MasterVolume}/{host.Settings.MixerCurrentPreset}");

            // 8 個: 消した所に新しく保存したら、もう戻せない(理由を出す)。1 つ空ければ戻せる
            Await(host.ApplySettingsAsync(s => s with { MixerPresets = [a, b, c, .. Enumerable.Range(4, 5).Select(i => FakePreset($"p{i}", $"p{i}", "dev-b", "Headphones (USB DAC)", 1))] }));
            Read();
            mv.DeletePreset("p8");
            Click(mv.SaveOpenButton);
            mv.PresetNameBox.Text = "新しい";
            Check(mv.SavePreset() && WaitFor(() => host.Settings.MixerPresets.Count == 8), "消した所に、新しく保存する");
            Check(!mv.RestorePreset("p8") && host.Settings.MixerPresets.Count == 8 && Card("p8") is { StatusError: true, CanUndo: true } && Card("p8").Status == Strings.Format("Mixer_PresetFull", MixerPresetLimits.MaxPresets)
                && ((TextBlock)Part("p8", "GoneText")).Foreground == mv.TryFindResource("DangerBrush"), $"8 個ある時は戻さず、理由を赤で出す: {Card("p8").Status}");
            mv.DeletePreset("p7");
            Check(mv.RestorePreset("p8") && Ids().Contains("p8", StringComparison.Ordinal) && host.Settings.MixerPresets.Count == 8, "1 つ消して空けたら戻せる");

            // 時間がたつと下がる
            MixerView.UndoFor = TimeSpan.FromMilliseconds(40);
            Check(mv.OverwritePreset("c") && Card("c").CanUndo && WaitFor(() => !Card("c").CanUndo) && Saved("c").DeviceId == "dev-a" && Card("c").Status.Length == 0 && !mv.RestorePreset("c"), "上書き: しばらくすると「元に戻す」が下がる(中身は上書きしたまま)");
            mv.DeletePreset("c");
            Check(Card("c").Deleted && WaitFor(() => mv.PresetList.Items.Cast<MixerPresetRow>().All(r => r.Id != "c")) && host.Settings.MixerPresets.All(p => p.Id != "c"), "消す: しばらくすると札ごと消える");

            // 当てている途中(Core が鍵を持ったまま、音の口を待っている)に描き直しが来ても、画面は待たされない
            audio.Writes.Clear();
            audio.Door.Reset();
            var applying = mv.ApplyPresetAsync("a");
            Check(WaitFor(() => audio.Writes.Count == 1), "当てる: 音の口を待っている途中");
            var waited = Environment.TickCount64;
            mv.Refresh();
            waited = Environment.TickCount64 - waited;
            audio.Door.Set();
            Await(applying);
            Check(waited < 2000 && Card("a").Status == Strings.Get("Mixer_PresetApplied"), $"当てる: 途中に描き直しが来ても、画面は待たされない: {waited} ms");
        });
    }

    /// <summary>音の高さと読み直しは、画面が見えている間だけ。離れたら口を閉じる。</summary>
    private static void CheckDeskMeters(DataPaths paths)
    {
        var audio = new DeskAudio(Session("chrome.exe", 30), Session("discord.exe", 85, muted: true), SystemSounds(40))
        {
            Peaks = new Dictionary<string, float> { [""] = 1f, ["s-chrome"] = 1f, ["s-discord"] = 1f },
        };
        WithDesk(paths, audio, new Fakes(), new Settings(), (host, main) =>
        {
            var view = main.View;
            var mv = view.MixerPage;
            var stage = Stage(main);
            Layout(stage);
            Pump();
            Check(audio is { Opened: 0, Reads: 0 }, "柱: 画面が見えていない間は、音の口を開かず、読まない");
            using (new Headless(stage))
            {
                Check(WaitFor(() => mv.Strips.Any() && StripOf(mv, "chrome.exe").Levels.Lit > 0) && audio.Opened == 1, "柱: 見え始めたら、読んで動き出す");
                var chrome = StripOf(mv, "chrome.exe");
                Check(chrome.Levels.Lit == LevelMeter.LitOf(Meter.Height(1f, 30)) && mv.Master.Levels.Lit == LevelMeter.LitOf(Meter.Height(1f, 72)) && StripOf(mv, "discord.exe").Levels.Lit == 0 && StripOf(mv, "system").Levels.Lit == 0,
                    $"柱: 高さはピーク × 音量。消音中は底: {chrome.Levels.Lit}/{mv.Master.Levels.Lit}");
                audio.Peaks = new Dictionary<string, float>();
                Check(WaitFor(() => mv.Master.Levels.Lit == 0 && chrome.Levels.Lit == 0), "柱: 音が止まったら底まで下がる");

                view.ShowSection(MainView.SafetySection);
                Check(WaitFor(() => audio.Closed == 1), "柱: 別の画面へ移ったら、音の口を閉じる");
                Linger(250); // 走っていた読みが終わるまで
                var reads = audio.Reads;
                Linger(700);
                Check(audio.Reads == reads && audio.Opened == 1, $"柱: 離れている間は、音量の読み直しも止まる: {audio.Reads - reads}");

                audio.Peaks = new Dictionary<string, float> { [""] = 1f };
                view.ShowSection(MainView.MixerSection);
                Check(WaitFor(() => mv.Master.Levels.Lit > 0) && audio.Opened == 2, "柱: 戻ったら、また開いて動く");
                view.ShowSection(MainView.SafetySection);
                Check(mv.Master.Levels.Lit == 0, "柱: 離れた時に底へ(戻って来た時に前の高さから始めない)");
                view.ShowSection(MainView.MixerSection);
                Linger(300);
                var peakReads = audio.PeakReads;
                Linger(1000);
                peakReads = audio.PeakReads - peakReads;
                Check(mv.Master.Levels.Lit > 0 && audio.Opened - audio.Closed == 1 && peakReads is >= 1 and <= 5, $"柱: 動きを切っている間は 1 秒に 4 回だけ。すぐ離れて戻っても、読む回しは 1 本: {peakReads} 回");
            }

            Check(WaitFor(() => audio.Closed == audio.Opened), "柱: 窓を隠したら、音の口を閉じる");

            // なめらかに動かす時: 上がりはすぐ、下がりは描き直しの時計が進める。着いたら時計も止まる
            mv.PushPeaks(new Dictionary<string, float> { [MixerService.MasterKey] = 1f }, smooth: true);
            var top = mv.Master.Levels.Lit;
            Check(top > 0 && !mv.Falling, "柱: 上がる時はすぐ着いて、描き直しの時計は止まっている");
            mv.PushPeaks(null, smooth: true);
            Check(mv.Falling && mv.Master.Levels.Lit > 0, "柱: 下がる時は、少しずつ");
            Check(WaitFor(() => !mv.Falling) && mv.Master.Levels.Lit == 0, "柱: 底に着いたら、描き直しの時計を止める");
        });
    }

    /// <summary>キーボードだけの操作と、読み上げの名前。Tab の順・Enter と Esc・車輪・棚の段・スイッチ。</summary>
    private static void CheckDeskKeys(DataPaths paths)
    {
        MixerPreset a = FakePreset("a", "机", "dev-a", "Speakers (Realtek Audio)", 1), b = FakePreset("b", "夜", "dev-b", "Headphones (USB DAC)", 3);
        var audio = new DeskAudio(Session("chrome.exe", 30), Session("game.exe", 45));
        var settings = new Settings { MixerPresets = [a, b], MixerCurrentPreset = "a", MixerPinned = ["obs64.exe"], MixerHidden = ["game.exe"] };

        // 窓の中のまま: 文字の欄の Esc は、窓が先に受けて欄を離れる。それでも欄が閉じ、窓はしまわない
        WithDesk(paths, audio, new Fakes(), settings, (host, main) =>
        {
            var mv = main.View.MixerPage;
            host.RefreshMixer();
            mv.Refresh();
            Layout(main.View);
            void Escape(TextBox box)
            {
                FocusManager.SetFocusedElement(FocusManager.GetFocusScope(mv), box);
                box.RaiseEvent(KeyArgs(Key.Escape, UIElement.PreviewKeyDownEvent));
            }

            Click(mv.SaveOpenButton);
            mv.PresetNameBox.Text = "途中";
            Escape(mv.PresetNameBox);
            Check(mv.SavePanel.Visibility != Visibility.Visible && mv.PresetNameBox.Text.Length == 0 && main.Visibility == Visibility.Collapsed, "Esc: 窓が先に受けても、保存の欄が閉じる(窓はしまわない)");
            mv.BeginRename("b");
            Cards(mv)[1].NewName = "夜中";
            Escape((TextBox)mv.PartOf(Cards(mv)[1], "RenameBox")!);
            Check(Cards(mv)[1] is { Renaming: false, Name: "夜" } && main.Visibility == Visibility.Collapsed, "Esc: 窓が先に受けても、名前の変更をやめる(窓はしまわない)");
        });

        // 欄の Enter・Esc と、フォーカスの行き先
        audio = new DeskAudio(Session("chrome.exe", 30), Session("game.exe", 45));
        WithDesk(paths, audio, new Fakes(), settings, (host, main) =>
        {
            var mv = main.View.MixerPage;
            var stage = Stage(main);
            host.RefreshMixer();
            mv.Refresh();
            Layout(stage);
            static void Press(UIElement at, Key key)
            {
                at.RaiseEvent(KeyArgs(key, UIElement.PreviewKeyDownEvent));
                at.RaiseEvent(KeyArgs(key));
            }

            Click(mv.SaveOpenButton);
            Check(mv.SavePanel.Visibility == Visibility.Visible && FocusedIn(mv) == mv.PresetNameBox, "保存: 「今の音量を保存…」で名前の欄が開き、すぐ打てる");
            mv.PresetNameBox.Text = "途中";
            Press(mv.PresetNameBox, Key.Escape);
            Check(mv.SavePanel.Visibility != Visibility.Visible && mv.PresetNameBox.Text.Length == 0 && FocusedIn(mv) == mv.SaveOpenButton, "保存: Esc で欄を閉じ、フォーカスは押したボタンへ戻る");
            Click(mv.SaveOpenButton);
            mv.PresetNameBox.Text = "映画";
            Press(mv.PresetNameBox, Key.Enter);
            Check(WaitFor(() => host.Settings.MixerPresets.Count == 3) && mv.SavePanel.Visibility != Visibility.Visible && FocusedIn(mv) == mv.SaveOpenButton && mv.QuickStatus.Text == Strings.Format("Mixer_Saved", "映画"), "保存: Enter で保存して閉じる");

            Layout(stage);
            var card = Cards(mv)[1];
            Choose(mv.BuildPresetMenu("b"), Strings.Get("Mixer_PresetRename"));
            var box = (TextBox)mv.PartOf(card, "RenameBox")!;
            Check(FocusedIn(mv) == box && box.SelectedText == "夜", "名前: 「名前を変える」で欄に入り、全部選んである");
            box.Text = "夜中";
            Press(box, Key.Escape);
            Check(!card.Renaming && card.Name == "夜" && FocusedIn(mv) == mv.PartOf(card, "MoreButton"), "名前: Esc でやめ、フォーカスは「…」へ戻る");
            mv.BeginRename("b");
            box.Text = "夜中";
            Press(box, Key.Enter);
            Check(WaitFor(() => host.Settings.MixerPresets[1].Name == "夜中") && !card.Renaming && FocusedIn(mv) == mv.PartOf(card, "MoreButton"), "名前: Enter で変わる");

            UiaToggle(mv.AutoCheck);
            Check(WaitFor(() => host.Settings.MixerAutoPreset), "自動で当てる: 読み上げソフトの切り替えでも設定に入る");
            UiaToggle(mv.AutoCheck);
            Check(WaitFor(() => !host.Settings.MixerAutoPreset), "自動で当てる: 切る");
        });

        // 見えている形: Tab の順・名前・車輪・幅
        audio = new DeskAudio(Session("chrome.exe", 30), Session("game.exe", 45));
        WithDesk(paths, audio, new Fakes(), settings, (host, main) =>
        {
            var mv = main.View.MixerPage;
            var stage = Stage(main);
            host.RefreshMixer();
            mv.Refresh();
            using var shown = new Headless(stage);
            Await(mv.ApplyPresetAsync("a")); // 「元に戻す」が棚に出た形
            Click(mv.SaveOpenButton);
            mv.PresetNameBox.Text = "x";
            Layout(stage);
            MixerStrip chrome = StripOf(mv, "chrome.exe"), obs = StripOf(mv, "obs64.exe");
            var cards = Cards(mv);
            var stops = TabStops(mv.OutputBox, 40);
            List<object?> want =
            [
                mv.QuickBox, mv.QuickApply, mv.QuickUndo, mv.SaveOpenButton, mv.PresetNameBox, mv.SaveButton, mv.SaveCancel,
                mv.Master.Fader, mv.Master.MuteKey, obs.MoreButton, chrome.Fader, chrome.MuteKey, chrome.MoreButton, mv.Mic.MuteKey,
                mv.PartOf(cards[0], "ApplyButton"), mv.PartOf(cards[0], "MoreButton"), mv.PartOf(cards[1], "ApplyButton"), mv.PartOf(cards[1], "MoreButton"), mv.AutoCheck,
                Descendants(mv.HiddenList).OfType<Button>().Single(),
            ];
            Check(stops.Take(want.Count).SequenceEqual(want), $"Tab: 棚 → 全体 → アプリ → マイク → 札 → スイッチ → 隠した物の順に、全部の物で止まる: {string.Join(" / ", stops.Select(x => $"{x.Name}:{NameOf(x)}"))}");

            AutomationControlType[] pressable = [AutomationControlType.Button, AutomationControlType.CheckBox, AutomationControlType.Slider, AutomationControlType.ComboBox, AutomationControlType.Edit];
            var named = Peers(UIElementAutomationPeer.CreatePeerForElement(mv)).Where(x => pressable.Contains(x.GetAutomationControlType()) && x is not UIElementAutomationPeer { Owner: RepeatButton }).ToList(); // 巻き帯の余白は除く
            var nameless = named.Where(x => !x.GetName().Any(char.IsLetterOrDigit)).Select(x => (x as UIElementAutomationPeer)?.Owner).ToList(); // 「…」の記号だけの物は、名前が無いのと同じ
            Check(named.Count >= want.Count && nameless.Count == 0, $"読み上げ: 触れる物に全部、名前がある(全部で {named.Count}): {string.Join(", ", nameless.Select(x => (x as FrameworkElement)?.Name))}");
            Check(NameOf(mv.PartOf(cards[1], "ApplyButton")!).Contains("夜", StringComparison.Ordinal) && NameOf(mv.PartOf(cards[1], "MoreButton")!).Contains("夜", StringComparison.Ordinal), "読み上げ: 札のボタンの名前に、プリセットの名前");

            // 車輪: 卓の上でも音量は動かず、ページが流れる
            Arranged(stage, NarrowW, 560);
            var page = (ScrollViewer)mv.Content;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            chrome.Fader.RaiseEvent(wheel);
            stage.UpdateLayout();
            Check(wheel.Handled && page.VerticalOffset > 0 && chrome.Volume == 30, $"車輪: 卓の上でもページが流れ、音量は動かない: {page.VerticalOffset}");

            // 棚の段: 狭ければプリセットの組が 2 段目。どちらの幅でも、棚からはみ出さない
            foreach (var width in new[] { NarrowW, W })
            {
                Arranged(stage, width, 900);
                stage.UpdateLayout();
                Rect Place(FrameworkElement e) => e.TransformToAncestor(mv.Shelf).TransformBounds(new Rect(e.RenderSize));
                bool Inside(FrameworkElement e) => Place(e) is var r && r.Left >= -0.5 && r.Right <= mv.Shelf.ActualWidth + 0.5;
                Check(Near(Place(mv.OutputBox).Bottom, Place(mv.SaveOpenButton).Bottom) && Near(Place(mv.QuickBox).Bottom, Place(mv.QuickApply).Bottom) && Near(Place(mv.QuickBox).Bottom, Place(mv.SaveOpenButton).Bottom) == (width == W),
                    $"棚: 同じ段の物は下がそろう(幅 {width}): {Place(mv.OutputBox).Bottom} / {Place(mv.QuickBox).Bottom} / {Place(mv.SaveOpenButton).Bottom}");
                Check(Grid.GetRow(mv.QuickPanel) == (width == W ? 0 : 1) && Inside(mv.OutputPanel) && Inside(mv.QuickPanel) && Inside(mv.QuickUndo) && Inside(mv.SaveOpenButton) && mv.QuickBox.ActualWidth > 100,
                    $"棚: 幅 {width} で {(width == W ? 1 : 2)} 段、はみ出さない(選びの幅 {mv.QuickBox.ActualWidth})");
            }

            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(mv), mv.QuickUndo);
            Await(mv.UndoAsync());
            Check(mv.QuickUndo.Visibility != Visibility.Visible && FocusedIn(mv) == mv.QuickBox, "棚: 「元に戻す」は押すと消えるので、フォーカスは隣の選びへ");
        });
    }

    /// <summary>ミキサーの卓の写真。作り物の値だけ(本物の音の口には触らない)。</summary>
    private static void MixerDeskShots(string lang, string outDir)
    {
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        var ja = lang == "ja";

        // チャンネルの見本: 全体・鳴っている・消音・音なし・絵と固定・動いていない・長い名前・システム音・マイク 2 つ
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        void Add(StripKind kind, string key, string name, int volume, float peak, bool muted = false, bool active = true, bool pinned = false, bool present = true, ImageSource? art = null)
        {
            var s = new MixerStrip(kind, key) { Margin = new Thickness(0, 0, 8, 0) };
            s.Show(new MixerAppRow(key, name, volume, muted, active, pinned, false), present, key, art);
            s.Level(Meter.Height(peak, muted ? 0 : volume));
            row.Children.Add(s);
        }

        Add(StripKind.Master, MixerService.MasterKey, Strings.Get("Mixer_Master"), 72, 1f);
        Add(StripKind.App, "chrome.exe", "chrome", 100, 1f);
        Add(StripKind.App, "discord.exe", "discord", 85, 0.6f, muted: true);
        Add(StripKind.App, "spotify.exe", "spotify", 60, 0, active: false);
        Add(StripKind.App, "game.exe", "game", 45, 0.4f, pinned: true, art: MixerDesk.Decode(SolidImage(new PngBitmapEncoder(), 96)));
        Add(StripKind.App, "obs64.exe", "obs64", 0, 0, pinned: true, present: false);
        Add(StripKind.App, "long.exe", "a-very-long-application-name", 0, 0.5f);
        Add(StripKind.App, MixerService.SystemKey, Strings.Get("Mixer_SystemSounds"), 40, 0, active: false);
        Add(StripKind.Mic, MixerService.MicKey, Strings.Get("Mixer_Mic"), 0, 0);
        Add(StripKind.Mic, MixerService.MicKey, Strings.Get("Mixer_Mic"), 0, 0, muted: true);
        Shot(Backed(row), row.Children.Count * 112 + 24, null, P("p4-strips"));

        // 「…」のメニュー(開かずに、中身だけを描く)
        Shot(((MixerStrip)row.Children[4]).BuildMenu(), 220, null, P("p4-strip-menu"));

        DeskScreenShots(lang, P);
    }

    /// <summary>画面全体の写真: 完了の条件の状態を、既定の幅と狭い幅で(下まで全部)。</summary>
    private static void DeskScreenShots(string lang, Func<string, string> path)
    {
        var ja = lang == "ja";
        var f = new Fakes();
        AudioSessionInfo[] few = [Session("chrome.exe", 100, art: true), Session("discord.exe", 85, muted: true), Session("spotify.exe", 60, active: false), SystemSounds(40)];
        AudioSessionInfo[] many =
        [
            .. few, Session("game.exe", 45, art: true), Session("a-very-long-application-name.exe", 70), Session("firefox.exe", 55, active: false), Session("vlc.exe", 90, active: false),
            Session("slack.exe", 30), Session("zoom.exe", 65, active: false), Session("steam.exe", 80, art: true), Session("code.exe", 20, active: false), Session("teams.exe", 50, active: false),
            Session("foobar2000.exe", 0), Session("explorer.exe", 35, active: false), Session("photoshop.exe", 25, active: false), Session("blender.exe", 15, active: false), Session("winamp.exe", 5, active: false),
        ];
        MixerPreset[] presets =
        [
            FakePreset("a", ja ? "机のスピーカー" : "Desk speakers", "dev-a", "Speakers (Realtek Audio)", 5),
            FakePreset("b", ja ? "夜のヘッドホン" : "Night headphones", "dev-b", "Headphones (USB DAC)", 3),
            FakePreset("c", ja ? "テレビ(HDMI)で映画を見る夜の設定" : "Movies on the TV set", "dev-c", "TV (NVIDIA High Definition Audio)", 12),
        ];
        var peaks = many.ToDictionary(s => s.Id, s => s.Active ? s.Volume > 0.5f ? 1f : 0.3f : 0f);
        peaks[""] = 0.8f;

        var audio = new DeskAudio(many) { Peaks = peaks };
        WithDesk(DataPaths.Resolve(), audio, f, new Settings { Language = lang, MixerPresets = presets, MixerCurrentPreset = "a", MixerPinned = ["game.exe", "obs64.exe"], MixerHidden = ["steam.exe"] }, (host, main) =>
        {
            var view = main.View;
            var mv = view.MixerPage;
            var stage = Stage(main);
            void Read()
            {
                host.RefreshMixer();
                mv.Refresh();
                mv.PushPeaks(host.Mixer!.ReadPeaks(), smooth: false);
            }

            void Both(string name)
            {
                Shot(stage, W, null, path(name));
                Shot(stage, NarrowW, null, path(name + "-narrow"));
            }

            Read();
            Check(WaitFor(() => host.Mixer!.AllRows.Any(r => r.Art is not null)), "写真の準備: 絵が読める");
            Read();
            Both("p4-desk-many");
            Shot(stage, W, 800, path("p4-desk-many-window")); // 窓の既定の高さで、巻かずに見える分
            Shot(stage, NarrowW, 560, path("p4-desk-many-min")); // いちばん小さい窓
            mv.Rail.ScrollToRightEnd();
            Shot(stage, W, 800, path("p4-desk-many-right"));
            mv.Rail.ScrollToLeftEnd();

            // 名前を変えている
            mv.BeginRename("b");
            Both("p4-desk-rename");
            mv.CommitRename();

            // 上書きした直後と、消した直後(同じ所に「元に戻す」)
            Check(mv.OverwritePreset("c"), "写真の準備: 上書き");
            mv.DeletePreset("b");
            Both("p4-desk-undo");

            // 8 個: 保存できない理由・出力先の切り替えに失敗
            Await(host.ApplySettingsAsync(host.Settings with { MixerPresets = [.. presets, .. Enumerable.Range(4, 5).Select(i => FakePreset($"p{i}", ja ? $"プリセット {i}" : $"Preset {i}", "dev-b", "Headphones (USB DAC)", i))] }));
            Click(mv.SaveOpenButton);
            audio.Broken = "dev-b";
            Await(mv.SetOutputAsync(MixerService.OutputMark("dev-b")));
            Read();
            Both("p4-desk-eight-failed");
            audio.Broken = null;
            Click(mv.SaveOpenButton);

            // 当てた直後(「元に戻す」が棚に出る)
            Await(mv.ApplyPresetAsync("b"));
            Read();
            Both("p4-desk-applied");
        });

        // アプリが少ない・マイクは消音中・プリセットは無い・保存の欄を開いた
        f.Mic.SetMuted(true);
        audio = new DeskAudio(few) { Peaks = peaks };
        WithDesk(DataPaths.Resolve(), audio, f, new Settings { Language = lang }, (host, main) =>
        {
            var mv = main.View.MixerPage;
            var stage = Stage(main);
            host.RefreshMixer();
            mv.Refresh();
            mv.PushPeaks(host.Mixer!.ReadPeaks(), smooth: false);
            Shot(stage, W, null, path("p4-desk-few"));
            Shot(stage, NarrowW, null, path("p4-desk-few-narrow"));

            // 音を出すアプリが無い
            audio.Change(s => s with { Sessions = [] });
            host.RefreshMixer();
            mv.Refresh();
            Click(mv.SaveOpenButton);
            mv.PresetNameBox.Text = ja ? "ゲーム用" : "Gaming";
            Shot(stage, W, null, path("p4-desk-none"));
            Shot(stage, NarrowW, null, path("p4-desk-none-narrow"));

            // 再生デバイスが無い
            audio.Devices = [];
            audio.Change(_ => AudioSnapshot.None);
            host.RefreshMixer();
            mv.Refresh();
            Shot(stage, W, null, path("p4-desk-nodevice"));
            Shot(stage, NarrowW, null, path("p4-desk-nodevice-narrow"));
        });
    }

    /// <summary>画面と同じ地・文字の色・字体の入れ物。</summary>
    private static Border Backed(UIElement child)
    {
        var b = new Border { Background = (Brush)Application.Current.FindResource("BgBrush"), Child = child, UseLayoutRounding = true };
        TextElement.SetForeground(b, (Brush)Application.Current.FindResource("TextBrush"));
        TextElement.SetFontFamily(b, (FontFamily)Application.Current.FindResource("UiFont"));
        TextElement.SetFontSize(b, 13);
        TextOptions.SetTextFormattingMode(b, TextFormattingMode.Display);
        return b;
    }
}
