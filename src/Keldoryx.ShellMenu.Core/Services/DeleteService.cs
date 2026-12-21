using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Operations;
using static Keldoryx.ShellMenu.Core.Interop.NativeMethods;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record DeleteItemAnalysis(
    string Path,
    bool Exists,
    bool IsDirectory,
    bool IsReparsePoint,
    FileAttributes Attributes,
    int FileCount,
    int DirectoryCount,
    long TotalBytes,
    int LockedFileCount,
    IReadOnlyList<LockingProcess> Lockers,
    bool ScanTruncated);

public sealed class DeleteOptions
{
    /// <summary>Kalıcı silmek yerine Geri Dönüşüm Kutusu'na gönder.</summary>
    public bool UseRecycleBin { get; init; }
    /// <summary>Kilitleyen işlemleri Restart Manager ile kapat ve yeniden dene.</summary>
    public bool CloseLockingProcesses { get; init; }
    /// <summary>Silinemeyen öğeleri yeniden başlatmada silinmek üzere zamanla (yönetici gerekir).</summary>
    public bool ScheduleOnReboot { get; init; }
    /// <summary>Erişim reddedilirse öğenin sahipliğini alıp tam denetim ver ve yeniden dene (yönetici gerekir).</summary>
    public bool TakeOwnershipOnDenied { get; init; }
}

public enum DeleteStatus { Deleted, Recycled, ScheduledOnReboot, NotFound, Failed }

public sealed class DeleteItemResult
{
    public string Path { get; set; } = "";
    public DeleteStatus Status { get; set; }
    public string? Error { get; set; }
    public bool AccessDenied { get; set; }
    public int FailedChildren { get; set; }
}

public sealed class DeleteResult
{
    public List<DeleteItemResult> Items { get; set; } = [];
    public bool AllSucceeded => Items.All(i => i.Status is not DeleteStatus.Failed);
    public bool AnyAccessDenied => Items.Any(i => i.AccessDenied);
}

/// <summary>"Silmeye Zorla": öznitelik temizleme, kilit tespiti, kalıcı silme ve yeniden başlatmada silme.</summary>
public sealed class DeleteService
{
    private const FileAttributes Blocking = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;

    public IReadOnlyList<DeleteItemAnalysis> Analyze(IEnumerable<string> paths, int maxFilesForLockScan = 2000)
        => paths.Select(p => AnalyzeOne(p, maxFilesForLockScan)).ToList();

    private static DeleteItemAnalysis AnalyzeOne(string path, int maxFiles)
    {
        string lp = PathUtil.ToLongPath(path);
        var info = new FileInfo(lp);
        if (!info.Exists && !Directory.Exists(lp))
            return new DeleteItemAnalysis(path, false, false, false, 0, 0, 0, 0, 0, [], false);

        FileAttributes attrs = File.GetAttributes(lp);
        bool isDir = attrs.HasFlag(FileAttributes.Directory);
        bool isReparse = attrs.HasFlag(FileAttributes.ReparsePoint);
        var files = new List<string>();
        int fileCount = 0, dirCount = 0;
        long bytes = 0;
        bool truncated = false;

        if (!isDir)
        {
            fileCount = 1;
            bytes = isReparse ? 0 : info.Length;
            files.Add(lp);
        }
        else if (!isReparse)
        {
            foreach (var entry in Walk(lp))
            {
                if (entry.IsDirectory) { dirCount++; continue; }
                fileCount++;
                bytes += entry.Length;
                if (files.Count < maxFiles) files.Add(entry.FullPath);
                else truncated = true;
            }
        }

        int locked = files.Count(LockDetector.IsFileLocked);
        IReadOnlyList<LockingProcess> lockers = locked > 0 ? LockDetector.FindLockers(files) : [];
        return new DeleteItemAnalysis(path, true, isDir, isReparse, attrs, fileCount, dirCount, bytes, locked, lockers, truncated);
    }

