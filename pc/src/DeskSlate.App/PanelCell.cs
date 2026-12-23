// 下絵の 1 マス(行と列は動かず、中身だけが替わる。作り直すと、押している最中のマスが木から外れる)と、そこへ入れるボタン 1 つ、使えるキーの 1 組。
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;

namespace DeskSlate.App;

/// <summary>下絵の 1 マス。中身だけが替わる。</summary>
public sealed class PanelCell(int row, int col) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public int Row => row;

    public int Col => col;

    /// <summary>このマスのボタン(空なら null)。</summary>
    public string? Id { get; internal set; }

    /// <summary>置き場所(枠の中の px)。</summary>
    public Rect Box { get; internal set => Set(ref field, value); }

    /// <summary>端末での升の広さ(dp)。</summary>
    public Size Dp { get; internal set => Set(ref field, value); } = Size.Empty;

    public KeyLook? Look
    {
        get;
        internal set
        {
            if (Set(ref field, value))
            {
                PropertyChanged?.Invoke(this, new(nameof(IsEmpty)));
            }
        }
    }

    public bool IsEmpty => Look is null;

    /// <summary>読み上げの名前(ラベル・場所・長く押した時)と、印の言葉(承認が要ります・書きかけ…)。Tip は両方と動作の名前。</summary>
    public string Name { get; internal set => Set(ref field, value); } = "";

    public string Status { get; internal set => Set(ref field, value); } = "";

    public string Tip { get; internal set => Set(ref field, value); } = "";

    /// <summary>引いている(絵は Ghost が持つので、マスには描かない)。</summary>
    public bool Dragging { get; internal set => Set(ref field, value); }

    /// <summary>押している(鍵が沈む)。</summary>
    public bool Pressed { get; internal set => Set(ref field, value); }

    public override string ToString() => Name;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new(name));
        return true;
    }
}

/// <summary>下絵に出すボタン 1 つ。What は動作の名前、How は長く押した時の事(無ければ空)、Status は注意の印の言葉。</summary>
internal sealed record CellInfo(string Id, KeyLook Look, string Label, string What, string How, string Status);

/// <summary>使えるキーの 1 組。</summary>
public sealed class KeyTip(string text, params string[] caps)
{
    public IReadOnlyList<string> Caps => caps;

    public string Text => text;
}
