// パネルの編集の、動かす側: スクリプトの承認(INV-6)・「試す」・ボタンを消す確かめ。
// 承認は、確かめに出した物と同じ物だけを通す: 出している間に、選び・場所・引数・ファイルの中身のどれかが変わったら承認しない。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DeskSlate.Core;
using DeskSlate.Link;

namespace DeskSlate.App;

public partial class PanelEditor
{
    private bool _trying;

    // ----- スクリプトの承認 -----

    /// <summary>承認の確かめ(画面設計書 §3.3): 場所と引数の全部・大きさ・更新・SHA-256 の先頭 12 文字。出した事実をそのまま承認に使う。isLong は長く押した時の動作の方。</summary>
    internal void AskApprove(bool isLong = false)
    {
        if (_draft is not { } d || CurrentOf(isLong) is not ScriptAction script)
        {
            return;
        }

        if (ScriptApproval.Inspect(script.Path) is not { } facts)
        {
            Inspector.FieldsOf(isLong).ShowScriptState(ScriptStatus.Missing, null);
            return;
        }

        var part = PartOf(isLong);
        List<Fact> rows = [new(Strings.Get("Approve_Path"), facts.Path)];
        if (script.Args.Count > 0)
        {
            rows.Add(new(Strings.Get("Approve_Args"), JoinArgs(script.Args)));
        }

        rows.AddRange(
        [
            new(Strings.Get("Approve_Size"), Strings.Format("Approve_SizeValue", facts.Bytes)),
            new(Strings.Get("Approve_Modified"), facts.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            new("SHA-256", facts.Sha256[..12] + "..."),
        ]);
        _ask(new Confirmation(Glyphs.Shield, Strings.Get("Approve_Title"), Strings.Get("Approve_Body"), Strings.Get("Approve_Ok"), _ =>
        {
            if (_draft?.Id == d.Id && PartOf(isLong) == part && CurrentOf(isLong) is ScriptAction now && now.Path == script.Path && now.Args.SequenceEqual(script.Args)
                && ScriptApproval.Inspect(script.Path)?.Sha256 == facts.Sha256)
            {
                ApplyCurrent(ScriptApproval.Approve(now, facts, Now()), isLong);
            }
            else
            {
                Refresh(force: true);
                Say(Strings.Get("Approve_Stale"));
            }
        }, rows, Strings.Get("Approve_Note"), Wait: true));
    }

    // ----- 試す・消す -----

    private void OnTry(object sender, RoutedEventArgs e) => _ = TrySelectedAsync();

    private void OnTryLong(object sender, RoutedEventArgs e) => _ = TrySelectedAsync(longPress: true);

    /// <summary>
    /// 選んだボタンを PC 側で 1 回動かす(FR-5)。非常停止・動作の種類のオフ・入力を送らないアプリの判定は PanelRunner が通す。
    /// longPress は長く押した時の動作の方(長く押した時だけ動くボタンは、付けなくても動く)。
    /// </summary>
    internal async Task TrySelectedAsync(bool longPress = false)
    {
        if (_host is not { } host || _draft is not { } d)
        {
            return;
        }

        _trying = true;
        var pressed = Focused as UIElement; // 押せない間は、フォーカスが外れる
        TryButton.IsEnabled = TryLongButton.IsEnabled = false;
        try
        {
            // 実行する側は端末の押下と同じく今の状態で決まる(状態を持つ値の付いたトグル)。成功したら、その側を wasOn に渡す
            var wasOn = host.Settings.Panel.Find(d.Id)?.Button is { } saved && saved.ActionFor(longPress) is ToggleAction ? PanelRunner.IsOn(saved, host.LiveStateOf) : (bool?)null;
            var r = await host.Runner.TryAsync(d.Id, CancellationToken.None, longPress).ConfigureAwait(true);
            if (r.Ok && wasOn is { } on)
            {
                await host.ToggleDoneAsync(d.Id, on).ConfigureAwait(true); // 端末の押下と同じく、成功したときだけ反転して保存
            }

            if (_draft?.Id == d.Id)
            {
                ShowTryResult(r, ActionsOf(d).Count < 2 ? null : longPress ? "Try_Long" : "Try_Short"); // 待つ間に別のボタンを選んでいたら出さない
            }
        }
        finally
        {
            _trying = false;
            Refresh(force: true); // 書きかけなら押せないまま
            if (pressed is not null && Focused == pressed && Window.GetWindow(this) is { IsActive: true })
            {
                pressed.Focus(); // もう一度試せるように戻す(待つ間にほかへ移っていたら動かさない)
            }
        }
    }

    /// <summary>「試す」の結果を札で出す(成功 = 差し色のチェック、断り・失敗 = 注意の三角)。how は、試した動作が 2 つある時の頭(「長く押した時: …」)。</summary>
    internal void ShowTryResult(ButtonResultMsg r, string? how = null)
    {
        var text = ResultText(r.Ok ? "ok" : r.Reason ?? "", r.Detail);
        FieldKit.Show(TryResultChip, true);
        TryResultText.Text = how is null ? text : Strings.Format(how, text);
        TryResultGlyph.Text = r.Ok ? Glyphs.Check : Glyphs.Warning;
        TryResultGlyph.Foreground = TryResultText.Foreground = (Brush)FindResource(r.Ok ? "AccentBrush" : "WarningBrush");
        TryResultChip.Background = (Brush)FindResource(r.Ok ? "AccentSoftBrush" : "WarningSoftBrush");
        Motion.Appear(TryResultChip);
    }

    private void OnDeleteButton(object sender, RoutedEventArgs e) => AskDeleteButton();

    internal void AskDeleteButton()
    {
        if (_draft is not { } d)
        {
            return;
        }

        Board.CancelDrag(); // マウスで押したままの Delete: 確かめの裏で引かせない
        var name = d.Label.Length > 0 ? d.Label : Strings.Get("Btn_NoLabel");
        _ask(new Confirmation(Glyphs.Delete, Strings.Format("Confirm_Delete", name), "", Strings.Get("Confirm_DeleteOk"), _ =>
        {
            if (_draft?.Id == d.Id)
            {
                RemoveButton(_draft);
                Board.FocusCell();
            }
        }, Danger: true));
    }
}
