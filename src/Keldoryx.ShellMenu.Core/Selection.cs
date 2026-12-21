using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keldoryx.ShellMenu.Core;

/// <summary>Shell eklentisinin yazdığı seçim dosyası: {"version":1,"paths":[...]}</summary>
public sealed class SelectionPayload
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("paths")] public List<string> Paths { get; set; } = [];

    public static SelectionPayload Parse(string json)
        => JsonSerializer.Deserialize(json, CoreJsonContext.Default.SelectionPayload) ?? new SelectionPayload();

    /// <summary>Komut satırı argümanlarını çözer: --selection-file &lt;dosya&gt; ya da doğrudan yollar.</summary>
    public static SelectionPayload FromArgs(IReadOnlyList<string> args, bool deleteSelectionFile = true)
    {
        var result = new SelectionPayload { Source = "cli" };
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (string.Equals(a, "--selection-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                string file = args[++i];
                if (!File.Exists(file)) continue;
                var parsed = Parse(File.ReadAllText(file));
                result.Source = parsed.Source ?? "explorer";
                result.Paths.AddRange(parsed.Paths);
                if (deleteSelectionFile) TryDelete(file);
            }
            else if (a.StartsWith("--", StringComparison.Ordinal))
            {
                // Değer alan diğer seçenekler (ör. --page settings) yol olarak yorumlanmasın.
                if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) && a is "--page") i++;
            }
            else
            {
                result.Paths.Add(a);
            }
        }
        result.Paths = result.Paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(PathUtil.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return result;
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
