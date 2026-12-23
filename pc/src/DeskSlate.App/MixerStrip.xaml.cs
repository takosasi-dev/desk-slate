// ミキサーの卓のチャンネル 1 本(全体・アプリ・マイク): 絵、名前、フェーダー、音の高さの柱、数字、消音、「…」(固定・隠す)。
// 音の口は知らない。人が動かしたら Write を出すだけで、書くのは MixerView。触っている間と触って 1 秒は、読み直した値で戻さない。
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

internal enum StripKind
{
    Master,
    App,
    Mic,
}

public partial class MixerStrip : UserControl
{
    private readonly FaderThrottle _throttle = new();
    private readonly DispatcherTimer _flush = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly StripKind _kind;
    private string _name = "";
    private bool _present = true;
    private (MixerAppRow Row, bool Present, string Sub, ImageSource? Art)? _look;
    private (int Volume, bool Muted, bool Present)? _state;
    private long _muteHeldUntil;
    private ContextMenu? _menu;

    internal MixerStrip(StripKind kind, string key)
    {
        Key = key;
        _kind = kind;
        Resources.MergedDictionaries.Add(MixerDesk.Parts);
        InitializeComponent();
        MoreButton.Visibility = kind == StripKind.App ? Visibility.Visible : Visibility.Collapsed;
        FaderRow.Visibility = Number.Visibility = kind == StripKind.Mic ? Visibility.Collapsed : Visibility.Visible;
        MicState.Visibility = kind == StripKind.Mic ? Visibility.Visible : Visibility.Collapsed;

        _flush.Tick += (_, _) => FlushVolume();
        Fader.Moved += () =>
        {
            Send(Fader.Dragging ? _throttle.Move(Volume, Clock()) : _throttle.Step(Volume, Clock()));
            _flush.IsEnabled = _throttle.Waiting;
            Update();
        };
        Fader.Dropped += () => Send(_throttle.Release(Clock()));
        RequestBringIntoView += (_, e) =>
        {
            if (Fader.Dragging || Mouse.LeftButton == MouseButtonState.Pressed)
            {
                e.Handled = true; // 押した時に卓が流れると、指した所がずれて音量が跳ぶ・押した事にならない
            }
            else if (e.TargetObject != this)
            {
                e.Handled = true; // キーで来た時は、部品でなくチャンネルを丸ごと見せる
                BringIntoView();
            }
        };
    }

    /// <summary>ms の時計。確かめは自分で進める物に差し替える。</summary>
    internal static Func<long> Clock { get; set; } = () => Environment.TickCount64;

    internal string Key { get; }

    internal int Volume => (int)Fader.Value;

    internal bool Muted => MuteKey.IsChecked == true;

    internal bool Pinned { get; private set; }

    /// <summary>引いている・押している・「…」が開いている。この間は並べ替えず、外しもしない。</summary>
    internal bool Busy => Fader.Dragging || MuteKey.IsPressed || MoreButton.IsPressed || _menu?.IsOpen == true;

    /// <summary>このチャンネルでフォーカスを受ける物(動いていないアプリはつまみを動かせないので「…」)。</summary>
    internal UIElement FirstStop => _kind == StripKind.Mic ? MuteKey : Fader.IsEnabled ? Fader : MoreButton;

    /// <summary>人が動かした(音量だけ、または消音だけ)。</summary>
    internal event Action<MixerSetMsg>? Write;

    /// <summary>「…」で固定した(真)・外した(偽)。</summary>
    internal event Action<bool>? PinChanged;

    internal event Action? HideChosen;

