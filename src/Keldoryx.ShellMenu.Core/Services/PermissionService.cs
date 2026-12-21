using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Keldoryx.ShellMenu.Core.Interop;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record AclEntryInfo(
    string Identity,
    string? Sid,
    FileSystemRights Rights,
    AccessControlType Type,
    bool IsInherited,
    InheritanceFlags InheritanceFlags,
    PropagationFlags PropagationFlags)
{
    public string RightsDisplay => PermissionService.DescribeRights(Rights);
    public string TypeDisplay => Type == AccessControlType.Allow ? "İzin ver" : "Reddet";
}

public sealed record AclSummary(string Path, string? Owner, bool InheritanceEnabled, IReadOnlyList<AclEntryInfo> Entries, string Sddl);

public sealed class AclBackupEntry
{
    public string Path { get; set; } = "";
    public string Sddl { get; set; } = "";
    public bool IsDirectory { get; set; }
}

/// <summary>Geri alınabilir ACL yedeği (sahip + DACL, SDDL biçiminde).</summary>
public sealed class AclBackup
{
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public string? Reason { get; set; }
    public List<AclBackupEntry> Entries { get; set; } = [];
}

/// <summary>"Yetkileri Değiştir": sahiplik alma, izin/kalıtım düzenleme ve ACL yedekleme/geri yükleme.</summary>
public sealed class PermissionService
{
    private const AccessControlSections OwnerAndDacl = AccessControlSections.Owner | AccessControlSections.Access;

    public AclSummary Read(string path)
    {
        var sec = GetSecurity(path, OwnerAndDacl);
        string? owner = TryTranslate(sec.GetOwner(typeof(SecurityIdentifier)));
        var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(r => new AclEntryInfo(TryTranslate(r.IdentityReference) ?? r.IdentityReference.Value, r.IdentityReference.Value,
                r.FileSystemRights, r.AccessControlType, r.IsInherited, r.InheritanceFlags, r.PropagationFlags))
            .ToList();
        return new AclSummary(path, owner, !sec.AreAccessRulesProtected, rules, sec.GetSecurityDescriptorSddlForm(OwnerAndDacl));
    }

