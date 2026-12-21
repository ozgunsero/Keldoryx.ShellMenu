using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using Keldoryx.ShellMenu.App.Infrastructure;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.App.Pages;

public partial class PermissionsPage : PageBase
{
    public sealed record EntryRow(string Identity, string? Sid, string TypeDisplay, string RightsDisplay, string InheritedDisplay);

    private static readonly (string Name, FileSystemRights Rights)[] RightOptions =
    [
        ("Tam denetim", FileSystemRights.FullControl),
        ("Değiştirme", FileSystemRights.Modify),
        ("Okuma ve yürütme", FileSystemRights.ReadAndExecute),
        ("Okuma", FileSystemRights.Read),
        ("Yazma", FileSystemRights.Write),
    ];

    private readonly PermissionService _svc = new();

    public PermissionsPage()
    {
        InitializeComponent();
        Rights.ItemsSource = RightOptions.Select(r => Loc.T(r.Name)).ToList();
        Rights.SelectedIndex = 0;
        string me = WindowsIdentity.GetCurrent().Name;
        Identity.ItemsSource = new[] { me, "Herkes", "Users", "Administrators", "Authenticated Users", "SYSTEM" };
        Identity.Text = me;
    }

    protected override void OnSelectionChanged()
    {
        Target.ItemsSource = Paths.ToList();
        Target.SelectedIndex = Paths.Count > 0 ? 0 : -1;
        if (Paths.Count == 0) { OwnerText.Text = Loc.T("Bir dosya veya klasör seçin."); Entries.ItemsSource = null; }
    }

    private void OnTargetChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => Refresh();

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (Target.SelectedItem is not string path) return;
        try
        {
            var s = _svc.Read(path);
            OwnerText.Text = Loc.T($"Sahip: {s.Owner ?? "?"}   •   Kalıtım: {(s.InheritanceEnabled ? "açık" : "kapalı")}   •   {s.Entries.Count} kural");
            Entries.ItemsSource = s.Entries.Select(e => new EntryRow(e.Identity, e.Sid, Loc.T(e.TypeDisplay), Loc.T(e.RightsDisplay), Loc.T(e.IsInherited ? "Kalıtılan kural (üst klasörden)" : "Açık kural"))).ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PrivilegeNotHeldException)
        {
            OwnerText.Text = Loc.F("İzinler okunamadı: {0}. 'Sahipliği al' ile erişim kazanabilirsiniz.", ex.Message);
            Entries.ItemsSource = null;
        }
    }

    private string? IdentityValue()
    {
        if (Entries.SelectedItem is EntryRow row && string.IsNullOrWhiteSpace(Identity.Text)) return row.Sid;
        string text = Identity.Text.Trim();
        if (text.Length == 0) { Status("Kullanıcı ya da grup girin.", StatusKind.Warning); return null; }
        try { return PermissionService.ResolveIdentity(text).Value; }
        catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException)
        {
            Status($"Kimlik bulunamadı: {text}", StatusKind.Error);
            return null;
        }
    }

    private async Task RunAcl(string op, string busy, Dictionary<string, string>? args = null, bool forceElevated = false)
    {
        if (!RequireSelection(Paths, "öğe")) return;
        var req = new OperationRequest { Operation = op, Paths = Paths.ToList() };
        foreach (var kv in args ?? []) req.Args[kv.Key] = kv.Value;
        await RunAsync(req, busy, forceElevated);
        Refresh();
    }

    private async void OnTakeOwnership(object sender, RoutedEventArgs e)
    {
        if (OwnRecursive.IsChecked == true &&
            !Confirm("Sahiplik tüm alt klasör ve dosyalara uygulanacak. Önce ACL yedeği alınır. Devam edilsin mi?", "Sahiplik al"))
            return;
        await RunAcl(Ops.AclTakeOwnership, "Sahiplik alınıyor…", new()
        {
            ["recursive"] = (OwnRecursive.IsChecked == true).ToString(),
            ["grantFullControl"] = (OwnGrant.IsChecked == true).ToString(),
        }, forceElevated: !Core.Interop.Privileges.IsElevated);
    }

    private async void OnAddRule(object sender, RoutedEventArgs e)
    {
        if (IdentityValue() is not { } sid) return;
        bool deny = AllowDeny.SelectedIndex == 1;
        if (deny && !Confirm("Reddet kuralları izin kurallarından önce gelir ve erişiminizi kesebilir. Eklensin mi?", "Reddet kuralı", MessageBoxImage.Warning))
            return;
        await RunAcl(Ops.AclGrant, "İzin ekleniyor…", new()
        {
            ["identity"] = sid,
            ["rights"] = RightOptions[Math.Max(0, Rights.SelectedIndex)].Rights.ToString(),
            ["type"] = deny ? "Deny" : "Allow",
            ["inherit"] = (Inherit.IsChecked == true).ToString(),
        });
    }

    private async void OnRemoveRules(object sender, RoutedEventArgs e)
    {
        string? sid = Entries.SelectedItem is EntryRow row ? row.Sid : IdentityValue();
        if (sid is null) return;
        await RunAcl(Ops.AclRemove, "Kurallar kaldırılıyor…", new() { ["identity"] = sid });
    }

    private async void OnDisableInheritance(object sender, RoutedEventArgs e)
        => await RunAcl(Ops.AclInheritance, "Kalıtım kapatılıyor…", new() { ["enabled"] = "false", ["preserve"] = "true" });

    private async void OnEnableInheritance(object sender, RoutedEventArgs e)
        => await RunAcl(Ops.AclInheritance, "Kalıtım açılıyor…", new() { ["enabled"] = "true" });

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Açık izin kuralları kaldırılıp yalnızca üst klasörden kalıtılan izinler bırakılacak. Önce yedek alınır. Devam edilsin mi?", "İzinleri sıfırla"))
            return;
        await RunAcl(Ops.AclReset, "İzinler sıfırlanıyor…", new() { ["recursive"] = (ResetRecursive.IsChecked == true).ToString() });
    }

    private async void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("ACL yedeği seç"),
            InitialDirectory = AppHost.Paths.EnsureDir(AppHost.Paths.AclBackupDir),
            Filter = Loc.T("ACL yedeği (*.json)|*.json"),
        };
        if (dlg.ShowDialog(Main) != true) return;
        var backup = PermissionService.LoadBackup(dlg.FileName);
        if (!Confirm($"{backup.Created:g} tarihli yedekteki {backup.Entries.Count} öğenin izinleri geri yüklenecek. Devam edilsin mi?", "ACL geri yükle"))
            return;
        await RunAsync(new OperationRequest
        {
            Operation = Ops.AclRestore,
            Paths = backup.Entries.Select(x => x.Path).Take(50).ToList(),
            Args = { ["backupFile"] = dlg.FileName },
        }, "ACL geri yükleniyor…");
        Refresh();
    }
}
