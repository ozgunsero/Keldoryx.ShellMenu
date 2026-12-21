using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class DatesPage : PageBase
{
    public sealed record Row(string Path, string Name, string Created, string Modified, string Accessed);

    private readonly FileDateService _svc = new();

    public DatesPage()
    {
        InitializeComponent();
        CreatedDate.SelectedDate = ModifiedDate.SelectedDate = AccessedDate.SelectedDate = DateTime.Today;
    }

    protected override void OnSelectionChanged()
    {
        ItemList.ItemsSource = Paths.Select(p =>
        {
            string name = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p;
            try
            {
                var d = _svc.Get(p);
                return new Row(p, name, d.Created.ToString("g"), d.Modified.ToString("g"), d.Accessed.ToString("g"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new Row(p, name, Loc.T("Okunamadı"), "", "");
            }
        }).ToList();
    }

    private void OnNow(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        foreach (var (date, time) in Fields()) Fill(date, time, now);
    }

    private void OnFromFirst(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        try
        {
            var d = _svc.Get(Paths[0]);
            Fill(CreatedDate, CreatedTime, d.Created);
            Fill(ModifiedDate, ModifiedTime, d.Modified);
            Fill(AccessedDate, AccessedTime, d.Accessed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status(ex.Message, StatusKind.Error);
        }
    }

    private IEnumerable<(DatePicker, TextBox)> Fields() => [(CreatedDate, CreatedTime), (ModifiedDate, ModifiedTime), (AccessedDate, AccessedTime)];

    private static void Fill(DatePicker date, TextBox time, DateTime value)
    {
        date.SelectedDate = value.Date;
        time.Text = value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static DateTime? Read(CheckBox use, DatePicker date, TextBox time)
    {
        if (use.IsChecked != true) return null;
        if (date.SelectedDate is not { } d) throw new FormatException(Loc.T("Tarih seçilmedi."));
        if (!TimeSpan.TryParseExact(time.Text.Trim(), [@"hh\:mm\:ss", @"hh\:mm", @"h\:mm"], CultureInfo.InvariantCulture, out var t))
            throw new FormatException(Loc.F("Geçersiz saat: {0} (SS:dd:ss biçiminde yazın).", time.Text));
        return DateTime.SpecifyKind(d.Date + t, DateTimeKind.Local);
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (!RequireSelection(Paths, Loc.T("öğe"))) return;
        DateTime? c, m, a;
        try
        {
            c = Read(UseCreated, CreatedDate, CreatedTime);
            m = Read(UseModified, ModifiedDate, ModifiedTime);
            a = Read(UseAccessed, AccessedDate, AccessedTime);
        }
        catch (FormatException ex)
        {
            Status(ex.Message, StatusKind.Warning);
            return;
        }
        if (c is null && m is null && a is null)
        {
            Status(Loc.T("Değiştirilecek tarihi işaretleyin."), StatusKind.Warning);
            return;
        }

        var req = new OperationRequest { Operation = Ops.DatesSet, Paths = Paths.ToList() };
        if (c is { } cv) req.Args["created"] = cv.ToString("o", CultureInfo.InvariantCulture);
        if (m is { } mv) req.Args["modified"] = mv.ToString("o", CultureInfo.InvariantCulture);
        if (a is { } av) req.Args["accessed"] = av.ToString("o", CultureInfo.InvariantCulture);
        req.Args["recursive"] = (Recursive.IsChecked == true).ToString();
        await RunAsync(req, Loc.T("Tarihler değiştiriliyor…"));
        OnSelectionChanged();
    }
}
