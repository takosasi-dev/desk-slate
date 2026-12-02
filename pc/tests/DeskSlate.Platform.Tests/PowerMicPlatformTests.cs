// 電源とマイクの本物(PowerControl・Microphone)を、OS に何もさせずに確かめる: Win32 の宣言の形と入り口の有無、マイクの消音を読むだけ。
// Lock・Sleep・SetMuted は呼ばない(依頼者の PC が止まる・マイクが切れる)。
using System.Reflection;
using System.Runtime.InteropServices;
using DeskSlate.Platform;
using Xunit.Abstractions;

namespace DeskSlate.Platform.Tests;

public class PowerMicPlatformTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("user32.dll", "LockWorkStation")]
    [InlineData("powrprof.dll", "SetSuspendState")]
    public void 電源の関数は_DLL_に入り口がある_呼ばない(string dll, string name)
    {
        Assert.True(NativeLibrary.TryLoad(dll, out var module));
        Assert.True(NativeLibrary.TryGetExport(module, name, out _));
    }

    [Fact]
    public void SetSuspendState_は_BOOLEAN_を_1_バイトで渡して受ける()
    {
        var method = typeof(Native).GetMethod(nameof(Native.SetSuspendState), BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(UnmanagedType.U1, method.ReturnParameter.GetCustomAttribute<MarshalAsAttribute>()!.Value);
        var parameters = method.GetParameters();
        Assert.Equal(3, parameters.Length);
        Assert.All(parameters, p => Assert.Equal(UnmanagedType.U1, p.GetCustomAttribute<MarshalAsAttribute>()!.Value));
    }

    [Fact]
    public void マイクの消音は読むだけ_例外を出さず_デバイスが無ければ_null()
    {
        // 読めない時は例外でなく null(Use の受ける型)。値は人が見るために出すだけ
        var muted = new Microphone().Muted;
        output.WriteLine($"mic muted={muted?.ToString() ?? "none"}");
    }
}
