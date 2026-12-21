using System.Text;
using Keldoryx.ShellMenu.Core.Localization;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Menu;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.Core.Tests;

public class FolderSizeServiceTests
{
    [Fact]
    public void Analyze_SumsSubfoldersAndFindsLargestFiles()
    {
        using var t = new TempDir();
        t.File(@"a\big.bin", new string('x', 5000));
        t.File(@"a\deep\mid.bin", new string('x', 3000));
        t.File(@"b\small.txt", new string('x', 10));
        t.File("root.txt", new string('x', 100));

        var r = FolderSizeService.Analyze(t.Path, topFiles: 2);

        Assert.Equal(8110, r.TotalSize);
        Assert.Equal(4, r.FileCount);
        Assert.Equal("a", r.Children[0].Name);
        Assert.Equal(8000, r.Children[0].Size);
        Assert.Equal(2, r.Children[0].FileCount);
        Assert.Equal(["big.bin", "mid.bin"], r.LargestFiles.Select(f => f.Name));
    }

    [Fact]
    public void Analyze_HonoursCancellation()
    {
        using var t = new TempDir();
        t.File(@"a\x.txt");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderSizeService.Analyze(t.Path, ct: cts.Token));
    }
}

public class BulkRenameServiceTests
{
    private readonly BulkRenameService _svc = new();

    [Fact]
    public void Plan_AppliesPatternNumberingCaseAndKeepsExtension()
    {
        using var t = new TempDir();
        string a = t.File("Tatil foto.JPG"), b = t.File("diğer.png");
        var plan = _svc.Plan([a, b], new RenameOptions { Pattern = "Yaz_{n:3}_{name}", Start = 7, Step = 2, Case = NameCase.Lower });

        Assert.Equal("yaz_007_tatil foto.JPG", plan[0].NewName);
        Assert.Equal("yaz_009_diğer.png", plan[1].NewName);
        Assert.All(plan, p => Assert.Equal(RenameStatus.Ok, p.Status));
    }

    [Fact]
    public void Plan_FindReplaceRegexAndDetectsConflicts()
    {
        using var t = new TempDir();
        string a = t.File("rapor-2023.txt"), b = t.File("rapor-2024.txt");
        t.File("hedef.txt");

        var regex = _svc.Plan([a], new RenameOptions { Find = @"-(\d+)", Replace = "_$1", UseRegex = true });
        Assert.Equal("rapor_2023.txt", regex[0].NewName);

        var dup = _svc.Plan([a, b], new RenameOptions { Pattern = "aynı" });
        Assert.All(dup, p => Assert.Equal(RenameStatus.Conflict, p.Status));

        var existing = _svc.Plan([a], new RenameOptions { Pattern = "hedef" });
        Assert.Equal(RenameStatus.Conflict, existing[0].Status);

        var invalid = _svc.Plan([a], new RenameOptions { Pattern = "a:b" });
        Assert.Equal(RenameStatus.Invalid, invalid[0].Status);

        var same = _svc.Plan([a], new RenameOptions());
        Assert.Equal(RenameStatus.Unchanged, same[0].Status);
    }

    [Fact]
    public void RunnerRename_SwapsNamesAndUndoRestores()
    {
        using var t = new TempDir();
        string a = t.File("a.txt", "A"), b = t.File("b.txt", "B");
        var runner = new OperationRunner();
        var res = runner.Execute(new OperationRequest
        {
            Operation = Ops.RenameBatch, Paths = [a, b], Args = { ["names"] = "b.txt\na.txt" }, DataDir = t.Combine("data"),
        });
        Assert.True(res.Success, res.Message);
        Assert.Equal("B", File.ReadAllText(a));
        Assert.Equal("A", File.ReadAllText(b));

        var record = res.Records.Single();
        Assert.NotNull(record.Undo);
        var undo = runner.Execute(new OperationRequest
        {
            Operation = Ops.Undo, Args = { ["record"] = System.Text.Json.JsonSerializer.Serialize(record, CoreJsonContext.Default.OperationRecord) },
            DataDir = t.Combine("data"),
        });
        Assert.True(undo.Success, undo.Message);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
    }
}

