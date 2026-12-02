// 管理者なしで取れる基本の値(仕様書 D-4・§8.1 の Probe で選んだ API)。CPU は GetSystemTimes、GPU は GPU Engine の 3D の合計、
// ネットは動いていて仮想でないインターフェースの合計、ディスクは DriveInfo(種類で絞らない)、メモリは GlobalMemoryStatusEx、電池は GetSystemPowerStatus。
// 差で出す値(CPU・GPU・ネット)は前回の読みとの差。初回と取れない値は null。GB は 2^30 バイト(タスク マネージャーに合わせる)。
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class SystemMetrics : IMetricsSource
{
    private const double Gib = 1024.0 * 1024 * 1024;
    private static readonly TimeSpan DiskTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private bool? _hasGpu;
    private (ulong Idle, ulong Total)? _cpu;
    private (long Rx, long Tx, long At)? _net;
    private Dictionary<string, CounterSample>? _gpu;

    // 作るのは軽く(UI スレッドで作られてもよいように)。最初の Read は差が取れないので CPU・GPU・ネットが null で、1 秒ほどかかる
    public MetricsSample Read()
    {
        lock (_gate)
        {
            var (used, total) = Memory();
            var (send, recv) = Net();
            var (battery, plugged) = Battery();
            return new MetricsSample(Cpu(), used, total, Gpu(), send, recv, battery, plugged);
        }
    }

    /// <summary>ネットワークのドライブで止まらないよう、5 秒で打ち切る(§10)。読めなければ値は null。</summary>
    public DiskSample ReadDisk(string drive)
    {
        var read = Task.Run(() =>
        {
            var d = new DriveInfo(drive);
            return d.IsReady ? new DiskSample(drive, d.AvailableFreeSpace / Gib, d.TotalSize / Gib) : null;
        });
        try
        {
            if (read.Wait(DiskTimeout) && read.Result is { } sample)
            {
                return sample;
            }
        }
        catch (AggregateException)
        {
            // 知らないドライブ名・読めないドライブ
        }

        return new DiskSample(drive, null, null);
    }

    /// <summary>合計に入れるインターフェースか。仮想の物(Hyper-V・VPN など)は物理の物と同じ通信を数え直すので外す。</summary>
    // ponytail: 説明の文字で見分ける。漏れが出たら GetIfTable2 の HardwareInterface の印に替える
    internal static bool IsPhysical(NetworkInterfaceType type, string description)
    {
        if (type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        {
            return false;
        }

        string[] virtualWords = ["virtual", "hyper-v", "vmware", "virtualbox", "pseudo", "miniport", "loopback", "tap-", "wintun", "wireguard", "vpn", "npcap", "filter"];
        return !virtualWords.Any(w => description.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private double? Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return null;
        }

        // kernel の時間は idle を含む
        var now = (Idle: idle.Value, Total: kernel.Value + user.Value);
        var last = _cpu;
        _cpu = now;
        if (last is not { } p || now.Total <= p.Total || now.Idle < p.Idle)
        {
            return null;
        }

        var dTotal = (double)(now.Total - p.Total);
        return Math.Clamp(100.0 * (dTotal - (now.Idle - p.Idle)) / dTotal, 0, 100);
    }

    private static (double? Used, double? Total) Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? ((m.ullTotalPhys - m.ullAvailPhys) / Gib, m.ullTotalPhys / Gib) : (null, null);
    }

    private (double? Send, double? Recv) Net()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus == OperationalStatus.Up && IsPhysical(n.NetworkInterfaceType, n.Description))
                {
                    var s = n.GetIPStatistics();
                    (rx, tx) = (rx + s.BytesReceived, tx + s.BytesSent);
                }
            }
        }
        catch (NetworkInformationException)
        {
            _net = null;
            return (null, null);
        }

        var now = Stopwatch.GetTimestamp();
        var last = _net;
        _net = (rx, tx, now);
        var sec = last is { } l ? Stopwatch.GetElapsedTime(l.At, now).TotalSeconds : 0;
        if (last is not { } p || sec <= 0 || rx < p.Rx || tx < p.Tx)
        {
            return (null, null); // 初回か、インターフェースが減った
        }

        return ((tx - p.Tx) / sec, (rx - p.Rx) / sec);
    }

    // 毎回カテゴリをまとめて読み、インスタンスごとに前回の標本との差で計算する(プロセスの出入りでインスタンスが変わるため)
    private double? Gpu()
    {
        try
        {
            _hasGpu ??= PerformanceCounterCategory.Exists("GPU Engine");
        }
        catch (InvalidOperationException)
        {
            _hasGpu = false;
        }

        if (_hasGpu == false)
        {
            return null;
        }

        InstanceDataCollection? data;
        try
        {
            data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"];
        }
        catch (InvalidOperationException)
        {
            data = null;
        }

        if (data is null)
        {
            _gpu = null;
            return null;
        }

        var now = new Dictionary<string, CounterSample>();
        var sum = 0.0;
        foreach (InstanceData d in data.Values)
        {
            if (!d.InstanceName.Contains("engtype_3D", StringComparison.Ordinal))
            {
                continue;
            }

            now[d.InstanceName] = d.Sample;
            if (_gpu is not null && _gpu.TryGetValue(d.InstanceName, out var old))
            {
                sum += CounterSample.Calculate(old, d.Sample);
            }
        }

        var first = _gpu is null;
        _gpu = now;
        return first ? null : Math.Clamp(sum, 0, 100);
    }

    private static (double? Percent, bool? Plugged) Battery()
    {
        if (!GetSystemPowerStatus(out var p) || (p.BatteryFlag & 128) != 0 || p.BatteryFlag == 255)
        {
            return (null, null); // 電池が無い・状態が不明
        }

        double? percent = p.BatteryLifePercent <= 100 ? p.BatteryLifePercent : null;
        bool? plugged = p.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        return (percent, plugged);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low, High;

        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
