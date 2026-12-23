// 動作 1 つの欄: ButtonAction を受けて、直した物を Edited で返すだけ(保存・書きかけ・元に戻すは PanelEditor)。ボタンの動作・長く押した時の動作・トグルの A と B・マルチの 1 段で使い回す。
// 動作に入れられない入力(数でない字・5 つ目のキーなど)は、文を出して打った物を残し、外へは出さない。文字の欄は離れた時か Enter で出す(直す側は ActionFields.Edit.cs)。
// 同じ所(key)を描き直す間は、打っている途中の欄を触らない。動作の中身はどこにも記録しない(INV-11)。
using System.Globalization;
using System.Windows;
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
    private (string? Id, int Part) _key; // 出しているボタンと所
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
        ShowTail(TargetBox);
        ShowTail(ScriptPathBox);
        Gallery.Picked += item =>
        {
            HideGallery();
            Picked?.Invoke(item);
        };
        OpenApps.Picked += row => MakeFromApp(row.Exe, row.Path!);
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

    /// <summary>長く押した時の動作(トグルと、押している間だけ押すキーは選べない)。</summary>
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

    /// <summary>「キーを押して登録」が待っている。</summary>
    internal bool Capturing => CaptureButton.IsChecked == true;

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
            foreach (var box in new[] { TargetBox, OpenArgsBox, ScriptPathBox, ScriptArgsBox, TypeBox, AudioExeBox, AudioStepBox })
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

    private void Refuse(string code)
    {
        _message = PanelEditor.ErrorText(code);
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
            KindGlyph.Text = _action is null ? "" : ActionCatalog.Of(_action)?.Glyph ?? Glyphs.KindOf(_action);
            KindText.Text = _action is null ? "" : ActionCatalog.NameOf(_action);
            FieldKit.Show(this, _action is not null || Choosing);
            FieldKit.Show(Head, _action is not null);
            FieldKit.Show(UnknownNote, _action is UnknownAction);
            foreach (var (fields, name) in new (UIElement, string)[]
            {
                (OpenFields, "open"), (KeysFields, "keys"), (MediaFields, "media"), (ScriptFields, "script"), (TextFields, "text"),
                (PageFields, "page"), (AudioFields, "audio"), (AppFields, "app"), (PowerFields, "power"),
            })
            {
                FieldKit.Show(fields, kind == name);
            }

            FieldKit.Show(KindOffNote, ActionCatalog.IsOff(kind, s));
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
        foreach (var block in new[] { OpenError, ScriptError, KeysError, TextError, PageError, AudioError, AppError, PowerError })
        {
            ShowError(block, null);
        }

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

                // 自分のページへ移るボタン(作りかけのまま DeskSlate を終えた時の残りも)。トグルの側とマルチの途中(見出しがある)では、戻るのに使う
                ShowError(PageError, error ?? (Caption.Text.Length == 0 && s.Panel.Pages.Any(x => PanelEdit.IsBlank(p, x.Id) && x.Buttons.Any(b => b.Id == _key.Id)) ? Strings.Get("Page_Same") : null));
                break;
            case AudioAction a:
                FieldKit.Show(AudioTargetPanel, a.Command != "preset");
                FieldKit.Show(AudioPresetPanel, a.Command == "preset");
                if (a.Command == "preset")
                {
                    FillPresets(a.Preset, s.MixerPresets);
                }
                else
                {
                    FillTargets(Host, AudioTargetBox, AudioExeBox, a.Target, _manualTarget, SetText);
                }

                Select(AudioCommandBox, a.Command);
                FieldKit.Show(AudioStepPanel, a.Command is "up" or "down");
                if (_message is null)
                {
                    SetText(AudioStepBox, a.Step.ToString(CultureInfo.InvariantCulture)); // 断った文を出している間は打った数字を残す
                }

                ShowError(AudioError, error);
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

    /// <summary>
    /// 対象の選び(音量と、値の「消音の状態」で同じ): 全体・マイク・音を出しているアプリ(ミキサーの行)・「exe 名を入れる」。
    /// 今の exe が一覧に無いか「exe 名を入れる」を選んだ後なら、下の欄を出してそこに exe 名を入れる。
    /// </summary>
    internal static void FillTargets(AppHost? host, ComboBox box, TextBox exeBox, string target, bool manual, Action<TextBox, string> setText)
    {
        host?.RefreshMixer();
        SetItems(box,
        [
            ("master", Strings.Get("Audio_master")), ("mic", Strings.Get("Audio_mic")),
            .. host?.Mixer?.AllRows.Where(r => r.Key != MixerService.SystemKey).Select(r => (r.Key, r.Key)) ?? [],
            ("*", Strings.Get("Audio_Manual")),
        ]);
        manual |= !box.Items.OfType<ComboBoxItem>().Any(i => (string)i.Tag == target);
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
    internal bool CloseOpen() => CloseGallery() || OpenApps.Close();

    /// <summary>まだ決まっていないか、登録できない形の所。どこも要らなければ null(行き先のページと画面は、いつも選ぶ所を返す)。</summary>
    internal FrameworkElement? FirstNeed()
    {
        var bad = _action is not null && PanelRules.CheckAction(_action, _settings.Panel) is not null;
        return _action switch
        {
            OpenAction { Kind: "app", Target.Length: 0 } => FromAppButton,
            PageAction => PageTargetBox,
            AppAction { Command: "openTab" } => AppTabBox,
            OpenAction when bad => TargetBox,
            KeysAction { Steps.Count: > 0 } when bad => HoldCheck,
            KeysAction when bad => CaptureButton,
            ScriptAction when bad => ScriptPathBox,
            TextAction when bad => TypeBox,
            AudioAction { Command: "preset" } when bad => AudioPresetBox,
            AudioAction a when bad => PanelRules.CheckAudio(a) == "audio_step" ? AudioStepBox : AudioExeBox,
            _ => null,
        };
    }
}
