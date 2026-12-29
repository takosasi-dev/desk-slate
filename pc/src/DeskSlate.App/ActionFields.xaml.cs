// 動作 1 つの欄: ButtonAction を受けて、直した物を Edited で返すだけ(保存・書きかけ・元に戻すは PanelEditor)。ボタンの動作・長く押した時の動作・トグルの A と B・マルチの 1 段で使い回す。
// 動作に入れられない入力(数でない字・5 つ目のキーなど)は、文を出して打った物を残し、外へは出さない。文字の欄は離れた時か Enter で出す(直す側は ActionFields.Edit.cs)。
// 同じ所(key)を描き直す間は、打っている途中の欄を触らない。動作の中身はどこにも記録しない(INV-11)。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;
using static DeskSlate.App.FieldKit;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App;

/// <summary>直した動作。Label と Icon は、選んだ物から決まる見た目の案(名前がまだ手つかずの時だけ使う)。</summary>
internal sealed record ActionEdit(ButtonAction Action, string? Label = null, string? Icon = null);

/// <summary>キーの動作の 1 ステップ(番号と鍵帽の並び)。</summary>
public sealed record StepRow(string Number, IReadOnlyList<string> Caps);

public partial class ActionFields : UserControl
{
    private const string Gone = "gone"; // 再生デバイスの選びの、選んであるのに今つながっていない物の印

    private (string? Id, int Part) _key; // 出しているボタンと所
    private (string? Id, int Part)? _slide; // 大きさの棒を引いている所(離すまで決めない)
    private TextBox? _refused; // 断った字を残している欄
    private ButtonAction? _action;
    private Settings _settings = new();
    private string? _message; // 断った入力の文
    private bool _same, _rendering, _manualTarget;

    public ActionFields()
    {
        InitializeComponent();
        Fill(OpenKindBox, "Open_", ["app", "file", "folder", "url"]);
        Fill(MediaBox, "Media_", ["playPause", "next", "prev", "volumeUp", "volumeDown", "mute"]);
        Fill(AudioCommandBox, "Audio_", ["toggleMute", "up", "down", "preset"]);
        Fill(AppCommandBox, "App_", ["openTab", "panic"]);
        Fill(AppTabBox, "Feature_", DeskHub.FeatureNames);
        Fill(PowerCommandBox, "Power_", ["lock", "sleep"]);
        Fill(SoundModeBox, "Sound_", SoundAction.Modes);
        foreach (var minutes in new[] { 1, 3, 5, 10, 25, 60 })
        {
            var chip = new Button { Content = Strings.Format("Timer_Minutes", minutes), MinWidth = 0, Margin = new Thickness(0, 0, 4, 4) };
            chip.SetResourceReference(StyleProperty, "CompactButton");
            chip.Click += (_, _) => SetLength(minutes * 60);
            TimerChips.Children.Add(chip);
        }

        SoundMark.Text = Strings.Get("Drop_AsSound");
        ShowTail(TargetBox);
        ShowTail(ScriptPathBox);
        ShowTail(SoundPathBox);
        Gallery.Picked += item =>
        {
            HideGallery();
            Picked?.Invoke(item);
        };
        OpenApps.Picked += row => MakeFromApp(row.Exe, row.Path!);
        CloseApps.Picked += row => SetCloseExe(row.Exe);
        KeyDial.Edited += Edit;
        KeyDial.Refused += code => Refuse(code);
    }

    private static void Fill(ComboBox box, string prefix, IEnumerable<string> tags)
    {
        foreach (var t in tags)
        {
            box.Items.Add(Item(t, Strings.Get(prefix + t)));
        }
    }

    /// <summary>トグルの側かマルチのステップ(入れられる動作が少ない)。</summary>
    public bool ForInner
    {
        get => Gallery.ForInner;
        set => Gallery.ForInner = value;
    }

    /// <summary>長く押した時の動作(選べる物は ActionCatalog.Long)。</summary>
    public bool ForLong
    {
        get => Gallery.ForLong;
        set => Gallery.ForLong = value;
    }

