using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class LocksPage : PageBase
{
    public sealed record ProcessRow(int ProcessId, string Name, string Service, string ExePath);
    public sealed record FileRow(string Path, string Name);

    private const int MaxFiles = 5000;
    private List<string> _files = [];
    private string? _scannedFor;

    public LocksPage() => InitializeComponent();

    public override void OnShown() => _ = AutoScan();

    protected override void OnSelectionChanged()
    {
        if (Main.IsCurrentPage(this)) _ = AutoScan();
    }

    private Task AutoScan()
    {
        string key = string.Join("|", Paths);
        return key == _scannedFor || Paths.Count == 0 ? Task.CompletedTask : Scan();
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("dosya ya da klasör"))) return;
        await Scan();
    }

    private async Task Scan()
    {
        _scannedFor = string.Join("|", Paths);
        var roots = Paths.ToList();
        ScanButton.IsEnabled = false;
        Progress.IsIndeterminate = true;
        Status(Loc.T("Kilitleyen programlar aranıyor…"), StatusKind.Busy);
        try
        {
            var (files, truncated, lockers, locked) = await Task.Run(() =>
            {
                var files = CollectFiles(roots, out bool truncated);
                var lockers = LockDetector.FindLockers(files);
                var locked = files.Take(2000).Where(LockDetector.IsFileLocked).ToList();
                return (files, truncated, lockers, locked);
            });
            _files = files;
            Processes.ItemsSource = lockers.Where(l => !l.IsCurrentProcess)
                .Select(l => new ProcessRow(l.ProcessId, l.Name, l.ServiceName ?? "", ExePath(l.ProcessId))).ToList();
            LockedFiles.ItemsSource = locked.Select(f => new FileRow(Display(f), Path.GetFileName(Display(f)))).ToList();
            int count = ((ICollection<ProcessRow>)Processes.ItemsSource).Count;
            Summary.Text = count == 0
                ? Loc.F("{0} dosya tarandı: kilitleyen program bulunamadı.", files.Count)
                : Loc.F("{0} dosya tarandı: {1} program kullanıyor, {2} dosya kilitli.", files.Count, count, locked.Count);
            if (truncated) Summary.Text += " " + Loc.F("(İlk {0} dosya tarandı.)", MaxFiles);
            SummaryIcon.Text = count == 0 ? "\uE73E" : "\uE7BA";
            SummaryIcon.Foreground = TryFindResource(count == 0 ? "KSuccessBrush" : "KWarningBrush") as Brush;
            Status(Summary.Text, count == 0 ? StatusKind.Success : StatusKind.Warning);
        }
        finally
        {
            Progress.IsIndeterminate = false;
            ScanButton.IsEnabled = true;
        }
    }

    private static List<string> CollectFiles(IEnumerable<string> roots, out bool truncated)
    {
        var files = new List<string>();
        truncated = false;
        foreach (string root in roots)
        {
            string lp = PathUtil.ToLongPath(root);
            if (File.Exists(lp)) { files.Add(PathUtil.StripLongPrefix(lp)); continue; }
            if (!Directory.Exists(lp)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string f in Directory.EnumerateFiles(lp, "*", options))
            {
                if (files.Count >= MaxFiles) { truncated = true; return files; }
                files.Add(PathUtil.StripLongPrefix(f));
            }
        }
        return files;
    }

    private static string ExePath(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.MainModule?.FileName ?? "";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return "";
        }
    }

    private async void OnClose(object sender, RoutedEventArgs e)
    {
        if (_files.Count == 0) return;
        if (!Confirm(Loc.T("Dosyaları kullanan programlara kapatma isteği gönderilecek. Kaydedilmemiş veriler kaybolabilir. Devam edilsin mi?"),
                Loc.T("Programları kapat"), MessageBoxImage.Warning)) return;
        var files = _files;
        bool ok = await Task.Run(() => LockDetector.ShutdownLockers(files));
        Status(ok ? Loc.T("Kapatma isteği gönderildi.") : Loc.T("Bazı programlar kapatılamadı (yönetici yetkisi gerekebilir)."),
            ok ? StatusKind.Success : StatusKind.Warning);
        _scannedFor = null;
        await Scan();
    }

    private async void OnKill(object sender, RoutedEventArgs e)
    {
        if (Processes.SelectedItem is not ProcessRow row)
        {
            Status(Loc.T("Önce listeden bir program seçin."), StatusKind.Warning);
            return;
        }
        if (!Confirm(Loc.F("{0} (PID {1}) işlemi hemen sonlandırılacak; kaydedilmemiş veriler kaybolur. Devam edilsin mi?", row.Name, row.ProcessId),
                Loc.T("İşlemi sonlandır"), MessageBoxImage.Warning)) return;
        try
        {
            using var p = Process.GetProcessById(row.ProcessId);
            p.Kill(entireProcessTree: false);
            await p.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
            Status(Loc.F("{0} sonlandırıldı.", row.Name), StatusKind.Success);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            Status(Loc.F("{0} sonlandırılamadı: {1}", row.Name, ex.Message), StatusKind.Error);
        }
        _scannedFor = null;
        await Scan();
    }

    private void OnGoDelete(object sender, RoutedEventArgs e) => Main.Navigate("delete");
}