    /// <summary>Yolların (isteğe bağlı alt öğeleriyle) ACL'lerini JSON dosyasına yedekler ve dosya yolunu döndürür.</summary>
    public string Backup(IEnumerable<string> paths, string backupDir, bool recursive, string? reason = null)
    {
        Privileges.EnableAll(Privileges.Backup);
        var backup = new AclBackup { Reason = reason };
        foreach (string root in paths)
        {
            foreach (string p in Expand(root, recursive))
            {
                try
                {
                    var sec = GetSecurity(p, OwnerAndDacl);
                    backup.Entries.Add(new AclBackupEntry { Path = p, Sddl = sec.GetSecurityDescriptorSddlForm(OwnerAndDacl), IsDirectory = IsDirectory(p) });
                }
                catch (UnauthorizedAccessException)
                {
                    // Okunamayan öğe: sahiplik alındıktan sonra erişilebilir olacak; yedeklenemediğini işaretle.
                    backup.Entries.Add(new AclBackupEntry { Path = p, Sddl = "", IsDirectory = IsDirectory(p) });
                }
            }
        }
        Directory.CreateDirectory(backupDir);
        string file = Path.Combine(backupDir, $"acl-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(backup, CoreJsonContext.Default.AclBackup));
        return file;
    }

    public static AclBackup LoadBackup(string file)
        => JsonSerializer.Deserialize(File.ReadAllText(file), CoreJsonContext.Default.AclBackup) ?? new AclBackup();

    /// <summary>Yedekteki DACL'leri (ve farklıysa sahibi) geri yükler. Hata veren öğeleri döndürür.</summary>
    public IReadOnlyList<string> Restore(string backupFile)
    {
        Privileges.EnableAll(Privileges.Restore, Privileges.TakeOwnership);
        var backup = LoadBackup(backupFile);
        var errors = new List<string>();
        // Önce derindeki öğeler: üst klasörün DACL'i alt öğeleri etkilemesin diye sondan başa.
        foreach (var e in backup.Entries.Where(e => e.Sddl.Length > 0).OrderByDescending(e => e.Path.Length))
        {
            try
            {
                var target = NewSecurity(e.IsDirectory);
                target.SetSecurityDescriptorSddlForm(e.Sddl, OwnerAndDacl);
                var current = GetSecurity(e.Path, AccessControlSections.Owner);
                bool ownerDiffers = current.GetOwner(typeof(SecurityIdentifier)) != target.GetOwner(typeof(SecurityIdentifier));
                var write = NewSecurity(e.IsDirectory);
                write.SetSecurityDescriptorSddlForm(e.Sddl, ownerDiffers ? OwnerAndDacl : AccessControlSections.Access);
                SetSecurity(e.Path, write);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PrivilegeNotHeldException or InvalidOperationException)
            {
                errors.Add($"{e.Path}: {ex.Message}");
            }
        }
        return errors;
    }

    /// <summary>Sahipliği alır (SeTakeOwnershipPrivilege, yönetici gerekir) ve isteğe bağlı tam denetim verir.</summary>
    public IReadOnlyList<string> TakeOwnership(string path, bool recursive, bool grantFullControl, SecurityIdentifier? newOwner = null)
    {
        Privileges.EnableAll(Privileges.TakeOwnership, Privileges.Restore);
        newOwner ??= WindowsIdentity.GetCurrent().User!;
        var errors = new List<string>();
        TakeOwnershipCore(path, recursive, grantFullControl, newOwner, errors, isRoot: true);
        return errors;
    }

    private void TakeOwnershipCore(string path, bool recursive, bool grant, SecurityIdentifier owner, List<string> errors, bool isRoot)
    {
        bool isDir = IsDirectory(path);
        try
        {
            var sec = NewSecurity(isDir);
            sec.SetOwner(owner);
            SetSecurity(path, sec);
            if (grant) AddRuleCore(path, owner, FileSystemRights.FullControl, AccessControlType.Allow, isDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PrivilegeNotHeldException)
        {
            if (isRoot) throw;
            errors.Add($"{path}: {ex.Message}");
            return;
        }

        if (!recursive || !isDir || IsReparsePoint(path)) return;
        IEnumerable<string> children;
        try { children = Directory.EnumerateFileSystemEntries(PathUtil.ToLongPath(path)).ToList(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { errors.Add($"{path}: {ex.Message}"); return; }
        foreach (var c in children) TakeOwnershipCore(c, recursive, grant, owner, errors, isRoot: false);
    }

    public void AddRule(string path, string identity, FileSystemRights rights, AccessControlType type, bool inheritToChildren = true)
    {
        var sid = ResolveIdentity(identity);
        AddRuleCore(path, sid, rights, type, inheritToChildren && IsDirectory(path));
    }

    private static void AddRuleCore(string path, SecurityIdentifier sid, FileSystemRights rights, AccessControlType type, bool inherit)
    {
        bool isDir = IsDirectory(path);
        var sec = GetSecurity(path, AccessControlSections.Access);
        var flags = inherit && isDir ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
        sec.AddAccessRule(new FileSystemAccessRule(sid, rights, flags, PropagationFlags.None, type));
        SetSecurity(path, sec);
    }

    /// <summary>Kimliğe ait tüm açık (kalıtılmamış) kuralları kaldırır.</summary>
    public int RemoveRules(string path, string identity)
    {
        var sid = ResolveIdentity(identity);
        var sec = GetSecurity(path, AccessControlSections.Access);
        int before = sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count;
        sec.PurgeAccessRules(sid);
        int after = sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count;
        SetSecurity(path, sec);
        return before - after;
    }

    /// <summary>Kalıtımı aç/kapat. Kapatırken preserveInherited=true ise kalıtılan kurallar açık kurala dönüştürülür.</summary>
    public void SetInheritance(string path, bool enabled, bool preserveInherited = true)
    {
        var sec = GetSecurity(path, AccessControlSections.Access);
        sec.SetAccessRuleProtection(!enabled, preserveInherited);
        SetSecurity(path, sec);
    }

    /// <summary>icacls /reset benzeri: açık kuralları kaldırır ve kalıtımı etkinleştirir.</summary>
    public IReadOnlyList<string> ResetToInherited(string path, bool recursive)
    {
        var errors = new List<string>();
        foreach (var p in Expand(path, recursive))
        {
            try
            {
                var sec = NewSecurity(IsDirectory(p));
                sec.SetAccessRuleProtection(false, false);
                // Boş DACL + korumasız: yalnızca kalıtılan kurallar kalır.
                sec.SetSecurityDescriptorSddlForm("D:AI", AccessControlSections.Access);
                SetSecurity(p, sec);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                errors.Add($"{p}: {ex.Message}");
            }
        }
        return errors;
    }

    public static SecurityIdentifier ResolveIdentity(string identity)
    {
        identity = identity.Trim();
        if (identity.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return new SecurityIdentifier(identity);
        return identity.ToUpperInvariant() switch
        {
            "EVERYONE" or "HERKES" => new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            "USERS" or "KULLANICILAR" => new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            "ADMINISTRATORS" or "YÖNETICILER" or "YÖNETİCİLER" => new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            "SYSTEM" => new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            "AUTHENTICATED USERS" => new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            "ME" or "BEN" => WindowsIdentity.GetCurrent().User!,
            _ => (SecurityIdentifier)new NTAccount(identity).Translate(typeof(SecurityIdentifier)),
        };
    }

    public static string DescribeRights(FileSystemRights r)
    {
        const FileSystemRights sync = FileSystemRights.Synchronize;
        r &= ~sync;
        if ((r & FileSystemRights.FullControl & ~sync) == (FileSystemRights.FullControl & ~sync)) return "Tam denetim";
        if ((r & (FileSystemRights.Modify & ~sync)) == (FileSystemRights.Modify & ~sync)) return "Değiştirme";
        if ((r & (FileSystemRights.ReadAndExecute & ~sync)) == (FileSystemRights.ReadAndExecute & ~sync))
            return (r & FileSystemRights.Write) == FileSystemRights.Write ? "Okuma, yürütme ve yazma" : "Okuma ve yürütme";
        if ((r & (FileSystemRights.Read & ~sync)) == (FileSystemRights.Read & ~sync)) return "Okuma";
        if ((r & (FileSystemRights.Write & ~sync)) == (FileSystemRights.Write & ~sync)) return "Yazma";
        // Genel haklar (GENERIC_ALL vb.) sayısal olarak gelebilir.
        if (((int)r & unchecked((int)0x10000000)) != 0) return "Tam denetim (genel)";
        return "Özel: " + r;
    }

    // ---- yardımcılar ----

    private static IEnumerable<string> Expand(string root, bool recursive)
    {
        yield return root;
        if (!recursive || !IsDirectory(root) || IsReparsePoint(root)) yield break;
        foreach (var e in DeleteService.Walk(PathUtil.ToLongPath(root))) yield return PathUtil.StripLongPrefix(e.FullPath);
    }

    private static bool IsDirectory(string p) => Directory.Exists(PathUtil.ToLongPath(p));

    private static bool IsReparsePoint(string p) => File.GetAttributes(PathUtil.ToLongPath(p)).HasFlag(FileAttributes.ReparsePoint);

    private static FileSystemSecurity NewSecurity(bool isDir) => isDir ? new DirectorySecurity() : new FileSecurity();

    private static FileSystemSecurity GetSecurity(string path, AccessControlSections sections)
    {
        string lp = PathUtil.ToLongPath(path);
        return Directory.Exists(lp)
            ? new DirectoryInfo(lp).GetAccessControl(sections)
            : new FileInfo(lp).GetAccessControl(sections);
    }

    private static void SetSecurity(string path, FileSystemSecurity sec)
    {
        string lp = PathUtil.ToLongPath(path);
        if (sec is DirectorySecurity ds) new DirectoryInfo(lp).SetAccessControl(ds);
        else new FileInfo(lp).SetAccessControl((FileSecurity)sec);
    }

    private static string? TryTranslate(IdentityReference? id)
    {
        if (id is null) return null;
        try { return id.Translate(typeof(NTAccount)).Value; }
        catch (IdentityNotMappedException) { return id.Value; }
        catch (SystemException) { return id.Value; }
    }
}
