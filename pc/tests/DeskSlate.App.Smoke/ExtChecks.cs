// 外部タイル(追補1)の App 側の確かめと写真: 本物の見張り(ExtTileWatcher)が一時フォルダの口を読み、「外部タイル」の画面に出るまで。
// 口のフォルダは DESKSLATE_DATA_DIR の下の ext だけ(本物の %APPDATA%\DeskSlate\ext には触らない)。開くボタンは偽の口が受ける。
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>1 枚のファイル。age = 更新してからの時間。</summary>
    private static string ExtJson(string title, TimeSpan age, int ttlSec, params object[] tiles) => JsonSerializer.Serialize(new
    {
        schema = 1,
        title,
        updatedAt = (DateTimeOffset.Now - age).ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
        ttlSec,
        tiles,
    });

    /// <summary>書き方のとおりに置く(同じフォルダの一時ファイルから、名前を変えて置き換える)。</summary>
    private static void PutExt(AppHost host, string source, string json)
    {
        var temp = Path.Combine(host.ExtFolder, source + ".tmp");
        File.WriteAllText(temp, json);
        File.Move(temp, Path.Combine(host.ExtFolder, source + ".json"), overwrite: true);
    }

    private static void ClearExt(AppHost host)
    {
        foreach (var f in Directory.Exists(host.ExtFolder) ? Directory.GetFiles(host.ExtFolder) : [])
        {
            File.Delete(f);
        }
    }

    /// <summary>フォルダと一緒に、読んだ物の覚えも空にする(オンのまま消すと、「ファイルがありません」の行が次の写真に残る)。</summary>
    private static void ResetExt(AppHost host)
    {
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Ext = false } }));
        WaitFor(() => host.Ext.Rows(DateTimeOffset.UtcNow).Count == 0);
        ClearExt(host);
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Ext = true } }));
    }

    /// <summary>画面に出ている行(覚えを読み直してから)。</summary>
    private static List<ExtRow> ExtRows(DashboardView dv)
    {
        dv.ExtPage.Refresh();
        return [.. dv.ExtPage.Rows.Items.Cast<ExtRow>()];
    }

    /// <summary>追補1 の FR-1・FR-8・§9.3・INV-1・INV-4: 切り替え・空・OK・形が合わない・古い・多すぎ・読めない・消えた・オフ・開くボタン。</summary>
    private static void CheckExt(AppHost host, MainView view, Fakes fakes)
    {
        var dv = view.DashboardPage;
        var page = dv.ExtPage;
        view.ShowSection(MainView.DashboardSection);
        Check(dv.PagesArea.Visibility == Visibility.Visible && page.Visibility != Visibility.Visible, "ダッシュボードは「ページとタイル」から始まる");
        dv.ShowTab(ext: true);
        Check(dv.PagesArea.Visibility != Visibility.Visible && page.Visibility == Visibility.Visible, "上の切り替えで「外部タイル」が出る(左の案内は 8 つのまま)");
        Check(Directory.Exists(host.ExtFolder) && Path.GetFileName(host.ExtFolder) == "ext" && host.Settings.Features.Ext && page.UseCheck.IsChecked == true, "FR-1: 起動で口のフォルダを作る、既定はオン");
        Check(ExtRows(dv).Count == 0 && page.EmptyText.Text == Strings.Get("Ext_None") && page.EmptyPanel.Visibility == Visibility.Visible && page.Heads.Visibility != Visibility.Visible,
            "何も無い時の文");

        // OK: 名前・題・読んだ時刻・残り・数。題はマークアップに見えても文字のまま(INV-4)
        const string Markup = "<b>OBS</b>[x](a:b)";
        PutExt(host, "obs", ExtJson(Markup, TimeSpan.Zero, 120, new { id = "rec", title = "録画", text = "録画中", state = "ok" }, new { id = "fps", title = "FPS", value = 59.9 }));
        Check(WaitFor(() => ExtRows(dv) is [{ V.Look: "ok" }]), "置くと、起動し直さなくても表に出る");
        var row = ExtRows(dv)[0];
        Check(row.Name == "obs" && row.V.Title == Markup && row.V.Tiles == "2" && row.V.Result == "OK" && row.V.Note.Length == 0
            && row.V.ReadAt == host.Ext.Rows(DateTimeOffset.UtcNow)[0].ReadAt!.Value.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            && page.Heads.Visibility == Visibility.Visible && page.EmptyPanel.Visibility != Visibility.Visible, $"表の行: {row.Name} {row.V}");
        page.Measure(new Size(700, 900));
        page.Arrange(new Rect(0, 0, 700, 900));
        page.UpdateLayout();
        var texts = FindAll<TextBlock>(page.Rows).ToList();
        Check(texts.Any(t => t.Text == Markup) && texts.All(t => t.Inlines.All(i => i is Run)), "INV-4: 題は文字のまま(書式も行き先も作らない)");
        Check(ExtTilesView.LeftText(TimeSpan.FromSeconds(99.2)) == Strings.Format("Ext_LeftMinutes", 1, 40) && ExtTilesView.LeftText(TimeSpan.FromSeconds(0.4)) == Strings.Format("Ext_LeftSeconds", 1)
            && ExtTilesView.LeftText(TimeSpan.FromHours(23.5)) == Strings.Format("Ext_LeftHours", 23, 30) && ExtTilesView.LeftText(TimeSpan.FromHours(24)) == Strings.Format("Ext_LeftHours", 24, 0),
            "古くなるまでの残り: 秒・分と秒・時間と分");
        var left = row.V.Left;
        Check(WaitFor(() => ExtRows(dv)[0].V.Left != left) && ReferenceEquals(ExtRows(dv)[0], row), "残りは 1 秒ごとに文字だけが変わる(行は作り直さない)");

        // 通らない物に置き換わった: 理由と項目、前の中身を出している間はその事も
        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = "録画" }, new { id = "fps", title = "FPS", value = "たくさん" }));
        Check(WaitFor(() => ExtRows(dv) is [{ V.Look: "bad" }]) && ExtRows(dv)[0].V is { Tiles: "2", Title: Markup } bad && bad.Result == Strings.Format("Ext_Result_bad_field", "tiles[1].value")
            && bad.Note == Strings.Get("Ext_UsingPrevious"), $"形が合わない: {ExtRows(dv)[0].V}");
        foreach (var (name, text, reason) in new[]
        {
            ("json", "{ \"schema\": 1,", "bad_json"), ("schema", "{ \"schema\": 2 }", "bad_schema"), ("time", ExtJson("x", TimeSpan.FromHours(-1), 60), "bad_time"),
            ("large", ExtJson(new string('x', 70_000), TimeSpan.Zero, 60), "too_large"), ("old", ExtJson("古い", TimeSpan.FromHours(1), 60, new { id = "a", title = "A", value = 1 }), "stale"),
        })
        {
            PutExt(host, name, text);
            Check(WaitFor(() => ExtRows(dv).Any(r => r.Name == name && r.V.Result == Strings.Get("Ext_Result_" + reason))),
                $"結果の文 {reason}: {ExtRows(dv).FirstOrDefault(r => r.Name == name)?.V}");
        }

        Check(ExtRows(dv).Single(r => r.Name == "old").V is { Left: "—", Tiles: "0", Title: "古い", Look: "wait" }, "古くなった物は残りが — でタイルが 0");
        File.Delete(Path.Combine(host.ExtFolder, "old.json"));
        Check(WaitFor(() => ExtRows(dv).Single(r => r.Name == "old").V.Result == Strings.Get("Ext_Result_missing")), "消したら「ファイルがありません」");

        // 読めない(ほかのプログラムが開いたまま)・多すぎ
        ClearExt(host);
        PutExt(host, "locked", ExtJson("x", TimeSpan.Zero, 60));
        using (Hold(Path.Combine(host.ExtFolder, "locked.json")))
        {
            for (var i = 0; i < ExtTileStore.UnreadableAfter; i++)
            {
                host.Ext.Fail("locked"); // 見張りの 5 秒ごとの失敗を先に積む
            }

            Check(ExtRows(dv).Single(r => r.Name == "locked").V.Result == Strings.Get("Ext_Result_unreadable"), "開けないままなら「読めません」");
        }

        for (var i = 0; i < 40; i++)
        {
            PutExt(host, $"tool-{i:00}", ExtJson("T", TimeSpan.Zero, 600));
        }

        // 置いている途中にも見回りが来るので、41 個を数え終えるまで待つ
        var unlisted = (41 - (2 * ExtLimits.MaxSources)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Check(WaitFor(() => ExtRows(dv).Count(r => r.V.Result == Strings.Get("Ext_Result_too_many")) == ExtLimits.MaxSources && page.UnlistedText.Text.Contains(unlisted, StringComparison.Ordinal))
            && page.UnlistedText.Visibility == Visibility.Visible,
            $"17 個目からは「多すぎるため読んでいません」、33 個目からは数だけ: {page.UnlistedText.Text}");

        // オフとオン。読んだ直後(次の見回りは 5 秒先)に切って、見回りを待たない事を時間で見る
        PutExt(host, "tool-00", ExtJson("置き換え", TimeSpan.Zero, 600, new { id = "a", title = "A" }));
        Check(WaitFor(() => ExtRows(dv).Single(r => r.Name == "tool-00").V.Title == "置き換え"), "置き換えると、表の題も変わる");
        var off = System.Diagnostics.Stopwatch.StartNew();
        page.UseCheck.IsChecked = false;
        page.UseCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var store = new SettingsStore(DeskSlate.Link.DataPaths.Resolve().Settings, SystemClock.Instance).Load().Settings;
        Check(!host.Settings.Features.Ext && !store.Features.Ext && ExtRows(dv).Count == 0 && page.EmptyText.Text == Strings.Get("Ext_Off"), "スイッチを切ると features.ext が偽になり、表は消える");
        Check(WaitFor(() => host.Ext.Rows(DateTimeOffset.UtcNow).Count == 0) && off.Elapsed < TimeSpan.FromSeconds(3), $"切ったら、次の見回りを待たずに読むのをやめて覚えを捨てる: {off.ElapsedMilliseconds} ms");
        ClearExt(host);
        page.UseCheck.IsChecked = true;
        page.UseCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = "録画" }));
        Check(host.Settings.Features.Ext && WaitFor(() => ExtRows(dv) is [{ Name: "obs", V.Look: "ok" }]), "オンに戻すと読み直す");

        // 開くのは決まった 2 か所だけ(INV-1)
        var opens = fakes.Opener.Opens;
        Click(page.FolderButton);
        Check(fakes.Opener.Opens == opens + 1 && fakes.Opener.Last is { Kind: "folder" } f && f.Target == host.ExtFolder, "「フォルダを開く」は口のフォルダ");
        Click(page.GuideButton);
        Check(fakes.Opener.Last is { Kind: "file" } g && g.Target == AppHost.ExtGuide && g.Target.EndsWith(@"\docs\ext-tiles.md", StringComparison.Ordinal) && page.Message.Visibility != Visibility.Visible,
            "「書き方を開く」は配布物の docs\\ext-tiles.md");
        fakes.Opener.Result = false;
        Click(page.GuideButton);
        Check(fakes.Opener.Last is { Kind: "folder" } d && AppHost.ExtGuide.StartsWith(d.Target, StringComparison.Ordinal) && page.MessageText.Text == Strings.Get("Ext_GuideNotOpened"),
            ".md を開くアプリが無ければ入っているフォルダ、それも駄目なら文を出す");
        Click(page.FolderButton);
        Check(page.MessageText.Text == Strings.Get("Ext_FolderNotOpened"), "フォルダを開けなければ文を出す");
        fakes.Opener.Result = true;
        Click(page.FolderButton);
        Check(page.Message.Visibility != Visibility.Visible, "開けたら文を消す");

        ClearExt(host);
        dv.ShowTab(ext: false);
        Check(dv.PagesArea.Visibility == Visibility.Visible && page.Visibility != Visibility.Visible, "「ページとタイル」に戻る");
    }

    /// <summary>「外部タイル」の画面の写真: 空・いろいろな結果・多すぎ・オフ。</summary>
    private static void ExtShots(AppHost host, Fakes fakes, string lang, string outDir)
    {
        var main = new MainWindow(host);
        var view = main.View;
        var stage = Stage(main);
        var dv = view.DashboardPage;
        string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
        ResetExt(host);
        view.ShowSection(MainView.DashboardSection);
        dv.ShowTab(ext: true);
        Check(ExtRows(dv).Count == 0, "空の写真には、行が 1 つも無い");
        Shot(stage, W, 800, P("ext-empty"));
        Shot(stage, NarrowW, 800, P("ext-empty-narrow"));

        var ja = lang == "ja";
        PutExt(host, "obs", ExtJson("OBS", TimeSpan.FromSeconds(20), 120, new { id = "rec", title = ja ? "録画" : "Recording", text = ja ? "録画中" : "On" }, new { id = "fps", title = "FPS", value = 60 }, new { id = "drop", title = "Drop", value = 0.2, unit = "%" }));
        PutExt(host, "backup", ExtJson(ja ? "夜のバックアップ" : "Nightly backup", TimeSpan.FromHours(2), 86400, new { id = "last", title = ja ? "前回" : "Last", text = ja ? "成功" : "Done" }));
        PutExt(host, "specstatus", ExtJson(ja ? "仕様書の進み" : "Spec progress", TimeSpan.FromHours(3), 600, new { id = "a", title = "A", value = 1 }));
        PutExt(host, "print-queue-of-the-office-3f-1", ExtJson(ja ? "三階の印刷の待ち行列と紙の残り" : "Third floor queue", TimeSpan.Zero, 60, new { id = "n", title = "N", value = 3 }));
        PutExt(host, "weather", """{ "schema": 1, "title": "x", "updatedAt": "2026-12-22T10:00:00+09:00", "ttlSec": 60, "tiles": [ { "id": "a", "title": "A" }, { "id": "b", "title": "B" }, { "id": "c", "title": "C", "value": "12" } ] }""");
        PutExt(host, "broken", "{ \"schema\": 1, ");
        PutExt(host, "future", ExtJson("Future", TimeSpan.FromHours(-2), 60));
        PutExt(host, "huge", ExtJson(new string('x', 70_000), TimeSpan.Zero, 60));
        PutExt(host, "next", "{ \"schema\": 2 }");
        // 作った時から、ほかのプログラムが開いたまま
        using (new FileStream(Path.Combine(host.ExtFolder, "locked.json"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            WaitFor(() => ExtRows(dv).Count == 10);
            for (var i = 0; i < ExtTileStore.UnreadableAfter; i++)
            {
                host.Ext.Fail("locked"); // 見張りの 5 秒ごとの失敗を先に積む
            }

            dv.ExtPage.Refresh();
            Shot(stage, W, null, P("ext-results-full"));
            Shot(stage, NarrowW, null, P("ext-results-narrow-full"));
        }

        PutExt(host, "obs", ExtJson("OBS", TimeSpan.Zero, 120, new { id = "rec", title = "A" }, new { id = "fps", title = new string('長', 40) }));
        File.Delete(Path.Combine(host.ExtFolder, "backup.json"));
        for (var i = 0; i < 30; i++)
        {
            PutExt(host, $"tool-{i:00}", ExtJson("Tool", TimeSpan.Zero, 600, new { id = "n", title = "N", value = i }));
        }

        WaitFor(() => ExtRows(dv).Any(r => r.V.Look == "wait" && r.Name.StartsWith("tool", StringComparison.Ordinal)));
        Shot(stage, W, null, P("ext-many-full"));
        Shot(stage, NarrowW, null, P("ext-many-narrow-full"));
        Await(host.ApplySettingsAsync(host.Settings with { Features = host.Settings.Features with { Ext = false } }));
        fakes.Opener.Result = false;
        Click(dv.ExtPage.FolderButton);
        Shot(stage, NarrowW, 800, P("ext-off-narrow"));
        fakes.Opener.Result = true;
        ResetExt(host);
        view.Detach();
        main.AllowClose = true;
        main.Close();
    }
}
