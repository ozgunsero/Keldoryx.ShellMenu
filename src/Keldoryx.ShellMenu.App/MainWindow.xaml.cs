using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.App.Pages;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Localization;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App;

public sealed record NavItem(string Key, string Title, string Glyph, Func<PageBase> Factory, bool Danger = false);

public partial class MainWindow : Window
{
    private readonly Dictionary<string, PageBase> _pages = [];
    private readonly List<string> _selection = [];

    public MainWindow()
    {
        InitializeComponent();
        var items = new List<NavItem>
        {
            new("delete", "Silmeye Zorla", "", () => new DeletePage(), Danger: true),
            new("securedelete", "Güvenli Silme", "\uE72E", () => new SecureDeletePage(), Danger: true),
            new("locks", "Kim Kilitliyor?", "\uE9F5", () => new LocksPage()),
            new("icon", "Klasör Simgesi", "", () => new IconPage()),
            new("acl", "Yetkiler", "", () => new PermissionsPage()),
            new("path", "Yol Kopyala", "", () => new PathCopyPage()),
            new("clipboard", "İçeriği Panoya", "\uE77F", () => new ClipboardPage()),
            new("hash", "Hash", "", () => new HashPage()),
            new("rename", "Toplu Ad Değiştir", "\uE8AC", () => new RenamePage()),
            new("dates", "Dosya Tarihleri", "\uE787", () => new DatesPage()),
            new("size", "Klasör Boyutu", "\uEB05", () => new SizePage()),
            new("favorites", "Kopyala / Taşı", "\uE8C8", () => new FavoritesPage()),
            new("archive", "Arşiv", "\uF012", () => new ArchivePage()),
            new("convert", "Dönüştür", "\uE8AB", () => new ConvertPage()),
            new("split", "Böl / Birleştir", "\uE8C6", () => new SplitPage()),
            new("colors", "Klasör Rengi", "\uE790", () => new ColorsPage()),
            new("links", "Bağlantılar", "", () => new LinksPage()),
            new("attrs", "Öznitelikler", "", () => new AttributesPage()),
            new("tools", "Terminal / Araçlar", "", () => new ToolsPage()),
            new("log", "Günlük ve Geri Al", "", () => new LogPage()),
            new("settings", "Ayarlar", "", () => new SettingsPage()),
            new("about", "Hakkında", "\uE946", () => new AboutPage()),
        };
        Nav.ItemsSource = new ObservableCollection<NavItem>(items.Select(i => i with { Title = Loc.T(i.Title) }));
        UiLocalizer.Apply(this);
        ElevatedBadge.Visibility = Privileges.IsElevated ? Visibility.Visible : Visibility.Collapsed;
        Nav.SelectedIndex = 0;
    }

    public IReadOnlyList<string> Selection => _selection;

    public bool IsCurrentPage(PageBase page) => ReferenceEquals(PageHost.Content, page);

    public void LoadSelection(SelectionPayload payload)
    {
        _selection.Clear();
        _selection.AddRange(payload.Paths);
        OnSelectionUpdated();
    }

    /// <summary>Seçimi tümüyle değiştirir (ör. yeniden adlandırma ya da silme sonrası).</summary>
    public void SetSelection(IEnumerable<string> paths)
    {
        _selection.Clear();
        _selection.AddRange(paths.Select(PathUtil.Normalize).Distinct(StringComparer.OrdinalIgnoreCase));
        OnSelectionUpdated();
    }

    public void AddToSelection(IEnumerable<string> paths)
    {
        foreach (var p in paths.Select(PathUtil.Normalize))
            if (!_selection.Contains(p, StringComparer.OrdinalIgnoreCase)) _selection.Add(p);
        OnSelectionUpdated();
    }

    private void OnSelectionUpdated()
    {
        SelectionSummary.Text = _selection.Count switch
        {
            0 => Loc.T("Seçim yok — Explorer'da sağ tıklayın ya da dosyaları buraya sürükleyin."),
            1 => _selection[0],
            _ => $"{Loc.F("{0} öğe", _selection.Count)}: {string.Join(", ", _selection.Take(3).Select(p => Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p))}{(_selection.Count > 3 ? "…" : "")}",
        };
        SelectionSummary.ToolTip = string.Join(Environment.NewLine, _selection);
        foreach (var page in _pages.Values) page.NotifySelectionChanged();
    }

    public void SetStatus(string text, StatusKind kind = StatusKind.Info)
    {
        text = Loc.T(text);
        StatusText.Text = text;
        StatusText.ToolTip = text;
        (StatusIcon.Text, StatusIcon.Foreground) = kind switch
        {
            StatusKind.Success => ("", (Brush)FindResource("KSuccessBrush")),
            StatusKind.Error => ("", (Brush)FindResource("KDangerBrush")),
            StatusKind.Warning => ("", (Brush)FindResource("KWarningBrush")),
            StatusKind.Busy => ("", (Brush)FindResource("KAccentBrush")),
            _ => ("", (Brush)FindResource("KAccentBrush")),
        };
    }

