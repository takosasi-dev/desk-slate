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

    // SetDefault の本物は、無い ID でもテストでは呼ばない(非公開の口なので、どう振る舞うかを依頼者の機械で試さない)
}
