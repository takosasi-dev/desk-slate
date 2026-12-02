// 前面のアプリの見張り(D-17・FR-11): SetWinEventHook(EVENT_SYSTEM_FOREGROUND・WINEVENT_OUTOFCONTEXT)の知らせで、exe 名(小文字)が変わったら Changed を出す。
// メッセージ ループのあるスレッド(App の UI スレッド)で作り、同じスレッドで Dispose する(UnhookWinEvent の決まり)。
// Current は読むたびに今の前面を引き直す(入力を送らないアプリの判定が、UI スレッドの遅れで古い値を見ないように)。取れなければ null。
using DeskSlate.Core;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform;

public sealed class ForegroundWatcher : IForegroundWatcher, IDisposable
{
    private readonly WinEventProc _proc; // GC に回収されないようにフィールドで持つ
    private IntPtr _hook;
    private string? _last;

    public ForegroundWatcher()
    {
        _last = Current;
        _proc = OnForeground;
        _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _proc, 0, 0, WinEventOutOfContext);
    }

    public string? Current => ExeNameOfWindow(GetForegroundWindow());

    /// <summary>前面の exe 名が前と違うときだけ出す(同じアプリの窓の間の切り替えでは出さない)。UI スレッドで呼ばれる。</summary>
    public event Action<string?>? Changed;

    private void OnForeground(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        var exe = ExeNameOfWindow(hwnd);
        if (exe == _last)
        {
            return;
        }

        _last = exe;
        Changed?.Invoke(exe);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
