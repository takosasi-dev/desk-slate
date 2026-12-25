// 開く・app の FocusIfRunning(目玉の 4 機能 §3): 同じ exe の窓を前へ出す本物。キーとマウスは送らない(Alt を押して前面の許しを取る手は使わない)。
// 窓は RunningApps.WindowApps と同じ物(手前の 1 つ)。最小化していれば戻し、前面のスレッドに入力をつないで SetForegroundWindow。
// それでも前に出せなければ(Windows の前面の制限)、タスクバーのボタンを光らせて真を返す(2 重に起動しない方を取る。契約)。窓が無ければ偽。
// アプリを閉じる動作(2026-12-24)もここ: その exe の窓すべてに WM_CLOSE を送るだけ(× を押すのと同じ)。プロセスは止めない。
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class WindowFocus : IWindowFocus
{
    public bool Focus(string exe)
    {
        var hwnd = RunningApps.AppWindows().FirstOrDefault(w => string.Equals(w.App.Exe, exe, StringComparison.OrdinalIgnoreCase)).Hwnd;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (Native.IsIconic(hwnd))
        {
            Native.ShowWindow(hwnd, Native.SwRestore);
        }

        var self = Native.GetCurrentThreadId();
        var front = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
        var attached = front != 0 && front != self && Native.AttachThreadInput(self, front, true);
        try
        {
            Native.SetForegroundWindow(hwnd);
            Native.BringWindowToTop(hwnd);
        }
        finally
        {
            if (attached)
            {
                Native.AttachThreadInput(self, front, false);
            }
        }

        if (Native.GetForegroundWindow() != hwnd)
        {
            var flash = new Native.FLASHWINFO
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.FLASHWINFO>(),
                hwnd = hwnd,
                dwFlags = Native.FlashwTray | Native.FlashwTimerNoFg,
            };
            Native.FlashWindowEx(ref flash);
        }

        return true;
    }

    public bool? Close(string exe)
    {
        var windows = RunningApps.AllAppWindows().Where(w => string.Equals(w.App.Exe, exe, StringComparison.OrdinalIgnoreCase)).ToList();
        // 効かない窓(保存を聞く窓などが上に出ている)には送らない。管理者で動いているアプリは PostMessage が偽を返す
        return windows.Count == 0 ? null : windows.Count(w => Native.IsWindowEnabled(w.Hwnd) && Native.PostMessageW(w.Hwnd, Native.WmClose, IntPtr.Zero, IntPtr.Zero)) > 0;
    }
}
