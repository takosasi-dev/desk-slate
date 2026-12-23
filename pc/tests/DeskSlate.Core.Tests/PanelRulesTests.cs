// 登録できるかの判定(PanelRules)とキーの表・入力の並び(KeyTable・MediaKeys・KeyPlanner)を確かめる(AC-8・AC-9・AC-12・AC-45・AC-46 の PC 側の表)。
// 誤りの符号は契約(INTERFACES-P2.md)の表のとおり。
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public class PanelRulesTests
{
    [Theory]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("example.com")]
    [InlineData("httpx://example.com")]
    [InlineData("http:/example.com")]
    [InlineData(" https://example.com")]
    public void AC8_http_と_https_で始まらない_URL_は登録できない(string url) =>
        Assert.Equal("url_scheme", PanelRules.CheckOpen(new OpenAction { Kind = "url", Target = url }));

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("HTTPS://EXAMPLE.COM/a?b=c")]
    public void AC8_http_と_https_の_URL_は登録できる(string url) =>
        Assert.Null(PanelRules.CheckOpen(new OpenAction { Kind = "url", Target = url }));

    [Theory]
    [InlineData("exe", @"C:\a.exe", "bad_kind")]
    [InlineData("URL", "https://example.com", "bad_kind")]
    [InlineData("app", "", "empty_target")]
    [InlineData("folder", "   ", "empty_target")]
    [InlineData("app", @"C:\Tools\x.exe", null)]
    [InlineData("file", @"D:\メモ.txt", null)]
    [InlineData("folder", @"D:\作業", null)]
    public void 開くの種類と対象(string kind, string target, string? expect) =>
        Assert.Equal(expect, PanelRules.CheckOpen(new OpenAction { Kind = kind, Target = target }));

    [Fact]
    public void AC9_5_ステップは登録できず_4_ステップと_1_ステップは登録できる()
    {
        Assert.Equal("too_many_steps", PanelRules.CheckKeys(Keys("A", "B", "C", "D", "E")));
        Assert.Null(PanelRules.CheckKeys(Keys("A", "B", "C", "D")));
        Assert.Null(PanelRules.CheckKeys(Keys("ctrl+shift+M")));
        Assert.Equal("no_steps", PanelRules.CheckKeys(new KeysAction()));
    }

    [Theory]
    [InlineData("ctrl+alt+Delete")]
    [InlineData("alt+ctrl+Delete")]
    [InlineData("ctrl+alt+shift+Delete")]
    [InlineData("win+L")]
    [InlineData("win+l")]
    [InlineData("shift+win+L")]
    public void AC9_Ctrl_Alt_Delete_と_Win_L_は並びの順を問わず登録できない(string combo) =>
        Assert.Equal("forbidden_combo", PanelRules.CheckKeys(Keys("A", combo)));

    [Theory]
    [InlineData("ctrl+Delete", null)]
    [InlineData("alt+Delete", null)]
    [InlineData("ctrl+L", null)]
    [InlineData("F25", "unknown_key")]
    [InlineData("ctrl+", "unknown_key")]
    [InlineData("Semicolon", "unknown_key")]
    [InlineData("meta+A", "unknown_mod")]
    [InlineData("ctrl+ctrl+A", "unknown_mod")]
    [InlineData("NumEnter", null)]
    [InlineData("pageup", null)]
    public void キーの名前と修飾キー(string combo, string? expect) => Assert.Equal(expect, PanelRules.CheckKeys(Keys(combo)));

    [Fact]
    public void AC45_知らないメディアの命令は登録できない()
    {
        Assert.Equal("unknown_command", PanelRules.CheckMedia(new MediaAction { Command = "stop" }));
        Assert.Equal("unknown_command", PanelRules.CheckMedia(new MediaAction { Command = "PlayPause" }));
        Assert.All(MediaKeys.Commands, c => Assert.Null(PanelRules.CheckMedia(new MediaAction { Command = c })));
    }

    [Theory]
    [InlineData(@"C:\scripts\a&b.bat", "bat_chars")]
    [InlineData(@"C:\scripts\100%.cmd", "bat_chars")]
    [InlineData(@"C:\scripts\a,b.bat", "bat_chars")] // cmd が , ; = を区切りに読み、a.bat が動く(点検で再現)
    [InlineData(@"C:\scripts\d;e.cmd", "bat_chars")]
    [InlineData(@"C:\scripts\f=g.bat", "bat_chars")]
    [InlineData(@"C:\scripts\p(1).bat", "bat_chars")] // cmd が ( の手前で区切り、隣の p.bat が動く(点検で再現)
    [InlineData(@"C:\scripts\d(1)\run.cmd", "bat_chars")]
    [InlineData(@"C:\my scripts\a@b.bat", "bat_chars")] // 空白と @ か ) があると cmd が引用符を外し、C:\my の物が動く
    [InlineData(@"C:\my scripts\a)b.cmd", "bat_chars")]
    [InlineData(@"\\server\share\a.ps1", "network_path")]
    [InlineData("//server/share/a.ps1", "network_path")]
    [InlineData(@"\/server/share/a.ps1", "network_path")]
    [InlineData(@"/\server/share/a.ps1", "network_path")]
    [InlineData("/a.ps1", "not_absolute")]
    [InlineData(@"C:\scripts\a.vbs", "bad_extension")]
    [InlineData(@"C:\scripts\a", "bad_extension")]
    [InlineData(@"scripts\a.ps1", "not_absolute")]
    [InlineData("C:/scripts/a.ps1", "not_absolute")]
    [InlineData(@"C:a.ps1", "not_absolute")]
    [InlineData(@"C:\scripts\a&b.ps1", null)]
    [InlineData(@"D:\scripts\A.PS1", null)]
    [InlineData(@"C:\scripts\a.cmd", null)]
    [InlineData(@"C:\Tools\x.EXE", null)]
    public void AC12_スクリプトの場所(string path, string? expect) =>
        Assert.Equal(expect, PanelRules.CheckScript(new ScriptAction { Path = path }));

    [Fact]
    public void AC12_bat_と_cmd_には引数を付けられない()
    {
        Assert.Equal("bat_args", PanelRules.CheckScript(new ScriptAction { Path = @"C:\s\a.bat", Args = ["x"] }));
        Assert.Null(PanelRules.CheckScript(new ScriptAction { Path = @"C:\s\a.ps1", Args = ["x", "y z"] }));
    }

    [Fact]
    public void CheckAction_は種類ごとの判定を呼ぶ()
    {
        Assert.Equal("url_scheme", PanelRules.CheckAction(new OpenAction { Kind = "url", Target = "ftp://x" }));
        Assert.Equal("no_steps", PanelRules.CheckAction(new KeysAction()));
        Assert.Equal("unknown_command", PanelRules.CheckAction(new MediaAction { Command = "x" }));
        Assert.Equal("bad_extension", PanelRules.CheckAction(new ScriptAction { Path = @"C:\a.vbs" }));
    }

    [Fact]
    public void ラベルは書記素で_20_文字まで_色と記号は表の名前だけ()
    {
        var b = Button("b1", new MediaAction());
        Assert.Null(PanelRules.CheckLooks(b with { Label = new string('あ', 20) }));
        Assert.Equal("label_too_long", PanelRules.CheckLooks(b with { Label = new string('あ', 21) }));
        Assert.Null(PanelRules.CheckLooks(b with { Label = string.Concat(Enumerable.Repeat("\U0001F44D\U0001F3FD", 20)) })); // 肌の色つきの 1 字は UTF-16 で 4 つ
        Assert.Equal("bad_color", PanelRules.CheckLooks(b with { Color = "pink" }));
        Assert.Equal("bad_icon", PanelRules.CheckLooks(b with { Icon = "rocket" }));
        Assert.Null(PanelRules.CheckLooks(b with { Icon = null }));
    }

    [Fact]
    public void はみ出るボタンを数える()
    {
        var page = new PanelPageDef
        {
            Rows = 3, Cols = 5,
            Buttons = [Button("a", new MediaAction()) with { Row = 2, Col = 4 }, Button("b", new MediaAction()) with { Row = 0, Col = 1 }],
        };
        Assert.Equal(0, PanelRules.Overflow(page, 3, 5));
        Assert.Equal(1, PanelRules.Overflow(page, 2, 5));
        Assert.Equal(1, PanelRules.Overflow(page, 3, 4));
        Assert.Equal(2, PanelRules.Overflow(page, 2, 1));
    }

    [Fact]
    public void パネル全体の誤りを見つけた順に全部返す()
    {
        var media = new MediaAction();
        var panel = new Panel
        {
            Pages =
            [
                new PanelPageDef
                {
                    Id = "p1", Rows = 2, Cols = 2,
                    Buttons =
                    [
                        Button("b1", media),
                        Button("b2", media),                                  // b1 と同じマス
                        Button("b3", media) with { Row = 2 },                 // 行の外
                        Button("b1", new OpenAction { Kind = "url", Target = "ftp://x" }) with { Col = 1 }, // ID の重なりと動作の誤り
                    ],
                },
                new PanelPageDef { Id = "p1" },
            ],
        };

        Assert.Equal(
            [new("duplicate_position", "p1", "b2"), new("button_outside", "p1", "b3"), new("duplicate_id", "p1", "b1"), new("url_scheme", "p1", "b1"), new("duplicate_id", "p1", null)],
            PanelRules.CheckPanel(panel));
        Assert.Empty(PanelRules.CheckPanel(Of(Button("x", media), Button("y", Keys("ctrl+C")))));
        Assert.Contains(new PanelIssue("too_many_pages", null, null),
            PanelRules.CheckPanel(new Panel { Pages = Enumerable.Range(0, 21).Select(i => new PanelPageDef { Id = "p" + i }).ToList() }));
    }

    [Fact]
    public void AC9_Ctrl_Shift_M_の並び()
    {
        var plan = KeyPlanner.Plan(Keys("ctrl+shift+M"));

        var step = Assert.Single(plan);
        Assert.Equal(
            [new(InputKind.Key, 0x11, true), new(InputKind.Key, 0x10, true), new(InputKind.Key, 0x4D, true),
             new(InputKind.Key, 0x4D, false), new(InputKind.Key, 0x10, false), new(InputKind.Key, 0x11, false)],
            step);
    }

    [Fact]
    public void 並びはステップごとに分かれ_登録できない動作は例外()
    {
        var plan = KeyPlanner.Plan(Keys("win+D", "F5"));
        Assert.Equal(2, plan.Count);
        Assert.Equal([new(InputKind.Key, 0x5B, true), new(InputKind.Key, 0x44, true), new(InputKind.Key, 0x44, false), new(InputKind.Key, 0x5B, false)], plan[0]);
        Assert.Equal([new(InputKind.Key, 0x74, true), new(InputKind.Key, 0x74, false)], plan[1]);
        Assert.Throws<ArgumentException>(() => KeyPlanner.Plan(Keys("ctrl+alt+Delete")));
        Assert.Throws<ArgumentException>(() => KeyPlanner.Plan(Keys("A", "B", "C", "D", "E")));
    }

    [Theory]
    [InlineData("playPause", 0xB3)]
    [InlineData("next", 0xB0)]
    [InlineData("prev", 0xB1)]
    [InlineData("volumeUp", 0xAF)]
    [InlineData("volumeDown", 0xAE)]
    [InlineData("mute", 0xAD)]
    public void AC45_メディアの命令は_1_つの仮想キーの押す_離す(string command, int vk)
    {
        Assert.Equal([new(InputKind.Key, (ushort)vk, true), new(InputKind.Key, (ushort)vk, false)], KeyPlanner.Media(new MediaAction { Command = command }));
    }

    [Fact]
    public void AC45_メディアは_6_つで_知らない命令は例外()
    {
        Assert.Equal(["playPause", "next", "prev", "volumeUp", "volumeDown", "mute"], MediaKeys.Commands);
        Assert.Throws<ArgumentException>(() => KeyPlanner.Media(new MediaAction { Command = "stop" }));
    }

    [Theory]
    [InlineData("A", 0x41)]
    [InlineData("z", 0x5A)]
    [InlineData("0", 0x30)]
    [InlineData("9", 0x39)]
    [InlineData("F1", 0x70)]
    [InlineData("F24", 0x87)]
    [InlineData("Enter", 0x0D)]
    [InlineData("Tab", 0x09)]
    [InlineData("Esc", 0x1B)]
    [InlineData("Space", 0x20)]
    [InlineData("Backspace", 0x08)]
    [InlineData("Delete", 0x2E)]
    [InlineData("Insert", 0x2D)]
    [InlineData("Home", 0x24)]
    [InlineData("End", 0x23)]
    [InlineData("PageUp", 0x21)]
    [InlineData("PageDown", 0x22)]
    [InlineData("Up", 0x26)]
    [InlineData("Down", 0x28)]
    [InlineData("Left", 0x25)]
    [InlineData("Right", 0x27)]
    [InlineData("PrintScreen", 0x2C)]
    [InlineData("Num0", 0x60)]
    [InlineData("Num7", 0x67)]
    [InlineData("NumDecimal", 0x6E)]
    [InlineData("NumAdd", 0x6B)]
    [InlineData("NumSubtract", 0x6D)]
    [InlineData("NumMultiply", 0x6A)]
    [InlineData("NumDivide", 0x6F)]
    [InlineData("NumEnter", 0x0D)]
    public void 仮想キーの表(string name, int vk)
    {
        Assert.True(KeyTable.TryVk(name, out var got));
        Assert.Equal((ushort)vk, got);
    }

    [Fact]
    public void 表は_9_4_の名前の全部で_表に無い名前は引けない()
    {
        Assert.Equal(26 + 10 + 24 + 16 + 16, KeyTable.Names.Count);
        Assert.Equal(["ctrl", "shift", "alt", "win"], KeyTable.Mods);
        Assert.False(KeyTable.TryVk("F25", out _));
        Assert.False(KeyTable.TryVk("", out _));
        Assert.False(KeyTable.TryVk(new string('A', 33), out _));
        Assert.True(KeyTable.TryModVk("CTRL", out var ctrl));
        Assert.Equal(0x11, ctrl);
        Assert.False(KeyTable.TryModVk("meta", out _));
    }
}
