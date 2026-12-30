using System.IO;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Menu;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SettingsPage : PageBase
{
    public sealed record AccentRow(AccentChoice Choice, string Name, Brush Swatch, bool IsSelected);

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

    private void LoadAccents()
    {
        var rows = new List<AccentRow>
        {
            new(AccentChoice.System, Loc.T("Windows vurgusu"), new SolidColorBrush(SystemColors.AccentColor), IsSelected(AccentChoice.System)),
        };
        foreach (var (choice, p) in ThemeManager.Palettes)
            rows.Add(new AccentRow(choice, Loc.T(p.Name), new SolidColorBrush(p.Primary), IsSelected(choice)));
        Accents.ItemsSource = rows;
    }

    private static bool IsSelected(AccentChoice c) => AppHost.Settings.Accent == c;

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
