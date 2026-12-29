// 選んだボタンの欄(パネルの編集の右): 見た目と動作を下書きから出し、直した物を PanelEditor へ渡す。保存できるか・書きかけに残すかは PanelEditor が決める。
// 動作の欄(ActionFields)は、ボタンの動作・トグルの側・マルチの 1 段・長く押した時の動作とそのマルチの 1 段で、同じ物を 1 つずつ持つ。今直している所の欄が Fields(長く押した時の方は FieldsOf(true))。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class ButtonInspector : UserControl
{
    private PanelButtonDef? _draft;
    private (string? Id, int Part) _key;
    private (string Text, bool SideB)? _pictureError; // 画像を記号にできなかった文
    private bool _lit, _same, _rendering;

    public ButtonInspector()
    {
        InitializeComponent();
        FieldKit.AddSwatches(ColorList, null, color => Change(d => d with { Color = color! }));
        FieldKit.AddSwatches(ColorBList, Strings.Get("Toggle_SameAsA"), color => ChangeToggle(t => t with { ColorB = color }));
        foreach (var pick in new[] { IconPick, IconBPick })
        {
            var sideB = pick.ForB;
            pick.Picked += icon => Owner.SetIcon(icon, sideB);
            pick.PictureAsked += () => Owner.PickPicture(sideB);
            pick.Dropped += path => UsePicture(path, sideB);
        }

        DropMark.Take(Stage, StageMark, path => UsePicture(path, ShowsB)); // 鍵の絵の上: 見えている側へ
        Live.Edited += live => Change(d => d with { Live = live });
        foreach (var fields in All)
        {
            var isLong = fields == LongRoot || fields == LongMulti.Fields;
            fields.Edited += edit => Owner.OnEdited(edit, isLong);
            fields.Picked += item => Owner.ChangeAction(item, inner: fields.ForInner, isLong);
            fields.ApproveAsked += () => Owner.AskApprove(isLong);
            fields.FolderAsked += id =>
            {
                Owner.OpenPage(id);
                Owner.Board.FocusCell(); // 押したボタンは、開いたページには無い
            };
            fields.Pick = kind => Owner.Pick(kind);
        }

        LongRoot.Cancelled += () =>
        {
            Owner.RefreshLooks(); // 札を、選び始める前の所へ戻す
            if (FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is null)
            {
                LongChoice?.Focus(); // 一覧の中にいた時だけ。ほかの欄にいるなら動かさない
            }
        };
    }

    /// <summary>この欄の持ち主。</summary>
    internal PanelEditor Owner
    {
        get;
        set
        {
            field = value;
            Multi.Owner = LongMulti.Owner = value;
        }
    } = null!;

    internal void Attach(AppHost host)
    {
        Live.Host = host;
        foreach (var fields in All)
        {
            fields.Host = host;
        }
    }

    private ActionFields[] All => [Root, SideFields, Multi.Fields, LongRoot, LongMulti.Fields];

    /// <summary>長く押した時の、選んである札。</summary>
    private RadioButton? LongChoice => LongModes.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);

    /// <summary>今直している動作の欄(トグルなら A か B、マルチなら開いている段、ほかは根)。</summary>
    internal ActionFields Fields => _draft?.Action switch { ToggleAction => SideFields, MultiAction => Multi.Fields, _ => Root };

    /// <summary>直している動作の欄。isLong は長く押した時の動作の方。</summary>
    internal ActionFields FieldsOf(bool isLong) => !isLong ? Fields : _draft?.LongAction is MultiAction ? LongMulti.Fields : LongRoot;

    /// <summary>「キーを押して登録」が待っている。</summary>
    internal bool Capturing => All.Any(f => f.Capturing);

    /// <summary>今の下書きを「試す」で動かせる(保存できる形になっている)。</summary>
    internal bool CanTry { get; private set; }

    // ===== 見せる =====

    /// <summary>下書きを欄に出す。part と longPart は直している所(普段の動作と、長く押した時の動作)、cell は端末での升の広さ、on は「次に押すと B」、lit は「点いている時」を見ている。</summary>
    internal void Show(PanelButtonDef d, int part, int longPart, Settings s, Size cell, bool on, bool lit)
    {
        _same = (d.Id, part) == _key;
        if (!_same)
        {
            IconPick.Close();
            IconBPick.Close();
            _pictureError = null;
            FieldKit.Put(LabelBBox, LabelBBox.Text); // 今は畳んである欄の分も(次に出た時に、前のボタンの文が戻る)
        }

        (_draft, _key, _lit) = (d, (d.Id, part), lit);
        _rendering = true;
        PositionText.Text = $"{d.Row + 1}-{d.Col + 1}";
        FieldKit.SetText(LabelBox, d.Label, _same);
        FieldKit.SelectSwatch(ColorList, d.Color);
        ColorName.Text = Strings.TryGet("Color_" + d.Color) ?? "";
        ShowIcon(IconPick, d.Icon, d.Action is OpenAction { Kind: "app" });

        // 誤りの置き場: 見た目(ラベル・記号・値)、今直している動作(その欄が出す)、トグル・マルチの全体(今直している所の誤りと違う時)、長く押した時の組み合わせ
        var looks = PanelRules.CheckLooks(d);
        CanTry = PanelEditor.ErrorOf(d, s.Panel) is null;
        FieldKit.ShowError(LabelError, looks is null or "live_source" or "exe_icon" ? null : PanelEditor.ErrorText(looks));
        FieldKit.ShowError(IconError, looks == "exe_icon" ? PanelEditor.ErrorText(looks) : PictureNote(d.Icon, sideB: false));
        Live.Show(d.Id, d.Live, s, looks == "live_source" ? PanelEditor.ErrorText(looks) : null, own: d.Action is TimerAction or AudioAction { Dial: true });
        FieldKit.Show(Live, d.Action is not KeyDialAction || looks == "live_source"); // キーのつまみの面には、値を出す所が無い
        PinCheck.IsChecked = d.Pinned;
        PinMiss.Text = string.Join('\n', new[] { Owner.PinMisses(d), Owner.PinBack(d) }.Where(t => t.Length > 0));
        FieldKit.Show(PinMiss, PinMiss.Text.Length > 0);

        Root.Show((d.Id, 0), d.Action, s);
        FieldKit.Show(ToggleFields, d.Action is ToggleAction);
        FieldKit.Show(Multi, d.Action is MultiAction);
        if (d.Action is ToggleAction t)
        {
            ShowToggle(t, part, on, part == 1 && IsLongLabelB(t) ? PanelEditor.ErrorText("label_too_long") : OuterError(t, part, s)); // B の名前の誤りは、A の誤りに隠さない
            SideFields.Show((d.Id, part), PanelEditor.Parts(t).ElementAtOrDefault(part), s, Strings.Format("Field_SideAction", part == 0 ? "A" : "B"));
        }
        else if (d.Action is MultiAction m)
        {
            Multi.Show(d.Id, m, part, s, OuterError(m, part, s));
        }

        ShowLong(d, longPart, s);
        _rendering = false;

        // 鍵の絵: 端末での升と同じ比で、欄に収まる大きさ
        var scale = Math.Min(1.3, Math.Min(172 / cell.Width, 118 / cell.Height));
        (Preview.Cell, Preview.Width, Preview.Height) = (cell, Math.Round(cell.Width * scale), Math.Round(cell.Height * scale));
        ShowTyped();
    }

    /// <summary>トグル・マルチの全体の誤り。今直している所の誤りと同じなら、その欄が出すので null。</summary>
    private static string? OuterError(ButtonAction root, int part, Settings s) =>
        PanelRules.CheckAction(root, s.Panel) is { } code && (PanelEditor.Parts(root).ElementAtOrDefault(part) is not { } at || PanelRules.CheckAction(at, s.Panel) != code) ? PanelEditor.ErrorText(code) : null;

    /// <summary>
    /// 長く押した時の組。普段の動作が、押し方に自分の意味を持つ物(押している間だけ・つまみ・タイマー類)なら、札を畳んで理由だけを出す。
    /// 長く押した時の動作があるまま普段の動作をそれに替えた書きかけでは、ここで「なし」を選んで直せるように、札を出したまま赤い文で出す。
    /// </summary>
    private void ShowLong(PanelButtonDef d, int part, Settings s)
    {
        var action = d.LongOnly ? null : d.LongAction;
        var own = d.Action.OwnTouch;
        if (own && action is null)
        {
            LongRoot.HideGallery();
        }

        LongRoot.Show((d.Id, 0), action, s);
        FieldKit.Show(LongMulti, action is MultiAction);
        if (action is MultiAction m)
        {
            LongMulti.Show(d.Id, m, part, s, OuterError(m, part, s));
        }

        var mode = LongRoot.Choosing ? LongMode.Action : PanelEditor.ModeOf(d);
        foreach (var radio in LongModes.Children.OfType<RadioButton>())
        {
            radio.IsChecked = (string)radio.Tag == mode.ToString();
        }

        var none = own && mode == LongMode.None;
        if (none)
        {
            FieldKit.LeaveFor(LongModes, Root.ChangeButton); // 「なし」を選んで直した
        }

        FieldKit.Show(LongModes, !none);
        LongNote.Text = none ? PanelEditor.ErrorText(PanelRules.CheckLong(d with { LongOnly = true })!) : mode == LongMode.Only ? Strings.Get("Long_OnlyNote") : "";
        FieldKit.Show(LongNote, LongNote.Text.Length > 0);
        FieldKit.ShowError(LongError, PanelRules.CheckLong(d, s.Panel) is ("long_hold" or "long_dial" or "long_timer" or "long_toggle") and { } code ? PanelEditor.ErrorText(code) : null);
    }

    private void ShowToggle(ToggleAction t, int part, bool on, string? error)
    {
        (SideA.IsChecked, SideB.IsChecked) = (part == 0, part == 1);
        ToggleNextText.Text = Strings.Format("Toggle_Next", on ? "B" : "A");
        FieldKit.Show(LooksBFields, part == 1);
        FieldKit.SetText(LabelBBox, t.LabelB ?? "", _same);
        FieldKit.SelectSwatch(ColorBList, t.ColorB);
        ShowIcon(IconBPick, t.IconB, allowExe: false);
        FieldKit.ShowError(IconBError, PictureNote(t.IconB, sideB: true));
        FieldKit.ShowError(ToggleError, error);
    }

    /// <summary>鍵の絵が、トグルの B の側を見せているか(B を直している時と、「点いている時」を見ている時)。</summary>
    private bool ShowsB => _draft?.Action is ToggleAction && (_lit || _key.Part == 1);

    private void ShowIcon(IconPicker pick, string? icon, bool allowExe) =>
        pick.Show(icon, allowExe, Owner.ArtOf(_draft!, icon), Owner.IsReading(_draft!.Id, pick.ForB));

    /// <summary>記号の欄の下の文: 画像を記号にできなかった・今の画像のファイルが無い。</summary>
    private string? PictureNote(string? icon, bool sideB) =>
        _pictureError is { } e && e.SideB == sideB ? e.Text : PanelLimits.PictureOf(icon) is not null && Owner.PictureOf(icon) is null ? Strings.Get("Picture_Missing") : null;

    /// <summary>画像を記号にできなかった文を、その記号の欄の下に出す(次に何かを直すまで)。B の側の欄を出していなければ偽。</summary>
    internal bool ShowPictureError(string text, bool sideB)
    {
        if (sideB && LooksBFields.Visibility != Visibility.Visible)
        {
            return false;
        }

        _pictureError = (text, sideB);
        var block = sideB ? IconBError : IconError;
        FieldKit.ShowError(block, text);
        block.BringIntoView();
        return true;
    }

    private void UsePicture(string path, bool sideB)
    {
        if (_draft is { } d)
        {
            _ = Owner.UsePictureAsync(d.Id, sideB, path);
        }
    }

    /// <summary>打っている途中の文字まで入れて、鍵の絵と残りの字数を出す。</summary>
    private void ShowTyped()
    {
        if (_draft is not { } d)
        {
            return;
        }

        LabelCount.Text = FieldKit.LabelLeft(LabelBox.Text);
        d = d with { Label = LabelBox.Text };
        var sideB = d.Action is ToggleAction && _key.Part == 1;
        if (sideB)
        {
            d = d with { Action = (ToggleAction)d.Action with { LabelB = LabelBBox.Text.Length == 0 ? null : LabelBBox.Text } };
        }

        var look = KeyLook.Of(d, _lit || sideB, icon => Owner.ArtOf(d, icon));
        if (look != Preview.Look)
        {
            Preview.Look = look; // 部品の側は実体で比べるので、同じ見た目を入れても描き直してしまう
        }
    }

    /// <summary>次の Show で、打っている途中の欄も書き直す(選び替え・元に戻す・書きかけをやめる)。</summary>
    internal void Reset()
    {
        _key = default;
        Live.Reset();
        Root.Reset();
        SideFields.Reset();
        Multi.Reset();
        LongRoot.Reset();
        LongMulti.Reset();
    }

    /// <summary>断った文をやめる(どこかを直した時)。</summary>
    internal void ClearMessages()
    {
        _pictureError = null;
        Root.ClearMessage();
        SideFields.ClearMessage();
        Multi.ClearMessage();
        LongRoot.ClearMessage();
        LongMulti.ClearMessage();
    }

    internal void Disarm()
    {
        foreach (var fields in All)
        {
            fields.Disarm();
        }
    }

    // ===== フォーカス =====

    /// <summary>欄の先頭(ラベル)へ。</summary>
    internal void FocusFirst()
    {
        LabelBox.Focus();
        LabelBox.SelectAll();
    }

    /// <summary>動作を選んだばかり: まだ決まっていない所へ。どこも無ければラベルへ(トグルの側・マルチの段・長く押した時の動作は、その「変える」へ)。</summary>
    internal void FocusNeed(bool isLong = false)
    {
        UpdateLayout(); // 初めて出す欄は、並べるまで「見えていない」ので、フォーカスを受け取れない
        var fields = FieldsOf(isLong);
        if ((fields.FirstNeed() ?? (fields == Root ? null : fields.ChangeButton)) is { } need)
        {
            need.Focus();
        }
        else
        {
            FocusFirst();
        }
    }

    /// <summary>保存できない所へ(書きかけの案内から)。見た目、動作、長く押した時の順。トグルの側・マルチの段の中なら、そこを開く。</summary>
    internal void FocusError()
    {
        if (_draft is not { } d || Owner.Host?.Settings.Panel is not { } panel)
        {
            return;
        }

        var isLong = PanelRules.CheckAction(d.Action, panel) is null && d.LongAction is not null;

        if (LabelError.Visibility == Visibility.Visible)
        {
            LabelBox.Focus();
        }
        else if (Live.FocusError())
        {
            return;
        }
        else if (PanelRules.CheckLooks(d) == "exe_icon") // 欄の下の文は、画像の事のこともある(書きかけとは別)
        {
            IconPick.ChangeButton.Focus();
        }
        else if (LongError.Visibility == Visibility.Visible && PanelRules.CheckAction(d.Action, panel) is null)
        {
            LongChoice?.Focus(); // 組み合わせの誤り: 「なし」を選ぶか、普段の動作を替える
        }
        else
        {
            var (root, multi) = isLong ? (d.LongAction!, LongMulti) : (d.Action, Multi);
            var bad = PanelEditor.Parts(root).ToList().FindIndex(a => PanelRules.CheckAction(a, panel) is not null);
            var delay = (root as MultiAction)?.Steps.ToList().FindIndex(MultiSteps.IsBadDelay) ?? -1;
            if (root is MultiAction { Steps.Count: > MultiAction.MaxSteps })
            {
                multi.StepRemoveButton.Focus(); // 段が多すぎる
            }
            else if (delay >= 0 && (bad < 0 || delay <= bad))
            {
                Owner.SelectPart(delay, isLong);
                multi.DelayBox.Focus();
            }
            else if (bad < 0 && root is ToggleAction t && IsLongLabelB(t))
            {
                Owner.SelectPart(1);
                LabelBBox.Focus();
            }
            else
            {
                if (bad >= 0)
                {
                    Owner.SelectPart(bad, isLong);
                }

                FocusNeed(isLong);
            }
        }
    }

    /// <summary>開いている一覧(動作・アプリ・記号)を閉じる(Esc)。どれも開いていなければ偽。</summary>
    internal bool CloseOpen() => Fields.CloseOpen() || All.Any(f => f.CloseOpen()) || Live.CloseOpen() || IconPick.Close() || IconBPick.Close();

    // ===== 直す =====

    private void Change(Func<PanelButtonDef, PanelButtonDef> change)
    {
        if (!_rendering)
        {
            Owner.Apply(change);
        }
    }

    private void ChangeToggle(Func<ToggleAction, ToggleAction> change) => Change(d => d.Action is ToggleAction t ? d with { Action = change(t) } : d);

    private void OnPin(object sender, RoutedEventArgs e) => Owner.SetPinned(PinCheck.IsChecked == true);

    private void OnLabelTyping(object sender, TextChangedEventArgs e)
    {
        if (!_rendering)
        {
            ShowTyped();
        }
    }

    private void OnLabelBTyping(object sender, TextChangedEventArgs e) => OnLabelTyping(sender, e);

    private void OnFieldEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnFieldCommit(sender, e);
        }
    }

    /// <summary>ラベルの欄を離れたか Enter。</summary>
    private void OnFieldCommit(object sender, RoutedEventArgs e)
    {
        if (_rendering || _draft is not { } d)
        {
            return;
        }

        if (sender == LabelBox && LabelBox.Text != d.Label)
        {
            Change(x => x with { Label = LabelBox.Text });
        }
        else if (sender == LabelBBox && d.Action is ToggleAction t && LabelBBox.Text != (t.LabelB ?? ""))
        {
            var text = LabelBBox.Text;
            ChangeToggle(x => x with { LabelB = text.Length == 0 ? null : text }); // 空なら A と同じ
        }
    }

    /// <summary>B の側の名前が長すぎる。</summary>
    private static bool IsLongLabelB(ToggleAction t) => new StringInfo(t.LabelB ?? "").LengthInTextElements > PanelLimits.MaxLabel;

    /// <summary>長く押した時の札。「別の動作」で、前に書いた物も無ければ、一覧を出す(選ぶまでは何も変えない)。</summary>
    private void OnLongMode(object sender, RoutedEventArgs e)
    {
        if (_rendering || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        LongRoot.HideGallery();
        if (!Owner.SetLongMode(Enum.Parse<LongMode>(tag)))
        {
            LongRoot.OpenGallery();
        }
    }

    private void OnSideChecked(object sender, RoutedEventArgs e)
    {
        if (!_rendering && sender is RadioButton { Tag: string tag })
        {
            Owner.SelectPart(tag == "1" ? 1 : 0);
        }
    }
}