public class SecureDeleteServiceTests
{
    [Fact]
    public void Delete_RemovesFilesAndFoldersIncludingReadOnly()
    {
        using var t = new TempDir();
        string folder = t.Dir("gizli");
        string f = t.File(@"gizli\a.txt", "sır");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        t.File(@"gizli\alt\b.bin", new string('x', 3_000_000));
        string single = t.File("tek.txt", "veri");

        var r = new SecureDeleteService().Delete([folder, single], passes: 2);

        Assert.Empty(r.Errors);
        Assert.False(Directory.Exists(folder));
        Assert.False(File.Exists(single));
        Assert.Equal(3, r.FilesWiped);
        Assert.Empty(Directory.EnumerateFileSystemEntries(t.Path));
    }

    [Fact]
    public void Delete_JunctionRemovesOnlyTheLink()
    {
        using var t = new TempDir();
        string target = t.Dir("hedef");
        string keep = t.File(@"hedef\koru.txt", "kalmalı");
        string link = t.Combine("bağlantı");
        new LinkService().CreateJunction(link, target);

        var r = new SecureDeleteService().Delete([link]);

        Assert.Empty(r.Errors);
        Assert.False(Directory.Exists(link));
        Assert.Equal("kalmalı", File.ReadAllText(keep));
    }
}

public class FileDateServiceTests
{
    [Fact]
    public void Apply_SetsDatesRecursivelyAndRestoreReverts()
    {
        using var t = new TempDir();
        string dir = t.Dir("k");
        string f = t.File(@"k\a.txt");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        var svc = new FileDateService();
        var before = svc.Get(f);
        var when = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Local);

        var errors = new List<string>();
        var undo = svc.Apply([dir], new DateChange(Created: when, Modified: when), recursive: true, errors);

        Assert.Empty(errors);
        Assert.Equal(2, undo.Count);
        Assert.Equal(when, svc.Get(f).Created);
        Assert.Equal(when, svc.Get(f).Modified);
        Assert.Equal(when, svc.Get(dir).Created);

        svc.Restore(undo, errors);
        Assert.Empty(errors);
        Assert.Equal(before.Modified, svc.Get(f).Modified);
        Assert.Equal(before.Created, svc.Get(f).Created);
        File.SetAttributes(f, FileAttributes.Normal);
    }
}

public class ContentReaderTests
{
    [Fact]
    public void Classify_DetectsTextImageAndBinary()
    {
        using var t = new TempDir();
        Assert.Equal(ContentKind.Text, ContentReader.Classify(t.File("not.md", "# başlık")));
        Assert.Equal(ContentKind.Image, ContentReader.Classify(t.File("resim.PNG", "x")));
        string bin = t.Combine("veri.xyz");
        File.WriteAllBytes(bin, [1, 0, 2, 0]);
        Assert.Equal(ContentKind.Unsupported, ContentReader.Classify(bin));
        Assert.Equal(ContentKind.Unsupported, ContentReader.Classify(t.Combine("yok.txt")));
    }

    [Fact]
    public void Decode_HandlesBomUtf8AndTurkishAnsi()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal("Şeker", ContentReader.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Şeker")]));
        Assert.Equal("ığüş", ContentReader.Decode(Encoding.UTF8.GetBytes("ığüş")));
        Assert.Equal("ğ", ContentReader.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("ğ")).ToArray()));
        Assert.Equal("Iğdır", ContentReader.Decode(Encoding.GetEncoding(1254).GetBytes("Iğdır")));
    }
}

public class MenuConfigTests : IDisposable
{
    private const string Root = @"Software\KeldoryxTests\Menu";
    private readonly string _base = $@"{Root}\{Guid.NewGuid():N}";

    [Fact]
    public void Normalize_DropsUnknownAndAppendsNewHidden()
    {
        var list = MenuCatalog.Normalize([new() { Key = "hash" }, new() { Key = "yok" }, new() { Key = "hash", Visible = false }]);
        Assert.Equal("hash", list[0].Key);
        Assert.True(list[0].Visible);
        Assert.Equal(MenuCatalog.All.Count, list.Count);
        Assert.All(list.Skip(1), i => Assert.False(i.Visible));
        Assert.Equal(MenuCatalog.All.Count, MenuCatalog.Normalize(null).Count);
    }