    internal AppHost? Host { get; set; }

    /// <summary>ファイルを選ぶ口(PanelEditor の Pick をそのつど見る)。</summary>
    internal Func<PickKind, string?> Pick { get; set; } = _ => null;

    /// <summary>この欄で直した。</summary>
    internal event Action<ActionEdit>? Edited;

    /// <summary>一覧で動作を選び直した。</summary>
    internal event Action<ActionItem>? Picked;

    /// <summary>動作がまだ無いのに、選ばずに一覧を閉じた(長く押した時の動作だけ)。</summary>
    internal event Action? Cancelled;

    /// <summary>「承認する」を押した(確かめを出すのは PanelEditor)。</summary>
    internal event Action? ApproveAsked;

    /// <summary>「中を開く」を押した(フォルダのページの ID)。</summary>
    internal event Action<string>? FolderAsked;

    /// <summary>「キーを押して登録」が待っている。</summary>
    internal bool Capturing => CaptureButton.IsChecked == true || KeyDial.Capturing;

    /// <summary>動作がまだ無く、一覧から選んでいる所。</summary>
    internal bool Choosing => _action is null && GalleryBox.Visibility == Visibility.Visible;

    // ===== 見せる =====

    /// <summary>動作を欄に出す(null なら畳む。一覧から選んでいる間は一覧だけ)。key は直している所(変わったら、断った文や開いた一覧を片付けて、欄を全部書き直す)。</summary>
    internal void Show((string Id, int Part) key, ButtonAction? action, Settings settings, string caption = "")
    {
        _same = key == _key;
        if (!_same)
        {
            _message = null;
            _manualTarget = false;
            Disarm();
            HideGallery();
            OpenApps.Close();
            CloseApps.Close();
            foreach (var box in new[]
            {
                TargetBox, OpenArgsBox, ScriptPathBox, ScriptArgsBox, TypeBox, AudioExeBox, AudioStepBox, AudioLevelBox, SoundPathBox, SoundVolumeBox, TimerMinBox, TimerSecBox, TimerStepBox, CloseExeBox, ObsNameBox,
            })
            {
                Put(box, box.Text); // 今は畳んである欄の分も(次に出た時に、前の物の文が戻る)
            }
        }

        (_key, _action, _settings) = (key, action, settings);
        Caption.Text = caption;
        FieldKit.Show(Caption, caption.Length > 0);
        Render();
    }

    /// <summary>次の Show で、打っている途中の欄も書き直す(選び替え・元に戻す・書きかけをやめる)。</summary>
    internal void Reset() => _key = default;

    /// <summary>断った文をやめる(ほかの所を直した時)。</summary>
    internal void ClearMessage() => _message = null;

    private void SetText(TextBox box, string text) => FieldKit.SetText(box, text, _same);

    /// <summary>動作に入れられない入力を断る。box は、打った字を残す欄。</summary>
    private void Refuse(string code, TextBox? box = null)
    {
        (_message, _refused) = (PanelEditor.ErrorText(code), box);
        _same = true;
        Render();
    }

    private void Edit(ButtonAction next, string? label = null, string? icon = null)
    {
        _message = null;
        Edited?.Invoke(new(next, label, icon));
    }

