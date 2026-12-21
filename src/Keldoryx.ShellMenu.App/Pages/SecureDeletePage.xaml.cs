using System.IO;
using System.Windows;
using System.Windows.Controls;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SecureDeletePage : PageBase
{
    public sealed record ItemRow(string Path, string Name, string DisplayPath);

    public SecureDeletePage()
    {
        InitializeComponent();
        int passes = AppHost.Settings.SecureDeletePasses;
        Passes.SelectedIndex = passes >= 7 ? 2 : passes >= 3 ? 1 : 0;
        UpdateWipeButton(0);
    }

    protected override void OnSelectionChanged()
    {
        ItemList.ItemsSource = Paths.Select(p => new ItemRow(p,
            Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : Display(p), Display(p))).ToList();
        int files = 0, folders = 0;
        foreach (var p in Paths)
            if (Directory.Exists(PathUtil.ToLongPath(p))) folders++; else files++;
        Totals.Text = Paths.Count == 0 ? Loc.T("Seçim yok.") : Loc.F("{0} dosya, {1} klasör seçili.", files, folders);
        UpdateWipeButton(Paths.Count);
    }

    private void UpdateWipeButton(int count)
    {
        WipeButtonText.Text = Loc.F("{0} öğeyi güvenli sil", count);
        WipeButton.IsEnabled = count > 0;
    }

    private async void OnWipe(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        int passes = int.Parse((string)((ComboBoxItem)Passes.SelectedItem).Tag);
        AppHost.Settings.SecureDeletePasses = passes;
        AppHost.SaveSettings();

        string list = string.Join(Environment.NewLine, Paths.Take(8).Select(Display)) + (Paths.Count > 8 ? Environment.NewLine + "…" : "");
        if (!Confirm(Loc.F("Aşağıdaki {0} öğe ve içerikleri {1} geçişle üzerine yazılıp kalıcı olarak silinecek. Bu işlem geri alınamaz.", Paths.Count, passes)
                     + Environment.NewLine + Environment.NewLine + list, Loc.T("Güvenli sil"), MessageBoxImage.Warning)) return;

        var req = new OperationRequest { Operation = Ops.SecureDelete, Paths = Paths.ToList(), Args = { ["passes"] = passes.ToString() } };
        await RunAsync(req, Loc.T("Güvenli siliniyor…"));
        Main.SetSelection(Paths.Where(p => File.Exists(PathUtil.ToLongPath(p)) || Directory.Exists(PathUtil.ToLongPath(p))).ToList());
    }
}
