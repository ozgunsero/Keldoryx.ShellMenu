using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SettingsPage : PageBase
{
    public sealed record AccentRow(AccentChoice Choice, string Name, Brush Swatch, FontWeight Weight);

    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = AppHost.Settings;
        (s.Theme switch { ThemeChoice.Light => ThemeLight, ThemeChoice.Dark => ThemeDark, _ => ThemeSystem }).IsChecked = true;
        ConfirmDelete.IsChecked = s.ConfirmPermanentDelete;
        VersionText.Text = $"Sürüm {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)} • .NET {Environment.Version}";
        DataText.Text = $"Veri klasörü: {AppHost.Paths.Root}";
        LoadAccents();
        _loading = false;
    }

    private void LoadAccents()
    {
        var rows = new List<AccentRow>
        {
            new(AccentChoice.System, "Windows vurgusu", new SolidColorBrush(SystemColors.AccentColor), Weight(AccentChoice.System)),
        };
        foreach (var (choice, p) in ThemeManager.Palettes)
            rows.Add(new AccentRow(choice, p.Name, new LinearGradientBrush(p.Primary, p.Secondary, 0), Weight(choice)));
        Accents.ItemsSource = rows;
    }

    private static FontWeight Weight(AccentChoice c) => AppHost.Settings.Accent == c ? FontWeights.Bold : FontWeights.Normal;

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppHost.Settings.Theme = ThemeDark.IsChecked == true ? ThemeChoice.Dark : ThemeLight.IsChecked == true ? ThemeChoice.Light : ThemeChoice.System;
        Save();
    }

    private void OnAccent(object sender, RoutedEventArgs e)
    {
        AppHost.Settings.Accent = (AccentChoice)((FrameworkElement)sender).Tag;
        Save();
        LoadAccents();
    }

    private void OnBehavior(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppHost.Settings.ConfirmPermanentDelete = ConfirmDelete.IsChecked == true;
        Save();
    }

    private void Save()
    {
        AppHost.SaveSettings();
        ThemeManager.Apply(AppHost.Settings);
        Status("Ayarlar kaydedildi.", StatusKind.Success);
    }
}
