// 動作の欄のうち、OBS の操作: 場面と入力の名前。つながっている間は OBS の一覧から選び(打ち込みもできる)、つながっていない間は打ち込みだけ。
// 保存してある名前が一覧に無くても消さない(OBS で名前を変えたか、場面の一覧ごと替えている)。打っている途中の欄は、つながっても引っ込めない。
using System.Windows.Automation;
using System.Windows.Controls;
using DeskSlate.Core;
using static DeskSlate.App.FieldKit;

namespace DeskSlate.App;

public partial class ActionFields
{
    private const string Manual = "*", Named = "n:"; // 選びの印。名前には前に n: を付ける(「*」という名前の場面と分ける)

    private void RenderObs(ObsAction o, string? error)
    {
        ObsNote.Text = Strings.TryGet("Obs_Note_" + o.Command) ?? "";
        ShowError(ObsError, error);
        FieldKit.Show(ObsNamePanel, o.Named);
        if (!o.Named)
        {
            return;
        }

        var (status, name) = (Host?.Obs.Status, o.Name ?? "");
        var names = (o.Command == "scene" ? status?.Scenes : status?.Inputs) ?? [];
        var known = names.Contains(name);
        var typing = names.Count == 0 || _manualTarget || ObsNameBox.IsFocused || (name.Length > 0 && !known);
        ObsNameCaption.Text = Strings.Get(o.Command == "scene" ? "Obs_Scene" : "Obs_Input");
        AutomationProperties.SetName(ObsNamePick, ObsNameCaption.Text);
        AutomationProperties.SetName(ObsNameBox, ObsNameCaption.Text);

        SetItems(ObsNamePick, [.. names.Select(n => (Named + n, n)), (Manual, Strings.Get("Obs_Manual"))]);
        Select(ObsNamePick, typing ? Manual : Named + name);
        SetText(ObsNameBox, name);
        FieldKit.Show(ObsNameBox, typing);
        if (names.Count == 0)
        {
            LeaveFor(ObsNamePick, ObsNameBox); // OBS が閉じて一覧が消えた
        }

        FieldKit.Show(ObsNamePick, names.Count > 0);
        var note = names.Count == 0 ? status?.Link == ObsLink.Connected ? "Obs_NameNone" : "Obs_NameOffline"
            : name.Length > 0 && !known ? "Obs_NameGone" : null;
        ShowError(ObsNameNote, note is null ? null : Strings.Get(note));
    }

    private void OnObsNamePicked(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || _action is not ObsAction o || TagOf(ObsNamePick) is not { } tag)
        {
            return;
        }

        _manualTarget = tag == Manual;
        if (_manualTarget)
        {
            _same = true;
            Render();
            ObsNameBox.Focus();
        }
        else if (tag[Named.Length..] is var name && name != o.Name)
        {
            SetObsName(name);
        }
    }

    /// <summary>場面か入力の名前。登録できる名前なら、それをラベルの案にする。</summary>
    internal void SetObsName(string name)
    {
        if (_action is ObsAction o)
        {
            var next = o with { Name = name.Length == 0 ? null : name };
            Edit(next, PanelRules.CheckObs(next) is null ? PanelEdit.NameOf(next) : null);
        }
    }
}
