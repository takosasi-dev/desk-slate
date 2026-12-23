// アプリの寿命の間回す輪(値の取得・監視・地震・外部タイル・ミキサー・adb の見回り)の受け皿。分かっている失敗(つながらない・読めない)は、それぞれの輪の中で受ける。
// ここで受けるのは思わぬ例外だけ: ログに残して、少し後にやり直す。止まったままだと、アプリを起動し直すまで、値や接続が黙って死ぬ。
using System.Diagnostics;
using System.Reflection;

namespace DeskSlate.Core;

public static class Loops
{
    /// <summary>止まってからやり直すまで。</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(10);

    /// <summary>loop を、自分で終わるか ct が取り消されるまで回す。例外は外へ出さない(ほかの輪と、終了の片付けを止めない)。</summary>
    public static async Task KeepAsync(string name, Func<CancellationToken, Task> loop, Action<string> log, CancellationToken ct, TimeSpan? again = null)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await loop(ct).ConfigureAwait(false);
                return;
            }
#pragma warning disable CA1031 // 何が起きるか分からない物を受ける所。型と場所をログに残す
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                log($"{name}が止まったので、やり直す: {Describe(ex)}");
            }

            await Task.Delay(again ?? Again, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>ログに書く例外: 型と、起きた所(近い方から 8 つ)だけ。文は書かない(打ち込んだ文字やファイルの場所が入り得る。INV-11)。</summary>
    public static string Describe(Exception ex)
    {
        var root = ex.GetBaseException();
        var where = new StackTrace(root).GetFrames().Select(f => f.GetMethod()).OfType<MethodBase>().Take(8).Select(m => $"{m.DeclaringType?.Name}.{m.Name}");
        return $"{(ReferenceEquals(root, ex) ? "" : ex.GetType().Name + " <- ")}{root.GetType().Name} ({string.Join(" < ", where)})";
    }
}
