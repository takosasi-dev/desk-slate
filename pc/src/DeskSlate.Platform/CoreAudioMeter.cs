// 音の高さの本物(2026-12-22): 既定の再生デバイスと今あるセッションを開いたまま持ち、IAudioMeterInformation のピークを読む。
// 毎回開き直すと 1 回 5 ms ほどかかるが、開いたままなら 0.3 ms ほど(セッション 20 個ほどで計測)。読むだけで、音は鳴らさず何も変えない。
// デバイスが抜けた時は Read が null を返すので、呼ぶ側(MixerService)が閉じて、次に状態を読み直した時に開き直す。
using System.Runtime.InteropServices;
using DeskSlate.Core;
using NAudio.CoreAudioApi;

namespace DeskSlate.Platform;

internal sealed class CoreAudioMeter : IAudioMeter
{
    private readonly MMDevice _device;
    private readonly List<(string Id, AudioSessionControl Session)> _sessions;

    private CoreAudioMeter(MMDevice device, List<(string Id, AudioSessionControl Session)> sessions)
    {
        _device = device;
        _sessions = sessions;
    }

    public static CoreAudioMeter? Open()
    {
        MMDevice? device = null;
        var held = new List<(string Id, AudioSessionControl Session)>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out device) || device is null)
            {
                return null;
            }

            using var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                try
                {
                    if (session.GetSessionInstanceIdentifier is { Length: > 0 } id)
                    {
                        held.Add((id, session));
                        continue;
                    }
                }
                catch (Exception e) when (CoreAudioDevice.IsCoreAudioFailure(e))
                {
                    // このセッションだけ読めない(CoreAudioDevice.Read と同じ扱い)
                }

                session.Dispose();
            }

            return new CoreAudioMeter(device, held);
        }
        catch (Exception e) when (CoreAudioDevice.IsCoreAudioFailure(e))
        {
            held.ForEach(s => s.Session.Dispose());
            device?.Dispose();
            return null;
        }
    }

    public IReadOnlyDictionary<string, float>? Read()
    {
        try
        {
            var peaks = new Dictionary<string, float>(_sessions.Count + 1, StringComparer.Ordinal) { [""] = _device.AudioMeterInformation.MasterPeakValue };
            foreach (var (id, session) in _sessions)
            {
                try
                {
                    peaks[id] = session.AudioMeterInformation.MasterPeakValue;
                }
                catch (Exception e) when (CoreAudioDevice.IsCoreAudioFailure(e))
                {
                    // 終わったセッション。次に状態を読み直した時に顔ぶれが変わるので、そこで開き直される
                }
            }

            return peaks;
        }
        catch (Exception e) when (CoreAudioDevice.IsCoreAudioFailure(e))
        {
            return null;
        }
    }

    public void Dispose()
    {
        _sessions.ForEach(s => s.Session.Dispose());
        _sessions.Clear();
        _device.Dispose();
    }
}
