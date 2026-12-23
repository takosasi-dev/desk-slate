// 外部タイルのファイル 1 つの検査(追補1 §9.2・FR-3・FR-4・INV-3)。通れば中身、通らなければ理由の符号と項目の名前だけを返す(一部だけ使わない。D-5)。
// ファイルには触らない(読むのは Platform の ExtTileWatcher)。中身の文字は、理由にもログにも出さない(INV-6)。
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace DeskSlate.Core;

/// <summary>外部タイルの上限(D-6・§9.2)。文字の数は見た目の 1 文字(書記素)。</summary>
public static class ExtLimits
{
    public const int MaxSources = 16;
    public const int MaxTiles = 16;
    public const int MaxBytes = 64 * 1024;
    public const int MaxName = 32;
    public const int MaxTitle = 20;
    public const int MaxText = 80;
    public const int MaxUnit = 8;
    public const int MinTtlSec = 10;
    public const int MaxTtlSec = 86400;
    public static readonly TimeSpan MaxAhead = TimeSpan.FromMinutes(5);
}

/// <summary>通ったファイルの中身。</summary>
public sealed record ExtTileFile(string Title, DateTimeOffset UpdatedAt, int TtlSec, IReadOnlyList<ExtTileItem> Tiles)
{
    /// <summary>この時刻を過ぎたら古い(ちょうどはまだ出す。D-4)。</summary>
    public DateTimeOffset ExpiresAt => UpdatedAt.AddSeconds(TtlSec);
}

/// <summary>タイル 1 つ。State は ok・warn・bad・unknown。</summary>
public sealed record ExtTileItem(string Id, string Title, string? Text, double? Value, string? Unit, string State);

/// <summary>検査の結果。通れば File、通らなければ Reason(too_large・bad_json・bad_schema・bad_time・bad_field)。Field は bad_field の項目(例: tiles[1].title)。</summary>
public sealed record ExtTileCheck(ExtTileFile? File, string? Reason = null, string? Field = null);

public static class ExtTileParser
{
    private static readonly string[] States = ["ok", "warn", "bad", "unknown"];

    /// <summary>source とタイルの id の形: 半角の英小文字・数字・ハイフンで 1〜32 文字。</summary>
    public static bool IsName(string s) =>
        s.Length is >= 1 and <= ExtLimits.MaxName && s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    /// <summary>大きすぎるファイルは、中身を読まずに断る(INV-3)。</summary>
    /// <param name="length">開いたファイルの長さ。</param>
    /// <param name="read">中身を読む口。長さが上限を超えていれば呼ばない。</param>
    public static ExtTileCheck Check(long length, Func<ReadOnlyMemory<byte>> read, DateTimeOffset now) =>
        length > ExtLimits.MaxBytes ? new(null, "too_large") : Parse(read(), now);

    public static ExtTileCheck Parse(ReadOnlyMemory<byte> bytes, DateTimeOffset now)
    {
        if (bytes.Length > ExtLimits.MaxBytes)
        {
            return new(null, "too_large"); // 読んでいる間に伸びた
        }

        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        // JsonDocument は文字の中の壊れた UTF-8(Shift_JIS で書いた物)を通すので、先に見る
        if (!Utf8.IsValid(bytes.Span))
        {
            return new(null, "bad_json");
        }

        try
        {
            using var doc = JsonDocument.Parse(bytes);
            return Read(doc.RootElement, now);
        }
        catch (JsonException)
        {
            return new(null, "bad_json");
        }
    }

    private static ExtTileCheck Read(JsonElement root, DateTimeOffset now)
    {
        if (root.ValueKind != JsonValueKind.Object || Number(root, "schema") is not 1)
        {
            return new(null, "bad_schema");
        }

        if (Text(root, "title", ExtLimits.MaxTitle) is not { Length: > 0 } title)
        {
            return Bad("title");
        }

        if (Time(root, "updatedAt") is not { } updatedAt || updatedAt > now + ExtLimits.MaxAhead)
        {
            return new(null, "bad_time");
        }

        if (Number(root, "ttlSec") is not (>= ExtLimits.MinTtlSec and <= ExtLimits.MaxTtlSec and var ttl) || ttl != Math.Floor(ttl))
        {
            return Bad("ttlSec");
        }

        if (Get(root, "tiles") is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() is 0 or > ExtLimits.MaxTiles)
        {
            return Bad("tiles");
        }

        var tiles = new List<ExtTileItem>();
        foreach (var e in list.EnumerateArray())
        {
            var at = $"tiles[{tiles.Count.ToString(CultureInfo.InvariantCulture)}]";
            if (e.ValueKind != JsonValueKind.Object)
            {
                return Bad(at);
            }

            if (Text(e, "id", ExtLimits.MaxName) is not { } id || !IsName(id) || tiles.Any(t => t.Id == id))
            {
                return Bad(at + ".id");
            }

            if (Text(e, "title", ExtLimits.MaxTitle) is not { Length: > 0 } tileTitle)
            {
                return Bad(at + ".title");
            }

            if (Text(e, "text", ExtLimits.MaxText) is not { } text)
            {
                return Bad(at + ".text");
            }

            var value = Number(e, "value");
            if (value is null && Get(e, "value") is not null)
            {
                return Bad(at + ".value");
            }

            if (Text(e, "unit", ExtLimits.MaxUnit) is not { } unit)
            {
                return Bad(at + ".unit");
            }

            var state = Get(e, "state") is null ? "ok" : Array.Find(States, s => s == Text(e, "state", ExtLimits.MaxName));
            if (state is null)
            {
                return Bad(at + ".state");
            }

            tiles.Add(new(id, tileTitle, text.Length > 0 ? text : null, value, unit.Length > 0 ? unit : null, state));
        }

        return new(new ExtTileFile(title, updatedAt, (int)ttl, tiles));
    }

    private static ExtTileCheck Bad(string field) => new(null, "bad_field", field);

    /// <summary>項目。無い物と null(C# の既定の書き方で出る)は同じに扱う。</summary>
    private static JsonElement? Get(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

    /// <summary>数。数でない・1e999 のように表せない物は null。</summary>
    private static double? Number(JsonElement e, string name) =>
        Get(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    /// <summary>文字。無ければ空。文字でない・長すぎる・壊れている(サロゲートの片方だけ)物は null。</summary>
    private static string? Text(JsonElement e, string name, int max)
    {
        if (Get(e, name) is not { } v)
        {
            return "";
        }

        if (v.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string raw;
        try
        {
            raw = v.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var text = OneLine(raw);
        return new StringInfo(text).LengthInTextElements <= max ? text : null;
    }

    /// <summary>制御文字(改行・タブ・行の区切り)の続きを空白 1 つにする。</summary>
    private static string OneLine(string raw)
    {
        var text = new StringBuilder(raw.Length);
        var gap = false;
        foreach (var c in raw)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029')
            {
                gap = true;
                continue;
            }

            if (gap)
            {
                text.Append(' ');
                gap = false;
            }

            text.Append(c);
        }

        return (gap ? text.Append(' ') : text).ToString();
    }

    /// <summary>時差(Z か ±hh:mm)の付いた日時。付いていない物は、書いた側と読む側で違う時刻になるので通さない。</summary>
    private static DateTimeOffset? Time(JsonElement e, string name) =>
        Get(e, name) is { ValueKind: JsonValueKind.String } v && v.TryGetDateTimeOffset(out var t)
        && v.GetString() is { } s && s.IndexOf('T', StringComparison.Ordinal) is > 0 and var at && s.AsSpan(at).IndexOfAny('Z', '+', '-') > 0 ? t : null;
}
