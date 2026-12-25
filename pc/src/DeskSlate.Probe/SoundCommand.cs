// sound: 音のファイルを、製品と同じ道(Core の SoundBoard と Platform の SoundPlayer)で本当に鳴らして、耳で確かめる。利用者が自分で動かす(試験では鳴らせない)。
// 出す先は --list の番号で選ぶ。再生デバイスの名前を出すのは --list だけ。最後の行は「OK ended」か「NG <理由の符号>」。
using System.Globalization;
using DeskSlate.Core;
using DeskSlate.Platform;

namespace DeskSlate.Probe;

internal static class SoundCommand
{
    internal const string Usage = "sound <ファイル> [--device <番号>] [--device2 <番号>] [--volume <1-100>] [--loop] / sound --list";

    internal static int Run(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var audio = new CoreAudioDevice();
        var outputs = audio.Outputs();
        if (args is ["--list"])
        {
            for (var i = 0; i < outputs.Count; i++)
            {
                Console.WriteLine($"{i + 1,3}  {outputs[i].Name}");
            }

            return 0;
        }

        if (Parse(args, outputs) is not { } action)
        {
            Console.WriteLine($"使い方: DeskSlate.Probe.exe {Usage}");
            return 2;
        }

        string? failure = null;
        var board = new SoundBoard(new SoundPlayer(line =>
        {
            failure = line;
            Console.WriteLine(line);
        }), audio);
        if ((PanelRules.CheckSound(action) ?? board.Press("probe", action)) is { } reason)
        {
            Console.WriteLine($"NG {reason}");
            return 1;
        }

        var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        _ = Task.Run(() =>
        {
            if (Console.ReadLine() is not null) // 入力が無い所から動かした時(EOF)は、終わりまで鳴らす
            {
                stop.Set();
            }
        });
        for (var second = 0; board.LeftOf("probe") is { } left && !stop.IsSet; second++)
        {
            Console.WriteLine(left == Timeout.InfiniteTimeSpan ? $"くり返し中 {second} 秒" : $"残り {left.TotalSeconds:0.0} 秒");
            stop.Wait(1000);
        }

        board.StopAll();
        Console.WriteLine(failure is null ? "OK ended" : $"NG {Reasons.LaunchFailed}"); // 途中でデバイスが抜けた・中身が壊れていた
        return failure is null ? 0 : 1;
    }

    internal static SoundAction? Parse(string[] args, IReadOnlyList<AudioOutput> outputs)
    {
        if (args is not [{ Length: > 0 } file, ..])
        {
            return null;
        }

        var action = new SoundAction { Path = Path.GetFullPath(file) }; // 製品が受けるのは「C:\」から始まる場所だけ
        for (var i = 1; i < args.Length; i++)
        {
            var number = i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var device = number >= 1 && number <= outputs.Count ? new DeviceRef { Id = outputs[number - 1].Id, Name = outputs[number - 1].Name } : null;
            switch (args[i])
            {
                case "--device" when device is not null:
                    action = action with { Output = device };
                    i++;
                    break;
                case "--device2" when device is not null:
                    action = action with { Output2 = device };
                    i++;
                    break;
                case "--volume" when number is >= 1 and <= 100:
                    action = action with { Volume = number };
                    i++;
                    break;
                case "--loop":
                    action = action with { Mode = "loop" };
                    break;
                default:
                    return null;
            }
        }

        return action;
    }
}
