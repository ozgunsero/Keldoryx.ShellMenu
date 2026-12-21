using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core.Tests;

public class FolderIconServiceTests
{
    private readonly FolderIconService _svc = new();
    private static readonly string Shell32 = Path.Combine(Environment.SystemDirectory, "shell32.dll");

    [Fact]
    public void Set_WritesDesktopIni_WithCorrectAttributes()
    {
        using var t = new TempDir();
        string folder = t.Dir("klasör");
        _svc.Set(folder, Shell32, 4, t.Combine("yedek"));

        string ini = Path.Combine(folder, "desktop.ini");
        Assert.True(File.Exists(ini));
        Assert.Equal($"{Shell32},4", _svc.Get(folder).IconResource);
        var a = File.GetAttributes(ini);
        Assert.True(a.HasFlag(FileAttributes.Hidden) && a.HasFlag(FileAttributes.System));
        Assert.True(File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly));
        // UTF-16 LE BOM
        var bytes = File.ReadAllBytes(ini);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
    }

    [Fact]
    public void Set_PreservesOtherSettings_AndClearKeepsThem()
    {
        using var t = new TempDir();
        string folder = t.Dir("k");
        string ini = Path.Combine(folder, "desktop.ini");
        File.WriteAllText(ini, "[.ShellClassInfo]\r\nIconFile=eski.ico\r\nIconIndex=2\r\nInfoTip=Merhaba\r\n[ViewState]\r\nMode=4\r\n", Encoding.UTF8);
        File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);

        _svc.Set(folder, Shell32, 1, t.Combine("yedek"));
        string text = File.ReadAllText(ini);
        Assert.Contains("InfoTip=Merhaba", text);
        Assert.Contains("Mode=4", text);
        Assert.DoesNotContain("IconFile", text);

        _svc.Clear(folder, t.Combine("yedek"));
        text = File.ReadAllText(ini);
        Assert.DoesNotContain("IconResource", text);
        Assert.Contains("InfoTip=Merhaba", text);
    }

    [Fact]
    public void Clear_DeletesIni_WhenNothingElseRemains()
    {
        using var t = new TempDir();
        string folder = t.Dir("k");
        _svc.Set(folder, Shell32, 3, t.Combine("yedek"));
        _svc.Clear(folder, t.Combine("yedek"));
        Assert.False(File.Exists(Path.Combine(folder, "desktop.ini")));
        Assert.False(File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void Restore_ReturnsToOriginalState()
    {
        using var t = new TempDir();
        string folder = t.Dir("k");
        string ini = Path.Combine(folder, "desktop.ini");
        File.WriteAllText(ini, "[.ShellClassInfo]\r\nIconResource=C:\\eski.ico,0\r\n");
        var original = File.ReadAllBytes(ini);
        var folderAttrs = File.GetAttributes(folder);

        var undo = _svc.Set(folder, Shell32, 7, t.Combine("yedek"));
        _svc.Restore(undo);

        Assert.Equal(original, File.ReadAllBytes(ini));
        Assert.Equal(folderAttrs, File.GetAttributes(folder));
    }

    [Fact]
    public void CountIcons_Shell32HasMany() => Assert.True(FolderIconService.CountIcons(Shell32) > 100);
}

public class PermissionServiceTests
{
    private readonly PermissionService _svc = new();
    private static readonly SecurityIdentifier Guests = new(WellKnownSidType.BuiltinGuestsSid, null);

    [Fact]
    public void Read_ReportsCurrentUserAsOwner()
    {
        using var t = new TempDir();
        var s = _svc.Read(t.File("a.txt"));
        Assert.True(s.InheritanceEnabled);
        Assert.NotEmpty(s.Entries);
        Assert.StartsWith("O:", s.Sddl);
    }

    [Fact]
    public void AddRule_ThenRestoreBackup_RemovesIt()
    {
        using var t = new TempDir();
        string folder = t.Dir("izin");
        string backup = _svc.Backup([folder], t.Combine("yedek"), recursive: false);

        _svc.AddRule(folder, Guests.Value, FileSystemRights.ReadAndExecute, AccessControlType.Allow);
        Assert.Contains(_svc.Read(folder).Entries, e => e.Sid == Guests.Value && !e.IsInherited);

        Assert.Empty(_svc.Restore(backup));
        Assert.DoesNotContain(_svc.Read(folder).Entries, e => e.Sid == Guests.Value && !e.IsInherited);
    }

    [Fact]
    public void RemoveRules_RemovesExplicitRulesOfIdentity()
    {
        using var t = new TempDir();
        string f = t.File("a.txt");
        _svc.AddRule(f, Guests.Value, FileSystemRights.Read, AccessControlType.Allow);
        Assert.Equal(1, _svc.RemoveRules(f, Guests.Value));
    }

    [Fact]
    public void Inheritance_DisablePreserving_ThenReset()
    {
        using var t = new TempDir();
        string folder = t.Dir("kalitim");
        int inheritedBefore = _svc.Read(folder).Entries.Count(e => e.IsInherited);
        Assert.True(inheritedBefore > 0);

        _svc.SetInheritance(folder, enabled: false, preserveInherited: true);
        var s = _svc.Read(folder);
        Assert.False(s.InheritanceEnabled);
        Assert.Equal(0, s.Entries.Count(e => e.IsInherited));
        Assert.True(s.Entries.Count >= inheritedBefore);

        Assert.Empty(_svc.ResetToInherited(folder, recursive: false));
        s = _svc.Read(folder);
        Assert.True(s.InheritanceEnabled);
        Assert.All(s.Entries, e => Assert.True(e.IsInherited));
    }

    [Theory]
    [InlineData("Herkes", "S-1-1-0")]
    [InlineData("Administrators", "S-1-5-32-544")]
    [InlineData("S-1-5-18", "S-1-5-18")]
    public void ResolveIdentity_WellKnown(string name, string sid) => Assert.Equal(sid, PermissionService.ResolveIdentity(name).Value);

    [Fact]
    public void DescribeRights_Turkish()
    {
        Assert.Equal("Tam denetim", PermissionService.DescribeRights(FileSystemRights.FullControl));
        Assert.Equal("Değiştirme", PermissionService.DescribeRights(FileSystemRights.Modify | FileSystemRights.Synchronize));
        Assert.Equal("Okuma ve yürütme", PermissionService.DescribeRights(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize));
    }

    [Fact]
    public void TakeOwnership_WithoutPrivilege_ReportsElevationNeeded()
    {
        Assert.SkipWhen(Privileges.IsElevated, "Yönetici olarak çalışırken ayrıcalık zaten mevcut.");
        using var t = new TempDir();
        var r = new OperationRunner().Execute(new OperationRequest
        {
            Operation = Ops.AclTakeOwnership, Paths = [t.File("a.txt")], DataDir = t.Combine("data"),
        });
        Assert.False(r.Success);
        Assert.True(r.NeedsElevation);
    }
}

public class LinkServiceTests
{
    private readonly LinkService _svc = new();

    [Fact]
    public void Junction_CreateInspectBreakRemove()
    {
        using var t = new TempDir();
        string target = t.Dir("hedef klasör");
        string link = t.Combine("bağlantı");
        _svc.CreateJunction(link, target);

        var info = _svc.Inspect(link);
        Assert.Equal(LinkKind.Junction, info.Kind);
        Assert.False(info.IsBroken);
        Assert.Equal(target, info.Target, ignoreCase: true);
        Assert.Empty(_svc.FindBrokenLinks(t.Path, recursive: true, TestContext.Current.CancellationToken));

        Directory.Delete(target);
        Assert.True(_svc.Inspect(link).IsBroken);
        var broken = Assert.Single(_svc.FindBrokenLinks(t.Path, recursive: true, TestContext.Current.CancellationToken));
        Assert.Equal(LinkKind.Junction, broken.Kind);

        _svc.RemoveLink(link);
        Assert.False(Directory.Exists(link));
    }

    [Fact]
    public void HardLink_CountAndSiblings()
    {
        using var t = new TempDir();
        string a = t.File("a.txt", "veri");
        string b = t.Combine("b.txt");
        _svc.CreateHardLink(b, a);

        var info = _svc.Inspect(a);
        Assert.Equal(LinkKind.HardLink, info.Kind);
        Assert.Equal(2, info.HardLinkCount);
        var names = _svc.GetHardLinkPaths(a);
        Assert.Contains(names, n => n.Equals(b, StringComparison.OrdinalIgnoreCase));

        _svc.RemoveLink(b);
        Assert.Equal(LinkKind.None, _svc.Inspect(a).Kind);
        Assert.Equal("veri", File.ReadAllText(a));
    }

    [Fact]
    public void RemoveLink_RefusesRegularFolder()
    {
        using var t = new TempDir();
        string d = t.Dir("normal");
        Assert.Throws<InvalidOperationException>(() => _svc.RemoveLink(d));
        Assert.True(Directory.Exists(d));
    }

    [Fact]
    public void CreateLink_RefusesExistingName()
    {
        using var t = new TempDir();
        string target = t.Dir("h");
        string existing = t.Dir("var");
        Assert.Throws<IOException>(() => _svc.CreateJunction(existing, target));
    }

    [Fact]
    public void SymbolicLink_WhenPrivileged()
    {
        using var t = new TempDir();
        string target = t.File("hedef.txt");
        string link = t.Combine("sembolik.txt");
        try { _svc.CreateSymbolicLink(link, target, relative: true); }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) == 1314) { Assert.Skip("Sembolik bağlantı için yönetici veya Geliştirici Modu gerekir."); }
        catch (UnauthorizedAccessException) { Assert.Skip("Sembolik bağlantı için yönetici veya Geliştirici Modu gerekir."); }

        var info = _svc.Inspect(link);
        Assert.Equal(LinkKind.SymbolicLink, info.Kind);
        Assert.Equal("hedef.txt", info.Target);
        Assert.False(info.IsBroken);
    }
}

