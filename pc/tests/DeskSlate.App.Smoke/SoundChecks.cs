// AppHost が、音・タイマー・カウンター・押している間だけのマイクの口をつないでいるか(中身の決まりは Core の試験が見ている)。音は偽の口で、鳴らさない。
using System.IO;
using DeskSlate.Core;
using DeskSlate.Link;
using Panel = DeskSlate.Core.Panel;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>音を鳴らす口の偽: 頼まれた物を覚えるだけ(鳴らさない)。</summary>
    private sealed class FakeSounds : ISoundPlayer
    {
        public List<(SoundRequest Request, Voice Voice)> Played { get; } = [];

        public ISoundVoice? Play(SoundRequest request, Action ended)
        {
            var voice = new Voice();
            lock (Played)
            {
                Played.Add((request, voice));
            }

            return voice;
        }

        public sealed class Voice : ISoundVoice
        {
            public bool Stopped { get; private set; }

            public TimeSpan Left => TimeSpan.FromSeconds(3);

            public void Dispose() => Stopped = true;
        }
    }

    /// <summary>壁時計だけを進められる時計。</summary>
    private sealed class WallClock : IClock
    {
        public long NowUs => SystemClock.Instance.NowUs;

        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private static void CheckSoundsWired(DataPaths paths)
    {
        var wav = Path.Combine(Path.GetDirectoryName(paths.Settings)!, "ding.wav");
        File.WriteAllBytes(wav, [.. "RIFF\0\0\0\0WAVEfmt "u8]); // 中身は偽の口が見ない。あるかどうかだけ
        static PanelButtonDef B(string id, int col, string label, ButtonAction action) => new() { Id = id, Row = 0, Col = col, Label = label, Action = action };
        File.WriteAllText(paths.Settings, SettingsStore.Serialize(new Settings
        {
            Port = FreePort(), UsbEnabled = false,
            Panel = new Panel
            {
                Pages =
                [
                    new PanelPageDef
                    {
                        Id = "p", Name = "p", Rows = 2, Cols = 5,
                        Buttons =
                        [
                            B("snd", 0, "拍手", new SoundAction { Path = wav, Mode = "loop", Volume = 50 }),
                            B("tm", 1, "カップ麺", new TimerAction { Seconds = 180, Sound = wav }),
                            B("cnt", 2, "回数", new TimerAction { Kind = "counter", Step = 2 }),
                            B("mic", 3, "せき", new AudioAction { Target = "mic", Command = "hold" }),
                            B("t2", 4, "", new TimerAction { Seconds = 180 }),
                        ],
                    },
                ],
            },
        }));
        var (f, clock) = (new Fakes(), new WallClock());
        var host = NewHost(f, clock: clock);
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        host.Notice += told.Enqueue;
        try
        {
            string? Press(string id)
            {
                var t = host.Runner.TryAsync(id, default);
                Await(t);
                return t.Result.Reason;
            }

            Check(Press("snd") is null && f.Sounds.Played is [{ Request: { Gain: 0.5f, Loop: true, DeviceId: null } }], "音のボタンが、音の口へ届く");
            Check(Press("mic") is null && f.Mic is { Sets: 2, Muted: false }, $"押している間だけマイクを切るボタンの「試す」は、切って戻す: {f.Mic.Sets}");
            Check(Press("cnt") is null && Press("cnt") is null && host.Settings.Counters.GetValueOrDefault("cnt") == 4, "カウンターの数を設定に残す");

            Check(Press("tm") is null && Press("t2") is null && told.IsEmpty, "タイマーを始める(まだ知らせない)");
            clock.UtcNow += TimeSpan.FromSeconds(181);
            Check(WaitFor(() => told.Count == 2 && f.Sounds.Played.Count == 2), $"時間になると、PC で知らせて音を鳴らす: {string.Join(" | ", told)} 音 {f.Sounds.Played.Count}");
            Check(told.ToHashSet().SetEquals([Strings.Format("Notify_Timer", "カップ麺"), Strings.Format("Notify_Timer", Strings.Get("Kind_timer"))]), $"続けて終わった 2 つを、どちらも名前で知らせる: {string.Join(" | ", told)}");

            // 同じタイマーをすぐにもう 1 回(1 回目の押下は鳴っているのを止め、2 回目で始まる)。前の知らせから 1 分たっていなくても、また知らせる
            Check(Press("t2") is null && Press("t2") is null, "同じタイマーをもう 1 回始める");
            clock.UtcNow += TimeSpan.FromSeconds(181);
            Check(WaitFor(() => told.Count == 3) && told.Last() == Strings.Format("Notify_Timer", Strings.Get("Kind_timer")), $"同じタイマーがまた終わっても知らせる: {told.Count} 件");
        }
        finally
        {
            Check(host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)), "音の確かめの AppHost を 30 秒以内に閉じる");
        }

        Check(f.Sounds.Played.TrueForAll(p => p.Voice.Stopped), "終わる時に、鳴っている音を止める");
    }
}
