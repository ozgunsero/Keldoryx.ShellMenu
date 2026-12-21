using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class ToolsPage : PageBase
{
    public sealed record ToolRow(ToolDefinition Tool, string Name, string Detail, string Glyph, bool Available);

    private readonly LauncherService _launcher = new();

    public ToolsPage() => InitializeComponent();

    protected override void OnSelectionChanged()
    {
        DirText.Text = Loc.F("Çalışma klasörü: {0}", LauncherService.ResolveWorkingDirectory(Paths));
        ToolList.ItemsSource = AppHost.Settings.Tools.Select(t =>
        {
            bool ok = LauncherService.IsAvailable(t);
            return new ToolRow(t, t.Name, ok ? $"{t.FileName} {t.Arguments}" : Loc.F("{0} bulunamadı", t.FileName), t.Glyph ?? "", ok);
        }).ToList();
    }

    private void OnLaunch(object sender, RoutedEventArgs e)
    {
        var tool = (ToolDefinition)((FrameworkElement)sender).Tag;
        try
        {
            _launcher.Launch(tool, Paths, AsAdmin.IsChecked == true ? true : null);
            Status($"{tool.Name} açıldı.", StatusKind.Success);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Status("Yönetici onayı iptal edildi.", StatusKind.Warning);
        }
        catch (Win32Exception ex)
        {
            Status($"{tool.Name} açılamadı: {ex.Message}", StatusKind.Error);
        }
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        AppHost.SaveSettings();
        using var _ = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppHost.Paths.SettingsFile}\"") { UseShellExecute = true });
    }
}
