using System.Text.Json;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core;

public enum AccentChoice { System, Orange, Blue, Green, PurpleCyan }

public enum ThemeChoice { System, Light, Dark }

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public AccentChoice Accent { get; set; } = AccentChoice.PurpleCyan;
    public HashAlgorithmKind DefaultHash { get; set; } = HashAlgorithmKind.Sha256;
    public PathFormat LastPathFormat { get; set; } = PathFormat.Windows;
    public bool ConfirmPermanentDelete { get; set; } = true;
    public List<ToolDefinition> Tools { get; set; } = LauncherService.DefaultTools();

    /// <summary>Arayüz dili: "auto" (Windows diline göre), "tr" ya da "en".</summary>
    public string Language { get; set; } = Localization.Loc.Auto;

    // Sağ tık menüsü: alt menü ve komut sırası / görünürlüğü
    public bool MenuSubmenu { get; set; } = true;
    public List<Menu.MenuItemSetting> MenuItems { get; set; } = Menu.MenuCatalog.Defaults();

    // Sık kullanılan klasörler (kopyala / taşı hedefleri)
    public List<string> FavoriteFolders { get; set; } = [];
    public Services.ConflictMode TransferConflict { get; set; } = Services.ConflictMode.KeepBoth;

    // Güvenli silme
    public int SecureDeletePasses { get; set; } = 1;

    // Güncellemeler (GitHub Releases)
    public string UpdateRepository { get; set; } = Updates.UpdateService.DefaultRepository;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool IncludePrereleases { get; set; }
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? SkippedVersion { get; set; }

    public static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize(File.ReadAllText(file), CoreJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new AppSettings();
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, CoreJsonContext.Default.AppSettings));
    }
}
