using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class RenamePage : PageBase
{
    public sealed record Row(string Source, string OldName, string NewName, string State, string StateGlyph, Brush StateBrush, FontWeight Weight);

    private readonly BulkRenameService _svc = new();
    private IReadOnlyList<RenamePlanItem> _plan = [];
    private OperationRecord? _last;
    private bool _ready;

    public RenamePage()
    {
        InitializeComponent();
        _ready = true;
    }

    protected override void OnSelectionChanged() => Refresh();

    private void OnOptionsChanged(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>Belirteç çipi: belirteci Kalıp alanına imleç konumunda (seçili metnin yerine) ekler.</summary>
    private void OnInsertToken(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string token }) return;
        int caret = Pattern.SelectionStart;
        Pattern.SelectedText = token;
        Pattern.Focus();
        Pattern.CaretIndex = caret + token.Length;
    }

    private RenameOptions Options() => new()
    {
        Pattern = Pattern.Text,
        Find = Find.Text,
        Replace = Replace.Text,
        UseRegex = UseRegex.IsChecked == true,
        MatchCase = MatchCase.IsChecked == true,
        Case = (NameCase)Math.Max(0, CaseBox.SelectedIndex),
        Start = int.TryParse(Start.Text, out int s) ? s : 1,
        Step = int.TryParse(Step.Text, out int st) && st != 0 ? st : 1,
        LowercaseExtension = LowerExt.IsChecked == true,
    };

    private List<string> OrderedPaths()
    {
        var list = Paths.ToList();
        return SortBox.SelectedIndex switch
        {
            0 => list.OrderBy(p => Path.GetFileName(p.TrimEnd('\\')), StringComparer.CurrentCultureIgnoreCase).ToList(),
            2 => list.OrderBy(p => SafeWriteTime(p)).ToList(),
            _ => list,
        };
    }

    private static DateTime SafeWriteTime(string p)
    {
        try { return File.GetLastWriteTime(PathUtil.ToLongPath(p)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private void Refresh()
    {
        if (!_ready || Main is null) return;
        _plan = Paths.Count == 0 ? [] : _svc.Plan(OrderedPaths(), Options());
        var ok = (Brush)FindResource("KSuccessBrush");
        var bad = (Brush)FindResource("KDangerBrush");
        var neutral = (Brush)FindResource("TextFillColorSecondaryBrush");
        Preview.ItemsSource = _plan.Select(p => new Row(p.Source, p.OldName, p.NewName,
            p.Status switch
            {
                RenameStatus.Ok => Loc.T("Değişecek"),
                RenameStatus.Unchanged => Loc.T("Değişmiyor"),
                _ => Loc.T(p.Message ?? p.Status.ToString()),
            },
            p.Status switch { RenameStatus.Ok => "\uE73E", RenameStatus.Unchanged => "\uE738", _ => "\uE783" },
            p.Status switch { RenameStatus.Ok => ok, RenameStatus.Unchanged => neutral, _ => bad },
            p.Status == RenameStatus.Ok ? FontWeights.SemiBold : FontWeights.Normal)).ToList();

        int willRename = _plan.Count(p => p.WillRename);
        int problems = _plan.Count(p => p.Status is RenameStatus.Conflict or RenameStatus.Invalid);
        PlanSummary.Text = Paths.Count == 0
            ? Loc.T("Önce dosya ya da klasör seçin.")
            : Loc.F("{0} öğe yeniden adlandırılacak, {1} sorunlu, {2} değişmiyor.", willRename, problems, _plan.Count - willRename - problems);
        ApplyButton.IsEnabled = willRename > 0;
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var items = _plan.Where(p => p.WillRename).ToList();
        if (items.Count == 0) return;
        int problems = _plan.Count(p => p.Status is RenameStatus.Conflict or RenameStatus.Invalid);
        if (problems > 0 && !Confirm(Loc.F("{0} öğe sorunlu olduğu için atlanacak. Geri kalan {1} öğe yeniden adlandırılsın mı?", problems, items.Count),
                Loc.T("Toplu yeniden adlandırma"))) return;

        var req = new OperationRequest
        {
            Operation = Ops.RenameBatch,
            Paths = items.Select(i => i.Source).ToList(),
            Args = { ["names"] = string.Join('\n', items.Select(i => i.NewName)) },
        };
        var result = await RunAsync(req, Loc.T("Yeniden adlandırılıyor…"));
        _last = result.Records.FirstOrDefault(r => r.Undo is not null);
        UndoButton.IsEnabled = _last is not null;
        if (_last?.Undo is { } undo)
        {
            // Seçimi yeni adlarla güncelle.
            var map = undo.Items.ToDictionary(i => i.Values["original"], i => i.Path, StringComparer.OrdinalIgnoreCase);
            Main.SetSelection(Paths.Select(p => map.TryGetValue(p.TrimEnd('\\'), out var n) ? n : p).ToList());
        }
        Refresh();
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (_last?.Undo is not { } undo) return;
        var req = new OperationRequest
        {
            Operation = Ops.Undo,
            Args = { ["record"] = JsonSerializer.Serialize(_last, CoreJsonContext.Default.OperationRecord) },
        };
        var result = await RunAsync(req, Loc.T("Geri alınıyor…"));
        if (result.Success)
        {
            var map = undo.Items.ToDictionary(i => i.Path, i => i.Values["original"], StringComparer.OrdinalIgnoreCase);
            Main.SetSelection(Paths.Select(p => map.TryGetValue(p.TrimEnd('\\'), out var o) ? o : p).ToList());
            _last = null;
            UndoButton.IsEnabled = false;
        }
        Refresh();
    }
}
