// 登録できるかの判定(仕様書 FR-5〜FR-9・§9.4・§9.5・AC-8・AC-9・AC-12・AC-45)。返すのは誤りの符号(null は登録できる)。
// 符号から画面の文言への写しは App が持つ。符号の一覧は契約(INTERFACES-P2.md・INTERFACES-ACTIONS.md)で決めてあり、増やすときは App の担当に知らせる。
// 1 つの動作・見た目の判定は最初に見つけた符号を 1 つ返す。パネル全体(CheckPanel)は見つけた順に全部返す。
using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskSlate.Core;

public static partial class PanelRules
{
    private static readonly string[] OpenKinds = ["app", "file", "folder", "url"];
    private static readonly string[] ScriptExtensions = [".ps1", ".bat", ".cmd", ".exe"];
    // , ; = は cmd が区切りとして読み、引用符の付かない場所では手前までの別のファイル(a,b.bat なら a.bat)が動く(2026-11-26 の点検で再現)。
    // & < > ( ) @ ^ | のどれかがあると、空白のある場所でも cmd /c が外側の引用符を外し、空白の手前までの別のファイルが動く(cmd /? の決まり)
    private static readonly char[] BatForbidden = ['&', '|', '<', '>', '^', '%', '"', ',', ';', '=', '(', ')', '@'];

    /// <summary>「開く」: bad_kind・empty_target・url_scheme。</summary>
    public static string? CheckOpen(OpenAction action)
    {
        if (!OpenKinds.Contains(action.Kind))
        {
            return "bad_kind";
        }

        if (string.IsNullOrWhiteSpace(action.Target))
        {
            return "empty_target";
        }

        return action.Kind == "url" && !IsHttpUrl(action.Target) ? "url_scheme" : null;
    }

    /// <summary>http:// か https:// で始まるか(大文字と小文字は区別しない。INV-7)。Platform の ShellOpener も同じ判定で見直す。</summary>
    public static bool IsHttpUrl(string target) =>
        target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>「キー」: hold_steps(押している間だけ押すのにステップがちょうど 1 つでない)・no_steps・too_many_steps・unknown_key・unknown_mod・forbidden_combo。</summary>
    public static string? CheckKeys(KeysAction action)
    {
        var steps = action.Steps ?? [];
        if (action.Hold && steps.Count != 1)
        {
            return "hold_steps";
        }

        if (steps.Count == 0)
        {
            return "no_steps";
        }

        if (steps.Count > PanelLimits.MaxSteps)
        {
            return "too_many_steps";
        }

        foreach (var step in steps)
        {
            var mods = (step.Mods ?? []).Select(m => (m ?? "").ToLowerInvariant()).ToList();
            if (mods.Any(m => !KeyTable.Mods.Contains(m)) || mods.Distinct().Count() != mods.Count)
            {
                return "unknown_mod";
            }

            if (!KeyTable.TryVk(step.Key, out var vk))
            {
                return "unknown_key";
            }

            // 仮決め: 修飾キーが余分に付いていても止める(Ctrl+Alt+Shift+Delete・Win+Shift+L も OS が拾う側に倒す)
            if ((vk == 0x2E && mods.Contains("ctrl") && mods.Contains("alt")) || (vk == 'L' && mods.Contains("win")))
            {
                return "forbidden_combo";
            }
        }

        return null;
    }

    /// <summary>「キーのつまみ」: dial_empty(上か下のキーが無い)と、3 つのキーそれぞれの「キー」の判定。</summary>
    public static string? CheckKeyDial(KeyDialAction action) =>
        action.Up.Key.Length == 0 || action.Down.Key.Length == 0 ? "dial_empty"
        : new[] { action.Up, action.Down, action.Press }.OfType<KeyStep>().Select(s => CheckKeys(new KeysAction { Steps = [s] })).FirstOrDefault(code => code is not null);

    /// <summary>「メディア」: unknown_command。</summary>
    public static string? CheckMedia(MediaAction action) => MediaKeys.TryVk(action.Command, out _) ? null : "unknown_command";

