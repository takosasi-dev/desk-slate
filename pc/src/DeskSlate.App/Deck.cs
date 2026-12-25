// 操作卓の見た目の小物: 記号の字形の一覧(Segoe Fluent Icons と Segoe MDL2 Assets の両方にある符号位置だけ。絵文字は使わない)と、短い動き。
// 動きは 120〜220 ms、意味のある所だけ(状態の灯が変わった・出てきた)。Windows の「アニメーションを表示する」が切れていれば動かさない。
// 確かめ(Smoke の --shots)は Motion.Off を立て、動きの途中を写さない。
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskSlate.Core;

namespace DeskSlate.App;

/// <summary>記号の字形。XAML からは {x:Static local:Glyphs.Panel}。</summary>
internal static class Glyphs
{
    public const string Panel = "";
    public const string Mixer = "";
    public const string Dashboard = "";
    public const string Scan = "";
    public const string Pad = "";
    public const string Usb = "";
    public const string Lan = "";
    public const string Device = "";
    public const string Warning = "";
    public const string Info = "";
    public const string Stop = "";
    public const string Check = "";
    public const string Cancel = "";
    public const string Link = "";
    public const string Settings = "";

    public const string Shield = "";
    public const string Add = "";
    public const string Rename = "";
    public const string Delete = "";
    public const string Save = "";
    public const string Browse = "";
    public const string Export = "";
    public const string Import = "";
    public const string History = "";
    public const string Open = "";
    public const string Keyboard = "";
    public const string Media = "";
    public const string Script = "";
    public const string Apps = "";
    public const string Remove = "";
    public const string Play = "";
    public const string Switch = "";
    public const string Next = "";

    public const string Undo = "";
    public const string Redo = "";

    public const string Hide ="";
    public const string Mute = "";
    public const string Camera = "";

    public const string Monitor = "";
    public const string Sensor = "";
    public const string Quake = ""; // 地図のピン(震央)
    public const string Grip = "";
    public const string Up = "";
    public const string Down = "";

    // パネルの下絵の操作: 写す・切る・貼る
    public const string Copy = "\uE8C8";
    public const string Cut = "\uE8C6";
    public const string Paste = "\uE77F";

    // ミキサーの卓: 先頭に固定・固定を外す・ほかの操作・システム音
    public const string Pin = "\uE718";
    public const string Unpin = "\uE77A";
    public const string More = "\uE712";
    public const string Bell = "\uEA8F";

    // 動作の種類の追加(文字・トグル・マルチ・ページ・音量とマイク・DeskSlate・電源)
    public const string Picture = "\uEB9F"; // 自分の画像を選ぶ
    public const string Text = "";
    public const string Toggle = "";
    public const string Layers = "";
    public const string Page = "";
    public const string Volume = "";
    public const string Power = "";

    // 音とタイマー(2026-12-24)
    public const string Sound = "\uE8D6";
    public const string Timer = "\uE916";
    public const string Close = "\uE711"; // アプリを閉じる(×)

    public const string Record = "\uE7C8"; // OBS の操作

    /// <summary>動作の一覧と、ミキサー・操作の記録の行の頭に使う字形(ボタンに出る絵は SymbolOf)。</summary>
    public static readonly IReadOnlyDictionary<string, string> PanelIcons = new Dictionary<string, string>
    {
        ["play"] = "\uE768", ["next"] = "\uE893", ["prev"] = "\uE892", ["volumeUp"] = "\uE995", ["volumeDown"] = "\uE993", ["mic"] = "\uE720",
        ["micOff"] = "\uEC54", ["folder"] = "\uE8B7", ["file"] = "\uE8A5", ["web"] = "\uE774", ["lock"] = "\uE72E", ["sleep"] = "\uE708",
    };

    /// <summary>ボタンの記号 57 個の線(24×24 の升)。端末の Glyphs.kt から書き出した docs/test-vectors/key-icons.json をそのまま描く(同じかは、端末の試験が見る)。</summary>
    internal static readonly Lazy<IReadOnlyDictionary<string, Geometry>> Symbols = new(() =>
    {
        using var file = typeof(Glyphs).Assembly.GetManifestResourceStream("key-icons.json")!;
        using var json = JsonDocument.Parse(file);
        return json.RootElement.GetProperty("icons").EnumerateObject().ToDictionary(p => p.Name, p => Shape(p.Value.GetString()!));
    });

