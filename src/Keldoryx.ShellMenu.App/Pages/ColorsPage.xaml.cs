using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class ColorsPage : PageBase
{
    public sealed record Swatch(string Key, string Title, ImageSource Preview);

    public ColorsPage()
    {
        InitializeComponent();
        Swatches.ItemsSource = FolderIconFactory.Colors
            .Select(c => new Swatch(c.Key, Loc.T(c.Title), FolderIconFactory.Preview(c.Color, 48))).ToList();
    }

    protected override void OnSelectionChanged()
    {
        try { Comment.Text = Folders.Count > 0 ? FolderIconService.GetInfoTip(Folders[0]) ?? "" : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Comment.Text = ""; }
    }

    private async void OnColor(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, Loc.T("klasör"))) return;
        if (sender is not Button { Tag: string key } || FolderIconFactory.Colors.FirstOrDefault(c => c.Key == key) is not { } color) return;
        string ico;
        try { ico = FolderIconFactory.Ensure(color, AppHost.Paths.FolderColorDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status(ex.Message, StatusKind.Error); return; }
        var req = new OperationRequest { Operation = Ops.IconSet, Paths = Folders.ToList() };
        req.Args["iconFile"] = ico;
        req.Args["iconIndex"] = "0";
        await RunAsync(req, Loc.T("Klasör rengi uygulanıyor…"));
    }

    private async void OnClearColor(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, Loc.T("klasör"))) return;
        await RunAsync(new OperationRequest { Operation = Ops.IconClear, Paths = Folders.ToList() }, Loc.T("Klasör simgesi kaldırılıyor…"));
    }

    private Task SetComment(string text)
    {
        var req = new OperationRequest { Operation = Ops.FolderComment, Paths = Folders.ToList() };
        req.Args["comment"] = text;
        return RunAsync(req, Loc.T("Açıklama yazılıyor…"));
    }

    private async void OnSaveComment(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, Loc.T("klasör"))) return;
        if (Comment.Text.Trim().Length == 0) { Status(Loc.T("Açıklama yazın ya da \"Açıklamayı kaldır\"ı kullanın."), StatusKind.Warning); return; }
        await SetComment(Comment.Text);
    }

    private async void OnClearComment(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Folders, Loc.T("klasör"))) return;
        await SetComment("");
        Comment.Text = "";
    }
}
