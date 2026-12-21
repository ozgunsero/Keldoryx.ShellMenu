using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Infrastructure;

public enum ImageFormatChoice { Png, Jpeg, Bmp, Tiff, Gif }

/// <summary>
/// Resimleri WPF/WIC kodlayıcılarıyla dönüştürür ve isteğe bağlı olarak en-boy oranını koruyarak küçültür.
/// WIC'in okuyabildiği her biçim (WebP, HEIC dahil, codec kuruluysa) kaynak olabilir. Özgün dosyaya dokunulmaz;
/// sonuç aynı klasöre yeni uzantıyla, çakışmada "ad (2)" biçiminde yazılır.
/// </summary>
public static class ImageConverter
{
    public static readonly string[] InputExtensions =
        [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".jxr", ".wdp"];

    public static bool IsImage(string path) => InputExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string Extension(ImageFormatChoice f) => f switch
    {
        ImageFormatChoice.Jpeg => ".jpg",
        ImageFormatChoice.Bmp => ".bmp",
        ImageFormatChoice.Tiff => ".tif",
        ImageFormatChoice.Gif => ".gif",
        _ => ".png",
    };

    /// <summary>WPF görselleri (DrawingVisual, RenderTargetBitmap) STA iş parçacığı ister; arayüzü kilitlemeden ayrı bir STA'da çalıştırır.</summary>
    public static Task<T> RunStaAsync<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    /// <summary>Tek bir resmi dönüştürür ve yazılan dosyanın yolunu döndürür.</summary>
    public static string Convert(string source, ImageFormatChoice format, int quality, int maxWidth, int maxHeight, string? outputDir = null)
    {
        BitmapSource bmp;
        using (var fs = new FileStream(PathUtil.ToLongPath(source), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
            bmp = decoder.Frames[0];
        }

        double scale = 1;
        if (maxWidth > 0 && bmp.PixelWidth > maxWidth) scale = Math.Min(scale, (double)maxWidth / bmp.PixelWidth);
        if (maxHeight > 0 && bmp.PixelHeight > maxHeight) scale = Math.Min(scale, (double)maxHeight / bmp.PixelHeight);
        if (scale < 1)
        {
            var scaled = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            scaled.Freeze();
            bmp = scaled;
        }

        // JPEG ve BMP saydamlığı desteklemez: saydam alanları beyazla doldur.
        if (format is ImageFormatChoice.Jpeg or ImageFormatChoice.Bmp)
            bmp = Flatten(bmp);

        BitmapEncoder encoder = format switch
        {
            ImageFormatChoice.Jpeg => new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) },
            ImageFormatChoice.Bmp => new BmpBitmapEncoder(),
            ImageFormatChoice.Tiff => new TiffBitmapEncoder(),
            ImageFormatChoice.Gif => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        encoder.Frames.Add(BitmapFrame.Create(bmp));

        string dir = outputDir ?? Path.GetDirectoryName(source)!;
        string target = SplitJoinService.UniquePath(Path.Combine(dir, Path.GetFileNameWithoutExtension(source) + Extension(format)));
        try
        {
            using var output = new FileStream(PathUtil.ToLongPath(target), FileMode.CreateNew, FileAccess.Write);
            encoder.Save(output);
        }
        catch
        {
            try { File.Delete(PathUtil.ToLongPath(target)); } catch (IOException) { }
            throw;
        }
        return target;
    }

    private static BitmapSource Flatten(BitmapSource src)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new System.Windows.Rect(0, 0, src.PixelWidth, src.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(src, rect);
        }
        var rtb = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var converted = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        converted.Freeze();
        return converted;
    }
}
