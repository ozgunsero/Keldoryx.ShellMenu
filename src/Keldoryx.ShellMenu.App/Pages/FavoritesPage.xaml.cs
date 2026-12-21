using System.IO;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class FavoritesPage : PageBase
{
    public sealed record Target(string Name, string Path);

    private readonly FileTransferService _svc = new();

    public FavoritesPage()
    {
        InitializeComponent();
        Conflict.SelectedIndex = (int)AppHost.Settings.TransferConflict;
        Reload();
    }

    private void Reload(int select = 0)
    {
        Targets.ItemsSource = AppHost.Settings.FavoriteFolders
            .Select(p => new Target(Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p, p)).ToList();
        if (AppHost.Settings.FavoriteFolders.Count > 0)
            Targets.SelectedIndex = Math.Clamp(select, 0, AppHost.Settings.FavoriteFolders.Count - 1);
    }

    private void AddTargets(IEnumerable<string> folders)
    {
        var list = AppHost.Settings.FavoriteFolders;
        int added = 0;
        foreach (var f in folders)
            if (!list.Contains(f, StringComparer.OrdinalIgnoreCase)) { list.Add(f); added++; }
        AppHost.SaveSettings();
        Reload(list.Count - 1);
        Status(Loc.F("{0} hedef eklendi.", added), StatusKind.Success);
    }

    private void OnAddTarget(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Hedef klasör seçin"), Multiselect = true };
        if (dlg.ShowDialog(Main) == true) AddTargets(dlg.FolderNames);
    }

    private void OnAddSelected(object sender, RoutedEventArgs e)
    {
        if (RequireSelection(Folders, Loc.T("klasör"))) AddTargets(Folders);
    }

    private void OnUp(object sender, RoutedEventArgs e)
    {
        int i = Targets.SelectedIndex;
        if (i <= 0) return;
        var list = AppHost.Settings.FavoriteFolders;
        (list[i - 1], list[i]) = (list[i], list[i - 1]);
        AppHost.SaveSettings();
        Reload(i - 1);
    }

    private void OnRemoveTarget(object sender, RoutedEventArgs e)
    {
        int i = Targets.SelectedIndex;
        if (i < 0) return;
        AppHost.Settings.FavoriteFolders.RemoveAt(i);
        AppHost.SaveSettings();
        Reload(i);
    }

    private void OnConflictChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        AppHost.Settings.TransferConflict = (ConflictMode)Math.Max(0, Conflict.SelectedIndex);
        AppHost.SaveSettings();
    }

    private string? SelectedTarget()
    {
        if (Targets.SelectedItem is Target t) return t.Path;
        Status(Loc.T("Önce bir hedef klasör ekleyin ya da seçin."), StatusKind.Warning);
        return null;
    }

    private async Task Transfer(string destination, bool move)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        var sources = Paths.ToList();
        var conflict = (ConflictMode)Math.Max(0, Conflict.SelectedIndex);
        CopyButton.IsEnabled = MoveButton.IsEnabled = false;
        TransferProgress.Value = 0;
        TransferText.Text = $"0/{sources.Count}";
        TransferProgressPanel.Visibility = Visibility.Visible;
        var progress = new Progress<(int Index, string Name)>(p =>
        {
            TransferProgress.Value = (double)p.Index / Math.Max(1, sources.Count);
            TransferText.Text = $"{p.Index + 1}/{sources.Count}";
            Status(Loc.F("{0}: {1} ({2}/{3})", move ? Loc.T("Taşınıyor") : Loc.T("Kopyalanıyor"), p.Name, p.Index + 1, sources.Count), StatusKind.Busy);
        });
        try
        {
            var r = await Task.Run(() => _svc.Transfer(sources, destination, move, conflict, progress));
            string verb = move ? Loc.T("taşındı") : Loc.T("kopyalandı");
            string msg = Loc.F("{0} öğe {1} → {2} ({3}).", r.Done, verb, destination, FormatSize(r.Bytes));
            if (r.Skipped > 0) msg += " " + Loc.F("{0} öğe atlandı.", r.Skipped);
            if (move && r.Targets.Count > 0)
                Main.SetSelection(r.Targets.Concat(sources.Where(s => File.Exists(Core.PathUtil.ToLongPath(s)) || Directory.Exists(Core.PathUtil.ToLongPath(s)))));
            if (r.Errors.Count == 0) Status(msg, StatusKind.Success);
            else
            {
                Status(msg + " " + Loc.F("{0} hata.", r.Errors.Count), StatusKind.Error);
                MessageBox.Show(Main, string.Join(Environment.NewLine, r.Errors.Take(12)), Loc.T("İşlem tamamlanamadı"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status(ex.Message, StatusKind.Error);
        }
        finally
        {
            CopyButton.IsEnabled = MoveButton.IsEnabled = true;
            TransferProgressPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnCopy(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget() is { } t) await Transfer(t, move: false);
    }

    private async void OnMove(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget() is { } t) await Transfer(t, move: true);
    }

    private string? PickFolder()
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Hedef klasör seçin") };
        return dlg.ShowDialog(Main) == true ? dlg.FolderName : null;
    }

    private async void OnCopyElsewhere(object sender, RoutedEventArgs e)
    {
        if (Paths.Count > 0 && PickFolder() is { } t) await Transfer(t, move: false);
        else RequireSelection(Paths, Loc.T("öğe"));
    }

    private async void OnMoveElsewhere(object sender, RoutedEventArgs e)
    {
        if (Paths.Count > 0 && PickFolder() is { } t) await Transfer(t, move: true);
        else RequireSelection(Paths, Loc.T("öğe"));
    }
}