    /// <summary>「スクリプト」の場所と引数: bad_extension・not_absolute・network_path・bat_chars・bat_args。</summary>
    public static string? CheckScript(ScriptAction action)
    {
        var path = action.Path ?? "";
        if (IsNetworkPath(path))
        {
            return "network_path"; // 割り当てたネットワークのドライブ(Z:\ など)も、ローカルのドライブではない(§9.5)
        }

        if (!LocalDrivePath().IsMatch(path))
        {
            return "not_absolute";
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!ScriptExtensions.Contains(ext))
        {
            return "bad_extension";
        }

        if (ext is ".bat" or ".cmd")
        {
            if (path.IndexOfAny(BatForbidden) >= 0)
            {
                return "bat_chars";
            }

            if ((action.Args ?? []).Count > 0)
            {
                return "bat_args";
            }
        }

        return null;
    }

    /// <summary>動作の種類に合わせて種類ごとの判定を呼ぶ。panel を渡すと「ページへ移る」の行き先がそのパネルにあるかも見る(page_missing)。</summary>
    public static string? CheckAction(ButtonAction action, Panel? panel = null) => action switch
    {
        OpenAction o => CheckOpen(o),
        KeysAction k => CheckKeys(k),
        MediaAction m => CheckMedia(m),
        ScriptAction s => CheckScript(s),
        TextAction t => CheckText(t),
        ToggleAction t => CheckToggle(t, panel),
        MultiAction m => CheckMulti(m, panel),
        PageAction p => CheckPage(p, panel),
        AudioAction a => CheckAudio(a),
        AppAction a => CheckApp(a),
        PowerAction p => CheckPower(p),
        SoundAction s => CheckSound(s),
        TimerAction t => CheckTimer(t),
        KeyDialAction d => CheckKeyDial(d),
        ObsAction o => CheckObs(o),
        CloseAction c => !IsExeName(c.Exe) ? "close_exe" : c.Exe == "applicationframehost.exe" ? "close_store" : null, // ストアのアプリはどれも同じ名前なので、1 つを閉じるつもりが全部閉じる
        _ => "bad_kind",
    };

    /// <summary>「OBS」: obs_command(知らない操作)・obs_name(場面か入力の名前が空か、200 字より長い)。その名前が OBS にあるかは、押した時に OBS が答える。</summary>
    public static string? CheckObs(ObsAction action) =>
        !ObsAction.Commands.Contains(action.Command) ? "obs_command"
        : action.Named && (string.IsNullOrWhiteSpace(action.Name) || action.Name.Length > ObsAction.MaxName) ? "obs_name"
        : null;

    /// <summary>「文字を打つ」: text_empty・text_too_long(UTF-16 の長さで 1000 まで。仮決め)・text_too_many_keys(改行とタブは合わせて 20 まで)。</summary>
    public static string? CheckText(TextAction action) =>
        string.IsNullOrEmpty(action.Text) ? "text_empty"
        : action.Text.Length > TextAction.MaxLength ? "text_too_long"
        : action.Text.Count(c => c is '\n' or '\t') > TextAction.MaxKeys ? "text_too_many_keys"
        : null;

    /// <summary>
    /// 「音を鳴らす」: sound_command(play・stopAll)・network_path・sound_path(手元のドライブの絶対パスでない。URL も)・sound_type(選べる形のファイルでない)・sound_mode・sound_volume(1〜100)。
    /// 全部止める(stopAll)は、ほかの項目を見ない。
    /// </summary>
    public static string? CheckSound(SoundAction action) => action.Command switch
    {
        "stopAll" => null,
        "play" => CheckSoundFile(action.Path) ?? (!SoundAction.Modes.Contains(action.Mode) ? "sound_mode" : action.Volume is < 1 or > 100 ? "sound_volume" : null),
        _ => "sound_command",
    };

