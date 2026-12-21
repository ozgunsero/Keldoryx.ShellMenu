using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class HashPage : PageBase
{
    public sealed class HashRow : INotifyPropertyChanged
    {
        private string _hash = "";
        private string _state = "Bekliyor";
        private Brush? _brush;

        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        /// <summary>Kontrol dosyasından gelen beklenen değer (varsa).</summary>
        public string? Expected { get; init; }
        public string Hash { get => _hash; set => Set(ref _hash, value); }
        public string State { get => _state; set => Set(ref _state, value); }
        public Brush? StateBrush { get => _brush; set => Set(ref _brush, value); }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    private readonly HashService _svc = new();
    private CancellationTokenSource? _cts;
    private List<HashRow> _rows = [];

    public HashPage()
    {
        InitializeComponent();
        (AppHost.Settings.DefaultHash == HashAlgorithmKind.Blake3 ? AlgBlake : AlgSha).IsChecked = true;
    }

    private HashAlgorithmKind Algorithm => AlgBlake.IsChecked == true ? HashAlgorithmKind.Blake3 : HashAlgorithmKind.Sha256;

    protected override void OnSelectionChanged()
    {
        _rows = BuildRows();
        Results.ItemsSource = _rows;
        Progress.Value = 0;
        VerifyText.Text = "";
    }

    private List<HashRow> BuildRows()
    {
        var rows = new List<HashRow>();
        foreach (string p in Paths)
        {
            string lp = PathUtil.ToLongPath(p);
            if (Directory.Exists(lp))
            {
                foreach (var f in Directory.EnumerateFiles(lp).Take(500))
                    rows.Add(new HashRow { Path = PathUtil.StripLongPrefix(f), Name = Path.GetFileName(f) });
            }
            else if (IsChecksumFile(p))
            {
                // Kontrol dosyası: listelenen dosyaları beklenen değerleriyle ekle.
                string dir = Path.GetDirectoryName(p)!;
                foreach (var line in HashService.ParseChecksumFile(File.ReadAllText(lp)))
                    rows.Add(new HashRow { Path = Path.Combine(dir, line.FileName), Name = line.FileName, Expected = line.Hash });
            }
            else if (File.Exists(lp))
            {
                rows.Add(new HashRow { Path = p, Name = Path.GetFileName(p) });
            }
        }
        return rows;
    }

    private static bool IsChecksumFile(string p)
    {
        string ext = Path.GetExtension(p).ToLowerInvariant();
        return ext is ".sha256" or ".b3" || Path.GetFileName(p).Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase);
    }

    private async void OnCompute(object sender, RoutedEventArgs e) => await ComputeAllAsync();

    private async Task<bool> ComputeAllAsync()
    {
        if (_rows.Count == 0) { Status("Hash için dosya seçin.", StatusKind.Warning); return false; }
        _cts = new CancellationTokenSource();
        CancelButton.IsEnabled = true;
        var alg = Algorithm;
        AppHost.Settings.DefaultHash = alg;
        AppHost.SaveSettings();
        var ok = (Brush)FindResource("KSuccessBrush");
        var bad = (Brush)FindResource("KDangerBrush");
        int done = 0, mismatches = 0;
        try
        {
            foreach (var row in _rows)
            {
                row.State = Loc.T("Hesaplanıyor…");
                row.StateBrush = null;
                int index = done;
                var progress = new Progress<double>(v => Progress.Value = (index + v) / _rows.Count);
                try
                {
                    row.Hash = await _svc.ComputeAsync(row.Path, alg, progress, _cts.Token);
                    if (row.Expected is null) { row.State = HashService.DisplayName(alg); }
                    else if (row.Expected == row.Hash) { row.State = Loc.T("Eşleşti"); row.StateBrush = ok; }
                    else { row.State = Loc.T("EŞLEŞMEDİ"); row.StateBrush = bad; mismatches++; }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    row.State = Loc.T("Okunamadı");
                    row.StateBrush = bad;
                    row.Hash = ex.Message;
                }
                done++;
            }
            Progress.Value = 1;
            bool hasExpected = _rows.Any(r => r.Expected is not null);
            Status(hasExpected
                ? (mismatches == 0 ? $"Tüm dosyalar doğrulandı ({_rows.Count})." : $"{mismatches} dosya eşleşmedi!")
                : $"{done} dosyanın {HashService.DisplayName(alg)} değeri hesaplandı.",
                mismatches > 0 ? StatusKind.Error : StatusKind.Success);
            return true;
        }
        catch (OperationCanceledException)
        {
            Status("Hash hesaplama iptal edildi.", StatusKind.Warning);
            return false;
        }
        finally
        {
            CancelButton.IsEnabled = false;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnCopy(object sender, RoutedEventArgs e)
        => CopyText(string.Join(Environment.NewLine, _rows.Where(r => r.Hash.Length == 64).Select(r => r.Hash)));

    private void OnCopyChecksum(object sender, RoutedEventArgs e)
        => CopyText(string.Join(Environment.NewLine, _rows.Where(r => r.Hash.Length == 64).Select(r => HashService.FormatChecksumLine(r.Hash, r.Name))));

    private void CopyText(string text)
    {
        if (text.Length == 0) { Status("Önce hash hesaplayın.", StatusKind.Warning); return; }
        Clipboard.SetText(text);
        Status("Panoya kopyalandı.", StatusKind.Success);
    }

    private async void OnSidecar(object sender, RoutedEventArgs e)
    {
        var files = _rows.Where(r => r.Expected is null).ToList();
        if (files.Count == 0) { Status("Yan dosya için dosya seçin.", StatusKind.Warning); return; }
        int written = 0;
        foreach (var r in files)
        {
            try { await _svc.WriteSidecarAsync(r.Path, Algorithm); written++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { r.State = Loc.T("Yazılamadı"); }
        }
        Status($"{written} yan dosya yazıldı ({HashService.Extension(Algorithm)}).", StatusKind.Success);
    }

    private async void OnVerify(object sender, RoutedEventArgs e)
    {
        var target = (Results.SelectedItem as HashRow) ?? _rows.FirstOrDefault(r => r.Expected is null);
        if (target is null) { Status("Doğrulanacak dosyayı seçin.", StatusKind.Warning); return; }
        if (string.IsNullOrWhiteSpace(Expected.Text)) { Status("Beklenen hash değerini yapıştırın.", StatusKind.Warning); return; }
        Status("Doğrulanıyor…", StatusKind.Busy);
        try
        {
            var r = await _svc.VerifyAsync(target.Path, Expected.Text, Algorithm);
            if (r.Match)
            {
                VerifyText.Foreground = (Brush)FindResource("KSuccessBrush");
                VerifyText.Text = Loc.T(r.MatchedAlgorithm == Algorithm
                    ? $"✓ {target.Name}: {HashService.DisplayName(Algorithm)} eşleşti."
                    : $"✓ {target.Name}: değer {HashService.DisplayName(r.MatchedAlgorithm!.Value)} ile eşleşti (seçili algoritma değil).");
                Status("Doğrulama başarılı.", StatusKind.Success);
            }
            else
            {
                VerifyText.Foreground = (Brush)FindResource("KDangerBrush");
                VerifyText.Text = Loc.T($"✗ {target.Name}: eşleşmedi. Hesaplanan {HashService.DisplayName(Algorithm)}: {r.ComputedSelected}");
                Status("Hash eşleşmedi.", StatusKind.Error);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status($"Dosya okunamadı: {ex.Message}", StatusKind.Error);
        }
    }
}
