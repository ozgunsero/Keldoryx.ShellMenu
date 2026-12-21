using System.IO;
using System.Windows;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class AttributesPage : PageBase
{
    public sealed record Row(string Path, string Name, string Attributes, string Length);

    public AttributesPage() => InitializeComponent();

    protected override void OnSelectionChanged()
    {
        var states = new List<FileAttributes>();
        ItemList.ItemsSource = Paths.Select(p =>
        {
            string name = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p;
            try
            {
                var a = File.GetAttributes(PathUtil.ToLongPath(p));
                states.Add(a);
                return new Row(Display(p), name, Describe(a), LengthText(p));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new Row(Display(p), name, Loc.T("Okunamadı"), LengthText(p));
            }
        }).ToList();

        Hidden.IsChecked = Common(states, FileAttributes.Hidden);
        SystemAttr.IsChecked = Common(states, FileAttributes.System);
        ReadOnly.IsChecked = Common(states, FileAttributes.ReadOnly);
    }

    private static string LengthText(string p) =>
        p.Length >= 260 ? Loc.F("Yol: {0} karakter (uzun)", p.Length) : Loc.F("Yol: {0} karakter", p.Length);

    /// <summary>Tüm öğelerde aynıysa o değer, değilse null (karışık).</summary>
    private static bool? Common(List<FileAttributes> states, FileAttributes flag)
    {
        if (states.Count == 0) return null;
        bool first = states[0].HasFlag(flag);
        return states.All(s => s.HasFlag(flag) == first) ? first : null;
    }

    private static string Describe(FileAttributes a)
    {
        var parts = new List<string>();
        if (a.HasFlag(FileAttributes.Directory)) parts.Add("Klasör");
        if (a.HasFlag(FileAttributes.Hidden)) parts.Add("Gizli");
        if (a.HasFlag(FileAttributes.System)) parts.Add("Sistem");
        if (a.HasFlag(FileAttributes.ReadOnly)) parts.Add("Salt okunur");
        if (a.HasFlag(FileAttributes.Archive)) parts.Add("Arşiv");
        if (a.HasFlag(FileAttributes.ReparsePoint)) parts.Add("Bağlantı");
        if (a.HasFlag(FileAttributes.Compressed)) parts.Add("Sıkıştırılmış");
        if (a.HasFlag(FileAttributes.Encrypted)) parts.Add("Şifreli");
        return parts.Count == 0 ? Loc.T("Normal") : string.Join(", ", parts.Select(Loc.T));
    }

    private async void OnApply(object sender, RoutedEventArgs e) => await Apply(Hidden.IsChecked, SystemAttr.IsChecked, ReadOnly.IsChecked);

    private async void OnUnhide(object sender, RoutedEventArgs e) => await Apply(false, false, null);

    private async Task Apply(bool? hidden, bool? system, bool? readOnly)
    {
        if (!RequireSelection(Paths, "öğe")) return;
        var req = new OperationRequest { Operation = Ops.AttributesSet, Paths = Paths.ToList() };
        if (hidden is { } h) req.Args["hidden"] = h.ToString();
        if (system is { } s) req.Args["system"] = s.ToString();
        if (readOnly is { } r) req.Args["readOnly"] = r.ToString();
        req.Args["recursive"] = (Recursive.IsChecked == true).ToString();
        await RunAsync(req, "Öznitelikler uygulanıyor…");
        OnSelectionChanged();
    }
}
