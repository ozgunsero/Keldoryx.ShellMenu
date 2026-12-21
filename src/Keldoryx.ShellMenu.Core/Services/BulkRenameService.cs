using System.Globalization;
using System.Text.RegularExpressions;
using Keldoryx.ShellMenu.Core.Logging;

namespace Keldoryx.ShellMenu.Core.Services;

public enum NameCase { Keep, Lower, Upper, Title }

public enum RenameStatus { Ok, Unchanged, Conflict, Invalid }

/// <summary>
/// Toplu yeniden adlandırma seçenekleri. <see cref="Pattern"/> uzantısız ada uygulanır; uzantı korunur.
/// Belirteçler: {name} özgün ad, {ext} uzantı (noktasız), {n} veya {n:3} sıra numarası (3 hane),
/// {parent} üst klasör adı, {date[:biçim]} değiştirilme, {created[:biçim]} oluşturulma, {now[:biçim]} şimdi.
/// </summary>
public sealed class RenameOptions
{
    public string Pattern { get; set; } = "{name}";
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool UseRegex { get; set; }
    public bool MatchCase { get; set; }
    public NameCase Case { get; set; } = NameCase.Keep;
    public int Start { get; set; } = 1;
    public int Step { get; set; } = 1;
    public bool LowercaseExtension { get; set; }
}

public sealed record RenamePlanItem(string Source, string NewName, string Target, RenameStatus Status, string? Message)
{
    public string OldName => Path.GetFileName(Source.TrimEnd('\\'));
    public bool WillRename => Status == RenameStatus.Ok;
}

