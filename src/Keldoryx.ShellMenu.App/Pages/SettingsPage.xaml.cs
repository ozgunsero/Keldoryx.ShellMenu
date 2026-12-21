using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Updates;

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
        LoadAccents();
        AutoCheck.IsChecked = s.CheckUpdatesOnStartup;
        Prerelease.IsChecked = s.IncludePrereleases;
        RepoText.Text = "github.com/" + Updater.Repository;
        Updater.AvailableChanged += () => Dispatcher.BeginInvoke(RefreshUpdateUi);
        RefreshUpdateUi();
        _loading = false;
    }

    private bool _busy;

    private void RefreshUpdateUi()
    {
        var info = Updater.Available;
        var last = AppHost.Settings.LastUpdateCheck;
        string lastText = last is { } l ? $" Son denetim: {l.LocalDateTime:g}." : "";
        UpdateStatus.Text = info is null
            ? $"Sürüm {Updater.CurrentVersion.ToString(3)} kullanıyorsunuz.{(Updater.CheckedThisSession ? " Güncel." : "")}{lastText}"
            : $"Yeni sürüm hazır: {info.LatestText} (kurulu: {Updater.CurrentVersion.ToString(3)}).{lastText}";
        var vis = info is null ? Visibility.Collapsed : Visibility.Visible;
        InstallButton.Visibility = NotesButton.Visibility = SkipButton.Visibility = vis;
        InstallButtonText.Text = info is null ? "İndir ve kur" : $"{info.LatestText} sürümünü indir ve kur";
        ReleaseNotes.Text = info?.Notes ?? "";
        ReleaseNotes.Visibility = string.IsNullOrWhiteSpace(info?.Notes) ? Visibility.Collapsed : Visibility.Visible;
        CheckButton.IsEnabled = InstallButton.IsEnabled = SkipButton.IsEnabled = !_busy;
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        _busy = true;
        RefreshUpdateUi();
        Status("GitHub üzerinde güncelleme denetleniyor…", StatusKind.Busy);
        try
        {
            var info = await Updater.CheckAsync();
            if (info is null) Status($"Keldoryx güncel ({Updater.CurrentVersion.ToString(3)}).", StatusKind.Success);
            else Status($"Yeni sürüm bulundu: {info.LatestText}.", StatusKind.Info);
        }
        catch (Exception ex) when (ex is UpdateException or HttpRequestException or TaskCanceledException)
        {
            Status("Güncelleme denetlenemedi: " + ex.Message, StatusKind.Error);
        }
        finally
        {
            _busy = false;
            RefreshUpdateUi();
        }
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (Updater.Available is not { } info) return;
        if (!Confirm($"Keldoryx {info.LatestText} indirilecek, SHA-256 özeti doğrulanacak ve kurulacak.\n" +
                     "Pencere kapanıp yeni sürümle yeniden açılacak. Devam edilsin mi?", "Güncelleme")) return;
        _busy = true;
        RefreshUpdateUi();
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        Status($"{info.LatestText} indiriliyor…", StatusKind.Busy);
        try
        {
            await Updater.DownloadAndInstallAsync(info, new Progress<double>(p => UpdateProgress.Value = p));
        }
        catch (Exception ex) when (ex is UpdateException or HttpRequestException or TaskCanceledException or IOException
                                       or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Status("Güncelleme kurulamadı: " + ex.Message, StatusKind.Error);
            UpdateProgress.Visibility = Visibility.Collapsed;
            _busy = false;
            RefreshUpdateUi();
        }
    }

    private void OnReleasePage(object sender, RoutedEventArgs e)
    {
        if (Updater.Available?.Release.HtmlUrl is { } url && url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnSkipVersion(object sender, RoutedEventArgs e)
    {
        if (Updater.Available is not { } info) return;
        AppHost.Settings.SkippedVersion = info.LatestText;
        AppHost.SaveSettings();
        Status($"{info.LatestText} sürümü açılış denetiminde gösterilmeyecek; elle denetimde yine görünür.", StatusKind.Info);
    }

    private void OnUpdateOptions(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppHost.Settings.CheckUpdatesOnStartup = AutoCheck.IsChecked == true;
        AppHost.Settings.IncludePrereleases = Prerelease.IsChecked == true;
        AppHost.SaveSettings();
        Status("Güncelleme ayarları kaydedildi.", StatusKind.Success);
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
