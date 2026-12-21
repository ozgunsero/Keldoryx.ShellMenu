using System.Diagnostics;
using System.IO;
using System.Windows;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SizePage : PageBase
{
    public sealed record SizeRow(string Name, string Path, bool IsDirectory, string Glyph, string SizeText, double BarWidth, string PercentText, string FilesText);
    public sealed record FileRow(string Name, string Path, string SizeText, string Folder);

    private CancellationTokenSource? _cts;
    private string? _current;
    private string? _analyzedFor;

    public SizePage() => InitializeComponent();

    private string? Target => Folders.FirstOrDefault() ?? (Paths.FirstOrDefault() is { } f ? Path.GetDirectoryName(f) : null);

    protected override void OnSelectionChanged()
    {
        if (Main.IsCurrentPage(this)) _ = AutoAnalyze();
    }

    public override void OnShown() => _ = AutoAnalyze();

    private Task AutoAnalyze()
    {
        // Menüden açıldığında seçili klasör kendiliğinden analiz edilsin (aynı seçim için tekrar etme).
        string? target = Target;
        if (target is null || target == _analyzedFor || _cts is not null) return Task.CompletedTask;
        return Analyze(target);
    }

    private async void OnAnalyze(object sender, RoutedEventArgs e)
    {
        if (Target is not { } t) { RequireSelection([], Loc.T("klasör")); return; }
        await Analyze(t);
    }

    private async Task Analyze(string folder)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _current = folder;
        _analyzedFor = Target;
        AnalyzeButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Progress.IsIndeterminate = true;
        Progress.Visibility = Visibility.Visible;
        Summary.Text = "";
        Status(Loc.F("{0} analiz ediliyor…", Display(folder)), StatusKind.Busy);
        var sw = Stopwatch.StartNew();
        var progress = new Progress<long>(n => Summary.Text = Loc.F("{0} öğe tarandı…", n.ToString("N0")));
        try
        {
            var report = await Task.Run(() => FolderSizeService.Analyze(folder, 50, progress, ct), ct);
            Show(report);
            Status(Loc.F("Analiz tamamlandı: {0} ({1} sn).", FormatSize(report.TotalSize), sw.Elapsed.TotalSeconds.ToString("0.0")), StatusKind.Success);
        }
        catch (OperationCanceledException)
        {
            Status(Loc.T("Analiz iptal edildi."), StatusKind.Warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status(ex.Message, StatusKind.Error);
        }
        finally
        {
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            AnalyzeButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            _cts = null;
        }
    }

    private void Show(FolderSizeReport r)
    {
        Summary.Text = Loc.F("{0}: toplam {1} · {2} dosya · {3} klasör", Display(r.Root), FormatSize(r.TotalSize),
            r.FileCount.ToString("N0"), r.FolderCount.ToString("N0"));
        long max = Math.Max(1, r.Children.Count > 0 ? r.Children.Max(c => c.Size) : 1);
        double total = Math.Max(1, r.TotalSize);
        Children.ItemsSource = r.Children.Select(c => new SizeRow(
            c.Name, c.Path, c.IsDirectory, c.IsDirectory ? "" : "", FormatSize(c.Size),
            120.0 * c.Size / max, $"{100.0 * c.Size / total:0.#}%", c.IsDirectory ? c.FileCount.ToString("N0") : "")).ToList();
        Largest.ItemsSource = r.LargestFiles.Select(f => new FileRow(f.Name, f.Path, FormatSize(f.Size),
            Display(Path.GetDirectoryName(f.Path) ?? ""))).ToList();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async void OnDrillDown(object sender, RoutedEventArgs e)
    {
        if (Children.SelectedItem is SizeRow { IsDirectory: true } row) await Analyze(row.Path);
        else if (Children.SelectedItem is SizeRow file) Reveal(file.Path);
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if (Children.SelectedItem is SizeRow row) Reveal(row.Path);
        else if (_current is not null) Reveal(_current);
    }

    private void OnRevealFile(object sender, RoutedEventArgs e)
    {
        if (Largest.SelectedItem is FileRow row) Reveal(row.Path);
    }

    private static void Reveal(string path)
        => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{PathUtil.StripLongPrefix(path)}\"") { UseShellExecute = true });
}
