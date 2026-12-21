using System.Security.Cryptography;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record SplitResult(IReadOnlyList<string> Parts, string ChecksumFile, string Sha256);

public sealed record JoinResult(string Output, int PartCount, bool Verified, string Sha256);

/// <summary>
/// "Dosya Böl / Birleştir": büyük bir dosyayı ad.001, ad.002 … parçalarına ayırır ve yanına özgün dosyanın
/// SHA-256 özetini içeren ad.sha256 dosyasını yazar. Birleştirmede özet varsa sonuç doğrulanır.
/// </summary>
public sealed class SplitJoinService
{
    private const int BufferSize = 1 << 20;

    public SplitResult Split(string file, long partSize, string? outputDir = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (partSize < 1024) throw new ArgumentException("Parça boyutu en az 1 KB olmalı.", nameof(partSize));
        string src = PathUtil.ToLongPath(file);
        var info = new FileInfo(src);
        if (!info.Exists) throw new FileNotFoundException($"Dosya bulunamadı: {file}");
        if (info.Length <= partSize) throw new ArgumentException("Dosya zaten parça boyutundan küçük; bölmeye gerek yok.");

        string dir = outputDir ?? Path.GetDirectoryName(file.TrimEnd('\\'))!;
        Directory.CreateDirectory(PathUtil.ToLongPath(dir));
        string baseName = Path.GetFileName(file);
        int count = (int)((info.Length + partSize - 1) / partSize);
        if (count > 9999) throw new ArgumentException("En fazla 9999 parça oluşturulabilir; parça boyutunu büyütün.");
        int digits = Math.Max(3, count.ToString().Length);

        var parts = new List<string>();
        var buffer = new byte[BufferSize];
        long done = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
            for (int i = 1; i <= count; i++)
            {
                string part = Path.Combine(dir, $"{baseName}.{i.ToString().PadLeft(digits, '0')}");
                parts.Add(part);
                using var output = new FileStream(PathUtil.ToLongPath(part), FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize);
                long remaining = Math.Min(partSize, info.Length - done);
                while (remaining > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (n == 0) throw new IOException("Dosya okunurken beklenmedik son.");
                    output.Write(buffer, 0, n);
                    hash.AppendData(buffer, 0, n);
                    remaining -= n;
                    done += n;
                    progress?.Report((double)done / info.Length);
                }
            }
        }
        catch
        {
            foreach (var p in parts) TryDelete(p);
            throw;
        }

        string sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        string checksum = Path.Combine(dir, baseName + ".sha256");
        File.WriteAllText(PathUtil.ToLongPath(checksum), $"{sha} *{baseName}\r\n");
        return new SplitResult(parts, checksum, sha);
    }

    /// <summary>Parçalardan herhangi birinden (ya da .sha256 dosyasından) yola çıkarak tüm parçaları bulur.</summary>
    public static (string BaseName, string Dir, List<string> Parts) FindParts(string anyPart)
    {
        string path = anyPart.TrimEnd('\\');
        string dir = Path.GetDirectoryName(path)!;
        string name = Path.GetFileName(path);
        string ext = Path.GetExtension(name);
        string baseName = ext.Equals(".sha256", StringComparison.OrdinalIgnoreCase) || IsPartExtension(ext)
            ? Path.GetFileNameWithoutExtension(name)
            : name;

        var parts = Directory.EnumerateFiles(PathUtil.ToLongPath(dir), baseName + ".*")
            .Select(p => Path.Combine(dir, Path.GetFileName(p)))
            .Where(p => IsPartExtension(Path.GetExtension(p)))
            .OrderBy(p => int.Parse(Path.GetExtension(p)[1..]))
            .ToList();
        if (parts.Count == 0) throw new FileNotFoundException($"{baseName} için parça bulunamadı (ad.001, ad.002 …).");
        for (int i = 0; i < parts.Count; i++)
            if (int.Parse(Path.GetExtension(parts[i])[1..]) != i + 1)
                throw new FileNotFoundException($"Parça eksik: {baseName}.{(i + 1):000}");
        return (baseName, dir, parts);
    }

    public static bool IsPartExtension(string ext)
        => ext.Length >= 4 && ext.Length <= 5 && ext[0] == '.' && ext[1..].All(char.IsAsciiDigit);

    public JoinResult Join(string anyPart, string? outputFile = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var (baseName, dir, parts) = FindParts(anyPart);
        string output = outputFile ?? UniquePath(Path.Combine(dir, baseName));
        long total = parts.Sum(p => new FileInfo(PathUtil.ToLongPath(p)).Length);
        long done = 0;
        var buffer = new byte[BufferSize];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using var dst = new FileStream(PathUtil.ToLongPath(output), FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize);
            foreach (var part in parts)
            {
                using var src = new FileStream(PathUtil.ToLongPath(part), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, n);
                    hash.AppendData(buffer, 0, n);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
        }
        catch
        {
            TryDelete(output);
            throw;
        }

        string sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        string checksum = Path.Combine(dir, baseName + ".sha256");
        bool verified = false;
        if (File.Exists(PathUtil.ToLongPath(checksum)))
        {
            string expected = File.ReadAllText(PathUtil.ToLongPath(checksum)).Trim().Split(' ', '\t')[0];
            if (!expected.Equals(sha, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(output);
                throw new InvalidDataException($"Birleştirilen dosyanın özeti uyuşmuyor (beklenen {expected[..Math.Min(12, expected.Length)]}…, gelen {sha[..12]}…). Parçalar bozuk ya da eksik olabilir.");
            }
            verified = true;
        }
        return new JoinResult(output, parts.Count, verified, sha);
    }

    /// <summary>Var olan bir dosyanın üzerine yazmamak için "ad (2).uzantı" biçiminde boş bir ad bulur.</summary>
    public static string UniquePath(string path)
    {
        if (!File.Exists(PathUtil.ToLongPath(path)) && !Directory.Exists(PathUtil.ToLongPath(path))) return path;
        string dir = Path.GetDirectoryName(path)!;
        string stem = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        if (Directory.Exists(PathUtil.ToLongPath(path))) { stem = Path.GetFileName(path); ext = ""; }
        for (int i = 2; ; i++)
        {
            string candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(PathUtil.ToLongPath(candidate)) && !Directory.Exists(PathUtil.ToLongPath(candidate))) return candidate;
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(PathUtil.ToLongPath(file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
