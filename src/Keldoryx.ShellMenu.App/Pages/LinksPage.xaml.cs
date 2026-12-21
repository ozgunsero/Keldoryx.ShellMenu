using System.IO;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class LinksPage : PageBase
{
    /// <summary>State null ise satırda durum gösterilmez; kırık bağlantıda simge + metin.</summary>
    public sealed record InfoRow(string Path, string Name, string Kind, string Target, string? State = null, string Glyph = "", Brush? StateBrush = null);

    private readonly LinkService _svc = new();

    public LinksPage()
    {
        InitializeComponent();
        UpdateKindHint();
    }

    protected override void OnSelectionChanged()
    {
        var warn = TryFindResource("KWarningBrush") as Brush;
        InfoList.ItemsSource = Paths.Select(p =>
        {
            string name = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p;
            try
            {
                var i = _svc.Inspect(p);
                string target = i.Kind == LinkKind.HardLink
                    ? string.Join(Environment.NewLine, _svc.GetHardLinkPaths(p).Where(x => !x.Equals(p, StringComparison.OrdinalIgnoreCase)))
                    : i.Target ?? "";
                return i.IsBroken
                    ? new InfoRow(p, name, Loc.T(i.KindDisplay), target, Loc.T("Kırık: hedef bulunamadı"), "\uE7BA", warn)
                    : new InfoRow(p, name, Loc.T(i.KindDisplay), target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new InfoRow(p, name, "—", ex.Message, Loc.T("Okunamadı"), "\uE783", warn);
            }
        }).ToList();
        SuggestLinkPath();
    }

    private void OnKindChanged(object sender, RoutedEventArgs e)
    {
        UpdateKindHint();
        if (IsLoaded) SuggestLinkPath();
    }

    private void UpdateKindHint()
    {
        if (KindHint is null) return;
        KindHint.Text = Loc.T(KindJunction.IsChecked == true ? "Yalnızca yerel klasörler; yetki gerektirmez."
            : KindHard.IsChecked == true ? "Yalnızca aynı birimdeki dosyalar; veri iki ad arasında paylaşılır."
            : "Dosya veya klasör, ağ yolu olabilir. Geliştirici Modu kapalıysa yönetici yetkisi gerekir.");
        if (Relative is not null) Relative.IsEnabled = KindSym.IsChecked == true;
    }

    private void SuggestLinkPath()
    {
        if (Paths.Count == 0) { LinkPath.Text = ""; return; }
        string target = Paths[0];
        string? parent = Path.GetDirectoryName(target);
        string name = Path.GetFileName(target.TrimEnd('\\'));
        if (parent is null || name.Length == 0) { LinkPath.Text = ""; return; }
        string ext = Directory.Exists(target) ? "" : Path.GetExtension(name);
        string stem = Directory.Exists(target) ? name : Path.GetFileNameWithoutExtension(name);
        LinkPath.Text = Path.Combine(parent, $"{stem} - {Loc.T("Bağlantı")}{ext}");
    }

    private void OnBrowseLink(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Bağlantının oluşturulacağı klasör") };
        if (dlg.ShowDialog(Main) != true) return;
        string name = Path.GetFileName(LinkPath.Text) is { Length: > 0 } n ? n : "Bağlantı";
        LinkPath.Text = Path.Combine(dlg.FolderName, name);
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, "bağlantı hedefini")) return;
        if (string.IsNullOrWhiteSpace(LinkPath.Text)) { Status("Bağlantı yolunu girin.", StatusKind.Warning); return; }
        string op = KindJunction.IsChecked == true ? Ops.LinkJunction : KindHard.IsChecked == true ? Ops.LinkHard : Ops.LinkSymbolic;
        var result = await RunAsync(new OperationRequest
        {
            Operation = op,
            Args =
            {
                ["link"] = PathUtil.Normalize(LinkPath.Text),
                ["target"] = Paths[0],
                ["relative"] = (Relative.IsChecked == true && op == Ops.LinkSymbolic).ToString(),
            },
        }, "Bağlantı oluşturuluyor…");
        if (result.Success) SuggestLinkPath();
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, "taranacak klasör")) return;
        var folders = Folders.ToList();
        bool recursive = ScanRecursive.IsChecked == true;
        Status("Kırık bağlantılar aranıyor…", StatusKind.Busy);
        var found = await Task.Run(() => folders.SelectMany(f => _svc.FindBrokenLinks(f, recursive)).ToList());
        BrokenList.ItemsSource = found;
        BrokenList.SelectAll();
        Status(found.Count == 0 ? "Kırık bağlantı bulunamadı." : $"{found.Count} kırık bağlantı bulundu.",
            found.Count == 0 ? StatusKind.Success : StatusKind.Warning);
    }

    private async void OnRemoveBroken(object sender, RoutedEventArgs e)
    {
        var selected = BrokenList.SelectedItems.Cast<LinkInfo>().Select(l => l.Path).ToList();
        if (selected.Count == 0) { Status("Kaldırılacak bağlantıları işaretleyin.", StatusKind.Warning); return; }
        if (!Confirm($"{selected.Count} kırık bağlantı kaldırılacak (hedefleri zaten yok). Devam edilsin mi?", "Kırık bağlantıları kaldır")) return;
        var r = await RunAsync(new OperationRequest { Operation = Ops.LinkRemove, Paths = selected }, "Bağlantılar kaldırılıyor…");
        if (r.Success) OnScan(sender, e);
    }
}
