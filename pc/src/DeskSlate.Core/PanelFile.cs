// パネルの設定の書き出しと読み込み(仕様書 FR-12)。形は settings.json の "panel" と同じ。読み込んだスクリプトの動作は「未承認」にする。
// 自分の画像を使っていれば、中身も "pictures"(印 → PNG の Base64)で一緒に書く(古い版は読み飛ばす)。
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeskSlate.Core;

public static class PanelFile
{
    /// <param name="picture">自分の画像(印 → PNG)。渡さなければ画像の中身は書かない。</param>
    public static string Export(Panel panel, Func<string, byte[]?>? picture = null)
    {
        var pictures = picture is null ? [] : panel.Pictures().Select(m => (Mark: m, Png: picture(m))).Where(p => p.Png is not null).ToList();
        if (pictures.Count == 0)
        {
            return JsonSerializer.Serialize(panel, SettingsStore.Options);
        }

        var json = JsonSerializer.SerializeToNode(panel, SettingsStore.Options)!.AsObject();
        json["pictures"] = new JsonObject(pictures.Select(p => KeyValuePair.Create(p.Mark, (JsonNode?)Convert.ToBase64String(p.Png!))));
        return json.ToJsonString(SettingsStore.Options);
    }

    /// <summary>書き出したファイルの中の自分の画像のうち、[panel] が使っていて、印と中身が合い、端末へ送ってよい物だけ(ほかは黙って捨てる)。同じ名前が 2 つあるファイル → JsonException。</summary>
    public static IReadOnlyList<byte[]> PicturesIn(string json, Panel panel)
    {
        if (JsonNode.Parse(json, documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, AllowDuplicateProperties = false }) is not JsonObject root || root["pictures"] is not JsonObject pictures)
        {
            return [];
        }

        var found = new List<byte[]>();
        foreach (var mark in panel.Pictures())
        {
            var text = pictures[mark] is JsonValue v && v.TryGetValue(out string? s) ? s : "";
            var png = new byte[text.Length / 4 * 3 + 3];
            if (Convert.TryFromBase64String(text, png, out var length) && PictureStore.IsUsable(png.AsSpan(0, length)) && PictureStore.MarkOf(png[..length]) == mark)
            {
                found.Add(png[..length]);
            }
        }

        return found;
    }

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

        var read = (panel ?? throw new JsonException("パネルが null です")).Normalize();
        // 読めない動作は元の JSON のまま残るので、読み込みでは受けない(後の版で読めるようになった時に、よそのファイルの承認が生きてしまう)
        return read.Pages.Any(p => p.Buttons.Any(b => b.Action is UnknownAction || b.LongAction is UnknownAction))
            ? throw new JsonException("動作の種類が読めません")
            : read.WithoutApprovals();
    }
}
