// マイクの消音の本物(IMicrophone): NAudio.Wasapi 3.3.0 で既定の録音デバイス(Capture・Communications)の AudioEndpointVolume.Mute を読み書きする。
// CoreAudioDevice と同じく、呼ぶたびにデバイスを引き直して COM の物を持ち続けない。デバイスが無い・読めないなら Muted は null、SetMuted は偽。
using System.Runtime.InteropServices;
using DeskSlate.Core;
using NAudio.CoreAudioApi;

namespace DeskSlate.Platform;

public sealed class Microphone : IMicrophone
{
    // 既定(Console)と通話の既定(Communications)が別の機器でも両方を見る。消音と出すのは両方が消音のときだけ(点検 2026-11-26)
    public bool? Muted => Use<bool?>(devices => devices.All(d => d.AudioEndpointVolume.Mute), null);

    public bool SetMuted(bool muted) => Use(devices =>
    {
        foreach (var d in devices)
        {
            d.AudioEndpointVolume.Mute = muted;
        }

        return true;
    }, false);

    private static T Use<T>(Func<List<MMDevice>, T> work, T fallback)
    {
        var devices = new List<MMDevice>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var role in new[] { Role.Console, Role.Communications })
            {
                if (enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, role, out var device) && device is not null)
                {
                    if (devices.Any(d => d.ID == device.ID))
                    {
                        device.Dispose();
                    }
                    else
                    {
                        devices.Add(device);
                    }
                }
            }

            return devices.Count == 0 ? fallback : work(devices);
        }
        catch (Exception e) when (e is COMException or NotSupportedException or InvalidOperationException)
        {
            // CoreAudioDevice.IsCoreAudioFailure と同じ型(デバイスが消えた途中など)
            return fallback;
        }
        finally
        {
            foreach (var d in devices)
            {
                d.Dispose();
            }
        }
    }
}
