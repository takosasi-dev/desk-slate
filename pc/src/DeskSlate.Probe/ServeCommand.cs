// serve: 窓を出さない受け口。App と同じ部品(Link の LinkServer と Core の DeskHub)で 127.0.0.1 だけで待ち、送った Features と受けた枠の type・扱いを 1 行ずつ出す。
// 標準入力: --pair の 6 桁 / p(非常停止) / f <機能> / k・s・o(キー・スクリプト・電源の動作) / t・c(端末で打つ文の Enter・クリップボードを読む) / w <exe>(前面のアプリ) / b <exe>(入力を送らないアプリ) /
// e(見本のスクリプトを書き換える) / a(偽の音の切り替え) / n(偽の曲の再生と停止) / u(偽の OBS を開く・閉じる) / m <clipboard|type> / r(復帰) / q。
// 実行器・音・クリップボード・値・監視・センサー・地震・天気・再生中の曲・アイコン・窓を前へ出す口・OBS は偽の口(ServeFakes・ServeDashboard)で、注入も実行もせず、ネットにも出ない。写真だけ本物で DESKSLATE_DATA_DIR\photos に保存。adb は使わない。出す行に中身の文字を出さない(INV-11)。
// 外部タイル(追補1)は --ext で渡したフォルダだけを読む(既定は読まない。App が使う本物の口は見ない)。検査の結果は「LOG 外部タイル <名前>: ok」のように出る。
using System.Globalization;
using System.Net.Sockets;
using DeskSlate.Core;
using DeskSlate.Link;
using DeskSlate.Platform;

namespace DeskSlate.Probe;

internal static class ServeCommand
{
    internal const string Usage = "serve [--port <0-65535>] [--pair] [--foreground <exe名>] [--sample-panel] [--sample-dashboard] [--sensors] [--quake-file <ファイル>] [--apps <1-17>] [--ext <フォルダ>] [--wave] [--name <PC の名前>] [--weather <ok|fail>]";

    internal sealed record Options(int Port, bool Pair, string? Foreground, bool SamplePanel = false, bool SampleDashboard = false, bool Sensors = false, string? QuakeFile = null, int Apps = 2, string? Ext = null, bool Wave = false, string? Name = null, string? Weather = null);

