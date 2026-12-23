// ロックの知らせの届き方と、ロックの画面が消えた後に管理者でない側から画面を点けられるかの実測(追補3 §8.2)。
// PC にする事は LockWorkStation と、画面を点ける候補の 3 つだけ。ロックは解かない。確かめに「y」と答えるまで、受け口を開くだけで何も変えない。
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace DeskSlate.Probe;

internal sealed class LockProbe
{
    private const uint WmPowerBroadcast = 0x0218, WmSessionChange = 0x02B1, WmSysCommand = 0x0112;
    private const int SessionLock = 7, SessionUnlock = 8, PowerSettingChange = 0x8013;
    private const uint DisplayRequired = 0x2, MouseMove = 0x0001;
    private static readonly Guid DisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47"); // GUID_CONSOLE_DISPLAY_STATE

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<string> _lines = [];
    private readonly WndProc _proc; // 窓が生きている間、片付けられないように持つ
    private int _display = -1;
    private bool _locked, _unlocked;

    private LockProbe() => _proc = OnMessage;

    internal static int Run() => new LockProbe().Go();

    private int Go()
    {
        var name = "DeskSlateLockProbe";
        var cls = new WNDCLASS { Proc = Marshal.GetFunctionPointerForDelegate(_proc), Name = name };
        // 見えない窓(出さない)。知らせは窓へ直に送られてくる
        var window = RegisterClassW(ref cls) == 0 ? IntPtr.Zero : CreateWindowExW(0, name, name, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero)
        {
            Say("知らせの窓を作れません: " + Error());
            return 1;
        }

        var guid = DisplayState;
        var power = RegisterPowerSettingNotification(window, ref guid, 0);
        Say("画面の点き消えの知らせ: " + (power != IntPtr.Zero ? "受けられる" : Error()));
        Say("ロックの知らせ: " + (WTSRegisterSessionNotification(window, 0) ? "受けられる" : Error()));
        try
        {
            Until(() => _display >= 0, 2);
            Console.WriteLine();
            Console.Write("この後、画面をロックし、画面が消えるのを待って(ふつう 1 分)、点ける方法を 3 つ順に試します。5 分ほどかかります。その間、マウスとキーボードには触らないでください。始めますか [y/N]: ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("lock: 何もせずに終わりました");
                return 0;
            }

            Until(() => false, 2); // 手を離すまで
            Measure(window);
        }
        finally
        {
            WTSUnRegisterSessionNotification(window);
            UnregisterPowerSettingNotification(power);
            DestroyWindow(window);
        }

        Console.WriteLine();
        Console.WriteLine("---- ここから下を §8.2 に貼ってください ----");
        _lines.ForEach(Console.WriteLine);
        return 0;
    }

    private void Measure(IntPtr window)
    {
        var from = _clock.ElapsedMilliseconds;
        var asked = LockWorkStation();
        Say($"LockWorkStation: {(asked ? "始めた" : Error())}");
        if (!asked || !Until(() => _locked, 10))
        {
            Say("ロックの知らせが 10 秒たっても届かない。ここで終わる");
            return;
        }

        Say($"ロックの知らせまで {_clock.ElapsedMilliseconds - from} ms");
        foreach (var (what, act) in new (string, Func<string>)[]
        {
            ("SetThreadExecutionState(ES_DISPLAY_REQUIRED)", () => $"戻り値 0x{SetThreadExecutionState(DisplayRequired):X}"),
            ("SendInput でマウスを 0 だけ動かす", MoveNothing),
            ("SC_MONITORPOWER -1", () => $"戻り値 {SendMessageW(window, WmSysCommand, 0xF170, -1)}"),
        })
        {
            if (!Until(() => _display == 0 || _unlocked, 240) || _unlocked)
            {
                Say(_unlocked ? "途中でロックが解かれたので、ここで終わる" : "4 分待っても画面が消えない(電源の設定で、消さない事になっている)。ここで終わる");
                return;
            }

            Until(() => _unlocked, 5); // 消えてすぐは、まだ切り替わりの途中のことがある
            from = _clock.ElapsedMilliseconds;
            var returned = act();
            var lit = Until(() => _display == 1, 6);
            Say($"{what}: {(lit ? $"点いた({_clock.ElapsedMilliseconds - from} ms)" : "点かない")}。{returned}");
        }

        Console.WriteLine("終わりました。ロックを解いてください(解いた知らせも記録します)");
        Say(Until(() => _unlocked, 1200) ? "解いた知らせも届いた" : "20 分待っても、解いた知らせが届かない");
    }

    private static string MoveNothing()
    {
        var input = new Native.INPUT { type = 0, U = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = MouseMove } } };
        var sent = Native.SendInput(1, [input], Marshal.SizeOf<Native.INPUT>());
        return $"送れた数 {sent}{(sent == 0 ? " " + Error() : "")}";
    }

    /// <summary>知らせを受けながら <paramref name="done"/> を待つ。</summary>
    private bool Until(Func<bool> done, int seconds)
    {
        var end = _clock.ElapsedMilliseconds + (seconds * 1000L);
        while (!done())
        {
            while (Native.PeekMessageW(out var m, IntPtr.Zero, 0, 0, 1))
            {
                Native.DispatchMessageW(ref m);
            }

            if (_clock.ElapsedMilliseconds >= end)
            {
                return done();
            }

            Thread.Sleep(20);
        }

        return true;
    }

    private IntPtr OnMessage(IntPtr window, uint message, IntPtr w, IntPtr l)
    {
        if (message == WmSessionChange && w.ToInt64() is SessionLock or SessionUnlock)
        {
            _locked = w.ToInt64() == SessionLock;
            _unlocked = !_locked;
            Say(_locked ? "知らせ: ロックした" : "知らせ: ロックを解いた");
        }
        else if (message == WmPowerBroadcast && w.ToInt64() == PowerSettingChange && Marshal.PtrToStructure<POWERBROADCAST_SETTING>(l) is var s && s.Setting == DisplayState)
        {
            _display = s.Data;
            Say("知らせ: 画面は" + _display switch { 0 => "消えている", 1 => "点いている", 2 => "暗い", _ => "?" + _display.ToString(CultureInfo.InvariantCulture) });
        }

        return DefWindowProcW(window, message, w, l);
    }

    private void Say(string line)
    {
        line = $"{_clock.ElapsedMilliseconds / 1000.0,7:0.0} 秒  {line}";
        _lines.Add(line);
        Console.WriteLine(line);
    }

    private static string Error() => $"0x{Marshal.GetLastPInvokeError():X8} {Marshal.GetLastPInvokeErrorMessage()}";

    // ---- 宣言(Microsoft Learn の winuser / wtsapi32 / winbase のページのとおり) ----

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint Style;
        public IntPtr Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Menu;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid Setting;
        public uint Length;
        public int Data;
    }

#pragma warning disable SYSLIB1054 // 構造体に文字列があるので、生成の方は使わない
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW(ref WNDCLASS cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr window);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
#pragma warning restore SYSLIB1054
}
