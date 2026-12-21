using System.IO;
using System.IO.Compression;
using System.Windows;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class ArchivePage : PageBase
{
    private readonly ArchiveService _svc = new();
    private CancellationTokenSource? _cts;

    public ArchivePage() => InitializeComponent();

    private List<string> Archives => Files.Where(ArchiveService.IsArchive).ToList();

    protected override void OnSelectionChanged()
    {
        CreateInfo.Text = Paths.Count == 0
            ? Loc.T("Arşivlenecek öğeleri seçin.")
            : Loc.F("{0} öğe → {1}", Paths.Count, Path.GetFileName(ArchiveService.SuggestZipPath(Paths, Timestamp.IsChecked == true)));
        ExtractInfo.Text = Archives.Count == 0
            ? Loc.T("Açmak için bir ZIP, TAR ya da TAR.GZ dosyası seçin.")
            : string.Join(", ", Archives.Select(Path.GetFileName));
    }

    private void OnOption(object sender, RoutedEventArgs e) => OnSelectionChanged();

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private CompressionLevel SelectedLevel => Level.SelectedIndex switch
    {
        1 => CompressionLevel.Fastest,
        2 => CompressionLevel.SmallestSize,
        3 => CompressionLevel.NoCompression,
        _ => CompressionLevel.Optimal,
    };

    /// <summary>İlerleme, işlemi başlatan düğmenin yanında gösterilir (panel boştayken gizli).</summary>
    private async Task Work(Func<IProgress<double>, CancellationToken, string> work, string busy, bool extract)
    {
        var panel = extract ? ExtractProgressPanel : CreateProgressPanel;
        var bar = extract ? ExtractProgress : CreateProgress;
        var text = extract ? ExtractProgressText : CreateProgressText;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        CreateButton.IsEnabled = ExtractButton.IsEnabled = false;
        bar.Value = 0;
        text.Text = "0%";
        panel.Visibility = Visibility.Visible;
        Status(busy, StatusKind.Busy);
        var progress = new Progress<double>(v =>
        {
            bar.Value = v;
            text.Text = $"{Math.Clamp((int)Math.Round(v * 100), 0, 100)}%";
        });
        try
        {
            Status(await Task.Run(() => work(progress, ct), ct), StatusKind.Success);
        }
        catch (OperationCanceledException) { Status(Loc.T("İptal edildi."), StatusKind.Warning); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or NotSupportedException)
        {
            Status(ex.Message, StatusKind.Error);
        }
        finally
        {
            CreateButton.IsEnabled = ExtractButton.IsEnabled = true;
            panel.Visibility = Visibility.Collapsed;
            bar.Value = 0;
            _cts.Dispose();
            _cts = null;
            OnSelectionChanged();
        }
    }

    private Task Create(string zip)
    {
        var items = Paths.ToList();
        var level = SelectedLevel;
        return Work((p, ct) =>
        {
            var r = _svc.CreateZip(items, zip, level, p, ct);
            long size = new FileInfo(Core.PathUtil.ToLongPath(r.Path)).Length;
            return Loc.F("Arşiv oluşturuldu: {0} ({1} öğe, {2} → {3})", Path.GetFileName(r.Path), r.Entries, FormatSize(r.Bytes), FormatSize(size));
        }, Loc.T("Arşivleniyor…"), extract: false);
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        await Create(ArchiveService.SuggestZipPath(Paths, Timestamp.IsChecked == true));
    }

    private async void OnCreateAs(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        string suggested = ArchiveService.SuggestZipPath(Paths, Timestamp.IsChecked == true);
        var dlg = new SaveFileDialog
        {
            Title = Loc.T("ZIP arşivini kaydet"),
            Filter = Loc.T("ZIP arşivi") + " (*.zip)|*.zip",
            FileName = Path.GetFileName(suggested),
            InitialDirectory = Path.GetDirectoryName(suggested),
            OverwritePrompt = false,
        };
        if (dlg.ShowDialog(Main) != true) return;
        if (File.Exists(dlg.FileName)) { Status(Loc.T("Bu adla bir dosya zaten var; başka bir ad seçin."), StatusKind.Warning); return; }
        await Create(dlg.FileName);
    }

    private Task Extract(string? destination)
    {
        var archives = Archives;
        return Work((p, ct) =>
        {
            var results = new List<ArchiveResult>();
            for (int i = 0; i < archives.Count; i++)
            {
                string? dest = destination is null ? null
                    : SplitJoinService.UniquePath(Path.Combine(destination, ArchiveService.StemOf(archives[i])));
                results.Add(_svc.Extract(archives[i], dest, ct));
                p.Report((i + 1.0) / archives.Count);
            }
            return results.Count == 1
                ? Loc.F("Açıldı: {0} ({1} öğe)", results[0].Path, results[0].Entries)
                : Loc.F("{0} arşiv açıldı.", results.Count);
        }, Loc.T("Arşiv açılıyor…"), extract: true);
    }

    private async void OnExtract(object sender, RoutedEventArgs e)
    {
        if (Archives.Count == 0) { Status(Loc.T("Açmak için bir ZIP, TAR ya da TAR.GZ dosyası seçin."), StatusKind.Warning); return; }
        await Extract(null);
    }

    private async void OnExtractTo(object sender, RoutedEventArgs e)
    {
        if (Archives.Count == 0) { Status(Loc.T("Açmak için bir ZIP, TAR ya da TAR.GZ dosyası seçin."), StatusKind.Warning); return; }
        var dlg = new OpenFolderDialog { Title = Loc.T("Arşivin açılacağı klasörü seçin") };
        if (dlg.ShowDialog(Main) != true) return;
        await Extract(dlg.FolderName);
    }
}