    /// <summary>読み直した値を見せる。present が偽なら、固定しただけの動いていないアプリ(外す・隠すだけができる)。</summary>
    /// <param name="sub">ツールチップの 2 行目(exe・出力先の名前)。</param>
    /// <param name="art">アプリの絵。無ければ記号(全体・マイク・システム音)か頭文字の丸。</param>
    internal void Show(MixerAppRow row, bool present, string sub, ImageSource? art = null)
    {
        var now = Clock();
        if (!Fader.Dragging && !_throttle.Holding(now))
        {
            Fader.Follow(row.Volume, glide: _look is not null && Motion.Enabled);
        }

        if (now >= _muteHeldUntil)
        {
            MuteKey.IsChecked = row.Muted;
        }

        var look = (row with { Volume = 0, Muted = false }, present, sub, art);
        if (look != _look)
        {
            _look = look;
            ShowLook(row, present, sub);
            ShowArt(art);
        }

        Update();
    }

    /// <summary>音量と消音のほかの見た目(名前・印・薄さ・読み上げの名前)。変わった時だけ。</summary>
    private void ShowLook(MixerAppRow row, bool present, string sub)
    {
        _name = row.Name;
        _present = present;
        Pinned = row.Pinned;
        NameText.Text = _name;
        NameText.ToolTip = sub.Length == 0 ? _name : $"{_name}\n{sub}";
        PinMark.Visibility = Pinned ? Visibility.Visible : Visibility.Collapsed;
        Fader.IsEnabled = MuteKey.IsEnabled = present;

        // 音を出していない: 名前と絵を少し薄く(TextMuted は読める濃さ)。読み上げの名前にも足す
        var quiet = !row.Active || !present;
        NameText.SetResourceReference(TextBlock.ForegroundProperty, quiet ? "TextMutedBrush" : "TextBrush");
        ArtBox.Opacity = quiet ? 0.6 : 1;
        var volume = Strings.Format("Mixer_VolumeOf", _name);
        AutomationProperties.SetName(Fader, !present ? $"{volume} ({Strings.Get("Mixer_NotRunning")})" : quiet ? $"{volume} ({Strings.Get("Mixer_Quiet")})" : volume);
        AutomationProperties.SetName(MuteKey, Strings.Format("Mixer_MuteOf", _name));
        AutomationProperties.SetName(MoreButton, Strings.Format("Mixer_MoreOf", _name));
        AutomationProperties.SetName(this, _name);
    }

    private void ShowArt(ImageSource? art)
    {
        ArtImage.Source = art;
        ArtImage.Visibility = art is null ? Visibility.Collapsed : Visibility.Visible;
        Disc.Visibility = art is null ? Visibility.Visible : Visibility.Collapsed;
        var glyph = _kind == StripKind.Master ? Glyphs.Volume : _kind == StripKind.Mic ? Glyphs.PanelIcons["mic"] : Key == MixerService.SystemKey ? Glyphs.Bell : null;
        Mark.Text = glyph ?? (_name.Length == 0 ? "" : StringInfo.GetNextTextElement(_name).ToUpperInvariant());
        Mark.SetResourceReference(TextBlock.FontFamilyProperty, glyph is null ? "UiFont" : "IconFont");
        var color = _kind == StripKind.App && glyph is null ? PanelLimits.Colors[Key.Sum(c => c) % PanelLimits.Colors.Count] : _kind == StripKind.App ? "gray" : "teal"; // 同じアプリはいつも同じ色
        Disc.Background = PanelEditor.FaceOf(color);
        Disc.BorderBrush = Mark.Foreground = PanelEditor.InkOf(color);
    }

    /// <summary>音の高さ(0〜1)。</summary>
    internal void Level(float height) => Levels.Show(height);

