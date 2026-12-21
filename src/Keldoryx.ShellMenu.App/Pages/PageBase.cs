using System.IO;
using System.Windows;
using System.Windows.Controls;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Pages;

/// <summary>Tüm özellik sayfalarının ortak tabanı: seçim erişimi, durum çubuğu ve işlem yürütme.</summary>
public abstract class PageBase : UserControl
{
    protected MainWindow Main { get; private set; } = null!;

    protected IReadOnlyList<string> Paths => Main.Selection;

    protected IReadOnlyList<string> Folders =>
        Paths.Where(p => Directory.Exists(PathUtil.ToLongPath(p))).ToList();

    protected IReadOnlyList<string> Files =>
        Paths.Where(p => File.Exists(PathUtil.ToLongPath(p))).ToList();

    internal void Attach(MainWindow main)
    {
        Main = main;
        OnSelectionChanged();
    }

    internal void NotifySelectionChanged()
    {
        if (Main is not null) OnSelectionChanged();
    }

    public virtual void OnShown() { }

    protected virtual void OnSelectionChanged() { }

    protected void Status(string text, StatusKind kind = StatusKind.Info) => Main.SetStatus(text, kind);

    protected async Task<OperationResult> RunAsync(OperationRequest request, string busyText, bool forceElevated = false,
        Action<OperationRequest>? adjustForElevation = null)
    {
        Status(busyText, StatusKind.Busy);
        IsEnabled = false;
        try
        {
            var result = await OperationExecutor.RunAsync(request, Main, forceElevated, adjustForElevation);
            Report(result);
            return result;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    protected void Report(OperationResult r)
    {
        if (r.Cancelled) { Status(r.Message, StatusKind.Warning); return; }
        Status(r.Message, r.Success ? StatusKind.Success : StatusKind.Error);
        if (!r.Success && r.Errors.Count > 0)
        {
            string details = string.Join(Environment.NewLine, r.Errors.Take(12));
            if (r.Errors.Count > 12) details += Environment.NewLine + Loc.F("… ve {0} hata daha (Günlük sayfasına bakın).", r.Errors.Count - 12);
            MessageBox.Show(Main, $"{Loc.T(r.Message)}{Environment.NewLine}{Environment.NewLine}{details}", Loc.T("İşlem tamamlanamadı"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected bool Confirm(string message, string title, MessageBoxImage image = MessageBoxImage.Question)
        => MessageBox.Show(Main, Loc.T(message), Loc.T(title), MessageBoxButton.YesNo, image, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected bool RequireSelection(IReadOnlyCollection<string> items, string what)
    {
        if (items.Count > 0) return true;
        Status(Loc.F("Önce {0} seçin (Explorer'da sağ tık ya da üstteki ekle düğmeleri).", Loc.T(what)), StatusKind.Warning);
        return false;
    }

    protected static string Display(string path) => PathUtil.StripLongPrefix(path);

    protected static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v:0.#} {units[u]}";
    }
}
