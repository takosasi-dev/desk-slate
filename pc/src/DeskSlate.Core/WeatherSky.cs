// 空のようすの名前(端末と PC が絵を選ぶ鍵)と、その文。WMO の天気の番号から決める所は、ここ 1 か所だけ。
// 番号の意味は https://open-meteo.com/en/docs の「WMO Weather interpretation codes」。
namespace DeskSlate.Core;

public static class WeatherSky
{
    public static readonly IReadOnlyList<string> Names = ["clear", "partly", "cloudy", "fog", "drizzle", "rain", "snow", "showers", "thunder"];

    public static string Of(int? code) => code switch
    {
        0 => "clear",
        1 or 2 => "partly",
        45 or 48 => "fog",
        >= 51 and <= 57 => "drizzle",
        >= 61 and <= 67 => "rain",
        (>= 71 and <= 77) or 85 or 86 => "snow",
        >= 80 and <= 82 => "showers",
        >= 95 and <= 99 => "thunder",
        _ => "cloudy", // 3 と、知らない番号
    };

    public static string Text(string sky, bool english) => sky switch
    {
        "clear" => english ? "Clear" : "晴れ",
        "partly" => english ? "Partly cloudy" : "晴れ時々くもり",
        "fog" => english ? "Fog" : "霧",
        "drizzle" => english ? "Drizzle" : "霧雨",
        "rain" => english ? "Rain" : "雨",
        "snow" => english ? "Snow" : "雪",
        "showers" => english ? "Showers" : "にわか雨",
        "thunder" => english ? "Thunderstorm" : "雷雨",
        _ => english ? "Cloudy" : "くもり",
    };
}
