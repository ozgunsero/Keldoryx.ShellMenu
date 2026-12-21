using System.Text.Json;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core;

public enum AccentChoice { System, Orange, Blue, Green, PurpleCyan }

public enum ThemeChoice { System, Light, Dark }

public sealed class AppSettings
{
    /// <summary>Ayar şeması sürümü. JSON'da yoksa dosya eski sürümden gelmiştir (0 sayılır).</summary>
    public const int CurrentVersion = 2;

    public int SettingsVersion { get; set; } = CurrentVersion;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public AccentChoice Accent { get; set; } = AccentChoice.System;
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
            {
                string json = File.ReadAllText(file);
                var settings = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppSettings) ?? new AppSettings();
                if (!HasVersion(json)) settings.SettingsVersion = 0;
                settings.Migrate();
                return settings;
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new AppSettings();
    }

    private static bool HasVersion(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Object &&
               doc.RootElement.EnumerateObject().Any(p => p.Name.Equals("settingsVersion", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Tek seferlik geçişler: v2'de varsayılan aksan Mor-Siyan'dan Windows vurgu rengine geçti.</summary>
    private void Migrate()
    {
        if (SettingsVersion < 2 && Accent == AccentChoice.PurpleCyan) Accent = AccentChoice.System;
        SettingsVersion = CurrentVersion;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, CoreJsonContext.Default.AppSettings));
    }
}
