// アプリを閉じる口(WindowFocus.Close)を、見えないデスクトップに出した winver.exe(Windows のバージョン情報)だけで確かめる。
// 窓の一覧は呼んだスレッドのデスクトップの分だけなので、使っている人の窓は見えないし、閉じようもない。画面には何も出ない。
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DeskSlate.Platform;

namespace DeskSlate.Platform.Tests;

public class WindowCloseTests
{
    [Fact]
    public Task 同じ_exe_の窓をすべて閉じ_ほかのアプリには触らず_窓が無ければ_null() =>
        Task.Factory.StartNew(OnHiddenDesktop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default); // 専用のスレッド(デスクトップはスレッドごと)

    private static void OnHiddenDesktop()
    {
        var name = "deskslate-close-" + Environment.ProcessId;
        var desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, desktop);
        List<Process> apps = [];
        try
        {
            Assert.True(SetThreadDesktop(desktop));
            apps.AddRange([Start(name), Start(name)]);
            Until(() => RunningApps.AllAppWindows().Count(w => w.App.Exe == "winver.exe") == 2, "winver の窓が 2 つ出ない");
            Assert.Single(RunningApps.WindowApps()); // 選ぶ一覧では、同じ exe は 1 つ

            var focus = new WindowFocus();
            Assert.Null(focus.Close("notepad.exe"));
            Thread.Sleep(200);
            Assert.All(apps, p => Assert.False(p.HasExited));

            Assert.True(focus.Close("WINVER.exe"));
            Assert.All(apps, p => Assert.True(p.WaitForExit(5000)));
            Assert.Null(focus.Close("winver.exe"));
        }
        finally
        {
            foreach (var p in apps)
            {
                if (!p.HasExited)
                {
                    p.Kill();
                }

                p.Dispose();
            }

            CloseDesktop(desktop); // このスレッドが使っている間は残り、スレッドの終わりで消える
        }
    }

    private static Process Start(string desktop)
    {
        var info = new STARTUPINFOW { cb = Marshal.SizeOf<STARTUPINFOW>(), lpDesktop = desktop };
        if (!CreateProcessW(Path.Combine(Environment.SystemDirectory, "winver.exe"), null, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref info, out var made))
        {
            throw new Win32Exception();
        }

        var process = Process.GetProcessById(made.dwProcessId); // 握っているハンドルを閉じる前に開く(番号の使い回しを避ける)
        _ = process.Handle;
        CloseHandle(made.hThread);
        CloseHandle(made.hProcess);
        return process;
    }

    private static void Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 200; i++)
        {
            if (done())
            {
                return;
            }

            Thread.Sleep(50);
        }

        Assert.Fail(what);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string? app, string? line, IntPtr processSecurity, IntPtr threadSecurity, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags,
        IntPtr environment, string? directory, ref STARTUPINFOW info, out PROCESS_INFORMATION made);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
