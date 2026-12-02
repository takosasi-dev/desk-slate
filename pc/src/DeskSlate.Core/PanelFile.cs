// パネルの設定の書き出しと読み込み(仕様書 FR-12)。形は settings.json の "panel" と同じ。読み込んだスクリプトの動作は「未承認」にする。
using System.Text.Json;

namespace DeskSlate.Core;

public static class PanelFile
{
    public static string Export(Panel panel) => JsonSerializer.Serialize(panel, SettingsStore.Options);

    /// <summary>読めない・知らない種類の動作がある → JsonException。読めたら Normalize して承認を外した物を返す。</summary>
    public static Panel Import(string json)
    {
        Panel? panel;
        try
        {
            panel = JsonSerializer.Deserialize<Panel>(json, SettingsStore.Options);
        }
        catch (NotSupportedException ex)
        {
            // "type" の無い動作(抽象の型を作れない)も、壊れたファイルとして扱う
            throw new JsonException("動作の種類が読めません", ex);
        }

        return (panel ?? throw new JsonException("パネルが null です")).Normalize().WithoutApprovals();
    }
}
