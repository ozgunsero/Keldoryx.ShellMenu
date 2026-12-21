using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Services;

/// <summary>Üç durumlu öznitelik değişikliği: null = dokunma.</summary>
public sealed record AttributeChange(bool? Hidden = null, bool? System = null, bool? ReadOnly = null)
{
    public bool IsEmpty => Hidden is null && System is null && ReadOnly is null;

    public FileAttributes ApplyTo(FileAttributes a)
    {
        a = Set(a, FileAttributes.Hidden, Hidden);
        a = Set(a, FileAttributes.System, System);
        a = Set(a, FileAttributes.ReadOnly, ReadOnly);
        return a;
    }

    private static FileAttributes Set(FileAttributes a, FileAttributes flag, bool? on)
        => on switch { true => a | flag, false => a & ~flag, null => a };
}

public sealed record AttributeChangeResult(string Path, FileAttributes Before, FileAttributes After);

/// <summary>Hidden / System / ReadOnly öznitelikleri; uzun yol (\\?\) destekli ve geri alınabilir.</summary>
public sealed class AttributeService
{
    public FileAttributes Get(string path) => File.GetAttributes(PathUtil.ToLongPath(path));

    public IReadOnlyList<AttributeChangeResult> Apply(IEnumerable<string> paths, AttributeChange change, bool recursive, List<string>? errors = null)
    {
        var results = new List<AttributeChangeResult>();
        if (change.IsEmpty) return results;
        foreach (string root in paths)
        {
            ApplyOne(root, change, results, errors);
            string lp = PathUtil.ToLongPath(root);
            if (!recursive || !Directory.Exists(lp) || Get(root).HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var e in DeleteService.Walk(lp)) ApplyOne(e.FullPath, change, results, errors);
        }
        return results;
    }

    private static void ApplyOne(string path, AttributeChange change, List<AttributeChangeResult> results, List<string>? errors)
    {
        string lp = PathUtil.ToLongPath(path);
        try
        {
            var before = File.GetAttributes(lp);
            var after = change.ApplyTo(before);
            if (after == before) return;
            // Normal: başka öznitelik kalmadıysa Windows "Normal" ister.
            File.SetAttributes(lp, after == 0 ? FileAttributes.Normal : after);
            results.Add(new AttributeChangeResult(PathUtil.StripLongPrefix(lp), before, File.GetAttributes(lp)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (errors is null) throw;
            errors.Add($"{PathUtil.StripLongPrefix(lp)}: {ex.Message}");
        }
    }

    public static UndoAction ToUndo(IEnumerable<AttributeChangeResult> results) => new()
    {
        Kind = UndoKinds.AttributesRestore,
        Items = results.Select(r => new UndoItem { Path = r.Path, Values = { ["attributes"] = ((int)r.Before).ToString() } }).ToList(),
    };

    public void Restore(IEnumerable<UndoItem> items, List<string> errors)
    {
        // Önce derindekiler: ReadOnly klasörler sorun çıkarmasın.
        foreach (var item in items.OrderByDescending(i => i.Path.Length))
        {
            try
            {
                var attrs = (FileAttributes)int.Parse(item.Values["attributes"]);
                File.SetAttributes(PathUtil.ToLongPath(item.Path), attrs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException)
            {
                errors.Add($"{item.Path}: {ex.Message}");
            }
        }
    }
}
