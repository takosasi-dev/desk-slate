// エクスプローラーの物を落とせる所の印: 落とせる物が上に来ている間だけ、落とすとどうなるかを札で重ねる(「記号にする」など)。
// 画像のファイル 1 つを受ける所(右の欄の鍵・記号の欄)は Take で付ける。下絵は、落ちる所がマスごとに違うので自分で出す(PanelCanvas)。
using System.Windows;
using System.Windows.Controls;

namespace DeskSlate.App;

public sealed class DropMark : Border
{
    private readonly TextBlock _text = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Text = Strings.Get("Drop_AsSymbol") };

    public DropMark()
    {
        (Visibility, IsHitTestVisible) = (Visibility.Collapsed, false);
        (Padding, CornerRadius, BorderThickness) = (new Thickness(12, 5, 12, 6), new CornerRadius(14), new Thickness(1.5));
        (HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(BorderBrushProperty, "AccentBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        Child = _text;
    }

    public string Text
    {
        get => _text.Text;
        set => _text.Text = value;
    }

    /// <summary>at を、画像のファイル 1 つを落とせる所にする。</summary>
    internal static void Take(UIElement at, DropMark mark, Action<string> use)
    {
        void Over(object sender, DragEventArgs e)
        {
            var ok = PanelEditor.PictureIn(e.Data) is not null;
            FieldKit.Show(mark, ok);
            e.Effects = ok ? EffectOf(e) : DragDropEffects.None;
            e.Handled = true;
        }

        at.AllowDrop = true;
        at.DragEnter += Over;
        at.DragOver += Over;
        at.DragLeave += (_, _) => FieldKit.Show(mark, false);
        at.Drop += (_, e) =>
        {
            e.Handled = true;
            FieldKit.Show(mark, false);
            if (PanelEditor.PictureIn(e.Data) is { } path)
            {
                use(path);
            }
        };
    }

    /// <summary>落とす元のファイルには触らないので、できれば「リンク」、だめなら「コピー」の矢印を出す。</summary>
    internal static DragDropEffects EffectOf(DragEventArgs e) => e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
}
