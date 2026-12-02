// §9.4 のキーの名前と仮想キーの表、メディアの 6 つ、キーの動作から注入する入力の並びを作る(FR-7・FR-8・FR-27・AC-9・AC-45・AC-46)。
// 仮想キーの番号は Microsoft の「Virtual-Key Codes (Winuser.h)」の表(learn.microsoft.com、2025-10-06 版)で確かめて当てた。
// 仮決め: NumEnter は VK_RETURN と同じ番号(拡張キーの印は InputEvent に載らないので、Enter と同じ入力になる)。
using System.Globalization;

namespace DeskSlate.Core;

public static class KeyTable
{
    private static readonly Dictionary<string, ushort> Table = Build();

    private static readonly Dictionary<string, ushort> ModTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, // VK_CONTROL
        ["shift"] = 0x10, // VK_SHIFT
        ["alt"] = 0x12, // VK_MENU
        ["win"] = 0x5B, // VK_LWIN(左右を区別しない仮想キーが無い)
    };

    private static readonly string[] NameList = [.. Table.Keys];

    private static readonly string[] ModList = ["ctrl", "shift", "alt", "win"];

    /// <summary>「キー」の動作の主キーに使える名前(§9.4 の 4 分類の全部)。</summary>
    public static IReadOnlyList<string> Names => NameList;

    /// <summary>修飾キーの名前: ctrl・shift・alt・win。</summary>
    public static IReadOnlyList<string> Mods => ModList;

    /// <summary>名前から仮想キー。大文字と小文字は区別しない。無ければ偽。</summary>
    public static bool TryVk(string name, out ushort vk) => Table.TryGetValue(name ?? "", out vk);

    public static bool TryModVk(string mod, out ushort vk) => ModTable.TryGetValue(mod ?? "", out vk);

    private static Dictionary<string, ushort> Build()
    {
        var t = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        for (var c = 'A'; c <= 'Z'; c++)
        {
            t[c.ToString()] = c; // 0x41〜0x5A
        }

        for (var d = 0; d <= 9; d++)
        {
            t[d.ToString(CultureInfo.InvariantCulture)] = (ushort)(0x30 + d);
        }

        for (var f = 1; f <= 24; f++)
        {
            t["F" + f.ToString(CultureInfo.InvariantCulture)] = (ushort)(0x70 + f - 1); // VK_F1〜VK_F24
        }

        t["Enter"] = 0x0D;
        t["Tab"] = 0x09;
        t["Esc"] = 0x1B;
        t["Space"] = 0x20;
        t["Backspace"] = 0x08;
        t["Delete"] = 0x2E;
        t["Insert"] = 0x2D;
        t["Home"] = 0x24;
        t["End"] = 0x23;
        t["PageUp"] = 0x21; // VK_PRIOR
        t["PageDown"] = 0x22; // VK_NEXT
        t["Up"] = 0x26;
        t["Down"] = 0x28;
        t["Left"] = 0x25;
        t["Right"] = 0x27;
        t["PrintScreen"] = 0x2C; // VK_SNAPSHOT
        for (var d = 0; d <= 9; d++)
        {
            t["Num" + d.ToString(CultureInfo.InvariantCulture)] = (ushort)(0x60 + d); // VK_NUMPAD0〜9
        }

        t["NumDecimal"] = 0x6E;
        t["NumAdd"] = 0x6B;
        t["NumSubtract"] = 0x6D;
        t["NumMultiply"] = 0x6A;
        t["NumDivide"] = 0x6F;
        t["NumEnter"] = 0x0D; // 先頭の 3 行目
        return t;
    }
}

public static class MediaKeys
{
    private static readonly Dictionary<string, ushort> Table = new(StringComparer.Ordinal)
    {
        ["playPause"] = 0xB3, // VK_MEDIA_PLAY_PAUSE
        ["next"] = 0xB0, // VK_MEDIA_NEXT_TRACK
        ["prev"] = 0xB1, // VK_MEDIA_PREV_TRACK
        ["volumeUp"] = 0xAF, // VK_VOLUME_UP
        ["volumeDown"] = 0xAE, // VK_VOLUME_DOWN
        ["mute"] = 0xAD, // VK_VOLUME_MUTE
    };

    private static readonly string[] CommandList = [.. Table.Keys];

    /// <summary>playPause・next・prev・volumeUp・volumeDown・mute。</summary>
    public static IReadOnlyList<string> Commands => CommandList;

    /// <summary>§9.2 の名前のとおり(大文字と小文字を区別する)。無ければ偽。</summary>
    public static bool TryVk(string command, out ushort vk) => Table.TryGetValue(command ?? "", out vk);
}

public static class KeyPlanner
{
    /// <summary>
    /// ステップごとの入力の並び(1 ステップ = 1 回の SendInput)。修飾キーを並びの順に押し、主キーを押して離し、修飾キーを逆の順に離す。
    /// 登録できない動作(PanelRules.CheckKeys が誤りを返す物)は ArgumentException。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<InputEvent>> Plan(KeysAction action)
    {
        if (PanelRules.CheckKeys(action) is { } code)
        {
            throw new ArgumentException($"登録できないキーの動作です: {code}", nameof(action));
        }

        return action.Steps.Select(step =>
        {
            var mods = step.Mods.Select(m => KeyTable.TryModVk(m, out var vk) ? vk : (ushort)0).ToList();
            KeyTable.TryVk(step.Key, out var key);
            var events = new List<InputEvent>(mods.Count * 2 + 2);
            events.AddRange(mods.Select(m => new InputEvent(InputKind.Key, m, true)));
            events.Add(new(InputKind.Key, key, true));
            events.Add(new(InputKind.Key, key, false));
            events.AddRange(Enumerable.Reverse(mods).Select(m => new InputEvent(InputKind.Key, m, false)));
            return (IReadOnlyList<InputEvent>)events;
        }).ToList();
    }

    /// <summary>押している間だけ押すキー(ステップ 1 つ)の、押す並び(修飾キー → キー)と離す並び(キー → 修飾キーの逆順)。登録できない動作は ArgumentException。</summary>
    public static (IReadOnlyList<InputEvent> Down, IReadOnlyList<InputEvent> Up) Hold(KeysAction action)
    {
        var step = Plan(action)[0];
        return (step.Where(e => e.Down).ToList(), step.Where(e => !e.Down).ToList());
    }

    /// <summary>メディアの 1 回分(押す・離す)。知らない command は ArgumentException。</summary>
    public static IReadOnlyList<InputEvent> Media(MediaAction action) =>
        MediaKeys.TryVk(action.Command, out var vk)
            ? [new(InputKind.Key, vk, true), new(InputKind.Key, vk, false)]
            : throw new ArgumentException("知らないメディアの命令です", nameof(action));
}
