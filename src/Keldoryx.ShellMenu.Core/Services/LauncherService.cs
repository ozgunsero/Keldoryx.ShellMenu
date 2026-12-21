using System.Diagnostics;

namespace Keldoryx.ShellMenu.Core.Services;

/// <summary>
/// Dış araç tanımı. Arguments yer tutucuları: {dir} çalışma klasörü, {path} ilk seçili yol,
/// {paths} tüm seçili yollar (tırnaklı, boşlukla ayrılmış).
/// </summary>
public sealed class ToolDefinition
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Arguments { get; set; } = "";
    public bool RunAsAdmin { get; set; }
    public string? Glyph { get; set; }
}

/// <summary>"Seçili dizinde Terminal / araç aç".</summary>
public sealed class LauncherService
{
    public static List<ToolDefinition> DefaultTools() =>
    [
        new() { Name = "Windows Terminal", FileName = "wt.exe", Arguments = "-d \"{dir}\"", Glyph = "\uE756" },
        new() { Name = "PowerShell 7", FileName = "pwsh.exe", Arguments = "-NoExit -WorkingDirectory \"{dir}\"", Glyph = "\uE756" },
        new() { Name = "Windows PowerShell", FileName = "powershell.exe", Arguments = "-NoExit -Command \"Set-Location -LiteralPath '{dir}'\"", Glyph = "\uE756" },
        new() { Name = "Komut İstemi", FileName = "cmd.exe", Arguments = "/K cd /d \"{dir}\"", Glyph = "\uE756" },
        new() { Name = "Visual Studio Code", FileName = "code.cmd", Arguments = "\"{dir}\"", Glyph = "\uE943" },
    ];

    /// <summary>Seçim bir klasörse kendisi, dosyaysa üst klasörü.</summary>
    public static string ResolveWorkingDirectory(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string first = paths[0];
        return Directory.Exists(PathUtil.ToLongPath(first)) ? first : Path.GetDirectoryName(first) ?? first;
    }

    public static string ExpandArguments(string template, IReadOnlyList<string> paths)
    {
        string dir = ResolveWorkingDirectory(paths);
        // Sondaki ters eğik çizgi kapanış tırnağını kaçırmasın ("C:\" -> "C:\\").
        string safeDir = dir.EndsWith('\\') ? dir + "\\" : dir;
        string first = paths.Count > 0 ? paths[0] : dir;
        string all = string.Join(" ", paths.Select(p => "\"" + p + "\""));
        return template.Replace("{dir}", safeDir).Replace("{path}", first).Replace("{paths}", all);
    }

    public static ProcessStartInfo BuildStartInfo(ToolDefinition tool, IReadOnlyList<string> paths, bool? asAdmin = null)
    {
        bool admin = asAdmin ?? tool.RunAsAdmin;
        var psi = new ProcessStartInfo(ResolveExecutable(tool.FileName) ?? tool.FileName, ExpandArguments(tool.Arguments, paths))
        {
            UseShellExecute = true,
            WorkingDirectory = ResolveWorkingDirectory(paths),
        };
        if (admin) psi.Verb = "runas";
        return psi;
    }

    public void Launch(ToolDefinition tool, IReadOnlyList<string> paths, bool? asAdmin = null)
    {
        using var _ = Process.Start(BuildStartInfo(tool, paths, asAdmin));
    }

    public static bool IsAvailable(ToolDefinition tool) => ResolveExecutable(tool.FileName) is not null;

    /// <summary>Tam yol ya da PATH (App Execution Alias'lar dahil) içinde arar.</summary>
    public static string? ResolveExecutable(string fileName)
    {
        string expanded = Environment.ExpandEnvironmentVariables(fileName);
        if (Path.IsPathFullyQualified(expanded)) return File.Exists(expanded) ? expanded : null;
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        dirs.Add(Environment.SystemDirectory);
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"));
        foreach (string d in dirs)
        {
            try
            {
                string candidate = Path.Combine(d.Trim('"'), expanded);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }
}
