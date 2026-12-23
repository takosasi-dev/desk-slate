// 動作 1 つの欄の、直す側: 文字の欄・選び・開く・スクリプト・キーの登録。直した物は Edit で外へ出し(登録できない長さや数も。書きかけに残って赤い文が出る)、動作に入れられない物は Refuse で文だけを出す。
// 見せる側と、一覧の開け閉めは ActionFields.xaml.cs。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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
        if (box == TargetBox || box == ScriptPathBox)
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
            case AudioAction a when box == AudioStepBox && text != a.Step.ToString(CultureInfo.InvariantCulture):
                SetAudioStep(text);
                break;
        }
    }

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

    /// <summary>音量の量(1〜25)。数として読めない物は、入れる所が無いので文だけを出す。</summary>
    internal void SetAudioStep(string text)
    {
        if (_action is not AudioAction a)
        {
            return;
        }

        if (!TryNumber(text, out var step))
        {
            Refuse("audio_step");
            return;
        }

        Edit(a with { Step = step });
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

    /// <summary>音量の対象を選ぶ。「*」は exe 名の欄を出すだけ。マイクにしたら操作をミュートの切り替えにする(マイクはそれだけ)。</summary>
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

        Edit(a with { Target = tag, Command = tag == "mic" ? "toggleMute" : a.Command });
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
    }

    /// <summary>待っている間に押されたキーを 1 ステップにする(Esc・Tab・Enter・Space も登録するキーとして受ける)。</summary>
    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        if (!Capturing)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var (step, code) = PanelEditor.StepOf(key, Keyboard.Modifiers);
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
