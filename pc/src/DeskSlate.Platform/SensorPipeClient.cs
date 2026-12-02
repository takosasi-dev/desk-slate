// SensorHost のパイプ「DeskSlate.Sensors.<SID>」を読むだけの口(仕様書 §9.9・FR-18・INV-2)。こちらからは何も書かない。
// つながらない・切れたら 10 秒おきにつなぎ直す。読めない行は捨てて続ける。5 秒来ない時の「起動していない」は Core が決める。
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class SensorPipeClient(string? pipeName = null, TimeSpan? retry = null) : ISensorClient
{
    private readonly string _name = pipeName ?? PipeNameFor(WindowsIdentity.GetCurrent().User?.Value ?? "");
    private readonly TimeSpan _retry = retry ?? TimeSpan.FromSeconds(10);

    public event Action<SensorLine>? Line;

    public static string PipeNameFor(string sid) => "DeskSlate.Sensors." + sid;

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.In, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(1000, ct).ConfigureAwait(false);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } text)
                {
                    if (Parse(text) is { } line)
                    {
                        Line?.Invoke(line);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                // 起動していない・切れた・読めない。待ってからつなぎ直す
            }

            try
            {
                await Task.Delay(_retry, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>§9.9 の 1 行を読む。JSON でなければ null。知らない driver は unknown、形の合わないセンサーは飛ばす。</summary>
    internal static SensorLine? Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var at = root.TryGetProperty("at", out var a) && a.ValueKind == JsonValueKind.String && a.TryGetDateTimeOffset(out var t) ? t : DateTimeOffset.Now;
            var driver = root.TryGetProperty("driver", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is "ok" or "missing"
                ? d.GetString()!
                : "unknown";
            var values = new Dictionary<string, double>();
            if (root.TryGetProperty("sensors", out var sensors) && sensors.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in sensors.EnumerateArray())
                {
                    if (s.ValueKind == JsonValueKind.Object
                        && s.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && s.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var x))
                    {
                        values[id.GetString()!] = x;
                    }
                }
            }

            return new SensorLine(at, driver, values);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
