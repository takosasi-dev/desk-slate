// 今動いているアプリの exe 名の一覧(FR-3: 入力を送らないアプリに「今動いているアプリから足す」)と、窓を持つアプリの一覧(FR-11: ページの切り替えの決まりで選ぶ。
// 2026-11-29 から「アプリから作る」ボタンにも使うので exe の場所も持つ)。
// 前面の判定(ForegroundWatcher)と同じ引き方で名前を取るので、選んだ名前がそのまま前面の名前と一致する。取れないプロセスは出さない。
using System.Diagnostics;
using System.IO;

namespace DeskSlate.Platform;

/// <summary>窓を持つアプリの 1 つ: exe 名(小文字)と、その窓の題と、exe の場所(取れなければ null)。</summary>
public sealed record WindowApp(string Exe, string Title, string? Path = null);

public static class RunningApps
{
    /// <summary>exe 名(小文字、重なりなし、名前順)。</summary>
    public static IReadOnlyList<string> ExeNames()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (Native.ExeNameOf((uint)p.Id) is { } exe)
                {
                    names.Add(exe);
                }
            }
        }

        return [.. names];
    }

    /// <summary>
    /// 窓を持つアプリ(ゲームやソフト)。前面になりうる窓だけ: 見えていて、題があり、持ち主の窓が無く、道具の窓でなく、隠されて(cloaked)いない物。
    /// 並びは窓の重なりの順(手前から)で、同じ exe は手前の 1 つだけ。自分は出さない。窓を閉じてトレイにいるアプリは出ない。
    /// ストアのアプリは、前面の判定と同じく applicationframehost.exe になる(どのストアのアプリでも同じ名前)。
    /// </summary>
    public static IReadOnlyList<WindowApp> WindowApps() => [.. AppWindows().Select(w => w.App)];

    /// <summary>WindowApps と同じ窓と、その窓のハンドル(WindowFocus が前へ出す)。</summary>
    internal static IReadOnlyList<(IntPtr Hwnd, WindowApp App)> AppWindows() => [.. AllAppWindows().DistinctBy(w => w.App.Exe)];

    /// <summary>同じ exe の 2 つ目からの窓も入れた物(手前から。WindowFocus が閉じる)。</summary>
    internal static IReadOnlyList<(IntPtr Hwnd, WindowApp App)> AllAppWindows()
    {
        var apps = new List<(IntPtr, WindowApp)>();
        var buffer = new char[256];
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd) || Native.GetWindow(hwnd, Native.GwOwner) != IntPtr.Zero
                || ((long)Native.GetWindowLongPtrW(hwnd, Native.GwlExStyle) & Native.WsExToolWindow) != 0
                || (Native.DwmGetWindowAttribute(hwnd, Native.DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                return true;
            }

            var length = Native.GetWindowTextW(hwnd, buffer, buffer.Length);
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (length > 0 && pid != (uint)Environment.ProcessId && Native.ExePathOf(pid) is { } path)
            {
                apps.Add((hwnd, new WindowApp(System.IO.Path.GetFileName(path).ToLowerInvariant(), new string(buffer, 0, length), path)));
            }

            return true;
        }, IntPtr.Zero);
        return apps;
    }
}
