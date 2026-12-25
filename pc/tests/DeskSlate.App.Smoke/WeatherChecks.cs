// 天気の App 側の確かめと写真: 札(使う・場所を探す・名前)、種類の一覧からの道、下絵のタイル、出どころのリンク。
// 天気サービスはいつも偽(FakeWeather)で、外へは出ない。場所は作り物(見本の町 10.00, 20.00)。いつ取りに行くか・返事の読みは Core の試験が見ている。
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskSlate.Core;

namespace DeskSlate.App.Smoke;

internal static partial class Program
{
    /// <summary>偽の天気サービス: 頼まれた物を覚え、その場所(UTC+9)の今日からの作り物の予報を返す。</summary>
    private sealed class FakeWeather : IWeatherSource
    {
        private readonly List<(double Lat, double Lon)> _asked = [];

        public IReadOnlyList<(double Lat, double Lon)> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public List<(string Name, string Language)> Searched { get; } = [];

        public WeatherReply Found { get; set; } = new("{}");

        /// <summary>探す返事を、これが済むまで待たせる。</summary>
        public TaskCompletionSource? Gate { get; set; }

        public Task<WeatherReply> ForecastAsync(double lat, double lon, CancellationToken ct)
        {
            lock (_asked)
            {
                _asked.Add((lat, lon));
            }

            return Task.FromResult(new WeatherReply(Forecast()));
        }

        public async Task<WeatherReply> SearchAsync(string name, string language, CancellationToken ct)
        {
            Searched.Add((name, language));
            var found = Found;
            if (Gate is { } gate)
            {
                await gate.Task.ConfigureAwait(false);
            }

            return found;
        }

        private static string Forecast()
        {
            var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).Date;
            var hours = Enumerable.Range(0, 96).ToList();
            return JsonSerializer.Serialize(new
            {
                utc_offset_seconds = 32400,
                current = new { temperature_2m = 21.6, weather_code = 1, is_day = 1 },
                hourly = new
                {
                    time = hours.Select(h => today.AddHours(h).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)),
                    temperature_2m = hours.Select(h => 18 + (h % 7)),
                    weather_code = hours.Select(h => new[] { 0, 1, 3, 61, 80 }[h / 3 % 5]),
                    precipitation_probability = hours.Select(h => h * 3 % 100),
                },
                daily = new
                {
                    time = Enumerable.Range(0, 4).Select(d => today.AddDays(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    weather_code = new[] { 1, 61, 0, 71 },
                    temperature_2m_max = new[] { 24, 19, 22, 3 },
                    temperature_2m_min = new[] { 15, 12, 11, -4 },
                    precipitation_probability_max = new[] { 40, 90, 0, 60 },
                },
            });
        }
    }

    private const string FoundPlaces = """
        { "results": [
          { "name": "見本の町", "latitude": 10.004, "longitude": 19.996, "country": "見本の国", "admin1": "見本県" },
          { "name": "見本の町", "latitude": -12.5, "longitude": 130.25, "country": "ほかの国" },
          { "name": "見本島", "latitude": 0.5, "longitude": -0.001 } ] }
        """;

    private static DashWeather SampleWeather(string now = "partly", bool day = true, int? pop = 40, string? place = "見本の町") => new(now, day, 24, 15, pop, place,
        [new("12:00", "partly", 22, 20), new("15:00", "rain", 23, 60), new("18:00", "clear", 19, 10), new("21:00", "clear", 17, 0)],
        [new("2026-12-26", "rain", 19, 12, 90), new("2026-12-27", "clear", 22, 11, 0), new("2026-12-28", "snow", 3, -4, 60)]);

