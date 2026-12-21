using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Menu;
using Keldoryx.ShellMenu.Core.Updates;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SettingsPage : PageBase
{
    public sealed record AccentRow(AccentChoice Choice, string Name, Brush Swatch, FontWeight Weight);

    public sealed class MenuRow
    {
        public required string Key { get; init; }
        public required string Title { get; init; }
        public bool Visible { get; set; }
    }

    private readonly System.Collections.ObjectModel.ObservableCollection<MenuRow> _menu = [];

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
        LanguageBox.SelectedIndex = s.Language switch { Loc.Turkish => 1, Loc.English => 2, _ => 0 };
        SubmenuBox.IsChecked = s.MenuSubmenu;
        MenuList.ItemsSource = _menu;
        LoadMenu(MenuCatalog.Normalize(s.MenuItems));
        _loading = false;
    }

    // ---- dil ----

    private void OnLanguageChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loading || LanguageBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string tag }) return;
        AppHost.Settings.Language = tag;
        AppHost.SaveSettings();
        bool changed = Loc.Resolve(tag) != Loc.Language;
        // Menü başlıkları yeni dilde yazılsın.
        string current = Loc.Language;
        Loc.SetLanguage(tag);
        TryApplyMenu();
        Loc.SetLanguage(current);
        RestartButton.Visibility = LanguageHint.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        Status(Loc.T("Dil ayarı kaydedildi."), StatusKind.Success);
    }

    private void OnRestart(object sender, RoutedEventArgs e)
    {
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Keldoryx.ShellMenu.App.exe");
        var args = string.Join(" ", Main.Selection.Select(p => "\"" + p + "\"").Prepend("--page settings"));
        // Tek örnek kilidi bırakılsın diye yeni örnek kısa bir gecikmeyle açılır (cmd /c timeout).
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c timeout /t 1 /nobreak >nul & start \"\" \"{exe}\" {args}") { UseShellExecute = false, CreateNoWindow = true });
        Application.Current.Shutdown();
    }

    // ---- sağ tık menüsü ----

    private void LoadMenu(IEnumerable<MenuItemSetting> items)
    {
        _menu.Clear();
        foreach (var i in items)
            _menu.Add(new MenuRow { Key = i.Key, Title = Loc.T(MenuCatalog.Find(i.Key)!.Title), Visible = i.Visible });
    }

    private void OnMenuChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveMenu();
    }

    private void Move(int delta)
    {
        if (MenuList.SelectedItem is not MenuRow row) { Status(Loc.T("Önce listeden bir komut seçin."), StatusKind.Warning); return; }
        int i = _menu.IndexOf(row), j = i + delta;
        if (j < 0 || j >= _menu.Count) return;
        _menu.Move(i, j);
        MenuList.SelectedItem = row;
        MenuList.ScrollIntoView(row);
        SaveMenu();
    }

    private void OnMenuUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnMenuDown(object sender, RoutedEventArgs e) => Move(1);

    private void OnMenuReset(object sender, RoutedEventArgs e)
    {
        LoadMenu(MenuCatalog.Defaults());
        SubmenuBox.IsChecked = true;
        SaveMenu();
    }

    private void SaveMenu()
    {
        var s = AppHost.Settings;
        s.MenuSubmenu = SubmenuBox.IsChecked == true;
        s.MenuItems = _menu.Select(r => new MenuItemSetting { Key = r.Key, Visible = r.Visible }).ToList();
        AppHost.SaveSettings();
        if (TryApplyMenu())
            Status(s.MenuSubmenu
                ? Loc.F("Sağ tık menüsü güncellendi: {0} komut.", s.MenuItems.Count(i => i.Visible))
                : Loc.T("Sağ tık menüsü tek girdi olarak ayarlandı."), StatusKind.Success);
    }

    private bool TryApplyMenu()
    {
        try
        {
            MenuSync.Apply(AppHost.Settings);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Status(Loc.F("Menü ayarı yazılamadı: {0}", ex.Message), StatusKind.Error);
            return false;
        }
    }

    private bool _busy;

    private void RefreshUpdateUi()
    {
        var info = Updater.Available;
        var last = AppHost.Settings.LastUpdateCheck;
        string lastText = last is { } l ? " " + Loc.F("Son denetim: {0}.", l.LocalDateTime.ToString("g")) : "";
        UpdateStatus.Text = (info is null
            ? Loc.F("Sürüm {0} kullanıyorsunuz.", Updater.CurrentVersion.ToString(3)) + (Updater.CheckedThisSession ? " " + Loc.T("Güncel.") : "")
            : Loc.F("Yeni sürüm hazır: {0} (kurulu: {1}).", info.LatestText, Updater.CurrentVersion.ToString(3))) + lastText;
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
            new(AccentChoice.System, Loc.T("Windows vurgusu"), new SolidColorBrush(SystemColors.AccentColor), Weight(AccentChoice.System)),
        };
        foreach (var (choice, p) in ThemeManager.Palettes)
            rows.Add(new AccentRow(choice, Loc.T(p.Name), new LinearGradientBrush(p.Primary, p.Secondary, 0), Weight(choice)));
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