public class AttributeServiceTests
{
    private readonly AttributeService _svc = new();

    [Fact]
    public void Apply_TriState_AndRestore()
    {
        using var t = new TempDir();
        string f = t.File(@"d\a.txt");
        File.SetAttributes(f, FileAttributes.Archive | FileAttributes.ReadOnly);

        var results = _svc.Apply([t.Combine("d")], new AttributeChange(Hidden: true, ReadOnly: false), recursive: true);
        var fa = File.GetAttributes(f);
        Assert.True(fa.HasFlag(FileAttributes.Hidden));
        Assert.False(fa.HasFlag(FileAttributes.ReadOnly));
        Assert.True(fa.HasFlag(FileAttributes.Archive));   // dokunulmadı
        Assert.Equal(2, results.Count);

        var errors = new List<string>();
        _svc.Restore(AttributeService.ToUndo(results).Items, errors);
        Assert.Empty(errors);
        Assert.Equal(FileAttributes.Archive | FileAttributes.ReadOnly, File.GetAttributes(f));
    }

    [Fact]
    public void EmptyChange_DoesNothing() => Assert.Empty(_svc.Apply([@"C:\Windows"], new AttributeChange(), recursive: false));
}

public class LauncherServiceTests
{
    [Fact]
    public void ExpandArguments_UsesFolderOrParent()
    {
        using var t = new TempDir();
        string f = t.File("a b.txt");
        Assert.Equal($"-d \"{t.Path}\"", LauncherService.ExpandArguments("-d \"{dir}\"", [f]));
        Assert.Equal($"\"{f}\"", LauncherService.ExpandArguments("{paths}", [f]));
    }

