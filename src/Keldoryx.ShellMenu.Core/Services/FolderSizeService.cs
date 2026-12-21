namespace Keldoryx.ShellMenu.Core.Services;

public sealed record SizeEntry(string Path, string Name, bool IsDirectory, long Size, long FileCount);

public sealed class FolderSizeReport
{
    public string Root { get; init; } = "";
    public long TotalSize { get; set; }
    public long FileCount { get; set; }
    public long FolderCount { get; set; }
    /// <summary>Kökün doğrudan alt öğeleri, büyükten küçüğe.</summary>
    public List<SizeEntry> Children { get; } = [];
    /// <summary>Tüm ağaçtaki en büyük dosyalar, büyükten küçüğe.</summary>
    public List<SizeEntry> LargestFiles { get; } = [];
}

/// <summary>
/// Klasör boyutu analizi: alt klasörlerin ve en büyük dosyaların boyutları. Yalnızca okur;
/// junction/symlink hedeflerine inmez (aynı veri iki kez sayılmasın), erişilemeyen klasörleri atlar.
/// </summary>
public static class FolderSizeService
{
    public static FolderSizeReport Analyze(string root, int topFiles = 30, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        string lp = PathUtil.ToLongPath(root);
        if (!Directory.Exists(lp)) throw new DirectoryNotFoundException(root);

        var report = new FolderSizeReport { Root = PathUtil.StripLongPrefix(lp) };
        var top = new PriorityQueue<SizeEntry, long>();   // en küçük başta: N'i aşınca atılır
        long scanned = 0;

        void Consider(SizeEntry file)
        {
            if (topFiles <= 0) return;
            if (top.Count < topFiles) top.Enqueue(file, file.Size);
            else if (top.TryPeek(out _, out long min) && file.Size > min) top.EnqueueDequeue(file, file.Size);
        }

        foreach (var child in SafeEnumerate(lp))
        {
            ct.ThrowIfCancellationRequested();
            string display = PathUtil.StripLongPrefix(child.FullPath);
            string name = Path.GetFileName(display);
            if (!child.IsDirectory || (child.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                var f = new SizeEntry(display, name, child.IsDirectory, child.IsDirectory ? 0 : child.Length, child.IsDirectory ? 0 : 1);
                report.Children.Add(f);
                if (!child.IsDirectory)
                {
                    report.FileCount++;
                    report.TotalSize += f.Size;
                    Consider(f);
                }
                else report.FolderCount++;
                continue;
            }

            report.FolderCount++;
            long size = 0, files = 0;
            foreach (var e in DeleteService.Walk(child.FullPath))
            {
                if ((++scanned & 0x3FF) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(scanned);
                }
                if (e.IsDirectory) { report.FolderCount++; continue; }
                size += e.Length;
                files++;
                Consider(new SizeEntry(PathUtil.StripLongPrefix(e.FullPath), Path.GetFileName(e.FullPath), false, e.Length, 1));
            }
            report.Children.Add(new SizeEntry(display, name, true, size, files));
            report.TotalSize += size;
            report.FileCount += files;
        }

        report.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        var largest = new List<SizeEntry>(top.Count);
        while (top.Count > 0) largest.Add(top.Dequeue());
        largest.Reverse();
        report.LargestFiles.AddRange(largest);
        progress?.Report(scanned);
        return report;
    }

    private static IEnumerable<DeleteService.WalkEntry> SafeEnumerate(string dir)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = 0 };
        return new System.IO.Enumeration.FileSystemEnumerable<DeleteService.WalkEntry>(dir,
            (ref System.IO.Enumeration.FileSystemEntry e) =>
                new DeleteService.WalkEntry(e.ToFullPath(), e.IsDirectory, e.IsDirectory ? 0 : e.Length, e.Attributes), options);
    }
}
