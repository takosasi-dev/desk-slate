// SensorHost のタスクの登録と削除の口(仕様書 D-6・§10)。SensorHost.exe --install-task <SID> / --remove-task を昇格の動詞(runas)で起動する。
// UAC で「いいえ」なら偽。登録の有無はタスク スケジューラの COM で名前を引いて見る。テストでは起動の形(ProcessStartInfo)だけを確かめ、Start は呼ばない。
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class SensorTask(string? sensorHostExe = null) : ISensorTask
{
    /// <summary>SensorHost の TaskInstaller.TaskName と同じ文字。</summary>
    internal const string TaskName = "DeskSlate.SensorHost";

    private readonly string _exe = sensorHostExe ?? Path.Combine(AppContext.BaseDirectory, "sensorhost", "DeskSlate.SensorHost.exe");

    public bool IsInstalled()
    {
        try
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            service.Connect();
            service.GetFolder("\\").GetTask(TaskName);
            return true;
        }
#pragma warning disable CA1031 // 引けない(無い・見る権限が無い・COM が使えない)は「無い」として扱う
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    public Task<bool> InstallAsync() =>
        RunAsync(StartInfo(_exe, "--install-task " + (WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("利用者の SID が取れません"))));

    public Task<bool> RemoveAsync() => RunAsync(StartInfo(_exe, "--remove-task"));

    /// <summary>昇格の動詞で、窓を出さずに起動する形。</summary>
    internal static ProcessStartInfo StartInfo(string exe, string arguments) => new(exe, arguments)
    {
        UseShellExecute = true,
        Verb = "runas",
        WindowStyle = ProcessWindowStyle.Hidden,
    };

    private static async Task<bool> RunAsync(ProcessStartInfo info)
    {
        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false; // 1223 = UAC で断られた。ほかは exe が無いなど
        }
    }
}