    private void Render()
    {
        var was = _rendering;
        _rendering = true;
        try
        {
            var s = _settings;
            var kind = _action is null ? "" : PanelEditor.KindName(_action);
            var panel = ForInner || ForLong ? null : s.Panel; // 中と長い方の一覧には「フォルダ」が無いので、「ページへ移る」と出す
            KindGlyph.Text = _action is null ? "" : ActionCatalog.Of(_action, panel)?.Glyph ?? Glyphs.KindOf(_action);
            KindText.Text = _action is null ? "" : ActionCatalog.NameOf(_action, panel);
            FieldKit.Show(this, _action is not null || Choosing);
            FieldKit.Show(Head, _action is not null);
            FieldKit.Show(UnknownNote, _action is UnknownAction);
            foreach (var (fields, name) in new (UIElement, string)[]
            {
                (OpenFields, "open"), (KeysFields, "keys"), (MediaFields, "media"), (ScriptFields, "script"), (TextFields, "text"),
                (PageFields, "page"), (AudioFields, "audio"), (AppFields, "app"), (PowerFields, "power"), (TimerFields, "timer"), (SoundFields, "sound"), (CloseFields, "close"), (KeyDial, "keyDial"), (ObsFields, "obs"),
            })
            {
                FieldKit.Show(fields, kind == name);
            }

            FieldKit.Show(KindOffNote, ActionCatalog.IsOff(kind, s));
            KindOffText.Text = Strings.TryGet("Kind_Off_" + kind) ?? Strings.Get("Kind_Off");
            if (GalleryBox.Visibility == Visibility.Visible)
            {
                Gallery.Show(s);
            }

            var code = _action is null ? null : PanelRules.CheckAction(_action, s.Panel);
            RenderFields(s, code, _message ?? (code is null ? null : PanelEditor.ErrorText(code)));
        }
        finally
        {
            _rendering = was;
        }
    }

