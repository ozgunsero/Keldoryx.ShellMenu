using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class IconPage : PageBase
{
    public sealed record IconItem(int Index, ImageSource Image);

    private readonly FolderIconService _svc = new();

    public IconPage()
    {
        InitializeComponent();
        IconFile.Text = @"%SystemRoot%\System32\shell32.dll";
        LoadIcons();
    }

    protected override void OnSelectionChanged()
    {
        var folders = Folders;
        if (folders.Count == 0) { CurrentText.Text = Loc.T("Bu özellik için bir veya daha fazla klasör seçin."); return; }
        var info = _svc.Get(folders[0]);
        CurrentText.Text = Loc.T(folders.Count == 1
            ? $"Klasör: {folders[0]}\nGeçerli simge: {info.IconResource ?? "varsayılan"}"
            : $"{folders.Count} klasör seçili. İlki: {folders[0]} (simge: {info.IconResource ?? "varsayılan"})");
    }

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        IconFile.Text = (string)((FrameworkElement)sender).Tag;
        LoadIcons();
    }

    private void OnPresetSelf(object sender, RoutedEventArgs e)
    {
        IconFile.Text = Path.Combine(AppContext.BaseDirectory, "Keldoryx.ShellMenu.App.exe");
        LoadIcons();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("Simge kaynağı seç"),
            Filter = Loc.T("Simge kaynakları (*.ico;*.dll;*.exe;*.icl)|*.ico;*.dll;*.exe;*.icl|Tüm dosyalar|*.*"),
        };
        if (dlg.ShowDialog(Main) != true) return;
        IconFile.Text = dlg.FileName;
        LoadIcons();
    }

    private void OnIconFileKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) LoadIcons();
    }

    private void LoadIcons()
    {
        string file = Environment.ExpandEnvironmentVariables(IconFile.Text.Trim().Trim('"'));
        var items = new List<IconItem>();
        int count = FolderIconService.CountIcons(file);
        int max = Math.Min(count, 600);
        for (int i = 0; i < max; i++)
        {
            var large = new nint[1];
            if (ExtractIconEx(file, i, large, null, 1) == 0 || large[0] == 0) continue;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                items.Add(new IconItem(i, src));
            }
            finally
            {
                DestroyIcon(large[0]);
            }
        }
        Icons.ItemsSource = items;
        if (items.Count > 0) Icons.SelectedIndex = 0;
        IconCount.Text = count == 0 ? Loc.T("Bu dosyada simge bulunamadı.") : Loc.F("{0} simge", count) + (count > max ? Loc.F(" (ilk {0} gösteriliyor)", max) : "");
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, "klasör")) return;
        if (Icons.SelectedItem is not IconItem icon) { Status("Listeden bir simge seçin.", StatusKind.Warning); return; }
        await RunAsync(new OperationRequest
        {
            Operation = Ops.IconSet,
            Paths = Folders.ToList(),
            Args =
            {
                // Ortam değişkeni korunur: desktop.ini taşınabilir kalır (%SystemRoot%...).
                ["iconFile"] = IconFile.Text.Trim().Trim('"'),
                ["iconIndex"] = icon.Index.ToString(),
                ["deepRefresh"] = (DeepRefresh.IsChecked == true).ToString(),
            },
        }, "Simge uygulanıyor…");
        OnSelectionChanged();
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, "klasör")) return;
        await RunAsync(new OperationRequest
        {
            Operation = Ops.IconClear,
            Paths = Folders.ToList(),
            Args = { ["deepRefresh"] = (DeepRefresh.IsChecked == true).ToString() },
        }, "Varsayılan simgeye dönülüyor…");
        OnSelectionChanged();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, nint[]? large, nint[]? small, uint count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
}
