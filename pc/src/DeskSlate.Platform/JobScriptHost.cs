// スクリプトの起動の本物(FR-9・§9.5): シェルを通さず窓を出さずに起動し、標準出力と標準エラーを合わせて先頭 4,000 文字だけ持つ。
// プロセスはジョブ オブジェクト(KILL_ON_JOB_CLOSE)に入れ、Kill はジョブごと(子も)終わらせる。自分で終わったスクリプトが起動した物は残す。昇格の動詞は使わない(UseShellExecute = false)。
// 標準入力はすぐ閉じる(pause や Read-Host で止まらずに先へ進む)。
using System.IO;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DeskSlate.Core;
using static DeskSlate.Platform.Native;

namespace DeskSlate.Platform;

public sealed class JobScriptHost : IScriptHost
{
    public const int MaxOutput = 4000;

    public IScriptProcess? Start(ScriptCommand command)
    {
        // INV-6: 管理者で実行しない。DeskSlate を「管理者として実行」していたら、子も管理者になるので起動しない(launch_failed)
        if (Environment.IsPrivilegedProcess)
        {
            return null;
        }

        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid || !SetLimits(job, JobObjectLimitKillOnJobClose))
        {
            job.Dispose();
            return null;
        }

        var info = new ProcessStartInfo(command.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = command.WorkingDirectory,
        };
        foreach (var a in command.Args)
        {
            info.ArgumentList.Add(a);
        }

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            process = null;
        }

        if (process is null)
        {
            job.Dispose();
            return null;
        }

        // ponytail: 起動からジョブに入れるまでの短い間に生まれた孫はジョブの外に漏れる。漏れが問題になったら CreateProcess を CREATE_SUSPENDED で自分で呼ぶ形にする。
        // すぐ終わるスクリプトは入れる前に終わっていて失敗することがある。実行は済んでいるので null(launch_failed)にしない
        if (!AssignProcessToJobObject(job, process.Handle) && !process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // もう終わっている
            }

            process.Dispose();
            job.Dispose();
            return null;
        }

        return new JobProcess(process, job);
    }

    private static bool SetLimits(JobHandle job, uint flags)
    {
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = flags },
        };
        return SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
    }

    private sealed class JobProcess : IScriptProcess
    {
        private static readonly TimeSpan OutputGrace = TimeSpan.FromMilliseconds(500);
        private readonly Process _process;
        private readonly JobHandle _job;
        private readonly Lock _lock = new();
        private readonly StringBuilder _head = new();

        public JobProcess(Process process, JobHandle job)
        {
            _process = process;
            _job = job;
            process.OutputDataReceived += OnData;
            process.ErrorDataReceived += OnData;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();
            Exited = WaitAsync();
        }

        public Task<int> Exited { get; }

        public string OutputHead
        {
            get
            {
                lock (_lock)
                {
                    return _head.ToString();
                }
            }
        }

        public void Kill()
        {
            lock (_lock)
            {
                if (!_job.IsClosed)
                {
                    TerminateJobObject(_job, 1);
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                // 自分で終わったスクリプトが起動した物(アプリなど)は残す。Kill の後なら子ももう終わっている
                if (Exited.IsCompletedSuccessfully && !_job.IsClosed)
                {
                    SetLimits(_job, 0);
                }

                _job.Dispose(); // 途中で閉じる時は KILL_ON_JOB_CLOSE で子まで終わる(§10: 終了の前に実行中を終わらせる)
            }

            _process.Dispose();
        }

        // WaitForExitAsync は、読み出しを始めたパイプを最後まで読み終えてから戻る(OutputHead が揃ってから Exited が終わる)。
        // スクリプトが起動した物が出力の口を受け継いで動き続けると終わりが来ないので、プロセスが終わった後は少しだけ待つ
        private async Task<int> WaitAsync()
        {
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => ended.TrySetResult();
            if (_process.HasExited)
            {
                ended.TrySetResult();
            }

            var drained = _process.WaitForExitAsync();
            await ended.Task.ConfigureAwait(false);
            await Task.WhenAny(drained, Task.Delay(OutputGrace)).ConfigureAwait(false);
            return _process.ExitCode;
        }

        // 4,000 文字を超えた分も読み捨てる(読むのを止めるとパイプが詰まって子が止まる)。
        private void OnData(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is null)
            {
                return;
            }

            lock (_lock)
            {
                var room = MaxOutput - _head.Length;
                if (room > 0)
                {
                    var line = e.Data + "\n";
                    _head.Append(line, 0, Math.Min(room, line.Length));
                }
            }
        }
    }
}
