// 既定の再生デバイスを切り替える(2026-12-05、音量プリセット。依頼者が「切り替えもする」を選んだ)。
// Windows は公開の API を持たないので、Windows 7 から変わっていない非公開の IPolicyConfig(CPolicyConfigClient)を使う。
// Windows の更新で無くなったら CoCreate か呼び出しが失敗するので、偽を返すだけにする(プリセットは write_failed で断られ、何も変えない)。
using System.Runtime.InteropServices;
using DeskSlate.Core;

namespace DeskSlate.Platform;

internal static class PolicyConfig
{
    /// <summary>コンソール・マルチメディア・通信の 3 つの役割の既定を、全部このデバイスにする。1 つでも失敗したら偽。</summary>
    public static bool SetDefault(string deviceId) => Set(new(deviceId, deviceId, deviceId)) is [true, true, true];

    /// <summary>役割ごとの既定を戻す(「元に戻す」)。マルチメディアを戻せたら真(ほかの 2 つは、機器が抜けていれば戻らない)。</summary>
    public static bool SetRoles(AudioRoles roles) => Set(roles) is [_, true, _];

    /// <summary>役割ごとの成否。口が無ければ空。</summary>
    private static bool[] Set(AudioRoles roles)
    {
        object? client = null;
        try
        {
            client = new PolicyConfigClient();
            var config = (IPolicyConfig)client;
            string[] ids = [roles.Console, roles.Multimedia, roles.Communications]; // eConsole・eMultimedia・eCommunications の順
            return [.. ids.Select((id, role) => config.SetDefaultEndpoint(id, role) >= 0)];
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return [];
        }
        finally
        {
            if (client is not null)
            {
                Marshal.ReleaseComObject(client);
            }
        }
    }

    /// <summary>CPolicyConfigClient を作れるか(テスト用。既定は変えない)。</summary>
    public static bool Available()
    {
        try
        {
            var client = new PolicyConfigClient();
            var ok = client is IPolicyConfig;
            Marshal.ReleaseComObject(client);
            return ok;
        }
        catch (COMException)
        {
            return false;
        }
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    /// <summary>並びは vtable の順。使わない物は場所を取るためだけに置く(引数は見ない)。</summary>
    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility();
    }
}
