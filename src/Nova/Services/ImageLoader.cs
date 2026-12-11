using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova.Discord;

namespace Nova.Services;

/// <summary>Web, yerel dosya veya paket kaynağından görselleri arka planda yükler ve önbelleğe alır.</summary>
public static class ImageLoader
{
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new();

    public static Task<ImageSource?> LoadAsync(string? source, int decodeWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(source)) return Task.FromResult<ImageSource?>(null);
        var key = source.Trim() + "|" + decodeWidth;
        var task = Cache.GetOrAdd(key, _ => LoadCoreAsync(source.Trim(), decodeWidth));
        // başarısız yüklemeler önbellekte kalmasın
        task.ContinueWith(t =>
        {
            if (t.IsFaulted || t.Result == null) Cache.TryRemove(key, out _);
        }, TaskScheduler.Default);
        return task;
    }

    /// <summary>Önbelleği boşaltır (arayüz kapanınca).</summary>
    public static void Clear() => Cache.Clear();

    public static ImageSource? LoadPack(string relativePath, int decodeWidth = 0)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri($"pack://application:,,,/{relativePath}", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Write($"Paket görseli yüklenemedi ({relativePath}): {ex.Message}");
            return null;
        }
    }

    private static async Task<ImageSource?> LoadCoreAsync(string source, int decodeWidth)
    {
        try
        {
            byte[] bytes;
            if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                bytes = await DiscordApi.SharedHttp.GetByteArrayAsync(source);
            }
            else if (source.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
            {
                return LoadPack(source.Replace("pack://application:,,,/", ""), decodeWidth);
            }
            else if (File.Exists(source))
            {
                bytes = await File.ReadAllBytesAsync(source);
            }
            else
            {
                return null;
            }

            return await Task.Run(() => Decode(bytes, decodeWidth));
        }
        catch (Exception ex)
        {
            Log.Write($"Görsel yüklenemedi ({source}): {ex.Message}");
            return null;
        }
    }

    private static ImageSource? Decode(byte[] bytes, int decodeWidth)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
