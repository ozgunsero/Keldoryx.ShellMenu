using System.Buffers.Binary;
using System.Text;
using Keldoryx.ShellMenu.Core.Interop;
using static Keldoryx.ShellMenu.Core.Interop.NativeMethods;

namespace Keldoryx.ShellMenu.Core.Services;

public enum LinkKind { None, SymbolicLink, Junction, HardLink }

public sealed record LinkInfo(string Path, LinkKind Kind, string? Target, bool IsBroken, int HardLinkCount, bool IsDirectory)
{
    public string KindDisplay => Kind switch
    {
        LinkKind.SymbolicLink => "Sembolik bağlantı",
        LinkKind.Junction => "Junction (bağlantı noktası)",
        LinkKind.HardLink => $"Hard link ({HardLinkCount} ad)",
        _ => "Normal öğe",
    };
}

/// <summary>Symlink / Junction / Hard link oluşturma, inceleme ve kırık bağlantı taraması.</summary>
public sealed class LinkService
{
    public LinkInfo Inspect(string path)
    {
        string lp = PathUtil.ToLongPath(path);
        var attrs = File.GetAttributes(lp);
        bool isDir = attrs.HasFlag(FileAttributes.Directory);

        if (attrs.HasFlag(FileAttributes.ReparsePoint))
        {
            uint tag = GetReparseTag(lp);
            var kind = tag switch
            {
                IO_REPARSE_TAG_SYMLINK => LinkKind.SymbolicLink,
                IO_REPARSE_TAG_MOUNT_POINT => LinkKind.Junction,
                _ => LinkKind.None,
            };
            if (kind == LinkKind.None) return new LinkInfo(path, LinkKind.None, null, false, 1, isDir);

            FileSystemInfo fsi = isDir ? new DirectoryInfo(lp) : new FileInfo(lp);
            string? target = fsi.LinkTarget;
            string? resolved = ResolveTarget(path, target);
            bool broken = resolved is null || !(File.Exists(PathUtil.ToLongPath(resolved)) || Directory.Exists(PathUtil.ToLongPath(resolved)));
            return new LinkInfo(path, kind, target is null ? null : PathUtil.StripLongPrefix(target), broken, 1, isDir);
        }

        if (!isDir)
        {
            int links = GetHardLinkCount(lp);
            if (links > 1) return new LinkInfo(path, LinkKind.HardLink, null, false, links, false);
        }
        return new LinkInfo(path, LinkKind.None, null, false, 1, isDir);
    }

    /// <summary>Sembolik bağlantı oluşturur. Yönetici ya da Geliştirici Modu gerekir.</summary>
    public void CreateSymbolicLink(string linkPath, string targetPath, bool relative = false)
    {
        EnsureFree(linkPath);
        string full = PathUtil.Normalize(targetPath);
        string stored = relative ? Path.GetRelativePath(Path.GetDirectoryName(PathUtil.Normalize(linkPath))!, full) : full;
        if (Directory.Exists(full)) Directory.CreateSymbolicLink(linkPath, stored);
        else if (File.Exists(full)) File.CreateSymbolicLink(linkPath, stored);
        else throw new FileNotFoundException("Hedef bulunamadı.", targetPath);
    }

