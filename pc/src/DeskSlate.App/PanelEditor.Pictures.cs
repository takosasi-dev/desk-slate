// パネルの編集の、記号の絵: アプリのアイコン(exe)と自分の画像(img:…)を引く所と、選んだ画像・落とした画像をボタンの記号にする所。
// 画像は画面の外のスレッドで小さな PNG に直してしまう(PictureFile・PictureStore)。読んでいる間にほかのボタンへ移っても、頼んだボタンに入る。
// 頼んだボタンが消えた・その間に記号を選び直した・後から別の画像を頼んだ時は、読み終えた物を捨てる。
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskSlate.Core;

namespace DeskSlate.App;

public partial class PanelEditor
{
    private readonly Dictionary<string, BitmapSource?> _art = new(StringComparer.OrdinalIgnoreCase); // exe の場所 → アイコンの絵
    private readonly Dictionary<string, BitmapSource> _pictures = []; // 自分の画像の印 → 絵
    private readonly Dictionary<(string Id, bool SideB), int> _reading = []; // 読んでいる途中の画像を頼んだ所 → 頼んだ番号
    private int _asked;

    // ===== 絵を引く =====

    /// <summary>画面を開いた: スクリプトのファイルの状態と、取れなかったアイコン(その後でアプリを入れた)を見直す。見ている間は、描くたびに無い場所を読みに行かない。</summary>
    internal void Reopen()
    {
        foreach (var path in _art.Where(a => a.Value is null).Select(a => a.Key).ToList())
        {
            _art.Remove(path);
        }

        Refresh(force: true);
    }

    /// <summary>記号の値の絵: 自分の画像か、「開く」の app のボタンのアイコン(host の IIconSource の PNG)。それ以外・取れなければ null。同じ値には、いつも同じ実体を返す。</summary>
    internal BitmapSource? ArtOf(PanelButtonDef b, string? icon)
    {
        if (icon != PanelLimits.ExeIcon)
        {
            return PictureOf(icon);
        }

        if (b.Action is not OpenAction { Kind: "app", Target: { Length: > 0 } target } || _host is not { } host)
        {
            return null;
        }

        if (!_art.TryGetValue(target, out var image))
        {
            _art[target] = image = MixerDesk.Decode(host.Icons.PngFor(target)) as BitmapSource;
        }

        return image;
    }

    /// <summary>自分の画像の絵。画像でない・ファイルが無い物は null(無い物は覚えない。後から戻ることがある)。</summary>
    internal BitmapSource? PictureOf(string? icon)
    {
        if (PanelLimits.PictureOf(icon) is not { } mark)
        {
            return null;
        }

        // ponytail: 使っている画像は、初めて出す時に画面のスレッドで開く(1 枚 1〜2 ms)。何百枚も使うようになったら、先に外のスレッドで開いておく
        if (!_pictures.TryGetValue(mark, out var art) && MixerDesk.Decode(_host?.Pictures.Read(mark)) is BitmapSource read)
        {
            _pictures[mark] = art = read;
        }

        return art;
    }

    // ===== 選ぶ・落とす =====

    /// <summary>落とそうとしている物がファイル 1 つだけで、拡張子が extensions のどれかなら、その場所。</summary>
    internal static string? FileIn(IDataObject data, IReadOnlyList<string> extensions) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
        && extensions.Contains(Path.GetExtension(files[0]), StringComparer.OrdinalIgnoreCase) ? files[0] : null;

    /// <summary>落とそうとしている物が画像のファイル 1 つだけなら、その場所。</summary>
    internal static string? PictureIn(IDataObject data) => FileIn(data, PictureFile.Extensions);

    /// <summary>「画像を選ぶ…」。sideB はトグルの B の側の記号。</summary>
    internal void PickPicture(bool sideB)
    {
        if (_draft is { } d && Pick(PickKind.Picture) is { } path)
        {
            _ = UsePictureAsync(d.Id, sideB, path);
        }
    }

    /// <summary>下絵のボタンの上に画像を落とした: そのボタンを選んで、見えている側(「点いている時」のトグルなら B)の記号にする。</summary>
    internal void DropPicture(int row, int col, string path)
    {
        PickCell(row, col);
        if (_draft is not { } d)
        {
            return;
        }

        var sideB = Board.Lit && d.Action is ToggleAction;
        if (sideB)
        {
            SelectPart(1);
        }

        _ = UsePictureAsync(d.Id, sideB, path);
    }

    /// <summary>その記号の画像を読んでいる途中か。</summary>
    internal bool IsReading(string id, bool sideB) => _reading.ContainsKey((id, sideB));

    /// <summary>画像のファイルを小さくしてしまい、そのボタンの記号にする。だめなら、記号の欄の下(ほかのボタンへ移っていれば画面の下)に出す。</summary>
    internal async Task UsePictureAsync(string id, bool sideB, string path)
    {
        if (_host is not { } host)
        {
            return;
        }

        var mine = _reading[(id, sideB)] = ++_asked;
        RefreshLooks();

        // 使い捨てのスレッドで: 絵を描く部品は、そのスレッドに係(Dispatcher)を残す。使い回されるスレッドには残さない
        var (icon, error) = await Task.Factory.StartNew(() => TakeIn(host.Pictures, path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(true);
        if (_reading.GetValueOrDefault((id, sideB)) != mine)
        {
            return;
        }

        _reading.Remove((id, sideB));
        if (icon is not null)
        {
            ApplyTo(id, d => WithIcon(d, icon, sideB));
            return;
        }

        RefreshLooks();
        if (_selectedId != id || !Inspector.ShowPictureError(Strings.Get(error!), sideB))
        {
            Say(Strings.Get(error!));
        }
    }

    /// <summary>しまって、記号の値を返す。だめなら、その文の名前を返す。</summary>
    private static (string? Icon, string? Error) TakeIn(PictureStore store, string path)
    {
        try
        {
            if (PictureFile.Load(path) is not { } png)
            {
                return (null, "Picture_Unreadable");
            }

            lock (store) // 同じ画像を続けて 2 つのボタンに落とした時に、書きかけのファイルを取り合わない
            {
                return (store.Save(png), null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, "Picture_NotSaved");
        }
        finally
        {
            Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
        }
    }

    /// <summary>読み込んだファイルの画像をしまう。1 枚がだめでも残りは入れる(入らなかった数は、呼び手が印で数える)。</summary>
    private static void TakeIn(PictureStore store, IReadOnlyList<byte[]> pictures)
    {
        // ponytail: 画面のスレッドで書く(1 枚 64 KiB まで)。何百枚も入ったファイルを読むようになったら、外のスレッドへ
        foreach (var png in pictures)
        {
            try
            {
                lock (store)
                {
                    store.Save(png);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 入らなかった物は、呼び手が印で数えて知らせる
            }
        }
    }

    /// <summary>記号を選んだ(null は「なし」か「A と同じ」)。読んでいる途中の画像より、後から選んだ方を採る。</summary>
    internal void SetIcon(string? icon, bool sideB)
    {
        if (_draft is { } d)
        {
            _reading.Remove((d.Id, sideB));
            Apply(x => WithIcon(x, icon, sideB));
        }
    }

    private static PanelButtonDef WithIcon(PanelButtonDef d, string? icon, bool sideB) =>
        !sideB ? d with { Icon = icon } : d.Action is ToggleAction t ? d with { Action = t with { IconB = icon } } : d;
}
