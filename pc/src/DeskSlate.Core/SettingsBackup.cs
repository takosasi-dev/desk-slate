// 設定の控え: 設定ファイルの隣の backup\ に、settings.json と同じ形のまま 10 個まで残す。取る時・消す順・戻す物の決めを持ち、いつ呼ぶかは App が決める。
// 戻すのは作った物(パネル・ダッシュボード・監視・プリセット・読み取りとパッドの好み)だけ。許可・非常停止・つなぎ方は今のまま、スクリプトは未承認にする。
// 控えを読めない・書けない時も例外を出さない(ログに 1 行だけ残して、本体は動き続ける)。
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskSlate.Core;

/// <summary>控えの中身の数。</summary>
public sealed record BackupCounts(int Pages, int Buttons, int Presets, int Monitors, int Tiles);

/// <summary>控え 1 つ(設定の画面の一覧)。</summary>
/// <param name="Name">ファイルの名前(Read に渡す)。</param>
/// <param name="Counts">中身の数。読めない控えは null。</param>
public sealed record BackupInfo(string Name, DateTimeOffset At, long Bytes, BackupCounts? Counts);

public sealed partial class SettingsBackup(string settingsPath, IClock clock, Action<string> log)
{
    public const int Keep = 10;

    /// <summary>起動した時に、いちばん新しい控えからこれだけたっていたら取る。</summary>
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    private const string Stamp = "yyyyMMdd-HHmmss";