    /// <summary>Klasör bağlantı noktası (junction) oluşturur. Ayrıcalık gerektirmez; hedef yerel bir klasör olmalıdır.</summary>
    public unsafe void CreateJunction(string linkPath, string targetDirectory)
    {
        string target = PathUtil.Normalize(targetDirectory);
        if (!Directory.Exists(target)) throw new DirectoryNotFoundException($"Hedef klasör bulunamadı: {targetDirectory}");
        if (target.StartsWith(@"\\", StringComparison.Ordinal)) throw new NotSupportedException("Junction hedefi ağ yolu olamaz; sembolik bağlantı kullanın.");
        EnsureFree(linkPath);

        string lp = PathUtil.ToLongPath(linkPath);
        Directory.CreateDirectory(lp);
        try
        {
            string subst = @"\??\" + target;
            string print = target;
            byte[] substBytes = Encoding.Unicode.GetBytes(subst);
            byte[] printBytes = Encoding.Unicode.GetBytes(print);
            int pathBufferLen = substBytes.Length + 2 + printBytes.Length + 2;
            int dataLen = 8 + pathBufferLen;
            byte[] buffer = new byte[8 + dataLen];
            var span = buffer.AsSpan();
            BinaryPrimitives.WriteUInt32LittleEndian(span, IO_REPARSE_TAG_MOUNT_POINT);
            BinaryPrimitives.WriteUInt16LittleEndian(span[4..], (ushort)dataLen);
            BinaryPrimitives.WriteUInt16LittleEndian(span[8..], 0);                               // SubstituteNameOffset
            BinaryPrimitives.WriteUInt16LittleEndian(span[10..], (ushort)substBytes.Length);      // SubstituteNameLength
            BinaryPrimitives.WriteUInt16LittleEndian(span[12..], (ushort)(substBytes.Length + 2)); // PrintNameOffset
            BinaryPrimitives.WriteUInt16LittleEndian(span[14..], (ushort)printBytes.Length);      // PrintNameLength
            substBytes.CopyTo(span[16..]);
            printBytes.CopyTo(span[(16 + substBytes.Length + 2)..]);

            using var handle = CreateFile(lp, GENERIC_WRITE, FILE_SHARE_ALL, 0, OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, 0);
            if (handle.IsInvalid) throw LastError("Junction açılamadı");
            fixed (byte* p = buffer)
            {
                if (!DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, p, buffer.Length, 0, 0, out _, 0))
                    throw LastError("Junction oluşturulamadı");
            }
        }
        catch
        {
            try { Directory.Delete(lp); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>Hard link oluşturur (aynı birimde, yalnızca dosyalar).</summary>
    public void CreateHardLink(string linkPath, string targetFile)
    {
        string target = PathUtil.ToLongPath(targetFile);
        if (!File.Exists(target)) throw new FileNotFoundException("Hedef dosya bulunamadı (hard link yalnızca dosyalar içindir).", targetFile);
        EnsureFree(linkPath);
        if (!NativeMethods.CreateHardLink(PathUtil.ToLongPath(linkPath), target, 0))
            throw LastError("Hard link oluşturulamadı");
    }

    /// <summary>Bağlantının kendisini siler; hedefe dokunmaz. Bağlantı değilse reddeder.</summary>
    public void RemoveLink(string linkPath)
    {
        var info = Inspect(linkPath);
        string lp = PathUtil.ToLongPath(linkPath);
        switch (info.Kind)
        {
            case LinkKind.SymbolicLink or LinkKind.Junction:
                if (info.IsDirectory) Directory.Delete(lp, recursive: false);
                else File.Delete(lp);
                break;
            case LinkKind.HardLink:
                File.Delete(lp);   // diğer adlar veriyi korur
                break;
            default:
                throw new InvalidOperationException($"Bağlantı değil, silinmedi: {linkPath}");
        }
    }

    /// <summary>Hard link'in tüm adlarını (aynı birimde) döndürür.</summary>
    public unsafe IReadOnlyList<string> GetHardLinkPaths(string path)
    {
        string full = PathUtil.Normalize(path);
        string root = Path.GetPathRoot(full)!.TrimEnd('\\');
        var list = new List<string>();
        char* buf = stackalloc char[32768];
        uint len = 32768;
        nint find = FindFirstFileName(PathUtil.ToLongPath(full), 0, ref len, buf);
        if (find == INVALID_HANDLE_VALUE) return [full];
        try
        {
            do
            {
                list.Add(root + new string(buf, 0, (int)len).TrimEnd('\0'));
                len = 32768;
            } while (FindNextFileName(find, ref len, buf));
        }
        finally
        {
            FindClose(find);
        }
        return list;
    }

    /// <summary>Klasörde hedefi olmayan sembolik bağlantı ve junction'ları bulur.</summary>
    public IReadOnlyList<LinkInfo> FindBrokenLinks(string directory, bool recursive, CancellationToken ct = default)
    {
        var broken = new List<LinkInfo>();
        string root = PathUtil.ToLongPath(directory);
        var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var links = new System.IO.Enumeration.FileSystemEnumerable<string>(root, (ref System.IO.Enumeration.FileSystemEntry e) => e.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) != 0,
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
        foreach (string p in links)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var info = Inspect(PathUtil.StripLongPrefix(p));
                if (info.Kind is LinkKind.SymbolicLink or LinkKind.Junction && info.IsBroken) broken.Add(info);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return broken;
    }

    internal static string? ResolveTarget(string linkPath, string? target)
    {
        if (string.IsNullOrEmpty(target)) return null;
        string t = PathUtil.StripLongPrefix(target);
        if (t.StartsWith(@"Volume{", StringComparison.OrdinalIgnoreCase)) return @"\\?\" + t;
        if (Path.IsPathFullyQualified(t)) return t;
        string? dir = Path.GetDirectoryName(PathUtil.Normalize(linkPath));
        return dir is null ? null : Path.GetFullPath(Path.Combine(dir, t));
    }

    private static void EnsureFree(string linkPath)
    {
        string lp = PathUtil.ToLongPath(linkPath);
        if (File.Exists(lp) || Directory.Exists(lp)) throw new IOException($"Bu adda bir öğe zaten var: {linkPath}");
        string? parent = Path.GetDirectoryName(lp);
        if (parent is not null && !Directory.Exists(parent)) throw new DirectoryNotFoundException($"Üst klasör yok: {parent}");
    }

    private static uint GetReparseTag(string lp)
    {
        nint h = FindFirstFileEx(lp, 1 /*FindExInfoBasic*/, out WIN32_FIND_DATA data, 0, 0, 0);
        if (h == INVALID_HANDLE_VALUE) return 0;
        FindClose(h);
        return (data.dwFileAttributes & (uint)FileAttributes.ReparsePoint) != 0 ? data.dwReserved0 : 0;
    }

    private static int GetHardLinkCount(string lp)
    {
        using var h = CreateFile(lp, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (h.IsInvalid) return 1;
        return GetFileInformationByHandle(h, out var info) ? (int)info.NumberOfLinks : 1;
    }
}