    /// <summary>記号の名前から、端末と同じ絵。無し・知らない名前は null(記号なしで出す)。</summary>
    public static Geometry? SymbolOf(string? name) => name is not null && Symbols.Value.TryGetValue(name, out var g) ? g : null;

    /// <summary>線の書き方(M・L・Q・C・A・Z)から、凍らせた形。</summary>
    internal static Geometry Shape(string path)
    {
        var shape = Geometry.Parse(path);
        shape.Freeze();
        return shape;
    }

    /// <summary>動作の種類の字形(グリッドのボタンの隅の小さな印と、種類の選び)。</summary>
    public static string KindOf(ButtonAction action) => action switch
    {
        OpenAction => Open,
        KeysAction or KeyDialAction => Keyboard,
        ScriptAction => Script,
        TextAction => Text,
        ToggleAction => Toggle,
        MultiAction => Layers,
        PageAction => Page,
        AudioAction => Volume,
        AppAction => Panel,
        PowerAction => Power,
        MediaAction => Media,
        SoundAction => Sound,
        TimerAction => Timer,
        CloseAction => Close,
        ObsAction => Record,
        _ => Warning, // 読めない動作
    };

    /// <summary>確かめ用: 画面で使う字形の全部(名前と字形)。名前で引く字形は i: を付けて足す。</summary>
    internal static IEnumerable<(string Name, string Glyph)> All() =>
        typeof(Glyphs).GetFields().Where(f => f.IsLiteral).Select(f => (f.Name, (string)f.GetRawConstantValue()!))
            .Concat(PanelIcons.Select(p => ("i:" + p.Key, p.Value)));
}

internal static class Motion
{
    /// <summary>確かめ(写真)の間は動かさない。</summary>
    internal static bool Off { get; set; }

    internal static bool Enabled => !Off && SystemParameters.ClientAreaAnimation;

    /// <summary>今の操作がキーから来た。くり返し使うキーの操作は、待たされて見えるので動かさない。</summary>
    internal static bool Keyed => InputManager.Current.MostRecentInputDevice is KeyboardDevice;

    /// <summary>動きの曲線: 初めが速く、止まり際がなめらか(端末の OUT とほぼ同じ形)。</summary>
    internal static IEasingFunction Out { get; } = Frozen(new QuinticEase { EasingMode = EasingMode.EaseOut });

    private static QuinticEase Frozen(QuinticEase ease)
    {
        ease.Freeze();
        return ease;
    }

    /// <summary>場所を移した物: 前にあった所(今の所から from だけ離れた所)から滑ってくる(160 ms)。キーの操作では動かさない。</summary>
    public static void Slide(UIElement element, double fromX, double fromY)
    {
        if (!Enabled || Keyed)
        {
            return;
        }

        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        void Run(DependencyProperty p, double from) => shift.BeginAnimation(p, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = Out });
        Run(TranslateTransform.XProperty, fromX);
        Run(TranslateTransform.YProperty, fromY);
    }

    /// <summary>スイッチを押した: つまみが反対側から滑ってくる(ClickCheckBox が呼ぶ)。</summary>
    internal static void Flip(CheckBox box)
    {
        if (box.Template?.FindName("Knob", box) is UIElement knob)
        {
            Slide(knob, box.IsChecked == true ? -14 : 14, 0); // 14 = つまみの真ん中が動く長さ(Theme.xaml の余白と幅から)
        }
    }

    /// <summary>灯が変わったとき: 少し大きく灯ってから戻る(200 ms)。</summary>
    public static void Pulse(FrameworkElement element)
    {
        if (!Enabled)
        {
            return;
        }

        var scale = new ScaleTransform(1, 1);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;
        var grow = new DoubleAnimation(1.35, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = Out };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>出てきたとき: 下から 6px 上がりながら現れる(180 ms)。</summary>
    public static void Appear(UIElement element)
    {
        if (!Enabled)
        {
            return;
        }

        var shift = new TranslateTransform(0, 6);
        element.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = Out });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = Out });
    }
}
