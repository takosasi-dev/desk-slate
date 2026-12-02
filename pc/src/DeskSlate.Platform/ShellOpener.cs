// 「開く」の本物(FR-6・INV-7): OS の既定の関連付けで、動詞 open だけを使って開く。app だけに登録した引数を ArgumentList で渡す。
// url は http:// と https:// を自分でも見直す(Core の登録の判定と合わせた二重の歯止め)。起動の形を作る所(StartInfoOf)は純粋な関数。
// 例外は外へ出さず偽(launch_failed)で返す。
using System.IO;
using System.ComponentModel;
using System.Diagnostics;
using DeskSlate.Core;

namespace DeskSlate.Platform;

public sealed class ShellOpener : IShellOpener
{
    public bool Exists(string kind, string target) => kind switch
    {
        "app" or "file" => File.Exists(target),
        "folder" => Directory.Exists(target),
        _ => false,
    };

    public bool Open(OpenAction action)
    {
        if (StartInfoOf(action) is not { } info || (action.Kind != "url" && !Exists(action.Kind, action.Target)))
        {
            return false;
        }

        try
        {
            // 既に動いているプロセスに渡ったとき(ブラウザーやエクスプローラー)は null が返る。それも成功。
            Process.Start(info)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>開き方。種類が 4 つでない・対象が空・url が http か https でないなら null。</summary>
    internal static ProcessStartInfo? StartInfoOf(OpenAction action)
    {
        var known = action.Kind is "app" or "file" or "folder"
            || (action.Kind == "url" && (action.Target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || action.Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)));
        if (!known || string.IsNullOrWhiteSpace(action.Target))
        {
            return null;
        }

        var info = new ProcessStartInfo(action.Target) { UseShellExecute = true, Verb = "open" };
        if (action.Kind == "app")
        {
            foreach (var a in action.Args)
            {
                info.ArgumentList.Add(a);
            }
        }

        return info;
    }
}
