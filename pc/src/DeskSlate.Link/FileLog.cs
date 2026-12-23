// ログのファイル deskslate-<yyyyMMdd>.log への書き込み(FR-28)。1 ファイル 5 MB で切り替え、14 日より古い物と、新しい方から足して 50 MB を超えた物を、その日の初めの行を書く時と切り替えた時に消す。書けない時は、その行をあきらめる(呼んだ側を止めない)。
// 打ち込んだ文字・バーコードの内容・クリップボードと写真の中身・トークン・秘密鍵は、呼ぶ側が渡さない(DeskSlate の INV-11)。時刻は壁時計(ログの時刻だけは壁時計でよい)。
// 決定(2026-11-25): ファイルの名前と 5 MB・14 日は、DeskSlate の仕様書に指定が無いので TabSpan と同じにした。
// TabSpan の実装(takosasi-dev/tab-span b656208)から写した(仕様書 D-2・§8.9)。コメントの FR・INV・AC・D・§ の番号は、断りが無ければ TabSpan の仕様書の物。
using System.Globalization;

namespace DeskSlate.Link;

public sealed class FileLog(string dir, DeskSlate.Core.IClock clock)
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int KeepDays = 14;

    /// <summary>残すログの合計(今の物がいっぱいになる分を入れて)。同じ行が出続けても、ディスクを埋めない。</summary>
    public const long MaxTotalBytes = 10 * MaxBytes;
    private const string Prefix = "deskslate-";

    private readonly Lock _lock = new();
    private DateOnly _cleaned; // 古い物を最後に消した日

    /// <summary>書いた行を横でも受けたいとき(コンソール・画面)。</summary>
    public event Action<string>? Written;

    public void Write(string message)
    {
        var now = clock.UtcNow.ToLocalTime();
        var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} {message}";
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(dir);
                var today = DateOnly.FromDateTime(now.DateTime);
                if (_cleaned != today)
                {
                    // 何週間も常駐するので、起動の時だけでは消えない
                    _cleaned = today;
                    DeleteOld();
                }

                var path = Path.Combine(dir, $"deskslate-{now:yyyyMMdd}.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length >= MaxBytes)
                {
                    // 切り替えた古い方は deskslate-<日付>-<時刻>.log として残す(日付で古さを判定できるように頭は同じ)
                    File.Move(path, Path.Combine(dir, $"deskslate-{now:yyyyMMdd}-{now:HHmmssfff}.log"), overwrite: true);
                    DeleteOld();
                }

                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 別のソフトが握っている・ディスクがいっぱい。ログのために見回りや接続を止めない
        }

        Written?.Invoke(line);
    }

    /// <summary>名前の日付が今日から 14 日より前のログと、多すぎる分(古い方から)を消す(14 日前の物は残す)。消せない物は、次の日にまた試す。</summary>
    public void DeleteOld()
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        var today = DateOnly.FromDateTime(clock.UtcNow.ToLocalTime().DateTime);
        var kept = new List<FileInfo>();
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles("deskslate-*.log")) // 大きさは一覧と一緒に取る(後で消えていても落ちない)
        {
            var name = Path.GetFileNameWithoutExtension(file.Name);
            if (name.Length >= Prefix.Length + 8
                && DateOnly.TryParseExact(name.AsSpan(Prefix.Length, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                if (date < today.AddDays(-KeepDays))
                {
                    TryDelete(file.FullName);
                }
                else if (name != string.Create(CultureInfo.InvariantCulture, $"{Prefix}{today:yyyyMMdd}"))
                {
                    kept.Add(file);
                }
            }
        }

        var total = MaxBytes;
        foreach (var file in kept.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            total += file.Length;
            if (total > MaxTotalBytes)
            {
                TryDelete(file.FullName);
            }
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 開かれている・読み取り専用
        }
    }
}
