// Phase 3〜5 のテストの道具: 偽の音の口(呼ばれた値を覚える)と偽のクリップボード(書かずに覚える)。
// 本物の音量とクリップボードには触らない。
namespace DeskSlate.Core.Tests;

internal sealed class FakeAudio : IAudioDevice
{
    public AudioSnapshot Snapshot { get; set; } = AudioSnapshot.None;
    public List<(string Id, float? Volume, bool? Muted)> SessionSets { get; } = [];
    public List<(float? Volume, bool? Muted)> MasterSets { get; } = [];
    public int Reads { get; private set; }

    /// <summary>読むたびに呼ぶ(返ってこない音のデバイスのまね)。</summary>
    public Action? OnRead { get; set; }

    public AudioSnapshot Read()
    {
        Reads++;
        OnRead?.Invoke();
        return Snapshot;
    }

    public void SetMaster(float? volume, bool? muted) => MasterSets.Add((volume, muted));

    public void SetSession(string id, float? volume, bool? muted) => SessionSets.Add((id, volume, muted));

    /// <summary>つながっている再生デバイス。SetDefault は、この中の物なら既定をそれにする。</summary>
    public List<AudioOutput> Devices { get; } = [];

    public IReadOnlyList<AudioOutput> Outputs() => [.. Devices];

    public bool SetDefault(string deviceId)
    {
        if (Devices.Find(d => d.Id == deviceId) is not { } to)
        {
            return false;
        }

        Snapshot = Snapshot with { HasDevice = true, DeviceId = to.Id, DeviceName = to.Name };
        return true;
    }

    public static AudioSessionInfo S(string id, string? exe, float volume = 1f, bool muted = false, bool active = false, bool system = false) =>
        new(id, exe, system, volume, muted, active);

    public static AudioSnapshot Of(params AudioSessionInfo[] sessions) => new(true, "dev-1", 0.88f, false, sessions);
}

internal sealed class FakeClipboard : IClipboard
{
    public List<string> Texts { get; } = [];
    public List<byte[]> Images { get; } = [];
    public bool Result { get; set; } = true;

    public bool SetText(string text)
    {
        Texts.Add(text);
        return Result;
    }

    public bool SetImage(byte[] jpeg)
    {
        Images.Add(jpeg);
        return Result;
    }

    /// <summary>GetText が返す文(null は「読めない」)。</summary>
    public string? Text { get; set; } = "";

    public int Reads { get; private set; }

    public string? GetText()
    {
        Reads++;
        return Text;
    }
}
