namespace Keldoryx.ShellMenu.Core.Services;

public enum ConflictMode { KeepBoth, Overwrite, Skip }

public sealed record TransferResult(int Done, int Skipped, long Bytes, List<string> Errors, List<string> Targets);

/// <summary>
/// "Sık Kullanılan Klasörlere Kopyala / Taşı". Aynı sürücüde taşıma bir yeniden adlandırmadır; farklı sürücüde
/// önce kopyalanır, kopya tamamlanınca kaynak silinir. Ad çakışmasında ConflictMode uygulanır.
/// </summary>
public sealed class FileTransferService
{
    public TransferResult Transfer(IReadOnlyList<string> sources, string destinationDir, bool move, ConflictMode conflict,
        IProgress<(int Index, string Name)>? progress = null, CancellationToken ct = default)
    {
        string destLong = PathUtil.ToLongPath(destinationDir);
        if (!Directory.Exists(destLong)) throw new DirectoryNotFoundException($"Hedef klasör bulunamadı: {destinationDir}");
        string destFull = Path.GetFullPath(destinationDir).TrimEnd('\\') + "\\";

        var errors = new List<string>();
        var targets = new List<string>();
        int done = 0, skipped = 0;
        long bytes = 0;
        for (int i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string src = sources[i].TrimEnd('\\');
            string name = Path.GetFileName(src);
            progress?.Report((i, name));
            try
            {
                string srcLong = PathUtil.ToLongPath(src);
                bool isDir = Directory.Exists(srcLong);
                if (!isDir && !File.Exists(srcLong)) throw new FileNotFoundException("Kaynak bulunamadı.");
                string srcFull = Path.GetFullPath(src).TrimEnd('\\') + "\\";
                if (isDir && destFull.StartsWith(srcFull, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Klasör kendi içine kopyalanamaz ya da taşınamaz.");
                if (string.Equals(Path.GetDirectoryName(src)!.TrimEnd('\\') + "\\", destFull, StringComparison.OrdinalIgnoreCase))
                {
                    if (move) { skipped++; continue; }           // zaten hedefte
                }

                string target = Path.Combine(destinationDir, name);
                bool exists = File.Exists(PathUtil.ToLongPath(target)) || Directory.Exists(PathUtil.ToLongPath(target));
                if (exists || string.Equals(Path.GetFullPath(target), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
                {
                    switch (conflict)
                    {
                        case ConflictMode.Skip: skipped++; continue;
                        case ConflictMode.KeepBoth: target = SplitJoinService.UniquePath(target); break;
                        case ConflictMode.Overwrite:
                            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
                            { target = SplitJoinService.UniquePath(target); break; }
                            RemoveExisting(target);
                            break;
                    }
                }

                bytes += isDir ? CopyOrMoveDirectory(src, target, move, ct) : CopyOrMoveFile(src, target, move);
                targets.Add(target);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{src}: {ex.Message}");
            }
        }
        return new TransferResult(done, skipped, bytes, errors, targets);
    }

    private static void RemoveExisting(string target)
    {
        string t = PathUtil.ToLongPath(target);
        if (Directory.Exists(t)) Directory.Delete(t, recursive: true);
        else if (File.Exists(t)) { File.SetAttributes(t, FileAttributes.Normal); File.Delete(t); }
    }

    private static bool SameVolume(string a, string b)
        => string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static long CopyOrMoveFile(string src, string target, bool move)
    {
        string s = PathUtil.ToLongPath(src), t = PathUtil.ToLongPath(target);
        long len = new FileInfo(s).Length;
        if (move) File.Move(s, t);              // farklı sürücüde .NET kopyalayıp siler
        else File.Copy(s, t);
        return len;
    }

    private static long CopyOrMoveDirectory(string src, string target, bool move, CancellationToken ct)
    {
        string s = PathUtil.ToLongPath(src), t = PathUtil.ToLongPath(target);
        if (move && SameVolume(src, target))
        {
            long size = Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            Directory.Move(s, t);
            return size;
        }
        long total = CopyDirectory(s, t, ct);
        if (move) Directory.Delete(s, recursive: true);
        return total;
    }

    private static long CopyDirectory(string s, string t, CancellationToken ct)
    {
        long total = 0;
        Directory.CreateDirectory(t);
        foreach (var dir in Directory.EnumerateDirectories(s, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(t, Path.GetRelativePath(s, dir)));
        foreach (var file in Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(t, Path.GetRelativePath(s, file)));
            total += new FileInfo(file).Length;
        }
        return total;
    }
}