    private void RenderFields(Settings s, string? code, string? error)
    {
        foreach (var block in new[] { OpenError, ScriptError, KeysError, TextError, PageError, AudioError, AppError, PowerError, TimerError, SoundError, CloseError, ObsError })
        {
            ShowError(block, null);
        }

        RenderSoundFile();
        switch (_action)
        {
            case OpenAction o:
                Select(OpenKindBox, o.Kind);
                SetText(TargetBox, o.Target);
                SetText(OpenArgsBox, PanelEditor.JoinArgs(o.Args));
                FieldKit.Show(OpenAppPanel, o.Kind == "app");
                FieldKit.Show(FocusCheck, o.Kind == "app");
                FieldKit.Show(OpenArgsPanel, o.Kind == "app");
                FieldKit.Show(TargetBrowse, o.Kind != "url");
                FieldKit.Show(OpenScriptNote, o.Kind is "file" or "app" && PanelEdit.IsScript(o.Target)); // 「開く」は承認なしで動く
                if (o.Kind != "app")
                {
                    OpenApps.Close();
                }

                FocusCheck.IsChecked = o.FocusIfRunning;
                ShowError(OpenError, error);
                break;
            case KeysAction k:
                var steps = k.Steps.Select((st, i) => new StepRow((i + 1).ToString(CultureInfo.InvariantCulture), PanelEditor.CapsOf(st))).ToList();
                if (!steps.Select(r => string.Join('\n', r.Caps)).SequenceEqual(StepsList.Items.OfType<StepRow>().Select(r => string.Join('\n', r.Caps))))
                {
                    StepsList.ItemsSource = steps;
                }

                RemoveStepButton.IsEnabled = ClearStepsButton.IsEnabled = k.Steps.Count > 0;
                HoldCheck.IsChecked = k.Hold;
                FieldKit.Show(HoldCheck, !ForInner && !ForLong); // トグルの側・マルチのステップ・長く押した時の動作には入れられない(hold_nested・long_hold)
                FieldKit.Show(HoldNote, k.Hold);
                FieldKit.Show(KeysNote, !k.Hold);
                ShowError(KeysError, error);
                break;
            case KeyDialAction d:
                KeyDial.Show(d, error);
                break;
            case MediaAction m:
                Select(MediaBox, m.Command);
                break;
            case ScriptAction sc:
                SetText(ScriptPathBox, sc.Path);
                SetText(ScriptArgsBox, PanelEditor.JoinArgs(sc.Args));
                ShowError(ScriptError, sc.Path.Length == 0 ? Strings.Get("Err_script_empty") : error);
                ShowScriptState(code is null && sc.Path.Length > 0 ? PanelEditor.StatusOf(sc) : null, sc.ApprovedAt);
                ApproveScriptButton.IsEnabled = code is null && sc.Path.Length > 0;
                break;
            case TextAction t:
                if (Typed(TypeBox.Text) != t.Text) // 欄の \r\n と保存した \n は同じと見る
                {
                    SetText(TypeBox, t.Text);
                }

                ShowTextCount();
                ShowError(TextError, error);
                break;
            case PageAction p:
                SetItems(PageTargetBox, s.Panel.Pages.Select(x => (x.Id, x.Name)));
                Select(PageTargetBox, p.PageId);
                FieldKit.Show(OpenFolderButton, OpensFolder(p));
                PageNote.Text = Strings.Get(OpensFolder(p) ? "Page_FolderTargetNote" : "Page_Note");

                // 自分のページへ移るボタン(作りかけのまま DeskSlate を終えた時の残りも)。トグルの側とマルチの途中(見出しがある)と固定ボタンでは、戻るのに使う
                ShowError(PageError, error ?? (Caption.Text.Length == 0 && s.Panel.Pages.Any(x => x.Buttons.Any(b => b.Id == _key.Id && PanelEdit.IsBlank(b, p, x.Id))) ? Strings.Get("Page_Same") : null));
                break;
            case AudioAction a:
                var own = a.Command is "set" or "output" || a.OwnTouch; // 一覧の行がそのまま操作なので、操作の選びは出さない
                FieldKit.Show(AudioTargetPanel, a.Command is not ("preset" or "output" or "hold"));
                FieldKit.Show(AudioCommandPanel, !own);
                FieldKit.Show(AudioPresetPanel, a.Command == "preset");
                FieldKit.Show(AudioLevelPanel, a.Command == "set");
                FieldKit.Show(AudioDevicePanel, a.Command == "output");
                switch (a.Command)
                {
                    case "preset":
                        FillPresets(a.Preset, s.MixerPresets);
                        break;
                    case "output":
                        FillDevices((AudioDeviceBox, a.Device, null), (AudioDevice2Box, a.Device2, "Device_None"));
                        break;
                    case not "hold":
                        FillTargets(Host, AudioTargetBox, AudioExeBox, a.Target, _manualTarget, SetText, mic: !own, all: a.Command != "balance"); // マイクに決まった音量とつまみは無い。声のアプリは、アプリからだけ選ぶ
                        break;
                }

                AudioTargetCaption.Text = Strings.Get(a.Command == "balance" ? "Field_Voice" : "Field_AudioTarget");
                AutomationProperties.SetName(AudioTargetBox, AudioTargetCaption.Text);
                Select(AudioCommandBox, a.Command);
                FieldKit.Show(AudioStepPanel, a.Command is "up" or "down");
                ShowNumber(AudioStepBox, a.Step);
                ShowSlide(AudioLevelSlider, AudioLevelBox, a.Level);
                AudioNote.Text = Strings.Get(a.Command switch { "hold" => "Audio_HoldNote", "dial" => "Audio_DialNote", "balance" => "Audio_BalanceNote", "output" => "Audio_OutputNote", _ => "Audio_Note" });
                ShowError(AudioError, error);
                break;
            case SoundAction so:
                var play = so.Command != "stopAll";
                FieldKit.Show(SoundPlayPanel, play);
                FieldKit.Show(SoundStopNote, !play);
                Select(SoundModeBox, so.Mode);
                ShowSlide(SoundVolumeSlider, SoundVolumeBox, so.Volume);
                FillDevices((SoundOutputBox, so.Output, "Device_Default"), (SoundOutput2Box, so.Output2, "Device_None"));
                var rest = PanelRules.CheckSound(so with { Path = @"C:\a.wav" }); // 場所の誤りは、その欄の下に出している。ほかの誤りが、それに隠れないように
                ShowError(SoundError, _message ?? (rest is null ? null : PanelEditor.ErrorText(rest)));
                break;
            case TimerAction t:
                FieldKit.Show(TimerLengthPanel, t.Kind == "countdown");
                FieldKit.Show(TimerStepPanel, t.Kind == "counter");
                ShowNumber(TimerMinBox, t.Seconds / 60);
                ShowNumber(TimerSecBox, t.Seconds % 60);
                ShowNumber(TimerStepBox, t.Step);
                TimerNote.Text = Strings.TryGet("Timer_Note_" + t.Kind) ?? "";
                var length = PanelRules.CheckTimer(t with { Sound = null }); // 音の誤りは、その欄の下
                ShowError(TimerError, _message ?? (length is null ? null : PanelEditor.ErrorText(length)));
                break;
            case CloseAction c:
                SetText(CloseExeBox, c.Exe);
                ShowError(CloseError, error);
                break;
            case ObsAction o:
                RenderObs(o, error);
                break;
            case AppAction ap:
                Select(AppCommandBox, ap.Command);
                Select(AppTabBox, ap.Tab ?? "");
                FieldKit.Show(AppTabPanel, ap.Command == "openTab");
                FieldKit.Show(AppPanicNote, ap.Command == "panic");
                ShowError(AppError, error);
                break;
            case PowerAction pw:
                Select(PowerCommandBox, pw.Command);
                ShowError(PowerError, error);
                break;
        }
    }

