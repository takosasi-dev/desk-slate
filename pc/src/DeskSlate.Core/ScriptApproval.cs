// スクリプトの承認(仕様書 D-9・FR-9・INV-6・§9.5・AC-10・AC-12)。SHA-256 を計算し、承認の時の値と比べる。起動のしかたを §9.5 のとおりに組み立てる。
// 状態は毎回ファイルを読み直して決める(覚えておいた値を信じない)。
using System.Globalization;
using System.Security.Cryptography;

namespace DeskSlate.Core;

/// <summary>承認の確認に出す事実(画面設計書 §3.3)。Sha256 は小文字の 16 進 64 文字。</summary>
public sealed record ScriptFacts(string Path, long Bytes, DateTimeOffset LastWriteUtc, string Sha256);

public enum ScriptStatus
{
    Unapproved,
    Approved,

    /// <summary>承認の後に中身が変わった(承認し直しが要る)。</summary>
    Changed,
    Missing,
}

public static class ScriptApproval
{
    /// <summary>ファイルを読んで事実を返す。無い・読めないときは null。</summary>
    public static ScriptFacts? Inspect(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }

            using var stream = info.OpenRead();
            var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            return new ScriptFacts(path, stream.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>承認した動作(sha256 と approvedAt を書いた物)。facts が別の場所の物なら ArgumentException(別のファイルの値で承認しない)。</summary>
    public static ScriptAction Approve(ScriptAction action, ScriptFacts facts, DateTimeOffset now)
    {
        if (!string.Equals(action.Path, facts.Path, StringComparison.OrdinalIgnoreCase) || !PanelLimits.IsSha256(facts.Sha256))
        {
            throw new ArgumentException("承認する場所と、読んだファイルが違います", nameof(facts));
        }

        return action with { Sha256 = facts.Sha256, ApprovedAt = now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture) };
    }

    /// <summary>今のファイルを読み直して状態を返す(実行の直前の照合は必ずこれ)。</summary>
    public static ScriptStatus StatusOf(ScriptAction action) => StatusOf(action, Inspect);

    /// <summary>inspect で読んだ事実から状態を返す(画面の表示は、変わっていないファイルを毎回読み直さない口を渡す)。</summary>
    public static ScriptStatus StatusOf(ScriptAction action, Func<string, ScriptFacts?> inspect)
    {
        if (inspect(action.Path) is not { } facts)
        {
            return ScriptStatus.Missing;
        }

        if (!action.Approved)
        {
            return ScriptStatus.Unapproved;
        }

        return string.Equals(facts.Sha256, action.Sha256, StringComparison.OrdinalIgnoreCase) ? ScriptStatus.Approved : ScriptStatus.Changed;
    }

    /// <summary>
    /// §9.5 の起動のしかた。.ps1 は powershell.exe -NoProfile -NonInteractive -File 場所 引数…、.bat・.cmd は cmd.exe /d /c 場所、.exe は直接。
    /// powershell.exe と cmd.exe は System32 の場所で指す(スクリプトのフォルダや PATH に置かれた同じ名前の物を拾わない)。拡張子が 4 つのどれでもなければ ArgumentException。
    /// </summary>
    public static ScriptCommand CommandOf(ScriptAction action)
    {
        var dir = Path.GetDirectoryName(action.Path) ?? "";
        return Path.GetExtension(action.Path).ToLowerInvariant() switch
        {
            ".ps1" => new(SystemExe(@"WindowsPowerShell\v1.0\powershell.exe"), ["-NoProfile", "-NonInteractive", "-File", action.Path, .. action.Args], dir),
            ".bat" or ".cmd" => new(SystemExe("cmd.exe"), ["/d", "/c", action.Path], dir),
            ".exe" => new(action.Path, [.. action.Args], dir),
            _ => throw new ArgumentException("登録できない拡張子です", nameof(action)),
        };
    }

    private static string SystemExe(string relative) => Path.Combine(Environment.SystemDirectory, relative);
}
