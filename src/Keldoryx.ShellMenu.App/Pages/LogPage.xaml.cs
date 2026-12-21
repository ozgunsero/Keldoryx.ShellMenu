using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class LogPage : PageBase
{
    public sealed record Row(OperationRecord Record, string Time, string Operation, string Result, Brush ResultBrush, string ResultGlyph,
                             string ElevatedGlyph, string? ElevatedTip, string Summary, string Detail);

    public LogPage()
    {
        InitializeComponent();
        AppHost.LogChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public override void OnShown() => Refresh();

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (Main is null) return;
        var ok = (Brush)FindResource("KSuccessBrush");
        var bad = (Brush)FindResource("KDangerBrush");
        var muted = (Brush)FindResource("KWarningBrush");
        IEnumerable<OperationRecord> records;
        try { records = AppHost.Log.ReadAll(); }
        catch (IOException ex) { Status($"Günlük okunamadı: {ex.Message}", StatusKind.Error); return; }
        if (OnlyUndoable.IsChecked == true) records = records.Where(r => r.CanUndo);

        Records.ItemsSource = records.Take(1000).Select(r =>
        {
            string result = Loc.T(r.IsUndone ? "Geri alındı" : r.Success ? (r.CanUndo ? "Başarılı ↺" : "Başarılı") : "Hata");
            Brush brush = r.IsUndone ? muted : r.Success ? ok : bad;
            // Durum simgesi: renk tek başına anlam taşımasın (onay / geri al / hata).
            string glyph = r.IsUndone ? "\uE7A7" : r.Success ? "\uE73E" : "\uEA39";
            string op = Loc.T(Ops.Display(r.Operation));
            string elevatedGlyph = r.Elevated ? "\uEA18" : "";
            string? elevatedTip = r.Elevated ? Loc.T("Yönetici yetkisiyle çalıştı") : null;
            string targets = string.Join(", ", r.Targets.Take(3).Select(t => Path.GetFileName(t.TrimEnd('\\')) is { Length: > 0 } n ? n : t));
            string summary = string.IsNullOrEmpty(targets) ? r.Message ?? "" : $"{targets} — {r.Message}";
            string detail = $"{r.Time:G}\n{string.Join("\n", r.Targets)}\n{r.Message}";
            return new Row(r, r.Time.ToString("dd.MM HH:mm:ss"), op, result, brush, glyph, elevatedGlyph, elevatedTip, summary, detail);
        }).ToList();
        UndoButton.IsEnabled = false;
    }

    private void OnSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => UndoButton.IsEnabled = Records.SelectedItem is Row { Record.CanUndo: true };

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (Records.SelectedItem is not Row { Record: { CanUndo: true } rec }) return;
        if (!Confirm($"'{Ops.Display(rec.Operation)}' işlemi geri alınacak ({rec.Time:g}). Devam edilsin mi?", "Geri al")) return;
        await RunAsync(new OperationRequest
        {
            Operation = Ops.Undo,
            Paths = rec.Targets,
            Args = { ["record"] = JsonSerializer.Serialize(rec, CoreJsonContext.Default.OperationRecord) },
        }, "Geri alınıyor…");
        Refresh();
        Main.LoadSelection(new SelectionPayload { Paths = Main.Selection.ToList() });
    }

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(AppHost.Log.FilePath)) { Status("Henüz günlük kaydı yok."); return; }
        using var _ = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppHost.Log.FilePath}\"") { UseShellExecute = true });
    }

    private void OnOpenBackups(object sender, RoutedEventArgs e)
    {
        string dir = AppHost.Paths.EnsureDir(Path.Combine(AppHost.Paths.Root, "backups"));
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }
}
