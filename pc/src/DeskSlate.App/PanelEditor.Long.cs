// パネルの編集の、長く押した時の動作(2026-12-22)。欄も操作も普段の動作と同じ物を使い、どちらの側かを isLong で渡す。
// 札は なし・別の動作・長く押した時だけ の 3 つ。替えて戻した時に前の動作が残るように、替える前の物をボタンごとに覚えておく(アプリを閉じるまで)。
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>長く押した時の札。</summary>
internal enum LongMode { None, Action, Only }

public partial class PanelEditor
{
    private readonly Dictionary<string, ButtonAction> _longs = [];

    /// <summary>その側の、直している所の番号。</summary>
    private ref int PartOf(bool isLong) => ref (isLong ? ref _longPart : ref _part);

    private static ButtonAction? RootOf(PanelButtonDef d, bool isLong) => isLong ? d.LongAction : d.Action;

    private static PanelButtonDef With(PanelButtonDef d, bool isLong, ButtonAction action) =>
        isLong ? d with { LongAction = action, LongOnly = false } : d with { Action = action };

    internal static LongMode ModeOf(PanelButtonDef d) => d.LongOnly ? LongMode.Only : d.LongAction is null ? LongMode.None : LongMode.Action;

    /// <summary>このボタンで動く物の全部: 普段の動作と、長く押した時の動作。「長く押した時だけ」のボタンは、長く押しても普段の動作が動く(LongAction は使われない)。</summary>
    internal static IReadOnlyList<ButtonAction> ActionsOf(PanelButtonDef b) => b is { LongOnly: false, LongAction: { } l } ? [b.Action, l] : [b.Action];

    /// <summary>札を替える。「別の動作」で、前に書いた物も無ければ、何も変えずに偽(一覧から選ぶ)。</summary>
    internal bool SetLongMode(LongMode mode)
    {
        CommitTyping();
        if (_draft is not { } d || ModeOf(d) == mode)
        {
            return true;
        }

        var kept = d.LongAction ?? _longs.GetValueOrDefault(d.Id);
        if (mode == LongMode.Action && kept is null)
        {
            return false;
        }

        if (kept is not null)
        {
            _longs[d.Id] = kept;
        }

        _longPart = 0;
        Apply(x => x with { LongAction = mode == LongMode.Action ? kept : null, LongOnly = mode == LongMode.Only });
        return true;
    }
}
