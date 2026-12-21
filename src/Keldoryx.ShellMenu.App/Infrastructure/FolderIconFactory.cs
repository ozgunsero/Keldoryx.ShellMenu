using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Keldoryx.ShellMenu.App.Infrastructure;

public sealed record FolderColor(string Key, string Title, Color Color);

/// <summary>Renkli klasör simgelerini (16–256 px, PNG sıkıştırmalı .ico) çizer ve kullanıcı veri klasörüne yazar.</summary>
public static class FolderIconFactory
{
    public static IReadOnlyList<FolderColor> Colors { get; } =
    [
        new("red", "Kırmızı", Color.FromRgb(0xE5, 0x48, 0x4D)),
        new("orange", "Turuncu", Color.FromRgb(0xF5, 0x8A, 0x1F)),
        new("yellow", "Sarı", Color.FromRgb(0xF2, 0xC2, 0x1B)),
        new("green", "Yeşil", Color.FromRgb(0x2E, 0xAD, 0x5B)),
        new("teal", "Turkuaz", Color.FromRgb(0x14, 0xB8, 0xA6)),
        new("blue", "Mavi", Color.FromRgb(0x2F, 0x80, 0xED)),
        new("purple", "Mor", Color.FromRgb(0x8B, 0x5C, 0xF6)),
        new("pink", "Pembe", Color.FromRgb(0xEC, 0x48, 0x99)),
        new("brown", "Kahverengi", Color.FromRgb(0x9A, 0x6B, 0x45)),
        new("gray", "Gri", Color.FromRgb(0x7A, 0x80, 0x8A)),
        new("black", "Siyah", Color.FromRgb(0x33, 0x36, 0x3B)),
    ];

    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 256];

    private static readonly Geometry Back = Geometry.Parse(
        "M16,58 Q16,40 34,40 L98,40 Q106,40 112,46 L128,62 L222,62 Q240,62 240,80 L240,198 Q240,216 222,216 L34,216 Q16,216 16,198 Z");
    private static readonly Geometry Front = Geometry.Parse(
        "M16,104 Q16,86 34,86 L222,86 Q240,86 240,104 L240,198 Q240,216 222,216 L34,216 Q16,216 16,198 Z");

    /// <summary>Simgeyi gerekirse oluşturur ve .ico yolunu döndürür (aynı renk için aynı dosya).</summary>
    public static string Ensure(FolderColor color, string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"folder-{color.Key}.ico");
        if (!File.Exists(path)) File.WriteAllBytes(path, BuildIco(color.Color));
        return path;
    }

    public static ImageSource Preview(Color color, int size = 32)
    {
        var bmp = Render(color, size);
        bmp.Freeze();
        return bmp;
    }

    private static Color Shade(Color c, double f)
        => Color.FromRgb((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255));

    private static RenderTargetBitmap Render(Color color, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
            dc.DrawGeometry(new SolidColorBrush(Shade(color, 0.78)), null, Back);
            var front = new LinearGradientBrush(Shade(color, 1.12), color, new Point(0, 0), new Point(0, 1));
            dc.DrawGeometry(front, null, Front);
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return rtb;
    }

    public static byte[] BuildIco(Color color)
    {
        var images = Sizes.Select(s =>
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Render(color, s)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return (Size: s, Data: ms.ToArray());
        }).ToList();

        using var output = new MemoryStream();
        using var w = new BinaryWriter(output);
        w.Write((ushort)0);
        w.Write((ushort)1);                     // simge
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) w.Write(data);
        w.Flush();
        return output.ToArray();
    }
}
