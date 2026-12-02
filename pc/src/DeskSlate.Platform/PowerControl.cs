// 電源の動作の本物(IPowerControl): ロックは LockWorkStation、スリープは SetSuspendState(休止状態にしない・強制しない・起こす事象を切らない)。
// シャットダウン・再起動・ログオフは作らない。allowPowerActions の確認は InputGate(Core)がする。
namespace DeskSlate.Platform;

public sealed class PowerControl : DeskSlate.Core.IPowerControl
{
    public bool Lock() => Native.LockWorkStation();

    public bool Sleep() => Native.SetSuspendState(false, false, false);
}
