using Microsoft.Win32;

namespace Keldoryx.ShellMenu.Core.Menu;

/// <summary>Sağ tık alt menüsünde gösterilebilecek bir komut. <see cref="Key"/> uygulamadaki sayfa anahtarıdır.</summary>
public sealed record MenuCommand(string Key, string Title, bool DefaultVisible);

public sealed class MenuItemSetting
{
    public string Key { get; set; } = "";
    public bool Visible { get; set; } = true;
}

public static class MenuCatalog
{
    public const string OpenKey = "open";

    /// <summary>Varsayılan sıra. Başlıklar Türkçe kaynak metindir; uygulama dile göre çevirir.</summary>
    public static IReadOnlyList<MenuCommand> All { get; } =
    [
        new(OpenKey, "Keldoryx'i aç", true),
        new("delete", "Silmeye zorla", true),
        new("locks", "Dosyayı kim kilitliyor?", true),
        new("path", "Yolu kopyala", true),
        new("clipboard", "İçeriği panoya kopyala", true),
        new("hash", "Hash hesapla", true),
        new("rename", "Toplu yeniden adlandır", true),
        new("size", "Klasör boyutu analizi", true),
        new("favorites", "Kopyala / Taşı…", true),
        new("archive", "Arşiv (ZIP)", true),
        new("convert", "Dönüştür", false),
        new("split", "Böl / Birleştir", false),
        new("colors", "Klasör rengi ve açıklaması", false),
        new("securedelete", "Güvenli sil", false),
        new("dates", "Dosya tarihleri", false),
        new("icon", "Klasör simgesi", false),
        new("acl", "Yetkiler", false),
        new("links", "Bağlantılar", false),
        new("attrs", "Öznitelikler", false),
        new("tools", "Terminal / Araçlar", false),
        new("log", "Günlük ve Geri Al", false),
    ];

    public static MenuCommand? Find(string key) => All.FirstOrDefault(c => c.Key == key);

    public static List<MenuItemSetting> Defaults()
        => All.Select(c => new MenuItemSetting { Key = c.Key, Visible = c.DefaultVisible }).ToList();

    /// <summary>Kayıtlı listeyi temizler: bilinmeyenleri ve yinelenenleri atar, yeni komutları gizli olarak sona ekler.</summary>
    public static List<MenuItemSetting> Normalize(IEnumerable<MenuItemSetting>? saved)
    {
        var result = new List<MenuItemSetting>();
        var seen = new HashSet<string>();
        foreach (var s in saved ?? [])
            if (Find(s.Key) is not null && seen.Add(s.Key)) result.Add(new MenuItemSetting { Key = s.Key, Visible = s.Visible });
        if (result.Count == 0) return Defaults();
        foreach (var c in All)
            if (seen.Add(c.Key)) result.Add(new MenuItemSetting { Key = c.Key, Visible = false });
        return result;
    }
}

/// <summary>
/// Menü düzenini shell eklentisinin okuyacağı HKCU\Software\Keldoryx\ShellMenu\Menu anahtarına yazar:
/// Title (REG_SZ), Submenu (DWORD), Items (REG_MULTI_SZ, her satır "anahtar\tbaşlık").
/// Klasik menü kayıtlarında alt menü için "SubCommands" değerini de eşitler.
/// </summary>
public sealed class ShellMenuConfig
{
    public const string KeyPath = @"Software\Keldoryx\ShellMenu\Menu";
    private readonly RegistryKey _root;
    private readonly string _keyPath;
    private readonly string _classesPath;

    public ShellMenuConfig(RegistryKey? root = null, string keyPath = KeyPath, string classesPath = @"Software\Classes")
    {
        _root = root ?? Registry.CurrentUser;
        _keyPath = keyPath;
        _classesPath = classesPath;
    }

    public static ShellMenuConfig Default { get; } = new();

    public void Write(string title, bool submenu, IEnumerable<(string Key, string Title)> items)
    {
        var lines = items.Select(i => $"{i.Key}\t{i.Title.Replace('\t', ' ')}").ToArray();
        using (var k = _root.CreateSubKey(_keyPath))
        {
            k.SetValue("Title", title, RegistryValueKind.String);
            k.SetValue("Submenu", submenu && lines.Length > 0 ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Items", lines, RegistryValueKind.MultiString);
        }
        SyncClassicVerbs(submenu && lines.Length > 0);
    }

    public bool IsSubmenuEnabled()
    {
        using var k = _root.OpenSubKey(_keyPath);
        return k?.GetValue("Submenu") is int v && v != 0 && k.GetValue("Items") is string[] { Length: > 0 };
    }

    /// <summary>Klasik (paketsiz) kayıtlarda alt menü yalnızca boş "SubCommands" değeriyle açılır.</summary>
    public void SyncClassicVerbs(bool submenu)
    {
        foreach (string target in Registration.ShellRegistration.VerbTargets)
        {
            using var k = _root.OpenSubKey($@"{_classesPath}\{target}\shell\{Registration.ShellRegistration.VerbName}", writable: true);
            if (k is null) continue;
            if (submenu) k.SetValue("SubCommands", "", RegistryValueKind.String);
            else k.DeleteValue("SubCommands", throwOnMissingValue: false);
        }
    }

    public IReadOnlyList<(string Key, string Title)> ReadItems()
    {
        using var k = _root.OpenSubKey(_keyPath);
        if (k?.GetValue("Items") is not string[] lines) return [];
        return lines.Select(l => l.Split('\t', 2)).Where(p => p.Length == 2).Select(p => (p[0], p[1])).ToList();
    }

    public void Remove() => _root.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false);
}
