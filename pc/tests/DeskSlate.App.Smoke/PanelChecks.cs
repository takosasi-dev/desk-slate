// Phase 2 の確かめ: 偽の OS の口(開く・キー・スクリプト・前面のアプリ・動いているアプリ)と、P3 パネルの編集・P8 安全・帯の動き。
// 偽の口は呼ばれた数を数えるだけで、何も開かず、キーを注入せず、プロセスを起動しない。スクリプトのファイルは一時フォルダ(DESKSLATE_DATA_DIR)の下に作る。
using System.IO;
using System.Windows;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>偽の口の組(AppHost に必ず渡す)。</summary>
    private sealed class Fakes
    {
        public FakeOpener Opener { get; } = new();
        public FakeKeys Keys { get; } = new();
        public FakeScripts Scripts { get; } = new();
        public FakeForeground Foreground { get; } = new();
        public FakeAudio Audio { get; } = new();
        public FakeClipboard Clipboard { get; } = new();
        public FakeMetrics Metrics { get; } = new();
        public FakeProbes Probes { get; } = new();
        public ISensorClient Sensors { get; init; } = new FakeSensors();
        public FakeSensorTask SensorTask { get; } = new();
        public FakeQuake Quake { get; } = new();
        public FakeResume Resume { get; } = new();
        public FakePower Power { get; } = new();
        public FakeMic Mic { get; } = new();
        public FakeNowPlaying NowPlaying { get; } = new();
        public FakeIcons Icons { get; } = new();
        public FakeFocus Focus { get; } = new();
        public FakeSounds Sounds { get; } = new();
        public DeskSlate.Probe.FakeObs Obs { get; } = new();
        public FakeWeather Weather { get; } = new();

        public IReadOnlyList<string> Running() => ["code.exe", "explorer.exe", "game.exe", "notepad.exe"];

        /// <summary>窓を持つアプリ(偽)。本物を渡すと、写真に依頼者の窓の題が写る。場所も偽(無いフォルダ)。</summary>
        public IReadOnlyList<DeskSlate.Platform.WindowApp> Windows() =>
            [new("game.exe", "Sample Game", @"C:\SampleApps\Game\game.exe"),
             new("code.exe", "とても長い題の例: 仕様書の下書き(第 3 版・確認待ち).md - workspace-sample-project - Editor - 0123456789", @"C:\SampleApps\Code\code.exe"),
             new("discord.exe", "Discord", @"C:\SampleApps\Discord\discord.exe")];
    }

    /// <summary>AppHost は必ずここで作る(電源とマイク・再生中の曲・アイコン・窓を前へ出す口・音を鳴らす口・OBS との線・天気サービスも偽。null を渡すと本物のロック・スリープ・マイク・依頼者の曲・音・配信・外への通信になる)。</summary>
    private static AppHost NewHost(Fakes f, FakeRunKey? runKey = null, FakeAdb? adb = null, FakeHotKeys? hotKeys = null, IClock? clock = null) =>
        new(runKey ?? new FakeRunKey(), adb ?? new FakeAdb(), (hotKeys ?? new FakeHotKeys()).Register, clock, f.Opener, f.Keys, f.Scripts, f.Foreground, f.Running,
            f.Audio, f.Clipboard, f.Metrics, f.Probes, f.Sensors, f.SensorTask, f.Quake, f.Resume.Watch, f.Power, f.Mic, f.Windows,
            f.NowPlaying, f.Icons, f.Focus, f.Sounds, f.Obs, f.Weather);

    /// <summary>単色の小さな絵(偽の口の絵。依頼者のジャケットやアイコンではない)。</summary>
    private static byte[] SolidImage(System.Windows.Media.Imaging.BitmapEncoder encoder, int size)
    {
        var pixels = Enumerable.Repeat(new byte[] { 0xC8, 0x78, 0x28, 0xFF }, size * size).SelectMany(p => p).ToArray(); // BGRA
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
            System.Windows.Media.Imaging.BitmapSource.Create(size, size, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size * 4)));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    /// <summary>偽の再生中の曲: いつも "Sample Song" / "Sample Artist" を再生中(絵は単色の JPEG)。Playing を変えて止められる。</summary>
    private sealed class FakeNowPlaying : INowPlaying
    {
        private readonly byte[] _art = SolidImage(new System.Windows.Media.Imaging.JpegBitmapEncoder(), 8);

        public bool Playing { get; set; } = true;

        public NowPlayingInfo? Current => new("Sample Song", "Sample Artist", Playing, 30_000, 180_000, _art);
    }

    /// <summary>偽のアイコン: どの場所にも同じ単色の PNG(96×96)。Missing の場所は、まだ入れていないアプリ。呼ばれた数を数える。</summary>
    private sealed class FakeIcons : IIconSource
    {
        private readonly byte[] _png = SolidImage(new System.Windows.Media.Imaging.PngBitmapEncoder(), 96);
        private int _calls;

        public int Calls => _calls;

        public string? Missing { get; set; }

        public byte[]? PngFor(string exePath)
        {
            Interlocked.Increment(ref _calls);
            return exePath == Missing ? null : _png;
        }
    }

    /// <summary>偽の窓を前へ出す口: 何もせず、呼ばれた数を数えて Result(既定 偽 = 窓が無いので起動する)を返す。</summary>
    private sealed class FakeFocus : IWindowFocus
    {
        public int Calls { get; private set; }

        public bool Result { get; set; }

        public bool Focus(string exe)
        {
            Calls++;
            return Result;
        }

        public bool? Close(string exe)
        {
            Calls++;
            return Result ? true : null;
        }
    }

    private sealed class FakeOpener : IShellOpener
    {
        public int Opens { get; private set; }

        public OpenAction? Last { get; private set; }

        /// <summary>開けたかの返事(関連付けの無い PC・無いフォルダのふり)。</summary>
        public bool Result { get; set; } = true;

        public bool Exists(string kind, string target) => true;

        public bool Open(OpenAction action)
        {
            Opens++;
            Last = action;
            return Result;
        }
    }

    private sealed class FakeKeys : IKeySender
    {
        private int _sends;

        public int Sends => _sends;

        public void Send(IReadOnlyList<InputEvent> inputs) => Interlocked.Increment(ref _sends);
    }

    private sealed class FakeScripts : IScriptHost
    {
        public int Starts { get; private set; }

        public IScriptProcess? Start(ScriptCommand command)
        {
            Starts++;
            return new FakeProcess();
        }

        private sealed class FakeProcess : IScriptProcess
        {
            public Task<int> Exited { get; } = Task.FromResult(0);

            public string OutputHead => "built ok";

            public void Kill()
            {
            }

            public void Dispose()
            {
            }
        }
    }

    private sealed class FakeForeground : IForegroundWatcher
    {
        public string? Current { get; private set; } = "notepad.exe";

        public event Action<string?>? Changed;

        public void Set(string? exe)
        {
            Current = exe;
            Changed?.Invoke(exe);
        }
    }

    private static PanelButtonDef? Saved(AppHost host, string? id) => id is null ? null : host.Settings.Panel.Find(id)?.Button;

    /// <summary>P3: ページ・ボタンを作る・動作の誤りの文・キーの登録・スクリプトの承認・移す・行と列・決まり・書き出しと読み込み・試す・消す。</summary>
    private static void CheckPanel(AppHost host, MainView view, Fakes fakes, string dir)
    {
        var ed = view.PanelPage;
        Await(host.ApplySettingsAsync(host.Settings with { UsbEnabled = false })); // adb の案内を帯から消す(帯の順を確かめるため)
        Check(WaitFor(() => !host.AdbMissing), "USB を切ると adb の案内が消える");
        view.ShowSection(MainView.PanelSection);
        Pump();
        Check(ed.Visibility == Visibility.Visible && view.StatusPage.Visibility != Visibility.Visible, "左の一覧で「パネル」を選ぶと P3 が出る");
        Check(ed.NoPagesPanel.Visibility == Visibility.Visible, "ページが無いと空の案内");

        ed.AddPage();
        var page = host.Settings.Panel.Pages.Single();
        Check(page.Rows == 3 && page.Cols == 5 && ed.PageArea.Visibility == Visibility.Visible && ed.CellGrid.Items.Count == 15, "ページを足すと 3x5 の盤");

        ed.PickCell(0, 0);
        Check(host.Settings.Panel.Pages.Single().Buttons.Count == 0 && ed.SlotFields.Visibility == Visibility.Visible && ed.GalleryFields.Visibility == Visibility.Visible
            && ed.EditorBody.Visibility != Visibility.Visible, "空のマスを押すと「ここに作る」と動作の一覧(押しただけでは作らない)");
        ed.Gallery.Choose(ActionCatalog.Get("playPause"));
        var id = ed.SelectedId;
        Check(Saved(host, id) is { Action: MediaAction, Row: 0, Col: 0, Color: "green", Icon: "play" } made && made.Label == ActionCatalog.Get("playPause").Name && ed.EditorBody.Visibility == Visibility.Visible,
            "一覧で動作を選ぶと、そのマスにボタンができて選ばれる(名前と色と記号は動作の既定)");

        // 開く: 空の対象と ftp は保存しない(AC-8)、https は保存する
        ed.SetKind("open");
        Check(Saved(host, id)!.Action is MediaAction && ed.OpenError.Text == PanelEditor.ErrorText("empty_target"), $"開くにすると対象が空の間は保存しない: {ed.OpenError.Text}");
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "ftp://example.com/" } });
        Check(Saved(host, id)!.Action is MediaAction && ed.OpenError.Text == Strings.Get("Err_url_scheme"), "ftp:// は登録できない(欄の下に文)");
        ed.Apply(d => d with { Action = new OpenAction { Kind = "url", Target = "https://example.com/" } });
        Check(Saved(host, id)!.Action is OpenAction { Target: "https://example.com/" } && ed.OpenError.Visibility != Visibility.Visible, "https:// は保存する");

        // ラベル: 21 文字は保存しない
        ed.Apply(d => d with { Label = new string('a', 21) });
        Check(Saved(host, id)!.Label != new string('a', 21) && ed.LabelError.Text == Strings.Get("Err_label_too_long"), "21 文字のラベルは保存しない");
        ed.Apply(d => d with { Label = "作業モード", Color = "blue", Icon = "play" });
        Check(Saved(host, id) is { Label: "作業モード", Color: "blue", Icon: "play" }, "ラベル・色・記号を保存する");

        // 欄のハンドラ: ラベルの欄を離れると保存し、盤はマスを 1 つも作り直さず(押している最中のマスを木から外さない)、直したマスの中身だけが替わる
        var before = ed.CellGrid.Items.Cast<PanelCell>().ToList();
        var changed = new HashSet<PanelCell>();
        before.ForEach(c => c.PropertyChanged += (_, _) => changed.Add(c));
        ed.LabelBox.Text = "作業モード2";
        ed.LabelBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Check(Saved(host, id)!.Label == "作業モード2" && ed.CellGrid.Items.Cast<PanelCell>().SequenceEqual(before) && changed.SetEquals([before[0]]),
            $"ラベルの欄を離れると保存し、マスは同じ実体のまま、直したマスだけが替わる({changed.Count})");
        Click(ed.ChangeButton);
        Check(ed.Fields.GalleryBox.Visibility == Visibility.Visible && ed.Fields.Body.Visibility != Visibility.Visible, "「変える」で動作の一覧が開く");
        ed.Fields.Gallery.Choose(ActionCatalog.Get("playPause"));
        Check(Saved(host, id)!.Action is MediaAction && ed.Fields.GalleryBox.Visibility != Visibility.Visible && ed.MediaFields.Visibility == Visibility.Visible, "一覧で動作を選び直すと、下書きと保存が変わって一覧が閉じる");
        ed.Apply(d => d with { Label = "作業モード", Action = new OpenAction { Kind = "url", Target = "https://example.com/" } });

        // キー: 押した組み合わせ、修飾キーだけ、表に無いキー、4 つまで、登録できない組み合わせ
        var (step, code) = PanelEditor.StepOf(Key.M, ModifierKeys.Control | ModifierKeys.Shift);
        Check(step is { Key: "M" } && string.Join(",", step.Mods) == "ctrl,shift" && code is null, "Ctrl+Shift+M を 1 ステップに");
        Check(PanelEditor.StepOf(Key.LeftCtrl, ModifierKeys.Control) == (null, null), "修飾キーだけの押下は足さない");
        Check(PanelEditor.StepOf(Key.OemTilde, ModifierKeys.None).Code == "unknown_key", "表に無いキーは unknown_key");
        Check(PanelEditor.NameOf(Key.F24) == "F24" && PanelEditor.NameOf(Key.NumPad7) == "Num7" && PanelEditor.NameOf(Key.Escape) == "Esc" && PanelEditor.NameOf(Key.PageDown) == "PageDown",
            "WPF のキーを §9.4 の名前に");
        ed.SetKind("keys");
        Check(ed.KeysError.Text == Strings.Get("Err_no_steps") && ed.KindOffNote.Visibility == Visibility.Visible, "キーはステップが 0 の間は保存せず、オフなら『安全』の文");
        for (var i = 0; i < 4; i++)
        {
            ed.AddStep(step!);
        }

        Check(Saved(host, id)!.Action is KeysAction { Steps.Count: 4 } && ed.StepsList.Items.Count == 4, "4 ステップまで保存する");
        ed.AddStep(step!);
        Check(Saved(host, id)!.Action is KeysAction { Steps.Count: 4 } && ed.KeysError.Text == Strings.Get("Err_too_many_steps"), "5 つ目は足さずに「4 つまでです」");
        ed.Apply(d => d with { Action = new KeysAction() });
        ed.AddStep(new KeyStep { Mods = ["ctrl", "alt"], Key = "Delete" });
        Check(ed.KeysError.Text == Strings.Get("Err_forbidden_combo"), "Ctrl+Alt+Delete は「この組み合わせは登録できません」");
        ed.AddStep(new KeyStep { Mods = ["win"], Key = "L" });
        Check(ed.KeysError.Text == Strings.Get("Err_forbidden_combo") && Saved(host, id)!.Action is KeysAction { Steps.Count: 4 }, "Win+L も登録できない(保存したキーは前のまま)");

        // スクリプト: 空・拡張子・ネットワーク・.bat の文字 → 文、.ps1 → 保存して未承認、承認、書き換えで Changed
        ed.SelectButton(null);
        ed.CreateAt(0, 1);
        var sid = ed.SelectedId;
        ed.SetKind("script");
        Check(ed.ScriptError.Text == Strings.Get("Err_script_empty"), "スクリプトの場所が空の間は文");
        foreach (var (path, err) in new[] { (@"C:\x\a.vbs", "bad_extension"), (@"\\server\share\a.ps1", "network_path"), (@"C:\a&b\x.bat", "bat_chars") })
        {
            ed.Apply(d => d with { Action = new ScriptAction { Path = path } });
            Check(ed.ScriptError.Text == PanelEditor.ErrorText(err) && Saved(host, sid)!.Action is MediaAction, $"{path} は登録できない: {ed.ScriptError.Text}");
        }

        var script = Path.Combine(dir, "build.ps1");
        File.WriteAllText(script, "exit 0\n");
        ed.Apply(d => d with { Action = new ScriptAction { Path = script } });
        Check(Saved(host, sid)!.Action is ScriptAction { Approved: false } && ed.ScriptStateText.Text == Strings.Get("Script_Unapproved"), "スクリプトを登録すると未承認");
        view.Refresh();
        Check(view.BannerText.Text == Strings.Format("Banner_Unapproved", 1) && view.BannerButton.Visibility == Visibility.Visible && view.NavPanelBadge.Visibility == Visibility.Visible,
            $"帯に「承認の要るスクリプトが 1 個あります」と[パネルを開く]: {view.BannerText.Text}");
        ed.AskApprove();
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayFacts.Items.Count == 4 && !view.OverlayOk.IsDefault && view.OverlayInput.Visibility != Visibility.Visible,
            "承認の確かめ(場所・大きさ・更新・SHA-256)。「承認する」は Enter に付けない");
        Check(view.CloseOverlay() && view.Overlay.Visibility != Visibility.Visible && Saved(host, sid)!.Action is ScriptAction { Approved: false }, "やめる(Esc)で閉じて承認しない");
        ed.AskApprove();
        view.ConfirmOverlay();
        Check(Saved(host, sid)!.Action is ScriptAction { Approved: true } s1 && ScriptApproval.StatusOf(s1) == ScriptStatus.Approved
            && ed.ScriptStateText.Text.StartsWith(Strings.Format("Script_Approved", "").Trim(), StringComparison.Ordinal), $"承認すると承認済み: {ed.ScriptStateText.Text}");
        File.AppendAllText(script, "#\n");
        Check(ScriptApproval.StatusOf((ScriptAction)Saved(host, sid)!.Action) == ScriptStatus.Changed && PanelEditor.NeedsApproval(host.Settings.Panel) == 1, "承認の後に 1 バイト足すと Changed");
        ed.Refresh(force: true);
        Check(ed.ScriptStateText.Text == Strings.Get("Script_Changed"), "画面に「中身が変わっています」");
        ed.Apply(d => d with { Action = ((ScriptAction)d.Action) with { Args = ["-x"] } });
        ed.AskApprove();
        view.ConfirmOverlay();
        Check(Saved(host, sid)!.Action is ScriptAction { Approved: true, Args: ["-x"] }, "承認し直す");
        ed.Apply(d => d with { Action = (((ScriptAction)d.Action) with { Args = ["-y"] }).Unapproved() });
        Check(Saved(host, sid)!.Action is ScriptAction { Approved: false }, "引数を変えると未承認に戻る");
        ed.AskApprove();
        view.ConfirmOverlay();

        // 引数の欄の区切り
        Check(PanelEditor.SplitArgs("a  \"b c\" \"\" d").SequenceEqual(["a", "b c", "", "d"]) && PanelEditor.JoinArgs(["a", "b c", ""]) == "a \"b c\" \"\"", "引数の欄を区切る・戻す");

        // 試す(偽の口): スクリプトは『安全』でオフの間は disabled、オンにすると偽の起動器が 1 回呼ばれて OK
        Await(ed.TrySelectedAsync());
        Check(ed.TryResultText.Text == Strings.Get("Result_disabled") && fakes.Scripts.Starts == 0, $"スクリプトの動作がオフの間は試しても動かない: {ed.TryResultText.Text}");
        Await(host.ApplySettingsAsync(host.Settings with { AllowScriptActions = true }));
        Await(ed.TrySelectedAsync());
        Check(WaitFor(() => fakes.Scripts.Starts == 1) && ed.TryResultText.Text == Strings.Get("Result_ok"), $"オンにすると偽の起動器で 1 回動く: {ed.TryResultText.Text}");
        Check(WaitFor(() => host.Runner.Recent.Count == 1), "実行の記録に 1 行");
        view.SafetyPage.Refresh();
        Check(view.SafetyPage.LogList.Items.Count == 1 && view.SafetyPage.LogNone.Visibility != Visibility.Visible, "『安全』の実行の記録に出る");

        // メディアを試す: 前面が notepad.exe(入力を送らないアプリでない)なら偽の IKeySender に届く
        ed.SelectButton(id);
        ed.SetKind("media");
        Check(Saved(host, id)!.Action is MediaAction, "メディアに変えると保存する");
        var sends = fakes.Keys.Sends;
        Await(ed.TrySelectedAsync());
        Check(fakes.Keys.Sends == sends + 1 && ed.TryResultText.Text == Strings.Get("Result_ok"), "メディアを試すと偽の IKeySender に 1 回");

        // 移す(空のマスへ・入れ替え)
        ed.MoveButton(id!, 2, 4);
        Check(Saved(host, id) is { Row: 2, Col: 4 }, "ボタンを空のマスへ移す");
        ed.MoveButton(id!, 0, 1);
        Check(Saved(host, id) is { Row: 0, Col: 1 } && Saved(host, sid) is { Row: 2, Col: 4 }, "ボタンのあるマスへ移すと入れ替わる");

        // 行と列: はみ出るなら変えない
        ed.SelectButton(null);
        Check(ed.PageProps.Visibility == Visibility.Visible && ed.EditorBody.Visibility != Visibility.Visible, "何も選んでいない時はページの設定");
        page = host.Settings.Panel.Pages.Single();
        ed.SetSize(page, 2, 2);
        Check(host.Settings.Panel.Pages.Single() is { Rows: 3, Cols: 5 } && ed.SizeError.Text == Strings.Format("Panel_Overflow", 1) && ed.SizeError.Visibility == Visibility.Visible,
            $"はみ出るボタンがあると行と列を変えない: {ed.SizeError.Text}");
        ed.SetSize(page, 4, 6);
        Check(host.Settings.Panel.Pages.Single() is { Rows: 4, Cols: 6 } && ed.CellGrid.Items.Count == 24 && ed.GridColumns == 6, "はみ出なければ変える");

        // 決まり: 小文字・.exe を足す・同じ exe は置き換え
        Check(ed.AddRule("Code", page.Id) && host.Settings.Panel.PageRules.Single() is { Exe: "code.exe" } && ed.RulesList.Items.Count == 1, "決まりは小文字と .exe で足す");

        // 決まり: 窓を持つアプリ(偽の一覧)から選ぶと、欄に exe 名が入って一覧が閉じる(足すのは「追加」)
        ed.ShowRuleApps();
        Check(ed.RuleAppsPanel.Visibility == Visibility.Visible && ed.RuleAppsList.Items.Count == 3 && ed.RuleAppsNone.Visibility != Visibility.Visible, "窓を持つアプリを並べる");
        ed.PickRuleApp("discord.exe");
        Check(ed.RuleExeBox.Text == "discord.exe" && ed.RuleAppsPanel.Visibility != Visibility.Visible && host.Settings.Panel.PageRules.Count == 1, "選ぶと欄に exe 名が入る(まだ足さない)");
        ed.RuleExeBox.Text = "";

        // 書き出す・読み込む(読み込むとスクリプトは未承認)
        var file = Path.Combine(dir, "panel.json");
        ed.Pick = _ => file;
        ed.Export();
        Check(File.Exists(file) && ed.Toast.Visibility == Visibility.Visible && ed.ToastText.Text.Contains("panel.json", StringComparison.Ordinal), "書き出す");
        ed.Import();
        Check(view.Overlay.Visibility == Visibility.Visible, "読み込むと置き換えの確かめ");
        view.ConfirmOverlay();
        Check(host.Settings.Panel.Pages.Single().Buttons.Single(b => b.Id == sid).Action is ScriptAction { Approved: false }, "読み込んだスクリプトは未承認");
        File.WriteAllText(file, "{ \"pages\": [ { \"buttons\": [ { \"action\": { \"type\": \"teleport\" } } ] } ] }");
        ed.Import();
        Check(view.Overlay.Visibility != Visibility.Visible && ed.Toast.Visibility == Visibility.Visible && ed.ToastText.Text == Strings.Get("Import_Failed"), "知らない種類の動作のファイルは読み込まない");

        // 消す(確かめ)
        ed.SelectButton(id);
        ed.AskDeleteButton();
        Check(view.Overlay.Visibility == Visibility.Visible && view.OverlayTitle.Text == Strings.Format("Confirm_Delete", "作業モード"), $"ボタンを消す確かめ: {view.OverlayTitle.Text}");
        view.ConfirmOverlay();
        Check(Saved(host, id) is null && ed.EditorBody.Visibility != Visibility.Visible && ed.SlotFields.Visibility == Visibility.Visible, "消すとボタンが無くなり、欄は空いたマスの「ここに作る」");

        // 帯の「パネルを開く」で承認の要るボタンを選ぶ
        view.ShowSection(MainView.StatusSection);
        view.Refresh();
        view.ShowSection(MainView.PanelSection);
        ed.SelectFirstUnapproved();
        Check(ed.SelectedId == sid, "承認の要る最初のボタンを選ぶ");
        Check(PanelEditor.ErrorText("duplicate_id") == Strings.Get("Err_Generic") && PanelEditor.ResultText("exit_code", "3") == Strings.Format("Result_exit_code", "3"),
            "表で「出ない」符号は総称の文、exit_code は番号つき");
    }

    /// <summary>P8: 動作の種類(オンは確かめ)・入力を送らないアプリ・前面のアプリの帯・非常停止の帯。</summary>
    private static void CheckSafety(AppHost host, MainView view, Fakes fakes)
    {
        var sv = view.SafetyPage;
        view.ShowSection(MainView.SafetySection);
        Check(sv.Visibility == Visibility.Visible, "左の一覧で「安全」を選ぶと P8 が出る");
        Await(host.ApplySettingsAsync(host.Settings with { AllowKeyActions = false }));
        sv.SetAllow("keys", on: true);
        Check(view.Overlay.Visibility == Visibility.Visible && !host.Settings.AllowKeyActions && sv.KeyActionsCheck.IsChecked == false, "キーの動作をオンにする時は確かめを出す(まだオフ)");
        view.ConfirmOverlay();
        Check(host.Settings.AllowKeyActions && sv.KeyActionsCheck.IsChecked == true, "「オンにする」でオン");
        sv.SetAllow("keys", on: false);
        Check(!host.Settings.AllowKeyActions && view.Overlay.Visibility != Visibility.Visible, "オフはすぐ");

        sv.AddBlocked("Game");
        sv.AddBlocked("game.exe");
        Check(host.Settings.BlockedApps.SequenceEqual(["game.exe"]) && sv.BlockedList.Items.Count == 1, "入力を送らないアプリは小文字・.exe・重ねない");
        sv.ShowRunning();
        Check(sv.RunningPanel.Visibility == Visibility.Visible && sv.RunningList.Items.Count == 3, "今動いているアプリ(偽の一覧)から、入っている物を除いて出す");

        fakes.Foreground.Set("game.exe");
        view.Refresh();
        Check(view.BannerText.Text == Strings.Format("Banner_Unapproved", 1), $"承認の帯は前面のアプリの帯より先: {view.BannerText.Text}");
        var keep = host.Settings.Panel;
        Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel() }));
        view.Refresh();
        Check(view.BannerText.Text == Strings.Format("Banner_Blocked", "game.exe") && sv.ForegroundText.Text.Contains("game.exe", StringComparison.Ordinal),
            $"入力を送らないアプリが前面なら帯: {view.BannerText.Text}");
        Await(host.ApplySettingsAsync(host.Settings with { Panel = keep }));
        fakes.Foreground.Set("notepad.exe");

        Await(host.SetPanicAsync(true));
        view.Refresh();
        Check(view.BannerText.Text == Strings.Get("Banner_Panic") && view.BannerHazard.Visibility == Visibility.Visible && view.NavStatusMark.Visibility == Visibility.Visible
            && sv.PanicButton.IsChecked == true, "非常停止の帯がいちばん先、『安全』のスイッチも沈む");
        Await(host.SetPanicAsync(false));
        view.Refresh();

        sv.ShowLog([]);
        Check(sv.LogNone.Visibility == Visibility.Visible && !sv.LogClearButton.IsEnabled, "記録が無いときの文");
        host.Runner.ClearRecent();
        Check(host.Runner.Recent.Count == 0, "実行の記録を消す");
    }
}
