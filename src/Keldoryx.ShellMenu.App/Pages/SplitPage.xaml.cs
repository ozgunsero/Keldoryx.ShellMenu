using System.IO;
using System.Windows;
using System.Windows.Controls;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class SplitPage : PageBase
{
    private readonly SplitJoinService _svc = new();
    private CancellationTokenSource? _cts;

    public SplitPage() => InitializeComponent();

    private string? SplitCandidate => Files.FirstOrDefault(f => !SplitJoinService.IsPartExtension(Path.GetExtension(f)));

    private string? JoinCandidate => Files.FirstOrDefault(f =>
        SplitJoinService.IsPartExtension(Path.GetExtension(f)) || f.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));

    protected override void OnSelectionChanged()
    {
        if (SplitCandidate is { } s)
        {
            long len = new FileInfo(Core.PathUtil.ToLongPath(s)).Length;
            long part = PartBytes() ?? 0;
            SplitInfo.Text = part > 0
                ? Loc.F("{0} — {1}, yaklaşık {2} parça.", Path.GetFileName(s), FormatSize(len), Math.Max(1, (len + part - 1) / part))
                : Loc.F("{0} — {1}", Path.GetFileName(s), FormatSize(len));
        }
        else SplitInfo.Text = Loc.T("Bölmek için bir dosya seçin.");

        if (JoinCandidate is { } j)
        {
            try
            {
                var (baseName, _, parts) = SplitJoinService.FindParts(j);
                JoinInfo.Text = Loc.F("{0}: {1} parça bulundu.", baseName, parts.Count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { JoinInfo.Text = ex.Message; }
        }
        else JoinInfo.Text = Loc.T("Birleştirmek için parçalardan birini (ad.001) seçin.");
    }

    private long? PartBytes()
    {
        if (PartSize is null || !double.TryParse(PartSize.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double v) || v <= 0) return null;
        long unit = PartUnit.SelectedIndex switch { 0 => 1024L, 2 => 1024L * 1024 * 1024, _ => 1024L * 1024 };
        return (long)(v * unit);
    }

    private void OnSizeChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) OnSelectionChanged();
    }

    private void OnPreset(object sender, SelectionChangedEventArgs e)
    {
        if (Presets.SelectedItem is ComboBoxItem { Tag: string mb })
        {
            PartSize.Text = mb;
            PartUnit.SelectedIndex = 1;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>İlerleme, işlemi başlatan düğmenin yanında gösterilir (panel boştayken gizli).</summary>
    private async Task RunAsync(Func<IProgress<double>, CancellationToken, string> work, string busy, bool join)
    {
        var panel = join ? JoinProgressPanel : SplitProgressPanel;
        var bar = join ? JoinProgress : SplitProgress;
        var text = join ? JoinProgressText : SplitProgressText;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SplitButton.IsEnabled = JoinButton.IsEnabled = false;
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
            string msg = await Task.Run(() => work(progress, ct), ct);
            Status(msg, StatusKind.Success);
        }
        catch (OperationCanceledException) { Status(Loc.T("İptal edildi."), StatusKind.Warning); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            Status(ex.Message, StatusKind.Error);
        }
        finally
        {
            SplitButton.IsEnabled = JoinButton.IsEnabled = true;
            panel.Visibility = Visibility.Collapsed;
            bar.Value = 0;
            _cts.Dispose();
            _cts = null;
            OnSelectionChanged();
        }
    }

    private async void OnSplit(object sender, RoutedEventArgs e)
    {
        if (SplitCandidate is not { } file) { Status(Loc.T("Bölmek için bir dosya seçin."), StatusKind.Warning); return; }
        if (PartBytes() is not { } part) { Status(Loc.T("Geçerli bir parça boyutu yazın."), StatusKind.Warning); return; }
        await RunAsync((p, ct) =>
        {
            var r = _svc.Split(file, part, null, p, ct);
            return Loc.F("{0} parça oluşturuldu: {1}", r.Parts.Count, Path.GetFileName(r.ChecksumFile));
        }, Loc.T("Bölünüyor…"), join: false);
    }

    private async void OnJoin(object sender, RoutedEventArgs e)
    {
        if (JoinCandidate is not { } part) { Status(Loc.T("Birleştirmek için parçalardan birini (ad.001) seçin."), StatusKind.Warning); return; }
        await RunAsync((p, ct) =>
        {
            var r = _svc.Join(part, null, p, ct);
            return r.Verified
                ? Loc.F("{0} parça birleştirildi ve SHA-256 doğrulandı: {1}", r.PartCount, Path.GetFileName(r.Output))
                : Loc.F("{0} parça birleştirildi (özet dosyası yok, doğrulanmadı): {1}", r.PartCount, Path.GetFileName(r.Output));
        }, Loc.T("Birleştiriliyor…"), join: true);
    }
}
