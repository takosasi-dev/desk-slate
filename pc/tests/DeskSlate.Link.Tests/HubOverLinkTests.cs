// LinkServer の onSession に DeskHub をつないだ通しの確かめ(App と Probe の serve と同じ配線)。
// AC-6: 認証の前の ButtonPress・MixerSet・ScanText・PhotoBegin・PadInput で接続が閉じ、偽の実行器の呼び出しが 0 回。認証の後は最初に Features が届く(FR-2)。
using DeskSlate.Core;

namespace DeskSlate.Link.Tests;

public sealed class HubOverLinkTests
{
    private sealed class CountingRunners : IActionRunner, IAudioSessions, IKeySender
    {
        public int Calls;

        public Operation? KindOf(string buttonId, bool longPress = false)
        {
            Interlocked.Increment(ref Calls);
            return Operation.ButtonOpen;
        }

        public Task<ButtonResultMsg> RunAsync(ButtonPressMsg press, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new ButtonResultMsg(press.PressId, true));
        }

        public string? Turn(string buttonId, int steps)
        {
            Interlocked.Increment(ref Calls);
            return null;
        }

        public void Apply(MixerSetMsg set) => Interlocked.Increment(ref Calls);

        public void Send(IReadOnlyList<InputEvent> inputs) => Interlocked.Increment(ref Calls);
    }

    private static (Harness H, CountingRunners Runners, TempDir Dir) Start(Settings settings)
    {
        var dir = new TempDir();
        var runners = new CountingRunners();
        var clock = new FakeClock();
        var hub = new DeskHub(settings, new SettingsStore(Path.Combine(dir.Path, "settings.json"), clock), runners, runners, runners, clock, _ => { }, () => "notepad.exe");
        var h = Harness.Start((s, ct) => hub.RunSessionAsync(s.SendAsync, s.Incoming, ct));
        return (h, runners, dir);
    }

    [Theory]
    [InlineData(MessageType.ButtonPress, """{"buttonId":"b1","pressId":1}""")]
    [InlineData(MessageType.MixerSet, """{"key":"master","volume":10}""")]
    [InlineData(MessageType.ScanText, """{"scanId":1,"format":"QR_CODE","text":"x"}""")]
    [InlineData(MessageType.PhotoBegin, """{"photoId":1,"bytes":10,"sha256":"00"}""")]
    [InlineData(MessageType.PadInput, "\u0004\u0001")]
    public async Task AC6_認証の前の操作で閉じ_実行器を呼ばない(MessageType type, string payload)
    {
        var (h, runners, dir) = Start(new Settings());
        using (dir)
        await using (h)
        {
            await using var d = await h.ConnectAsync();
            await d.SendAsync(type, System.Text.Encoding.UTF8.GetBytes(payload));
            Assert.Null(await d.ReadAsync());
            Assert.Equal(0, runners.Calls);
        }
    }

    [Fact]
    public async Task 認証の後は最初に_Features_が届き_オフの機能の_MixerSet_に_Reject_が返る()
    {
        var (h, runners, dir) = Start(new Settings { Features = new Features { Mixer = false } });
        using (dir)
        await using (h)
        {
            var token = h.AddDevice("dev-1");
            await using var d = await h.ConnectAsync();
            await d.SendJsonAsync(MessageType.Hello, FakeDevice.Hello("dev-1", token));
            Assert.True((await d.ReadJsonAsync<HelloAckMsg>(MessageType.HelloAck)).Ok);
            var features = await NextAsync(d, MessageType.Features);
            Assert.False(MessageJson.Deserialize<FeaturesMsg>(features.Payload.Span).Mixer);

            await d.SendAsync(MessageType.MixerSet, MessageJson.Serialize(new MixerSetMsg("master", Volume: 10)));
            var reject = MessageJson.Deserialize<RejectMsg>((await NextAsync(d, MessageType.Reject)).Payload.Span);
            Assert.Equal(new RejectMsg(0x61, Reasons.Disabled), reject);
            Assert.Equal(0, runners.Calls);
        }
    }

    /// <summary>Ping を読み飛ばして、次の type の枠を待つ。</summary>
    internal static async Task<Frame> NextAsync(FakeDevice d, MessageType type)
    {
        while (await d.ReadAsync() is { } f)
        {
            if (f.Type == (byte)type)
            {
                return f;
            }
        }

        throw new Xunit.Sdk.XunitException($"{type} を待っていたが閉じられた");
    }
}
