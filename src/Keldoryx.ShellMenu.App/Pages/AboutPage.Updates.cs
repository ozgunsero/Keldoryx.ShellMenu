using System.IO;
using System.Net.Http;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Updates;

namespace Keldoryx.ShellMenu.App.Pages;

/// <summary>Hakkında sayfasının güncelleme bölümü: denetleme, kurma ve güncelleme seçenekleri yalnız buradadır.</summary>
public partial class AboutPage
{
    private bool _loadingUpdates = true;

    private void InitUpdates()
    {
        AutoCheck.IsChecked = AppHost.Settings.CheckUpdatesOnStartup;
        Prerelease.IsChecked = AppHost.Settings.IncludePrereleases;
        Updater.AvailableChanged += () => Dispatcher.BeginInvoke(RefreshUpdateUi);
        RefreshUpdateUi();
        _loadingUpdates = false;
    }

    private bool _busy;

    private void RefreshUpdateUi()
    {
        var info = Updater.Available;
        var last = AppHost.Settings.LastUpdateCheck;
        string lastText = last is { } l ? " " + Loc.F("Son denetim: {0}.", l.LocalDateTime.ToString("g")) : "";
        UpdateStatus.Text = (info is null
            ? Loc.F("Sürüm {0} kullanıyorsunuz.", Updater.CurrentVersion.ToString()) + (Updater.CheckedThisSession ? " " + Loc.T("Güncel.") : "")
            : Loc.F("Yeni sürüm hazır: {0} (kurulu: {1}).", info.LatestText, Updater.CurrentVersion.ToString())) + lastText;
        var vis = info is null ? Visibility.Collapsed : Visibility.Visible;
        InstallButton.Visibility = NotesButton.Visibility = SkipButton.Visibility = vis;
        InstallButtonText.Text = info is null ? Loc.T("İndir ve kur") : Loc.F("{0} sürümünü indir ve kur", info.LatestText);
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
            if (info is null) Status($"Keldoryx güncel ({Updater.CurrentVersion.ToString()}).", StatusKind.Success);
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
        if (_loadingUpdates) return;
        AppHost.Settings.CheckUpdatesOnStartup = AutoCheck.IsChecked == true;
        AppHost.Settings.IncludePrereleases = Prerelease.IsChecked == true;
        AppHost.SaveSettings();
        Status("Güncelleme ayarları kaydedildi.", StatusKind.Success);
    }
}