    /// <summary>手元の音量と消音に合う見た目(数字・溝の色・鍵の文字)。</summary>
    private void Update()
    {
        var state = (Volume, Muted, _present);
        if (state == _state)
        {
            return;
        }

        _state = state;
        Number.Text = _present ? Volume.ToString(CultureInfo.InvariantCulture) : Strings.Get("Mixer_NotRunning");
        Number.FontSize = _present ? 16 : 11;
        Number.SetResourceReference(TextBlock.FontFamilyProperty, _present ? "MonoFont" : "UiFont");
        Number.SetResourceReference(TextBlock.ForegroundProperty, Muted || !_present ? "TextMutedBrush" : "TextBrush");
        Fader.Dim = Muted || !_present;
        Levels.Opacity = _present ? 1 : 0.4;
        MuteText.Text = Strings.Get(Muted ? "Mixer_Muted" : "Mixer_Mute");
        MuteGlyph.Text = _kind == StripKind.Mic ? Glyphs.PanelIcons[Muted ? "micOff" : "mic"] : Muted ? Glyphs.Mute : Glyphs.Volume;
        if (_kind == StripKind.Mic)
        {
            MicText.Text = Strings.Get(Muted ? "Mixer_Muted" : "Mixer_MicOn");
            MicGlyph.Text = MuteGlyph.Text;
            MicLamp.SetResourceReference(Border.BackgroundProperty, Muted ? "WarningSoftBrush" : "AccentSoftBrush");
            MicLamp.SetResourceReference(Border.BorderBrushProperty, Muted ? "WarningBrush" : "AccentBrush");
            MicGlyph.SetResourceReference(TextBlock.ForegroundProperty, Muted ? "WarningBrush" : "AccentBrush");
            MicText.SetResourceReference(TextBlock.ForegroundProperty, Muted ? "WarningBrush" : "TextBrush");
        }
    }

    /// <summary>引いたまま止まった時に、ためた最後の値を書く(時計が 20 ms ごとに呼ぶ)。</summary>
    internal void FlushVolume()
    {
        Send(_throttle.Flush(Clock()));
        _flush.IsEnabled = _throttle.Waiting;
    }

    private void Send(int? volume)
    {
        if (volume is { } v)
        {
            Write?.Invoke(new MixerSetMsg(Key, Volume: v));
        }
    }

    private void OnMute(object sender, RoutedEventArgs e)
    {
        _muteHeldUntil = Clock() + FaderThrottle.GraceMs;
        Update();
        Write?.Invoke(new MixerSetMsg(Key, Muted: Muted));
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        _menu = BuildMenu();
        MixerDesk.Open(_menu, MoreButton);
    }

    /// <summary>「…」の中身。窓なしの確かめは、開かずに項目を押す。</summary>
    internal ContextMenu BuildMenu() => MixerDesk.Menu(
        (Pinned ? Glyphs.Unpin : Glyphs.Pin, Strings.Get(Pinned ? "Mixer_Unpin" : "Mixer_Pin"), true, () => PinChanged?.Invoke(!Pinned)),
        (Glyphs.Hide, Strings.Get("Mixer_Hide"), true, () => HideChosen?.Invoke()));
}

/// <summary>卓とチャンネルが共有する型紙と、「…」のメニュー。</summary>
internal static class MixerDesk
{
    /// <summary>型紙(MixerParts.xaml)。チャンネルごとに読み直さない。</summary>
    public static ResourceDictionary Parts => field ??= new ResourceDictionary { Source = new Uri("/DeskSlate.App;component/MixerParts.xaml", UriKind.Relative) };

    /// <summary>PNG を凍らせた絵に。壊れた物は null(絵なしと同じに出す)。</summary>
    public static ImageSource? Decode(byte[]? png)
    {
        if (png is null)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public static ContextMenu Menu(params ReadOnlySpan<(string Glyph, string Text, bool Enabled, Action Do)> items)
    {
        var menu = new ContextMenu { Style = (Style)Parts["DeskMenu"] };
        foreach (var (glyph, text, enabled, act) in items)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled, Icon = new TextBlock { Text = glyph, Style = (Style)Application.Current.FindResource("Icon"), FontSize = 13 } };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }

        return menu;
    }

    public static void Open(ContextMenu menu, UIElement at)
    {
        menu.PlacementTarget = at;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