    /// <summary>この「ページへ移る」の行き先がフォルダか。</summary>
    private bool OpensFolder(PageAction p) => _settings.Panel.Pages.Any(x => x.Folder && x.Id == p.PageId);

    /// <summary>数の欄。断った文を出している間は、打った字を残す。</summary>
    private void ShowNumber(TextBox box, int? value)
    {
        if (_message is null)
        {
            SetText(box, NumberText(value));
        }
    }

    /// <summary>大きさの棒と、隣の数。引いている間は、描き直しで戻さない。範囲の外の数では、棒は端に止まる。</summary>
    private void ShowSlide(Slider slider, TextBox box, int? value)
    {
        if (_slide != _key)
        {
            slider.Value = value ?? 0;
            ShowNumber(box, value);
        }
    }

    /// <summary>音のファイルの欄: 「音を鳴らす」の音か、タイマーの終わりに鳴らす音(無くてもよい)。ほかの動作では畳む。</summary>
    private void RenderSoundFile()
    {
        var (path, name) = _action switch
        {
            SoundAction { Command: not "stopAll" } s => (s.Path, "Field_SoundFile"),
            TimerAction { Kind: "countdown" } t => (t.Sound ?? "", "Field_TimerSound"),
            _ => (null, ""),
        };
        FieldKit.Show(SoundFileFields, path is not null);
        if (path is null)
        {
            return;
        }

        SoundFileCaption.Text = Strings.Get(name);
        AutomationProperties.SetName(SoundPathBox, SoundFileCaption.Text);
        SetText(SoundPathBox, path);
        ShowError(SoundPathError, (path.Length > 0 || _action is SoundAction) && PanelRules.CheckSoundFile(path) is { } code ? PanelEditor.ErrorText(code) : null);
    }

    /// <summary>
    /// 再生デバイスの選び 2 つ: None(既定・使わない)と、今つながっている物。2 つ目の欄では、1 つ目で選んだ物を出さない。
    /// 選んである物が今つながっていなければ、そうと分かる名前で残して、選んだままにする(つなぎ直せば、また使える)。
    /// </summary>
    private void FillDevices((ComboBox Box, DeviceRef? Now, string? None) first, (ComboBox Box, DeviceRef? Now, string? None) second)
    {
        var outputs = Host?.AudioOutputs() ?? []; // 本物は呼ぶたびにデバイスを数え直すので、2 つの欄で 1 回
        AudioOutput? used = null;
        foreach (var (box, now, none) in new[] { first, second })
        {
            var at = now?.In(outputs);
            List<(string, string)> items = [.. outputs.Where(o => o == at || o != used).Select(o => (o.Id, o.Name))];
            if (none is not null)
            {
                items.Insert(0, ("", Strings.Get(none)));
            }

            if (now is not null && at is null)
            {
                items.Add((Gone, Strings.Format("Device_Gone", now.Name)));
            }

            SetItems(box, items);
            Select(box, now is null ? "" : at?.Id ?? Gone);
            used = at;
        }
    }

