using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Pages;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Interop;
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
        Nav.ItemsSource = new ObservableCollection<NavItem>
        {
            new("delete", "Silmeye Zorla", "", () => new DeletePage(), Danger: true),
            new("icon", "Klasör Simgesi", "", () => new IconPage()),
            new("acl", "Yetkiler", "", () => new PermissionsPage()),
            new("path", "Yol Kopyala", "", () => new PathCopyPage()),
            new("hash", "Hash", "", () => new HashPage()),
            new("links", "Bağlantılar", "", () => new LinksPage()),
            new("attrs", "Öznitelikler", "", () => new AttributesPage()),
            new("tools", "Terminal / Araçlar", "", () => new ToolsPage()),
            new("log", "Günlük ve Geri Al", "", () => new LogPage()),
            new("settings", "Ayarlar", "", () => new SettingsPage()),
            new("about", "Hakkında", "\uE946", () => new AboutPage()),
        };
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
            0 => "Seçim yok — Explorer'da sağ tıklayın ya da dosyaları buraya sürükleyin.",
            1 => _selection[0],
            _ => $"{_selection.Count} öğe: {string.Join(", ", _selection.Take(3).Select(p => Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p))}{(_selection.Count > 3 ? "…" : "")}",
        };
        SelectionSummary.ToolTip = string.Join(Environment.NewLine, _selection);
        foreach (var page in _pages.Values) page.NotifySelectionChanged();
    }

    public void SetStatus(string text, StatusKind kind = StatusKind.Info)
    {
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
        UpdateBadgeText.Text = $"Güncelleme: {info.LatestText}";
        UpdateBadge.ToolTip = $"Keldoryx {info.LatestText} yayımlandı — Ayarlar > Güncellemeler";
        SetStatus($"Yeni sürüm var: {info.LatestText}. Ayarlar > Güncellemeler bölümünden kurabilirsiniz.");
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
            page.Attach(this);
            _pages[item.Key] = page;
        }
        PageHost.Content = page;
        page.OnShown();
    }

    // ---- seçim düzenleme ----

    private void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = "Seçime dosya ekle" };
        if (dlg.ShowDialog(this) == true) AddToSelection(dlg.FileNames);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Multiselect = true, Title = "Seçime klasör ekle" };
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
