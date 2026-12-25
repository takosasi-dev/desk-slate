// 設定ファイルの読み書き(仕様書 FR-30)。読めないときは既定値を返し、元のファイルを settings.broken-<日時>.json に残す。
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace DeskSlate.Core;

public sealed class SettingsStore(string path, IClock clock)
{
    /// <summary>settings.json とパネルの書き出し(FR-12)で同じ決まりを使う。</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowOutOfOrderMetadataProperties = true, // 手で直した JSON で "type" が先頭に無くても読む
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), // ラベルの日本語を \u にしない
    };

    /// <summary>設定を読む。壊れていたら、既定値と、残した元のファイルの場所を返す(呼ぶ側がログに書く)。</summary>
    public (Settings Settings, string? BrokenCopy) Load()
    {
        if (!File.Exists(path))
        {
            return (new Settings(), null);
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<Settings>(AtomicFile.Read(path, File.ReadAllText), Options) ?? throw new JsonException("設定が null です");
            return (TimerAction.DropCounters(loaded.Normalize()), null);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) // "type" の無い動作は NotSupportedException で来る
        {
            return (new Settings(), AtomicFile.SetAside(path, clock.UtcNow));
        }
    }

    public void Save(Settings settings) => AtomicFile.Write(path, Encoding.UTF8.GetBytes(Serialize(settings)));

    public static string Serialize(Settings settings) => JsonSerializer.Serialize(settings, Options);
}
