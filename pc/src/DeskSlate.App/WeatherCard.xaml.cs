// 天気の札(2026-12-25): 使う・使わない、場所を探して選ぶ、場所の名前を変える。書くのは settings.weather だけで、取りに行くのは Core の WeatherFeed。
// オンにする時は、何をどこへ送るかを見せて確かめる。場所を探すのは「探す」(か Enter)を押した時だけで、打っている間は何も送らない。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>見つかった場所の 1 行。</summary>
public sealed class WeatherPlaceRow(WeatherPlace place)
{
    internal WeatherPlace Place => place;

    public string Name => place.Name;

    /// <summary>都道府県などと国(無い物は飛ばす)。</summary>
    public string Where { get; } = string.Join(", ", new[] { place.Area, place.Country }.Where(x => x.Length > 0));

    public string At { get; } = WeatherCard.Degrees(place.Lat, place.Lon);

    public string Spoken => string.Join(", ", new[] { Name, Where, At }.Where(x => x.Length > 0)); // 同じ名前の場所を、座標でも聞き分けられるように
}

public partial class WeatherCard : UserControl
{
    private AppHost? _host;
    private Action<Confirmation> _ask = _ => { };
    private string? _drawn;
    private string? _name; // 欄に入れてある、設定の名前。同じ間は打ちかけの欄を触らない
    private int _search;   // 探した番号。遅れて来た前の返事を捨てる
    private bool _searching;

    public WeatherCard() => InitializeComponent();

    /// <summary>オンか・場所があるかが変わった(種類の一覧の文を描き直す)。</summary>
    internal event Action? Changed;

    internal void Attach(AppHost host, Action<Confirmation> ask)
    {
        _host = host;
        _ask = ask;
        ShowFound([], "");
        Refresh();
    }

    internal static string Degrees(double lat, double lon) => string.Create(CultureInfo.InvariantCulture, $"{lat:0.00}, {lon:0.00}");

    /// <summary>設定と状態で描き直す(1 秒ごとにも来る。同じなら何もしない)。</summary>
    internal void Refresh()
    {
        if (_host is not { } host)
        {
            return;
        }

        var (w, status) = (host.Settings.Weather, host.Dashboard.Weather);
        var key = string.Join('|', w.Enabled, w.Lat, w.Lon, w.Name, status.State, status.Report?.At.Ticks, Strings.Culture.Name);
        if (key == _drawn)
        {
            return;
        }

        _drawn = key;
        WeatherCheck.IsChecked = w.Enabled;
        ShowState(status);
        PlaceArea.Visibility = w.Enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!w.Enabled)
        {
            ClearSearch();
        }

