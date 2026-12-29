// 音量プリセット(2026-12-05)の本物の口を、読むだけで確かめる。既定の再生デバイスは切り替えない(依頼者の音が変わるため)。
// デバイスの名前は依頼者の機材なので、出さない。
using DeskSlate.Core;

namespace DeskSlate.Platform.Tests;

public class AudioOutputsTests
{
    [Fact]
    public void 刺さっている再生デバイスの一覧に今の既定が入っている()
    {
        var audio = new CoreAudioDevice();
        var snap = audio.Read();
        var outputs = audio.Outputs();
        if (!snap.HasDevice)
        {
            Assert.Empty(outputs); // 再生デバイスの無い機械
            return;
        }

        Assert.Contains(outputs, o => o.Id == snap.DeviceId);
        Assert.All(outputs, o => Assert.False(string.IsNullOrEmpty(o.Id)));
        Assert.Equal(outputs.Single(o => o.Id == snap.DeviceId).Name, snap.DeviceName);
    }

    [Fact]
    public void 既定を切り替える口が作れる_呼ばない()
    {
        Assert.True(PolicyConfig.Available());
    }

    [Fact]
    public void 役割ごとの既定は_今使えるデバイスの中にある()
    {
        var audio = new CoreAudioDevice();
        if (audio.Roles() is not { } roles)
        {
            Assert.False(audio.Read().HasDevice);
            return;
        }

        var ids = audio.Outputs().Select(o => o.Id).ToHashSet();
        Assert.Equal(audio.Read().DeviceId, roles.Multimedia);
        Assert.All([roles.Console, roles.Multimedia, roles.Communications], id => Assert.Contains(id, ids));
    }

    [Fact]
    public void 音の高さは読むだけ_全体と今のセッションの値が_0_から_1_で出て_閉じられる()
    {
        var audio = new CoreAudioDevice();
        var snap = audio.Read();
        using var meter = audio.OpenMeter();
        if (!snap.HasDevice)
        {
            Assert.Null(meter);
            return;
        }

        for (var i = 0; i < 3; i++)
        {
            var peaks = meter!.Read()!;
            Assert.True(peaks.ContainsKey(""));
            Assert.All(peaks.Values, p => Assert.InRange(p, 0f, 1.01f));
            Assert.Contains(snap.Sessions, s => peaks.ContainsKey(s.Id)); // 名前の付け方が Read と同じ(音の高さを行に結べる)
        }
    }

    [Fact]
    public void セッションの_exe_の場所と名前は同じ物を指す()
    {
        Assert.All(new CoreAudioDevice().Read().Sessions, s => Assert.Equal(s.Exe, s.ExePath is null ? null : Path.GetFileName(s.ExePath).ToLowerInvariant()));
    }

    /// <summary>Windows が音量を覚える単位が取れる(つまみが、下げた音量を本人へ返すのに使う)。同じ単位の物は、番号だけが違う。</summary>
    [Fact]
    public void 音量を覚える単位は_システムの音のほかの全部のセッションで取れる()
    {
        Assert.All(new CoreAudioDevice().Read().Sessions, s => Assert.Equal(s.IsSystem, s.Unit is null));
        Assert.All(new CoreAudioDevice().Read().Sessions.Where(s => s.Unit is not null), s => Assert.StartsWith(s.Unit!, s.Id, StringComparison.Ordinal));
    }

    // SetDefault の本物は、無い ID でもテストでは呼ばない(非公開の口なので、どう振る舞うかを依頼者の機械で試さない)
}
