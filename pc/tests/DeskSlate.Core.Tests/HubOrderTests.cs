// つないでいる端末への知らせの順番: 絵を送っている間や、PC の画面の描き直しで止まっている間に次の直しが来ても、端末に最後に届くのは今の並びと今の機能。
using System.Threading.Channels;
using static DeskSlate.Core.Tests.PanelSamples;

namespace DeskSlate.Core.Tests;

public sealed class HubOrderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deskslate-order-").FullName;
    private readonly List<(MessageType Type, byte[] Payload)> _sent = [];
    private readonly Channel<Frame> _frames = Channel.CreateUnbounded<Frame>();
    private readonly TaskCompletionSource _sendingArt = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _artDone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DeskHub Hub(Settings settings, PictureStore? pictures = null)
    {
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(_dir, "settings.json"), new FixedClock()), new NoRunners(), new NoRunners(), new FakeKeys(), new FixedClock(), _ => { }, () => "notepad.exe");
        hub.Attach(new DeskServices(Pictures: pictures is null ? null : pictures.Read));
        return hub;
    }

    // 絵の所で止まる線(遅い無線の代わり)
    private async ValueTask Send(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        if (type == MessageType.ButtonArt)
        {
            _sendingArt.TrySetResult();
            await _artDone.Task.WaitAsync(ct);
        }

        lock (_sent)
        {
            _sent.Add((type, payload.ToArray()));
        }
    }

    private List<T> Sent<T>(MessageType type)
    {
        lock (_sent)
        {
            return _sent.Where(s => s.Type == type).Select(s => MessageJson.Deserialize<T>(s.Payload)).ToList();
        }
    }

    private async Task EndAsync(Task run)
    {
        _frames.Writer.Complete();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(false)] // つないでいる間に、画像を付けてすぐ別の直しをした
    [InlineData(true)] // つながった直後(最初の並びの絵を送っている間)に直した
    public async Task 絵を送っている間に直しても_待たせずに_最後に届くのは新しい並び(bool atStart)
    {
        var png = new byte[60];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 96, 0, 0, 0, 96 }.CopyTo(png, 0);
        var pictures = new PictureStore(Path.Combine(_dir, "icons"));
        var icon = pictures.Save(png);
        Panel Labelled(string label, string? with) => Of(Button("a", Keys("F5"), label) with { Icon = with });
        var hub = Hub(new Settings { Panel = Labelled("最初", atStart ? icon : null) }, pictures);
        var run = hub.RunSessionAsync(Send, _frames.Reader, CancellationToken.None);
        var first = atStart ? Task.CompletedTask : hub.UpdateAsync(s => s with { Panel = Labelled("画像を付けた", icon) });
        await _sendingArt.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = hub.UpdateAsync(s => s with { Panel = Labelled("後の直し", icon) });
        await second.WaitAsync(TimeSpan.FromSeconds(5)); // 絵を送り終えるのを待つと、LAN を切る・端末の次の操作までその間止まる
        _artDone.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
        await EndAsync(run);

        Assert.Equal("後の直し", Sent<PanelLayoutMsg>(MessageType.PanelLayout)[^1].Pages[0].Buttons[0].Label);
        Assert.Single(_sent, s => s.Type == MessageType.ButtonArt);
    }

    [Fact]
    public async Task 遅い線で_4_か所から続けて直しても_最後に届くのは今の並びと機能()
    {
        for (var round = 0; round < 25; round++)
        {
            var hub = Hub(new Settings());
            var random = new Random(round);
            using var line = new SemaphoreSlim(1, 1);
            async ValueTask Slow(MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
            {
                await line.WaitAsync(ct);
                try
                {
                    await Task.Delay(random.Next(3), ct);
                    await Send(type, payload, ct);
                }
                finally
                {
                    line.Release();
                }
            }

            var frames = Channel.CreateUnbounded<Frame>();
            var run = hub.RunSessionAsync(Slow, frames.Reader, CancellationToken.None);
            await Task.WhenAll(Enumerable.Range(0, 4).Select(who => Task.Run(async () =>
            {
                for (var i = 0; i < 4; i++) // 最後は並びの直し(取りこぼしても、後の知らせで隠れない)
                {
                    var (label, on, panic) = ($"{who}-{i}", (round + who) % 2 == 0, i == 1);
                    await hub.UpdateAsync(s => panic ? s with { Panic = on } : s with { Panel = Of(Button("a", Keys("F5"), label)) });
                }
            }))).WaitAsync(TimeSpan.FromSeconds(60));
            frames.Writer.Complete();
            await run.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(hub.Settings.Panel.Pages[0].Buttons[0].Label, Sent<PanelLayoutMsg>(MessageType.PanelLayout)[^1].Pages[0].Buttons[0].Label);
            Assert.Equal(hub.Settings.Panic, Sent<FeaturesMsg>(MessageType.Features)[^1].Panic);
        }
    }

    [Fact]
    public async Task 非常停止を続けて変えても_最後に届くのは今の状態()
    {
        var hub = Hub(new Settings());
        using var inside = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        hub.Changed += () =>
        {
            if (hub.Settings.Panic)
            {
                inside.Set();
                go.Wait(TimeSpan.FromSeconds(10)); // PC の画面の描き直しが長い
            }
        };
        var run = hub.RunSessionAsync(Send, _frames.Reader, CancellationToken.None);
        var on = Task.Run(() => hub.SetPanicAsync(true));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));
        await hub.SetPanicAsync(false);
        go.Set();
        await on.WaitAsync(TimeSpan.FromSeconds(10));
        await EndAsync(run);

        Assert.False(hub.Settings.Panic);
        Assert.False(Sent<FeaturesMsg>(MessageType.Features)[^1].Panic);
    }
}
