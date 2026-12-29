// OBS の操作の確かめ(「設定」の札・動作の欄・試す・下絵・最近の操作の文)と写真(--shots <フォルダ> obs)。
// 相手はいつも偽の OBS(FakeObs。メモリの中だけ)で、どのポートにもつながない。パスワードは見本の字で、設定の中には守った物だけが入る。
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    private const string ObsSecret = "smoke-Himitsu-42";

    private static Panel ObsPanel() => new()
    {
        Pages = [new PanelPageDef { Id = "chat", Name = "配信", Rows = 3, Cols = 3 }],
    };

    private static void CheckObs(DataPaths paths)
    {
        File.WriteAllText(paths.Settings, JsonSerializer.Serialize(new { schemaVersion = 1, port = FreePort(), usbEnabled = false }));
        var fakes = new Fakes();
        var lines = new ConcurrentQueue<string>();
        var host = NewHost(fakes);
        host.Log.Written += lines.Enqueue;
        var view = new MainView();
        view.Attach(host);
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        host.Changed += () => ui.BeginInvoke(view.Refresh); // App.OnStartup と同じつなぎ方。確かめの側からは描き直さない(知らせの出し忘れを見逃さないため)
        try
        {
            CheckObsCard(host, view, fakes, paths);
            CheckObsFields(host, view, fakes);
            Check(!lines.Any(l => l.Contains(ObsSecret, StringComparison.Ordinal) || l.Contains("Talk", StringComparison.Ordinal) || l.Contains("Mic", StringComparison.Ordinal)), "OBS: パスワード・場面・入力の名前がログに出ない");
        }
        finally
        {
            view.Detach();
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "OBS につないだままでも、AppHost を 30 秒以内に閉じる");
        }

        var connects = fakes.Obs.Connects;
        Thread.Sleep(100);
        Check(fakes.Obs.Connects == connects && host.Obs.Status.Link != ObsLink.Connected, "閉じたら、もうつながない");
    }

    /// <summary>「設定」の札: 入切・様子・ポート・パスワード(入っているかだけ)。</summary>
    private static void CheckObsCard(AppHost host, MainView view, Fakes fakes, DataPaths paths)
    {
        var (card, obs) = (view.ObsPart, fakes.Obs);
        view.ShowSection(MainView.SettingsSection);
        Pump();
        Thread.Sleep(100);
        Check(card.UseCheck.IsChecked == false && !Shown(card.StateLine) && obs.Connects == 0 && card.PortBox.Text == "4455" && !Shown(card.PasswordClear) && card.PasswordState.Text == Strings.Get("Obs_PasswordNone"),
            "OBS は最初は切ってあり、つなぎに行かない");

        string State() => card.StateText.Text;
        void Use(bool on)
        {
            card.UseCheck.IsChecked = on;
            Click(card.UseCheck);
        }

        // 入れる: つながる → 閉じる → つながっていない
        Use(true);
        Check(WaitFor(() => State() == Strings.Get("Obs_State_Connected")) && Shown(card.StateLine) && card.StateGlyph.Text == Glyphs.Check && host.Settings.Obs.Enabled, $"入れるとつながり、様子が出る({State()})");
        obs.Online = false;
        obs.Drop();
        Check(WaitFor(() => State() == Strings.Get("Obs_State_Waiting")) && card.StateGlyph.Text == Glyphs.Info, $"OBS を閉じると、つながっていないと出る({State()})");
        obs.Online = true;

        // ポート: 誤りは入れない。正しければ、そのポートでつなぎ直す
        foreach (var typed in new[] { "", "80", "65536", "abc" })
        {
            card.PortBox.Text = typed;
            Click(card.PortSave);
            Check(Shown(card.PortText) && card.PortText.Text == Strings.Get("Set_Invalid") && host.Settings.Obs.Port == ObsSettings.DefaultPort && card.PortBox.Text == typed, $"ポートに「{typed}」は入れず、打った字を残す");
        }

        card.PortBox.Text = "50123";
        card.PortBox.RaiseEvent(KeyArgs(Key.Enter));
        Check(WaitFor(() => obs.Ports.LastOrDefault() == 50123 && State() == Strings.Get("Obs_State_Connected")) && card.PortText.Text == Strings.Get("Set_Saved"), "ポートを保存すると、そのポートですぐつなぎ直す");

        // パスワード: OBS が求めるのに無い → 入れる → つながる。平文は、設定・画面・欄のどこにも残らない
        obs.Password = ObsSecret;
        Use(false);
        Check(WaitFor(() => !Shown(card.StateLine)), "切ると、様子の行を出さない");
        Use(true);
        Check(WaitFor(() => State() == Strings.Get("Obs_State_AuthFailed")) && card.StateGlyph.Text == Glyphs.Warning, $"パスワードが要るのに無ければ、そう出る({State()})");
        Click(card.PasswordSave);
        Check(host.Settings.Obs.Password.Length == 0 && !Shown(card.PasswordClear), "空のまま「入れる」を押しても、何も入らない");
        card.PasswordField.Password = "wrong";
        Click(card.PasswordSave);
        Check(WaitFor(() => Shown(card.PasswordClear) && State() == Strings.Get("Obs_State_AuthFailed")), "違うパスワードでは、つながらない");
        card.PasswordField.Password = ObsSecret;
        card.PasswordField.RaiseEvent(KeyArgs(Key.Enter));
        Check(card.PasswordField.Password.Length == 0, "入れたら、欄を空にする");
        Check(WaitFor(() => State() == Strings.Get("Obs_State_Connected")) && card.PasswordState.Text == Strings.Get("Obs_PasswordSet"), $"正しいパスワードを入れると、つなぎ直す({State()})");
        var kept = host.Settings.Obs.Password;
        Check(kept.Length > 0 && kept != ObsSecret && !File.ReadAllText(paths.Settings).Contains(ObsSecret, StringComparison.Ordinal), "設定のファイルに平文が無い");
        view.Measure(new Size(1040, 800));
        view.Arrange(new Rect(0, 0, 1040, 800));
        view.UpdateLayout();
        var said = FindAll<TextBlock>(card).Select(t => t.Text).Concat(FindAll<TextBox>(card).Select(t => t.Text)).Concat(FindAll<FrameworkElement>(card).Select(e => e.ToolTip as string ?? "")).ToList();
        Check(said.Count > 10 && said.All(t => !t.Contains(ObsSecret, StringComparison.Ordinal) && !t.Contains(kept, StringComparison.Ordinal)), $"札のどこにも、パスワードも、守った字も出ない({said.Count} 個)");

        // 描き直しは、打ちかけの欄に触らない。画面を開き直すと打ちかけを捨てる
        (card.PortBox.Text, card.PasswordField.Password) = ("5", "half");
        view.Refresh();
        Check(card.PortBox.Text == "5" && card.PasswordField.Password == "half", "描き直しで、打ちかけを消さない");
        view.ShowSection(MainView.PanelSection);
        view.ShowSection(MainView.SettingsSection);
        Check(card.PortBox.Text == "50123" && card.PasswordField.Password.Length == 0, "開き直すと、今の値だけ");

        // 読めないパスワード(別の PC の控えを持って来た): 消さずに、入れ直してと出す
        const string foreign = "AAAA";
        Await(host.ApplySettingsAsync(s => s with { Obs = s.Obs with { Password = foreign } }));
        Check(WaitFor(() => State() == Strings.Get("Obs_State_PasswordUnreadable")) && host.Settings.Obs.Password == foreign && Shown(card.PasswordClear), $"読めないパスワードは消さず、そう出す({State()})");
        FocusOn(card.PasswordClear);
        Click(card.PasswordClear);
        Check(WaitFor(() => host.Settings.Obs.Password.Length == 0 && !Shown(card.PasswordClear)) && card.PasswordState.Text == Strings.Get("Obs_PasswordNone") && FocusManager.GetFocusedElement(FocusManager.GetFocusScope(card)) != card.PasswordClear,
            "「消す」で消え、消えたボタンにフォーカスを残さない");

        obs.Password = "";
        obs.KickCode = 4011;
        Use(false);
        Use(true);
        Check(WaitFor(() => State() == Strings.Get("Obs_State_Kicked")), $"OBS の側から切られたら、そう出す({State()})");
        obs.KickCode = null;
        Use(false);
        Pump();
    }

    /// <summary>動作の欄: 切ってある時・つながっていない時・選び・打ち込み・無い名前・途中で切れた時。</summary>
    private static void CheckObsFields(AppHost host, MainView view, Fakes fakes)
    {
        var (ed, obs) = (view.PanelPage, fakes.Obs);
        obs.Scenes.Add("*"); // 選びの印と同じ字の名前
        obs.Scenes.Add(" 端に空白 ");
        view.ShowSection(MainView.PanelSection);
        Await(host.ApplySettingsAsync(host.Settings with { Panel = ObsPanel() }));
        ed.Refresh(force: true);
        var f = ed.Inspector.Root;
        ObsAction A() => (ObsAction)Saved(host, ed.SelectedId)!.Action;
        bool Connected() => host.Obs.Status.Link == ObsLink.Connected;

        // 切ってある: 作れるが、動かないことを書く
        Check(ActNew(view, ed, "obsStream") == ed.LabelBox && A() is { Command: "stream", Name: null } && Shown(f.KindOffNote) && f.KindOffText.Text == Strings.Get("Kind_Off_obs") && !Shown(f.ObsNamePanel) && Shown(f.ObsNote),
            $"配信: 決める物は無い。切ってある事が欄に出る({f.KindOffText.Text})");
        Check(HandCell(ed, 0, 0).Look is { Value: "0:00", Lit: false }, "下絵の配信は 0:00");
        Check(ActNew(view, ed, "obsScene", col: 1) == f.ObsNameBox && Shown(ed.DraftNote) && !Shown(f.ObsNamePick) && f.ObsNameNote.Text == Strings.Get("Obs_NameOffline") && f.ObsError.Text == PanelEditor.ErrorText("obs_name"),
            "場面: つながっていなければ打ち込みだけ。名前の欄へ");
        ActRefused(host, f.ObsNameBox, f.ObsError, "obs_name", new string('あ', 201));
        ActLeave(view);
        Commit(f.ObsNameBox, "Talk");
        Check(A() is { Command: "scene", Name: "Talk" } && !Shown(f.ObsError) && !Shown(ed.DraftNote) && Saved(host, ed.SelectedId)!.Label == "Talk", "打った名前で保存し、ラベルの案にもなる");
        Await(ed.TrySelectedAsync());
        Check(ed.TryResultText.Text == Strings.Get("Result_obs_offline") && obs.Commands.Count == 0, $"切ってある間の「試す」は断る({ed.TryResultText.Text})");

        // つながる: 選びに替わり、保存した名前が選ばれている
        Await(host.ApplySettingsAsync(s => s with { Obs = s.Obs with { Enabled = true } }));
        Check(WaitFor(() => Connected() && Shown(f.ObsNamePick)) && Tags(f.ObsNamePick).SequenceEqual(["n:Game", "n:Talk", "n:*", "n: 端に空白 ", "*"]) && TagOf(f.ObsNamePick) == "n:Talk" && !Shown(f.ObsNameBox) && !Shown(f.ObsNameNote) && !Shown(f.KindOffNote),
            $"つながると、OBS の場面から選べる({string.Join('|', Tags(f.ObsNamePick))} 選び={TagOf(f.ObsNamePick)} 欄={Shown(f.ObsNameBox)} 注={f.ObsNameNote.Text} 切={Shown(f.KindOffNote)})");
        Await(ed.TrySelectedAsync());
        Check(ed.TryResultText.Text == Strings.Get("Result_ok") && obs.Scene == "Talk", $"試すと、偽の OBS の場面が替わる({ed.TryResultText.Text})");
        Pick(f.ObsNamePick, "n:*");
        Check(A().Name == "*" && TagOf(f.ObsNamePick) == "n:*" && !Shown(f.ObsNameBox), "「*」という名前の場面も選べる");
        Pick(f.ObsNamePick, "n: 端に空白 ");
        Pick(f.ObsNamePick, "*");
        Check(Shown(f.ObsNameBox) && f.ObsNameBox.Text == " 端に空白 ", "「名前を打ち込む」で、今の名前の入った欄が出る");
        f.ObsNameBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Check(A().Name == " 端に空白 ", "触っただけでは、端の空白を詰めない(OBS の名前と合わなくなる)");
        ActLeave(view);
        Commit(f.ObsNameBox, "前の場面");
        ActReopen(ed);
        Check(A().Name == "前の場面" && Shown(f.ObsNameBox) && f.ObsNameNote.Text == Strings.Get("Obs_NameGone") && !Shown(ed.DraftNote), "OBS に無い名前も、消さずに残して、そう書く");
        Await(ed.TrySelectedAsync());
        Check(ed.TryResultText.Text == PanelEditor.ResultText(Reasons.NotFound, null), $"無い場面の「試す」は、見つからない({ed.TryResultText.Text})");

        // 打っている途中に OBS が閉じて、また開いても、欄と字はそのまま
        FocusOn(f.ObsNameBox);
        f.ObsNameBox.Text = "打ちか";
        obs.Online = false;
        obs.Drop();
        Check(WaitFor(() => !Shown(f.ObsNamePick)) && f.ObsNameBox.Text == "打ちか" && f.ObsNameBox.IsFocused, $"OBS が閉じても、打ちかけは残る(選び={Shown(f.ObsNamePick)} 字={f.ObsNameBox.Text} {f.ObsNameBox.IsFocused} {host.Obs.Status.Link})");
        obs.Online = true;
        Check((WaitFor(() => Connected() && Shown(f.ObsNamePick)) || WaitFor(() => Connected() && Shown(f.ObsNamePick))) && Shown(f.ObsNameBox) && f.ObsNameBox.Text == "打ちか" && f.ObsNameBox.IsFocused, "またつながっても、打ちかけの欄を引っ込めない");
        ActLeave(view);
        Commit(f.ObsNameBox, "Game");

        // 音を消す: 音の無い入力は出さない。選びにフォーカスがあるまま一覧が消えたら、欄へ移す
        Check(ActNew(view, ed, "obsMute", col: 2) == f.ObsNamePick && Tags(f.ObsNamePick).SequenceEqual(["n:Mic", "n:Desktop Audio", "*"]) && TagOf(f.ObsNamePick) is null && f.ObsNameCaption.Text == Strings.Get("Obs_Input"),
            $"音を消す: 音のある入力だけが並ぶ({string.Join(",", Tags(f.ObsNamePick))})");
        Pick(f.ObsNamePick, "n:Mic");
        Check(A() is { Command: "mute", Name: "Mic" } && !Shown(ed.DraftNote), "選ぶと保存する");
        FocusOn(f.ObsNamePick);
        obs.Online = false;
        obs.Drop();
        Check(WaitFor(() => !Shown(f.ObsNamePick)) && HandFocus(view) == f.ObsNameBox && f.ObsNameBox.Text == "Mic", $"一覧が消えたら、フォーカスは打ち込みの欄へ(選び={Shown(f.ObsNamePick)} {HandFocus(view)} {f.ObsNameBox.Text} {host.Obs.Status.Link})");
        obs.Online = true;

        // 残りの 5 つは、決める物が無く、説明だけ
        var col = 0;
        foreach (var key in new[] { "obsRecord", "obsRecordPause", "obsReplay" })
        {
            Check(ActNew(view, ed, key, row: 1, col: col++) == ed.LabelBox && !Shown(f.ObsNamePanel) && Shown(f.ObsNote) && f.ObsNote.Text.Length > 0 && !Shown(ed.DraftNote), $"{key}: 説明だけ");
        }

        ActNew(view, ed, "obsReplaySave", row: 2);
        Check(HandCell(ed, 2, 0).Look is { Lit: false, Value: null }, "リプレイの保存: まだ 1 本も無い間は、値が無い");
        ed.Board.LitView.IsChecked = true;
        Check(HandCell(ed, 2, 0).Look is { Lit: true, Value: { Length: > 0 } saved } && saved == Strings.Get("Live_SampleSaved") && HandCell(ed, 0, 0).Look!.Lit, "下絵の「点いた時」: リプレイの保存も点き、時刻と数の見本が出る");
        ed.Apply(d => d with { Live = "clock" });
        Check(HandCell(ed, 2, 0).Look is { Lit: true, Value: "12:34" }, "値を選んであれば、そちらを出す(端末と同じ)");
        ed.Board.OffView.IsChecked = true;

        // 最近の操作の文
        foreach (var reason in new[] { Reasons.ObsOffline, Reasons.NotFound, Reasons.LaunchFailed, Reasons.Timeout })
        {
            var op = new RecentOp(1, DateTimeOffset.UnixEpoch, RecentKinds.Button + "obs", "x", reason, null, 1);
            Check(RecentText.Kind(op.Kind) == Strings.Get("Kind_obs") && RecentText.Why(op).Length > 0 && RecentText.Hint(op) is { Length: > 0 } hint && hint.Contains("OBS", StringComparison.Ordinal), $"最近の操作: {reason} の次の手が OBS の文");
        }
    }

    // ===== 写真 =====

    private static void ObsShots(string lang, string outDir)
    {
        var paths = DataPaths.Resolve();
        File.WriteAllText(paths.Settings, JsonSerializer.Serialize(new { schemaVersion = 1, port = FreePort(), usbEnabled = false }));
        var fakes = new Fakes();
        var host = NewHost(fakes);
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        // 札だけ(設定の画面は長い)。横 860 = ふつうの窓、520 = いちばん狭い窓の中身
        void Card(string name)
        {
            view.ObsPart.Refresh();
            foreach (var width in new[] { 860, 520 })
            {
                var card = new ObsCard();
                card.Attach(host);
                Shot(Stage(new Window { Background = main.Background, Foreground = main.Foreground, FontFamily = main.FontFamily, FontSize = main.FontSize, Content = card }), width, null, Path.Combine(outDir, $"{name}-{width}-{lang}.png"));
            }
        }

        void Whole(string name)
        {
            foreach (var (w, h) in new[] { (1600, 1000), (1040, 800), (720, 460) })
            {
                Shot(stage, w, h, Path.Combine(outDir, $"{name}-{w}-{lang}.png"));
            }
        }

        bool Is(ObsLink link) => WaitFor(() => host.Obs.Status.Link == link);
        void Set(Func<ObsSettings, ObsSettings> change) => Await(host.ApplySettingsAsync(s => s with { Obs = change(s.Obs) }));
        try
        {
            Card("obs-card-off");
            fakes.Obs.Online = false;
            Set(o => o with { Enabled = true });
            Check(Is(ObsLink.Waiting), "写真: つながっていない");
            Card("obs-card-waiting");
            Set(o => o with { Password = "AAAA" });
            Check(Is(ObsLink.PasswordUnreadable), "写真: 読めないパスワード");
            Card("obs-card-unreadable");
            fakes.Obs.Online = true;
            Set(o => o with { Password = "" });
            Check(Is(ObsLink.Connected), "写真: つながった");
            Card("obs-card-on");

            var ed = view.PanelPage;
            var act = new[] { "obsStream", "obsRecord", "obsRecordPause", "obsScene", "obsMute", "obsReplay", "obsReplaySave", "obsVirtualCam" };
            PanelButtonDef Make(string key, int i)
            {
                var item = ActionCatalog.Get(key);
                var action = (ObsAction)item.Make("chat") with { Name = key switch { "obsScene" => "Talk", "obsMute" => "Mic", _ => null } };
                return B(i / 4, i % 4, item.Name, item.Color, item.Icon, action) with { Id = key };
            }

            Await(host.ApplySettingsAsync(host.Settings with { Panel = new Panel { Pages = [new PanelPageDef { Id = "chat", Name = "OBS", Rows = 3, Cols = 4, Buttons = [.. act.Select(Make)] }] } }));
            view.ShowSection(MainView.PanelSection);
            view.Refresh();
            void On(string name, string id)
            {
                ed.OpenPage("chat");
                Shot(stage, 1040, 800, Path.Combine(outDir, $"{name}-1040-{lang}.png")); // 大きさを決めてから選ぶ
                ed.SelectButton(id);
                Pump();
                Whole(name);
            }

            On("obs-stream", "obsStream");
            On("obs-scene", "obsScene");
            ed.Inspector.Root.SetObsName("前の場面");
            Whole("obs-scene-gone");
            On("obs-mute", "obsMute");
            On("obs-save", "obsReplaySave");
            ed.OpenPage("chat");
            ed.PickCell(2, 2);
            ed.Gallery.FilterBox.Text = "obs";
            Pump();
            Whole("obs-gallery");
            ed.Gallery.FilterBox.Text = "";
            Set(o => o with { Enabled = false });
            view.Refresh();
            On("obs-off", "obsMute");
            ed.Board.LitView.IsChecked = true;
            On("obs-lit", "obsRecord");
        }
        finally
        {
            view.Detach();
            main.AllowClose = true;
            main.Close();
            host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
        }
    }
}
