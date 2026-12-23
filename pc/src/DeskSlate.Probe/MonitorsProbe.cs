// つながっているモニターの一覧と、明るさを DDC/CI で読めるか・書けるかの実測(追補4 §8.2・§9.2)。
// モニターに送るのは、対応の確認・明るさの読み書き・手続きの取得と解放だけ(追補4 INV-1)。名前の一覧までは何も送らず、読む前と書く前に確かめる。
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskSlate.Probe;

internal static partial class MonitorsProbe
{
    private const uint CapsBrightness = 0x2; // MC_CAPS_BRIGHTNESS
    private static volatile bool _stop;

    internal static int Run(string[] args)
    {
        var tryWrite = args is ["--try"];
        var monitors = List();
        Console.WriteLine($"モニター: {monitors.Count} 台");
        foreach (var m in monitors)
        {
            Console.WriteLine($"  {m.Device} {(m.Primary ? "(主) " : "")}{m.Width}x{m.Height}  {m.Name}");
            Console.WriteLine($"      DeviceID: {m.Id}");
        }

        Console.WriteLine();
        if (!Confirm(tryWrite
                ? "この後、モニターごとに確かめてから、明るさを 10 下げる・10 上げる・元に戻す、を試します。続けますか"
                : "この後、モニターから明るさの値を読みます(変えません)。続けますか"))
        {
            Console.WriteLine("monitors: 何も読まずに終わりました");
            return 0;
        }

        // 途中で止められても、明るさを戻してから終わる
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            _stop = true;
        };
        foreach (var m in monitors)
        {
            Console.WriteLine();
            Console.WriteLine($"{m.Device} {m.Name}");
            Console.WriteLine("  " + Attempt.Read(() => Check(m.Handle, tryWrite)));
        }

        return 0;
    }

    private static string Check(IntPtr handle, bool tryWrite)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out var count) || count == 0)
        {
            return "手続きが取れません: " + Error();
        }

        var physical = new PHYSICAL_MONITOR[count];
        if (!GetPhysicalMonitorsFromHMONITOR(handle, count, physical))
        {
            return "手続きが取れません: " + Error();
        }

        try
        {
            foreach (var p in physical)
            {
                One(p.Handle, p.Description, tryWrite);
            }
        }
        finally
        {
            DestroyPhysicalMonitors(count, physical);
        }

        return "ここまで";
    }

    private static void One(IntPtr p, string description, bool tryWrite)
    {
        Console.WriteLine($"  手続きの名前: {description}");
        var clock = Stopwatch.StartNew();
        var asked = GetMonitorCapabilities(p, out var caps, out _);
        var why = asked ? "" : Error();
        Console.WriteLine($"  GetMonitorCapabilities: {(asked ? $"0x{caps:X} 明るさ {((caps & CapsBrightness) != 0 ? "あり" : "なし")}" : why)} ({clock.ElapsedMilliseconds} ms)");
        if (Read(p) is not { } now)
        {
            return;
        }

        Console.WriteLine($"  最小 {now.Min} / 今 {now.Now} / 最大 {now.Max}");
        if (!tryWrite || now.Max <= now.Min)
        {
            return;
        }

        if (!Confirm("  このモニターで試しますか"))
        {
            return;
        }

        Trial(p, now);
    }

    /// <summary>追補4 §9.2 の試し。どう終わっても、最後に元の値を書く。</summary>
    private static void Trial(IntPtr p, Range before)
    {
        var down = (uint)Math.Max((long)before.Now - 10, before.Min);
        var up = Math.Min(before.Now + 10, before.Max);
        var same = 0;
        try
        {
            same += Step(p, down, wait: true);
            same += Step(p, up, wait: true);
        }
        finally
        {
            same += Step(p, before.Now, wait: false);
        }

        Console.WriteLine($"  読んだ値が書いた値と同じだったのは 3 回中 {same} 回。画面の明るさは、目で見て 2 回変わりましたか(答えも一緒に貼ってください)");
    }

    private static int Step(IntPtr p, uint value, bool wait)
    {
        if (wait && _stop)
        {
            return 0;
        }

        var clock = Stopwatch.StartNew();
        var ok = SetMonitorBrightness(p, value);
        var why = ok ? "" : " 失敗: " + Error();
        Console.WriteLine($"  書く {value}{why} ({clock.ElapsedMilliseconds} ms)");
        for (var i = 0; wait && !_stop && i < 10; i++)
        {
            Thread.Sleep(100);
        }

        return ok && Read(p) is { } r && r.Now == value ? 1 : 0;
    }

    private static Range? Read(IntPtr p)
    {
        var clock = Stopwatch.StartNew();
        if (!GetMonitorBrightness(p, out var min, out var now, out var max))
        {
            Console.WriteLine($"  明るさを読めません: {Error()} ({clock.ElapsedMilliseconds} ms)");
            return null;
        }

        Console.WriteLine($"  読む → {now} ({clock.ElapsedMilliseconds} ms)");
        return new Range(min, now, max);
    }

    private static bool Confirm(string question)
    {
        Console.Write(question + " [y/N]: ");
        return string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase);
    }

    private static string Error() => $"0x{Marshal.GetLastPInvokeError():X8} {Marshal.GetLastPInvokeErrorMessage()}";

    private static List<Monitor> List()
    {
        var found = new List<Monitor>();
        bool Add(IntPtr handle, IntPtr dc, IntPtr rect, IntPtr data)
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfoW(handle, ref info))
            {
                var d = new DISPLAY_DEVICE { Size = Marshal.SizeOf<DISPLAY_DEVICE>() };
                var named = EnumDisplayDevicesW(info.Device, 0, ref d, 1); // 1 = EDD_GET_DEVICE_INTERFACE_NAME
                found.Add(new Monitor(handle, info.Device, named ? d.Text : "(名前なし)", named ? d.Id : "(なし)", (info.Flags & 1) != 0,
                    info.Right - info.Left, info.Bottom - info.Top));
            }

            return true;
        }

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Add, IntPtr.Zero);
        return found;
    }

    private sealed record Monitor(IntPtr Handle, string Device, string Name, string Id, bool Primary, int Width, int Height);

    private readonly record struct Range(uint Min, uint Now, uint Max);

    // ---- 宣言(Microsoft Learn の highlevelmonitorconfigurationapi / physicalmonitorenumerationapi / winuser のページのとおり) ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Text;
        public uint State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Key;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

#pragma warning disable SYSLIB1054 // 構造体に固定長の文字列があるので、生成の方は使わない
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string device, uint index, ref DISPLAY_DEVICE info, uint flags);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint count, [In] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorCapabilities(IntPtr monitor, out uint capabilities, out uint temperatures);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint now, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(IntPtr monitor, uint value);
#pragma warning restore SYSLIB1054
}
