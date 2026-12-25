// 動作 1 つの欄の、直す側: 文字と数の欄・大きさの棒・音・再生デバイス・閉じるアプリ・選び・開く・スクリプト・キーの登録。直した物は Edit で外へ出し(登録できない長さや数も。書きかけに残って赤い文が出る)、動作に入れられない物は Refuse で文だけを出す。
// 見せる側と、一覧の開け閉めは ActionFields.xaml.cs。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;
using static DeskSlate.App.FieldKit;

namespace DeskSlate.App;

public partial class ActionFields
{
    // ===== 文字の欄 =====

    private void OnFieldEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnFieldCommit(sender, e);
        }
    }

    /// <summary>文字の欄を離れたか Enter: 前と違えば、その欄の値を入れた動作を出す。</summary>
    private void OnFieldCommit(object sender, RoutedEventArgs e)
    {
        if (_rendering || sender is not TextBox box)
        {
            return;
        }

        var text = box.Text.Trim();
        if (box == TargetBox || box == ScriptPathBox || box == SoundPathBox)
        {
            text = text.Trim('"'); // エクスプローラーの「パスのコピー」は " で囲んである
            if (box.Text != text)
            {
                (box.Text, box.CaretIndex) = (text, text.Length);
            }
        }

        switch (_action)
        {
            case OpenAction o when box == TargetBox && text != o.Target:
                SetTarget(o, text);
                break;
            case OpenAction o when box == OpenArgsBox && PanelEditor.SplitArgs(text) is var args && PanelEditor.JoinArgs(args) != PanelEditor.JoinArgs(o.Args):
                Edit(o with { Args = args });
                break;
            case ScriptAction s when box == ScriptPathBox && text != s.Path:
                SetScript(s, text);
                break;
            case ScriptAction s when box == ScriptArgsBox && PanelEditor.SplitArgs(text) is var args && PanelEditor.JoinArgs(args) != PanelEditor.JoinArgs(s.Args):
                Edit((s with { Args = args }).Unapproved());
                break;
            case TextAction t when box == TypeBox && Typed(TypeBox.Text) != t.Text:
                SetTypedText(TypeBox.Text);
                break;
            case AudioAction a when box == AudioExeBox && PanelEditor.NormalizeExe(text) != a.Target:
                Edit(a with { Target = PanelEditor.NormalizeExe(text) });
                break;
            case AudioAction a when box == AudioStepBox && text != NumberText(a.Step):
                SetAudioStep(text);
                break;
            case AudioAction a when box == AudioLevelBox && text != NumberText(a.Level):
                SetNumber(box, text, "audio_level", n => a with { Level = n });
                break;
            case SoundAction or TimerAction when box == SoundPathBox && text != ((_action as SoundAction)?.Path ?? (_action as TimerAction)?.Sound ?? ""):
                SetSound(text);
                break;
            case SoundAction s when box == SoundVolumeBox && text != NumberText(s.Volume):
                SetNumber(box, text, "sound_volume", n => s with { Volume = n });
                break;
            case TimerAction t when (box == TimerMinBox || box == TimerSecBox) && (TimerMinBox.Text.Trim(), TimerSecBox.Text.Trim()) != (NumberText(t.Seconds / 60), NumberText(t.Seconds % 60)):
                SetLengthFromBoxes();
                break;
            case TimerAction t when box == TimerStepBox && text != NumberText(t.Step):
                SetNumber(box, text, "timer_step", n => t with { Step = n });
                break;
            case CloseAction c when box == CloseExeBox && PanelEditor.NormalizeExe(text) != c.Exe:
                SetCloseExe(text);
                break;
            case ObsAction o when box == ObsNameBox && box.Text != (o.Name ?? ""): // 端に空白のある名前(一覧から選んだ物)を、触っただけで詰めない
                SetObsName(text);
                break;
            case { } same when _message is not null && (box == _refused || box == TimerMinBox || box == TimerSecBox): // 分と秒は、ここへ来たら 2 つとも元の値
                Edit(same); // 断った字を、元の値に打ち直した: 赤い文を消す
                break;
        }
    }

    private static string NumberText(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>「開く」の行き先。登録できる物なら、その物の名前をラベルの案にする。</summary>
    private void SetTarget(OpenAction o, string target)
    {
        var next = o with { Target = target };
        Edit(next, PanelRules.CheckOpen(next) is null ? PanelEdit.NameOf(next) : null);
    }

    /// <summary>スクリプトの場所。替えたら未承認に戻す(INV-6)。</summary>
    private void SetScript(ScriptAction s, string path)
    {
        var next = (s with { Path = path }).Unapproved();
        Edit(next, PanelRules.CheckScript(next) is null ? PanelEdit.NameOf(next) : null);
    }

    /// <summary>打つ文字(\r を捨てる。UTF-16 の長さで数える)。</summary>
    private static string Typed(string text) => text.Replace("\r", "", StringComparison.Ordinal);

    private void ShowTextCount() => TextCount.Text = $"{Typed(TypeBox.Text).Length}/{TextAction.MaxLength}";

    private void OnTypeTyping(object sender, TextChangedEventArgs e) => ShowTextCount();

    /// <summary>打つ文字を入れる(\r は捨てる)。</summary>
    internal void SetTypedText(string text)
    {
        if (_action is TextAction t)
        {
            Edit(t with { Text = Typed(text) });
        }
    }

    /// <summary>音量の量(1〜25)。</summary>
    internal void SetAudioStep(string text)
    {
        if (_action is AudioAction a)
        {
            SetNumber(AudioStepBox, text, "audio_step", n => a with { Step = n });
        }
    }

    /// <summary>欄 box に打った数を入れた動作を出す。数として読めない物は、入れる所が無いので文だけを出す。</summary>
    private void SetNumber(TextBox box, string text, string code, Func<int, ButtonAction> with)
    {
        if (TryNumber(text, out var n))
        {
            Edit(with(n));
        }
        else
        {
            Refuse(code, box);
        }
    }

    // ===== 大きさの棒 =====

    private TextBox NumberOf(object slider) => slider == AudioLevelSlider ? AudioLevelBox : SoundVolumeBox;

    /// <summary>棒が動いた: 隣の数も動かす。引いている途中でなければ(溝を押した・キー)、ここで決める。</summary>
    private void OnSlide(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_rendering || _action is null || (_slide is { } at && at != _key)) // 引いている間に、別のボタンになった
        {
            return;
        }

        var box = NumberOf(sender);
        Put(box, NumberText((int)e.NewValue));
        if (_slide is null)
        {
            OnFieldCommit(box, e);
        }
    }

    private void OnSlideStart(object sender, DragStartedEventArgs e) => _slide = _key;

    /// <summary>キーを押し続けている間は、引いているのと同じ(1 つ動くたびに決めると、「元に戻す」の 50 回がこれだけで埋まる)。</summary>
    private void OnSlideKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat)
        {
            _slide ??= _key;
        }
    }

    /// <summary>棒を離した(キーを上げた・棒から離れた): 1 回だけ決める。</summary>
    private void OnSlideEnd(object sender, RoutedEventArgs e)
    {
        if (_slide is not { } at)
        {
            return;
        }

        _slide = null;
        if (at == _key)
        {
            OnFieldCommit(NumberOf(sender), e);
        }
        else
        {
            Render(); // 引いている間に別のボタンになった: 棒を、そのボタンの値に
        }
    }

    // ===== タイマー =====

    /// <summary>分と秒の欄から長さを決める(空の欄は 0)。</summary>
    private void SetLengthFromBoxes()
    {
        var total = 0L;
        foreach (var box in new[] { TimerMinBox, TimerSecBox })
        {
            var n = 0;
            if ((box.Text.Trim().Length > 0 && !TryNumber(box.Text, out n)) || (total = (total * 60) + n) != (int)total)
            {
                Refuse("timer_length", box);
                return;
            }
        }

        SetLength((int)total);
    }

    /// <summary>タイマーの長さ(秒)。先に 2 つの欄を、分と 60 未満の秒に直す(「90 秒」を打った欄がそのまま残ると、離れた時に、直した分へもう一度足してしまう)。</summary>
    internal void SetLength(int seconds)
    {
        if (_action is not TimerAction t)
        {
            return;
        }

        foreach (var (box, text) in new[] { (TimerMinBox, NumberText(seconds / 60)), (TimerSecBox, NumberText(seconds % 60)) })
        {
            if (box.Text != text)
            {
                Put(box, text);
            }
        }

        Edit(t with { Seconds = seconds });
    }

    // ===== 音 =====

    /// <summary>鳴らすファイル(「音を鳴らす」と、タイマーの終わり)。「音を鳴らす」では、鳴らせる物ならその名前をラベルの案にする。</summary>
    internal void SetSound(string path)
    {
        switch (_action)
        {
            case SoundAction s:
                var next = s with { Path = path };
                Edit(next, PanelRules.CheckSoundFile(path) is null ? PanelEdit.NameOf(next) : null);
                break;
            case TimerAction t:
                Edit(t with { Sound = path.Length == 0 ? null : path });
                break;
        }
    }

    private void OnBrowseSound(object sender, RoutedEventArgs e)
    {
        if (Pick(PickKind.Sound) is { } path)
        {
            SetSound(path);
        }
    }

    private void OnSoundOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) // 文字は、いつも通り字の欄が受ける
        {
            var ok = PanelEditor.FileIn(e.Data, SoundAction.Extensions) is not null;
            FieldKit.Show(SoundMark, ok);
            e.Effects = ok ? DropMark.EffectOf(e) : DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void OnSoundLeave(object sender, DragEventArgs e) => FieldKit.Show(SoundMark, false);

    private void OnSoundDrop(object sender, DragEventArgs e)
    {
        FieldKit.Show(SoundMark, false);
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;
        if (PanelEditor.FileIn(e.Data, SoundAction.Extensions) is { } path)
        {
            Put(SoundPathBox, path); // 外から落とした時は、打ちかけの欄からフォーカスが移らない(残すと、離れた時にその字で上書きする)
            SetSound(path);
        }
    }

    private void OnSoundModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is SoundAction s && TagOf(SoundModeBox) is { } mode && mode != s.Mode)
        {
            Edit(s with { Mode = mode });
        }
    }

    // ===== 再生デバイス =====

    /// <summary>開くたびに読み直す(この画面を出した後でつないだ物も選べるように)。</summary>
    private void OnDevicesOpened(object sender, EventArgs e)
    {
        _same = true;
        Render();
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && sender is ComboBox box && TagOf(box) is { } id)
        {
            SetDevice(box, id);
        }
    }

    /// <summary>再生デバイスを選ぶ(空は「既定」か「使わない」)。1 つ目に、2 つ目と同じ物を選んだら入れ替える(同じ所を 2 つ持たない)。</summary>
    internal void SetDevice(ComboBox box, string id)
    {
        var outputs = Host?.AudioOutputs() ?? [];
        var to = outputs.Where(o => o.Id == id).Select(o => new DeviceRef { Id = o.Id, Name = o.Name }).FirstOrDefault();
        if (to is null && id.Length > 0)
        {
            OnDevicesOpened(box, EventArgs.Empty); // 一覧を出している間に外した物: 選ぶ前に戻す
            return;
        }

        DeviceRef? Other(DeviceRef? first, DeviceRef? second) => to is not null && second?.In(outputs)?.Id == id ? first : second;
        switch (_action)
        {
            case AudioAction a:
                Edit(box == AudioDeviceBox ? a with { Device = to, Device2 = Other(a.Device, a.Device2) } : a with { Device2 = to });
                break;
            case SoundAction s:
                Edit(box == SoundOutputBox ? s with { Output = to, Output2 = Other(s.Output, s.Output2) } : s with { Output2 = to });
                break;
        }
    }

    // ===== アプリを閉じる =====

    private void OnShowCloseApps(object sender, RoutedEventArgs e) => ShowCloseApps();

    /// <summary>閉じるアプリを、窓を持つアプリから選ぶ一覧を出す。</summary>
    internal void ShowCloseApps()
    {
        if (Host is { } host)
        {
            CloseApps.Open(host.WindowApps(), "Close_PickNote", needPath: false);
        }
    }

    /// <summary>閉じるアプリの exe 名。閉じられる物なら「○○を閉じる」をラベルの案にする。</summary>
    internal void SetCloseExe(string exe)
    {
        if (_action is CloseAction c)
        {
            var next = c with { Exe = PanelEditor.NormalizeExe(exe) };
            Edit(next, PanelRules.CheckAction(next) is null ? PanelEdit.NameOf(next) : null);
        }
    }

    // ===== 選び =====

    private void OnOpenKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is OpenAction o && TagOf(OpenKindBox) is { } k && k != o.Kind)
        {
            Edit(o with { Kind = k, Args = k == "app" ? o.Args : [] });
        }
    }

    private void OnMediaChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is MediaAction m && TagOf(MediaBox) is { } c && c != m.Command)
        {
            Edit(m with { Command = c });
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_action is PageAction p)
        {
            FolderAsked?.Invoke(p.PageId);
        }
    }

    private void OnPageTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is PageAction p && TagOf(PageTargetBox) is { } page && page != p.PageId)
        {
            Edit(p with { PageId = page });
        }
    }

    private void OnAudioTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(AudioTargetBox) is { } tag)
        {
            SetAudioTarget(tag);
        }
    }

    /// <summary>音量の対象を選ぶ。「*」は exe 名の欄を出すだけ。マイクに使えない操作(と、マイクだけの操作のままほかの対象にした時)は、ミュートの切り替えにする。</summary>
    internal void SetAudioTarget(string tag)
    {
        if (_action is not AudioAction a)
        {
            return;
        }

        _manualTarget = tag == "*";
        if (_manualTarget)
        {
            _same = true;
            Render();
            AudioExeBox.Focus();
            return;
        }

        Edit(a with { Target = tag, Command = (tag == "mic") == (a.Command == "hold") ? a.Command : "toggleMute" });
    }

    private void OnAudioCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is AudioAction a && TagOf(AudioCommandBox) is { } c && c != a.Command)
        {
            Edit(a with { Command = c, Preset = c == "preset" ? a.Preset : null });
        }
    }

    private void OnAudioPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && TagOf(AudioPresetBox) is { } id)
        {
            SetAudioPreset(id);
        }
    }

    /// <summary>当てる音量プリセットを選ぶ(ラベルの案はプリセットの名前)。</summary>
    internal void SetAudioPreset(string id)
    {
        if (_action is AudioAction { Command: "preset" } a && a.Preset != id && _settings.MixerPresets.FirstOrDefault(p => p.Id == id) is { } preset)
        {
            Edit(a with { Preset = id }, PanelEditor.TrimLabel(preset.Name));
        }
    }

    private void OnAppCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is AppAction a && TagOf(AppCommandBox) is { } c && c != a.Command)
        {
            Edit(a with { Command = c, Tab = c == "openTab" ? a.Tab ?? "panel" : null });
        }
    }

    private void OnAppTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is AppAction a && TagOf(AppTabBox) is { } tab && tab != a.Tab)
        {
            Edit(a with { Tab = tab });
        }
    }

    private void OnPowerCommandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _action is PowerAction p && TagOf(PowerCommandBox) is { } c && c != p.Command)
        {
            Edit(p with { Command = c });
        }
    }

    // ===== 開く・スクリプト =====

    private void OnShowOpenApps(object sender, RoutedEventArgs e) => ShowOpenApps();

    /// <summary>「アプリから作る」の一覧を出す(場所の無いアプリは選べない行)。</summary>
    internal void ShowOpenApps()
    {
        if (Host is { } host)
        {
            OpenApps.Open(host.WindowApps(), "Open_FromAppNote", needPath: true);
        }
    }

    /// <summary>
    /// 選んだアプリから作る: 開く・app・場所・FocusIfRunning = 真。ラベルの案は exe 名から拡張子を取った物、記号の案はアプリのアイコン(exe)。
    /// トグル・マルチの中の「開く」では記号を変えない(exe はボタンの動作が開く・app の時だけ登録できる)。
    /// </summary>
    internal void MakeFromApp(string exe, string path)
    {
        if (_action is OpenAction o)
        {
            OpenApps.Close();
            Edit(o with { Kind = "app", Target = path, Args = [], FocusIfRunning = true }, PanelEditor.LabelOfExe(exe), ForInner ? null : PanelLimits.ExeIcon);
        }
    }

    private void OnFocusClick(object sender, RoutedEventArgs e) => SetFocusIfRunning(FocusCheck.IsChecked == true);

    /// <summary>「動いていれば前へ出す」(開く・app だけ)。</summary>
    internal void SetFocusIfRunning(bool on)
    {
        if (!_rendering && _action is OpenAction { Kind: "app" } o && o.FocusIfRunning != on)
        {
            Edit(o with { FocusIfRunning = on });
        }
    }

    private void OnBrowseTarget(object sender, RoutedEventArgs e)
    {
        if (_action is OpenAction o && Pick(o.Kind switch { "app" => PickKind.App, "folder" => PickKind.Folder, _ => PickKind.File }) is { } path)
        {
            SetTarget(o, path);
        }
    }

    private void OnBrowseScript(object sender, RoutedEventArgs e)
    {
        if (_action is ScriptAction s && Pick(PickKind.Script) is { } path)
        {
            SetScript(s, path);
        }
    }

    private void OnApproveScript(object sender, RoutedEventArgs e) => ApproveAsked?.Invoke();

    // ===== キーの登録 =====

    private void OnCaptureArmed(object sender, RoutedEventArgs e)
    {
        CaptureText.Text = Strings.Get("Keys_Armed");
        CaptureButton.Focus();
    }

    private void OnCaptureLost(object sender, KeyboardFocusChangedEventArgs e) => Disarm();

    internal void Disarm()
    {
        CaptureButton.IsChecked = false;
        CaptureText.Text = Strings.Get("Keys_Capture");
        KeyDial.Disarm();
    }

    /// <summary>待っている間に押されたキーを 1 ステップにする(Esc・Tab・Enter・Space も登録するキーとして受ける)。</summary>
    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        if (CaptureButton.IsChecked != true)
        {
            return;
        }

        e.Handled = true;
        var (step, code) = PanelEditor.StepOf(e);
        if (step is null && code is null)
        {
            return; // 修飾キーだけ: 主キーを待つ
        }

        Disarm();
        if (code is not null)
        {
            Refuse(code);
            return;
        }

        AddStep(step!);
    }

    /// <summary>ステップを 1 つ足す(4 つを超える・登録できない組み合わせは足さずに文を出す)。</summary>
    internal void AddStep(KeyStep step)
    {
        if (_action is not KeysAction keys)
        {
            return;
        }

        if (keys.Hold && keys.Steps.Count >= 1)
        {
            Refuse("hold_steps"); // 押している間だけ押すキーは 1 つだけ
            return;
        }

        if (keys.Steps.Count >= PanelLimits.MaxSteps)
        {
            Refuse("too_many_steps");
            return;
        }

        var next = keys with { Steps = [.. keys.Steps, step] };
        if (PanelRules.CheckKeys(next) is { } code)
        {
            Refuse(code);
            return;
        }

        Edit(next);
    }

    private void OnHoldClick(object sender, RoutedEventArgs e) => SetHold(HoldCheck.IsChecked == true);

    /// <summary>「押している間だけ押す」を入れるか外す。ステップが 1 つでなければ、保存されずに文が出る(hold_steps)。</summary>
    internal void SetHold(bool on)
    {
        if (!_rendering && _action is KeysAction k && k.Hold != on)
        {
            Edit(k with { Hold = on });
        }
    }

    private void OnRemoveStep(object sender, RoutedEventArgs e)
    {
        if (_action is KeysAction k && k.Steps.Count > 0)
        {
            Edit(k with { Steps = [.. k.Steps.Take(k.Steps.Count - 1)] });
            AfterSteps();
        }
    }

    private void OnClearSteps(object sender, RoutedEventArgs e)
    {
        if (_action is KeysAction k)
        {
            Edit(k with { Steps = [] });
            AfterSteps();
        }
    }

    /// <summary>1 つも無くなると、今押したボタンは押せなくなる: 次に使う「キーを押して登録」へ。</summary>
    private void AfterSteps()
    {
        if (_action is KeysAction { Steps.Count: 0 })
        {
            CaptureButton.Focus();
        }
    }
}