    public void ShowUpdateBadge(Keldoryx.ShellMenu.Core.Updates.UpdateInfo? info)
    {
        UpdateBadge.Visibility = info is null ? Visibility.Collapsed : Visibility.Visible;
        if (info is null) return;
        UpdateBadgeText.Text = Loc.F("Güncelleme: {0}", info.LatestText);
        UpdateBadge.ToolTip = Loc.F("Keldoryx {0} yayımlandı — Ayarlar > Güncellemeler", info.LatestText);
        SetStatus(Loc.F("Yeni sürüm var: {0}. Ayarlar > Güncellemeler bölümünden kurabilirsiniz.", info.LatestText));
    }

    private void OnUpdateBadge(object sender, RoutedEventArgs e) => Navigate("settings");

    public void Navigate(string key)
    {
        var item = Nav.Items.Cast<NavItem>().FirstOrDefault(i => i.Key == key);
        if (item is not null) Nav.SelectedItem = item;
    }

    private void OnNavChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not NavItem item) return;
        if (!_pages.TryGetValue(item.Key, out var page))
        {
            page = item.Factory();
            UiLocalizer.Apply(page);
            page.Attach(this);
            _pages[item.Key] = page;
        }
        PageHost.Content = page;
        page.OnShown();
    }

    // ---- komut paleti (Ctrl+K) ----

    private sealed record PaletteItem(string Title, string Glyph, Action Run, string Search);

    private List<PaletteItem> PaletteItems()
    {
        var list = Nav.Items.Cast<NavItem>()
            .Select(n => new PaletteItem(n.Title, n.Glyph, () => Navigate(n.Key), Fold(n.Title + " " + Loc.T(n.Title) + " " + n.Key)))
            .ToList();
        list.Add(new(Loc.T("Seçime dosya ekle"), "\uE8E5", () => OnAddFiles(this, new RoutedEventArgs()), Fold(Loc.T("Seçime dosya ekle") + " file")));
        list.Add(new(Loc.T("Seçime klasör ekle"), "\uE8F4", () => OnAddFolder(this, new RoutedEventArgs()), Fold(Loc.T("Seçime klasör ekle") + " folder")));
        list.Add(new(Loc.T("Seçimi temizle"), "\uE894", () => OnClearSelection(this, new RoutedEventArgs()), Fold(Loc.T("Seçimi temizle") + " clear")));
        return list;
    }

    /// <summary>Türkçe harfleri ve büyük/küçük harfi yok sayan arama anahtarı.</summary>
    private static string Fold(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char ch in s.ToLower(new System.Globalization.CultureInfo("tr-TR")))
            sb.Append(ch switch { 'ı' => 'i', 'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ö' => 'o', 'ç' => 'c', _ => ch });
        return sb.ToString();
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (Palette.Visibility == Visibility.Visible) ClosePalette(); else OpenPalette();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Palette.Visibility == Visibility.Visible)
        {
            ClosePalette();
            e.Handled = true;
        }
    }

    public void OpenPalette()
    {
        Palette.Visibility = Visibility.Visible;
        PaletteQuery.Text = "";
        FilterPalette();
        PaletteQuery.Focus();
        Keyboard.Focus(PaletteQuery);
    }

    private void ClosePalette() => Palette.Visibility = Visibility.Collapsed;

    private void FilterPalette()
    {
        var words = Fold(PaletteQuery.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var items = PaletteItems().Where(i => words.All(w => i.Search.Contains(w))).ToList();
        PaletteList.ItemsSource = items;
        if (items.Count > 0) PaletteList.SelectedIndex = 0;
    }

    private void OnPaletteQuery(object sender, System.Windows.Controls.TextChangedEventArgs e) => FilterPalette();

    private void OnPaletteKey(object sender, KeyEventArgs e)
    {
        int n = PaletteList.Items.Count;
        switch (e.Key)
        {
            case Key.Down when n > 0:
                PaletteList.SelectedIndex = (PaletteList.SelectedIndex + 1) % n;
                PaletteList.ScrollIntoView(PaletteList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when n > 0:
                PaletteList.SelectedIndex = (PaletteList.SelectedIndex - 1 + n) % n;
                PaletteList.ScrollIntoView(PaletteList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                RunPaletteSelection();
                e.Handled = true;
                break;
        }
    }

    private void RunPaletteSelection()
    {
        if (PaletteList.SelectedItem is not PaletteItem item) return;
        ClosePalette();
        item.Run();
    }

    private void OnPaletteClick(object sender, MouseButtonEventArgs e) => RunPaletteSelection();

    private void OnPaletteBackdrop(object sender, MouseButtonEventArgs e) => ClosePalette();

    private void OnPaletteBox(object sender, MouseButtonEventArgs e) => e.Handled = true;

    // ---- seçim düzenleme ----

    private void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = Loc.T("Seçime dosya ekle") };
        if (dlg.ShowDialog(this) == true) AddToSelection(dlg.FileNames);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Multiselect = true, Title = Loc.T("Seçime klasör ekle") };
        if (dlg.ShowDialog(this) == true) AddToSelection(dlg.FolderNames);
    }

    private void OnClearSelection(object sender, RoutedEventArgs e)
    {
        _selection.Clear();
        OnSelectionUpdated();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddToSelection(files);
    }

    // ---- ön plana getirme (ikinci örnekten seçim geldiğinde) ----

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        Topmost = true;
        Topmost = false;
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Focus();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

public enum StatusKind { Info, Success, Warning, Error, Busy }
