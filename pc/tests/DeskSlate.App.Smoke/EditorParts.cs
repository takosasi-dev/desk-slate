// 確かめから見た、パネルの編集の部品の名前。画面は小さい部品に分かれているので、どこに何があるかをここ 1 か所にまとめる(確かめの本文は、入っている部品を知らなくてよい)。
// 動作の種類は、型の名前(open・keys…)でも選べるようにする: 画面の一覧は目的ごとの 45 行なので、型ごとに 1 つの行へ写す。
using System.Windows.Controls;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static class EditorParts
{
    /// <summary>型の名前 → 一覧の行。</summary>
    private static string KeyOf(string kind) => kind switch
    {
        "open" => "openUrl",
        "media" => "playPause",
        "audio" => "mute",
        "app" => "tab",
        "power" => "lock",
        "obs" => "obsStream",
        _ => kind,
    };

    extension(PanelCell cell)
    {
        public string KindGlyph => cell.Look?.Kind ?? "";

        public bool NeedsApproval => cell.Look?.Marks.Contains(Glyphs.Shield, StringComparison.Ordinal) == true;

        public bool Unsaved => cell.Look?.Marks.Contains(Glyphs.Rename, StringComparison.Ordinal) == true;
    }

    extension(PanelEditor ed)
    {
        // ----- 操作 -----

        /// <summary>そのマスに「再生/一時停止」のボタンを作る(中身は何でもよい確かめのため)。</summary>
        public void CreateAt(int row, int col) => ed.CreateAt(row, col, ActionCatalog.Get("playPause"));

        /// <summary>ボタンの動作を、一覧で選び直す。</summary>
        public void SetKind(string kind) => ed.ChangeAction(ActionCatalog.Get(KeyOf(kind)), inner: false);

        /// <summary>トグルの側かマルチの段の動作を、中の一覧で選び直す(中の一覧に無い物は選べない)。</summary>
        public void SetSubKind(string kind)
        {
            ed.Fields.OpenGallery();
            if (ed.Fields.Gallery.Rows.FirstOrDefault(r => r.Item.Key == KeyOf(kind)) is { } row)
            {
                ed.Fields.Gallery.Choose(row.Item);
            }

            ed.Fields.CloseGallery();
        }

        public void AddStep(KeyStep step) => ed.Fields.AddStep(step);

        public void SetTypedText(string text) => ed.Fields.SetTypedText(text);

        public void SetAudioStep(string text) => ed.Fields.SetAudioStep(text);

        public void SetDelay(string text) => ed.Inspector.Multi.SetDelay(text);

        public void ShowOpenApps() => ed.Fields.ShowOpenApps();

        public void MakeFromApp(string exe, string path) => ed.Fields.MakeFromApp(exe, path);

        public void ShowLiveApps() => ed.Inspector.Live.ShowLiveApps();

        public void PickLiveApp(string exe) => ed.Inspector.Live.LiveApps.Choose(ed.LiveAppsList.Items.Cast<WindowAppRow>().Single(r => r.Exe == exe));

        public void ShowRuleApps() => ed.PageProps.Rules.ShowRuleApps();

        public void PickRuleApp(string exe) => ed.PageProps.Rules.RuleApps.Choose(ed.RuleAppsList.Items.Cast<WindowAppRow>().Single(r => r.Exe == exe));

        // ----- 下絵 -----

        public ListBox CellGrid => ed.Board.Cells;

        public int GridColumns => ed.Board.Items.Max(c => c.Col) + 1;

        // ----- ボタンの欄 -----

        /// <summary>選んだボタンの欄の全体。</summary>
        public ButtonInspector EditorBody => ed.Inspector;

        /// <summary>今直している動作の欄(ボタンの動作か、トグルの側か、マルチの段)。</summary>
        public ActionFields Fields => ed.Inspector.Fields;

        /// <summary>ボタンの動作の「変える」。</summary>
        public Button ChangeButton => ed.Inspector.Root.ChangeButton;

        /// <summary>今直している所の見出し(トグルは「A の動作」、マルチは「ステップ 3」)。</summary>
        public TextBlock SubKindCaption => ed.Draft?.Action is MultiAction ? ed.Inspector.Multi.PartCaption : ed.Inspector.SideFields.Caption;

        public TextBox LabelBox => ed.Inspector.LabelBox;

        public TextBlock LabelError => ed.Inspector.LabelError;

        public IconPicker IconPick => ed.Inspector.IconPick;

        public TextBlock IconError => ed.Inspector.IconError;

        // ----- トグル -----

        public StackPanel ToggleFields => ed.Inspector.ToggleFields;

        public RadioButton SideA => ed.Inspector.SideA;

        public TextBlock ToggleNextText => ed.Inspector.ToggleNextText;

        public StackPanel LooksBFields => ed.Inspector.LooksBFields;

        public TextBox LabelBBox => ed.Inspector.LabelBBox;

        public WrapPanel ColorBList => ed.Inspector.ColorBList;

        public IconPicker IconBPick => ed.Inspector.IconBPick;

        public TextBlock ToggleError => ed.Inspector.ToggleError;

        // ----- マルチ -----

        public IReadOnlyList<MultiRow> MultiRows => ed.Inspector.Multi.Rows;

        public TextBlock MultiError => ed.Inspector.Multi.MultiError;

        public TextBox DelayBox => ed.Inspector.Multi.DelayBox;

        public Button StepRemoveButton => ed.Inspector.Multi.StepRemoveButton;

        public Button AddMultiStepButton => ed.Inspector.Multi.AddMultiStepButton;

        // ----- 動作の欄 -----

        public DockPanel KindOffNote => ed.Fields.KindOffNote;

        public TextBlock UnknownNote => ed.Fields.UnknownNote;

        public StackPanel OpenFields => ed.Fields.OpenFields;

        public TextBlock OpenError => ed.Fields.OpenError;

        public ComboBox OpenKindBox => ed.Fields.OpenKindBox;

        public TextBox TargetBox => ed.Fields.TargetBox;

        public StackPanel OpenAppPanel => ed.Fields.OpenAppPanel;

        public AppPicker OpenAppsPanel => ed.Fields.OpenApps;

        public ItemsControl OpenAppsList => ed.Fields.OpenApps.List;

        public ClickCheckBox FocusCheck => ed.Fields.FocusCheck;

        public StackPanel KeysFields => ed.Fields.KeysFields;

        public TextBlock KeysError => ed.Fields.KeysError;

        public TextBlock KeysNote => ed.Fields.KeysNote;

        public ClickCheckBox HoldCheck => ed.Fields.HoldCheck;

        public TextBlock HoldNote => ed.Fields.HoldNote;

        public ItemsControl StepsList => ed.Fields.StepsList;

        public System.Windows.Controls.Primitives.ToggleButton CaptureButton => ed.Fields.CaptureButton;

        public StackPanel MediaFields => ed.Fields.MediaFields;

        public TextBlock ScriptError => ed.Fields.ScriptError;

        public TextBlock ScriptStateText => ed.Fields.ScriptStateText;

        public TextBox ScriptPathBox => ed.Fields.ScriptPathBox;

        public StackPanel TextFields => ed.Fields.TextFields;

        public TextBox TypeBox => ed.Fields.TypeBox;

        public TextBlock TextCount => ed.Fields.TextCount;

        public TextBlock TextError => ed.Fields.TextError;

        public ComboBox PageTargetBox => ed.Fields.PageTargetBox;

        public StackPanel AudioTargetPanel => ed.Fields.AudioTargetPanel;

        public ComboBox AudioTargetBox => ed.Fields.AudioTargetBox;

        public TextBox AudioExeBox => ed.Fields.AudioExeBox;

        public ComboBox AudioCommandBox => ed.Fields.AudioCommandBox;

        public StackPanel AudioStepPanel => ed.Fields.AudioStepPanel;

        public TextBox AudioStepBox => ed.Fields.AudioStepBox;

        public TextBlock AudioError => ed.Fields.AudioError;

        public StackPanel AudioPresetPanel => ed.Fields.AudioPresetPanel;

        public ComboBox AudioPresetBox => ed.Fields.AudioPresetBox;

        public TextBlock AudioPresetNote => ed.Fields.AudioPresetNote;

        public ComboBox AppCommandBox => ed.Fields.AppCommandBox;

        public StackPanel AppTabPanel => ed.Fields.AppTabPanel;

        public ComboBox AppTabBox => ed.Fields.AppTabBox;

        public DockPanel AppPanicNote => ed.Fields.AppPanicNote;

        public StackPanel PowerFields => ed.Fields.PowerFields;

        public ComboBox PowerCommandBox => ed.Fields.PowerCommandBox;

        // ----- ボタンに出す値 -----

        public ComboBox LiveBox => ed.Inspector.Live.LiveBox;

        public TextBlock LiveNote => ed.Inspector.Live.LiveNote;

        public DockPanel LiveStateNote => ed.Inspector.Live.LiveStateNote;

        public TextBlock LiveRunningNote => ed.Inspector.Live.LiveRunningNote;

        public TextBlock LiveError => ed.Inspector.Live.LiveError;

        public StackPanel LiveMonitorPanel => ed.Inspector.Live.LiveMonitorPanel;

        public ComboBox LiveMonitorBox => ed.Inspector.Live.LiveMonitorBox;

        public StackPanel LiveMutePanel => ed.Inspector.Live.LiveMutePanel;

        public ComboBox LiveMuteBox => ed.Inspector.Live.LiveMuteBox;

        public TextBox LiveExeBox => ed.Inspector.Live.LiveExeBox;

        public StackPanel LiveRunningPanel => ed.Inspector.Live.LiveRunningPanel;

        public TextBox LiveRunningBox => ed.Inspector.Live.LiveRunningBox;

        public AppPicker LiveAppsPanel => ed.Inspector.Live.LiveApps;

        public ItemsControl LiveAppsList => ed.Inspector.Live.LiveApps.List;

        public TextBlock LiveAppsNone => ed.Inspector.Live.LiveApps.None;

        // ----- ページの設定 -----

        public TextBlock SizeError => ed.PageProps.SizeError;

        public ItemsControl RulesList => ed.PageProps.Rules.RulesList;

        public TextBox RuleExeBox => ed.PageProps.Rules.RuleExeBox;

        public AppPicker RuleAppsPanel => ed.PageProps.Rules.RuleApps;

        public ItemsControl RuleAppsList => ed.PageProps.Rules.RuleApps.List;

        public TextBlock RuleAppsNone => ed.PageProps.Rules.RuleApps.None;
    }

    extension(PageSettings props)
    {
        public ItemsControl RulesList => props.Rules.RulesList;

        public TextBlock RulesNote => props.Rules.RulesNote;

        public StackPanel RuleAddPart => props.Rules.RuleAddPart;

        public Button RulePickButton => props.Rules.RulePickButton;
    }
}
