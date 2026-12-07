// ミキサーの音量プリセット(2026-12-05、依頼者「イヤホンとか変えた時にミキサーの音量のプリセットが欲しい」)。
// 保存・名前の変更・削除は PC の画面、当てるのは端末(MixerPreset 0x62)か PC の画面。当てると既定の再生デバイスを切り替えてから音量を入れる(依頼者の答え)。
// 自動では当てない(依頼者の答え「手でだけ」)。ただし 2026-12-07 に依頼者の判断で、設定 mixerAutoPreset(既定 偽)がオンの間だけ、
// 既定の再生デバイスが替わった時にそのデバイスのプリセットを自動で当てる(MixerService.AutoTarget)。今のプリセットへの書き戻しで音量を入れる事は今もしない。
namespace DeskSlate.Core;

/// <summary>プリセットに入れるアプリ 1 行。Key は MixerService の行の key(exe 名の小文字か "system")。音量は 0〜100。</summary>
public sealed record MixerPresetApp
{
    public string Key { get; init; } = "";
    public int Volume { get; init; }
    public bool Muted { get; init; }
}

/// <summary>
/// 保存した音量の組。DeviceId は Core Audio のデバイスの ID、DeviceName はその時の名前(ID が変わった時、たとえば Bluetooth を組み直した時に名前で探す)。
/// Apps は保存した時にあった行(隠した行も含む)。ここに無いアプリには触らない。
/// </summary>
public sealed record MixerPreset
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public int MasterVolume { get; init; }
    public bool MasterMuted { get; init; }
    public IReadOnlyList<MixerPresetApp> Apps { get; init; } = [];
}

public static class MixerPresetLimits
{
    public const int MaxPresets = 8;
    public const int MaxName = 20;
    public const int MaxApps = 64;

    /// <summary>設定から読んだ一覧を直す: 壊れた物(ID・名前・デバイスが空)と同じ ID の 2 個目を捨て、名前を切り、音量を丸め、数を絞る。</summary>
    public static IReadOnlyList<MixerPreset> Sanitize(IReadOnlyList<MixerPreset>? presets)
    {
        if (presets is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return presets
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.Name)
                && (!string.IsNullOrEmpty(p.DeviceId) || !string.IsNullOrEmpty(p.DeviceName)) && seen.Add(p.Id))
            .Take(MaxPresets)
            .Select(p => p with
            {
                Name = Trim(p.Name.Trim()),
                DeviceName = p.DeviceName ?? "",
                DeviceId = p.DeviceId ?? "",
                MasterVolume = Math.Clamp(p.MasterVolume, 0, 100),
                Apps = (p.Apps ?? [])
                    .Where(a => a is not null && !string.IsNullOrEmpty(a.Key))
                    .Select(a => a with { Key = a.Key.ToLowerInvariant(), Volume = Math.Clamp(a.Volume, 0, 100) })
                    .DistinctBy(a => a.Key)
                    .Take(MaxApps)
                    .ToList(),
            })
            .ToList();
    }

    /// <summary>名前を MaxName 文字(UTF-16 の数。サロゲートの片方で切らない)までにする。</summary>
    public static string Trim(string name)
    {
        if (name.Length <= MaxName)
        {
            return name;
        }

        var n = char.IsHighSurrogate(name[MaxName - 1]) ? MaxName - 1 : MaxName;
        return name[..n];
    }
}
