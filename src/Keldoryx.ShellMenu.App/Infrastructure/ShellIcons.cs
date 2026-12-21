using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Keldoryx.ShellMenu.Core;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// Explorer'ın kendi küçük (16 px) dosya/klasör simgeleri. Uzantı başına önbelleğe alınır;
/// .exe/.ico/.lnk gibi dosyaya özgü simgeler yol başına alınır.
/// </summary>
public static class ShellIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? For(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string plain = PathUtil.StripLongPrefix(path);
        bool dir = Directory.Exists(PathUtil.ToLongPath(plain));
        string ext = dir ? "" : Path.GetExtension(plain);
        bool perFile = !dir && ext.ToLowerInvariant() is ".exe" or ".ico" or ".lnk" or ".url";
        string key = perFile ? plain : dir ? "<dir>" : ext;
        return Cache.GetOrAdd(key, _ => Load(plain, dir, perFile));
    }

    private static ImageSource? Load(string path, bool dir, bool perFile)
    {
        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_SMALLICON;
        string query = path;
        if (!perFile)
        {
            flags |= SHGFI_USEFILEATTRIBUTES;
            query = dir ? "folder" : "file" + Path.GetExtension(path);
        }
        IntPtr ok = SHGetFileInfo(query, dir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info,
            (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (ok == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (COMException) { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    private const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

/// <summary>XAML: <c>Source="{Binding Path, Converter={StaticResource KShellIcon}}"</c>.</summary>
public sealed class ShellIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => ShellIcons.For(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
