// 既定の再生デバイスの音量の本物(FR-13・FR-14・D-13): NAudio.Wasapi 3.3.0 の Core Audio で読み書きする。見本は Probe の AudioProbe.cs。
// 呼ぶたびに既定のデバイス(Render・Multimedia)を引き直し、COM の物は持ち続けない(Read と Set が別のスレッドから来てもよいように)。
// 音の高さだけは別(毎秒 12 回読むので開いたまま持つ。CoreAudioMeter.cs)。
// 読めないセッション(管理者のアプリなど)は 1 個ずつ飛ばし、デバイスごと読めなければ空(AudioSnapshot.None)で返す。
using System.IO;
using System.Runtime.InteropServices;
using DeskSlate.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DeskSlate.Platform;

public sealed class CoreAudioDevice : IAudioDevice
{
    public AudioSnapshot Read() => Use(device =>
    {
        var endpoint = device.AudioEndpointVolume;
        using var sessions = device.AudioSessionManager.Sessions;
        var list = new List<AudioSessionInfo>(sessions.Count);
        for (var i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            if (ReadSession(session) is { } info)
            {
                list.Add(info);
            }
        }

        return new AudioSnapshot(true, device.ID, endpoint.MasterVolumeLevelScalar, endpoint.Mute, list, NameOf(device));
    }, AudioSnapshot.None);

    /// <summary>刺さっている(Active の)再生デバイスの一覧(2026-12-05、プリセット)。読めなければ空。</summary>
    public IReadOnlyList<AudioOutput> Outputs()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var list = new List<AudioOutput>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    list.Add(new AudioOutput(device.ID, NameOf(device)));
                }
            }

            return list;
        }
        catch (Exception e) when (IsCoreAudioFailure(e))
        {
            return [];
        }
    }

    /// <summary>既定の再生デバイスを切り替える(非公開の IPolicyConfig。PolicyConfig.cs)。</summary>
    public bool SetDefault(string deviceId) => PolicyConfig.SetDefault(deviceId);

    /// <summary>役割ごとの既定(2026-12-22)。1 つでも引けなければ null。</summary>
    public AudioRoles? Roles()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? Of(Role role)
            {
                if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device) || device is null)
                {
                    return null;
                }

                using (device)
                {
                    return device.ID;
                }
            }

            return Of(Role.Console) is { } console && Of(Role.Multimedia) is { } media && Of(Role.Communications) is { } calls ? new(console, media, calls) : null;
        }
        catch (Exception e) when (IsCoreAudioFailure(e))
        {
            return null;
        }
    }

    public bool SetRoles(AudioRoles roles) => PolicyConfig.SetRoles(roles);

    public IAudioMeter? OpenMeter() => CoreAudioMeter.Open();

    // 名前は読めない事がある(ドライバーによる)。読めなければ ""
    private static string NameOf(MMDevice device)
    {
        try
        {
            return device.FriendlyName ?? "";
        }
        catch (Exception e) when (IsCoreAudioFailure(e))
        {
            return "";
        }
    }

    public void SetMaster(float? volume, bool? muted) => Use(device =>
    {
        var endpoint = device.AudioEndpointVolume;
        if (volume is { } v)
        {
            endpoint.MasterVolumeLevelScalar = Math.Clamp(v, 0f, 1f);
        }

        if (muted is { } m)
        {
            endpoint.Mute = m;
        }

        return true;
    }, false);

    public void SetSession(string id, float? volume, bool? muted) => Use(device =>
    {
        using var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            try
            {
                if (session.GetSessionInstanceIdentifier != id)
                {
                    continue;
                }

                var simple = session.SimpleAudioVolume;
                if (volume is { } v)
                {
                    simple.Volume = Math.Clamp(v, 0f, 1f);
                }

                if (muted is { } m)
                {
                    simple.Mute = m;
                }

                return true;
            }
            catch (Exception e) when (IsCoreAudioFailure(e))
            {
                // このセッションだけ触れない(管理者のアプリ・消えた途中など)。次を見る
            }
        }

        return false; // 消えたセッションの Id(§10)
    }, false);

    /// <summary>
    /// 仮決め: 期限切れ(Expired)のセッションは出さない。exe 名が取れないセッションは Exe = null で出す(まとめ方は MixerService が決める)。
    /// システム音は pid 0 なので exe 名を引かない。
    /// </summary>
    private static AudioSessionInfo? ReadSession(AudioSessionControl session)
    {
        try
        {
            var state = session.State;
            if (state == AudioSessionState.AudioSessionStateExpired || session.GetSessionInstanceIdentifier is not { Length: > 0 } id)
            {
                return null;
            }

            var system = session.IsSystemSoundsSession;
            var path = system ? null : Native.ExePathOf(session.GetProcessID);
            var simple = session.SimpleAudioVolume;
            return new AudioSessionInfo(id, path is null ? null : Path.GetFileName(path).ToLowerInvariant(), system, simple.Volume, simple.Mute, state == AudioSessionState.AudioSessionStateActive, path,
                system || session.GetSessionIdentifier is not { Length: > 0 } unit ? null : unit);
        }
        catch (Exception e) when (IsCoreAudioFailure(e))
        {
            return null;
        }
    }

    private static T Use<T>(Func<MMDevice, T> work, T fallback)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device) || device is null)
            {
                return fallback;
            }

            using (device)
            {
                return work(device);
            }
        }
        catch (Exception e) when (IsCoreAudioFailure(e))
        {
            return fallback;
        }
    }

    /// <summary>
    /// NAudio.Wasapi 3.3.0 の XML に書かれた失敗の型だけを受ける: CoreAudioException(COMException の子。デバイスが消えた等)、
    /// SimpleAudioVolume を持たないセッションの NotSupportedException、セッションを数えられないデバイスの InvalidOperationException。
    /// </summary>
    internal static bool IsCoreAudioFailure(Exception e) => e is COMException or NotSupportedException or InvalidOperationException;
}
