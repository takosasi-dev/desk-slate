// OBS の WebSocket のパスワードを、Windows の守り(DPAPI。この PC のこの利用者だけが戻せる)に通して設定に入れる形にする。
// 戻せない物(別の PC へ写した設定・壊れた字)は null。平文も守った中身も、例外の文やログに出さない。
using System.Security.Cryptography;
using System.Text;

namespace DeskSlate.Platform;

public static class ObsPassword
{
    // ほかのアプリの守った物と取り違えないための印(秘密ではない)
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("DeskSlate.Obs");

    /// <summary>設定に入れる base64。空なら空。</summary>
    public static string Protect(string plain) =>
        plain.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Purpose, DataProtectionScope.CurrentUser));

    /// <summary>平文に戻す。戻せなければ null。</summary>
    public static string? Unprotect(string stored)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Purpose, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