    /// <summary>
    /// 対象の選び(音量と、値の「消音の状態」で同じ): 全体(all が偽なら出さない)・マイク(mic が偽なら出さない)・音を出しているアプリ(ミキサーの行)・「exe 名を入れる」。
    /// 今の exe が一覧に無いか「exe 名を入れる」を選んだ後なら、下の欄を出してそこに exe 名を入れる。全体を出さない選びで、まだ決めていなければ(全体のまま)、何も選ばれていない形。
    /// </summary>
    internal static void FillTargets(AppHost? host, ComboBox box, TextBox exeBox, string target, bool manual, Action<TextBox, string> setText, bool mic = true, bool all = true)
    {
        host?.RefreshMixer();
        SetItems(box,
        [
            .. all ? [("master", Strings.Get("Audio_master"))] : Array.Empty<(string, string)>(), .. mic ? [("mic", Strings.Get("Audio_mic"))] : Array.Empty<(string, string)>(),
            .. host?.Mixer?.AllRows.Where(r => r.Key != MixerService.SystemKey).Select(r => (r.Key, r.Key)) ?? [],
            ("*", Strings.Get("Audio_Manual")),
        ]);
        manual |= (all || target != "master") && !box.Items.OfType<ComboBoxItem>().Any(i => (string)i.Tag == target);
        Select(box, manual ? "*" : target);
        FieldKit.Show(exeBox, manual);
        setText(exeBox, manual && target is not ("master" or "mic") ? target : "");
    }

    /// <summary>「音量プリセットを当てる」の選び: 保存したプリセット("名前 (デバイス名)")。無ければ案内、選んだ物が消えていれば「消えています」。</summary>
    private void FillPresets(string? id, IReadOnlyList<MixerPreset> presets)
    {
        SetItems(AudioPresetBox, presets.Select(p => (p.Id, p.DeviceName.Length > 0 ? $"{p.Name} ({p.DeviceName})" : p.Name)));
        Select(AudioPresetBox, id ?? "");
        var notes = new List<string>();
        if (!string.IsNullOrEmpty(id) && AudioPresetBox.SelectedItem is null)
        {
            notes.Add(Strings.Get("Audio_PresetGone"));
        }

        if (presets.Count == 0)
        {
            notes.Add(Strings.Get("Audio_PresetNone"));
        }

        AudioPresetNote.Text = string.Join("\n", notes);
        FieldKit.Show(AudioPresetNote, notes.Count > 0);
    }

