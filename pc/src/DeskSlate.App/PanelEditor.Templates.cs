// できあいのページ(ひな形): 「ページを足す」から選ぶだけで、ボタンの並んだページになる。足した後は普通のページで、直すのも消すのも自由。
// ボタンは動作の一覧(ActionCatalog)の行から作るので、名前・色・記号は手で置いた時と同じ。場所や承認の要る物(開く・スクリプト)と電源は入れない。
// 増やす時は、Templates と TemplatePage と、文言の Template_(名前)に足す。
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PanelEditor
{
    /// <summary>ひな形の名前。並びは「ページを足す」に出る順。</summary>
    internal static readonly string[] Templates = ["discord", "record", "sound", "kanade", "tryout"];

    /// <summary>
    /// ひな形のページを末尾に足して選ぶ(今あるページは変えない)。固定ボタンの出るマスは空けて並べる。
    /// 相手のアプリがあれば、前に出た時に替わる決まりも足す(もう決まりのあるアプリなら足さない。行き先のページがもう無い・フォルダになっている決まりは、替わらないので置き換える)。
    /// この PC でオフの動作があれば、オンにする所を言う(動かないボタンには、下絵の印も付く)。
    /// </summary>
    internal void AddTemplatePage(string name)
    {
        if (_host is not { } host || !HasRoomForPage(host))
        {
            return;
        }

        var (page, rule) = TemplatePage(name);
        page = Around(page, [.. host.Settings.Panel.Pages.SelectMany(p => p.Buttons).Where(b => b.Pinned).Select(b => (b.Row, b.Col))]);
        Put(page, p => rule is null || p.PageRules.Any(r => r.Exe == rule.Exe && p.Pages.Any(x => x.Id == r.PageId && !x.Folder)) ? p
            : p with { PageRules = [.. p.PageRules.Where(r => r.Exe != rule.Exe), rule] });
        if (page.Buttons.SelectMany(ActionsOf).Select(KindName).FirstOrDefault(k => ActionCatalog.IsOff(k, host.Settings)) is { } off)
        {
            Say(Strings.Get(off == "obs" ? "Kind_Off_obs" : "Tpl_KeysOff"));
        }
    }

    /// <summary>pins のマスを空けて、左上から同じ順に並べ直したページ。マスが足りない・pins のマスが無い時は、行と列を増やす(どうしても入り切らなければ、そのまま)。</summary>
    internal static PanelPageDef Around(PanelPageDef page, HashSet<(int Row, int Col)> pins)
    {
        if (pins.Count == 0)
        {
            return page;
        }

        var cols = Math.Max(page.Cols, pins.Max(p => p.Col) + 1);
        var cells = Enumerable.Range(0, PanelLimits.MaxRows * cols).Select(i => (Row: i / cols, Col: i % cols)).Where(c => !pins.Contains(c)).Take(page.Buttons.Count).ToList();
        return cells.Count < page.Buttons.Count ? page : page with
        {
            Rows = Math.Max(page.Rows, Math.Max(cells[^1].Row, pins.Max(p => p.Row)) + 1),
            Cols = cols,
            Buttons = [.. page.Buttons.Zip(cells, (b, at) => b with { Row = at.Row, Col = at.Col })],
        };
    }

    /// <summary>
    /// ひな形のページ(ラベルは今の表示言語、ID は毎回新しく作る)と、前面のアプリの決まり。
    /// Discord: F13〜F15 はキーボードに無いので他と重ならない。利用者が Discord のキー割り当てに同じキーを覚えさせて使う。
    /// KANADE DAW: 初めの割り当てのキー。ほかのアプリでは意味の無いボタンなので、離れたら前の画面へ戻す。録画は、OBS から離れてゲームをしている間に使うので戻さない。
    /// 配信だけは、長く押した時だけ動かす(確かめが出ないので、押し間違いで外に流れ始める)。
    /// お試し: 足してすぐ動く物(キーのつまみだけは「安全」の許可が要る)を、頭に番号を付けて、試す順に。
    /// </summary>
    internal static (PanelPageDef Page, PageRule? Rule) TemplatePage(string name)
    {
        const string discord = "discord.exe";
        static KeysAction Keys(string key, params string[] mods) => new() { Steps = [new KeyStep { Mods = mods, Key = key }] };
        static AudioAction Sound(string target, string command) => new() { Target = target, Command = command };
        static ObsAction Obs(string command) => new() { Command = command };
        static MediaAction Media(string command) => new() { Command = command };
        static MultiStep Tab(string tab) => new() { Action = new AppAction { Tab = tab } };
        static KeyDialAction Undo(string redo, params string[] mods) => new() { Up = new() { Mods = mods, Key = redo }, Down = new() { Mods = ["ctrl"], Key = "Z" } };

        var page = name switch
        {
            "discord" => PageOf(name, 3, 3,
                KeyOf(Keys("F13") with { Hold = true }, "Tpl_PushToTalk", "green", "mic"),
                KeyOf(Keys("F14"), "Tpl_Mute", "red", "micOff"),
                KeyOf(Keys("F15"), "Tpl_Deafen", "orange", "mute"),
                KeyOf(Sound("mic", "toggleMute"), "Tpl_Mic", "teal", "mic", "mute:mic"),
                KeyOf(Sound(discord, "up"), "Tpl_DiscordUp", "blue"),
                KeyOf(Sound(discord, "down"), "Tpl_DiscordDown", "blue"),
                KeyOf(Sound(discord, "toggleMute"), "Tpl_DiscordMute", "purple", live: "mute:" + discord)),
            "record" => PageOf(name, 2, 4,
                KeyOf(Obs("record")), KeyOf(Obs("recordPause")), KeyOf(Obs("replaySave")), KeyOf(Obs("replay")),
                KeyOf(Obs("stream")) with { LongOnly = true }, KeyOf(Obs("virtualCam")), KeyOf(Sound("mic", "toggleMute"), live: "mute:mic"), KeyOf(Sound("master", "dial"))),
            "sound" => PageOf(name, 2, 4,
                KeyOf(Sound("master", "dial")), KeyOf(Sound(discord, "balance")), KeyOf(Sound("mic", "toggleMute"), live: "mute:mic"), KeyOf(Sound("mic", "hold")),
                KeyOf(Media("prev")), KeyOf(Media("playPause")), KeyOf(Media("next")), KeyOf(Sound("master", "toggleMute"), live: "mute:master")),
            "kanade" => PageOf(name, 3, 4,
                KeyOf(Keys("Enter"), "Tpl_ToStart", "gray", "back"), KeyOf(Keys("Num0"), "Tpl_Stop", "gray", "stop"),
                KeyOf(Keys("Space"), "Tpl_Play", "green", "play"), KeyOf(Keys("F9"), "Tpl_Rec", "red", "record"),
                KeyOf(Keys("L", "ctrl"), "Tpl_Loop", "teal", "refresh"), KeyOf(Keys("K", "ctrl"), "Tpl_Metronome", "yellow", "bell"),
                KeyOf(Undo("Z", "ctrl", "shift"), "KeyDial_set_undo", icon: "undo"), KeyOf(Keys("S", "ctrl"), "Tpl_Save", "blue", "save"),
                KeyOf(Keys("F2"), "Tpl_Timeline", "purple", "layers"), KeyOf(Keys("F3"), "Tpl_PianoRoll", "purple", "music"),
                KeyOf(Keys("F4"), "Tpl_Mixer", "purple", "headphones"), KeyOf(Sound("master", "dial"))),
            "tryout" => Numbered(PageOf(name, 2, 5,
                KeyOf(Sound("master", "dial")), KeyOf(Sound(discord, "balance")), KeyOf(Undo("Y", "ctrl"), "Tpl_TryUndo", icon: "undo"),
                KeyOf(new TimerAction { Seconds = 60 }, "Tpl_Timer1"), KeyOf(new TimerAction { Kind = "stopwatch" }),
                KeyOf(new TimerAction { Kind = "counter" }), KeyOf(Sound("mic", "toggleMute"), live: "mute:mic"), KeyOf(Sound("mic", "hold")),
                KeyOf(Media("playPause"), "Tpl_HoldNext", hold: Media("next")),
                KeyOf(new MultiAction { Random = true, Steps = [Tab("dashboard"), Tab("mixer"), Tab("pad")] }, "Tpl_AnyTab"))),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "知らないひな形"),
        };
        return (page, name switch
        {
            "discord" => new PageRule { Exe = discord, PageId = page.Id },
            "record" => new PageRule { Exe = "obs64.exe", PageId = page.Id },
            "kanade" => new PageRule { Exe = "kanade daw.exe", PageId = page.Id, Back = true },
            _ => null,
        });
    }

    /// <summary>左上から順に並べたページ。</summary>
    private static PanelPageDef PageOf(string name, int rows, int cols, params PanelButtonDef[] keys) => new()
    {
        Id = PanelEdit.NewId(),
        Name = Strings.Get("Template_" + name),
        Rows = rows,
        Cols = cols,
        Buttons = [.. keys.Select((b, i) => b with { Row = i / cols, Col = i % cols })],
    };

    /// <summary>ひな形のボタン。名前・色・記号は動作の一覧の物で、違う物だけ渡す(label は文言の名前)。</summary>
    private static PanelButtonDef KeyOf(ButtonAction action, string? label = null, string? color = null, string? icon = null, string? live = null, ButtonAction? hold = null)
    {
        var item = ActionCatalog.Of(action)!;
        return new()
        {
            Id = PanelEdit.NewId(),
            Label = label is null ? item.Label : Strings.Get(label),
            Color = color ?? item.Color,
            Icon = icon ?? item.Icon,
            Action = action,
            Live = live,
            LongAction = hold,
        };
    }

    private static PanelPageDef Numbered(PanelPageDef page) => page with { Buttons = [.. page.Buttons.Select((b, i) => b with { Label = $"{i + 1} {b.Label}" })] };
}
