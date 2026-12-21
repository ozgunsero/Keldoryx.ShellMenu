using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class PathCopyPage : PageBase
{
    public sealed record FormatRow(PathFormat Format, string Title, string Preview);

    private static readonly (PathFormat Format, string Title)[] All =
    [
        (PathFormat.Windows, "Windows yolu"),
        (PathFormat.Quoted, "Tırnaklı"),
        (PathFormat.ForwardSlash, "İleri eğik çizgi"),
        (PathFormat.QuotedForwardSlash, "Tırnaklı, ileri eğik çizgi"),
        (PathFormat.LongPath, "Uzun yol (\\\\?\\)"),
        (PathFormat.Escaped, "Kaçışlı (C# / JSON)"),
        (PathFormat.Wsl, "WSL yolu"),
        (PathFormat.FileUri, "file:// URI"),
        (PathFormat.FileName, "Yalnızca ad"),
    ];

    public PathCopyPage() => InitializeComponent();

    protected override void OnSelectionChanged()
    {
        string sample = Paths.Count > 0 ? Paths[0] : @"C:\Örnek Klasör\dosya.txt";
        Formats.ItemsSource = All
            .OrderByDescending(f => f.Format == AppHost.Settings.LastPathFormat)
            .Select(f => new FormatRow(f.Format, Loc.T(f.Title), SafeFormat(sample, f.Format))).ToList();
    }

    private static string SafeFormat(string p, PathFormat f)
    {
        try { return PathUtil.Format(p, f); }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException) { return Loc.T("(bu yol için uygun değil)"); }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, "dosya veya klasör")) return;
        var format = (PathFormat)((FrameworkElement)sender).Tag;
        string sep = Separator.SelectedIndex switch { 1 => " ", 2 => ";", 3 => ",", _ => Environment.NewLine };
        string text = string.Join(sep, Paths.Select(p => SafeFormat(p, format)));
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Status("Pano başka bir uygulama tarafından kullanılıyor; tekrar deneyin.", StatusKind.Warning);
            return;
        }
        AppHost.Settings.LastPathFormat = format;
        AppHost.SaveSettings();
        Status($"{Paths.Count} yol panoya kopyalandı.", StatusKind.Success);
    }
}