    public DeleteResult Delete(IEnumerable<string> paths, DeleteOptions options)
    {
        var result = new DeleteResult();
        foreach (string path in paths)
        {
            if (PathUtil.IsDriveRoot(path))
            {
                result.Items.Add(new DeleteItemResult { Path = path, Status = DeleteStatus.Failed, Error = "Sürücü kökü silinemez." });
                continue;
            }
            result.Items.Add(options.UseRecycleBin ? Recycle(path) : DeleteOne(path, options));
        }
        return result;
    }

    private static DeleteItemResult Recycle(string path)
    {
        var item = new DeleteItemResult { Path = path };
        string lp = PathUtil.ToLongPath(path);
        if (!File.Exists(lp) && !Directory.Exists(lp)) { item.Status = DeleteStatus.NotFound; return item; }
        ClearAttributes(lp);
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = PathUtil.StripLongPrefix(path) + "\0\0",
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI),
        };
        int rc = SHFileOperation(ref op);
        if (rc == 0 && !op.fAnyOperationsAborted) item.Status = DeleteStatus.Recycled;
        else
        {
            item.Status = DeleteStatus.Failed;
            item.Error = $"Geri Dönüşüm Kutusu'na taşınamadı (kod 0x{rc:X}).";
            item.AccessDenied = rc == ERROR_ACCESS_DENIED || rc == 0x78;
        }
        return item;
    }

    private static DeleteItemResult DeleteOne(string path, DeleteOptions options)
    {
        var item = new DeleteItemResult { Path = path };
        string lp = PathUtil.ToLongPath(path);
        FileAttributes attrs;
        try { attrs = File.GetAttributes(lp); }
        catch (FileNotFoundException) { item.Status = DeleteStatus.NotFound; return item; }
        catch (DirectoryNotFoundException) { item.Status = DeleteStatus.NotFound; return item; }

        var failures = new List<(string Path, Exception Error)>();
        DeleteEntry(lp, attrs, options, failures);

        if (failures.Count == 0) { item.Status = DeleteStatus.Deleted; return item; }

        if (options.ScheduleOnReboot && ScheduleRemaining(lp, failures))
        {
            item.Status = DeleteStatus.ScheduledOnReboot;
            item.Error = $"{failures.Count} öğe yeniden başlatmada silinecek.";
            return item;
        }

        item.Status = DeleteStatus.Failed;
        item.FailedChildren = failures.Count;
        item.AccessDenied = failures.Any(f => ErrorClassifier.IsAccessProblem(f.Error));
        var first = failures[0];
        item.Error = $"{failures.Count} öğe silinemedi. İlk hata: {PathUtil.StripLongPrefix(first.Path)} — {first.Error.Message}";
        return item;
    }

    /// <summary>Özyinelemeli silme. Bağlantı noktalarının (junction/symlink) hedefine asla inilmez; yalnızca bağlantı silinir.</summary>
    private static void DeleteEntry(string lp, FileAttributes attrs, DeleteOptions options, List<(string, Exception)> failures)
    {
        bool isDir = attrs.HasFlag(FileAttributes.Directory);
        bool isReparse = attrs.HasFlag(FileAttributes.ReparsePoint);
        TryClear(lp, attrs);

        if (isDir && !isReparse)
        {
            IEnumerable<string> children;
            try { children = Directory.EnumerateFileSystemEntries(lp).ToList(); }
            catch (UnauthorizedAccessException) when (options.TakeOwnershipOnDenied && TryTakeOwnership(lp))
            {
                try { children = Directory.EnumerateFileSystemEntries(lp).ToList(); }
                catch (Exception ex) { failures.Add((lp, ex)); return; }
            }
            catch (Exception ex) { failures.Add((lp, ex)); return; }

            foreach (string child in children)
            {
                FileAttributes ca;
                try { ca = File.GetAttributes(child); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
                catch (Exception ex) { failures.Add((child, ex)); continue; }
                DeleteEntry(child, ca, options, failures);
            }
        }

        RunWithLockRetry(lp, isDir, options, failures);
    }

    private static void RunWithLockRetry(string lp, bool isDir, DeleteOptions options, List<(string, Exception)> failures)
    {
        try
        {
            RemoveSingle(lp, isDir);
        }
        catch (IOException ex) when (!isDir && options.CloseLockingProcesses && ErrorClassifier.IsLockProblem(ex))
        {
            LockDetector.ShutdownLockers([lp]);
            try { RemoveSingle(lp, isDir); }
            catch (Exception retry) { failures.Add((lp, retry)); }
        }
        catch (Exception ex) when (options.TakeOwnershipOnDenied && ErrorClassifier.IsAccessProblem(ex) && TryTakeOwnership(lp))
        {
            try { RemoveSingle(lp, isDir); }
            catch (Exception retry) when (retry is IOException or UnauthorizedAccessException) { failures.Add((lp, retry)); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failures.Add((lp, ex));
        }
    }

    /// <summary>Yalnızca silinecek öğenin kendisinin sahipliğini alır ve tam denetim verir (silme alanı dışına dokunmaz).</summary>
    private static bool TryTakeOwnership(string lp)
    {
        try
        {
            if (!Privileges.TryEnable(Privileges.TakeOwnership)) return false;
            new PermissionService().TakeOwnership(PathUtil.StripLongPrefix(lp), recursive: false, grantFullControl: true);
            TryClear(lp, File.GetAttributes(lp));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.AccessControl.PrivilegeNotHeldException)
        {
            return false;
        }
    }

    private static void RemoveSingle(string lp, bool isDir)
    {
        if (isDir) Directory.Delete(lp, recursive: false);   // reparse noktalarında bağlantının kendisini siler
        else File.Delete(lp);
    }

    private static bool ScheduleRemaining(string root, List<(string Path, Exception Error)> failures)
    {
        // MoveFileEx(NULL, DELAY_UNTIL_REBOOT) HKLM'ye yazar: yönetici gerekir. Önce dosyalar, sonra klasörler (derinden yukarı).
        bool ok = true;
        var targets = failures.Select(f => f.Path).Append(root).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(p => p.Length);
        foreach (string p in targets)
        {
            if (!File.Exists(p) && !Directory.Exists(p)) continue;
            ok &= MoveFileEx(p, null, MOVEFILE_DELAY_UNTIL_REBOOT);
        }
        return ok;
    }

    private static void TryClear(string lp, FileAttributes attrs)
    {
        if ((attrs & Blocking) == 0) return;
        try { File.SetAttributes(lp, attrs & ~Blocking); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void ClearAttributes(string lp)
    {
        try
        {
            var a = File.GetAttributes(lp);
            TryClear(lp, a);
            if (a.HasFlag(FileAttributes.Directory) && !a.HasFlag(FileAttributes.ReparsePoint))
            {
                foreach (var e in Walk(lp)) TryClear(e.FullPath, e.Attributes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal readonly record struct WalkEntry(string FullPath, bool IsDirectory, long Length, FileAttributes Attributes);

    /// <summary>Reparse noktalarına girmeyen, erişilemeyen klasörleri atlayan dolaşma.</summary>
    internal static IEnumerable<WalkEntry> Walk(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
        };
        var enumerable = new System.IO.Enumeration.FileSystemEnumerable<WalkEntry>(root,
            (ref System.IO.Enumeration.FileSystemEntry e) =>
                new WalkEntry(e.ToFullPath(), e.IsDirectory, e.IsDirectory ? 0 : e.Length, e.Attributes), options)
        {
            // Junction/symlink hedeflerine asla inme: silme ve analiz yalnızca bağlantının kendisini görür.
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) =>
                (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
        return enumerable;
    }
}
