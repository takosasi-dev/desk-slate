// PC 側のデータの置き場(設定・identity・台帳と、ログ)を決める。環境変数 DESKSLATE_DATA_DIR があれば両方をその下に置き換える。
// TabSpan の実装(takosasi-dev/tab-span b656208)から写した(仕様書 D-2・§8.9)。コメントの FR・INV・AC・D・§ の番号は、断りが無ければ TabSpan の仕様書の物。
namespace DeskSlate.Link;

public sealed record DataPaths(string DataDir, string LogDir)
{
    public const string OverrideVariable = "DESKSLATE_DATA_DIR";

    public string Settings => Path.Combine(DataDir, "settings.json");

    public string Identity => Path.Combine(DataDir, "identity.bin");

    public string Devices => Path.Combine(DataDir, "devices.json");

    /// <summary>ボタンに出す自分の画像の置き場(DeskSlate で足した物)。</summary>
    public string Icons => Path.Combine(DataDir, "icons");

    /// <summary>既定は %APPDATA%\DeskSlate と %LOCALAPPDATA%\DeskSlate\logs。DESKSLATE_DATA_DIR があれば &lt;dir&gt; と &lt;dir&gt;\logs。</summary>
    public static DataPaths Resolve()
    {
        var dir = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            return new DataPaths(dir, Path.Combine(dir, "logs"));
        }

        return new DataPaths(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskSlate"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskSlate", "logs"));
    }
}
