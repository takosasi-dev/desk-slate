// SensorHost のタスクの登録と削除(仕様書 D-6・§9.9)。ログオン時・最上位の特権・失敗したら 1 分後に 3 回まで起動し直す。
// 再起動の設定は schtasks の引数では書けず XML のファイルが要るので、ファイルを書かない INV-2 を守ってタスク スケジューラの COM を使う。
// 実行には管理者が要る(--install-task / --remove-task を昇格の動詞で起動する)。テストからは呼ばない。利用者にも書ける場所の exe は登録しない。
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DeskSlate.SensorHost;

internal static class TaskInstaller
{
    /// <summary>タスクの名前(ルートのフォルダ)。本体の SensorTask と同じ文字。</summary>
    internal const string TaskName = "DeskSlate.SensorHost";

    // taskschd.h の値
    private const int TriggerLogon = 9, ActionExec = 0, CreateOrUpdate = 6, LogonInteractiveToken = 3, RunLevelHighest = 1, InstancesIgnoreNew = 2;
    private const int FileNotFound = unchecked((int)0x80070002);

    /// <summary>その利用者のログオン時に、その利用者の最上位の特権で「SensorHost.exe &lt;SID&gt;」を起動するタスクを作る(あれば置き換える)。</summary>
    internal static void Install(SecurityIdentifier sid)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("自分の exe の場所が取れません");
        if (UnsafeReason(exe) is { } why)
        {
            // 管理者のタスクが、利用者にも書ける exe を起動すると、差し替えた物が管理者で動く。ファイルを写さず(INV-2)、置き場所を直してもらう
            throw new UnauthorizedAccessException($"管理者しか書けない場所(Program Files など)に置いてください: {why}");
        }

        var service = Connect();
        var def = service.NewTask(0);
        def.RegistrationInfo.Description = "DeskSlate のセンサーの値(温度・ファン)を読んで、利用者の DeskSlate に名前付きパイプで渡す。読むだけ。";
        def.Principal.UserId = sid.Value;
        def.Principal.LogonType = LogonInteractiveToken;
        def.Principal.RunLevel = RunLevelHighest;
        def.Settings.RestartInterval = "PT1M";
        def.Settings.RestartCount = 3;
        def.Settings.ExecutionTimeLimit = "PT0S"; // 時間で止めない
        def.Settings.DisallowStartIfOnBatteries = false;
        def.Settings.StopIfGoingOnBatteries = false;
        def.Settings.MultipleInstances = InstancesIgnoreNew;
        var trigger = def.Triggers.Create(TriggerLogon);
        trigger.UserId = sid.Value;
        var action = def.Actions.Create(ActionExec);
        action.Path = exe;
        action.Arguments = sid.Value; // §9.9: パイプを読ませる利用者の SID はタスクの引数に残す
        service.GetFolder("\\").RegisterTaskDefinition(TaskName, def, CreateOrUpdate, null, null, LogonInteractiveToken);
    }

    /// <summary>動いていれば止めてから消す。無ければ何もしない。</summary>
    internal static void Remove()
    {
        var folder = Connect().GetFolder("\\");
        try
        {
            folder.GetTask(TaskName).Stop(0);
        }
        catch (COMException)
        {
            // 無い・動いていない。止められなくても消すのは続ける
        }

        try
        {
            folder.DeleteTask(TaskName, 0);
        }
        catch (COMException e) when (e.HResult == FileNotFound)
        {
        }
    }

    /// <summary>
    /// exe のフォルダの中の全ファイル(DLL も読まれる)・そのフォルダ・1 つ上のフォルダ(子を消せればフォルダごと差し替えられる)を、
    /// 管理者・SYSTEM・TrustedInstaller のほかに書ける(持ち主である)なら、その理由。安全なら null。
    /// </summary>
    internal static string? UnsafeReason(string exe)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(exe))!);
        var targets = new List<(string, FileSystemSecurity)> { ("フォルダ", dir.GetAccessControl()) };
        if (dir.Parent is { } parent)
        {
            targets.Add(("1 つ上のフォルダ", parent.GetAccessControl()));
        }

        targets.Add(("exe", new FileInfo(exe).GetAccessControl()));
        foreach (var file in dir.EnumerateFiles("*", SearchOption.TopDirectoryOnly)) // publish の出力に下のフォルダは無い
        {
            targets.Add((file.Name, file.GetAccessControl()));
        }

        foreach (var (what, security) in targets)
        {
            if (security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && !Trusted(owner))
            {
                return $"{what}の持ち主が管理者でない";
            }

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & WriteRights) != 0
                    && rule.IdentityReference is SecurityIdentifier who && !Trusted(who) && who.Value != CreatorOwner)
                {
                    return $"{what}に管理者でない書き込みの許可がある";
                }
            }
        }

        return null;
    }

    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes
        | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    private const string CreatorOwner = "S-1-3-0"; // 子に引き継がれる時の持ち主の枠。この exe とフォルダそのものには効かない

    private static bool Trusted(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid)
        || sid.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"; // TrustedInstaller

    private static dynamic Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service;
    }
}
