using System.Text;

namespace Keldoryx.ShellMenu.Core;

public enum PathFormat
{
    /// <summary>C:\Klasör\dosya.txt</summary>
    Windows,
    /// <summary>C:/Klasör/dosya.txt</summary>
    ForwardSlash,
    /// <summary>"C:\Klasör\dosya.txt"</summary>
    Quoted,
    /// <summary>"C:/Klasör/dosya.txt"</summary>
    QuotedForwardSlash,
    /// <summary>\\?\C:\Klasör\dosya.txt</summary>
    LongPath,
    /// <summary>C:\\Klasör\\dosya.txt (C#/JSON kaçışlı)</summary>
    Escaped,
    /// <summary>/mnt/c/Klasör/dosya.txt</summary>
    Wsl,
    /// <summary>file:///C:/Klas%C3%B6r/dosya.txt</summary>
    FileUri,
    /// <summary>dosya.txt</summary>
    FileName,
}

public static class PathUtil
{
    private const string LongPrefix = @"\\?\";
    private const string LongUncPrefix = @"\\?\UNC\";

    /// <summary>Win32 MAX_PATH sınırını aşmak için \\?\ (veya \\?\UNC\) önekli tam yol döndürür.</summary>
    public static string ToLongPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.StartsWith(LongPrefix, StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        string full = FullPathPreservingNames(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            return LongUncPrefix + full[2..];
        return LongPrefix + full;
    }

    /// <summary>
    /// Tam yol üretir ama Path.GetFullPath'ten farklı olarak ad sonundaki nokta ve boşlukları KORUR.
    /// Explorer'ın silemediği "dosya." / "klasör " gibi öğeler ancak bu şekilde \\?\ ile hedeflenebilir.
    /// </summary>
    public static string FullPathPreservingNames(string path)
    {
        string p = path.Replace('/', '\\');
        if (!Path.IsPathFullyQualified(p)) p = Path.Combine(Environment.CurrentDirectory, p);

        string root;
        string rest;
        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // \\sunucu\paylaşım kökü
            var parts = p[2..].Split('\\', 3);
            root = parts.Length >= 2 ? $@"\\{parts[0]}\{parts[1]}" : p;
            rest = parts.Length == 3 ? parts[2] : "";
        }
        else
        {
            root = char.ToUpperInvariant(p[0]) + @":\";
            rest = p.Length > 3 ? p[3..] : "";
        }

        var stack = new List<string>();
        foreach (string seg in rest.Split('\\'))
        {
            if (seg.Length == 0 || seg == ".") continue;
            if (seg == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
            stack.Add(seg);   // segment olduğu gibi: sondaki nokta/boşluk korunur
        }
        if (stack.Count == 0) return root;
        return root.EndsWith('\\') ? root + string.Join('\\', stack) : root + "\\" + string.Join('\\', stack);
    }

    /// <summary>\\?\ önekini kaldırır (görüntüleme ve kopyalama için).</summary>
    public static string StripLongPrefix(string path)
    {
        if (path.StartsWith(LongUncPrefix, StringComparison.OrdinalIgnoreCase)) return @"\\" + path[LongUncPrefix.Length..];
        if (path.StartsWith(LongPrefix, StringComparison.Ordinal)) return path[LongPrefix.Length..];
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) return path[4..];
        return path;
    }

    public static string Normalize(string path)
    {
        // Yalnızca baştaki boşluk ve çevreleyen tırnaklar kırpılır; ad sonundaki boşluk/nokta anlamlıdır.
        string p = path.TrimStart();
        if (p.Length >= 2 && p[0] == '"' && p[^1] == '"') p = p[1..^1];
        return FullPathPreservingNames(StripLongPrefix(p));
    }

    public static bool IsDriveRoot(string path)
    {
        string p = StripLongPrefix(path);
        return p.Length <= 3 && p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':';
    }

    public static string Format(string path, PathFormat format)
    {
        string p = StripLongPrefix(path);
        return format switch
        {
            PathFormat.Windows => p,
            PathFormat.ForwardSlash => p.Replace('\\', '/'),
            PathFormat.Quoted => Quote(p),
            PathFormat.QuotedForwardSlash => Quote(p.Replace('\\', '/')),
            PathFormat.LongPath => ToLongPath(p),
            PathFormat.Escaped => p.Replace(@"\", @"\\").Replace("\"", "\\\""),
            PathFormat.Wsl => ToWsl(p),
            PathFormat.FileUri => new Uri(p).AbsoluteUri,
            PathFormat.FileName => Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p,
            _ => p,
        };
    }

    public static string FormatMany(IEnumerable<string> paths, PathFormat format, string? separator = null)
        => string.Join(separator ?? Environment.NewLine, paths.Select(p => Format(p, format)));

    private static string Quote(string p) => "\"" + p + "\"";

    private static string ToWsl(string p)
    {
        if (p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':')
        {
            var sb = new StringBuilder("/mnt/");
            sb.Append(char.ToLowerInvariant(p[0]));
            sb.Append(p[2..].Replace('\\', '/'));
            string s = sb.ToString();
            return s.Length > 6 ? s.TrimEnd('/') : s;
        }
        return p.Replace('\\', '/');
    }
}
