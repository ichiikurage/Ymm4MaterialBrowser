using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace Ymm4MaterialBrowser;

/// <summary>Disk cache for captured video thumbnails, stored as PNG files
/// under %LocalAppData%\Ymm4MaterialBrowser\thumbs. The cache key includes
/// the file's path, last-write time and length, so a replaced video gets a
/// fresh thumbnail automatically.</summary>
public static class ThumbnailCache
{
    private static string CacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Ymm4MaterialBrowser",
        "thumbs");

    private static string CacheFileFor(string fullPath)
    {
        var info = new FileInfo(fullPath);
        var stamp = info.Exists
            ? $"{fullPath}|{info.LastWriteTimeUtc.Ticks}|{info.Length}"
            : fullPath;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));
        return Path.Combine(CacheDirectory, hash + ".png");
    }

    public static BitmapSource? TryLoad(string fullPath)
    {
        try
        {
            var file = CacheFileFor(fullPath);
            if (!File.Exists(file))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Save(string fullPath, BitmapSource image)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new FileStream(CacheFileFor(fullPath), FileMode.Create);
            encoder.Save(stream);
        }
        catch (Exception)
        {
            // A failed cache write only means the next start regenerates it.
        }
    }
}