    /// <summary>スクリプトの状態の文(画面設計書 §3.3)。null は場所が登録できない間(文を出さない)。</summary>
    internal void ShowScriptState(ScriptStatus? status, string? approvedAt)
    {
        FieldKit.Show(ScriptStateBox, status is not null);
        if (status is not { } st)
        {
            return;
        }

        var date = DateTimeOffset.TryParse(approvedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        ScriptStateText.Text = st switch
        {
            ScriptStatus.Approved => Strings.Format("Script_Approved", date),
            ScriptStatus.Changed => Strings.Get("Script_Changed"),
            ScriptStatus.Missing => Strings.Get("Script_Missing"),
            _ => Strings.Get("Script_Unapproved"),
        };
        var (glyph, brush, line, back) = st switch
        {
            ScriptStatus.Approved => (Glyphs.Check, "AccentBrush", "AccentLineBrush", "AccentSoftBrush"),
            ScriptStatus.Unapproved => (Glyphs.Shield, "TextMutedBrush", "LineBrush", "WellBrush"),
            _ => (Glyphs.Warning, "WarningBrush", "WarningLineBrush", "WarningSoftBrush"),
        };
        ScriptStateGlyph.Text = glyph;
        ScriptStateGlyph.Foreground = ScriptStateText.Foreground = (Brush)FindResource(brush);
        ScriptStateBox.BorderBrush = (Brush)FindResource(line);
        ScriptStateBox.Background = (Brush)FindResource(back);
    }

    // ===== 動作を変える =====

    private void OnChange(object sender, RoutedEventArgs e)
    {
        if (!CloseGallery())
        {
            OpenGallery();
        }
    }

    internal void OpenGallery()
    {
        FieldKit.Show(this, true);
        Gallery.Show(_settings);
        FieldKit.Show(GalleryBox, true);
        FieldKit.Show(Body, false);
        Motion.Appear(GalleryBox);
        GalleryBox.BringIntoView(); // 下の方で開いても、一覧の頭が見える
        Gallery.FocusFilter();
    }

    private void OnCloseGallery(object sender, RoutedEventArgs e) => CloseGallery();

    /// <summary>動作の一覧を閉じる(選ぶのをやめる)。開いていなければ偽。</summary>
    internal bool CloseGallery()
    {
        if (!HideGallery())
        {
            return false;
        }

        if (_action is null)
        {
            Cancelled?.Invoke();
        }

        return true;
    }

    internal bool HideGallery()
    {
        if (GalleryBox.Visibility != Visibility.Visible)
        {
            return false;
        }

        LeaveFor(GalleryBox, _action is null ? null : ChangeButton); // 動作がまだ無ければ、一緒に畳むボタンには渡さない(行き先は Cancelled を受ける側)
        FieldKit.Show(GalleryBox, false);
        FieldKit.Show(Body, true);
        FieldKit.Show(this, _action is not null);
        return true;
    }

    /// <summary>開いている一覧(動作・アプリ)を閉じる(Esc)。どれも開いていなければ偽。</summary>
    internal bool CloseOpen() => CloseGallery() || OpenApps.Close() || CloseApps.Close();

    /// <summary>まだ決まっていないか、登録できない形の所。どこも要らなければ null(行き先のページ・画面・長さ・決まった音量は、置いてすぐ決める物なので、いつもその欄を返す)。</summary>
    internal FrameworkElement? FirstNeed()
    {
        var code = _action is null ? null : PanelRules.CheckAction(_action, _settings.Panel);
        var bad = code is not null;
        return _action switch
        {
            OpenAction { Kind: "app", Target.Length: 0 } => FromAppButton,
            CloseAction { Exe.Length: 0 } => CloseFromAppButton,
            PageAction p => OpensFolder(p) ? null : PageTargetBox, // フォルダは、置いた時に行き先も決まっている
            AppAction { Command: "openTab" } => AppTabBox,
            OpenAction when bad => TargetBox,
            KeysAction { Steps.Count: > 0 } when bad => HoldCheck,
            KeysAction when bad => CaptureButton,
            KeyDialAction when bad => KeyDial.Need(),
            ScriptAction when bad => ScriptPathBox,
            TextAction when bad => TypeBox,
            AudioAction when bad => code switch { "audio_preset" => AudioPresetBox, "audio_step" => AudioStepBox, "audio_level" => AudioLevelBox, "audio_device" => AudioDeviceBox, "audio_voice" when AudioExeBox.Visibility != Visibility.Visible => AudioTargetBox, _ => AudioExeBox },
            AudioAction { Command: "set" } => AudioLevelBox,
            SoundAction when bad => code switch { "sound_volume" => SoundVolumeBox, "sound_mode" => SoundModeBox, _ => SoundPathBox },
            TimerAction { Kind: "countdown" } => bad && code != "timer_length" ? SoundPathBox : TimerMinBox,
            TimerAction { Kind: "counter" } when bad => TimerStepBox,
            CloseAction when bad => CloseExeBox,
            ObsAction when bad => ObsNamePick.Visibility == Visibility.Visible && ObsNameBox.Visibility != Visibility.Visible ? ObsNamePick : ObsNameBox,
            _ => null,
        };
    }
}
