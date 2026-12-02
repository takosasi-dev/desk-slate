// DeskSlate.SensorHost の入口。管理者で動き、センサーの値を読んで名前付きパイプに書くだけのプロセス(仕様書 D-5・D-6・§9.9・INV-2)。
// 引数: なし(自分の SID)か <SID>(タスクが渡す)でパイプに書く、--probe で一覧、--install-task <SID>・--remove-task でタスク。
// ネットを使わない・ファイルを書かない・パイプから何も読まない・ハードウェアへ書かない。
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DeskSlate.SensorHost;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

try
{
    switch (args)
    {
        case ["--probe"]:
            Probe();
            return 0;
        case ["--install-task", var text] when Sid(text) is { } sid:
            TaskInstaller.Install(sid);
            return 0;
        case ["--remove-task"]:
            TaskInstaller.Remove();
            return 0;
        case []:
            Serve(WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("利用者の SID が取れません"));
            return 0;
        case [var text] when Sid(text) is { } sid:
            Serve(sid);
            return 0;
        default:
            Console.Error.WriteLine("使い方: DeskSlate.SensorHost [<SID> | --probe | --install-task <SID> | --remove-task]");
            return 2;
    }
}
#pragma warning disable CA1031 // 終了コード 1 で終え、タスク スケジューラの再起動に任せる(§9.9)。理由は種類だけ出す
catch (Exception e)
#pragma warning restore CA1031
{
    Console.Error.WriteLine($"失敗: {e.GetType().Name}");
    return 1;
}

static SecurityIdentifier? Sid(string text)
{
    try
    {
        // 利用者のアカウントの SID だけ(WD = 全員 などの決まった名前を通さない)
        var sid = new SecurityIdentifier(text);
        return sid.IsAccountSid() ? sid : null;
    }
    catch (ArgumentException)
    {
        return null;
    }
}

// その利用者だけが読めるパイプを 1 本作り、つながっている間 2 秒ごとに 1 行書く。切れたら待ち直す。
static void Serve(SecurityIdentifier sid)
{
    var security = new PipeSecurity();
    security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));

    // FirstPipeInstance: 同じ名前のパイプを先に作った物がいたら、作らずに終わる(なりすましを避ける)。出力バッファが 0 だと相手が読むまで書き込みが返らない
    using var pipe = NamedPipeServerStreamAcl.Create($"DeskSlate.Sensors.{sid.Value}", PipeDirection.Out, 1,
        PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance, 0, 4096, security);
    var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
    computer.Open();
    try
    {
        while (true)
        {
            pipe.WaitForConnection();
            try
            {
                while (true)
                {
                    var line = SensorMap.Line(DateTimeOffset.Now, Driver(), SensorMap.Pick(ReadAll(computer)));
                    pipe.Write(Encoding.UTF8.GetBytes(line + "\n"));
                    pipe.Flush();
                    Thread.Sleep(2000);
                }
            }
            catch (IOException)
            {
                // 本体が切った。作り直さず(DACL が読みだけなので作り直せないことがある)、同じパイプで待ち直す
            }

            pipe.Disconnect();
        }
    }
    finally
    {
        computer.Close();
    }
}

static string Driver()
{
    try
    {
        return PawnIo.IsInstalled ? "ok" : "missing";
    }
#pragma warning disable CA1031 // ドライバの状態が読めないだけで、温度の送り出しは止めない
    catch (Exception)
#pragma warning restore CA1031
    {
        return "unknown";
    }
}

static List<Reading> ReadAll(Computer computer)
{
    var readings = new List<Reading>();
    foreach (var hw in computer.Hardware)
    {
        var kind = hw.HardwareType switch
        {
            HardwareType.Cpu => "cpu",
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "gpu",
            HardwareType.Motherboard => "board",
            _ => null,
        };
        if (kind is not null)
        {
            Collect(hw, kind, readings);
        }
    }

    return readings;
}

static void Collect(IHardware hw, string kind, List<Reading> readings)
{
    hw.Update();
    readings.AddRange(hw.Sensors.Select(s => new Reading(kind, s.SensorType.ToString(), s.Name, s.Value)));
    foreach (var sub in hw.SubHardware)
    {
        Collect(sub, kind, readings);
    }
}

static void Probe()
{
    Console.WriteLine($"LibreHardwareMonitorLib {typeof(Computer).Assembly.GetName().Version}");
    Console.WriteLine($"PawnIO: IsInstalled={PawnIo.IsInstalled} Version={PawnIo.Version}");

    // 温度とファンに要る 3 種だけを開く。ストレージやコントローラーは読まない。
    var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
    computer.Open();
    try
    {
        // 負荷やファンは 2 回目の読みから値が出る物があるので、1 回空読みしてから出す
        Walk(computer.Hardware, 0, print: false);
        Thread.Sleep(1000);
        Walk(computer.Hardware, 0, print: true);
        Console.WriteLine("当て方(仮決め): " + SensorMap.Line(DateTimeOffset.Now, Driver(), SensorMap.Pick(ReadAll(computer))));
    }
    finally
    {
        computer.Close();
    }
}

static void Walk(IEnumerable<IHardware> hardware, int depth, bool print)
{
    var indent = new string(' ', depth * 2);
    foreach (var hw in hardware)
    {
        hw.Update();
        if (print)
        {
            Console.WriteLine($"{indent}[{hw.HardwareType}] {hw.Name}  ({hw.Identifier})");
            foreach (var s in hw.Sensors)
            {
                Console.WriteLine($"{indent}  {s.SensorType} #{s.Index} {s.Name} = {s.Value?.ToString("0.##") ?? "—"}  ({s.Identifier})");
            }
        }

        Walk(hw.SubHardware, depth + 1, print);
    }
}
