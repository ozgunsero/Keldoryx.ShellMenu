using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class ClipboardPage : PageBase
{
    private const int PreviewChars = 200_000;
    private string? _copiedFor;

    public ClipboardPage() => InitializeComponent();

    public override void OnShown() => AutoCopy();

    protected override void OnSelectionChanged()
    {
        if (Main.IsCurrentPage(this)) AutoCopy();
    }

    private void AutoCopy()
    {
        string key = string.Join("|", Paths);
        if (Paths.Count == 0 || key == _copiedFor) return;
        Copy();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Files, Loc.T("dosya"))) return;
        Copy();
    }

    private void Copy()
    {
        _copiedFor = string.Join("|", Paths);
        var files = Files;
        var kinds = files.Select(f => (File: f, Kind: ContentReader.Classify(f))).ToList();
        var image = kinds.FirstOrDefault(k => k.Kind == ContentKind.Image).File;
        var texts = kinds.Where(k => k.Kind == ContentKind.Text).Select(k => k.File).ToList();
        int skipped = kinds.Count(k => k.Kind == ContentKind.Unsupported);

        try
        {
            if (texts.Count == 0 && image is not null)
            {
                CopyImage(image);
                return;
            }
            if (texts.Count == 0)
            {
                ShowText("");
                Info.Text = Loc.T("Seçimde panoya kopyalanabilecek metin ya da resim dosyası yok.");
                Status(Info.Text, StatusKind.Warning);
                return;
            }

            var sb = new StringBuilder();
            bool headers = texts.Count > 1 && AddHeaders.IsChecked == true;
            foreach (string f in texts)
            {
                if (sb.Length > 0) sb.Append(Environment.NewLine).Append(Environment.NewLine);
                if (headers) sb.Append("===== ").Append(Path.GetFileName(f)).Append(" =====").Append(Environment.NewLine);
                sb.Append(ContentReader.ReadText(f));
            }
            string text = sb.ToString();
            SetClipboard(() => Clipboard.SetText(text));
            ShowText(text.Length > PreviewChars ? text[..PreviewChars] + Environment.NewLine + "…" : text);
            Info.Text = texts.Count == 1
                ? Loc.F("{0} panoya kopyalandı ({1} karakter, {2} satır).", Path.GetFileName(texts[0]), text.Length.ToString("N0"), CountLines(text).ToString("N0"))
                : Loc.F("{0} metin dosyası panoya kopyalandı ({1} karakter).", texts.Count, text.Length.ToString("N0"));
            if (skipped > 0) Info.Text += " " + Loc.F("{0} dosya metin olmadığı için atlandı.", skipped);
            Status(Info.Text, StatusKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or NotSupportedException or ExternalException)
        {
            Info.Text = ex.Message;
            Status(Loc.F("Panoya kopyalanamadı: {0}", ex.Message), StatusKind.Error);
        }
    }

    private void CopyImage(string file)
    {
        string lp = PathUtil.ToLongPath(file);
        if (new FileInfo(lp).Length > ContentReader.MaxImageBytes) throw new IOException(Loc.T("Resim panoya kopyalamak için çok büyük."));
        byte[] bytes = File.ReadAllBytes(lp);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(bytes);
        bmp.EndInit();
        bmp.Freeze();

        var data = new DataObject();
        data.SetImage(bmp);
        // Saydamlığı koruyan PNG biçimi de eklensin (Office, tarayıcılar, Paint.NET bunu tercih eder).
        var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        encoder.Save(png);
        data.SetData("PNG", png);
        SetClipboard(() => Clipboard.SetDataObject(data, copy: true));

        TextPreview.Visibility = Visibility.Collapsed;
        ImagePreview.Visibility = Visibility.Visible;
        ImagePreview.Source = bmp;
        Info.Text = Loc.F("{0} resmi panoya kopyalandı ({1}×{2}).", Path.GetFileName(file), bmp.PixelWidth, bmp.PixelHeight);
        Status(Info.Text, StatusKind.Success);
    }

    private void ShowText(string text)
    {
        ImagePreview.Visibility = Visibility.Collapsed;
        ImagePreview.Source = null;
        TextPreview.Visibility = Visibility.Visible;
        TextPreview.Text = text;
    }

    private static int CountLines(string s) => s.Length == 0 ? 0 : s.Count(c => c == '\n') + 1;

    /// <summary>Pano başka bir program tarafından kısa süre açık tutulabilir: birkaç kez dene.</summary>
    private static void SetClipboard(Action set)
    {
        for (int i = 0; ; i++)
        {
            try { set(); return; }
            catch (COMException) when (i < 5) { Thread.Sleep(60); }
        }
    }
}
