// 再生中の曲を読む口(Windows.Media.Control)が、この PC で開けるかだけを見る。曲の題や歌手は依頼者の物なので、読まず、出さない。
using Windows.Media.Control;

namespace DeskSlate.Platform.Tests;

public class MediaSessionTests
{
    [Fact]
    public async Task 再生の情報の口が開ける()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        Assert.NotNull(manager);
        Assert.NotNull(manager.GetSessions());
    }
}
