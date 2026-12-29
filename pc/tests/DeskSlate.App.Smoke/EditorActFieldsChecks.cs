// 2026-12-24 に足した動作の欄の確かめ: 音・タイマー類・つまみと決まった音量・出力先・押す間マイク・アプリを閉じる・どれか 1 つ・フォルダの「中を開く」・値の欄。
// どの欄も「開く → 変える → 設定に入る → 開き直しても同じ」「誤りの文」「元に戻す」を見る。窓は出さず、音も再生デバイスも偽の口だけ(本物は鳴らさない・切り替えない)。
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private const string Speakers = "fake-speakers", Headphones = "fake-headphones";

    // ===== 道具 =====

    /// <summary>空のページ(3 行 3 列)に、一覧の行 key のボタンを作って選ぶ。フォーカスが行った所を返す。</summary>
    private static object? ActNew(MainView view, PanelEditor ed, string key, int row = 0, int col = 0)
    {
        ed.OpenPage("chat");
        return HandGoes(view, () => ed.CreateAt(row, col, ActionCatalog.Get(key)));
    }

    /// <summary>ほかの物を見て戻る: 欄が、保存した物から書き直される。</summary>
    private static void ActReopen(PanelEditor ed)
    {
        var id = ed.SelectedId;
        ed.SelectNothing();
        ed.SelectButton(id);
        ed.UpdateLayout();
    }

    /// <summary>入れられない数や場所: 赤い文を出し、打った字は残し、保存はしない。</summary>
    private static void ActRefused(AppHost host, TextBox box, TextBlock error, string code, params string[] typed)
    {
        foreach (var text in typed)
        {
            var before = HandState(host);
            Commit(box, text);
            Check(HandState(host) == before && Shown(error) && error.Text == PanelEditor.ErrorText(code) && box.Text == text, $"{box.Name} に「{text}」: 打った字と赤い文を出して、保存しない({box.Text}・{error.Text})");
        }
    }

    /// <summary>入っている数が、切れずに全部見えている。</summary>
    private static bool ActFits(params TextBox[] boxes) => boxes.All(b =>
    {
        b.UpdateLayout();
        return b.ExtentWidth > 0 && b.ExtentWidth <= b.ViewportWidth;
    });

    /// <summary>欄からフォーカスを外す(打った字は、ここで決まる)。</summary>
    private static void ActLeave(MainView view) => FocusManager.SetFocusedElement(FocusManager.GetFocusScope(view), null);

    // ===== 音を鳴らす =====

    /// <summary>ファイル(参照・打つ)・もう一度押した時・大きさ。誤りはその欄の下に出て、2 つあれば両方出る。「音を全部止める」には決める物が無い。</summary>
    private static void CheckSoundFields(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (f, wav, mp3) = (ed.Inspector.Root, Path.Combine(dir, "ベル 2.WAV"), Path.Combine(dir, "とても長い名前の効果音のファイルの例です.mp3"));
        PanelButtonDef B() => Saved(host, ed.SelectedId)!;
        SoundAction S() => (SoundAction)B().Action;
        Check(ActNew(view, ed, "sound") == f.SoundPathBox && Shown(f.SoundPathError) && f.SoundPathError.Text == PanelEditor.ErrorText("sound_path") && Shown(ed.DraftNote) && B().Action is not SoundAction, "音: 置いた時は場所の欄へ。選ぶまでは書きかけ");
        Check(Shown(f.SoundPlayPanel) && !Shown(f.SoundStopNote) && !Shown(f.SoundError) && TagOf(f.SoundModeBox) == "toggle" && f.SoundVolumeBox.Text == "100" && ActFits(f.SoundVolumeBox) && f.SoundVolumeSlider.Value == 100 && TagOf(f.SoundOutputBox) == "" && TagOf(f.SoundOutput2Box) == "",
            "音: 最初は、もう一度押すと止める・大きさ 100・既定の再生デバイス・2 つ目は使わない");
        var asked = new List<PickKind>();
        ed.Pick = kind =>
        {
            asked.Add(kind);
            return wav;
        };
        FocusOn(f.SoundBrowse);
        Click(f.SoundBrowse);
        Check(asked is [PickKind.Sound] && S() is { Mode: "toggle", Volume: 100, Output: null, Output2: null } && S().Path == wav && B().Label == "ベル 2" && f.SoundPathBox.Text == wav && !Shown(f.SoundPathError) && !Shown(ed.DraftNote), $"音: 参照で選ぶと保存して、名前はファイルの名前: {B().Label}");

        Check(Tags(f.SoundModeBox).SequenceEqual(SoundAction.Modes), "もう一度押した時の選びは 4 つ");
        foreach (var mode in new[] { "restart", "overlap", "loop", "toggle" })
        {
            Pick(f.SoundModeBox, mode);
            Check(S().Mode == mode && S().Path == wav, $"もう一度押した時: {mode}");
        }

        foreach (var (typed, volume) in new[] { ("３０", 30), (" 1 ", 1), ("100", 100), ("45", 45) })
        {
            Commit(f.SoundVolumeBox, typed);
            Check(S().Volume == volume && f.SoundVolumeBox.Text == $"{volume}" && f.SoundVolumeSlider.Value == volume, $"音の大きさに「{typed}」: {S().Volume}(棒も動く)");
        }

        ActRefused(host, f.SoundVolumeBox, f.SoundError, "sound_volume", "0", "101", "たくさん");
        Commit(f.SoundVolumeBox, "45");
        Check(!Shown(f.SoundError) && !Shown(ed.DraftNote), "元の大きさに打ち直すと、赤い文が消える");

        // 場所の誤り。大きさも駄目なら、どちらの下にも出て、「直す所へ」は場所が先
        foreach (var (typed, code) in new[] { (@"\\server\音\ベル.wav", "network_path"), (@"C:\音\ベル.txt", "sound_type"), ("ベル.wav", "sound_path"), ("", "sound_path") })
        {
            ActRefused(host, f.SoundPathBox, f.SoundPathError, code, typed);
            Check(!Shown(f.SoundError) && Shown(ed.DraftNote), $"場所の誤りは、場所の欄の下だけ: {code}");
        }

        Commit(f.SoundVolumeBox, "0");
        Check(Shown(f.SoundPathError) && Shown(f.SoundError) && f.SoundError.Text == PanelEditor.ErrorText("sound_volume"), "場所と大きさの両方が駄目なら、どちらの下にも出る");
        Check(HandGoes(view, () => Click(ed.DraftFix)) == f.SoundPathBox, "直す所へ: 場所が先");
        ActLeave(view);
        Commit(f.SoundPathBox, $" \"{mp3}\" ");
        Check(!Shown(f.SoundPathError) && Shown(f.SoundError) && f.SoundPathBox.Text == mp3 && HandGoes(view, () => Click(ed.DraftFix)) == f.SoundVolumeBox, "引用符を外して場所を直すと、次は大きさ");
        ActLeave(view);
        Commit(f.SoundVolumeBox, "45");
        Check(S() is { Volume: 45 } && S().Path == mp3 && B().Label == PanelEditor.TrimLabel(Path.GetFileNameWithoutExtension(mp3)) && PanelRules.CheckLooks(B()) is null, $"選び直すと、ファイルから付いた名前も替わる(間に駄目な場所をはさんでも。長ければ切る): {B().Label}");

        ed.Apply(d => d with { Label = "拍手" });
        Commit(f.SoundPathBox, wav);
        Pick(f.SoundModeBox, "loop");
        ActReopen(ed);
        Check(B().Label == "拍手" && f.SoundPathBox.Text == wav && TagOf(f.SoundModeBox) == "loop" && f.SoundVolumeBox.Text == "45" && f.SoundVolumeSlider.Value == 45 && !Shown(ed.DraftNote), "開き直しても同じ。手で付けた名前は、選び直しても変わらない");

        // 全部止める: 決める物は無い。戻すと、前に選んだ音
        ed.ChangeAction(ActionCatalog.Get("soundStop"), inner: false);
        Check(S().Command == "stopAll" && Shown(f.SoundStopNote) && !Shown(f.SoundPlayPanel) && !Shown(f.SoundFileFields) && !Shown(ed.DraftNote), "音を全部止める: 欄は無く、説明だけ");
        ed.ChangeAction(ActionCatalog.Get("sound"), inner: false);
        Check(S() is { Command: "play", Mode: "loop" } && S().Path == wav && Shown(f.SoundFileFields), "戻すと、前に選んだ音のまま");
        Check(ActNew(view, ed, "soundStop", col: 1) == ed.LabelBox, "音を全部止める: 置いたら名前の欄へ");

        // 長く押した時と、マルチの段でも同じ欄。長く押した時は、名前を変えない
        ed.ChangeAction(ActionCatalog.Get("sound"), inner: false, isLong: true);
        Commit(ed.Inspector.LongRoot.SoundPathBox, mp3);
        Check(B() is { Action: SoundAction { Command: "stopAll" }, LongAction: SoundAction { Command: "play" } held } && held.Path == mp3 && B().Label == Strings.Get("Act_soundStop"), "長く押した時の音も、同じ欄で決まる");
        ActNew(view, ed, "multi", col: 2);
        ed.SetSubKind("sound");
        Commit(ed.Fields.SoundPathBox, mp3);
        Check(B().Action is MultiAction { Steps: [{ Action: SoundAction step }] } && step.Path == mp3 && ed.MultiRows[0].Summary == Path.GetFileName(mp3), "段の中の音も、同じ欄で決まる");
    }

    /// <summary>出す先: 2 つの一覧に同じ物を出さない・入れ替わる・つながっていない物も選んだまま残る・開くたびに読み直す・ID が変わっても同じ名前なら同じ物。</summary>
    private static void CheckSoundOutputs(AppHost host, MainView view, PanelEditor ed, Fakes fakes)
    {
        var (f, all) = (ed.Inspector.Root, fakes.Audio.Plugged);
        var (one, two) = (f.SoundOutputBox, f.SoundOutput2Box);
        SoundAction S() => (SoundAction)Saved(host, ed.SelectedId)!.Action;
        static string? Said(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Content as string;
        static void Open(ComboBox box) => typeof(ComboBox).GetMethod("OnDropDownOpened", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, [EventArgs.Empty]); // 一覧の窓は出さず、開いた知らせだけ
        ActNew(view, ed, "sound");
        f.SetSound(@"C:\音\ベル.wav");
        Check(Tags(one).SequenceEqual(["", Speakers, Headphones]) && Said(one) == Strings.Get("Device_Default") && Tags(two).SequenceEqual(["", Speakers, Headphones]) && Said(two) == Strings.Get("Device_None"), "出す先: 既定と、つながっている物。2 つ目は「使わない」から");
        Pick(one, Headphones);
        Check(S() is { Output: { Id: Headphones, Name: "Headphones" }, Output2: null } && Tags(two).SequenceEqual(["", Speakers]), "1 つ目で選んだ物は、2 つ目の一覧に出ない");
        Pick(two, Speakers);
        Check(S() is { Output.Id: Headphones, Output2: { Id: Speakers, Name: "Speakers" } } && Tags(one).SequenceEqual(["", Speakers, Headphones]), "2 つ目も選べる");
        Pick(one, Speakers);
        Check(S() is { Output.Id: Speakers, Output2.Id: Headphones } && TagOf(one) == Speakers && TagOf(two) == Headphones, "1 つ目に 2 つ目と同じ物を選ぶと、入れ替わる(同じ所を 2 つ持たない)");
        ed.Undo();
        Check(S() is { Output.Id: Headphones, Output2.Id: Speakers }, "入れ替えも、元に戻す 1 回で戻る");
        ed.Redo();
        ActReopen(ed);
        Check(TagOf(one) == Speakers && TagOf(two) == Headphones && !Shown(ed.DraftNote), "開き直しても同じ");

        // 外した: 名前を残して選んだまま。ほかを直しても、勝手に既定へ戻さない
        var before = HandState(host);
        fakes.Audio.Plugged = [all[1]];
        Open(one);
        Check(HandState(host) == before && TagOf(one) == "gone" && Said(one) == Strings.Format("Device_Gone", "Speakers") && Said(one)!.EndsWith("Speakers", StringComparison.Ordinal) && TagOf(two) == Headphones && !Shown(f.SoundError), $"つながっていない物は、そうと分かる名前で選んだまま(名前が長いと後ろは切れるので、印は前に付ける): {Said(one)}");
        Pick(f.SoundModeBox, "restart");
        Commit(f.SoundVolumeBox, "60");
        Check(S() is { Output: { Id: Speakers, Name: "Speakers" }, Output2.Id: Headphones, Volume: 60 } && TagOf(one) == "gone", "ほかの欄を直しても、選んだ先は残る");
        before = HandState(host);
        f.SetDevice(two, Speakers);
        Check(HandState(host) == before && TagOf(two) == Headphones, "一覧を出している間に外れた物は、選んでも変わらない");

        // つなぎ直した: 一覧を開いた時に読み直す。ID が変わっても、同じ名前なら同じ物
        fakes.Audio.Plugged = [new AudioOutput("fake-speakers-2", "Speakers"), all[1]];
        Open(two);
        Check(HandState(host) == before && TagOf(one) == "fake-speakers-2" && Tags(one).SequenceEqual(["", "fake-speakers-2", Headphones]) && Tags(two).SequenceEqual(["", Headphones]), "つなぎ直すと、開いた時に一覧へ戻る(見るだけでは保存しない)");
        Pick(one, "");
        Check(S() is { Output: null, Output2.Id: Headphones } && Tags(two).SequenceEqual(["", "fake-speakers-2", Headphones]), "既定に戻せる(2 つ目は残る)");
        Pick(two, "");
        Check(S() is { Output: null, Output2: null }, "2 つ目を使わないに戻せる");
        fakes.Audio.Plugged = all;
    }

    /// <summary>大きさの棒: 引いている間と、キーを押し続けている間は数だけが動いて、離した時に 1 回だけ決まる。溝を押す・キーを 1 回押すは、その場で決まる。</summary>
    private static void CheckVolumeSlide(AppHost host, MainView view, PanelEditor ed)
    {
        var f = ed.Inspector.Root;
        var (slider, box) = (f.AudioLevelSlider, f.AudioLevelBox);
        int? Level(string id) => (Saved(host, id)!.Action as AudioAction)?.Level;
        ActNew(view, ed, "volSet", col: 1);
        var other = ed.SelectedId!;
        ActNew(view, ed, "volSet");
        var id = ed.SelectedId!;
        ActLeave(view);
        Layout(view);
        Check(slider.IsMoveToPointEnabled && f.SoundVolumeSlider is { IsMoveToPointEnabled: true, Minimum: 1, Maximum: 100 } && slider is { Minimum: 0, Maximum: 100, Value: 50 }, "棒は 0〜100(音は 1 から)で、溝を押すとその場所へ動く");

        var before = HandState(host);
        slider.RaiseEvent(new DragStartedEventArgs(0, 0));
        foreach (var v in new[] { 60, 71, 80 })
        {
            slider.Value = v;
            ed.RefreshLooks();
        }

        Check(HandState(host) == before && box.Text == "80" && slider.Value == 80, $"引いている間は、数だけが動く(描き直しても戻らない): {box.Text}");
        slider.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
        Check(Level(id) == 80 && !Shown(ed.DraftNote), "離した時に決まる");
        ed.Undo();
        Check(HandState(host) == before && slider.Value == 50 && box.Text == "50", "元に戻す 1 回で、引く前");
        slider.Value = 20;
        Check(Level(id) == 20 && box.Text == "20", "溝を押した時は、その場で決まる");

        // キー: 1 回押すと 1 つ。押し続けた分は、離した時に 1 回だけ
        HandType(slider, Key.Right);
        Check(Level(id) == 21 && box.Text == "21", $"右の矢印で 1 つ上がる: {Level(id)}");
        slider.RaiseEvent(KeyArgs(Key.Right, UIElement.PreviewKeyUpEvent));
        var was = HandState(host);
        for (var i = 0; i < 5; i++)
        {
            var held = KeyArgs(Key.Right, UIElement.PreviewKeyDownEvent);
            typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(held, [true]);
            slider.RaiseEvent(held);
            slider.Value++;
        }

        Check(HandState(host) == was && box.Text == "26", $"押し続けている間は、数だけが動く: {box.Text}");
        slider.RaiseEvent(KeyArgs(Key.Right, UIElement.PreviewKeyUpEvent));
        Check(Level(id) == 26, "キーを離した時に決まる");
        ed.Undo();
        Check(HandState(host) == was, "押し続けた分は、元に戻す 1 回");

        // 引いている間に別のボタンになった: そのボタンの値は変えない
        slider.RaiseEvent(new DragStartedEventArgs(0, 0));
        slider.Value = 90;
        ed.SelectButton(other);
        slider.Value = 95;
        slider.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
        Check(Level(other) == 50 && Level(id) == 21 && slider.Value == 50 && box.Text == "50" && !Shown(ed.DraftNote), $"引いている間に別のボタンになったら、どちらの値も変えない: {Level(other)} {Level(id)} {slider.Value}");
        slider.Value = 0;
        Check(Level(other) == 0 && box.Text == "0", "その後の棒は、いつも通り動く(0 も入る)");
    }

    /// <summary>音のファイルを落とす: 欄の上(打ちかけの字に上書きされない)と、下絵の空いた升(「開く」でなく「音を鳴らす」になる)。</summary>
    private static void CheckSoundDrop(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        string At(string name)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, "");
            return path;
        }

        var (wav, mp3, memo, mid) = (At("落とす音.wav"), At("CLAP.MP3"), At("drop-note.txt"), new Point(30, 30));
        var (f, col) = (ed.Inspector.Root, 0);
        foreach (var key in new[] { "sound", "timer" })
        {
            ActNew(view, ed, key, col: col++);
            Layout(view);
            var zone = f.SoundFileFields;
            Check(HandFiles(zone, DragDrop.PreviewDragOverEvent, mid, wav) is { Handled: true, Effects: DragDropEffects.Link } && Shown(f.SoundMark) && f.SoundMark.Text == Strings.Get("Drop_AsSound"), $"{key}: 音のファイルが上に来たら、落とせる印");
            Check(HandFiles(zone, DragDrop.PreviewDragOverEvent, mid, memo) is { Handled: true, Effects: DragDropEffects.None } && !Shown(f.SoundMark) && HandFiles(zone, DragDrop.PreviewDragOverEvent, mid, wav, mp3).Effects == DragDropEffects.None && !Shown(f.SoundMark), $"{key}: 音でない物と、2 つ以上は受けない");
            HandFiles(zone, DragDrop.PreviewDragEnterEvent, mid, wav);
            HandFiles(zone, DragDrop.PreviewDragLeaveEvent, mid, wav);
            Check(!Shown(f.SoundMark), $"{key}: 離れると印は消える");
            FocusOn(f.SoundPathBox);
            f.SoundPathBox.Text = "打ちかけ";
            HandFiles(zone, DragDrop.PreviewDropEvent, mid, memo);
            HandFiles(zone, DragDrop.PreviewDropEvent, mid, mp3);
            ActLeave(view);
            var path = Saved(host, ed.SelectedId)!.Action switch { SoundAction s => s.Path, TimerAction t => t.Sound, _ => null };
            Check(path == mp3 && f.SoundPathBox.Text == mp3 && !Shown(f.SoundMark) && !Shown(ed.DraftNote), $"{key}: 落とすと入る(打ちかけの字で上書きしない): {path}");
        }

        void Drop(int row, int at, params string[] files) => ed.Board.DropData(new DataObject(DataFormats.FileDrop, files), HandMid(ed, row, at));
        ed.OpenPage("game");
        var before = HandState(host);
        Drop(0, 0, mp3, wav, memo);
        Check(HandAt(host, ed, 0, 0) is { Label: "CLAP", Color: "purple", Icon: "sound", Action: SoundAction { Mode: "toggle", Volume: 100, Output: null } a } && a.Path == mp3 && HandAt(host, ed, 0, 1) is { Label: "落とす音", Action: SoundAction } && HandAt(host, ed, 1, 0)?.Action is OpenAction { Kind: "file" },
            "下絵に落とした音のファイルは「音を鳴らす」のボタン(名前は拡張子を取った物)。ほかのファイルは今までどおり「開く」");
        ed.Undo();
        Check(HandState(host) == before, "1 度に落とした分は、1 回で戻る");
        ed.OpenPage("work");
        Drop(0, 0, wav);
        Check(Saved(host, "a") is { Label: "A", Action: MediaAction } && HandAt(host, ed, 0, 2)?.Action is SoundAction, "ボタンの上に落としても、そのボタンは変えずに、次の空いた升へ");
    }

    // ===== タイマー・ストップウォッチ・カウンター =====

    /// <summary>長さ(分と秒・よく使う長さ)・終わりの音・足す数。「90 秒」は 1 分 30 秒に直って、離れ直しても足されない。</summary>
    private static void CheckTimerFields(AppHost host, MainView view, PanelEditor ed, string dir)
    {
        var (f, wav) = (ed.Inspector.Root, Path.Combine(dir, "終わり.wav"));
        var (min, sec) = (f.TimerMinBox, f.TimerSecBox);
        PanelButtonDef B() => Saved(host, ed.SelectedId)!;
        TimerAction T() => (TimerAction)B().Action;
        bool Boxes(string m, string s) => min.Text == m && sec.Text == s;
        Check(ActNew(view, ed, "timer") == min && T() is { Kind: "countdown", Seconds: 180, Sound: null } && Boxes("3", "0") && Shown(f.TimerLengthPanel) && !Shown(f.TimerStepPanel) && Shown(f.SoundFileFields) && !Shown(f.SoundPathError) && !Shown(ed.DraftNote),
            "タイマー: 置いた時から 3 分で、長さの欄へ。終わりの音は無くてよい");
        Check(f.TimerNote.Text == Strings.Get("Timer_Note_countdown") && NameOf(f.SoundPathBox) == Strings.Get("Field_TimerSound") && f.SoundFileCaption.Text == Strings.Get("Field_TimerSound"), "音の欄の名前は「終わりに鳴らす音」");

        // 「0 分 90 秒」と打つ
        FocusOn(min);
        min.Text = "0";
        FocusOn(sec);
        Check(Shown(f.TimerError) && f.TimerError.Text == PanelEditor.ErrorText("timer_length") && T().Seconds == 180, "0 分 0 秒の間は、赤い文を出して保存しない");
        sec.Text = "90";
        FocusOn(min);
        Check(T().Seconds == 90 && Boxes("1", "30") && !Shown(f.TimerError) && !Shown(ed.DraftNote), $"90 秒は、1 分 30 秒に直る: {min.Text}:{sec.Text}");
        FocusOn(sec);
        ActLeave(view);
        Check(T().Seconds == 90 && Boxes("1", "30"), "離れ直しても、足し直さない");
        FocusOn(sec);
        sec.Text = "90";
        HandType(sec, Key.Enter);
        ActLeave(view);
        Check(T().Seconds == 150 && Boxes("2", "30"), $"欄に居たまま Enter で決めた秒も、離れた時に足し直さない: {min.Text}:{sec.Text}");

        // よく使う長さ
        var chips = f.TimerChips.Children.OfType<Button>().ToList();
        Check(chips.Select(c => (string)c.Content).SequenceEqual(new[] { 1, 3, 5, 10, 25, 60 }.Select(m => Strings.Format("Timer_Minutes", m))), "よく使う長さは 6 つ");
        Click(chips[4]);
        Check(T().Seconds == 1500 && Boxes("25", "0"), "押すと、その長さになる");
        FocusOn(min);
        min.Text = "7";
        Click(chips[0]);
        ActLeave(view);
        Check(T().Seconds == 60 && Boxes("1", "0"), "打ちかけの数は、押した長さに上書きされる");

        // 範囲。数として読めない物と、範囲の外の数は、元の長さに打ち直せば赤い文が消える(どちらの欄を直しても)
        Commit(min, "1439");
        Commit(sec, "５９");
        Check(T().Seconds == TimerAction.MaxSeconds && Boxes("1439", "59") && ActFits(min, sec) && !Shown(ed.DraftNote), "いちばん長くて 23 時間 59 分 59 秒");
        Click(chips[2]);
        void Back(string how) => Check(T().Seconds == 300 && Boxes("5", "0") && !Shown(f.TimerError) && !Shown(ed.DraftNote), $"{how}: 元の長さに戻すと、赤い文が消える: {f.TimerError.Text}");
        ActRefused(host, min, f.TimerError, "timer_length", "99999999999", "五分", "2000000000");
        Commit(min, "5");
        Back("読めない分");
        ActRefused(host, min, f.TimerError, "timer_length", "1440", "0", "-1");
        Commit(min, "5");
        Back("範囲の外の分");
        ActRefused(host, sec, f.TimerError, "timer_length", "少し");
        Commit(min, "5");
        Check(Shown(f.TimerError), "秒が読めない間は、分を直しても赤い文は残る");
        Commit(sec, "0");
        Back("読めない秒");
        ActRefused(host, sec, f.TimerError, "timer_length", "少し");
        Commit(sec, "");
        Back("空の欄は 0");

        // 終わりに鳴らす音: 選んでも名前は変えない。消せば無し
        ed.Pick = kind => kind == PickKind.Sound ? wav : null;
        Click(f.SoundBrowse);
        Check(T() is { Seconds: 300 } && T().Sound == wav && B().Label == Strings.Get("Act_timer") && f.SoundPathBox.Text == wav, "終わりに鳴らす音を選べる(ボタンの名前は変えない)");
        ActReopen(ed);
        Check(Boxes("5", "0") && f.SoundPathBox.Text == wav && !Shown(ed.DraftNote), "開き直しても同じ");
        ActRefused(host, f.SoundPathBox, f.SoundPathError, "sound_type", @"C:\音\終わり.txt");
        Check(!Shown(f.TimerError) && HandGoes(view, () => Click(ed.DraftFix)) == f.SoundPathBox, "音の誤りは音の欄の下だけに出て、「直す所へ」もそこへ");
        ActLeave(view);
        Commit(f.SoundPathBox, "");
        Check(T().Sound is null && !Shown(f.SoundPathError) && !Shown(ed.DraftNote), "空にすると、音は無し");

        // ストップウォッチとカウンター
        Check(ActNew(view, ed, "stopwatch", col: 1) == ed.LabelBox && T().Kind == "stopwatch" && !Shown(f.TimerLengthPanel) && !Shown(f.TimerStepPanel) && !Shown(f.SoundFileFields) && f.TimerNote.Text == Strings.Get("Timer_Note_stopwatch"), "ストップウォッチ: 決める物は無く、説明だけ");
        Check(ActNew(view, ed, "counter", col: 2) == ed.LabelBox && T() is { Kind: "counter", Step: 1 } && Shown(f.TimerStepPanel) && !Shown(f.TimerLengthPanel) && !Shown(f.SoundFileFields) && f.TimerStepBox.Text == "1" && f.TimerNote.Text == Strings.Get("Timer_Note_counter"), "カウンター: 1 回に足す数だけ");
        Commit(f.TimerStepBox, "－５");
        Check(T().Step == -5 && f.TimerStepBox.Text == "-5" && !Shown(ed.DraftNote), "負の数なら減らす(全角でも読む)");
        ActRefused(host, f.TimerStepBox, f.TimerError, "timer_step", "0", "101", "-101", "いくつか");
        Commit(f.TimerStepBox, "100");
        ActReopen(ed);
        Check(T().Step == 100 && f.TimerStepBox.Text == "100" && ActFits(f.TimerStepBox) && !Shown(f.TimerError), "100 まで。開き直しても同じ");
    }

    // ===== キーのつまみ =====

    /// <summary>上・下・軽く押す時のキー: 押して登録・消す・よく使う組。上と下がそろうまでは書きかけで、登録できないキーは断って前のまま。</summary>
    private static void CheckKeyDialFields(AppHost host, MainView view, PanelEditor ed)
    {
        var (f, k) = (ed.Inspector.Root, ed.Inspector.Root.KeyDial);
        PanelButtonDef B() => Saved(host, ed.SelectedId)!;
        KeyDialAction D() => (KeyDialAction)B().Action;
        void Record(ToggleButton slot, Key key)
        {
            Check(HandGoes(view, () => slot.IsChecked = true) == slot && ed.Capturing && slot.Content is TextBlock { Text: var hint } && hint == Strings.Get("Keys_Armed"), $"{slot.Name}: 押すと、キーを待つ");
            HandType(slot, key);
            Check(!ed.Capturing, $"{slot.Name}: 1 つ押すと、待つのをやめる");
        }

        string[] Caps(ToggleButton slot) => slot.Content is Viewbox { Child: ItemsControl c } ? [.. c.ItemsSource.Cast<string>()] : [];
        Button Chip(string key) => k.SetChips.Children.OfType<Button>().Single(b => (string)b.Tag == key);

        Check(ActNew(view, ed, "keyDial") == k.UpButton && Shown(k) && !Shown(f.KeysFields) && Shown(k.Error) && k.Error.Text == PanelEditor.ErrorText("dial_empty") && Shown(ed.DraftNote) && B().Action is not KeyDialAction && !Shown(k.ClearPress) && !Shown(ed.Inspector.Live),
            "キーのつまみ: 置いた時は「上」の登録へ。そろうまでは書きかけで、値の表示の欄は無い");
        Record(k.UpButton, Key.Right);
        Check(B().Action is not KeyDialAction && Shown(k.Error) && HandGoes(view, () => Click(ed.DraftFix)) == k.DownButton, "上だけでは書きかけのままで、「直す所へ」は下の登録へ");
        Record(k.DownButton, Key.Left);
        Check(D() is { Up.Key: "Right", Down.Key: "Left", Press: null } && !Shown(k.Error) && !Shown(ed.DraftNote) && Caps(k.UpButton) is ["Right"] && Caps(k.DownButton) is ["Left"] && !Shown(k.ClearPress), "上と下がそろうと保存する。軽く押す時のキーは無くてもよい");
        Record(k.PressButton, Key.Space);
        Check(D().Press?.Key == "Space" && Shown(k.ClearPress), "軽く押す時のキーを足せる");

        var before = HandState(host);
        Record(k.UpButton, Key.OemComma);
        Check(HandState(host) == before && Shown(k.Error) && k.Error.Text == PanelEditor.ErrorText("unknown_key") && Caps(k.UpButton) is ["Right"], "登録できないキーは断って、前のキーのまま");
        k.UpButton.IsChecked = true;
        HandType(k.UpButton, Key.LeftCtrl);
        Check(ed.Capturing, "修飾キーだけでは、まだ待つ");
        k.DownButton.IsChecked = true;
        Check(k.UpButton.IsChecked == false && k.DownButton.IsChecked == true, "待つのは 1 か所だけ");
        ed.SelectNothing();
        Check(!ed.Capturing, "ほかを見ると、待つのをやめる");
        ed.PickCell(0, 0);
        ed.UpdateLayout();

        Check(HandGoes(view, () => Click(k.ClearPress)) == k.PressButton && D().Press is null && !Shown(k.ClearPress), "消すと、軽く押しても何もしない(フォーカスは、その登録の所に残る)");
        Click(Chip("zoom"));
        Check(D() is { Up: { Key: "NumAdd", Mods: ["ctrl"] }, Down.Key: "NumSubtract", Press.Key: "0" } && B() is { Icon: "search" } && B().Label == Strings.Get("KeyDial_set_zoom"), $"よく使う組: 3 つのキーと、名前・記号が入る: {B().Label} {B().Icon}");
        Click(Chip("tabs"));
        Check(D().Press is null && B() is { Icon: "pages" } && B().Label == Strings.Get("KeyDial_set_tabs"), "別の組にすると、組から付いた名前と記号も替わる");
        ed.Undo();
        Check(D().Press?.Key == "0" && B().Icon == "search", "元に戻す 1 回で、前の組");
        ed.Apply(d => d with { Label = "ズーム", Icon = "star" });
        Click(Chip("side"));
        Check(D().Up.Key == "Right" && B() is { Label: "ズーム", Icon: "star" }, "手で付けた名前と記号は、組を選んでも変えない");
        Check(KeyDialFields.Sets.All(s => PanelRules.CheckKeyDial(s.Action) is null && PanelLimits.Icons.Contains(s.Icon) && KeyDialFields.NameOf(s.Action).Length is > 0 and <= PanelLimits.MaxLabel), "どの組も、そのまま登録できる");
        ActReopen(ed);
        Check(Caps(k.UpButton) is ["Right"] && !Shown(ed.DraftNote) && AutomationProperties.GetName(k.UpButton) == $"{Strings.Get("KeyDial_up")}: Right", "開き直しても同じ。読み上げの名前に、どこの何のキーかが入る");
    }

    // ===== 音量・出力先・マイク =====

    /// <summary>決まった音量・つまみ・押す間マイクを切る・出力先を切り替える: どれも、その動作に要る欄だけが出る。</summary>
    private static void CheckAudioActs(AppHost host, MainView view, PanelEditor ed, Fakes fakes)
    {
        var f = ed.Inspector.Root;
        PanelButtonDef B() => Saved(host, ed.SelectedId)!;
        AudioAction A() => (AudioAction)B().Action;
        bool Only(params UIElement[] shown) => new UIElement[] { f.AudioTargetPanel, f.AudioCommandPanel, f.AudioLevelPanel, f.AudioDevicePanel, f.AudioPresetPanel }.All(p => Shown(p) == shown.Contains(p));

        // 決まった音量
        Check(ActNew(view, ed, "volSet") == f.AudioLevelBox && A() is { Command: "set", Target: "master", Level: 50 } && Only(f.AudioTargetPanel, f.AudioLevelPanel) && f.AudioLevelBox.Text == "50" && !Shown(ed.DraftNote), "決まった音量: 置いた時から 50 で、数の欄へ。操作の選びは出さない");
        Check(Tags(f.AudioTargetBox).SequenceEqual(["master", "chrome.exe", "discord.exe", "*"]), $"対象にマイクは無い: {string.Join(' ', Tags(f.AudioTargetBox))}");
        ActLeave(view);
        Pick(f.AudioTargetBox, "discord.exe");
        Check(A() is { Command: "set", Target: "discord.exe", Level: 50 }, "対象を替えても、数はそのまま");
        foreach (var (typed, level) in new[] { ("0", 0), ("100", 100), ("３５", 35) })
        {
            Commit(f.AudioLevelBox, typed);
            Check(A().Level == level && f.AudioLevelBox.Text == $"{level}" && ActFits(f.AudioLevelBox) && f.AudioLevelSlider.Value == level, $"音量に「{typed}」: {A().Level}");
        }

        FocusOn(f.AudioLevelBox);
        f.AudioLevelBox.Text = "３６";
        HandType(f.AudioLevelBox, Key.Enter);
        Check(A().Level == 36, "Enter でも決まる");
        ActLeave(view);
        Check(f.AudioLevelBox.Text == "36", $"離れると、読んだ数に直る: {f.AudioLevelBox.Text}");
        ActRefused(host, f.AudioLevelBox, f.AudioError, "audio_level", "101", "-1", "大きめ");
        Commit(f.AudioLevelBox, "35");
        Pick(f.AudioTargetBox, "*");
        Commit(f.AudioExeBox, "Game");
        ActReopen(ed);
        Check(A() is { Command: "set", Target: "game.exe", Level: 35 } && TagOf(f.AudioTargetBox) == "*" && f.AudioExeBox.Text == "game.exe" && Shown(f.AudioExeBox) && f.AudioLevelBox.Text == "35" && !Shown(ed.DraftNote), "一覧に無いアプリは、exe の名前を打つ。開き直しても同じ");

        // つまみ
        Check(ActNew(view, ed, "volDial", col: 1) == ed.LabelBox && A() is { Command: "dial", Target: "master", Level: null } && Only(f.AudioTargetPanel) && !Tags(f.AudioTargetBox).Contains("mic") && f.AudioNote.Text == Strings.Get("Audio_DialNote"), "つまみ: 決めるのは対象だけ");
        Pick(f.AudioTargetBox, "chrome.exe");
        ActReopen(ed);
        Check(A() is { Command: "dial", Target: "chrome.exe" } && TagOf(f.AudioTargetBox) == "chrome.exe", "つまみの対象を替えても、つまみのまま");

        // 押す間マイクを切る
        Check(ActNew(view, ed, "micHold", col: 2) == ed.LabelBox && A() is { Command: "hold", Target: "mic" } && Only() && f.AudioNote.Text == Strings.Get("Audio_HoldNote") && !Shown(f.AudioError), "押す間マイクを切る: 欄は無く、説明だけ");
        f.SetAudioTarget("mic");
        Check(A() is { Command: "hold", Target: "mic" }, "マイクを選び直しても、押す間のまま(ミュートの切り替えに戻さない)");
        f.SetAudioTarget("master");
        Check(A() is { Command: "toggleMute", Target: "master" } && Only(f.AudioTargetPanel, f.AudioCommandPanel) && Tags(f.AudioTargetBox).Contains("mic"), "ほかの対象にしたら、ミュートの切り替え");

        // 出力先を切り替える
        var (one, two, all) = (f.AudioDeviceBox, f.AudioDevice2Box, fakes.Audio.Plugged);
        Check(ActNew(view, ed, "output", row: 1) == one && Only(f.AudioDevicePanel) && Shown(f.AudioError) && f.AudioError.Text == PanelEditor.ErrorText("audio_device") && Shown(ed.DraftNote) && one.SelectedItem is null && Tags(one).SequenceEqual([Speakers, Headphones])
            && Tags(two).SequenceEqual(["", Speakers, Headphones]) && f.AudioNote.Text == Strings.Get("Audio_OutputNote"), "出力先: 選ぶまでは書きかけで、選ぶ所へ");
        Pick(one, Headphones);
        Check(A() is { Command: "output", Device: { Id: Headphones, Name: "Headphones" }, Device2: null } && B().Live == "output" && !Shown(f.AudioError) && !Shown(ed.DraftNote) && Tags(two).SequenceEqual(["", Speakers]), "選ぶと決まる。ボタンには、今の出力先の名前が出る");
        Pick(two, Speakers);
        Pick(one, Speakers);
        ActReopen(ed);
        Check(A() is { Device.Id: Speakers, Device2.Id: Headphones } && TagOf(one) == Speakers && TagOf(two) == Headphones, "行き来する 2 つを選べて、同じ物を選ぶと入れ替わる。開き直しても同じ");
        fakes.Audio.Plugged = [all[1]];
        ActReopen(ed);
        Check(A().Device?.Id == Speakers && TagOf(one) == "gone" && !Shown(f.AudioError) && !Shown(ed.DraftNote), "つながっていない間も、選んだまま(誤りにしない)");
        Pick(two, "");
        Check(A() is { Device: { Id: Speakers, Name: "Speakers" }, Device2: null }, "もう 1 つの先は、使わないにできる");
        fakes.Audio.Plugged = all;
    }

    /// <summary>自分の値を出す動作(タイマー類・つまみ)では、値の欄を 1 行の説明に替える。前に選んだ値が登録できない形の時だけ、直せるように出す。</summary>
    private static void CheckLiveOwn(AppHost host, MainView view, PanelEditor ed)
    {
        var live = ed.Inspector.Live;
        ActNew(view, ed, "next");
        foreach (var (key, own) in new[] { ("timer", true), ("volSet", false), ("stopwatch", true), ("output", false), ("counter", true), ("mute", false), ("volDial", true), ("playPause", false) })
        {
            ed.ChangeAction(ActionCatalog.Get(key), inner: false);
            Check(Shown(live.LiveOwnNote) == own && Shown(live.LiveChoice) == !own, $"値の欄: {key} では{(own ? "説明だけ" : "選べる")}");
        }

        ed.Apply(d => d with { Live = "running:" });
        ed.ChangeAction(ActionCatalog.Get("timer"), inner: false);
        Check(Shown(live.LiveOwnNote) && Shown(live.LiveChoice) && Shown(live.LiveError) && HandGoes(view, () => Click(ed.DraftFix)) == live.LiveRunningBox, "前に選んだ値が登録できない形なら、直せるように出す");
        ActLeave(view);
        ed.Apply(d => d with { Live = "clock" });
        Check(!Shown(live.LiveChoice) && !Shown(ed.DraftNote) && Saved(host, ed.SelectedId) is { Live: "clock", Action: TimerAction }, "直すと畳む(選んだ値は消さない)");
    }

    // ===== アプリを閉じる =====

    /// <summary>開いているアプリから選ぶ・exe の名前を打つ。名前の案は「○○を閉じる」で、選び直すと替わる(手で付けた名前は変えない)。閉じられない物は断る。</summary>
    private static void CheckCloseFields(AppHost host, MainView view, PanelEditor ed, Fakes fakes)
    {
        var f = ed.Inspector.Root;
        PanelButtonDef B() => Saved(host, ed.SelectedId)!;
        CloseAction C() => (CloseAction)B().Action;
        static string Named(string app) => Strings.Format("Close_Label", app);
        void Choose(string exe)
        {
            f.ShowCloseApps();
            f.CloseApps.Choose(f.CloseApps.List.Items.Cast<WindowAppRow>().Single(r => r.Exe == exe));
        }

        Check(ActNew(view, ed, "close") == f.CloseFromAppButton && Shown(f.CloseError) && f.CloseError.Text == PanelEditor.ErrorText("close_exe") && Shown(ed.DraftNote), "閉じる: 置いた時は、選ぶボタンへ。決まるまでは書きかけ");
        Click(f.CloseFromAppButton);
        Check(f.CloseApps.IsOpen && f.CloseApps.List.Items.Cast<WindowAppRow>().Select(r => r.Exe).SequenceEqual(["game.exe", "code.exe", "discord.exe"]) && f.CloseApps.Note.Text == Strings.Get("Close_PickNote"), "窓を持つアプリの一覧が出る");
        Check(view.CloseOverlay() && !f.CloseApps.IsOpen && Shown(ed.DraftNote), "Esc で一覧を閉じる(何も決まらない)");
        Choose("game.exe");
        Check(C().Exe == "game.exe" && B().Label == Named("game") && !Shown(f.CloseError) && !Shown(ed.DraftNote) && !f.CloseApps.IsOpen && f.CloseExeBox.Text == "game.exe", $"選ぶと決まって、名前は: {B().Label}");
        Choose("discord.exe");
        Check(C().Exe == "discord.exe" && B().Label == Named("discord"), $"選び直すと、名前も替わる: {B().Label}");
        ed.Apply(d => d with { Label = "終わり" });
        Choose("code.exe");
        Check(C().Exe == "code.exe" && B().Label == "終わり", "手で付けた名前は変えない");
        Commit(f.CloseExeBox, " Sample-App ");
        ActReopen(ed);
        Check(C().Exe == "sample-app.exe" && f.CloseExeBox.Text == "sample-app.exe" && !Shown(ed.DraftNote), "打った名前には .exe を付ける。開き直しても同じ");

        ActNew(view, ed, "close", col: 1);
        Commit(f.CloseExeBox, "a-very-long-application-name-for-this-check.exe");
        Check(PanelRules.CheckLooks(B()) is null && B().Label == Named(PanelEditor.TrimLabel("a-very-long-application-name-for-this-check", PanelLimits.MaxLabel - Named("").Length)), $"長い名前は、アプリの名前の方を切って 20 文字に収める: {B().Label}");
        foreach (var (typed, code) in new[] { ("applicationframehost.exe", "close_store"), (@"c:\a\b.exe", "close_exe"), ("", "close_exe") })
        {
            ActRefused(host, f.CloseExeBox, f.CloseError, code, typed);
            Check(Shown(ed.DraftNote) && HandGoes(view, () => Click(ed.DraftFix)) == (typed.Length == 0 ? (Control)f.CloseFromAppButton : f.CloseExeBox), $"「直す所へ」: {code}");
            ActLeave(view);
        }

        Check(fakes.Focus.Calls == 0, "編集の間に、アプリは 1 つも閉じない");
    }

    // ===== どれか 1 つ・フォルダ =====

    /// <summary>どれか 1 つを実行する: 段の並びは同じで、待ちは出さない(順に実行していた時の数は残す)。範囲の外の待ちだけは、直せるように出す。</summary>
    private static void CheckRandomFields(AppHost host, MainView view, PanelEditor ed)
    {
        var multi = ed.Inspector.Multi;
        MultiAction M() => (MultiAction)Saved(host, ed.SelectedId)!.Action;
        void Turn(string key) => ed.ChangeAction(ActionCatalog.Get(key), inner: false);
        ActNew(view, ed, "random");
        Check(M() is { Random: true, Steps.Count: 1 } && Shown(multi) && multi.Note.Text == Strings.Get("Multi_RandomNote") && !Shown(multi.DelayPart) && !Shown(ed.DraftNote), "どれか 1 つ: 段の欄だけで、待ちは無い");
        ed.AddMultiStep();
        ed.SetSubKind("next");
        Check(M() is { Random: true, Steps: [_, { Action: MediaAction { Command: "next" } }] }, "段を足して、動作を選べる");
        Turn("multi");
        ed.SetDelay("300");
        Check(Shown(multi.DelayPart) && multi.Rows[0].Delay == "+300 ms" && multi.Note.Text == Strings.Get("Multi_Note"), "順に実行する方では、待ちが出る");
        Turn("random");
        Check(M() is { Random: true, Steps: [{ DelayMs: 300 }, _] } && multi.Rows.All(r => r.Delay.Length == 0) && !Shown(multi.DelayPart), "どれか 1 つに替えると、待ちの数は残して見せない");
        Turn("multi");
        ed.SetDelay("6000");
        Turn("random");
        Check(Shown(multi.DelayPart) && Shown(multi.MultiError) && multi.MultiError.Text == PanelEditor.ErrorText("multi_delay") && Shown(ed.DraftNote) && HandGoes(view, () => Click(ed.DraftFix)) == multi.DelayBox, "範囲の外の待ちを書きかけていたら、直せるように出す");
        multi.DelayBox.Text = "0";
        HandType(multi.DelayBox, Key.Enter);
        Check(M() is { Random: true, Steps: [{ DelayMs: 0 }, _] } && !Shown(multi.DelayPart) && !Shown(ed.DraftNote) && HandFocus(view) == multi.Cards[0], $"直すと畳んで、フォーカスは段の札へ: {HandFocus(view)}");
    }

    /// <summary>フォルダへ行くボタンの「中を開く」: そのページが開いて、フォーカスは下絵へ。普段のページへ移るボタンには出ない。</summary>
    private static void CheckFolderOpen(AppHost host, MainView view, PanelEditor ed)
    {
        var f = ed.Inspector.Root;
        ed.CreateAt(1, 0, ActionCatalog.Get("folder"));
        var (id, folder) = (ed.SelectedId, host.Settings.Panel.Pages[^1].Id);
        Layout(view);
        Check(Shown(f.OpenFolderButton) && f.PageNote.Text == Strings.Get("Page_FolderTargetNote") && TagOf(f.PageTargetBox) == folder, "フォルダのボタンには「中を開く」が出る");
        var at = HandGoes(view, () => Click(f.OpenFolderButton));
        Check(ed.PageId == folder && at is ListBoxItem, $"押すと中のページが開いて、フォーカスは下絵へ: {at}");
        ed.OpenPage("work");
        ed.SelectButton(id);
        Pick(f.PageTargetBox, "game");
        Check(Saved(host, id)?.Action is PageAction { PageId: "game" } && !Shown(f.OpenFolderButton) && f.PageNote.Text == Strings.Get("Page_Note"), "普段のページへ向けると、「中を開く」は出ない");
    }

    // ===== どの欄にも =====

    /// <summary>キーボードだけで届く: 「変える」の次から、その動作の欄へ上から順に止まる(間にほかの物が挟まらない)。</summary>
    private static void CheckActTabs(AppHost host, MainView view, PanelEditor ed)
    {
        var f = ed.Inspector.Root;
        var chip = f.TimerChips.Children.OfType<Button>().First();
        foreach (var (key, stops) in new (string, Control[])[]
        {
            ("sound", [f.SoundPathBox, f.SoundBrowse, f.SoundModeBox, f.SoundVolumeSlider, f.SoundVolumeBox, f.SoundOutputBox, f.SoundOutput2Box]),
            ("timer", [f.TimerMinBox, f.TimerSecBox, chip, f.SoundPathBox, f.SoundBrowse]),
            ("counter", [f.TimerStepBox]),
            ("volSet", [f.AudioTargetBox, f.AudioLevelSlider, f.AudioLevelBox]),
            ("volDial", [f.AudioTargetBox]),
            ("balance", [f.AudioTargetBox]),
            ("output", [f.AudioDeviceBox, f.AudioDevice2Box]),
            ("close", [f.CloseFromAppButton, f.CloseExeBox]),
            ("folder", [f.PageTargetBox, f.OpenFolderButton]),
        })
        {
            ActNew(view, ed, key);
            Layout(view);
            var tabs = HandTabs(ed.SideBody);
            var at = new Control[] { f.ChangeButton }.Concat(stops).Select(s => tabs.IndexOf(s)).ToList();
            Check(at[0] >= 0 && at.Zip(at.Skip(1)).All(p => p.Second == p.First + 1), $"{key}: Tab で欄を上から順に通る: {string.Join(' ', at)}");
            ed.Undo();
        }
    }

    /// <summary>数でない字を断られた後、元の値に打ち直して離れると、赤い文が消える(保存する物は変わらないので、書きかけにもならない)。</summary>
    private static void CheckRefusedBack(AppHost host, MainView view, PanelEditor ed)
    {
        void Back(string what, TextBox box, TextBlock error)
        {
            Layout(view);
            var (state, good) = (HandState(host), box.Text);
            Commit(box, "あ");
            Check(Shown(error) && box.Text == "あ" && HandState(host) == state, $"{what}: 数でない字は断って、打った字を残す");
            Commit(box, good);
            Check(!Shown(error) && box.Text == good && HandState(host) == state && !Shown(ed.DraftNote), $"{what}: 元の値({good})に打ち直すと、赤い文が消える: {error.Text}");
        }

        ed.SelectButton("a");
        ed.ChangeAction(ActionCatalog.Get("volUp"), inner: false);
        Back("音量の量", ed.Fields.AudioStepBox, ed.Fields.AudioError);
        ed.ChangeAction(ActionCatalog.Get("volSet"), inner: false);
        Back("決まった音量", ed.Fields.AudioLevelBox, ed.Fields.AudioError);
        ed.ChangeAction(ActionCatalog.Get("counter"), inner: false);
        Back("足す数", ed.Fields.TimerStepBox, ed.Fields.TimerError);
        ed.ChangeAction(ActionCatalog.Get("timer"), inner: false);
        Back("分", ed.Fields.TimerMinBox, ed.Fields.TimerError);
        Back("秒", ed.Fields.TimerSecBox, ed.Fields.TimerError);
        ed.ChangeAction(ActionCatalog.Get("sound"), inner: false);
        ed.Fields.SetSound(@"C:\音\ベル.wav");
        Back("音の大きさ", ed.Fields.SoundVolumeBox, ed.Fields.SoundError);
        ed.ChangeAction(ActionCatalog.Get("multi"), inner: false);
        Back("段の後の待ち", ed.DelayBox, ed.MultiError);
    }

    /// <summary>「試す」: 新しい動作も偽の口へ届き、駄目だった時は、何が駄目かが分かる文になる。記録の案内と、取り込みの件数も。</summary>
    private static void CheckActTry(DataPaths paths)
    {
        var (fakes, wav) = (new Fakes(), Path.Combine(Path.GetDirectoryName(paths.Settings)!, "try.wav"));
        File.WriteAllText(wav, "");
        WithHost(paths, new Settings { Port = FreePort(), UsbEnabled = false, Panel = HandPanel() }, fakes, new FakeAdb(), host =>
        {
            var view = new MainView();
            view.Attach(host);
            view.ShowSection(MainView.PanelSection);
            var ed = view.PanelPage;
            ed.SelectButton("a");
            string Try(ButtonAction action)
            {
                ed.Apply(d => d with { Action = action });
                Await(ed.TrySelectedAsync());
                return ed.TryResultText.Text;
            }

            var (ok, none, played) = (Strings.Get("Result_ok"), Strings.Get("Result_not_found"), fakes.Sounds.Played);
            var (here, gone) = (new DeviceRef { Id = Headphones, Name = "Headphones" }, new DeviceRef { Id = "x", Name = "無い物" });
            Check(Try(new SoundAction { Path = wav, Volume = 50, Output = here }) == ok && played is [{ Request: { Gain: 0.5f, Loop: false, DeviceId: Headphones } }], $"音を試す: 選んだ大きさと出す先で頼む: {ed.TryResultText.Text}");
            Check(Try(new SoundAction { Path = wav + ".none.wav" }) == none && Try(new SoundAction { Path = wav, Output = gone }) == none && played.Count == 1, $"ファイルか出す先が無ければ、鳴らさずにそう言う: {ed.TryResultText.Text}");
            Check(Try(new TimerAction()) == ok && Try(new TimerAction { Kind = "counter", Step = 3 }) == ok && host.Settings.Counters.GetValueOrDefault("a") == 3, "タイマーとカウンターを試す");
            Check(Try(new AudioAction { Target = "mic", Command = "hold" }) == ok && fakes.Mic is { Sets: 2, Muted: false }, "押す間マイクを切る: 切って、すぐ戻す");
            Check(Try(new CloseAction { Exe = "game.exe" }) == none && fakes.Focus.Calls == 1, $"閉じる: 窓が無ければそう言う: {ed.TryResultText.Text}");
            fakes.Focus.Result = true;
            Check(Try(new CloseAction { Exe = "code.exe" }) == ok && fakes.Focus.Calls == 2, "閉じる: 窓があれば頼む");
            Check(Try(new MultiAction { Random = true, Steps = [new MultiStep { Action = new SoundAction { Path = wav }, DelayMs = 5000 }] }) == ok && played.Count == 2, "どれか 1 つ: 選んだ段だけを動かす(待たない)");
            Check(Try(new AudioAction { Command = "output", Device = here }) == ok && WaitFor(() => fakes.Audio.Switches is [Headphones]), $"出力先を切り替える: {string.Join(' ', fakes.Audio.Switches)}");
            fakes.Audio.FailSwitch = true;
            Check(Try(new AudioAction { Command = "output", Device = new DeviceRef { Id = Speakers, Name = "Speakers" } }) == Strings.Get("Result_write_failed"), $"切り替えられなければ、そう言う: {ed.TryResultText.Text}");
            view.Detach();
        });

        static string Hint(string kind, string reason) => RecentText.Hint(new RecentOp(1, DateTimeOffset.UtcNow, RecentKinds.Button + kind, "x", reason, null, 1));
        foreach (var (kind, reason) in new[] { ("sound", Reasons.NotFound), ("audio", Reasons.NotFound), ("close", Reasons.NotFound), ("sound", Reasons.LaunchFailed) })
        {
            Check(Hint(kind, reason) == Strings.Get($"Recent_Hint_{reason}_button_{kind}"), $"記録の案内: {kind} の {reason}: {Hint(kind, reason)}");
        }

        Check(Hint("timer", Reasons.LaunchFailed) == Strings.Get("Recent_Hint_button"), "決まった案内の無い物は、「パネル」を見る案内");
        var loaded = FilePanel([.. new[] { "close", "sound", "soundStop", "volDial", "output", "timer", "stopwatch", "counter", "random" }.Select(key => new PanelButtonDef { Action = ActionCatalog.Get(key).Make("in") })]);
        var press = PanelEditor.ImportFacts(new Panel(), loaded)[0].Value;
        Check(press == FileCounts(("close", 1), ("audio", 2), ("sound", 2), ("media", 1), ("timer", 3)), $"取り込みの件数に、新しい種類も名前で出る: {press.ReplaceLineEndings(" / ")}");
    }
}
