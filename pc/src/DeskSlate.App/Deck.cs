// 操作卓の見た目の小物: 記号の字形の一覧(Segoe Fluent Icons と Segoe MDL2 Assets の両方にある符号位置だけ。絵文字は使わない)と、短い動き。
// 動きは 120〜220 ms、意味のある所だけ(状態の灯が変わった・出てきた)。Windows の「アニメーションを表示する」が切れていれば動かさない。
// 確かめ(Smoke の --shots)は Motion.Off を立て、動きの途中を写さない。
using System.Windows;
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

    public const string Hide ="";
    public const string Mute = "";
    public const string Camera = "";

    public const string Monitor = "";
    public const string Sensor = "";
    public const string Quake = ""; // 地図のピン(震央)
    public const string Grip = "";
    public const string Up = "";
    public const string Down = "";

    // 動作の種類の追加(文字・トグル・マルチ・ページ・音量とマイク・DeskSlate・電源)
    public const string Text = "";
    public const string Toggle = "";
    public const string Layers = "";
    public const string Page = "";
    public const string Volume = "";
    public const string Power = "";

    /// <summary>ボタンの記号 25 個(PanelLimits.Icons と同じ名前)の字形。</summary>
    public static readonly IReadOnlyDictionary<string, string> PanelIcons = new Dictionary<string, string>
    {
        ["play"] = "", ["pause"] = "", ["next"] = "", ["prev"] = "", ["volumeUp"] = "", ["volumeDown"] = "",
        ["mute"] = "", ["mic"] = "", ["folder"] = "", ["file"] = "", ["web"] = "", ["terminal"] = "",
        ["code"] = "", ["keyboard"] = "", ["camera"] = "", ["star"] = "", ["home"] = "", ["power"] = "",
        ["micOff"] = "", ["lock"] = "", ["sleep"] = "", ["pages"] = Page, ["text"] = Text, ["toggle"] = Toggle, ["layers"] = Layers,
    };

    /// <summary>記号の名前から字形。無し・知らない名前は null(記号なしで出す)。</summary>
    public static string? IconOf(string? name) => name is not null && PanelIcons.TryGetValue(name, out var g) ? g : null;

    /// <summary>動作の種類の字形(グリッドのボタンの隅の小さな印と、種類の選び)。</summary>
    public static string KindOf(ButtonAction action) => action switch
    {
        OpenAction => Open,
        KeysAction => Keyboard,
        ScriptAction => Script,
        TextAction => Text,
        ToggleAction => Toggle,
        MultiAction => Layers,
        PageAction => Page,
        AudioAction => Volume,
        AppAction => Panel,
        PowerAction => Power,
        _ => Media,
    };

    /// <summary>確かめ用: 画面で使う字形の全部(名前と字形)。ボタンの記号は i: を付けて足す。</summary>
    internal static IEnumerable<(string Name, string Glyph)> All() =>
        typeof(Glyphs).GetFields().Where(f => f.IsLiteral).Select(f => (f.Name, (string)f.GetRawConstantValue()!))
            .Concat(PanelIcons.Select(p => ("i:" + p.Key, p.Value)));
}

internal static class Motion
{
    /// <summary>確かめ(写真)の間は動かさない。</summary>
    internal static bool Off { get; set; }

    internal static bool Enabled => !Off && SystemParameters.ClientAreaAnimation;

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
        var grow = new DoubleAnimation(1.35, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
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
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }
}
