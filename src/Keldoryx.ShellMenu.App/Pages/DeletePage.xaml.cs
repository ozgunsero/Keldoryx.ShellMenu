using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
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
        public string DisplayPath => PathUtil.StripLongPrefix(Path);
        public string Kind { get; set; } = "";
        public string Content { get; set; } = "";
        public string State { get; set; } = Loc.T("Analiz edilmedi");
        /// <summary>Durum simgesi (Segoe Fluent Icons): renk tek başına anlam taşımasın.</summary>
        public string Glyph { get; set; } = "";
        public string? Detail { get; set; }
        public Brush? StateBrush { get; set; }
    }

    private readonly DeleteService _svc = new();

    public DeletePage()
    {
        InitializeComponent();
        UpdateDeleteButton();
    }

    protected override void OnSelectionChanged()
    {
        Items.ItemsSource = Paths.Select(p => new Row { Path = p, Name = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p }).ToList();
        LockersPanel.Visibility = Visibility.Collapsed;
        UpdateDeleteButton();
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
        var muted = TryFindResource("TextFillColorSecondaryBrush") as Brush;
        Items.ItemsSource = analysis.Select(a =>
        {
            var row = new Row
            {
                Path = a.Path,
                Name = Path.GetFileName(a.Path.TrimEnd('\\')) is { Length: > 0 } n ? n : a.Path,
                Kind = !a.Exists ? "—" : a.IsReparsePoint ? Loc.T("Bağlantı") : a.IsDirectory ? Loc.T("Klasör") : Loc.T("Dosya"),
                Content = !a.Exists ? "" : a.IsDirectory && !a.IsReparsePoint
                    ? Loc.F("{0} dosya", a.FileCount) + $", {FormatSize(a.TotalBytes)}{(a.ScanTruncated ? "+" : "")}"
                    : FormatSize(a.TotalBytes),
            };
            int pathLength = PathUtil.Format(a.Path, PathFormat.Windows).Length;
            if (!a.Exists)
            {
                (row.State, row.Glyph, row.StateBrush) = (Loc.T("Bulunamadı"), "\uE711", muted);
                row.Detail = Loc.T("Taşınmış ya da zaten silinmiş olabilir.");
            }
            else if (a.LockedFileCount > 0)
            {
                (row.State, row.Glyph, row.StateBrush) = (Loc.F("{0} kilitli dosya", a.LockedFileCount), "\uE7BA", warn);
                var names = a.Lockers.Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                row.Detail = names.Count > 0 ? Loc.F("Kullanan: {0}", string.Join(", ", names)) : null;
            }
            else if (HasBlockingAttrs(a.Attributes))
            {
                (row.State, row.Glyph, row.StateBrush) = (Loc.T("Korumalı öznitelikler (temizlenecek)"), "\uE7BA", warn);
                row.Detail = DescribeBlockingAttrs(a.Attributes);
            }
            else if (pathLength >= 260)
            {
                (row.State, row.Glyph, row.StateBrush) = (Loc.T("Uzun yol (\\\\?\\ ile silinecek)"), "\uE73E", ok);
                row.Detail = Loc.F("{0} karakter", pathLength);
            }
            else
            {
                (row.State, row.Glyph, row.StateBrush) = (Loc.T("Silinebilir"), "\uE73E", ok);
            }
            return row;
        }).ToList();

        var lockers = analysis.SelectMany(a => a.Lockers).DistinctBy(l => l.ProcessId).ToList();
        if (lockers.Count > 0)
        {
            LockersText.Text = Loc.T("Kullanan programlar: ") + string.Join(", ", lockers.Select(l => $"{l.Name} (PID {l.ProcessId}{(l.ServiceName is null ? "" : ", " + Loc.T("hizmet") + " " + l.ServiceName)})")) +
                               Loc.T(". 'Dosyayı kullanan programları kapat' seçeneğiyle kapatılabilir.");
            LockersPanel.Visibility = Visibility.Visible;
            OptCloseLockers.IsChecked = false;
        }
        else
        {
            LockersPanel.Visibility = Visibility.Collapsed;
        }
        Status($"{analysis.Count(a => a.Exists)} öğe analiz edildi; {analysis.Sum(a => a.LockedFileCount)} kilitli dosya.",
            lockers.Count > 0 ? StatusKind.Warning : StatusKind.Info);
    }

    private static bool HasBlockingAttrs(FileAttributes a) =>
        (a & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden)) != 0;

    private static string DescribeBlockingAttrs(FileAttributes a)
    {
        var parts = new List<string>();
        if (a.HasFlag(FileAttributes.ReadOnly)) parts.Add(Loc.T("Salt okunur"));
        if (a.HasFlag(FileAttributes.Hidden)) parts.Add(Loc.T("Gizli"));
        if (a.HasFlag(FileAttributes.System)) parts.Add(Loc.T("Sistem"));
        return string.Join(", ", parts);
    }

    private void OnRecycleChanged(object sender, RoutedEventArgs e) => UpdateDeleteButton();

    /// <summary>Ana düğme: öğe sayısını gösterir; Geri Dönüşüm Kutusu güvenli varsayılandır (aksan), kalıcı silme kırmızıdır.</summary>
    private void UpdateDeleteButton()
    {
        if (DeleteButton is null || DeleteButtonText is null || OptRecycle is null) return;
        int count = Main is null ? 0 : Paths.Count;
        bool recycle = OptRecycle.IsChecked == true;
        DeleteButtonText.Text = recycle
            ? Loc.F("{0} öğeyi Geri Dönüşüm Kutusu'na gönder", count)
            : Loc.F("{0} öğeyi kalıcı olarak sil", count);
        DeleteButton.Style = (Style)FindResource(recycle ? "KAccentButton" : "KDangerButton");
        DeleteButton.IsEnabled = count > 0;
        if (MoreButton is not null) MoreButton.IsEnabled = count > 0;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        if (menu.Items.Count > 0 && menu.Items[0] is System.Windows.Controls.MenuItem item) item.Header = Loc.T("Yönetici olarak sil");
        menu.PlacementTarget = MoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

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
                          (paths.Count > 8 ? Environment.NewLine + Loc.F("… ve {0} öğe daha", paths.Count - 8) : "");
            string nl2 = Environment.NewLine + Environment.NewLine;
            if (!Confirm(Loc.F("{0} öğe ve tüm içerikleri kalıcı olarak silinecek. Bu işlem geri alınamaz.", paths.Count) + nl2 + list + nl2 + Loc.T("Devam edilsin mi?"),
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