public sealed partial class BulkRenameService
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"\{(name|ext|n|parent|date|created|now)(?::([^}]*))?\}", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    /// <summary>Önizleme: hiçbir şeyi değiştirmez. Sıra numarası verilen sırayla atanır.</summary>
    public IReadOnlyList<RenamePlanItem> Plan(IReadOnlyList<string> paths, RenameOptions o)
    {
        var raw = new List<(string Source, string NewName, string? Error)>();
        int n = o.Start;
        foreach (string p in paths)
        {
            string source = PathUtil.StripLongPrefix(PathUtil.FullPathPreservingNames(p)).TrimEnd('\\');
            try
            {
                raw.Add((source, BuildName(source, n, o), null));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or RegexMatchTimeoutException or IOException or UnauthorizedAccessException)
            {
                raw.Add((source, Path.GetFileName(source), ex.Message));
            }
            n += o.Step;
        }

        var sources = new HashSet<string>(raw.Select(r => r.Source), StringComparer.OrdinalIgnoreCase);
        var targetCounts = raw.Where(r => r.Error is null)
            .GroupBy(r => Path.Combine(Path.GetDirectoryName(r.Source)!, r.NewName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var plan = new List<RenamePlanItem>(raw.Count);
        foreach (var (source, newName, error) in raw)
        {
            string dir = Path.GetDirectoryName(source)!;
            string target = Path.Combine(dir, newName);
            if (error is not null) { plan.Add(new(source, newName, target, RenameStatus.Invalid, error)); continue; }
            if (Validate(newName) is { } invalid) { plan.Add(new(source, newName, target, RenameStatus.Invalid, invalid)); continue; }
            if (string.Equals(Path.GetFileName(source), newName, StringComparison.Ordinal))
            {
                plan.Add(new(source, newName, target, RenameStatus.Unchanged, null));
                continue;
            }
            if (targetCounts[target] > 1)
            {
                plan.Add(new(source, newName, target, RenameStatus.Conflict, "Aynı adı alacak başka bir öğe var."));
                continue;
            }
            // Hedefte bir öğe var ve o öğe de yeniden adlandırılmıyorsa çakışma (büyük/küçük harf değişimi hariç).
            bool caseOnly = string.Equals(source, target, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && !sources.Contains(target) && Exists(target))
            {
                plan.Add(new(source, newName, target, RenameStatus.Conflict, "Hedef klasörde bu adda bir öğe zaten var."));
                continue;
            }
            plan.Add(new(source, newName, target, RenameStatus.Ok, null));
        }
        return plan;
    }

    public static string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Ad boş olamaz.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Ad geçersiz karakter içeriyor.";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Ad nokta ya da boşlukla bitemez.";
        if (name is "." or "..") return "Ad geçersiz.";
        string stem = name.Split('.')[0];
        if (Reserved.Contains(stem)) return "Windows'a ayrılmış bir ad.";
        if (name.Length > 255) return "Ad 255 karakterden uzun olamaz.";
        return null;
    }

    private static string BuildName(string source, int number, RenameOptions o)
    {
        string lp = PathUtil.ToLongPath(source);
        bool isDir = Directory.Exists(lp);
        string fileName = Path.GetFileName(source);
        string ext = isDir ? "" : Path.GetExtension(fileName);
        string stem = isDir ? fileName : Path.GetFileNameWithoutExtension(fileName);

        string result = TokenRegex().Replace(o.Pattern ?? "{name}", m =>
        {
            string token = m.Groups[1].Value.ToLowerInvariant();
            string? fmt = m.Groups[2].Success ? m.Groups[2].Value : null;
            return token switch
            {
                "name" => stem,
                "ext" => ext.TrimStart('.'),
                "parent" => Path.GetFileName(Path.GetDirectoryName(source) ?? "") ?? "",
                "n" => fmt is { Length: > 0 } && int.TryParse(fmt, out int width)
                    ? number.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Clamp(width, 1, 12), '0')
                    : number.ToString(CultureInfo.InvariantCulture),
                "date" => FormatDate(File.GetLastWriteTime(lp), fmt),
                "created" => FormatDate(File.GetCreationTime(lp), fmt),
                "now" => FormatDate(DateTime.Now, fmt),
                _ => m.Value,
            };
        });

        if (!string.IsNullOrEmpty(o.Find))
        {
            if (o.UseRegex)
            {
                var opts = o.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                result = Regex.Replace(result, o.Find, o.Replace ?? "", opts, TimeSpan.FromSeconds(1));
            }
            else
            {
                result = result.Replace(o.Find, o.Replace ?? "", o.MatchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase);
            }
        }

        var culture = CultureInfo.CurrentCulture;
        result = o.Case switch
        {
            NameCase.Lower => result.ToLower(culture),
            NameCase.Upper => result.ToUpper(culture),
            NameCase.Title => culture.TextInfo.ToTitleCase(result.ToLower(culture)),
            _ => result,
        };
        if (o.LowercaseExtension) ext = ext.ToLowerInvariant();
        return result.Trim() + ext;
    }

    private static string FormatDate(DateTime value, string? format)
        => value.ToString(string.IsNullOrEmpty(format) ? "yyyy-MM-dd" : format, CultureInfo.CurrentCulture);

    private static bool Exists(string path)
    {
        string lp = PathUtil.ToLongPath(path);
        return File.Exists(lp) || Directory.Exists(lp);
    }

    /// <summary>
    /// İki aşamada uygular (önce geçici adlara, sonra hedeflere): a→b, b→a gibi takaslar da çalışır.
    /// Başarılı (kaynak, hedef) çiftlerini döndürür; başarısız olanlar geri alınmaya çalışılır.
    /// </summary>
    public IReadOnlyList<(string Source, string Target)> Apply(IReadOnlyList<(string Source, string Target)> pairs, List<string> errors)
    {
        var staged = new List<(string Source, string Temp, string Target)>();
        foreach (var (source, target) in pairs)
        {
            string temp = Path.Combine(Path.GetDirectoryName(source)!, $".kldren-{Guid.NewGuid():N}");
            try
            {
                Move(source, temp);
                staged.Add((source, temp, target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{source}: {ex.Message}");
            }
        }

        var done = new List<(string, string)>();
        foreach (var (source, temp, target) in staged)
        {
            try
            {
                if (Exists(target)) throw new IOException($"Hedef zaten var: {target}");
                Move(temp, target);
                done.Add((source, target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{source}: {ex.Message}");
                try { Move(temp, source); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{temp}: geri alınamadı ({back.Message}).");
                }
            }
        }
        return done;
    }

    private static void Move(string from, string to)
    {
        string a = PathUtil.ToLongPath(from), b = PathUtil.ToLongPath(to);
        if (Directory.Exists(a)) Directory.Move(a, b);
        else File.Move(a, b);
    }

    public static UndoAction ToUndo(IEnumerable<(string Source, string Target)> done) => new()
    {
        Kind = UndoKinds.RenameRestore,
        Items = done.Select(d => new UndoItem { Path = d.Target, Values = { ["original"] = d.Source } }).ToList(),
    };

    public void Restore(IEnumerable<UndoItem> items, List<string> errors)
        => Apply(items.Select(i => (i.Path, i.Values.GetValueOrDefault("original") ?? i.Path)).ToList(), errors);
}
