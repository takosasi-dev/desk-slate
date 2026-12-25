// キーのつまみの欄: 上へなぞる・下へなぞる・軽く押す時のキーと、よく使う組。見せて頼むだけで、保存と書きかけは PanelEditor(間に ActionFields が入る)。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class KeyDialFields : UserControl
{
    /// <summary>よく使う組(名前は KeyDial_set_ の文言)。Icon は、記号が手つかずの時に付ける物。+ と - は、配列で場所の変わらないテンキーの物。</summary>
    internal static readonly IReadOnlyList<(string Key, string Icon, KeyDialAction Action)> Sets =
    [
        ("zoom", "search", new() { Up = K("NumAdd", "ctrl"), Down = K("NumSubtract", "ctrl"), Press = K("0", "ctrl") }),
        ("side", "keyboard", new() { Up = K("Right"), Down = K("Left") }),
        ("scroll", "keyboard", new() { Up = K("Up"), Down = K("Down") }),
        ("undo", "keyboard", new() { Up = K("Y", "ctrl"), Down = K("Z", "ctrl") }),
        ("tabs", "pages", new() { Up = K("PageDown", "ctrl"), Down = K("PageUp", "ctrl") }),
    ];

    private KeyDialAction _dial = new();

    public KeyDialFields()
    {
        InitializeComponent();
        foreach (var set in Sets)
        {
            var chip = new Button { Content = SetName(set.Key), Tag = set.Key, MinWidth = 0, Margin = new Thickness(0, 0, 4, 4) };
            chip.SetResourceReference(StyleProperty, "CompactButton");
            chip.Click += (_, _) => Edited?.Invoke(set.Action, SetName(set.Key), set.Icon);
            SetChips.Children.Add(chip);
        }
    }

    /// <summary>直した。後ろの 2 つは、名前と記号の案(よく使う組を選んだ時だけ)。</summary>
    internal event Action<KeyDialAction, string?, string?>? Edited;

    /// <summary>登録できないキーを押した(誤りの符号)。</summary>
    internal event Action<string>? Refused;

    internal bool Capturing => Slots.Any(b => b.IsChecked == true);

    private ToggleButton[] Slots => [UpButton, DownButton, PressButton];

    /// <summary>キーの並びから付いた名前。よく使う組でなければ空。</summary>
    internal static string NameOf(KeyDialAction action) => Sets.FirstOrDefault(s => Same(s.Action, action)).Key is { } key ? SetName(key) : "";

    /// <summary>記号が、まだ手で選んだ物でない(無し・よく使う組が付ける物)。</summary>
    internal static bool IsOwnIcon(string? icon) => icon is null || Sets.Any(s => s.Icon == icon);

    internal void Show(KeyDialAction dial, string? error)
    {
        _dial = dial;
        foreach (var slot in Slots)
        {
            Render(slot);
        }

        FieldKit.Show(ClearPress, dial.Press is not null);
        FieldKit.ShowError(Error, error);
    }

    internal void Disarm()
    {
        foreach (var slot in Slots)
        {
            Stop(slot);
        }
    }

    private void Stop(ToggleButton slot)
    {
        if (slot.IsChecked == true)
        {
            slot.IsChecked = false;
            Render(slot);
        }
    }

    /// <summary>まだキーの無い所(上・下の順)。どちらもあれば、上。</summary>
    internal FrameworkElement Need() => _dial.Up.Key.Length > 0 && _dial.Down.Key.Length == 0 ? DownButton : UpButton;

    private static KeyStep K(string key, params string[] mods) => new() { Mods = mods, Key = key };

    private static string SetName(string key) => Strings.Get("KeyDial_set_" + key);

    // 修飾キーの並びは配列なので、record の等しさでは見分けられない
    private static bool Same(KeyDialAction a, KeyDialAction b) => (Text(a.Up), Text(a.Down), Text(a.Press)) == (Text(b.Up), Text(b.Down), Text(b.Press));

    private static string Text(KeyStep? step) => step is null ? "" : string.Join("+", PanelEditor.CapsOf(step));

    private KeyStep? At(ToggleButton slot) => slot == UpButton ? _dial.Up : slot == DownButton ? _dial.Down : _dial.Press;

    /// <summary>1 つの所の中身: 待っている間は案内、キーがあれば鍵帽、無ければ「キーを押して登録」。</summary>
    private void Render(ToggleButton slot)
    {
        var step = At(slot) is { Key.Length: > 0 } s ? s : null;
        var hint = Strings.Get(slot.IsChecked == true ? "Keys_Armed" : slot == PressButton ? "KeyDial_PressEmpty" : "Keys_Capture");
        if (step is null || slot.IsChecked == true)
        {
            slot.Content = new TextBlock { Text = hint, TextTrimming = TextTrimming.CharacterEllipsis };
        }
        else
        {
            var caps = new ItemsControl { ItemsSource = PanelEditor.CapsOf(step) };
            caps.SetResourceReference(StyleProperty, "KeyCaps");
            slot.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = caps }; // 長い組み合わせは、切らずに縮める
        }

        AutomationProperties.SetName(slot, $"{Strings.Get("KeyDial_" + slot.Tag)}: {(step is null ? hint : Text(step))}");
    }

    private void OnArmed(object sender, RoutedEventArgs e)
    {
        var slot = (ToggleButton)sender;
        foreach (var other in Slots.Where(b => b != slot))
        {
            Stop(other); // 待つのは 1 か所だけ
        }

        slot.Focus();
        Render(slot);
    }

    // 離れた所だけ止める(全部を止めると、移った先で待ち始めた所まで消える)
    private void OnLost(object sender, KeyboardFocusChangedEventArgs e) => Stop((ToggleButton)sender);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (sender is not ToggleButton { IsChecked: true } slot)
        {
            return;
        }

        e.Handled = true;
        var (step, code) = PanelEditor.StepOf(e);
        if (step is null && code is null)
        {
            return; // 修飾キーだけ: 主キーを待つ
        }

        Disarm();
        if (code is not null)
        {
            Refused?.Invoke(code);
            return;
        }

        Edited?.Invoke(slot == UpButton ? _dial with { Up = step! } : slot == DownButton ? _dial with { Down = step! } : _dial with { Press = step }, null, null);
    }

    private void OnClearPress(object sender, RoutedEventArgs e)
    {
        PressButton.Focus(); // 今押したボタンは消える
        Edited?.Invoke(_dial with { Press = null }, null, null);
    }
}
