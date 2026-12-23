// Windows の文字の読み取り(Windows.Media.Ocr)の実測(追補6 §8.2): 使える言語、絵の大きさの上限、入っていない言語の時の戻り値、絵を 1 枚読んだ先頭 5 行。
// 結果は画面にだけ出す(ファイルに書かない。絵も文字もネットへ送らない)。
using System.Diagnostics;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace DeskSlate.Probe;

internal static class OcrProbe
{
    internal static int Run(string[] args)
    {
        Console.WriteLine($"使える言語(AvailableRecognizerLanguages): {string.Join(" ", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag))}");
        Console.WriteLine($"絵の大きさの上限(MaxImageDimension): {OcrEngine.MaxImageDimension}");
        // 入っていない言語で呼んだ時に null が返るのか、例外になるのか
        var missing = new[] { "ja", "en-US", "fr-FR", "de-DE", "ko", "ru" }.FirstOrDefault(t => !OcrEngine.IsLanguageSupported(new Language(t)));
        if (missing is not null)
        {
            Console.WriteLine($"入っていない言語 {missing} の TryCreateFromLanguage: " +
                Attempt.Read(() => OcrEngine.TryCreateFromLanguage(new Language(missing)) is null ? "null" : "作れた"));
        }

        if (args is not [var path])
        {
            Console.WriteLine("絵のファイルを続けて書くと、読み取りの先頭 5 行も出します: ocr <絵のファイル>");
            return 0;
        }

        Console.WriteLine(Attempt.Read(() => ReadPicture(Path.GetFullPath(path)).GetAwaiter().GetResult()));
        return 0;
    }

    private static async Task<string> ReadPicture(string path)
    {
        if (OcrEngine.TryCreateFromLanguage(new Language("ja")) is not { } engine)
        {
            return "日本語の読み取りが入っていません(設定 → 時刻と言語 → 言語と地域 → 日本語 → 言語のオプション)";
        }

        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        // 端末で撮った写真は向きの印を持つことがあるので、見た目の向きに直してから読む
        using var picture = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        Console.WriteLine($"絵: {picture.PixelWidth} x {picture.PixelHeight}");
        var clock = Stopwatch.StartNew();
        var result = await engine.RecognizeAsync(picture);
        Console.WriteLine($"読み取り: {clock.ElapsedMilliseconds} ms、{result.Lines.Count} 行、{result.Lines.Sum(l => l.Text.Length)} 字、傾き {result.TextAngle?.ToString("0.0") ?? "なし"}");
        foreach (var line in result.Lines.Take(5))
        {
            Console.WriteLine("  |" + line.Text);
        }

        return "ocr: 先頭の 5 行まで出しました(字の間の空白に注意して見てください)";
    }
}
