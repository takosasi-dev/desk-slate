// 再生中の曲(目玉の 4 機能 §2)の本物: Windows.Media.Control の今のセッション(GlobalSystemMediaTransportControlsSessionManager)を読む。
// 操作はふだんメディアキーで送り、ここの ControlAsync は、位置を移す時と、入力を送らないアプリが前面の時だけ使う(キーを送らず、再生中のアプリへ直に頼む)。
// Current は覚えた値をすぐ返し、古ければ(0.9 秒)裏で読み直しを 1 本だけ始める(呼んだスレッド・UI のスレッドを塞がない)。例外は握って null。
// ジャケットの絵は曲が変わった時だけ読み、長辺 256 以下・64 KiB 以下の JPEG に縮める(ArtShrinker)。題・歌手はログに出さない(このクラスはログを持たない)。
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using DeskSlate.Core;
using Windows.Media.Control;

namespace DeskSlate.Platform;

public sealed class WindowsNowPlaying : INowPlaying
{
    private const long FreshMs = 900;
    private const int MaxText = 200;
    private const long MaxPositionMs = 7L * 24 * 3600 * 1000;
    private const int MaxThumbnailBytes = 16 * 1024 * 1024;

    private readonly Lock _lock = new();
    private NowPlayingInfo? _current;
    private long _readAt = long.MinValue / 2;
    private int _refreshing;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string _artKey = "";
    private byte[]? _art;

    public NowPlayingInfo? Current
    {
        get
        {
            if (Environment.TickCount64 - Volatile.Read(ref _readAt) >= FreshMs && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            {
                _ = Task.Run(RefreshAsync);
            }

            lock (_lock)
            {
                return _current;
            }
        }
    }

    public async Task<bool> ControlAsync(string command, long positionMs)
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            if (_manager.GetCurrentSession() is not { } session || session.GetPlaybackInfo()?.Controls is not { } can)
            {
                return false;
            }

            var ask = command switch
            {
                "playPause" when can.IsPlayPauseToggleEnabled => session.TryTogglePlayPauseAsync(),
                "next" when can.IsNextEnabled => session.TrySkipNextAsync(),
                "prev" when can.IsPreviousEnabled => session.TrySkipPreviousAsync(),
                "seek" when can.IsPlaybackPositionEnabled && session.GetTimelineProperties() is { } t =>
                    session.TryChangePlaybackPositionAsync(t.StartTime.Ticks + (Math.Min(positionMs, MaxPositionMs) * TimeSpan.TicksPerMillisecond)),
                _ => null,
            };
            return ask is not null && await ask.AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return true; // 頼みは届いている。返事の遅いアプリ
        }
        catch (Exception e) when (Unreadable(e))
        {
            return false;
        }
        finally
        {
            Volatile.Write(ref _readAt, long.MinValue / 2); // 次の見回りですぐ読み直す
        }
    }

    // 再生のアプリが途中で閉じた・読めないセッション
    private static bool Unreadable(Exception e) => e is COMException or InvalidOperationException or UnauthorizedAccessException or ObjectDisposedException
        or ArgumentException or IOException or NotSupportedException;

    private async Task RefreshAsync()
    {
        NowPlayingInfo? info = null;
        try
        {
            info = await ReadAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (Unreadable(e))
        {
            // 無い物として扱う
        }
        finally
        {
            lock (_lock)
            {
                _current = info;
            }

            Volatile.Write(ref _readAt, Environment.TickCount64);
            Volatile.Write(ref _refreshing, 0);
        }
    }

    private async Task<NowPlayingInfo?> ReadAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
        if (_manager.GetCurrentSession() is not { } session)
        {
            return null;
        }

        var props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
        var title = Cut(props?.Title);
        if (title.Length == 0)
        {
            return null;
        }

        var artist = Cut(props?.Artist);
        var state = session.GetPlaybackInfo();
        var playing = state?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var (position, duration) = Timeline(session.GetTimelineProperties(), playing);

        // 絵は曲(題・歌手・アルバム)が変わった時だけ読む。絵がまだ無い間は覚えない(後から付くアプリがある)
        var key = title + "\n" + artist + "\n" + props?.AlbumTitle;
        if (key != _artKey)
        {
            _art = null;
            if (props?.Thumbnail is { } thumbnail)
            {
                _artKey = key;
                using var stream = await thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
                if (stream.Size is > 0 and <= MaxThumbnailBytes)
                {
                    using var read = stream.AsStreamForRead();
                    using var copy = new MemoryStream();
                    await read.CopyToAsync(copy).ConfigureAwait(false);
                    _art = ArtShrinker.ToJpeg(copy.ToArray());
                }
            }
        }

        return new NowPlayingInfo(title, artist, playing, position, duration, _art, duration is not null && state?.Controls?.IsPlaybackPositionEnabled == true);
    }

    /// <summary>位置と長さ(ミリ秒)。長さの分からないセッションはどちらも null。再生中は最後に更新された時からの進みを足す。</summary>
    private static (long? Position, long? Duration) Timeline(GlobalSystemMediaTransportControlsSessionTimelineProperties? t, bool playing)
    {
        if (t is null || t.EndTime <= t.StartTime)
        {
            return (null, null);
        }

        var duration = (long)(t.EndTime - t.StartTime).TotalMilliseconds;
        var position = (t.Position - t.StartTime).TotalMilliseconds;
        if (playing && t.LastUpdatedTime.Year > 2000)
        {
            position += Math.Max(0, (DateTimeOffset.Now - t.LastUpdatedTime).TotalMilliseconds);
        }

        return ((long)Math.Clamp(position, 0, duration), duration);
    }

    private static string Cut(string? s) => s is null ? "" : s.Length <= MaxText ? s : s[..(char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText)];
}

/// <summary>ジャケットの絵を、長辺 256 以下・64 KiB 以下の JPEG に縮める(品質 85 → 70 → 50 の順に試す)。読めない・縮めきれないなら null。</summary>
public static class ArtShrinker
{
    public const int MaxSide = 256;
    public const int MaxBytes = 64 * 1024;

    private static readonly long[] Qualities = [85, 70, 50];

    public static byte[]? ToJpeg(byte[] image)
    {
        try
        {
            using var input = new MemoryStream(image, writable: false);
            using var source = new Bitmap(input);
            var scale = Math.Min(1.0, (double)MaxSide / Math.Max(source.Width, source.Height));
            var w = Math.Max(1, (int)Math.Round(source.Width * scale));
            var h = Math.Max(1, (int)Math.Round(source.Height * scale));
            using var small = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, 0, 0, w, h);
            }

            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            foreach (var q in Qualities)
            {
                using var parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                using var output = new MemoryStream();
                small.Save(output, jpeg, parameters);
                if (output.Length <= MaxBytes)
                {
                    return output.ToArray();
                }
            }

            return null;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException)
        {
            // GDI+ は読めない画像に ArgumentException、変換の失敗に OutOfMemoryException を投げることがある
            return null;
        }
    }
}
