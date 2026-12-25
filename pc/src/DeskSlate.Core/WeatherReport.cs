// 天気サービス(Open-Meteo)の返事を読む所と、端末へ送る形への写し。外から来る文字なので、形の違う物・ありえない数は読まずに捨てる。
// 時刻はその場所の時刻(時差の欄 utc_offset_seconds)で来る。PC の時計の場所とは違うことがあるので、比べる前に必ず LocalTime で合わせる。
using System.Globalization;
using System.Text.Json;

namespace DeskSlate.Core;

public sealed record WeatherHour(DateTime Time, int Temp, int? Code, int? Pop);

public sealed record WeatherDay(DateOnly Date, int Hi, int Lo, int? Code, int? Pop);

/// <summary>探して見つかった場所。緯度と経度は、もう小数 2 桁に丸めてある。</summary>
public sealed record WeatherPlace(string Name, string Area, string Country, double Lat, double Lon);

/// <summary>1 回分の予報。Offset はその場所の時差、At は取れた時刻、Lat と Lon は頼んだ場所。</summary>
public sealed record WeatherReport(DateTimeOffset At, double Lat, double Lon, TimeSpan Offset, double Temp, int? Code, bool Day,
    IReadOnlyList<WeatherHour> Hours, IReadOnlyList<WeatherDay> Days)
{
    public const int HourStep = 3, MaxHours = 4, MaxDays = 3;

    /// <summary>その場所の今の時刻。</summary>
    public DateTime LocalTime(DateTimeOffset now) => now.ToOffset(Offset).DateTime;

    /// <summary>端末へ送る形: 今より後の 3 時間おき(0・3・6…時)を 4 つまでと、明日から 3 日分まで。local はその場所の今の時刻。</summary>
    public DashWeather ToTile(DateTime local, string place)
    {
        var today = DateOnly.FromDateTime(local);
        var now = Days.FirstOrDefault(d => d.Date == today);
        var hours = Hours.Where(h => h.Time > local && h.Time is { Minute: 0 } t && t.Hour % HourStep == 0).Take(MaxHours)
            .Select(h => new DashWeatherHour(h.Time.ToString("HH:mm", CultureInfo.InvariantCulture), WeatherSky.Of(h.Code), h.Temp, h.Pop)).ToList();
        var days = Days.Where(d => d.Date > today).Take(MaxDays)
            .Select(d => new DashWeatherDay(d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), WeatherSky.Of(d.Code), d.Hi, d.Lo, d.Pop)).ToList();
        return new(WeatherSky.Of(Code), Day, now?.Hi, now?.Lo, now?.Pop, place.Length > 0 ? place : null, hours.Count > 0 ? hours : null, days.Count > 0 ? days : null);
    }

    /// <summary>予報の返事を読む。今の気温か時差が無ければ null。時間ごと・日ごとの欠けた所は、そこだけ飛ばす。</summary>
    public static WeatherReport? Parse(string json, DateTimeOffset at, double lat, double lon)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (Obj(root, "current") is not { } current || Temperature(Prop(current, "temperature_2m")) is not { } temp
                || Int(Prop(root, "utc_offset_seconds")) is not (>= -64800 and <= 64800 and var offset) || offset % 60 != 0)
            {
                return null;
            }

            var hours = new List<WeatherHour>();
            if (Obj(root, "hourly") is { } h)
            {
                foreach (var (i, time) in Times(h, "yyyy-MM-dd'T'HH:mm"))
                {
                    if (Temperature(Item(h, "temperature_2m", i)) is { } t)
                    {
                        hours.Add(new(time, Whole(t), Int(Item(h, "weather_code", i)), Percent(Item(h, "precipitation_probability", i))));
                    }
                }
            }

            var days = new List<WeatherDay>();
            if (Obj(root, "daily") is { } d)
            {
                foreach (var (i, time) in Times(d, "yyyy-MM-dd"))
                {
                    if (Temperature(Item(d, "temperature_2m_max", i)) is { } hi && Temperature(Item(d, "temperature_2m_min", i)) is { } lo)
                    {
                        days.Add(new(DateOnly.FromDateTime(time), Whole(hi), Whole(lo), Int(Item(d, "weather_code", i)), Percent(Item(d, "precipitation_probability_max", i))));
                    }
                }
            }

            return new(at, lat, lon, TimeSpan.FromSeconds(offset), temp, Int(Prop(current, "weather_code")), Int(Prop(current, "is_day")) != 0, hours, days);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>場所を探した返事を読む。見つからない時は results が無く、空の一覧になる。JSON でなければ null。</summary>
    public static IReadOnlyList<WeatherPlace>? ParsePlaces(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var places = new List<WeatherPlace>();
            if (Prop(doc.RootElement, "results") is { ValueKind: JsonValueKind.Array } results)
            {
                foreach (var e in results.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
                {
                    var at = new WeatherSettings { Name = Str(e, "name"), Lat = Num(Prop(e, "latitude")), Lon = Num(Prop(e, "longitude")) }.Normalize();
                    if (at is { Name.Length: > 0, Lat: { } lat, Lon: { } lon })
                    {
                        places.Add(new(at.Name, Str(e, "admin1"), Str(e, "country"), lat, lon));
                    }
                }
            }

            return places;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>端末と同じ丸め(-0.4 は 0)。</summary>
    private static int Whole(double v) => (int)Math.Floor(v + 0.5);

    private static IEnumerable<(int Index, DateTime Time)> Times(JsonElement block, string format)
    {
        if (Prop(block, "time") is not { ValueKind: JsonValueKind.Array } times)
        {
            yield break;
        }

        var i = 0;
        foreach (var t in times.EnumerateArray())
        {
            if (t.ValueKind == JsonValueKind.String && DateTime.TryParseExact(t.GetString(), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                yield return (i, time);
            }

            i++;
        }
    }

    private static JsonElement? Prop(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static JsonElement? Obj(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.Object } v ? v : null;

    private static JsonElement? Item(JsonElement block, string name, int i) =>
        Prop(block, name) is { ValueKind: JsonValueKind.Array } list && i < list.GetArrayLength() ? list[i] : null;

    private static string Str(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";

    private static double? Num(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    private static int? Int(JsonElement? e) => Num(e) is >= -1_000_000 and <= 1_000_000 and var d ? (int)d : null;

    /// <summary>摂氏として、ありえない数は捨てる。</summary>
    private static double? Temperature(JsonElement? e) => Num(e) is >= -100 and <= 80 and var t ? t : null;

    private static int? Percent(JsonElement? e) => Num(e) is >= 0 and <= 100 and var p ? Whole(p) : null;
}
