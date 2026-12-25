// InputGate の判定を、共有のテストベクタ(docs/test-vectors/gate.json)と、表に無い状態(認証の前、機能オフ、既定の設定)で確かめる。
using System.Text.Json;

namespace DeskSlate.Core.Tests;

public class InputGateTests
{
    private static readonly Settings AllOn = new() { AllowKeyActions = true, AllowScriptActions = true, AllowPowerActions = true, AllowClipboardRead = true, BlockedApps = ["game.exe"] };

    public static TheoryData<string, string, string> Vectors()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "test-vectors", "gate.json")));
        var data = new TheoryData<string, string, string>();
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            data.Add(c.GetProperty("op").GetString()!, c.GetProperty("state").GetString()!, c.GetProperty("expect").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void 表のとおりに判定する(string op, string state, string expect)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "test-vectors", "gate.json")));
        var s = doc.RootElement.GetProperty("states").GetProperty(state);
        var gate = new GateState(true, AllOn with { Panic = s.GetProperty("panic").GetBoolean() }, s.GetProperty("foregroundExe").GetString());

        var verdict = InputGate.Decide(Enum.Parse<Operation>(op, ignoreCase: true), gate);

        Assert.Equal(expect, InputGate.ToReason(verdict) ?? "ok");
    }

    [Fact]
    public void 表は操作23種と状態4つの全部を持つ()
    {
        var rows = Vectors().Select(r => (Op: (string)r[0], State: (string)r[1])).ToList();
        Assert.Equal(Enum.GetValues<Operation>().Length * 4, rows.Distinct().Count());
        Assert.All(Enum.GetNames<Operation>(), name => Assert.Equal(4, rows.Count(r => string.Equals(r.Op, name, StringComparison.OrdinalIgnoreCase))));
    }

    [Fact]
    public void 認証の前は全部の操作を通さない()
    {
        var gate = new GateState(false, AllOn, "notepad.exe");
        Assert.All(Enum.GetValues<Operation>(), op => Assert.Equal(GateVerdict.Unauthenticated, InputGate.Decide(op, gate)));
    }

    [Fact]
    public void オフの機能は_disabled_で断る()
    {
        var gate = new GateState(true, AllOn with { Features = new Features { Mixer = false } }, "notepad.exe");
        Assert.Equal(GateVerdict.Disabled, InputGate.Decide(Operation.MixerSet, gate));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.Pad, gate));
    }

    [Fact]
    public void 既定の設定ではキー_文字_スクリプト_電源の動作と_端末で打つ_クリップボードを読むだけ断る()
    {
        var gate = new GateState(true, new Settings(), "notepad.exe");
        Operation[] off = [Operation.ButtonKeys, Operation.ButtonText, Operation.ButtonScript, Operation.ButtonPower, Operation.RemoteType, Operation.RemoteClipboardGet];
        Assert.All(Enum.GetValues<Operation>(), op => Assert.Equal(off.Contains(op) ? GateVerdict.Disabled : GateVerdict.Allow, InputGate.Decide(op, gate)));
    }

    [Fact]
    public void 新しい種類は機能_パネル_のオフで断る()
    {
        var gate = new GateState(true, AllOn with { Features = new Features { Panel = false } }, "notepad.exe");
        Operation[] added = [Operation.ButtonText, Operation.ButtonToggle, Operation.ButtonMulti, Operation.ButtonPage, Operation.ButtonAudio, Operation.ButtonApp, Operation.ButtonPower, Operation.ButtonSound, Operation.ButtonTimer, Operation.ButtonClose, Operation.ButtonObs];
        Assert.All(added, op => Assert.Equal(GateVerdict.Disabled, InputGate.Decide(op, gate)));
    }

    [Fact]
    public void 文字を打つは_allowKeyActions_に_電源は_allowPowerActions_に従う()
    {
        var gate = new GateState(true, AllOn with { AllowKeyActions = false, AllowPowerActions = false }, "notepad.exe");
        Assert.Equal(GateVerdict.Disabled, InputGate.Decide(Operation.ButtonText, gate));
        Assert.Equal(GateVerdict.Disabled, InputGate.Decide(Operation.ButtonPower, gate));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.ButtonAudio, gate));
    }

    [Fact]
    public void 端末で打った文の_3_種は機能_パッド_のオフで断り_設定はそれぞれの物だけ見る()
    {
        Operation[] remote = [Operation.RemoteType, Operation.RemoteClipboardSet, Operation.RemoteClipboardGet];
        var padOff = new GateState(true, AllOn with { Features = new Features { Pad = false } }, "notepad.exe");
        Assert.All(remote, op => Assert.Equal(GateVerdict.Disabled, InputGate.Decide(op, padOff)));

        var panelOff = new GateState(true, AllOn with { Features = new Features { Panel = false } }, "notepad.exe");
        Assert.All(remote, op => Assert.Equal(GateVerdict.Allow, InputGate.Decide(op, panelOff)));

        var keysOff = new GateState(true, AllOn with { AllowKeyActions = false }, "notepad.exe");
        Assert.Equal(GateVerdict.Disabled, InputGate.Decide(Operation.RemoteType, keysOff));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.RemoteClipboardSet, keysOff));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.RemoteClipboardGet, keysOff));

        var readOff = new GateState(true, AllOn with { AllowClipboardRead = false }, "notepad.exe");
        Assert.Equal(GateVerdict.Disabled, InputGate.Decide(Operation.RemoteClipboardGet, readOff));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.RemoteClipboardSet, readOff));
        Assert.Equal(GateVerdict.Allow, InputGate.Decide(Operation.RemoteType, readOff));
    }

    [Fact]
    public void 入力を送らないアプリは大文字と小文字を区別しない()
    {
        var gate = new GateState(true, AllOn, "GAME.EXE");
        Assert.Equal(GateVerdict.BlockedApp, InputGate.Decide(Operation.Pad, gate));
    }
}
