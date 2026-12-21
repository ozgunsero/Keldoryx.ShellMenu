using System.IO;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class ConvertPage : PageBase
{
    public sealed record TextRow(string Path, string Name, string Encoding, string LineEnding);

    /// <summary>Klasörler taranırken metin sayılan uzantılar (doğrudan seçilen dosyalarda içerik denetlenir).</summary>
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".csv", ".tsv", ".log", ".md", ".json", ".xml", ".ini", ".cfg", ".conf", ".config", ".yaml", ".yml",
        ".html", ".htm", ".css", ".js", ".ts", ".cs", ".vb", ".java", ".py", ".sql", ".ps1", ".psm1", ".bat", ".cmd",
        ".sh", ".srt", ".sub", ".c", ".cpp", ".h", ".hpp", ".php", ".rb", ".go", ".rs", ".xaml", ".csproj", ".props",
    };

    public ConvertPage() => InitializeComponent();

    private List<string> Images => Files.Where(ImageConverter.IsImage).ToList();

    private List<string> TextFiles()
    {
        var list = Files.Where(f => !ImageConverter.IsImage(f)).ToList();
        if (Recursive.IsChecked == true)
            foreach (var dir in Folders)
            {
                try
                {
                    list.AddRange(Directory.EnumerateFiles(PathUtil.ToLongPath(dir), "*", SearchOption.AllDirectories)
                        .Where(f => TextExtensions.Contains(Path.GetExtension(f)))
                        .Select(PathUtil.StripLongPrefix).Take(5000));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    protected override void OnSelectionChanged()
    {
        ImageInfo.Text = Images.Count == 0
            ? Loc.T("Dönüştürülecek resim seçilmedi (PNG, JPEG, BMP, GIF, TIFF, ICO, WebP, HEIC…).")
            : Loc.F("{0} resim seçili.", Images.Count);
        TextList.ItemsSource = TextFiles().Take(300).Select(f =>
        {
            try
            {
                var fi = new FileInfo(PathUtil.ToLongPath(f));
                if (fi.Length > TextConvertService.MaxSize) return new TextRow(f, Path.GetFileName(f), Loc.T("Çok büyük"), "");
                byte[] head = new byte[Math.Min(fi.Length, 1 << 20)];
                using (var fs = new FileStream(PathUtil.ToLongPath(f), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    fs.ReadExactly(head);
                if (TextConvertService.LooksBinary(head)) return new TextRow(f, Path.GetFileName(f), Loc.T("İkili (atlanır)"), "");
                var d = TextConvertService.Detect(head);
                return new TextRow(f, Path.GetFileName(f), d.Name, Loc.T(d.LineEnding));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new TextRow(f, Path.GetFileName(f), Loc.T("Okunamadı"), "");
            }
        }).ToList();
    }

    private void OnRecursive(object sender, RoutedEventArgs e) => OnSelectionChanged();

    private void OnFormatChanged(object sender, RoutedEventArgs e)
    {
        if (Quality is null) return;
        bool jpeg = ImageFormat.SelectedIndex == 1;
        Quality.IsEnabled = QualityLabel.IsEnabled = jpeg;
    }

    private static int ReadInt(string text) => int.TryParse(text.Trim(), out int v) && v > 0 ? v : 0;

    private async void OnConvertImages(object sender, RoutedEventArgs e)
    {
        var images = Images;
        if (images.Count == 0) { Status(Loc.T("Dönüştürülecek resim seçilmedi (PNG, JPEG, BMP, GIF, TIFF, ICO, WebP, HEIC…)."), StatusKind.Warning); return; }
        var format = (ImageFormatChoice)ImageFormat.SelectedIndex;
        int quality = (int)Quality.Value, w = ReadInt(ResizeWidth.Text), h = ReadInt(ResizeHeight.Text);
        ImageButton.IsEnabled = TextButton.IsEnabled = false;
        Status(Loc.T("Resimler dönüştürülüyor…"), StatusKind.Busy);
        var errors = new List<string>();
        int done = 0;
        Progress.Value = 0;
        ProgressText.Text = $"0/{images.Count}";
        Progress.Visibility = ProgressText.Visibility = Visibility.Visible;
        try
        {
            for (int i = 0; i < images.Count; i++)
            {
                string src = images[i];
                try
                {
                    await ImageConverter.RunStaAsync(() => ImageConverter.Convert(src, format, quality, w, h));
                    done++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                               or FileFormatException or InvalidOperationException or ArgumentException)
                {
                    errors.Add($"{Path.GetFileName(src)}: {ex.Message}");
                }
                Progress.Value = (i + 1.0) / images.Count;
                ProgressText.Text = $"{i + 1}/{images.Count}";
            }
        }
        finally
        {
            ImageButton.IsEnabled = TextButton.IsEnabled = true;
            Progress.Value = 0;
            Progress.Visibility = ProgressText.Visibility = Visibility.Collapsed;
        }
        if (errors.Count == 0) Status(Loc.F("{0} resim dönüştürüldü.", done), StatusKind.Success);
        else
        {
            Status(Loc.F("{0} resim dönüştürüldü. {1} hata.", done, errors.Count), StatusKind.Error);
            MessageBox.Show(Main, string.Join(Environment.NewLine, errors.Take(12)), Loc.T("İşlem tamamlanamadı"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnConvertText(object sender, RoutedEventArgs e)
    {
        var files = TextFiles();
        if (!RequireSelection(files, Loc.T("metin dosyası"))) return;
        var enc = (TextEncodingChoice)TextEncoding.SelectedIndex;
        var le = (LineEndingChoice)LineEnding.SelectedIndex;
        if (enc == TextEncodingChoice.Keep && le == LineEndingChoice.Keep)
        {
            Status(Loc.T("Değiştirilecek kodlamayı ya da satır sonunu seçin."), StatusKind.Warning);
            return;
        }
        var req = new OperationRequest { Operation = Ops.TextConvert, Paths = files };
        req.Args["encoding"] = enc.ToString();
        req.Args["lineEnding"] = le.ToString();
        await RunAsync(req, Loc.T("Metin dosyaları dönüştürülüyor…"));
        OnSelectionChanged();
    }
}