    internal static int Run(string[] args)
    {
        if (Parse(args) is not { } options)
        {
            Console.WriteLine($"使い方: DeskSlate.Probe.exe {Usage}");
            return 2;
        }

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        using var quit = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            quit.Cancel();
        };
        return RunAsync(options, Console.In, Console.Out, quit.Token).GetAwaiter().GetResult();
    }

    internal static Options? Parse(string[] args)
    {
        var port = 47816;
        var pair = false;
        string? foreground = null;
        var sample = false;
        var sampleDashboard = false;
        var sensors = false;
        string? quakeFile = null;
        var apps = 2;
        string? ext = null;
        var wave = false;
        string? name = null;
        string? weather = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= 65535:
                    i++;
                    break;
                case "--pair":
                    pair = true;
                    break;
                case "--foreground" when i + 1 < args.Length:
                    foreground = args[++i].ToLowerInvariant();
                    break;
                case "--sample-panel":
                    sample = true;
                    break;
                case "--sample-dashboard":
                    sampleDashboard = true;
                    break;
                case "--sensors":
                    sensors = true;
                    break;
                case "--quake-file" when i + 1 < args.Length:
                    quakeFile = args[++i];
                    break;
                case "--apps" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out apps) && apps is >= 1 and <= 17:
                    i++;
                    break;
                case "--ext" when i + 1 < args.Length:
                    ext = args[++i];
                    break;
                case "--wave":
                    wave = true;
                    break;
                case "--name" when i + 1 < args.Length:
                    name = args[++i];
                    break;
                case "--weather" when i + 1 < args.Length && args[i + 1] is "ok" or "fail":
                    weather = args[++i];
                    break;
                default:
                    return null;
            }
        }

        return new Options(port, pair, foreground, sample, sampleDashboard, sensors, quakeFile, apps, ext, wave, name, weather);
    }

    /// <summary>q か ct の取り消しまで待ち受ける。標準入力が終わっても(EOF)止まらない。</summary>
    internal static async Task<int> RunAsync(Options o, TextReader input, TextWriter output, CancellationToken ct)
    {
        var outLock = new Lock();
        void Out(string line)
        {
            lock (outLock)
            {
                output.WriteLine(line);
                output.Flush();
            }
        }

        var clock = SystemClock.Instance;
        var paths = DataPaths.Resolve();
        var log = new FileLog(paths.LogDir, clock);
        log.Written += line => Out("LOG " + line);
        Out($"DATA {paths.DataDir}");

        var store = new SettingsStore(paths.Settings, clock);
        var (settings, brokenSettings) = store.Load();
        if (brokenSettings is not null)
        {
            log.Write($"設定を読めないので既定値で始める(元のファイルは {Path.GetFileName(brokenSettings)})");
        }

        // 前面のアプリは w で変える。最初は --foreground の値(無ければ不明)
        var foreground = new[] { o.Foreground };
        string? Foreground() => Volatile.Read(ref foreground[0]);

        PanelRunner? runner = null;
        var none = new NoRunners();
        var hub = new DeskHub(settings, store, new LateRunner(() => runner!), none, new ServeKeys(Out), clock, log.Write, Foreground);
        runner = new PanelRunner(() => hub.Settings, new ServeOpener(Out), hub.Keys, new ServeScripts(Out), Foreground, clock, log.Write);
        hub.Trace += Out;

        // Phase 3〜5: 音とクリップボードは偽、写真は本物で DESKSLATE_DATA_DIR\photos へ(設定の photoDir は書き換えない)
        var audio = new ServeAudio(Out, o.Apps);
        var clipboard = new ServeClipboard(Out);
        var photoDir = Path.Combine(paths.DataDir, "photos");
        using var photo = new PhotoReceiver(() => hub.Settings with { PhotoDir = photoDir }, clipboard, clock, log.Write, name => Out($"PHOTO saved {name}"));

        // Phase 6〜7: 値・監視・センサー・地震・天気は偽。センサーと地震と天気のオンは引数だけで決め、設定には書かない(App が本物につながないように)
        if (o.QuakeFile is { } qf && !File.Exists(qf))
        {
            Out("ERROR quake file not found");
            return 2;
        }

        var ext = new ExtTileStore(log.Write);
        using var extWatcher = o.Ext is { } extDir ? new ExtTileWatcher(extDir, ext, () => hub.Settings.Features.Ext, clock, log.Write) : null;
        extWatcher?.Scan(); // 見本のページに、もう置いてある物を並べるため
        var nowPlaying = new ServeNowPlaying(clock, Out, ServeImages.ReadOrNull(Path.Combine(paths.DataDir, "sample-art", "cover.jpg")));
        using var dashboard = new DashboardService(() => hub.Settings with { SensorHostEnabled = o.Sensors, QuakeEnabled = o.QuakeFile is not null, Weather = o.Weather is null ? new() : ServeWeather.Place },
            new ServeMetrics(o.Wave), new ServeProbes(Out), new ServeSensors(o.Sensors, o.Wave), new ServeQuake(o.QuakeFile), clock, log.Write, quakeSandbox: true, weather: new ServeWeather(o.Weather == "ok", clock, Out)) { NowPlaying = nowPlaying, Ext = extWatcher is null ? null : ext, English = () => hub.Settings.Language == "en" };
        dashboard.Alert += a => Out($"ALERT {a.Kind}"); // 文は監視の名前を含むので出さない
        var mic = new ServeMic(Out);
        var icons = new ServeIcons(Path.Combine(paths.DataDir, "sample-art"));
        var mixer = new MixerService(audio, () => hub.Settings, log.Write) { Save = hub.UpdateAsync, Unsaved = () => hub.SaveFailed, Mic = mic, Icons = icons };
        var sounds = new SoundBoard(new ServeSounds(Out), audio);
        var timers = new ButtonTimers(clock);
        // OBS も偽(メモリの中だけ)。使うかどうかは設定に書かず、ここだけでオンにする(App が本物につながないように)
        var fakeObs = new FakeObs(Out);
        var obs = new ObsClient(fakeObs, () => new ObsSettings { Enabled = true }, _ => null, clock, log.Write);
        hub.Attach(new DeskServices(
            mixer,
            new PadTranslator(hub.Keys, () => hub.Settings, clock),
            new ScanService(hub.Keys, clipboard, () => hub.Settings, log.Write) { Slot = runner.Slot },
            photo,
            dashboard,
            mic,
            new HoldKeys(hub.Keys, () => hub.Settings, Foreground, clock, log.Write, runner.Slot, mic),
            nowPlaying,
            icons,
            clipboard,
            () => ["code.exe", "notepad.exe"], // 動いている exe(偽)
            new PictureStore(paths.Icons).Read,
            sounds,
            timers,
            obs));
        runner.Extras = new PanelExtras(new ServePower(Out), mic, mixer, hub.ShowPageAsync, hub.ShowTabAsync, () => hub.SetPanicAsync(true), new ServeFocus(Out), hub.LiveStateOf, sounds, timers, hub.CountAsync, obs);

        var samplePath = Path.Combine(paths.DataDir, SamplePanel.ScriptName);
        if (o.SamplePanel)
        {
            if (hub.Settings.Panel.Pages.Count == 0)
            {
                Directory.CreateDirectory(paths.DataDir);
                await hub.UpdateAsync(s => s with { Panel = SamplePanel.Create(paths.DataDir, clock.UtcNow.ToLocalTime()) }).ConfigureAwait(false);
                var p = hub.Settings.Panel;
                Out($"SAMPLE panel pages={p.Pages.Count.ToString(CultureInfo.InvariantCulture)} buttons={p.Pages.Sum(x => x.Buttons.Count).ToString(CultureInfo.InvariantCulture)}");
            }
            else
            {
                Out("SAMPLE skipped panel not empty");
            }
        }

        if (o.SampleDashboard)
        {
            if (hub.Settings.Dashboard.Pages.Count == 0 && hub.Settings.Monitors.Count == 0)
            {
                var (sampleDash, sampleMonitors) = SampleDashboard.Create(ext.Choices, o.Weather is not null);
                await hub.UpdateAsync(s => s with { Dashboard = sampleDash, Monitors = sampleMonitors }).ConfigureAwait(false);
                Out($"SAMPLE dashboard pages={sampleDash.Pages.Count.ToString(CultureInfo.InvariantCulture)} tiles={sampleDash.Pages.Sum(p => p.Tiles.Count).ToString(CultureInfo.InvariantCulture)} monitors={sampleMonitors.Count.ToString(CultureInfo.InvariantCulture)}");
            }
            else
            {
                Out("SAMPLE skipped dashboard not empty");
            }
        }

        var (identity, created, _) = Identity.LoadOrCreate(paths.Identity, clock);
        using var identityLifetime = identity;
        var (entries, _) = DeviceStore.Load(paths.Devices, clock);
        var registry = new DeviceRegistry(created ? [] : entries);
        var saveLock = new Lock();
        void Save()
        {
            lock (saveLock)
            {
                DeviceStore.Save(paths.Devices, registry.Entries);
            }
        }

        if (created)
        {
            Save(); // 鍵を作り直したので台帳を空にする
        }

        async Task OnSession(LinkSession session, CancellationToken sessionCt)
        {
            Out($"CONNECTED {(session.IsUsb ? "usb" : "lan")}");
            try
            {
                await hub.RunSessionAsync(session.SendAsync, session.Incoming, sessionCt, session.Hello.DeviceId).ConfigureAwait(false);
            }
            finally
            {
                Out("DISCONNECTED");
            }
        }

        // LAN は使わない(0.0.0.0 で待たない)。設定の lanEnabled も見ない
        var server = new LinkServer(new LinkOptions { Port = o.Port, LanEnabled = false, PcName = o.Name ?? Environment.MachineName, AppVersion = typeof(ServeCommand).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
            identity, registry, Save, new AuthThrottle(clock), clock, log.Write, OnSession);
        try
        {
            server.Start();
        }
        catch (SocketException ex)
        {
            Out($"ERROR port {o.Port} unavailable {ex.SocketErrorCode}");
            return 1;
        }

        Out($"LISTEN 127.0.0.1:{server.Port.ToString(CultureInfo.InvariantCulture)}");
        Out($"STATE panic={(hub.Settings.Panic ? "on" : "off")} foreground={o.Foreground ?? "unknown"} devices={registry.Entries.Count.ToString(CultureInfo.InvariantCulture)}");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var dashRun = dashboard.RunAsync(stop.Token);
        var extRun = extWatcher?.RunAsync(stop.Token) ?? Task.CompletedTask;
        var timerRun = Loops.KeepAsync("タイマー", timers.RunAsync, log.Write, stop.Token);
        var obsRun = Loops.KeepAsync("OBS のつなぎ", obs.RunAsync, log.Write, stop.Token);
        TaskCompletionSource<string>? pendingCode = null;
        IDisposable? pairing = null;
        if (o.Pair)
        {
            pairing = server.OpenPairing(async (prompt, pairCt) =>
            {
                var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref pendingCode, tcs);
                Out($"PAIRING CODE {prompt.Code}");
                string typed;
                try
                {
                    typed = await tcs.Task.WaitAsync(pairCt).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Out("PAIRING denied");
                    throw;
                }
                finally
                {
                    Volatile.Write(ref pendingCode, null);
                }

                var ok = typed == prompt.Code; // 番号を比べずに許可する口は作らない
                Out($"PAIRING {(ok ? "ok" : "denied")}");
                return ok;
            });
            Out($"PAIRING OPEN {(int)LinkServer.PairingWindowLength.TotalSeconds}");
        }

        // 標準入力は別のスレッドで読む(EOF でも待ち受けは続ける。終わるのは q か ct)
        _ = Task.Run(async () =>
        {
            while (await input.ReadLineAsync(stop.Token).ConfigureAwait(false) is { } raw)
            {
                var line = raw.Trim();
                if (Volatile.Read(ref pendingCode) is { } p)
                {
                    p.TrySetResult(line);
                }
                else if (line == "q")
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                    return;
                }
                else if (line == "p")
                {
                    await hub.SetPanicAsync(!hub.Settings.Panic).ConfigureAwait(false);
                    Out($"PANIC {(hub.Settings.Panic ? "on" : "off")}");
                }
                else if (line.StartsWith("f ", StringComparison.Ordinal) && DeskHub.Toggle(hub.Settings.Features, line[2..].Trim()) is { } next)
                {
                    var name = line[2..].Trim();
                    await hub.UpdateAsync(s => s with { Features = next }).ConfigureAwait(false);
                    Out($"FEATURE {name} {(DeskHub.IsOn(hub.Settings.Features, name) ? "on" : "off")}");
                }
                else if (line == "k")
                {
                    await hub.UpdateAsync(s => s with { AllowKeyActions = !s.AllowKeyActions }).ConfigureAwait(false);
                    Out($"ALLOW keys {OnOff(hub.Settings.AllowKeyActions)}");
                }
                else if (line == "o")
                {
                    await hub.UpdateAsync(s => s with { AllowPowerActions = !s.AllowPowerActions }).ConfigureAwait(false);
                    Out($"ALLOW power {OnOff(hub.Settings.AllowPowerActions)}");
                }
                else if (line == "s")
                {
                    await hub.UpdateAsync(s => s with { AllowScriptActions = !s.AllowScriptActions }).ConfigureAwait(false);
                    Out($"ALLOW scripts {OnOff(hub.Settings.AllowScriptActions)}");
                }
                else if (line == "t")
                {
                    await hub.UpdateAsync(s => s with { AllowRemoteEnter = !s.AllowRemoteEnter }).ConfigureAwait(false);
                    Out($"ALLOW enter {OnOff(hub.Settings.AllowRemoteEnter)}");
                }
                else if (line == "c")
                {
                    await hub.UpdateAsync(s => s with { AllowClipboardRead = !s.AllowClipboardRead }).ConfigureAwait(false);
                    Out($"ALLOW clipread {OnOff(hub.Settings.AllowClipboardRead)}");
                }
                else if (line == "n")
                {
                    Out($"MEDIA playing={(nowPlaying.TogglePlaying() ? "true" : "false")}"); // 次の見回りで NowPlaying が送られる
                }
                else if (line.StartsWith("w ", StringComparison.Ordinal))
                {
                    var exe = line[2..].Trim();
                    string? front = exe == "-" ? null : exe.ToLowerInvariant();
                    Volatile.Write(ref foreground[0], front);
                    Out($"FOREGROUND {front ?? "unknown"}");
                    await hub.ForegroundChangedAsync(front).ConfigureAwait(false);
                }
                else if (line.StartsWith("b ", StringComparison.Ordinal) && line[2..].Trim().ToLowerInvariant() is { Length: > 0 } blocked)
                {
                    await hub.UpdateAsync(s => s with
                    {
                        BlockedApps = s.BlockedApps.Contains(blocked) ? [.. s.BlockedApps.Where(a => a != blocked)] : [.. s.BlockedApps, blocked],
                    }).ConfigureAwait(false);
                    Out($"BLOCKED {blocked} {OnOff(hub.Settings.BlockedApps.Contains(blocked))}");
                }
                else if (line == "e")
                {
                    // 承認の後に中身を変える(次の押下が not_approved になる)
                    if (File.Exists(samplePath))
                    {
                        await File.AppendAllTextAsync(samplePath, "# edited\n", stop.Token).ConfigureAwait(false);
                        Out("SAMPLE edited");
                    }
                    else
                    {
                        Out("ERROR no sample script (--sample-panel)");
                    }
                }
                else if (line == "a")
                {
                    Out($"AUDIO browser.exe active={(audio.ToggleActive() ? "true" : "false")}"); // 次の見回りで MixerState が送られる
                }
                else if (line == "u")
                {
                    fakeObs.Online = !fakeObs.Online;
                    if (!fakeObs.Online)
                    {
                        fakeObs.Drop();
                    }

                    Out($"OBS {OnOff(fakeObs.Online)}"); // 開いた後は、次のつなぎ直し(5 秒おき)でつながる
                }
                else if (line == "r")
                {
                    dashboard.OnResume();
                    Out("RESUME");
                }
                else if (line is "m clipboard" or "m type")
                {
                    var mode = line[2..];
                    await hub.UpdateAsync(s => s with { ScanMode = mode }).ConfigureAwait(false);
                    Out($"SCANMODE {hub.Settings.ScanMode}");
                }
                else if (line.Length > 0)
                {
                    Out($"ERROR unknown command (p / f <{string.Join("|", DeskHub.FeatureNames)}> / k / s / o / t / c / w <exe|-> / b <exe> / e / a / n / u / m <clipboard|type> / r / q)");
                }
            }
        }, stop.Token);

        try
        {
            await Task.Delay(Timeout.Infinite, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // q か Ctrl+C
        }

        pairing?.Dispose();
        mixer.Close(); // つまみで下げた音量を戻す(本体が終わる時と同じ)
        await server.DisposeAsync().ConfigureAwait(false); // Bye(shutdown)
        await stop.CancelAsync().ConfigureAwait(false);
        await dashRun.ConfigureAwait(false);
        await extRun.ConfigureAwait(false);
        await timerRun.ConfigureAwait(false);
        await obsRun.ConfigureAwait(false);
        sounds.StopAll();
        Out("BYE");
        return 0;
    }

    private static string OnOff(bool on) => on ? "on" : "off";
}
