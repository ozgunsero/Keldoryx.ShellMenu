using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.App.Pages;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Localization;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App;

public sealed record NavItem(string Key, string Title, string Glyph, string Group, Func<PageBase> Factory, bool Danger = false);

public partial class MainWindow : Window
{
    private readonly Dictionary<string, PageBase> _pages = [];
    private readonly List<string> _selection = [];

    public MainWindow()
    {
        InitializeComponent();
        var items = new List<NavItem>
        {
            // Silme ve kilitler
            new("delete", "Silmeye Zorla", "", "Silme ve kilitler", () => new DeletePage(), Danger: true),
            new("securedelete", "Güvenli Silme", "\uE72E", "Silme ve kilitler", () => new SecureDeletePage(), Danger: true),
            new("locks", "Kim Kilitliyor?", "\uE9F5", "Silme ve kilitler", () => new LocksPage()),
            // Dosya işlemleri
            new("favorites", "Kopyala / Taşı", "\uE8C8", "Dosya işlemleri", () => new FavoritesPage()),
            new("archive", "Arşiv", "\uF012", "Dosya işlemleri", () => new ArchivePage()),
            new("convert", "Dönüştür", "\uE8AB", "Dosya işlemleri", () => new ConvertPage()),
            new("split", "Böl / Birleştir", "\uE8C6", "Dosya işlemleri", () => new SplitPage()),
            new("rename", "Toplu Ad Değiştir", "\uE8AC", "Dosya işlemleri", () => new RenamePage()),
            new("dates", "Dosya Tarihleri", "\uE787", "Dosya işlemleri", () => new DatesPage()),
            // Klasör
            new("size", "Klasör Boyutu", "\uEB05", "Klasör", () => new SizePage()),
            new("icon", "Klasör Simgesi", "", "Klasör", () => new IconPage()),
            new("colors", "Klasör Rengi", "\uE790", "Klasör", () => new ColorsPage()),
            // Yol, pano ve doğrulama
            new("path", "Yol Kopyala", "", "Yol, pano ve doğrulama", () => new PathCopyPage()),
            new("clipboard", "İçeriği Panoya", "\uE77F", "Yol, pano ve doğrulama", () => new ClipboardPage()),
            new("hash", "Hash", "", "Yol, pano ve doğrulama", () => new HashPage()),
            // Sistem
            new("acl", "Yetkiler", "", "Sistem", () => new PermissionsPage()),
            new("attrs", "Öznitelikler", "", "Sistem", () => new AttributesPage()),
            new("links", "Bağlantılar", "", "Sistem", () => new LinksPage()),
            new("tools", "Terminal / Araçlar", "", "Sistem", () => new ToolsPage()),
            // Uygulama
            new("log", "Günlük ve Geri Al", "", "Uygulama", () => new LogPage()),
            new("settings", "Ayarlar", "", "Uygulama", () => new SettingsPage()),
            new("about", "Hakkında", "\uE946", "Uygulama", () => new AboutPage()),
        };
        var view = new ListCollectionView(items.Select(i => i with { Title = Loc.T(i.Title), Group = Loc.T(i.Group) }).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NavItem.Group)));
        Nav.ItemsSource = view;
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
        static string NameOf(string p) => Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p;
        int folders = _selection.Count(Directory.Exists);
        switch (_selection.Count)
        {
            case 0:
                SelectionTitle.Text = Loc.T("Seçim yok");
                SelectionSummary.Text = Loc.T("Explorer'da sağ tıklayın ya da dosyaları buraya sürükleyin.");
                SelectionGlyph.Text = "\uE8B7";
                break;
            case 1:
                SelectionTitle.Text = NameOf(_selection[0]);
                SelectionSummary.Text = _selection[0];
                SelectionGlyph.Text = folders == 1 ? "\uE8B7" : "\uE8A5";
                break;
            default:
                SelectionTitle.Text = Loc.F("{0} öğe", _selection.Count)
                    + (folders > 0 ? " · " + Loc.F("{0} klasör", folders) : "");
                SelectionSummary.Text = string.Join(", ", _selection.Take(4).Select(NameOf)) + (_selection.Count > 4 ? "…" : "");
                SelectionGlyph.Text = "\uE8F1";
                break;
        }
        ClearButton.IsEnabled = _selection.Count > 0;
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
        ShowHeader(item, page);
        PageHost.Content = page;
        PageScroll.ScrollToTop();
        AnimatePageIn();
        page.OnShown();
    }

    // ---- sabit sayfa başlığı ----

    private readonly Dictionary<PageBase, (string Title, string Hint)> _headers = [];

    /// <summary>
    /// Sayfaların ilk iki öğesi (KSectionTitle + KHint) ana penceredeki sabit başlığa taşınır;
    /// böylece başlık kaydırmada görünür kalır ve tüm sayfalarda aynı hizada durur.
    /// </summary>
    private void ShowHeader(NavItem item, PageBase page)
    {
        if (!_headers.TryGetValue(page, out var h))
        {
            h = (item.Title, "");
            if (page.Content is Panel panel)
            {
                var titleStyle = (Style)FindResource("KSectionTitle");
                var hintStyle = (Style)FindResource("KHint");
                foreach (var tb in panel.Children.OfType<TextBlock>().Take(2).ToList())
                {
                    if (tb.Style == titleStyle) { h.Title = tb.Text; tb.Visibility = Visibility.Collapsed; }
                    else if (tb.Style == hintStyle && string.IsNullOrEmpty(tb.Name)) { h.Hint = tb.Text; tb.Visibility = Visibility.Collapsed; }
                }
            }
            _headers[page] = h;
        }
        HeaderGlyph.Text = item.Glyph;
        HeaderGlyph.Foreground = (Brush)FindResource(item.Danger ? "KDangerBrush" : "KAccentBrush");
        HeaderGroup.Text = item.Group;
        HeaderTitle.Text = h.Title;
        HeaderHint.Text = h.Hint;
        HeaderHint.Visibility = h.Hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Kısa giriş geçişi; Windows'ta animasyonlar kapalıysa (azaltılmış hareket) atlanır.</summary>
    private void AnimatePageIn()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        PageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    // ---- komut paleti (Ctrl+K) ----

    private sealed record PaletteItem(string Title, string Glyph, string Group, Action Run, string Search);

    private List<PaletteItem> PaletteItems()
    {
        var list = Nav.Items.Cast<NavItem>()
            .Select(n => new PaletteItem(n.Title, n.Glyph, n.Group, () => Navigate(n.Key), Fold(n.Title + " " + n.Group + " " + n.Key)))
            .ToList();
        list.Add(new(Loc.T("Seçime dosya ekle"), "\uE8E5", Loc.T("Seçim"), () => OnAddFiles(this, new RoutedEventArgs()), Fold(Loc.T("Seçime dosya ekle") + " file")));
        list.Add(new(Loc.T("Seçime klasör ekle"), "\uE8F4", Loc.T("Seçim"), () => OnAddFolder(this, new RoutedEventArgs()), Fold(Loc.T("Seçime klasör ekle") + " folder")));
        list.Add(new(Loc.T("Seçimi temizle"), "\uE894", Loc.T("Seçim"), () => OnClearSelection(this, new RoutedEventArgs()), Fold(Loc.T("Seçimi temizle") + " clear")));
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

    private void ClosePalette()
    {
        Palette.Visibility = Visibility.Collapsed;
        (Nav.ItemContainerGenerator.ContainerFromItem(Nav.SelectedItem) as UIElement)?.Focus();
    }

    private void OnOpenPalette(object sender, RoutedEventArgs e) => OpenPalette();

    private void FilterPalette()
    {
        var words = Fold(PaletteQuery.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var items = PaletteItems().Where(i => words.All(w => i.Search.Contains(w))).ToList();
        PaletteList.ItemsSource = items;
        PaletteEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