    private static void CheckWeather(AppHost host, MainView view, Fakes fakes)
    {
        var dv = view.DashboardPage;
        var card = dv.WeatherBox;
        view.ShowSection(MainView.DashboardSection);
        CheckWeatherFace();

        // 使っていない間: 一覧から足せて、オンにする道が出る。外へは出ない
        SetTiles(host, view);
        dv.AddTile("weather");
        Check(Tiles(host) is [{ Kind: "weather", Size: "wide", Unit: "°C" } t] && t.Title == Strings.Get("Kind_weather"), "足すと横長・°C で入る");
        Check(dv.PageMessageText.Text == Strings.Get("Dash_Off_weather") && dv.PageMessageGo.Content as string == Strings.Get("Dash_GoWeather"), $"オンにする道: {dv.PageMessageText.Text}");
        Click(dv.PageMessageGo);
        Check(dv.PageMessage.Visibility != Visibility.Visible && dv.Tiles[0].V is { HasWeather: false, Big: null, Lines: "無効" }, "下絵には理由の文");
        Check(dv.WeatherCredit.Visibility == Visibility.Visible, "天気のタイルのすぐ下に、出どころのリンク");
        card.SearchBox.Text = "見本";
        Await(card.SearchAsync());
        Check(card.PlaceArea.Visibility != Visibility.Visible && fakes.Weather.Searched.Count == 0 && fakes.Weather.Asked.Count == 0, "オフの間は、探せないし取りに行かない");

        // オンは確かめの後
        UiaToggle(card.WeatherCheck);
        Check(!host.Settings.Weather.Enabled && card.WeatherCheck.IsChecked == false && view.OverlayBody.Text == Strings.Get("Weather_Confirm"), "オンにする前に、何をどこへ送るかを出す");
        view.ConfirmOverlay();
        Check(host.Settings.Weather.Enabled && card.WeatherCheck.IsChecked == true && card.PlaceArea.Visibility == Visibility.Visible && card.StateText.Text == Strings.Get("Weather_State_no_place")
            && card.NameField.Visibility != Visibility.Visible, $"「表示する」でオン。場所はまだ無い: {card.StateText.Text}");
        dv.SelectTile(null);
        Check(dv.Palette.Items.Cast<DashKindRow>().Single(r => r.Kind == "weather") is { Off: true } row && row.Line == Strings.Get("Dash_Off_weatherPlace"), "種類の一覧にも、場所が無い事");

        // 探すのは押した時だけ
        card.SearchBox.Text = "見";
        Await(card.SearchAsync());
        Check(card.SearchNote.Text == Strings.Get("Weather_Short") && fakes.Weather.Searched.Count == 0, "1 文字では送らない");
        card.SearchBox.Text = "見本";
        Pump();
        Check(fakes.Weather.Searched.Count == 0, "打っただけでは送らない");
        Await(card.SearchAsync());
        Check(fakes.Weather.Searched is [("見本", "ja")] && card.SearchNote.Text == Strings.Get("Weather_NotFound"), "見つからない時の文");
        fakes.Weather.Found = new(null, "timeout");
        Click(card.SearchButton);
        Check(WaitFor(() => card.SearchNote.Text == Strings.Get("Weather_SearchFailed")) && card.SearchButton.IsEnabled, "探せなかった時の文。もう一度押せる");
        fakes.Weather.Found = new(FoundPlaces);
        fakes.Weather.Gate = new();
        card.SearchBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        Check(!card.SearchButton.IsEnabled && card.SearchNote.Text == Strings.Get("Weather_Searching"), "Enter でも探す。待つ間は重ねて押せない");
        var asked = fakes.Weather.Searched.Count;
        Await(card.SearchAsync());
        Check(fakes.Weather.Searched.Count == asked, "待っている間は、2 回目を送らない");
        card.SearchBox.Text = "見本2";
        fakes.Weather.Gate.SetResult();
        Check(WaitFor(() => card.SearchButton.IsEnabled) && card.Found.Items.Count == 0 && card.SearchNote.Text == Strings.Get("Weather_SearchNote"), "打ち替えた後に来た、前の字の返事は出さない");
        fakes.Weather.Gate = null;
        Await(card.SearchAsync());
        Layout(view);
        var rows = card.Found.Items.Cast<WeatherPlaceRow>().ToList();
        Check(rows.Select(r => (r.Name, r.Where, r.At)).SequenceEqual([("見本の町", "見本県, 見本の国", "10.00, 20.00"), ("見本の町", "ほかの国", "-12.50, 130.25"), ("見本島", "", "0.50, 0.00")]),
            $"見つかった一覧: {string.Join(" / ", rows.Select(r => r.Spoken))}");
        Check(card.FoundArea.Visibility == Visibility.Visible && FindAll<TextBlock>(card.FoundArea).Any(b => b.Text == Strings.Get("Weather_GeoNames")), "一覧のそばに GeoNames の名前");
        Check(fakes.Weather.Asked.Count == 0, "選ぶまでは、天気を取りに行かない");

        // 選ぶと取りに行き、下絵に出る
        Click(FindAll<Button>(card.Found).First());
        Check(host.Settings.Weather is { Name: "見本の町", Lat: 10, Lon: 20 } && card.FoundArea.Visibility != Visibility.Visible && card.SearchBox.Text.Length == 0 && card.NameBox.Text == "見本の町"
            && card.PlaceNote.Text == Strings.Format("Weather_PlaceNote", "10.00, 20.00"), "選ぶと場所が決まり、一覧を片付ける");
        Check(WaitFor(() =>
        {
            view.RefreshDashboard();
            return dv.Tiles[0].V.HasWeather;
        }) && fakes.Weather.Asked is [(10, 20)], "場所が決まると、すぐ 1 回だけ取りに行く");
        dv.Refresh();
        Check(card.StateText.Text == Strings.Format("Weather_State_ok", host.Dashboard.Weather.Report!.At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)), $"取れている時の文: {card.StateText.Text}");
        Layout(view);
        Check(dv.Tiles[0] is { V: { Big: "22", Unit: "°C", Weather: { Now: "partly", Hi: 24, Lo: 15, Pop: 40, Place: "見本の町", Hours.Count: 4, Days.Count: 3 } } } cell
            && cell.Status.Contains("晴れ時々くもり", StringComparison.Ordinal) && cell.Status.Contains("最高 24° 最低 15°", StringComparison.Ordinal), $"下絵の値と読み上げ: {dv.Tiles[0].Status}");
        var sky = FindAll<WeatherTile>(Item(dv, dv.Tiles[0].Id)).Single();
        Check(sky is { Visibility: Visibility.Visible, SizeName: "wide" } && sky.ActualHeight > 20 && Ink(sky) > 100, $"タイルに絵が出る({Ink(sky)} 画素)");
        var before = dv.Tiles[0].V.Weather;
        dv.Refresh();
        Check(ReferenceEquals(dv.Tiles[0].V.Weather, before), "1 秒ごとの描き直しで、同じ中身を作り直さない");
        dv.SelectTile(dv.Tiles[0].Id);
        dv.SetSize("large");
        Layout(view);
        Check(sky.SizeName == "large", "大きさを替えると、同じ部品のまま中身が変わる");
        dv.SelectTile(null);