    [Fact]
    public void ExpandArguments_EscapesDriveRootTrailingBackslash()
        => Assert.Equal("-d \"C:\\\\\"", LauncherService.ExpandArguments("-d \"{dir}\"", [@"C:\"]));

    [Fact]
    public void BuildStartInfo_AdminUsesRunAs()
    {
        var tool = new ToolDefinition { Name = "cmd", FileName = "cmd.exe", Arguments = "/K cd /d \"{dir}\"" };
        var psi = LauncherService.BuildStartInfo(tool, [Environment.SystemDirectory], asAdmin: true);
        Assert.Equal("runas", psi.Verb);
        Assert.Equal(Environment.SystemDirectory, psi.WorkingDirectory);
        Assert.True(LauncherService.IsAvailable(tool));
    }
}

public class OperationLogAndUndoTests
{
    [Fact]
    public void Log_AppendRead_NewestFirst_MarksUndone()
    {
        using var t = new TempDir();
        var log = new JsonlOperationLog(t.Combine(@"logs\ops.jsonl"));
        var a = new OperationRecord { Operation = Ops.AttributesSet, Targets = ["x"], Success = true, Undo = new UndoAction { Kind = UndoKinds.AttributesRestore } };
        log.Append(a);
        log.Append(new OperationRecord { Operation = Ops.Undo, RefId = a.Id, Success = true });
        File.AppendAllText(log.FilePath, "{bozuk satır\n");

        var all = log.ReadAll();
        Assert.Equal(2, all.Count);
        Assert.Equal(Ops.Undo, all[0].Operation);
        Assert.True(all[1].IsUndone);
        Assert.False(all[1].CanUndo);
        Assert.Single(File.ReadAllLines(log.FilePath), l => l.Contains(a.Id) && !l.Contains("refId"));
    }

    [Fact]
    public void Runner_AttributesThenUndo_ViaLoggedRecord()
    {
        using var t = new TempDir();
        string f = t.File("a.txt");
        var runner = new OperationRunner();
        var log = new JsonlOperationLog(t.Combine("ops.jsonl"));

        var r = runner.Execute(new OperationRequest
        {
            Operation = Ops.AttributesSet, Paths = [f], DataDir = t.Combine("data"),
            Args = { ["hidden"] = "true", ["readOnly"] = "true" },
        });
        Assert.True(r.Success, r.Message);
        r.Records.ForEach(log.Append);
        Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.Hidden));

        var rec = log.ReadAll().Single();
        Assert.True(rec.CanUndo);
        var u = runner.Execute(new OperationRequest
        {
            Operation = Ops.Undo, DataDir = t.Combine("data"),
            Args = { ["record"] = JsonSerializer.Serialize(rec, CoreJsonContext.Default.OperationRecord) },
        });
        Assert.True(u.Success, u.Message);
        u.Records.ForEach(log.Append);
        Assert.False(File.GetAttributes(f).HasFlag(FileAttributes.Hidden));
        Assert.False(File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly));
        Assert.True(log.ReadAll().Single(x => x.Id == rec.Id).IsUndone);
    }