    /// <summary>鳴らせるファイルの場所か(中身は、鳴らす直前に SoundAction.LooksLikeSound で見る)。Platform の SoundPlayer も同じ判定で見直す(音の部品は URL も開く。INV-8)。</summary>
    public static string? CheckSoundFile(string? path) =>
        path is null || !LocalDrivePath().IsMatch(path) ? (path is not null && IsNetworkPath(path) ? "network_path" : "sound_path")
        : IsNetworkPath(path) ? "network_path"
        : SoundAction.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()) ? null : "sound_type";

    /// <summary>「タイマー」: timer_kind(countdown・stopwatch・counter)・timer_length(1 秒〜23:59:59)・timer_step(0 以外の -100〜100)と、終わりに鳴らす音の場所の判定。</summary>
    public static string? CheckTimer(TimerAction action) => action.Kind switch
    {
        "countdown" => action.Seconds is < 1 or > TimerAction.MaxSeconds ? "timer_length" : action.Sound is null ? null : CheckSoundFile(action.Sound),
        "stopwatch" => null,
        "counter" => action.Step is 0 or < -TimerAction.MaxStep or > TimerAction.MaxStep ? "timer_step" : null,
        _ => "timer_kind",
    };

    /// <summary>「トグル」: A・B にトグルとマルチを入れない(toggle_nested)、押している間だけの動作(hold_nested)とタイマー(timer_nested)・キーのつまみ(dial_nested)も入れない。A・B はその種類の判定、B の見た目はラベル・色・記号の判定も通す。</summary>
    public static string? CheckToggle(ToggleAction action, Panel? panel = null)
    {
        if (action.A is ToggleAction or MultiAction || action.B is ToggleAction or MultiAction)
        {
            return "toggle_nested";
        }

        if (action.A.WhileHeld || action.B.WhileHeld)
        {
            return "hold_nested";
        }

        if (action.A is TimerAction || action.B is TimerAction)
        {
            return "timer_nested";
        }

        if (KnobOnly(action.A) || KnobOnly(action.B))
        {
            return "dial_nested";
        }

        return CheckAction(action.A, panel) ?? CheckAction(action.B, panel)
            ?? CheckLooksOf(action.LabelB ?? "", action.ColorB ?? PanelLimits.Colors[0], action.IconB);
    }

    /// <summary>「マルチアクション」(どれか 1 つを実行する物も): multi_empty・multi_too_many・multi_nested・hold_nested・timer_nested・dial_nested・multi_delay と、各ステップの種類の判定。</summary>
    public static string? CheckMulti(MultiAction action, Panel? panel = null)
    {
        var steps = action.Steps ?? [];
        if (steps.Count == 0)
        {
            return "multi_empty";
        }

        if (steps.Count > MultiAction.MaxSteps)
        {
            return "multi_too_many";
        }

        foreach (var step in steps)
        {
            if (step.Action is ToggleAction or MultiAction)
            {
                return "multi_nested";
            }

            if (step.Action.WhileHeld)
            {
                return "hold_nested";
            }

            if (step.Action is TimerAction)
            {
                return "timer_nested";
            }

            if (KnobOnly(step.Action))
            {
                return "dial_nested";
            }

            if (step.DelayMs is < 0 or > MultiAction.MaxDelayMs)
            {
                return "multi_delay";
            }

            if (CheckAction(step.Action, panel) is { } code)
            {
                return code;
            }
        }

        return null;
    }

    /// <summary>
    /// 「長く押した時の動作」(無ければ null): long_timer(タイマーは、長く押すと初めに戻す。タイマーを長く押した時の動作にもできない)・
    /// long_hold(押している間だけの動作は、普段の動作でも長く押した時の動作でも一緒に使えない)・long_dial(つまみも同じ)・long_toggle(トグルの側はボタンに 1 つだけ覚える)と、その種類の判定。
    /// </summary>
    public static string? CheckLong(PanelButtonDef button, Panel? panel = null) =>
        button is { LongOnly: false, LongAction: null } ? null
        : (LongClash(button.Action) ?? (button.LongAction is { } a ? LongClash(a) ?? (a is ToggleAction ? "long_toggle" : CheckAction(a, panel)) : null));

    // なぞる側にしか意味の無い動作(押すだけでは、設定した向きに動かせない)
    private static bool KnobOnly(ButtonAction a) => a is KeyDialAction or AudioAction { Command: "balance" };

    // 長く押すことに自分の意味がある動作(ButtonAction.OwnTouch)
    private static string? LongClash(ButtonAction a) => a switch
    {
        TimerAction => "long_timer",
        { WhileHeld: true } => "long_hold",
        AudioAction { Dial: true } or KeyDialAction => "long_dial",
        _ => null,
    };

    /// <summary>「ページへ移る」: page_missing(空。panel を渡せば、そのパネルに無いページも)。</summary>
    public static string? CheckPage(PageAction action, Panel? panel = null) =>
        string.IsNullOrEmpty(action.PageId) || (panel is not null && !panel.Pages.Any(p => p.Id == action.PageId)) ? "page_missing" : null;

    /// <summary>
    /// 「音量とマイク」: audio_target(master・mic・exe 名)・audio_voice(balance の声のアプリ。exe 名だけ)・audio_command(mic は toggleMute と hold だけ、hold は mic だけ)・audio_step(up・down の量 1〜25)・
    /// audio_level(set の音量 0〜100)・audio_preset・audio_device(output の切り替える先が無い)。
    /// </summary>
    public static string? CheckAudio(AudioAction action)
    {
        if (action.Command == "preset")
        {
            return string.IsNullOrEmpty(action.Preset) ? "audio_preset" : null; // あるかは設定を見て PanelRunner が決める(消したら not_found)
        }

        if (action.Command == "output")
        {
            return action.Device is null ? "audio_device" : null; // つながっているかは押した時に見る
        }

        var target = action.Target ?? "";
        if (action.Command == "balance" && !IsExeName(target))
        {
            return "audio_voice"; // 声のアプリが、まだ決まっていない(全体とマイクは選べない)
        }

        if (target is not ("master" or "mic") && !IsExeName(target))
        {
            return "audio_target";
        }

        if (target == "mic" ? action.Command is not ("toggleMute" or "hold") : action.Command is not ("toggleMute" or "up" or "down" or "set" or "dial" or "balance"))
        {
            return "audio_command";
        }

        return action.Command switch
        {
            "up" or "down" when action.Step is < 1 or > 25 => "audio_step",
            "set" when action.Level is not (>= 0 and <= 100) => "audio_level",
            _ => null,
        };
    }

    /// <summary>「DeskSlate 自身」: app_command(openTab・panic)・app_tab(openTab のタブが panel・mixer・dashboard・scan・pad でない)。</summary>
    public static string? CheckApp(AppAction action) => action.Command switch
    {
        "panic" => null,
        "openTab" => DeskHub.FeatureNames.Contains(action.Tab ?? "") ? null : "app_tab",
        _ => "app_command",
    };

    /// <summary>「電源」: power_command(lock・sleep だけ)。</summary>
    public static string? CheckPower(PowerAction action) => action.Command is "lock" or "sleep" ? null : "power_command";

    /// <summary>
    /// ボタンに出す値: live_source(clock・cpu・memory・media・output・monitor:&lt;ID&gt;・mute:&lt;master|mic|exe 名&gt;・running:&lt;exe 名&gt;)。監視の ID があるかは見ない(設定が要る)。
    /// </summary>
    public static string? CheckLive(string? live)
    {
        if (live is null || LiveSources.Fixed.Contains(live))
        {
            return null;
        }

        if (live.StartsWith("monitor:", StringComparison.Ordinal) && live.Length > "monitor:".Length)
        {
            return null;
        }

        if (live.StartsWith("running:", StringComparison.Ordinal))
        {
            return IsExeName(live[8..]) ? null : "live_source";
        }

        return live.StartsWith("mute:", StringComparison.Ordinal) && live[5..] is var t && (t is "master" or "mic" || IsExeName(t)) ? null : "live_source";
    }

    /// <summary>
    /// ラベル・色・記号・ボタンに出す値: label_too_long・bad_color・bad_icon・exe_icon・live_source。
    /// 記号の exe(アプリのアイコン)は、動作が「開く」の app のボタンだけ(ほかは exe_icon。2026-11-29)。
    /// </summary>
    public static string? CheckLooks(PanelButtonDef button)
    {
        if (button.Icon == PanelLimits.ExeIcon)
        {
            return button.Action is OpenAction { Kind: "app" } ? CheckLooksOf(button.Label ?? "", button.Color, null) ?? CheckLive(button.Live) : "exe_icon";
        }

        return CheckLooksOf(button.Label ?? "", button.Color, button.Icon) ?? CheckLive(button.Live);
    }

    private static string? CheckLooksOf(string label, string color, string? icon)
    {
        if (new StringInfo(label).LengthInTextElements > PanelLimits.MaxLabel)
        {
            return "label_too_long";
        }

        if (!PanelLimits.Colors.Contains(color))
        {
            return "bad_color";
        }

        return icon is not null && !PanelLimits.Icons.Contains(icon) && PanelLimits.PictureOf(icon) is null ? "bad_icon" : null;
    }

    // exe の名前だけ(小文字、.exe で終わる、場所を含まない)。音量の対象とミュートの値に使う
    private static bool IsExeName(string s) =>
        s.Length > 4 && s.EndsWith(".exe", StringComparison.Ordinal) && s == s.ToLowerInvariant() && s.IndexOfAny(['\\', '/', ':']) < 0;

    /// <summary>行と列を変えたとき、はみ出るボタンの数(0 なら変えてよい。画面設計書 §3.3)。</summary>
    public static int Overflow(PanelPageDef page, int rows, int cols) => page.Buttons.Count(b => !Inside(b, rows, cols));

    /// <summary>パネル全体: too_many_pages・duplicate_id・button_outside・duplicate_position と、各ボタンの上の符号。見つけた順に全部。</summary>
    public static IReadOnlyList<PanelIssue> CheckPanel(Panel panel)
    {
        var issues = new List<PanelIssue>();
        if (panel.Pages.Count > PanelLimits.MaxPages)
        {
            issues.Add(new("too_many_pages", null, null));
        }

        // ページとボタンの ID は 1 つの集合で見る(押下はボタンの ID だけで引くので、ページを越えて重なってはいけない)
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in panel.Pages)
        {
            if (!ids.Add(page.Id))
            {
                issues.Add(new("duplicate_id", page.Id, null));
            }

            var cells = new HashSet<(int, int)>();
            foreach (var b in page.Buttons)
            {
                if (!ids.Add(b.Id))
                {
                    issues.Add(new("duplicate_id", page.Id, b.Id));
                }

                if (!Inside(b, page.Rows, page.Cols))
                {
                    issues.Add(new("button_outside", page.Id, b.Id));
                }
                else if (!cells.Add((b.Row, b.Col)))
                {
                    issues.Add(new("duplicate_position", page.Id, b.Id));
                }

                if (CheckLooks(b) is { } looks)
                {
                    issues.Add(new(looks, page.Id, b.Id));
                }

                if (CheckAction(b.Action, panel) is { } action)
                {
                    issues.Add(new(action, page.Id, b.Id));
                }

                if (CheckLong(b, panel) is { } longer)
                {
                    issues.Add(new(longer, page.Id, b.Id));
                }
            }
        }

        return issues;
    }

    private static bool Inside(PanelButtonDef b, int rows, int cols) => b.Row >= 0 && b.Row < rows && b.Col >= 0 && b.Col < cols;

    // ponytail: SUBST でローカルのフォルダに当てたドライブは見分けない(書き換えの危険はローカルのフォルダと同じ)
    /// <summary>ネットワークの場所か: \\ か // で始まる(混ざっていても、Windows は同じに扱う)か、割り当てたネットワークのドライブ。つながらないと長く待つので、開いて確かめる前に見る。</summary>
    public static bool IsNetworkPath(string path)
    {
        if (path.Length < 2 || path[1] != ':')
        {
            return path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/';
        }

        try
        {
            return new DriveInfo(path[..1]).DriveType == DriveType.Network;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // ローカルのドライブの絶対パス(C:\…)だけ。C:/… と C:x は通さない
    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex LocalDrivePath();
}

/// <param name="ButtonId">ボタンに付く誤りならその ID、ページかパネルの誤りなら null。</param>
public sealed record PanelIssue(string Code, string? PageId, string? ButtonId);
