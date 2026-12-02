// Platform の OS に触らない部分を確かめる: ホットキーの文字の読み、Run キーの書き方(偽物)、多重起動の防止(使い捨ての名前)、トレイの 4 つの絵。
// ホットキーは本当に登録しない。レジストリにも書かない。
using System.Drawing;
using DeskSlate.Platform;

namespace DeskSlate.Platform.Tests;

public class PlatformTests
{
    [Theory]
    [InlineData("Ctrl+Alt+P", 0x3u, 0x50u)]
    [InlineData("ctrl + shift + F9", 0x6u, 0x78u)]
    [InlineData("Win+Alt+0", 0x9u, 0x30u)]
    public void ホットキーの文字を読む(string text, uint mods, uint vk) => Assert.Equal((mods, vk), HotKey.Parse(text));

    [Theory]
    [InlineData("P")]
    [InlineData("Ctrl+")]
    [InlineData("Foo+P")]
    [InlineData("Ctrl+NoSuchKey")]
    [InlineData("")]
    public void 読めないホットキーは_null(string text) => Assert.Null(HotKey.Parse(text));

    [Fact]
    public void FR34_真なら_Run_に_1_回だけ書き_偽なら消す()
    {
        var key = new FakeRunKey();
        StartupRegistration.Apply(key, true, @"C:\x\DeskSlate.App.exe");
        StartupRegistration.Apply(key, true, @"C:\x\DeskSlate.App.exe");
        Assert.Equal("\"C:\\x\\DeskSlate.App.exe\" --tray", key.Value);
        Assert.Equal(1, key.Sets);
        StartupRegistration.Apply(key, false, @"C:\x\DeskSlate.App.exe");
        Assert.Null(key.Value);
    }

    [Fact]
    public void FR29_2_つ目は持ち主になれず_1_つ目に合図が届く()
    {
        var name = @"Local\DeskSlate-test-" + Guid.NewGuid().ToString("N");
        using var signaled = new ManualResetEventSlim();
        var first = SingleInstance.TryAcquire(name, signaled.Set);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(name, () => { }));
        Assert.True(signaled.Wait(TimeSpan.FromSeconds(5)));
        first.Dispose();
        using var third = SingleInstance.TryAcquire(name, () => { });
        Assert.NotNull(third);
        Assert.StartsWith(@"Local\DeskSlate-", SingleInstance.DefaultName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void FR29_トレイの_4_つの状態は形と色で分かれる(int size)
    {
        var icons = Enum.GetValues<TrayState>().ToDictionary(s => s, s =>
        {
            using var icon = TrayIcons.Draw(s, size);
            return icon.ToBitmap();
        });
        try
        {
            Color At(TrayState s, PointF p) => icons[s].GetPixel((int)(p.X * size / 16), (int)(p.Y * size / 16));

            // 接続中だけ中にボタン、操作を止めているだけ中に四角、問題ありだけ右下に三角
            Assert.True(At(TrayState.Connected, TrayIcons.ButtonMark).A > 200);
            Assert.All(new[] { TrayState.Waiting, TrayState.Stopped, TrayState.Problem }, s => Assert.Equal(0, At(s, TrayIcons.ButtonMark).A));
            Assert.True(At(TrayState.Stopped, TrayIcons.StopMark).A > 200);
            Assert.All(new[] { TrayState.Waiting, TrayState.Connected, TrayState.Problem }, s => Assert.Equal(0, At(s, TrayIcons.StopMark).A));
            var corner = new PointF(11, 15.5f);
            Assert.True(At(TrayState.Problem, corner).A > 200);
            Assert.All(new[] { TrayState.Waiting, TrayState.Connected, TrayState.Stopped }, s => Assert.Equal(0, At(s, corner).A));

            // 輪郭(板の左の縦の線)の色が 4 つとも違う
            var edge = new PointF(1.2f, 8);
            Assert.Equal(4, icons.Keys.Select(s => At(s, edge)).Where(c => c.A > 100).Select(c => c.ToArgb()).Distinct().Count());
        }
        finally
        {
            foreach (var b in icons.Values)
            {
                b.Dispose();
            }
        }
    }

    private sealed class FakeRunKey : IRunKey
    {
        public string? Value { get; private set; }

        public int Sets { get; private set; }

        public string? Get() => Value;

        public void Set(string command)
        {
            Value = command;
            Sets++;
        }

        public void Delete() => Value = null;
    }
}