    [Fact]
    public void Runner_IconSetUndo_AndAclGrantUndo()
    {
        using var t = new TempDir();
        string folder = t.Dir("k");
        var runner = new OperationRunner();
        string data = t.Combine("data");

        var icon = runner.Execute(new OperationRequest
        {
            Operation = Ops.IconSet, Paths = [folder], DataDir = data,
            Args = { ["iconFile"] = Path.Combine(Environment.SystemDirectory, "shell32.dll"), ["iconIndex"] = "3" },
        });
        Assert.True(icon.Success, icon.Message);
        Undo(runner, icon.Records[0], data);
        Assert.False(File.Exists(Path.Combine(folder, "desktop.ini")));

        var acl = runner.Execute(new OperationRequest
        {
            Operation = Ops.AclGrant, Paths = [folder], DataDir = data,
            Args = { ["identity"] = "S-1-5-32-546", ["rights"] = "Read", ["inherit"] = "true" },
        });
        Assert.True(acl.Success, acl.Message);
        Assert.Contains(new PermissionService().Read(folder).Entries, e => e.Sid == "S-1-5-32-546");
        Undo(runner, acl.Records[0], data);
        Assert.DoesNotContain(new PermissionService().Read(folder).Entries, e => e.Sid == "S-1-5-32-546");
    }

    [Fact]
    public void Runner_JunctionUndo_RemovesOnlyLink()
    {
        using var t = new TempDir();
        string target = t.Dir("hedef");
        t.File(@"hedef\x.txt");
        var runner = new OperationRunner();
        var r = runner.Execute(new OperationRequest
        {
            Operation = Ops.LinkJunction, DataDir = t.Combine("data"),
            Args = { ["link"] = t.Combine("j"), ["target"] = target },
        });
        Assert.True(r.Success, r.Message);
        Undo(runner, r.Records[0], t.Combine("data"));
        Assert.False(Directory.Exists(t.Combine("j")));
        Assert.True(File.Exists(t.Combine(@"hedef\x.txt")));
    }

    [Fact]
    public void Runner_RejectsUnknownOperation()
        => Assert.False(new OperationRunner().Execute(new OperationRequest { Operation = "format-c" }).Success);

    private static void Undo(OperationRunner runner, OperationRecord rec, string data)
    {
        var u = runner.Execute(new OperationRequest
        {
            Operation = Ops.Undo, DataDir = data,
            Args = { ["record"] = JsonSerializer.Serialize(rec, CoreJsonContext.Default.OperationRecord) },
        });
        Assert.True(u.Success, u.Message + string.Join("; ", u.Errors));
    }
}

public class ElevationProtocolTests
{
    [Fact]
    public void ElevatedHost_ExecutesRequest_WhenDigestMatches()
    {
        using var t = new TempDir();
        string f = t.File("a.txt");
        string reqFile = t.Combine("req.json");
        string json = new OperationRequest { Operation = Ops.AttributesSet, Paths = [f], DataDir = t.Combine("d"), Args = { ["hidden"] = "true" } }.ToJson();
        File.WriteAllText(reqFile, json);

        int code = ElevatedHost.Run(["--request", reqFile, "--digest", OperationRequest.Digest(json)]);

        Assert.Equal(0, code);
        var resp = OperationResult.FromJson(File.ReadAllText(reqFile + ".response.json"));
        Assert.True(resp.Success);
        Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void ElevatedHost_RejectsTamperedRequest()
    {
        using var t = new TempDir();
        string f = t.File("a.txt");
        string reqFile = t.Combine("req.json");
        string json = new OperationRequest { Operation = Ops.AttributesSet, Paths = [f], Args = { ["hidden"] = "true" } }.ToJson();
        File.WriteAllText(reqFile, json.Replace("\"true\"", "\"false\""));

        Assert.Equal(1, ElevatedHost.Run(["--request", reqFile, "--digest", OperationRequest.Digest(json)]));
        Assert.Contains("değiştirilmiş", OperationResult.FromJson(File.ReadAllText(reqFile + ".response.json")).Message);
        Assert.False(File.GetAttributes(f).HasFlag(FileAttributes.Hidden));
    }
}
