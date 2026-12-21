namespace Keldoryx.ShellMenu.Core;

/// <summary>Kullanıcıya özel veri klasörleri: %LOCALAPPDATA%\Keldoryx\ShellMenu.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
    }

    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Keldoryx", "ShellMenu"));

    public string Root { get; }
    public string LogFile => Path.Combine(Root, "logs", "operations.jsonl");
    public string AclBackupDir => Path.Combine(Root, "backups", "acl");
    public string IconBackupDir => Path.Combine(Root, "backups", "icon");
    public string TextBackupDir => Path.Combine(Root, "backups", "text");
    public string FolderColorDir => Path.Combine(Root, "folder-colors");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string TempDir => Path.Combine(Path.GetTempPath(), "Keldoryx", "ShellMenu");
    public string UpdatesDir => Path.Combine(TempDir, "updates");

    public string EnsureDir(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
