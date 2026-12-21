using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Keldoryx.ShellMenu.Core.Localization;

/// <summary>
/// Arayüz dili. Kaynak metinler Türkçedir; İngilizce seçiliyse gömülü en.json sözlüğünden çevrilir.
/// Sözlük anahtarları {0}, {1} yer tutucuları içerebilir: "5 öğe silindi." gibi biçimlenmiş metinler
/// "{0} öğe silindi." kalıbıyla eşleşir ve yer tutucu değerleri de (sözlükte varsa) çevrilir.
/// Böylece çekirdekten ve yükseltilmiş yardımcıdan gelen iletiler gösterildikleri yerde çevrilir.
/// </summary>
public static partial class Loc
{
    public const string Turkish = "tr";
    public const string English = "en";
    public const string Auto = "auto";

    private static Dictionary<string, string>? _exact;
    private static List<(Regex Pattern, string Template)>? _templates;
    private static readonly ConcurrentDictionary<string, string> Cache = new();

    public static string Language { get; private set; } = Turkish;
    public static bool IsEnglish => Language == English;

    /// <summary>"auto": Windows arayüz dili Türkçe ise Türkçe, değilse İngilizce.</summary>
    public static string Resolve(string? setting) => setting switch
    {
        Turkish => Turkish,
        English => English,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? Turkish : English,
    };

    public static void SetLanguage(string? setting)
    {
        Language = Resolve(setting);
        Cache.Clear();
    }

    /// <summary>Sözlüğü doğrudan vermek için (testler).</summary>
    internal static void Load(IReadOnlyDictionary<string, string> entries)
    {
        _exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var templates = new List<(Regex, string)>();
        foreach (var (key, value) in entries)
        {
            if (string.IsNullOrEmpty(value)) continue;
            if (PlaceholderRegex().IsMatch(key)) templates.Add((ToPattern(key), value));
            else _exact[key] = value;
        }
        // Uzun (daha belirli) kalıplar önce denensin.
        _templates = templates.OrderByDescending(t => t.Item1.ToString().Length).ToList();
        Cache.Clear();
    }

    private static void EnsureLoaded()
    {
        if (_exact is not null) return;
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("Keldoryx.ShellMenu.Core.Localization.en.json");
        if (stream is not null)
        {
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) entries[p.Name] = p.Value.GetString()!;
        }
        Load(entries);
    }

    public static string T(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsEnglish) return text ?? "";
        return Cache.GetOrAdd(text, static t => Translate(t, 0));
    }

    /// <summary>Biçim dizesini çevirip değerleri yerleştirir.</summary>
    public static string F(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(format), args);

    internal static string TranslateForTest(string text) => Translate(text, 0);

    private static string Translate(string text, int depth)
    {
        EnsureLoaded();
        if (depth > 3 || string.IsNullOrWhiteSpace(text)) return text;

        // Baştaki/sondaki boşlukları koru.
        int start = 0, end = text.Length;
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        string core = text[start..end];
        string? translated = TranslateCore(core, depth);
        return translated is null ? text : text[..start] + translated + text[end..];
    }

    private static string? TranslateCore(string s, int depth)
    {
        if (_exact!.TryGetValue(s, out var exact)) return exact;

        foreach (var (pattern, template) in _templates!)
        {
            var m = pattern.Match(s);
            if (!m.Success) continue;
            return PlaceholderRegex().Replace(template, ph =>
            {
                int index = int.Parse(ph.Groups[1].Value, CultureInfo.InvariantCulture);
                var g = m.Groups["p" + index];
                return g.Success ? TranslatePart(g.Value, depth) : ph.Value;
            });
        }

        // Çok satırlı iletiler: satır satır.
        if (s.Contains('\n'))
        {
            var lines = s.Split('\n');
            bool any = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                string t = Translate(line, depth + 1);
                if (!ReferenceEquals(t, line) && t != line) any = true;
                lines[i] = lines[i].EndsWith('\r') ? t + "\r" : t;
            }
            return any ? string.Join('\n', lines) : null;
        }

        // Virgülle birleştirilmiş parçalar: "5 öğe silindi, 2 öğe başarısız."
        if (s.Contains(", "))
        {
            bool endsWithDot = s.EndsWith('.') && !s.EndsWith("..", StringComparison.Ordinal);
            string body = endsWithDot ? s[..^1] : s;
            var parts = body.Split(", ");
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string t = TranslatePart(parts[i], depth);
                if (t != parts[i]) any = true;
                parts[i] = t;
            }
            if (any) return string.Join(", ", parts) + (endsWithDot ? "." : "");
        }
        return null;
    }

    private static string TranslatePart(string part, int depth)
    {
        string t = Translate(part, depth + 1);
        if (t != part) return t;
        string withDot = Translate(part + ".", depth + 1);
        return withDot != part + "." ? withDot.TrimEnd('.') : part;
    }

    private static Regex ToPattern(string key)
    {
        var sb = new System.Text.StringBuilder("^");
        int last = 0;
        var used = new HashSet<string>();
        foreach (Match m in PlaceholderRegex().Matches(key))
        {
            sb.Append(Regex.Escape(key[last..m.Index]));
            string name = "p" + m.Groups[1].Value;
            sb.Append(used.Add(name) ? $"(?<{name}>.+?)" : $"\\k<{name}>");
            last = m.Index + m.Length;
        }
        sb.Append(Regex.Escape(key[last..])).Append('$');
        return new Regex(sb.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
    }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex PlaceholderRegex();
}
