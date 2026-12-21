using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>Uygulama genelindeki tek örnek servisler.</summary>
public static class AppHost
{
    public static AppPaths Paths { get; } = AppPaths.Default;
    public static AppSettings Settings { get; } = AppSettings.Load(Paths.SettingsFile);
    public static IOperationLog Log { get; } = new JsonlOperationLog(Paths.LogFile);
    public static OperationRunner Runner { get; } = new();
    public static ElevationClient Elevation { get; } = ElevationClient.ForCurrentApp();

    public static void SaveSettings() => Settings.Save(Paths.SettingsFile);

    /// <summary>İşlem günlüğü değiştiğinde (Günlük sayfası yenilensin diye).</summary>
    public static event Action? LogChanged;

    internal static void RaiseLogChanged() => LogChanged?.Invoke();
}
