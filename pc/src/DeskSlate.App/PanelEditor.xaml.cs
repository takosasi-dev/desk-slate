// P3 パネルの編集(画面設計書 §3.3・仕様書 FR-5〜FR-12)の親: 左のページの一覧・真ん中の下絵・右の欄をつなぎ、選んでいる物と下書きを持って見せる。
// 直す・写すは PanelEditor.Edit.cs、保存・元に戻す・書きかけは PanelEditor.Undo.cs、長く押した時の動作は PanelEditor.Long.cs、固定ボタンは PanelEditor.Pin.cs、ページと切り替えの決まりと書き出し・読み込みは PanelEditor.Pages.cs、記号の絵と自分の画像は PanelEditor.Pictures.cs、承認・試す・消すは PanelEditor.Run.cs、画面を持たない決まりは PanelEditor.Statics.cs。
// 部品はどれも使い続けて中身だけを替える(設定が変わるたびの描き直しで、フォーカスと、打ちかけの文字と、押している最中の物を失わない)。
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PanelEditor : UserControl
{
    /// <summary>幅の 3 段。</summary>
    private enum Stage { Narrow, Medium, Wide }

    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private Stage? _stage;
    private string? _pageId, _selectedId;
    private int _pageAt; // 開いているページの番号(そのページが消えたら、同じ所のページを開く)
    private (int Row, int Col)? _slot; // 選んでいる空のマス
    private int _part, _longPart; // 普段の動作と、長く押した時の動作の、直している所(トグルは A が 0・B が 1、マルチは段の番号)
    private PanelButtonDef? _draft; // 選んだボタンの下書き
    private Settings? _renderedSettings;
    private string _renderedObs = "";
    private string? _renderedKey;

    public PanelEditor()
    {
        InitializeComponent();
        (Board.Owner, PagesList.Owner, PageProps.Owner, Inspector.Owner) = (this, this, this, this);
        Gallery.Picked += PlaceAction;
        Gallery.DragStarted += (item, e) => Board.BeginPlace(item, e.GetPosition(Board.Host));
        SlotApps.Picked += row => CreateFromApp(row.Exe, row.Path!);
        foreach (var name in Templates)
        {
            var button = new Button { Content = Strings.Get("Template_" + name), Margin = new Thickness(0, 0, 8, 6) };
            button.Click += (_, _) => AddTemplatePage(name);
            FirstPages.Children.Add(button);
        }

        Arrange(Stage.Medium);
        SizeChanged += (_, e) =>
        {
            Arrange(e.NewSize.Width switch { >= 1000 => Stage.Wide, >= 760 => Stage.Medium, _ => Stage.Narrow });
            PagesList.Flow(_stage switch { Stage.Wide => 0, Stage.Medium when e.NewSize.Height >= 600 => 3, _ => 2 });
        };
    }

    // ===== つなぐ =====

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        (_host, _ask) = (host, ask);
        Inspector.Attach(host);
        Refresh(force: true);
    }

    internal AppHost? Host => _host;

    /// <summary>承認の時刻(確かめは決めた時刻を渡す)。</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>ファイルを選ぶ口(確かめは偽の選び口を渡す)。</summary>
    internal Func<PickKind, string?> Pick { get; set; } = DefaultPick;

    internal string? PageId => _pageId;

    internal string? SelectedId => _selectedId;

    internal PanelButtonDef? Draft => _draft;

    /// <summary>「キーを押して登録」が待っている(Esc と Ctrl+数字もその欄へ)。</summary>
    internal bool Capturing => Inspector.Capturing;

    private PanelPageDef? CurrentPage => _host?.Settings.Panel.Pages.FirstOrDefault(p => p.Id == _pageId);

    // ===== 並べ方 =====

    /// <summary>幅の段に合わせて、3 つの部品を置き直す。部品はそのまま(選びも打ちかけも残る)。</summary>
    private void Arrange(Stage stage)
    {
        if (stage == _stage)
        {
            return;
        }

        _stage = stage;
        var (wide, narrow) = (stage == Stage.Wide, stage == Stage.Narrow);
        const double pages = 180, side = 320, gap = 16, edge = 28;
        PagesCol.Width = new GridLength(wide ? pages : 0);
        PagesGap.Width = new GridLength(wide ? gap : 0);
        SideGap.Width = new GridLength(narrow ? 0 : gap);
        SideCol.Width = new GridLength(narrow ? 0 : side);
        MainRow.Height = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Grid.SetRow(PagesList, wide ? 1 : 0);
        Grid.SetColumn(PagesList, wide ? 0 : 2);
        PagesList.Margin = new Thickness(0, 0, 0, wide ? 0 : 10);
        Grid.SetRow(Side, wide ? 1 : narrow ? 2 : 0); // 中の段は、札の横から始めて欄を長く取る
        Grid.SetRowSpan(Side, wide || narrow ? 1 : 2);
        Grid.SetColumn(Side, narrow ? 2 : 4);
        Side.Margin = new Thickness(0, narrow ? gap : 0, 0, 0);
        Scroll.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        SubText.TextWrapping = narrow ? TextWrapping.NoWrap : TextWrapping.Wrap;
        SubText.ToolTip = narrow ? SubText.Text : null; // 狭い段は 1 行で切って、下絵を上へ
        Toast.Margin = new Thickness(edge + (wide ? pages + gap : 0), 0, edge + (narrow ? 0 : side + gap), 20); // 下絵の下に出す(欄の「試す」を隠さない)
    }

    // ===== 見せる =====

    /// <summary>設定のパネルか、動作の種類のオンとオフが変わったときだけ描き直す(force で必ず)。</summary>
    internal void Refresh(bool force = false)
    {
        if (_host is not { } host)
        {
            return;
        }

        var s = host.Settings;
        var obs = host.Obs.Status; // 設定の外の物はこれだけ: OBS がつながった・切れた・場面や入力が変わったら、名前の欄を描き直す
        var obsKey = $"{obs.Link}\n{string.Join('\n', obs.Scenes)}\n\n{string.Join('\n', obs.Inputs)}";
        if (!force && ReferenceEquals(s, _renderedSettings) && obsKey == _renderedObs)
        {
            return;
        }

        // 中身で比べる(保存のたびに一覧の実体が替わるので、参照では毎回違う)。
        // プリセットは選びに出す所(ID・名前・デバイス名)だけ比べる(今のプリセットは音量を変えるたびに中身が書き換わる)
        (_renderedSettings, _renderedObs) = (s, obsKey);
        var key = JsonSerializer.Serialize(new { s.Panel, s.AllowKeyActions, s.AllowScriptActions, s.AllowPowerActions, Obs = (string[])[$"{s.Obs.Enabled}", obsKey], s.Monitors, Presets = s.MixerPresets.Select(p => new { p.Id, p.Name, p.DeviceName }) }, SettingsStore.Options);
        if (!force && key == _renderedKey)
        {
            return;
        }

        _renderedKey = key;
        DropIfChanged(host);
        Render(s);
    }

    /// <summary>設定は同じまま見せ直す(「消えている時・点いている時」を替えた、長く押した時の動作を選ぶのをやめた)。</summary>
    internal void RefreshLooks()
    {
        if (_host is { } host)
        {
            Render(host.Settings);
        }
    }

    private void Render(Settings s)
    {
        var pages = s.Panel.Pages;
        var page = pages.FirstOrDefault(p => p.Id == _pageId) ?? pages.ElementAtOrDefault(Math.Clamp(_pageAt, 0, Math.Max(0, pages.Count - 1)));
        _pageId = page?.Id;
        FieldKit.Show(NoPagesPanel, page is null);
        FieldKit.Show(PageArea, page is not null);
        FieldKit.ShowUndo(UndoButton, CanUndo, RedoButton, _redo.Count > 0, MoreButton);
        var found = page?.Buttons.FirstOrDefault(b => b.Id == _selectedId);
        _selectedId = found?.Id;
        _draft = found is null ? null : DraftOf(found);
        if (page is null)
        {
            _slot = null;
            return;
        }

        _pageAt = pages.ToList().IndexOf(page);
        if (_slot is { } slot && (found is not null || slot.Row >= page.Rows || slot.Col >= page.Cols || page.Buttons.Any(b => (b.Row, b.Col) == slot)))
        {
            _slot = null; // 空のマスでなくなった(元に戻した・行と列を減らした)
        }

        foreach (var isLong in new[] { false, true })
        {
            PartOf(isLong) = Math.Clamp(PartOf(isLong), 0, Math.Max(0, Math.Min(_draft is { } at && RootOf(at, isLong) is { } root ? Parts(root).Count : 0, MultiAction.MaxSteps) - 1));
        }

        PagesList.Show(s.Panel, page.Id, p => p.Buttons.Count(NeedsApproval));

        var cells = new Dictionary<(int, int), CellInfo>();
        foreach (var b in page.Buttons)
        {
            cells.TryAdd((b.Row, b.Col), CellOf(b, s));
        }

        foreach (var pin in s.Panel.PinsOn(page).Where(x => x.State == PinState.Shown))
        {
            cells.TryAdd((pin.Button.Row, pin.Button.Col), FaintOf(pin));
        }

        Board.Show(page, cells, _draft is { } d ? (d.Row, d.Col) : _slot);
        ShowSide(s, page);
    }

    /// <summary>
    /// 下絵のボタン 1 つ。見た目は保存してある物(端末に出ている物)、種類の印と言葉は、書きかけがあればその動作。
    /// 注意の印(書きかけ・読めない・直す所・承認・PC でオフ。長く押した時の動作の分も)には言葉も付ける(色と形だけで伝えない)。
    /// </summary>
    private CellInfo CellOf(PanelButtonDef saved, Settings s)
    {
        var shown = _drafts.GetValueOrDefault(saved.Id) ?? saved;
        var parts = ActionsOf(shown).SelectMany(Parts).ToList();
        var marks = new List<(string Glyph, string Word)>();
        if (_drafts.ContainsKey(saved.Id))
        {
            marks.Add((Glyphs.Rename, Strings.Get("Draft_Mark")));
        }

        if (parts.Any(a => a is UnknownAction))
        {
            marks.Add((Glyphs.Warning, Strings.Get("Kind_unknown")));
        }
        else if (ReferenceEquals(shown, saved) && (ProblemOf(saved, s) ?? (ActionsOf(saved).Any(a => PanelEdit.IsBlank(saved, a, _pageId ?? "")) ? Strings.Get("Page_Same") : null)) is { } why)
        {
            marks.Add((Glyphs.Warning, why));
        }

        if (NeedsApproval(shown))
        {
            marks.Add((Glyphs.Shield, Strings.Get(parts.Any(a => a is ScriptAction sc && StatusOf(sc) == ScriptStatus.Changed) ? "Script_Changed" : "Script_Unapproved")));
        }

        if (parts.Any(a => ActionCatalog.IsOff(KindName(a), s)))
        {
            marks.Add((Glyphs.Stop, Strings.Get("Gallery_Off")));
        }

        var look = KeyLook.Of(saved, Board.Lit, icon => ArtOf(saved, icon)) with
        {
            Marks = string.Concat(marks.Select(m => m.Glyph)),
            Kind = ActionCatalog.Of(shown.Action, s.Panel)?.Glyph ?? Glyphs.KindOf(shown.Action),
        };
        var how = shown.Action is TimerAction ? Strings.Format("Long_Mark", Strings.Get("Long_Reset"))
            : shown.LongOnly ? Strings.Get("Long_Only")
            : shown.LongAction is { } l ? Strings.Format("Long_Mark", ActionCatalog.NameOf(l))
            : "";
        string[] also = [how, saved.Pinned ? Strings.Get("Pin_Mark") : ""];
        return new(saved.Id, look, LabelOf(saved), ActionCatalog.NameOf(shown.Action, s.Panel), string.Join(", ", also.Where(t => t.Length > 0)), string.Join(" / ", marks.Select(m => m.Word)), saved.Pinned);
    }

    /// <summary>右の欄: ボタン、空のマス(ここに作る)、何も選んでいない(ページの設定)。</summary>
    private void ShowSide(Settings s, PanelPageDef page)
    {
        FieldKit.Show(PageProps, _draft is null && _slot is null);
        FieldKit.Show(SlotFields, _slot is not null);
        FieldKit.Show(GalleryFields, _draft is null);
        FieldKit.Show(GalleryNote, _slot is null);
        FieldKit.Show(Inspector, _draft is not null);
        FieldKit.Show(ButtonFoot, _draft is not null);
        if (_draft is { } d)
        {
            var note = DraftNoteOf(d, page);
            FieldKit.Show(DraftNote, note is not null);
            DraftText.Text = note?.Text ?? "";
            FieldKit.Show(DraftDiscard, note?.CanDiscard == true);
            var (w, h) = KeyFit.Cell(page.Rows, page.Cols);
            Inspector.Show(d, _part, _longPart, s, new Size(w, h), PanelRunner.IsOn(d, _host!.LiveStateOf), Board.Lit);
            TryButton.IsEnabled = TryLongButton.IsEnabled = Inspector.CanTry && !_trying;
            var two = ActionsOf(d).Count > 1;
            FieldKit.Show(TryLongButton, two);
            DockPanel.SetDock(TryRow, two ? Dock.Top : Dock.Left); // 「試す」が 2 つの時は、1 行に入り切らない
            TryRow.Margin = two ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 8, 0);
            return;
        }

        PageProps.Show(page, s.Panel);
        SlotAt.Text = _slot is { } at ? Strings.Format("Cell_At", at.Row + 1, at.Col + 1) : "";
        ShowPinHere();
        Gallery.Show(s);
    }

    // ===== 選ぶ =====

    /// <summary>下絵のマスを選ぶ(空のマスは選ぶだけで、作らない)。もう選んでいれば何もしない(右の欄を先頭へ戻さない)。</summary>
    internal void PickCell(int row, int col)
    {
        CommitTyping();
        var b = CurrentPage?.Buttons.FirstOrDefault(b => b.Row == row && b.Col == col);
        if (b is null ? _slot != (row, col) : b.Id != _selectedId)
        {
            Select(b?.Id, b is null ? (row, col) : null);
        }
    }

    /// <summary>ボタンを選ぶ(null で外す)。</summary>
    internal void SelectButton(string? id) => Select(id, null);

    /// <summary>選びをやめる(マスの間を押した)。</summary>
    internal void SelectNothing()
    {
        CommitTyping();
        if (_selectedId is not null || _slot is not null)
        {
            Select(null, null);
        }
    }

    private void Select(string? id, (int Row, int Col)? slot)
    {
        if (_host is not { } host)
        {
            return;
        }

        Inspector.Disarm();
        Inspector.Reset(); // 開いた一覧と、断った文と、打ちかけの欄も新しくする
        Inspector.ClearMessages();
        SlotApps.Close();
        PageProps.CloseOpen();
        FieldKit.Show(TryResultChip, false);
        HideToast();
        (_selectedId, _slot, _part, _longPart) = (id, slot, 0, 0);
        Render(host.Settings);
        SideScroll.ScrollToTop();
        Motion.Appear(SideBody);
    }

    /// <summary>トグルの側かマルチのステップを選んで、下の欄で直す。</summary>
    internal void SelectPart(int part, bool isLong = false)
    {
        if (_host is not { } host)
        {
            return;
        }

        CommitTyping();
        PartOf(isLong) = part;
        Inspector.Disarm();
        Inspector.ClearMessages();
        Render(host.Settings);
    }

    /// <summary>承認の要るスクリプトの最初のボタンを選ぶ(帯の「パネルを開く」)。トグル・マルチの中なら、その側かステップを開く。長く押した時の動作なら、その欄を見せる。</summary>
    internal void SelectFirstUnapproved()
    {
        CommitTyping();
        if (_host?.Settings.Panel.Pages.SelectMany(p => p.Buttons, (p, b) => (Page: p.Id, Button: b)).FirstOrDefault(x => NeedsApproval(x.Button)) is { Page: { } page, Button: { } b })
        {
            var isLong = !NeedsApproval(b.Action);
            _pageId = page;
            Select(b.Id, null);
            SelectPart(Math.Max(0, Parts(isLong ? b.LongAction! : b.Action).ToList().FindIndex(NeedsOwnApproval)), isLong);
            Inspector.FieldsOf(isLong).ApproveScriptButton.BringIntoView();
        }
    }

    // ===== フォーカス・キー =====

    /// <summary>この画面の中でフォーカスのある部品(窓がほかのアプリに隠れている間も含むので、キーボードでなく論理フォーカスで見る)。</summary>
    private DependencyObject? Focused => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is DependencyObject at && FieldKit.Up(at).Contains(this) ? at : null;

    /// <summary>
    /// 打ちかけの欄を決める。下絵やページをマウスで押した時は、フォーカスが移るより先に選びが替わるので、ここで決めないと打った文字が別のボタンに入る。
    /// </summary>
    private void CommitTyping()
    {
        if (Focused is TextBox box)
        {
            box.RaiseEvent(new RoutedEventArgs(LostFocusEvent, box));
        }
    }

    /// <summary>Enter か 2 回押し: 右の欄の先頭へ(ボタンならラベル、空のマスなら動作の絞り込み)。</summary>
    internal void EnterSide()
    {
        if (_draft is not null)
        {
            Inspector.FocusFirst();
        }
        else
        {
            Gallery.FocusFilter();
        }
    }

    /// <summary>ページの一覧で Enter: 下絵へ。</summary>
    internal void EnterBoard() => Board.FocusCell();

    private void OnKey(object sender, KeyEventArgs e) => e.Handled = !Capturing && Keyboard.Modifiers == ModifierKeys.Control && PageKey(e.Key);

    /// <summary>Ctrl+PageUp・PageDown で隣のページ。下絵にいたなら、替えた後も下絵にいる。使ったら真。</summary>
    internal bool PageKey(Key key)
    {
        if (key is not (Key.PageUp or Key.PageDown) || _host?.Settings.Panel.Pages is not { Count: > 0 } pages)
        {
            return false;
        }

        var to = Math.Clamp(_pageAt + (key == Key.PageUp ? -1 : 1), 0, pages.Count - 1);
        if (pages[to].Id != _pageId)
        {
            var onBoard = FieldKit.Up(Focused).Contains(Board);
            OpenPage(pages[to].Id);
            if (onBoard)
            {
                Board.FocusCell();
            }
        }

        return true;
    }

    /// <summary>
    /// Esc の 1 段。引いている物を元へ戻す・名前の直しをやめる・今いる一覧を閉じる・打ちかけの欄を決めて下絵へ戻る・開いたままの一覧を閉じる・選びをやめる、の順に最初の 1 つだけ。
    /// する事が無ければ偽(窓をしまう)。
    /// </summary>
    internal bool Escape()
    {
        if (StopDrags() || PagesList.EndRename(keep: false))
        {
            return true;
        }

        var focused = Focused;
        foreach (var at in FieldKit.Up(focused).TakeWhile(x => x != this))
        {
            if ((at is IconPicker icons && icons.Close()) || (at is AppPicker apps && apps.Close()) || (at is ActionFields fields && fields.CloseOpen()))
            {
                return true;
            }
        }

        if (focused is TextBox)
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null); // LostFocus が来て、打った物が決まる
            Board.FocusCell();
            return true;
        }

        if (Inspector.CloseOpen() || SlotApps.Close() || PageProps.CloseOpen())
        {
            return true;
        }

        if (_selectedId is null && _slot is null)
        {
            return false;
        }

        Select(null, null);
        return true;
    }

    /// <summary>引いている物を元へ戻す(Esc と、中身が替わる前。行やボタンが減った後では、置き場所が合わない)。引いていなければ偽。</summary>
    private bool StopDrags() =>
        (Board.IsMoving && Board.CancelDrag()) || (PagesList.Drag.Moving && PagesList.Drag.Cancel()) || (Inspector.Multi.Drag.Moving && Inspector.Multi.Drag.Cancel())
        || (Inspector.LongMulti.Drag.Moving && Inspector.LongMulti.Drag.Cancel());

    /// <summary>キーで欄へ移った時は、上の見出しと、下に出る赤い文の分まで見せる。マウスで押した時は送らない(押している間に欄が動くと、クリックが外れる)。</summary>
    private void OnBringSide(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetRect.IsEmpty && e.TargetObject is FrameworkElement { IsFocused: true } at && Mouse.LeftButton == MouseButtonState.Released)
        {
            e.Handled = true;
            at.BringIntoView(new Rect(0, -24, at.ActualWidth, at.ActualHeight + 68));
        }
    }

    // ===== 知らせ =====

    /// <summary>画面の下に 1 行の知らせを出す(次に何かをするまで)。undo は「元に戻す」を添える。</summary>
    internal void Say(string text, bool undo = false, bool ok = false, string? glyph = null)
    {
        ToastText.Text = text;
        ToastGlyph.Text = glyph ?? (ok ? Glyphs.Check : Glyphs.Info);
        ToastGlyph.Foreground = (Brush)FindResource(ok ? "AccentBrush" : "TextMutedBrush");
        FieldKit.Show(ToastUndo, undo);
        FieldKit.Show(Toast, true);
        UpdateLayout(); // 札の高さは、文の折り返しで決まる
        Board.Covered = Toast.ActualHeight + Toast.Margin.Bottom - 16; // 16 = 画面の下の余白(その分は下絵の外)
        Motion.Appear(Toast);
        UIElementAutomationPeer.CreatePeerForElement(ToastText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void HideToast()
    {
        FieldKit.Show(Toast, false);
        Board.Covered = 0;
    }

    private void OnCloseToast(object sender, RoutedEventArgs e) => HideToast();
}
