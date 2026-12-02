// LibreHardwareMonitorLib の読みから cpuTemp・gpuTemp・fan:<n> を選び、パイプの 1 行(仕様書 §9.9)を作る純粋な関数。
// 当て方は契約 INTERFACES-P67 の仮決め(§8.3 が空のため)。ハードウェアのライブラリに触らないので、テストはこのファイルだけを取り込む。
using System.Text.Json;

namespace DeskSlate.SensorHost;

/// <param name="Hw">"cpu"・"gpu"・"board"(マザーボードとその下のハードウェア)。</param>
/// <param name="Type">LibreHardwareMonitor の SensorType の名前("Temperature"・"Fan" ほか)。</param>
public sealed record Reading(string Hw, string Type, string Name, float? Value);

public static class SensorMap
{
    /// <summary>見つけた順の読みから、送る値を選ぶ。値の無いセンサーは送らない(fan の番号は値の有無に関わらず見つけた順)。</summary>
    public static List<(string Id, double Value)> Pick(IReadOnlyList<Reading> readings)
    {
        var picked = new List<(string Id, double Value)>();
        if (Temp(readings, "cpu", n => n.Contains("Package", StringComparison.Ordinal) || n.Contains("Tctl", StringComparison.Ordinal)) is { } cpu)
        {
            picked.Add(("cpuTemp", cpu));
        }

        if (Temp(readings, "gpu", n => n == "GPU Core") is { } gpu)
        {
            picked.Add(("gpuTemp", gpu));
        }

        var fan = 0;
        foreach (var r in readings.Where(r => r.Hw == "board" && r.Type == "Fan"))
        {
            fan++;
            if (r.Value is { } v)
            {
                picked.Add(($"fan:{fan}", Math.Round(v)));
            }
        }

        return picked;
    }

    /// <summary>§9.9 の 1 行(改行なし)。時刻は秒まで。</summary>
    public static string Line(DateTimeOffset at, string driver, IEnumerable<(string Id, double Value)> sensors) =>
        JsonSerializer.Serialize(new
        {
            at = at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond)),
            driver,
            sensors = sensors.Select(s => new { id = s.Id, value = s.Value }),
        });

    private static double? Temp(IReadOnlyList<Reading> readings, string hw, Func<string, bool> preferred)
    {
        var temps = readings.Where(r => r.Hw == hw && r.Type == "Temperature" && r.Value is not null).ToList();
        var hit = temps.FirstOrDefault(r => preferred(r.Name)) ?? temps.FirstOrDefault();
        return hit?.Value is { } v ? Math.Round(v, 1) : null;
    }
}
