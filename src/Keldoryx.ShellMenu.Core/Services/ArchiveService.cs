using System.Formats.Tar;
using System.IO.Compression;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record ArchiveResult(string Path, int Entries, long Bytes);

/// <summary>
/// "Arşiv": seçili öğelerden ZIP oluşturma ve ZIP / TAR / TAR.GZ açma. Yalnızca .NET'in yerleşik
/// sıkıştırma desteği kullanılır; açarken hedef klasörün dışına çıkan girdiler reddedilir.
/// </summary>
public sealed class ArchiveService
{
    public static readonly string[] SupportedExtensions = [".zip", ".tar", ".tar.gz", ".tgz"];

    public static bool IsArchive(string path)
        => SupportedExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>Seçimden önerilen arşiv yolu: tek öğede onun adı, çoklu seçimde üst klasörün adı.</summary>
    public static string SuggestZipPath(IReadOnlyList<string> paths, bool timestamp, DateTime? now = null)
    {
        if (paths.Count == 0) throw new ArgumentException("Arşivlenecek öğe yok.");
        string first = paths[0].TrimEnd('\\');
        string dir = Path.GetDirectoryName(first) ?? first;
        string stem = paths.Count == 1 ? Path.GetFileNameWithoutExtension(first) : Path.GetFileName(dir);
        if (string.IsNullOrEmpty(stem)) stem = "Arşiv";
        if (timestamp) stem += "-" + (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss");
        return SplitJoinService.UniquePath(Path.Combine(dir, stem + ".zip"));
    }

    public ArchiveResult CreateZip(IReadOnlyList<string> paths, string zipPath, CompressionLevel level = CompressionLevel.Optimal,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        // Önce eklenecek dosyaları topla (ilerleme için toplam boyut gerekir).
        var entries = new List<(string Source, string Entry, bool IsDir)>();
        string zipFull = Path.GetFullPath(zipPath);
        foreach (var raw in paths)
        {
            string p = raw.TrimEnd('\\');
            string root = Path.GetFileName(p);
            if (string.IsNullOrEmpty(root)) throw new ArgumentException($"Sürücü kökü arşivlenemez: {raw}");
            if (Directory.Exists(PathUtil.ToLongPath(p)))
            {
                entries.Add((p, root + "/", true));
                foreach (var f in Directory.EnumerateFileSystemEntries(PathUtil.ToLongPath(p), "*", SearchOption.AllDirectories))
                {
                    string plain = PathUtil.StripLongPrefix(f);
                    if (string.Equals(Path.GetFullPath(plain), zipFull, StringComparison.OrdinalIgnoreCase)) continue;
                    string rel = root + "/" + Path.GetRelativePath(p, plain).Replace('\\', '/');
                    bool isDir = Directory.Exists(f);
                    entries.Add((plain, isDir ? rel + "/" : rel, isDir));
                }
            }
            else if (File.Exists(PathUtil.ToLongPath(p)))
            {
                entries.Add((p, root, false));
            }
            else throw new FileNotFoundException($"Bulunamadı: {raw}");
        }

        long total = entries.Where(e => !e.IsDir).Sum(e => new FileInfo(PathUtil.ToLongPath(e.Source)).Length);
        long done = 0;
        var buffer = new byte[1 << 20];
        try
        {
            using var fs = new FileStream(PathUtil.ToLongPath(zipPath), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            foreach (var (source, name, isDir) in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (isDir) { zip.CreateEntry(name); continue; }
                var entry = zip.CreateEntry(name, level);
                entry.LastWriteTime = File.GetLastWriteTime(PathUtil.ToLongPath(source));
                using var src = new FileStream(PathUtil.ToLongPath(source), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var dst = entry.Open();
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, n);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
        }
        catch
        {
            try { File.Delete(PathUtil.ToLongPath(zipPath)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        progress?.Report(1);
        return new ArchiveResult(zipPath, entries.Count, total);
    }

    /// <summary>Arşivi açar. <paramref name="destination"/> boşsa arşivin yanına, arşivle aynı adlı yeni bir klasöre açar.</summary>
    public ArchiveResult Extract(string archive, string? destination = null, CancellationToken ct = default)
    {
        string src = PathUtil.ToLongPath(archive);
        if (!File.Exists(src)) throw new FileNotFoundException($"Arşiv bulunamadı: {archive}");
        string dest = destination ?? SplitJoinService.UniquePath(Path.Combine(Path.GetDirectoryName(archive)!, StemOf(archive)));
        Directory.CreateDirectory(PathUtil.ToLongPath(dest));
        string lower = archive.ToLowerInvariant();
        if (lower.EndsWith(".zip"))
        {
            using var zip = ZipFile.OpenRead(src);
            ct.ThrowIfCancellationRequested();
            zip.ExtractToDirectory(Path.GetFullPath(dest), overwriteFiles: false);   // \\?\ önekiyle "/" ayırıcıları çözülmez
            return new ArchiveResult(dest, zip.Entries.Count, zip.Entries.Sum(e => e.Length));
        }
        if (lower.EndsWith(".tar"))
        {
            using var fs = File.OpenRead(src);
            TarFile.ExtractToDirectory(fs, Path.GetFullPath(dest), overwriteFiles: false);
        }
        else if (lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz"))
        {
            using var fs = File.OpenRead(src);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gz, Path.GetFullPath(dest), overwriteFiles: false);
        }
        else throw new NotSupportedException("Desteklenmeyen arşiv türü (ZIP, TAR, TAR.GZ desteklenir).");

        var files = Directory.EnumerateFiles(PathUtil.ToLongPath(dest), "*", SearchOption.AllDirectories).ToList();
        return new ArchiveResult(dest, files.Count, files.Sum(f => new FileInfo(f).Length));
    }

    public static string StemOf(string archive)
    {
        string name = Path.GetFileName(archive.TrimEnd('\\'));
        foreach (var ext in SupportedExtensions.OrderByDescending(e => e.Length))
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return name[..^ext.Length];
        return Path.GetFileNameWithoutExtension(name);
    }
}