        NameField.Visibility = w.Lat is null ? Visibility.Collapsed : Visibility.Visible;
        PlaceNote.Text = w is { Lat: { } lat, Lon: { } lon } ? Strings.Format("Weather_PlaceNote", Degrees(lat, lon)) : "";
        if (_name != w.Name)
        {
            _name = w.Name;
            FieldKit.Put(NameBox, w.Name);
        }
    }

    /// <summary>灯と文: 取れている = 点いた丸、使っていない = 消えた輪、場所やタイルが無い・取れない = 注意の色の丸、待っている = 灰の丸。</summary>
    internal void ShowState(WeatherStatus status)
    {
        StateText.Text = Strings.Format("Weather_State_" + status.State, status.Report?.At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "");
        var token = status.State switch { "ok" => "AccentBrush", "waiting" => "TextMutedBrush", "off" => null, _ => "WarningBrush" };
        Lamp.Fill = token is null ? null : (Brush)FindResource(token);
        Lamp.Stroke = token is null ? (Brush)FindResource("TextMutedBrush") : null;
        StateText.Foreground = (Brush)FindResource(token == "WarningBrush" ? token : "TextBrush");
    }

    // ===== 使う・使わない =====

    private void OnSwitch(object sender, RoutedEventArgs e)
    {
        var on = WeatherCheck.IsChecked == true;
        WeatherCheck.IsChecked = _host?.Settings.Weather.Enabled; // 見た目は設定で決める(オンは確かめの後)
        if (on)
        {
            Ask();
        }
        else
        {
            Save(w => w with { Enabled = false });
        }
    }

    /// <summary>オンにする時の確かめ: 何を、どこへ送るか。</summary>
    internal void Ask() =>
        _ask(new Confirmation(DashKinds.WeatherGlyph, Strings.Get("Weather_Switch"), Strings.Get("Weather_Confirm"), Strings.Get("Weather_Ok"), _ => Save(w => w with { Enabled = true }),
            Note: Strings.Get("Weather_ConfirmNote")));

    private void Save(Func<WeatherSettings, WeatherSettings> change)
    {
        if (_host is { } host)
        {
            _ = host.ApplySettingsAsync(s => s with { Weather = change(s.Weather).Normalize() });
            Refresh();
            Changed?.Invoke();
        }
    }

    // ===== 場所を探す =====

    private void OnSearch(object sender, RoutedEventArgs e) => _ = SearchAsync();

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SearchAsync();
        }
    }

    /// <summary>打ち替えたら、前の字で見つかった物は片付け、途中の返事も捨てる(送りはしない)。</summary>
    private void OnSearchText(object sender, TextChangedEventArgs e)
    {
        if (FoundArea is not null)
        {
            _search++;
            ShowFound([], "");
        }
    }

    internal async Task SearchAsync()
    {
        if (_host is not { } host || _searching)
        {
            return;
        }

        var mine = ++_search;
        _searching = true;
        SearchButton.IsEnabled = false;
        ShowFound([], Strings.Get("Weather_Searching"));
        WeatherSearch found;
        try
        {
            found = await host.Dashboard.SearchWeatherAsync(SearchBox.Text, Strings.Culture.TwoLetterISOLanguageName, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            _searching = false;
            SearchButton.IsEnabled = true;
        }

        if (mine == _search)
        {
            ShowFound(found.Places, found switch
            {
                { Reason: "short" } => Strings.Get("Weather_Short"),
                { Reason: "off" } => "",
                { Reason: not null } => Strings.Get("Weather_SearchFailed"),
                { Places.Count: 0 } => Strings.Get("Weather_NotFound"),
                _ => "",
            });
        }
    }

    private void ShowFound(IReadOnlyList<WeatherPlace> places, string note)
    {
        Found.ItemsSource = places.Select(p => new WeatherPlaceRow(p)).ToList();
        SearchNote.Text = note.Length > 0 ? note : Strings.Get(places.Count > 0 ? "Weather_Pick" : "Weather_SearchNote");
        FoundArea.Visibility = places.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (places.Count > 0)
        {
            Motion.Appear(FoundArea);
        }
    }

    private void ClearSearch()
    {
        _search++;
        FieldKit.Put(SearchBox, "");
        ShowFound([], "");
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WeatherPlaceRow row })
        {
            Pick(row.Place);
        }
    }

    /// <summary>見つかった場所にする。名前は見つかった名前から始める(後で変えられる)。</summary>
    internal void Pick(WeatherPlace place)
    {
        ClearSearch();
        Save(w => w with { Name = place.Name, Lat = place.Lat, Lon = place.Lon });
        NameBox.Focus(); // 押したボタンが消える。次に触る所へ
    }

    // ===== 場所の名前 =====

    private void OnNameLeft(object sender, RoutedEventArgs e) => CommitName();

    private void OnNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitName();
        }
    }

    /// <summary>名前を書く。空でもよい(端末に場所の名前を出さない)。場所そのものは変わらないので、取り直さない。</summary>
    internal void CommitName()
    {
        if (_host is { } host && NameBox.Text.Trim() != host.Settings.Weather.Name)
        {
            _drawn = _name = null; // 前後の空白や長すぎる分を落とした形に、欄をそろえる
            Save(w => w with { Name = NameBox.Text });
        }
    }

    private void OnCredit(object sender, RoutedEventArgs e) => _host?.OpenWeatherSite();
}
