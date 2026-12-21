using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Threading;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.App.Pages;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Localization;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App;

public sealed record NavItem(string Key, string Title, string Glyph, string Group, Func<PageBase> Factory, bool Danger = false,
    bool NeedsSelection = true)
{
    /// <summary>Modül ikonu (Assets/Modules); yoksa şablon <see cref="Glyph"/>'e düşer.</summary>
    public System.Windows.Media.ImageSource? Icon => ModuleIcons.For(Key);
}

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
            new("tools", "Terminal / Araçlar", "", "Sistem", () => new ToolsPage(), NeedsSelection: false),
            // Uygulama
            new("log", "Günlük ve Geri Al", "", "Uygulama", () => new LogPage(), NeedsSelection: false),
            new("settings", "Ayarlar", "", "Uygulama", () => new SettingsPage(), NeedsSelection: false),
            new("about", "Hakkında", "\uE946", "Uygulama", () => new AboutPage(), NeedsSelection: false),
        };
        var view = new ListCollectionView(items.Select(i => i with { Title = Loc.T(i.Title), Group = Loc.T(i.Group) }).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NavItem.Group)));
        Nav.ItemsSource = view;
        UiLocalizer.Apply(this);
        ElevatedBadge.Visibility = Privileges.IsElevated ? Visibility.Visible : Visibility.Collapsed;
        _dragLeaveTimer.Tick += (_, _) => HideDropOverlay();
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
        SelectionIcon.Source = null;
        SelectionSummary.ClearValue(TextBlock.FontFamilyProperty);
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
                SelectionSummary.FontFamily = (FontFamily)FindResource("KMonoFont");
                SelectionIcon.Source = ShellIcons.For(_selection[0]);
                SelectionGlyph.Text = folders == 1 ? "\uE8B7" : "\uE8A5";
                break;
            default:
                SelectionTitle.Text = Loc.F("{0} öğe", _selection.Count)
                    + (folders > 0 ? " · " + Loc.F("{0} klasör", folders) : "");
                SelectionSummary.Text = string.Join(", ", _selection.Take(4).Select(NameOf)) + (_selection.Count > 4 ? "…" : "");
                SelectionGlyph.Text = "\uE8F1";
                break;
        }
        SelectionGlyph.Visibility = SelectionIcon.Source is null ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = _selection.Count > 0;
        SelectionSummary.ToolTip = string.Join(Environment.NewLine, _selection);
        foreach (var page in _pages.Values) page.NotifySelectionChanged();
        UpdateEmptyState();
    }

    /// <summary>Seçim gerektiren sayfada seçim yoksa sayfa yerine boş durum gösterilir.</summary>
    private void UpdateEmptyState()
    {
        bool empty = Nav.SelectedItem is NavItem { NeedsSelection: true } && _selection.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        PageHost.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetStatus(string text, StatusKind kind = StatusKind.Info)
    {
        text = Loc.T(text);
        if (kind is StatusKind.Success or StatusKind.Error or StatusKind.Warning)
            text += " · " + DateTime.Now.ToString("HH:mm");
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
        UpdateEmptyState();
        PageScroll.ScrollToTop();
        AnimatePageIn();
        page.OnShown();
    }

    // ---- sabit sayfa başlığı ----

    private readonly Dictionary<PageBase, (string Title, string Hint)> _headers = [];
    private string _hintFull = "", _hintShort = "";
    private bool _hintExpanded;

    /// <summary>
    /// Sayfaların ilk iki öğesi (KSectionTitle + adsız KHint) ana pencereye taşınır: başlık tek satır
    /// olarak sabit kalır, açıklama ise sayfayla birlikte kayar ve yalnız ilk cümlesi gösterilir.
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
        HeaderTitle.Text = h.Title;
        HeaderIcon.Source = ModuleIcons.For(item.Key, large: true);
        HeaderIcon.Visibility = HeaderIcon.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _hintFull = h.Hint.Trim();
        _hintShort = FirstSentence(_hintFull);
        _hintExpanded = false;
        RenderHint();
    }

    /// <summary>İlk cümle: ". " / "! " / "? " sonrasında büyük harfle başlayan yerde keser ("ör. " gibi kısaltmaları atlar).</summary>
    private static string FirstSentence(string text)
    {
        for (int i = 0; i < text.Length - 2; i++)
        {
            if ((text[i] is '.' or '!' or '?') && char.IsWhiteSpace(text[i + 1]))
            {
                int j = i + 1;
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j < text.Length && (char.IsUpper(text[j]) || char.IsDigit(text[j]))) return text[..(i + 1)];
            }
        }
        return text;
    }

    private void RenderHint()
    {
        PageHint.Inlines.Clear();
        if (_hintFull.Length == 0) { PageHint.Visibility = Visibility.Collapsed; return; }
        PageHint.Visibility = Visibility.Visible;
        bool more = _hintShort.Length < _hintFull.Length;
        PageHint.Inlines.Add(new Run(_hintExpanded || !more ? _hintFull : _hintShort));
        if (!more) return;
        PageHint.Inlines.Add(new Run(" "));
        var link = new Hyperlink(new Run(Loc.T(_hintExpanded ? "Daha az" : "Ayrıntılar")));
        link.Click += (_, _) => { _hintExpanded = !_hintExpanded; RenderHint(); };
        PageHint.Inlines.Add(link);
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

    private sealed record PaletteItem(string Title, string Glyph, string Group, Action Run, string Search,
        System.Windows.Media.ImageSource? Icon = null);

    private List<PaletteItem> PaletteItems()
    {
        var list = Nav.Items.Cast<NavItem>()
            .Select(n => new PaletteItem(n.Title, n.Glyph, n.Group, () => Navigate(n.Key), Fold(n.Title + " " + n.Group + " " + n.Key), n.Icon))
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

    // Sürükleme göstergesi: alt öğeler arasında gezinirken DragLeave/DragEnter art arda gelir;
    // kısa bir gecikmeyle gizleyip yeni DragEnter/DragOver gelirse iptal ederek titremeyi önleriz.
    private readonly DispatcherTimer _dragLeaveTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    private void ShowDropOverlay(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _dragLeaveTimer.Stop();
        DropOverlay.Visibility = Visibility.Visible;
    }

    private void HideDropOverlay()
    {
        _dragLeaveTimer.Stop();
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void OnPreviewDragEnter(object sender, DragEventArgs e) => ShowDropOverlay(e);

    private void OnPreviewDragOver(object sender, DragEventArgs e) => ShowDropOverlay(e);

    private void OnPreviewDragLeave(object sender, DragEventArgs e)
    {
        _dragLeaveTimer.Stop();
        _dragLeaveTimer.Start();
    }

    private void OnPreviewDrop(object sender, DragEventArgs e) => HideDropOverlay();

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