    [Fact]
    public void Write_StoresItemsAndTogglesClassicSubCommands()
    {
        string classes = $@"{_base}\Classes";
        using (Registry.CurrentUser.CreateSubKey($@"{classes}\*\shell\{Registration.ShellRegistration.VerbName}")) { }
        var cfg = new ShellMenuConfig(Registry.CurrentUser, $@"{_base}\Menu", classes);

        cfg.Write("Özel", submenu: true, [("open", "Aç"), ("hash", "Hash")]);
        Assert.True(cfg.IsSubmenuEnabled());
        Assert.Equal([("open", "Aç"), ("hash", "Hash")], cfg.ReadItems());
        using (var k = Registry.CurrentUser.OpenSubKey($@"{classes}\*\shell\{Registration.ShellRegistration.VerbName}"))
            Assert.Equal("", k!.GetValue("SubCommands"));

        cfg.Write("Özel", submenu: false, [("open", "Aç")]);
        Assert.False(cfg.IsSubmenuEnabled());
        using (var k = Registry.CurrentUser.OpenSubKey($@"{classes}\*\shell\{Registration.ShellRegistration.VerbName}"))
            Assert.Null(k!.GetValue("SubCommands"));
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_base, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(Root);
        if (parent is { SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
    }
}

[Collection("Loc")]
public class LocTests
{
    [Fact]
    public void Translate_ExactTemplatesSegmentsAndNested()
    {
        Loc.Load(new Dictionary<string, string>
        {
            ["Hazır."] = "Ready.",
            ["{0} öğe silindi"] = "{0} items deleted",
            ["{0} öğe başarısız"] = "{0} items failed",
            ["Geri alındı: {0}"] = "Undone: {0}",
            ["Sahiplik al"] = "Take ownership",
        });
        Assert.Equal("Ready.", Loc.TranslateForTest("Hazır."));
        Assert.Equal("  Ready.", Loc.TranslateForTest("  Hazır."));
        Assert.Equal("3 items deleted, 1 items failed.", Loc.TranslateForTest("3 öğe silindi, 1 öğe başarısız."));
        Assert.Equal("Undone: Take ownership", Loc.TranslateForTest("Geri alındı: Sahiplik al"));
        Assert.Equal("Ready.\nUndone: x", Loc.TranslateForTest("Hazır.\nGeri alındı: x"));
        Assert.Equal("bilinmeyen", Loc.TranslateForTest("bilinmeyen"));
    }

    [Fact]
    public void EmbeddedDictionary_IsValidAndTemplatesKeepPlaceholders()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("Keldoryx.ShellMenu.Core.Localization.en.json");
        Assert.NotNull(stream);
        using var doc = System.Text.Json.JsonDocument.Parse(stream!);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var keyPh = System.Text.RegularExpressions.Regex.Matches(p.Name, @"\{\d+\}").Select(m => m.Value).Order().ToList();
            var valPh = System.Text.RegularExpressions.Regex.Matches(p.Value.GetString()!, @"\{\d+\}").Select(m => m.Value).Distinct().Order().ToList();
            Assert.True(keyPh.Distinct().SequenceEqual(valPh), $"Yer tutucular uyuşmuyor: {p.Name}");
        }
    }

    [Fact]
    public void EmbeddedDictionary_TranslatesRealMessages()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("Keldoryx.ShellMenu.Core.Localization.en.json");
        using var doc = System.Text.Json.JsonDocument.Parse(stream!);
        Loc.Load(doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!));

        Assert.Equal("3 items deleted, 1 items failed.", Loc.TranslateForTest("3 öğe silindi, 1 öğe başarısız."));
        Assert.Equal("Dates changed for 4 items.", Loc.TranslateForTest("4 öğenin tarihleri değiştirildi."));
        Assert.Equal("Undone: Bulk rename", Loc.TranslateForTest("Geri alındı: Toplu yeniden adlandır"));
        Assert.Equal("Folder: C:\\x\nCurrent icon: default", Loc.TranslateForTest("Klasör: C:\\x\nGeçerli simge: varsayılan"));
        Assert.Equal("2 items renamed. 1 errors.", Loc.TranslateForTest("2 öğe yeniden adlandırıldı. 1 hata."));
        Assert.Equal(
            "2 items and all their contents will be deleted PERMANENTLY. This cannot be undone.\n\n• C:\\a\n\nContinue?",
            Loc.TranslateForTest("2 öğe ve tüm içerikleri KALICI olarak silinecek. Bu işlem geri alınamaz.\n\n• C:\\a\n\nDevam edilsin mi?"));
    }
}