        // 名前は自分で変えられる。空でもよい。場所は変わらないので、取り直さない
        card.NameBox.Text = "  机の町 ";
        card.CommitName();
        Check(host.Settings.Weather is { Name: "机の町", Lat: 10 } && card.NameBox.Text == "机の町", "名前を変える(前後の空白は落とす)");
        dv.Refresh();
        Check(dv.Tiles[0].V.Weather?.Place == "机の町", "下絵の名前も変わる");
        card.NameBox.Text = "";
        card.CommitName();
        dv.Refresh();
        Check(host.Settings.Weather is { Name: "", Lat: 10 } && dv.Tiles[0].V.Weather is { Place: null }, "空の名前");
        Thread.Sleep(1300);
        Check(fakes.Weather.Asked.Count == 1, "名前を変えても、取り直さない");

        // 出どころのリンク
        var opens = fakes.Opener.Opens;
        foreach (var link in new[] { card.Credit, dv.WeatherCredit })
        {
            Check(link.Content is "Weather data by Open-Meteo.com", "決まりの文");
            Click(link);
            Check(fakes.Opener.Opens == ++opens && fakes.Opener.Last is { Kind: "url", Target: "https://open-meteo.com/" }, "リンクは Open-Meteo のページを開く");
        }

        // オフはすぐ。場所は残るが、下絵からは消える
        UiaToggle(card.WeatherCheck);
        dv.Refresh();
        Check(!host.Settings.Weather.Enabled && host.Settings.Weather.Lat == 10 && card.PlaceArea.Visibility != Visibility.Visible && dv.Tiles[0].V is { HasWeather: false, Lines: "無効" }, "オフにすると、下絵から消える(場所は残る)");
        SetTiles(host, view, Tile("a", "clock"));
        Check(dv.WeatherCredit.Visibility != Visibility.Visible, "天気のタイルが無いページには、リンクを出さない");
        var log = string.Join('\n', Directory.GetFiles(Path.Combine(Path.GetDirectoryName(DeskSlate.Link.DataPaths.Resolve().Settings)!, "logs")).Select(ReadShared));
        Check(log.Contains("weather ok", StringComparison.Ordinal) && !new[] { "見本", "机の町", "10.00", "20.00" }.Any(x => log.Contains(x, StringComparison.Ordinal)), "ログに場所の名前と座標が無い");
        Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard(), Weather = new() }));
        view.Refresh();
    }

    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    /// <summary>何か描いてある画素の数。</summary>
    private static int Ink(FrameworkElement e)
    {
        var (w, h) = (Math.Max(1, (int)e.ActualWidth), Math.Max(1, (int)e.ActualHeight));
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(drawing);
        var pixels = new byte[w * h * 4];
        bmp.CopyPixels(pixels, w * 4, 0);
        return Enumerable.Range(0, w * h).Count(i => pixels[(i * 4) + 3] > 40);
    }

    /// <summary>タイルの字と絵: 今の気温の丸め、単位、読み上げの文、昼と夜、欠けた所。</summary>
    private static void CheckWeatherFace()
    {
        DashFace F(DashTileData? d) => DashFace.Of(new DashTile("x", "weather", "天気", "°C"), d, DateTime.Now);
        Check(F(new("ok", 21.6, "晴れ時々くもり", Weather: SampleWeather())) is { Big: "22", Unit: "°C", Meter: null, StateText: "", HasWeather: true } f
            && f.Lines == "晴れ時々くもり\n見本の町\n最高 24° 最低 15° 降水 40%\n12:00 晴れ時々くもり 22° 降水 20%\n15:00 雨 23° 降水 60%\n18:00 晴れ 19° 降水 10%\n21:00 晴れ 17° 降水 0%\n土 雨 最高 19° 最低 12° 降水 90%\n日 晴れ 最高 22° 最低 11° 降水 0%\n月 雪 最高 3° 最低 -4° 降水 60%",
            "天気のタイルの値と読み上げの文");
        Check(F(new("ok", -0.4, "雪", Weather: new("snow", false))) is { Big: "0", Lines: "雪", HasWeather: true }, "欠けた所は飛ばす");
        Check(F(new("unavailable", Text: "場所が決まっていません")) is { Big: null, Lines: "場所が決まっていません", HasWeather: false } && F(null).Lines == Strings.Get("Dash_Checking"), "出せない時は理由の文");
        Check(WeatherSky.Names.All(n => WeatherIcons.Of(n, true) is { Count: > 0 } && WeatherIcons.Of(n, false) is { Count: > 0 }) && WeatherIcons.Of("hail", true) is null, "空の名前の全部に絵があり、知らない名前は絵なし");
        Check(WeatherIcons.Of("clear", true) != WeatherIcons.Of("clear", false) && WeatherIcons.Of("partly", true) != WeatherIcons.Of("partly", false) && WeatherIcons.Of("rain", true) == WeatherIcons.Of("rain", false), "昼と夜で変わるのは、晴れと一部くもり");
        Check(WeatherTile.Daytime("06:00") && WeatherTile.Daytime("15:00") && !WeatherTile.Daytime("18:00") && !WeatherTile.Daytime("03:00"), "時間ごとの絵の昼と夜");
    }

    // ===== 写真 =====

    private static void WeatherShots(AppHost host, Fakes fakes, string outDir)
    {
        IconSheet(Path.Combine(outDir, "weather-icons.png"));
        foreach (var lang in new[] { "ja", "en" })
        {
            Strings.UseLanguage(lang);
            var ja = lang == "ja";
            var main = new MainWindow(host);
            var view = main.View;
            var stage = Stage(main);
            var dv = view.DashboardPage;
            var card = dv.WeatherBox;
            var place = ja ? "見本の町" : "Sampletown";
            string P(string name) => Path.Combine(outDir, $"{name}-{lang}.png");
            DashTileDef Sky(string id, string? size) => new() { Id = id, Kind = "weather", Title = Strings.Get("Kind_weather"), Unit = "°C", Size = size };
            void Put(WeatherSettings weather, params DashTileDef[] tiles)
            {
                Await(host.ApplySettingsAsync(host.Settings with { Weather = weather, Dashboard = new Dashboard { Pages = [new DashPageDef { Id = "p-sky", Name = ja ? "机" : "Desk", Tiles = tiles }] } }));
                dv.SelectTile(null);
                view.Refresh();
                WaitFor(() => host.Dashboard.LastSample is not null);
                dv.Refresh();
            }

            void Fill(params (double Temp, DashWeather Weather)[] all)
            {
                foreach (var (c, x) in dv.Tiles.Where(c => c.Kind == "weather").Zip(Enumerable.Repeat(all, 24).SelectMany(a => a)))
                {
                    c.V = DashFace.Of(new DashTile(c.WireId, "weather", c.V.Title, "°C"), new("ok", x.Temp, WeatherSky.Text(x.Weather.Now, !ja), Weather: x.Weather), DateTime.Now);
                }
            }

            var on = new WeatherSettings { Enabled = true, Name = place, Lat = 10, Lon = 20 };
            view.ShowSection(MainView.DashboardSection);

            // 札: オフ・確かめ・場所なし・見つかった・見つからない
            Put(new());
            dv.AddTile("weather");
            Shot(stage, W, null, P("weather-off-full"));
            Shot(stage, NarrowW, null, P("weather-off-narrow-full"));
            card.Ask();
            Shot(stage, W, 800, P("weather-confirm"));
            view.ConfirmOverlay();
            dv.SelectTile(null);
            fakes.Weather.Found = new(ja ? FoundPlaces : """
                { "results": [ { "name": "Sampletown", "latitude": 10, "longitude": 20, "country": "Sampleland", "admin1": "Sample Prefecture" },
                  { "name": "Sampletown with a really quite long name that goes on and on", "latitude": -12.5, "longitude": -130.25, "country": "The Other Sample Republic of Somewhere", "admin1": "Region" },
                  { "name": "Sample Island", "latitude": 0.5, "longitude": 0 } ] }
                """);
            card.SearchBox.Text = ja ? "見本" : "Sample";
            Await(card.SearchAsync());
            Shot(stage, W, null, P("weather-found-full"));
            Shot(stage, NarrowW, null, P("weather-found-narrow-full"));
            fakes.Weather.Found = new("{}");
            Await(card.SearchAsync());
            Shot(stage, W, null, P("weather-notfound-full"));

            // 3 つの大きさ
            var mild = (21.6, SampleWeather(place: place));
            Put(on, Sky("a", "small"), Sky("b", "wide"), Sky("c", "large"), Tile("d", "clock") with { Title = "" }, Tile("e", "cpu") with { Title = "CPU" });
            Fill(mild);
            Shot(stage, W, null, P("weather-sizes-full"));
            Fill(mild);
            Shot(stage, NarrowW, null, P("weather-sizes-narrow-full"));
            Fill(mild);
            Shot(stage, 1500, null, P("weather-sizes-wide-full"));
            foreach (var size in new[] { "small", "wide", "large" })
            {
                Put(on, Sky("a", size));
                Fill(mild);
                Shot(stage, W, 800, P($"weather-one-{size}"));
            }

            // 端の値: 寒い・雪・夜・欠けた所・長い名前・知らない空。タイルの多いページ
            var cold = (-28.4, new DashWeather("snow", false, -19, -32, 100, ja ? "とても長い名前を付けた場所の見本の町の三丁目" : "A place with a really long name given to it",
                [new("00:00", "snow", -28, 100), new("03:00", "thunder", -30, 100), new("06:00", "fog", -31, 100), new("09:00", "showers", -25, 100)], [new("2026-12-26", "drizzle", -19, -32, 100), new("2026-12-27", "cloudy", -11, -20, 100), new("2026-12-28", "partly", -10, -12)]));
            var bare = (8.0, new DashWeather("hail", true));
            var night = (12.0, SampleWeather("clear", day: false, pop: null, place: null) with { Days = null });
            Put(on, Sky("a", "small"), Sky("b", "small"), Sky("c", "wide"), Sky("d", "wide"), Sky("e", "large"), Sky("f", "large"), Sky("g", "small"), Sky("h", "wide"), Tile("i", "clock") with { Title = "" });
            Fill(cold, bare, cold, night, cold, night, night, bare);
            Shot(stage, W, null, P("weather-edge-full"));
            Fill(cold, bare, cold, night, cold, night, night, bare);
            Shot(stage, NarrowW, null, P("weather-edge-narrow-full"));

            // 選んだ時の欄と、札の文(取れない・待っている)
            Put(on, Sky("a", "wide"), Tile("b", "clock") with { Title = "" });
            dv.SelectTile("a");
            Fill(mild);
            card.ShowState(new("failed", null, place));
            Shot(stage, W, null, P("weather-select-full"));
            Put(new(), Tile("z", "clock"));
            Await(host.ApplySettingsAsync(host.Settings with { Dashboard = new Dashboard() }));
            view.Detach();
            main.AllowClose = true;
            main.Close();
        }

        Strings.UseLanguage("ja");
    }

    /// <summary>空の絵の全部を、大きいのと小さいので並べる。</summary>
    private static void IconSheet(string path)
    {
        var panel = new WrapPanel { Width = 960, Background = (Brush)Application.Current.FindResource("SurfaceBrush") };
        foreach (var (name, day) in WeatherSky.Names.Select(n => (n, true)).Concat([("clear", false), ("partly", false)]))
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                foreach (var (at, size) in new[] { (0.0, 96.0), (108, 32), (148, 16) })
                {
                    dc.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, at, 0));
                    dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
                    foreach (var (shape, token) in WeatherIcons.Of(name, day)!)
                    {
                        dc.DrawGeometry(null, WeatherIcons.PenOf(token, size), shape);
                    }

                    dc.Pop();
                }
            }

            panel.Children.Add(new StackPanel
            {
                Margin = new Thickness(12),
                Children = { new Image { Source = new DrawingImage(drawing), Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left }, new TextBlock { Text = day ? name : name + " (night)", Foreground = Brushes.White } },
            });
        }

        Shot(panel, 960, null, path);
    }
}
