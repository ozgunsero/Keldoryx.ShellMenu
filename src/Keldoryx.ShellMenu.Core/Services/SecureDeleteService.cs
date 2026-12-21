using System.Security.Cryptography;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed class SecureDeleteResult
{
    public int FilesWiped { get; set; }
    public int ItemsDeleted { get; set; }
    public List<string> Errors { get; } = [];
    public bool AccessDenied { get; set; }
}

/// <summary>
/// Güvenli silme: dosya içeriğinin üzerine rastgele veri yazar, adını rastgele bir adla değiştirir ve siler.
/// Not: SSD'lerde (aşınma dengeleme, TRIM) ve sıkıştırılmış / şifreli / seyrek dosyalarda, gölge kopya
/// ve yedeklerde eski veri fiziksel olarak başka yerde kalabilir; bu yöntem en çok HDD'lerde etkilidir.
/// Junction/symlink'lerin yalnızca kendisi silinir, hedeflerine dokunulmaz.
/// </summary>
public sealed class SecureDeleteService
{
    private const int BufferSize = 1 << 20;

    public SecureDeleteResult Delete(IEnumerable<string> paths, int passes = 1, CancellationToken ct = default)
    {
        passes = Math.Clamp(passes, 1, 7);
        var result = new SecureDeleteResult();
        var buffer = new byte[BufferSize];
        foreach (string path in paths)
        {
            ct.ThrowIfCancellationRequested();
            string lp = PathUtil.ToLongPath(path);
            try
            {
                if (Directory.Exists(lp)) WipeDirectory(lp, passes, buffer, result, ct);
                else if (File.Exists(lp)) WipeFile(lp, passes, buffer, result);
                else result.Errors.Add($"{path}: bulunamadı.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Errors.Add($"{PathUtil.StripLongPrefix(lp)}: {ex.Message}");
                result.AccessDenied |= Operations.ErrorClassifier.IsAccessProblem(ex);
            }
        }
        return result;
    }

    private static void WipeDirectory(string dir, int passes, byte[] buffer, SecureDeleteResult result, CancellationToken ct)
    {
        var attrs = File.GetAttributes(dir);
        if (attrs.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(dir, attrs & ~FileAttributes.ReadOnly);
        if (attrs.HasFlag(FileAttributes.ReparsePoint))
        {
            Directory.Delete(dir);   // bağlantının kendisi; hedef korunur
            result.ItemsDeleted++;
            return;
        }

        foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(entry)) WipeDirectory(entry, passes, buffer, result, ct);
                else WipeFile(entry, passes, buffer, result);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Errors.Add($"{PathUtil.StripLongPrefix(entry)}: {ex.Message}");
                result.AccessDenied |= Operations.ErrorClassifier.IsAccessProblem(ex);
            }
        }

        string renamed = RandomSibling(dir);
        Directory.Move(dir, renamed);
        Directory.Delete(renamed);
        result.ItemsDeleted++;
    }

    private static void WipeFile(string file, int passes, byte[] buffer, SecureDeleteResult result)
    {
        var attrs = File.GetAttributes(file);
        if ((attrs & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
            File.SetAttributes(file, FileAttributes.Normal);

        if (!attrs.HasFlag(FileAttributes.ReparsePoint))
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
            {
                long length = fs.Length;
                for (int pass = 0; pass < passes; pass++)
                {
                    fs.Position = 0;
                    long left = length;
                    while (left > 0)
                    {
                        RandomNumberGenerator.Fill(buffer);
                        int chunk = (int)Math.Min(left, buffer.Length);
                        fs.Write(buffer, 0, chunk);
                        left -= chunk;
                    }
                    fs.Flush(flushToDisk: true);
                }
                fs.SetLength(0);
                fs.Flush(flushToDisk: true);
            }
            result.FilesWiped++;
        }

        // Özgün ad dizin kaydında kalmasın.
        string renamed = RandomSibling(file);
        File.Move(file, renamed);
        File.Delete(renamed);
        result.ItemsDeleted++;
    }

    private static string RandomSibling(string path)
    {
        string dir = Path.GetDirectoryName(path)!;
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        for (;;)
        {
            string candidate = Path.Combine(dir, RandomNumberGenerator.GetString(chars, 16));
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }
}
