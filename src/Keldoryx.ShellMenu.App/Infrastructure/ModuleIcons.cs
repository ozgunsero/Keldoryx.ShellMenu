using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// Modül (özellik) ikonları: Assets/Modules/&lt;anahtar&gt;.png (64 px) ve &lt;anahtar&gt;-32.png (32 px).
/// İkonu olmayan modüller için null döner; çağıran Fluent glifine geri düşer.
/// </summary>
public static class ModuleIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Küçük boyutlar (≤ 32 px) için 32 px görsel, büyükler için 64 px görsel.</summary>
    public static ImageSource? For(string key, bool large = false)
    {
        if (key == "dates") key = "size"; // Dosya Tarihleri, Klasör Boyutu ikonunu paylaşır.
        return Cache.GetOrAdd(large ? key : key + "-32", Load);
    }

    private static ImageSource? Load(string name)
    {
        var uri = new Uri($"pack://application:,,,/Assets/Modules/{name}.png", UriKind.Absolute);
        try
        {
            if (Application.GetResourceStream(uri) is null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (IOException) { return null; }
    }
}
