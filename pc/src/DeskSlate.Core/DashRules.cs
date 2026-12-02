// ダッシュボードと監視の対象を登録できるかの判定(仕様書 FR-16・FR-19・§9.2・§9.6・INV-15・AC-23)。返すのは誤りの符号(null は登録できる)。
// 符号から画面の文言への写しは App が持つ。見回りは、この判定に落ちた対象を見ない(手で直した設定など)。
namespace DeskSlate.Core;

public static class MonitorRules
{
    /// <summary>
    /// 符号: bad_type・empty_host・bad_port・url_scheme・url_userinfo・empty_path・bad_max_age・bad_interval・bad_timeout・bad_threshold・too_many。最初に見つけた 1 つ。
    /// </summary>
    /// <param name="all">今の一覧(編集なら同じ Id の物を含めてよい)。渡したときだけ件数(20)を見る。</param>
    public static string? Check(MonitorDef m, IReadOnlyList<MonitorDef>? all = null)
    {
        if (all is not null && all.Count >= DashLimits.MaxMonitors && !all.Any(x => x.Id == m.Id))
        {
            return "too_many";
        }

        switch (m.Type)
        {
            case "tcp":
                if (string.IsNullOrWhiteSpace(m.Host))
                {
                    return "empty_host";
                }

                if (m.Port is not (>= 1 and <= 65535))
                {
                    return "bad_port";
                }

                break;
            case "http":
                // INV-15: http(s) だけ、URL の中の利用者名とパスワードを持たない
                if (!PanelRules.IsHttpUrl(m.Url ?? "") || !Uri.TryCreate(m.Url, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
                {
                    return "url_scheme";
                }

                if (uri.UserInfo.Length > 0)
                {
                    return "url_userinfo";
                }

                break;
            case "ping":
                if (string.IsNullOrWhiteSpace(m.Host))
                {
                    return "empty_host";
                }

                break;
            case "file":
                if (string.IsNullOrWhiteSpace(m.Path))
                {
                    return "empty_path";
                }

                // 仮決め: maxAgeSec は 10〜604800(7 日)。仕様書に範囲が無い
                if (m.MaxAgeSec is not (>= 10 and <= 604800))
                {
                    return "bad_max_age";
                }

                break;
            default:
                return "bad_type";
        }

        if (m.IntervalSec is < 10 or > 3600)
        {
            return "bad_interval";
        }

        if (m.TimeoutMs is < 500 or > 30000)
        {
            return "bad_timeout";
        }

        return m.FailThreshold is < 1 or > 10 ? "bad_threshold" : null;
    }
}

public static class DashRules
{
    /// <summary>符号: too_many_pages・too_many_tiles・unknown_kind。見つけた順に全部(ページの数 → ページごとにタイルの数 → 種類)。</summary>
    public static IReadOnlyList<string> Check(Dashboard d)
    {
        var errors = new List<string>();
        if (d.Pages.Count > DashLimits.MaxPages)
        {
            errors.Add("too_many_pages");
        }

        foreach (var p in d.Pages)
        {
            if (p.Tiles.Count > DashLimits.MaxTiles)
            {
                errors.Add("too_many_tiles");
            }

            errors.AddRange(p.Tiles.Select(CheckTile).OfType<string>());
        }

        return errors;
    }

    /// <summary>タイル 1 つ: unknown_kind。</summary>
    public static string? CheckTile(DashTileDef t) => DashLimits.Kinds.Contains(t.Kind) ? null : "unknown_kind";

    /// <summary>ページを足せるか(10 まで)。</summary>
    public static bool CanAddPage(Dashboard d) => d.Pages.Count < DashLimits.MaxPages;

    /// <summary>このページにタイルを足せるか(24 まで)。</summary>
    public static bool CanAddTile(DashPageDef p) => p.Tiles.Count < DashLimits.MaxTiles;
}
