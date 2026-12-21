using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Menu;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>Ayarlardaki menü düzenini (seçili dilde başlıklarla) shell eklentisinin okuduğu kayda yazar.</summary>
public static class MenuSync
{
    public const string DefaultTitle = "Özel Özellikler";

    public static void Apply(AppSettings settings)
    {
        settings.MenuItems = MenuCatalog.Normalize(settings.MenuItems);
        var items = settings.MenuItems
            .Where(i => i.Visible)
            .Select(i => (i.Key, Loc.T(MenuCatalog.Find(i.Key)!.Title)))
            .ToList();
        ShellMenuConfig.Default.Write(Loc.T(DefaultTitle), settings.MenuSubmenu, items);
    }

    /// <summary>Açılışta sessizce eşitle (ör. güncellemeden sonra yeni komutlar ya da dil değişimi).</summary>
    public static void TryApply(AppSettings settings)
    {
        try { Apply(settings); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException) { }
    }
}