    private readonly Lock _lock = new();
    private readonly string _dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "backup");

    /// <summary>新しい順の一覧。中身も読むので、UI のスレッドから呼ばない。</summary>
    public IReadOnlyList<BackupInfo> List()
    {
        lock (_lock)
        {
            return [.. Names().Select(n => new BackupInfo(n, AtOf(n)!.Value, SizeOf(n), Read(n) is { } s ? CountsOf(s) : null))];
        }
    }

    /// <summary>控えを読む。名前の形が違う・無い・壊れている・ほかのアプリが開いている時は null。</summary>
    public Settings? Read(string name)
    {
        try
        {
            return AtOf(name) is null ? null : JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(_dir, name)), SettingsStore.Options)?.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// 起動した時に呼ぶ: いちばん新しい控えから 1 日以上たったか、アプリの版が変わっていて、中身がその控えと違えば取る。
    /// 設定ファイルが無い間(初めての起動と、壊れた物を除けて既定値で始めた時)は、残す中身が無いので取らない。
    /// </summary>
    public void TakeAtStart(Settings now, string version)
    {
        lock (_lock)
        {
            if (!File.Exists(settingsPath))
            {
                return;
            }

            var newest = Names().Find(n => AtOf(n) <= clock.UtcNow); // 先の日付の控え(時計が進んでいた間に取った物)とは比べない
            var sameVersion = Text("version.txt") == version;
            if (sameVersion && newest is not null && clock.UtcNow - AtOf(newest) < Every)
            {
                return;
            }

            if (Take(now) is not null && !sameVersion)
            {
                Write("version.txt", version);
            }
        }
    }

    /// <summary>今の設定を控えに取り、その名前を返す。同じ中身の控えがあれば書かずにそれを返す(戻す・元に戻すをくり返しても、古い控えを押し出さない)。書けなければ null。</summary>
    public string? Take(Settings now)
    {
        var json = Json(now);
        lock (_lock)
        {
            var names = Names();
            if (names.Find(n => Text(n) == json) is { } same)
            {
                return same;
            }

            string name;
            var at = clock.UtcNow;
            while (names.Contains(name = $"settings-{at.ToLocalTime().ToString(Stamp, CultureInfo.InvariantCulture)}.json"))
            {
                at += TimeSpan.FromSeconds(1); // 名前は秒まで。同じ秒の 2 つ目は 1 秒後にする
            }

            if (!Write(name, json))
            {
                return null;
            }

            foreach (var old in Names().Where(n => n != name).Skip(Keep - 1)) // 時計が遅れていて日付がいちばん古くても、取ったばかりの物は消さない
            {
                Delete(old);
            }

            return name;
        }
    }

    // つまみで下げて返していない分は書かない(戻す時に使わないのに、鳴らしていたアプリの名前が残る。寄せたまま落ちた後の起動は、返すより先に控えを取る)
    private static string Json(Settings s) => SettingsStore.Serialize(s with { MixerOwed = null });

    /// <summary>
    /// 控えに戻した後の設定。戻すのは作った物と、読み取り・パッドの好みだけ。ここに書いていない項目は全部、今のまま残す
    /// (非常停止・許可・入力を送らないアプリ・つなぎ方・機能の入切・自動起動が、控えのせいで緩まない)。Settings に項目を足したら、SettingsBackupTests がどちらにするかを聞く。
    /// </summary>
    public static Settings Restore(Settings now, Settings then) => now with
    {
        Panel = Unapproved(then.Panel),
        Dashboard = then.Dashboard,
        Monitors = then.Monitors,
        MixerPinned = then.MixerPinned,
        MixerHidden = then.MixerHidden,
        MixerPresets = then.MixerPresets,
        MixerCurrentPreset = "", // 「今のプリセット」には今の音量が書き戻される(MixerService)。戻したばかりの中身が 1 秒で消えないよう、印は外す
        ScanMode = then.ScanMode,
        ScanSuffix = then.ScanSuffix,
        ScanKeyIntervalMs = then.ScanKeyIntervalMs,
        PhotoToClipboard = then.PhotoToClipboard,
        PadSpeed = then.PadSpeed,
        PadScrollInvert = then.PadScrollInvert,
    };

    // 読めない動作(新しい版の種類)は元の JSON のまま残り、WithoutApprovals が届かない。並び全体を文字にして、その中の承認も消す(後の版で読めるようになった時に、承認が生き返らない)
    private static Panel Unapproved(Panel panel) =>
        JsonSerializer.Deserialize<Panel>(Approval().Replace(JsonSerializer.Serialize(panel.WithoutApprovals(), SettingsStore.Options), "\"$1\":\"\""), SettingsStore.Options)!;

    [GeneratedRegex("\"(sha256|approvedAt)\"\\s*:\\s*\"[^\"]*\"")]
    private static partial Regex Approval();

    private static BackupCounts CountsOf(Settings s) =>
        new(s.Panel.Pages.Count, s.Panel.Pages.Sum(p => p.Buttons.Count), s.MixerPresets.Count, s.Monitors.Count, s.Dashboard.Pages.Sum(p => p.Tiles.Count));

    /// <summary>控えの名前から時刻を引く。自分の名前の形(settings-yyyyMMdd-HHmmss.json)でなければ null。</summary>
    private static DateTimeOffset? AtOf(string name) =>
        name.Length == Stamp.Length + 14 && name.StartsWith("settings-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)
        && DateTimeOffset.TryParseExact(name.AsSpan(9, Stamp.Length), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? at : null;

    /// <summary>自分の控えの名前(新しい順)。フォルダの中のほかのファイルは数えず、消さない。</summary>
    private List<string> Names()
    {
        try
        {
            return Directory.Exists(_dir)
                ? [.. Directory.EnumerateFiles(_dir).Select(p => Path.GetFileName(p)).Where(n => AtOf(n) is not null).OrderDescending(StringComparer.Ordinal)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string? Text(string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(_dir, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private long SizeOf(string name)
    {
        var file = new FileInfo(Path.Combine(_dir, name));
        return file.Exists ? file.Length : 0;
    }

    private bool Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        try
        {
            AtomicFile.Write(path, Encoding.UTF8.GetBytes(text));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"設定の控えを書けない: {ex.GetType().Name}");
            if (File.Exists(path + ".tmp"))
            {
                Delete(name + ".tmp"); // 名前が毎回違うので、放っておくと書きかけが溜まる
            }

            return false;
        }
    }

    private void Delete(string name)
    {
        try
        {
            File.Delete(Path.Combine(_dir, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"設定の控えを消せない: {ex.GetType().Name}");
        }
    }
}
