using System.Globalization;
using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Services;

/// <summary>Yerel saatle tarih değişikliği; null = dokunma.</summary>
public sealed record DateChange(DateTime? Created = null, DateTime? Modified = null, DateTime? Accessed = null)
{
    public bool IsEmpty => Created is null && Modified is null && Accessed is null;
}

public sealed record FileDates(DateTime Created, DateTime Modified, DateTime Accessed);

/// <summary>Oluşturulma / değiştirilme / erişim tarihlerini toplu değiştirir; eski değerler geri alınabilir.</summary>
public sealed class FileDateService
{
    public FileDates Get(string path)
    {
        string lp = PathUtil.ToLongPath(path);
        return new FileDates(File.GetCreationTime(lp), File.GetLastWriteTime(lp), File.GetLastAccessTime(lp));
    }

    public List<UndoItem> Apply(IEnumerable<string> paths, DateChange change, bool recursive, List<string> errors)
    {
        var undo = new List<UndoItem>();
        if (change.IsEmpty) return undo;
        foreach (string root in paths)
        {
            string lp = PathUtil.ToLongPath(root);
            ApplyOne(lp, change, undo, errors);
            if (!recursive || !Directory.Exists(lp)) continue;
            try
            {
                if (File.GetAttributes(lp).HasFlag(FileAttributes.ReparsePoint)) continue;
                foreach (var e in DeleteService.Walk(lp)) ApplyOne(e.FullPath, change, undo, errors);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{root}: {ex.Message}");
            }
        }
        return undo;
    }

    private static void ApplyOne(string lp, DateChange change, List<UndoItem> undo, List<string> errors)
    {
        try
        {
            bool dir = Directory.Exists(lp);
            var item = new UndoItem
            {
                Path = PathUtil.StripLongPrefix(lp),
                Values =
                {
                    ["c"] = File.GetCreationTimeUtc(lp).Ticks.ToString(CultureInfo.InvariantCulture),
                    ["m"] = File.GetLastWriteTimeUtc(lp).Ticks.ToString(CultureInfo.InvariantCulture),
                    ["a"] = File.GetLastAccessTimeUtc(lp).Ticks.ToString(CultureInfo.InvariantCulture),
                },
            };
            Set(lp, dir, change.Created?.ToUniversalTime(), change.Modified?.ToUniversalTime(), change.Accessed?.ToUniversalTime());
            undo.Add(item);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            errors.Add($"{PathUtil.StripLongPrefix(lp)}: {ex.Message}");
        }
    }

    private static void Set(string lp, bool dir, DateTime? createdUtc, DateTime? modifiedUtc, DateTime? accessedUtc)
    {
        // Salt okunur dosyalarda da çalışır: SetFileTime yalnızca FILE_WRITE_ATTRIBUTES ister.
        if (createdUtc is { } c) { if (dir) Directory.SetCreationTimeUtc(lp, c); else File.SetCreationTimeUtc(lp, c); }
        if (modifiedUtc is { } m) { if (dir) Directory.SetLastWriteTimeUtc(lp, m); else File.SetLastWriteTimeUtc(lp, m); }
        if (accessedUtc is { } a) { if (dir) Directory.SetLastAccessTimeUtc(lp, a); else File.SetLastAccessTimeUtc(lp, a); }
    }

    public static UndoAction ToUndo(List<UndoItem> items) => new() { Kind = UndoKinds.DatesRestore, Items = items };

    public void Restore(IEnumerable<UndoItem> items, List<string> errors)
    {
        foreach (var item in items)
        {
            try
            {
                string lp = PathUtil.ToLongPath(item.Path);
                Set(lp, Directory.Exists(lp), Ticks(item, "c"), Ticks(item, "m"), Ticks(item, "a"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentOutOfRangeException)
            {
                errors.Add($"{item.Path}: {ex.Message}");
            }
        }
    }

    private static DateTime? Ticks(UndoItem item, string key)
        => item.Values.TryGetValue(key, out var v) ? new DateTime(long.Parse(v, CultureInfo.InvariantCulture), DateTimeKind.Utc) : null;
}
