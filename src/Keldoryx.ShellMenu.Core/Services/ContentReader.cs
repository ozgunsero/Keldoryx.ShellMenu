using System.Text;

namespace Keldoryx.ShellMenu.Core.Services;

public enum ContentKind { Unsupported, Text, Image }

/// <summary>"İçeriği panoya kopyala" için dosya türü tespiti ve kodlama algılayan metin okuma.</summary>
public static class ContentReader
{
    public const long MaxTextBytes = 32L * 1024 * 1024;
    public const long MaxImageBytes = 256L * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico", ".webp", ".heic", ".jxr", ".wdp",
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".zip", ".7z", ".rar", ".gz", ".msi", ".msix", ".pdf", ".docx", ".xlsx", ".pptx", ".mp3", ".mp4",
        ".mkv", ".avi", ".mov", ".wav", ".flac", ".iso", ".vhd", ".vhdx", ".bin", ".dat", ".db", ".sqlite", ".pdb", ".class", ".jar",
    };

    static ContentReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static ContentKind Classify(string path)
    {
        string lp = PathUtil.ToLongPath(path);
        if (!File.Exists(lp)) return ContentKind.Unsupported;
        string ext = Path.GetExtension(path);
        if (ImageExtensions.Contains(ext)) return ContentKind.Image;
        if (BinaryExtensions.Contains(ext)) return ContentKind.Unsupported;
        return LooksLikeText(lp) ? ContentKind.Text : ContentKind.Unsupported;
    }

    /// <summary>İlk 8 KB'ta NUL bayt yoksa (UTF-16 BOM'lu dosyalar hariç) metin kabul edilir.</summary>
    private static bool LooksLikeText(string lp)
    {
        try
        {
            using var fs = new FileStream(lp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[8192];
            int read = fs.Read(head);
            head = head[..read];
            if (read >= 2 && ((head[0] == 0xFF && head[1] == 0xFE) || (head[0] == 0xFE && head[1] == 0xFF))) return true;
            return !head.Contains((byte)0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>BOM → UTF-8 (geçerliyse) → Windows-1254 (Türkçe ANSI) sırasıyla çözer.</summary>
    public static string ReadText(string path)
    {
        string lp = PathUtil.ToLongPath(path);
        var info = new FileInfo(lp);
        if (info.Length > MaxTextBytes)
            throw new IOException($"Dosya panoya kopyalamak için çok büyük ({info.Length / (1024 * 1024)} MB, sınır {MaxTextBytes / (1024 * 1024)} MB).");
        byte[] bytes = File.ReadAllBytes(lp);
        return Decode(bytes);
    }

    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }
}
