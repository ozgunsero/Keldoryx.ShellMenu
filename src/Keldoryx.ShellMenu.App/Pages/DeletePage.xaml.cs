using System.IO;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class DeletePage : PageBase
{
    public sealed class Row
    {
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        public string Kind { get; set; } = "";
        public string Content { get; set; } = "";
        public string State { get; set; } = "Analiz edilmedi";
        public string? Detail { get; set; }
        public Brush? StateBrush { get; set; }
    }

    private readonly DeleteService _svc = new();

    public DeletePage() => InitializeComponent();

    protected override void OnSelectionChanged()
    {
        Items.ItemsSource = Paths.Select(p => new Row { Path = p, Name = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p, Detail = p }).ToList();
        LockersText.Visibility = Visibility.Collapsed;
        if (Main.IsCurrentPage(this) && Paths.Count > 0) _ = AnalyzeAsync();
    }

    public override void OnShown()
    {
        if (Paths.Count > 0) _ = AnalyzeAsync();
    }

    private void OnAnalyze(object sender, RoutedEventArgs e) => _ = AnalyzeAsync();

    private async Task AnalyzeAsync()
    {
        var paths = Paths.ToList();
        if (paths.Count == 0) return;
        Status("Analiz ediliyor (kilitler aranıyor)…", StatusKind.Busy);
        IReadOnlyList<DeleteItemAnalysis> analysis;
        try
        {
            analysis = await Task.Run(() => _svc.Analyze(paths));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status($"Analiz tamamlanamadı: {ex.Message}", StatusKind.Warning);
            return;
        }

        var warn = (Brush)FindResource("KWarningBrush");
        var ok = (Brush)FindResource("KSuccessBrush");
        Items.ItemsSource = analysis.Select(a => new Row
        {
            Path = a.Path,
            Name = Path.GetFileName(a.Path.TrimEnd('\\')) is { Length: > 0 } n ? n : a.Path,
            Kind = !a.Exists ? "—" : a.IsReparsePoint ? Loc.T("Bağlantı") : a.IsDirectory ? Loc.T("Klasör") : Loc.T("Dosya"),
            Content = !a.Exists ? "" : a.IsDirectory && !a.IsReparsePoint
                ? Loc.T($"{a.FileCount} dosya, ") + $"{FormatSize(a.TotalBytes)}{(a.ScanTruncated ? "+" : "")}"
                : FormatSize(a.TotalBytes),
            State = Loc.T(!a.Exists ? "Bulunamadı"
                : a.LockedFileCount > 0 ? $"{a.LockedFileCount} kilitli dosya"
                : HasBlockingAttrs(a.Attributes) ? "Korumalı öznitelikler (temizlenecek)"
                : PathUtil.Format(a.Path, PathFormat.Windows).Length >= 260 ? "Uzun yol (\\\\?\\ ile silinecek)"
                : "Silinebilir"),
            StateBrush = a.Exists && (a.LockedFileCount > 0 || HasBlockingAttrs(a.Attributes)) ? warn : ok,
            Detail = a.Path,
        }).ToList();

        var lockers = analysis.SelectMany(a => a.Lockers).DistinctBy(l => l.ProcessId).ToList();
        if (lockers.Count > 0)
        {
            LockersText.Text = Loc.T("Kullanan programlar: ") + string.Join(", ", lockers.Select(l => $"{l.Name} (PID {l.ProcessId}{(l.ServiceName is null ? "" : ", " + Loc.T("hizmet") + " " + l.ServiceName)})")) +
                               Loc.T(". 'Dosyayı kullanan programları kapat' seçeneğiyle kapatılabilir.");
            LockersText.Visibility = Visibility.Visible;
            OptCloseLockers.IsChecked = false;
        }
        else
        {
            LockersText.Visibility = Visibility.Collapsed;
        }
        Status($"{analysis.Count(a => a.Exists)} öğe analiz edildi; {analysis.Sum(a => a.LockedFileCount)} kilitli dosya.",
            lockers.Count > 0 ? StatusKind.Warning : StatusKind.Info);
    }

    private static bool HasBlockingAttrs(FileAttributes a) =>
        (a & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden)) != 0;

    private void OnRecycleChanged(object sender, RoutedEventArgs e)
        => DeleteButtonText.Text = Loc.T(OptRecycle.IsChecked == true ? "Geri Dönüşüm Kutusu'na gönder" : "Kalıcı olarak zorla sil");

    private void OnDelete(object sender, RoutedEventArgs e) => _ = DeleteAsync(forceElevated: OptReboot.IsChecked == true);

    private void OnDeleteElevated(object sender, RoutedEventArgs e) => _ = DeleteAsync(forceElevated: true);

    private async Task DeleteAsync(bool forceElevated)
    {
        var paths = Paths.ToList();
        if (!RequireSelection(paths, "silinecek öğeleri")) return;
        bool recycle = OptRecycle.IsChecked == true;

        if (!recycle && AppHost.Settings.ConfirmPermanentDelete)
        {
            string list = string.Join(Environment.NewLine, paths.Take(8).Select(p => "• " + p)) +
                          (paths.Count > 8 ? $"{Environment.NewLine}… ve {paths.Count - 8} öğe daha" : "");
            if (!Confirm($"{paths.Count} öğe ve tüm içerikleri KALICI olarak silinecek. Bu işlem geri alınamaz.{Environment.NewLine}{Environment.NewLine}{list}{Environment.NewLine}{Environment.NewLine}Devam edilsin mi?",
                    "Kalıcı silme onayı", MessageBoxImage.Warning))
            {
                Status("Silme iptal edildi.");
                return;
            }
        }

        var req = new OperationRequest
        {
            Operation = Ops.Delete,
            Paths = paths,
            Args =
            {
                ["recycle"] = recycle.ToString(),
                ["closeLockers"] = (OptCloseLockers.IsChecked == true).ToString(),
                ["scheduleOnReboot"] = (OptReboot.IsChecked == true).ToString(),
                ["takeOwnership"] = "false",
            },
        };
        // Yükseltilmiş yeniden denemede sahiplik alma seçeneği devreye girer.
        bool takeOwn = OptTakeOwnership.IsChecked == true;
        var result = await RunAsync(req, recycle ? "Geri Dönüşüm Kutusu'na taşınıyor…" : "Zorla siliniyor…", forceElevated,
            r => r.Args["takeOwnership"] = takeOwn.ToString());

        if (result.Delete is { } d)
        {
            var gone = d.Items.Where(i => i.Status is DeleteStatus.Deleted or DeleteStatus.Recycled or DeleteStatus.NotFound)
                              .Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var remaining = Paths.Where(p => !gone.Contains(p)).ToList();
            if (remaining.Count != Paths.Count) Main.LoadSelection(new SelectionPayload { Paths = remaining });
            if (d.Items.Any(i => i.Status == DeleteStatus.ScheduledOnReboot))
                MessageBox.Show(Main, Core.Localization.Loc.T("Bazı öğeler kullanımda olduğundan bilgisayar yeniden başlatıldığında silinecek."), Core.Localization.Loc.T("Yeniden başlatmada silinecek"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
