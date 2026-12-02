// SensorHost のタスクを登録してよい置き場所かの判定(TaskInstaller.UnsafeReason)。ACL を読むだけで、タスクは登録しない(管理者を使わない)。
// 利用者に書ける場所の exe を管理者のタスクが起動すると、差し替えた物が管理者で動くため(2026-11-26 の点検)。
using DeskSlate.SensorHost;

namespace DeskSlate.Platform.Tests;

public sealed class SensorHostPlacementTests
{
    [Fact]
    public void 利用者の一時フォルダの_exe_は登録しない()
    {
        var dir = Directory.CreateTempSubdirectory("deskslate-place-");
        try
        {
            var exe = Path.Combine(dir.FullName, "DeskSlate.SensorHost.exe");
            File.WriteAllBytes(exe, [0x4D, 0x5A]);

            Assert.NotNull(TaskInstaller.UnsafeReason(exe));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void System32_の下の_管理者だけが書けるフォルダは登録してよい()
    {
        // 中の全ファイルと 1 つ上まで見るので、小さいフォルダで確かめる
        Assert.Null(TaskInstaller.UnsafeReason(Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")));
    }
}
