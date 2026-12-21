using System.Text;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Menu;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;
using Keldoryx.ShellMenu.Core.Updates;

namespace Keldoryx.ShellMenu.Core.Tests;

public class SplitJoinServiceTests
{
    [Fact]
    public void Split_ThenJoin_RestoresIdenticalFile_AndVerifiesHash()
    {
        using var t = new TempDir();
        var data = new byte[10_000];
        new Random(7).NextBytes(data);
        string file = t.Combine("video.bin");
        File.WriteAllBytes(file, data);

        var split = new SplitJoinService().Split(file, 4096);
        Assert.Equal(3, split.Parts.Count);
        Assert.EndsWith("video.bin.001", split.Parts[0]);
        Assert.True(File.Exists(t.Combine("video.bin.sha256")));

        var join = new SplitJoinService().Join(split.Parts[1]);
        Assert.True(join.Verified);
        Assert.Equal(t.Combine("video (2).bin"), join.Output);    // özgün dosyanın üzerine yazılmaz
        Assert.Equal(data, File.ReadAllBytes(join.Output));
    }

    [Fact]
    public void Join_CorruptPart_FailsAndLeavesNoOutput()
    {
        using var t = new TempDir();
        string file = t.File("a.txt", new string('x', 5000));
        var split = new SplitJoinService().Split(file, 2048);
        File.Delete(file);
        File.WriteAllText(split.Parts[1], new string('y', 2048));

        Assert.Throws<InvalidDataException>(() => new SplitJoinService().Join(split.Parts[0]));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void FindParts_MissingPart_Throws()
    {
        using var t = new TempDir();
        t.File("x.dat.001");
        t.File("x.dat.003");
        Assert.Throws<FileNotFoundException>(() => SplitJoinService.FindParts(t.Combine("x.dat.001")));
    }
}

public class ArchiveServiceTests
{
    [Fact]
    public void CreateZip_ThenExtract_RoundTripsFolderTree()
    {
        using var t = new TempDir();
        t.File(@"src\docs\a.txt", "alfa");
        t.File(@"src\b.txt", "beta");
        t.Dir(@"src\empty");
        string zip = t.Combine("out.zip");

        var created = new ArchiveService().CreateZip([t.Combine("src")], zip);
        Assert.True(File.Exists(zip));
        Assert.Equal(8, created.Bytes);

        var extracted = new ArchiveService().Extract(zip);
        Assert.Equal(t.Combine("out"), extracted.Path);
        Assert.Equal("alfa", File.ReadAllText(t.Combine(@"out\src\docs\a.txt")));
        Assert.True(Directory.Exists(t.Combine(@"out\src\empty")));
    }

    [Fact]
    public void SuggestZipPath_UsesItemName_TimestampAndAvoidsCollision()
    {
        using var t = new TempDir();
        string f = t.File("rapor.docx");
        t.File("rapor.zip");
        Assert.Equal(t.Combine("rapor (2).zip"), ArchiveService.SuggestZipPath([f], false));
        Assert.Equal(t.Combine("rapor-20261221-090500.zip"),
            ArchiveService.SuggestZipPath([f], true, new DateTime(2026, 12, 21, 9, 5, 0)));
    }

    [Fact]
    public void StemOf_HandlesDoubleExtensions()
    {
        Assert.Equal("yedek", ArchiveService.StemOf(@"C:\x\yedek.tar.gz"));
        Assert.Equal("yedek", ArchiveService.StemOf(@"C:\x\yedek.zip"));
    }
}

public class TextConvertServiceTests
{
    static TextConvertServiceTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public void Detect_RecognisesUtf8Bom_Windows1254_AndLineEndings()
    {
        var bom = TextConvertService.Detect([0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n']);
        Assert.Equal("UTF-8 (BOM)", bom.Name);
        Assert.Equal("CRLF", bom.LineEnding);

        var ansi = TextConvertService.Detect(Encoding.GetEncoding(1254).GetBytes("şeker\nçay"));
        Assert.Equal("Windows-1254", ansi.Name);
        Assert.Equal("LF", ansi.LineEnding);
    }

    [Fact]
    public void Convert_Ansi_ToUtf8Crlf()
    {
        byte[] src = Encoding.GetEncoding(1254).GetBytes("ığüşöç\nx");
        byte[] r = TextConvertService.Convert(src, TextEncodingChoice.Utf8, LineEndingChoice.CrLf)!;
        Assert.Equal("ığüşöç\r\nx", Encoding.UTF8.GetString(r));
        Assert.Null(TextConvertService.Convert(r, TextEncodingChoice.Utf8, LineEndingChoice.CrLf));   // zaten uygun
    }

    [Fact]
    public void Runner_TextConvert_BacksUp_AndUndoRestores()
    {
        using var t = new TempDir();
        string f = t.File("a.txt", "bir\r\niki");
        var data = new AppPaths(t.Combine("data"));
        var req = new OperationRequest { Operation = Ops.TextConvert, Paths = [f], DataDir = data.Root };
        req.Args["encoding"] = nameof(TextEncodingChoice.Keep);
        req.Args["lineEnding"] = nameof(LineEndingChoice.Lf);
        var runner = new OperationRunner();

        var res = runner.Execute(req);
        Assert.True(res.Success, res.Message);
        Assert.Equal("bir\niki", File.ReadAllText(f));
        Assert.Equal(UndoKinds.FileRestore, res.Records[0].Undo!.Kind);

        var undo = new OperationRequest { Operation = Ops.Undo, DataDir = data.Root };
        undo.Args["record"] = System.Text.Json.JsonSerializer.Serialize(res.Records[0], CoreJsonContext.Default.OperationRecord);
        Assert.True(runner.Execute(undo).Success);
        Assert.Equal("bir\r\niki", File.ReadAllText(f));
    }

    [Fact]
    public void Apply_SkipsBinaryFiles()
    {
        using var t = new TempDir();
        string f = t.Combine("x.bin");
        File.WriteAllBytes(f, [1, 0, 2, 0]);
        var errors = new List<string>();
        var undo = new TextConvertService().Apply([f], TextEncodingChoice.Utf8, LineEndingChoice.Lf, t.Combine("bk"), errors, out _);
        Assert.Empty(undo);
        Assert.Single(errors);
    }
}

public class FileTransferServiceTests
{
    [Fact]
    public void Copy_KeepBoth_RenamesOnConflict()
    {
        using var t = new TempDir();
        string f = t.File(@"src\a.txt", "yeni");
        t.File(@"dst\a.txt", "eski");
        var r = new FileTransferService().Transfer([f], t.Combine("dst"), move: false, ConflictMode.KeepBoth);
        Assert.Equal(1, r.Done);
        Assert.Equal("eski", File.ReadAllText(t.Combine(@"dst\a.txt")));
        Assert.Equal("yeni", File.ReadAllText(t.Combine(@"dst\a (2).txt")));
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Move_Folder_Overwrite_And_Skip()
    {
        using var t = new TempDir();
        t.File(@"src\klasor\i.txt", "1");
        t.File(@"dst\klasor\eski.txt", "0");
        t.File(@"src\b.txt", "b");
        t.File(@"dst\b.txt", "kalsın");

        var svc = new FileTransferService();
        var r = svc.Transfer([t.Combine(@"src\klasor")], t.Combine("dst"), move: true, ConflictMode.Overwrite);
        Assert.Equal(1, r.Done);
        Assert.False(Directory.Exists(t.Combine(@"src\klasor")));
        Assert.True(File.Exists(t.Combine(@"dst\klasor\i.txt")));
        Assert.False(File.Exists(t.Combine(@"dst\klasor\eski.txt")));

        var s = svc.Transfer([t.Combine(@"src\b.txt")], t.Combine("dst"), move: true, ConflictMode.Skip);
        Assert.Equal(1, s.Skipped);
        Assert.Equal("kalsın", File.ReadAllText(t.Combine(@"dst\b.txt")));
    }

    [Fact]
    public void Transfer_IntoItself_IsRejected()
    {
        using var t = new TempDir();
        t.File(@"a\x.txt");
        string inner = t.Dir(@"a\iç");
        var r = new FileTransferService().Transfer([t.Combine("a")], inner, move: false, ConflictMode.KeepBoth);
        Assert.Equal(0, r.Done);
        Assert.Single(r.Errors);
    }
}

public class FolderCommentTests
{
    [Fact]
    public void FolderComment_WritesInfoTip_AndUndoRestores()
    {
        using var t = new TempDir();
        string dir = t.Dir("proje");
        var data = new AppPaths(t.Combine("data"));
        var req = new OperationRequest { Operation = Ops.FolderComment, Paths = [dir], DataDir = data.Root };
        req.Args["comment"] = "Müşteri belgeleri";
        var runner = new OperationRunner();

        var res = runner.Execute(req);
        Assert.True(res.Success, res.Message);
        Assert.Equal("Müşteri belgeleri", FolderIconService.GetInfoTip(dir));

        var undo = new OperationRequest { Operation = Ops.Undo, DataDir = data.Root };
        undo.Args["record"] = System.Text.Json.JsonSerializer.Serialize(res.Records[0], CoreJsonContext.Default.OperationRecord);
        Assert.True(runner.Execute(undo).Success);
        Assert.Null(FolderIconService.GetInfoTip(dir));
        Assert.False(File.Exists(Path.Combine(dir, "desktop.ini")));
    }
}

public class UpdateCleanupTests
{
    [Fact]
    public void ApplyStaged_RemovesFilesDroppedFromPackage_KeepsInstallerFiles()
    {
        using var t = new TempDir();
        string install = t.Dir("install");
        string stage = t.Dir("stage");
        t.File(@"install\App.dll", "eski");
        t.File(@"install\Eski.dll", "artık yok");
        t.File(@"install\Assets\old.png", "x");
        t.File(@"install\Uninstall.exe", "kurulum");
        t.File(@"install\kullanici.txt", "kurulum listesinde yok");
        File.WriteAllLines(Path.Combine(install, UpdateService.FileListName), ["App.dll", "Eski.dll", @"Assets\old.png", "Uninstall.exe"]);
        t.File(@"stage\App.dll", "yeni");
        t.File(@"stage\Yeni.dll", "yeni");

        var r = UpdateService.ApplyStaged(stage, install);

        Assert.Equal("yeni", File.ReadAllText(Path.Combine(install, "App.dll")));
        Assert.False(File.Exists(Path.Combine(install, "Eski.dll")));
        Assert.False(Directory.Exists(Path.Combine(install, "Assets")));
        Assert.True(File.Exists(Path.Combine(install, "Uninstall.exe")));
        Assert.True(File.Exists(Path.Combine(install, "kullanici.txt")));     // listede olmayana dokunulmaz
        Assert.Contains("Eski.dll", r.Removed);
        Assert.Equal(["App.dll", "Yeni.dll"], File.ReadAllLines(Path.Combine(install, UpdateService.FileListName)).Order());
    }

    [Fact]
    public void PreviousFiles_FallsBackToInstallerLog()
    {
        using var t = new TempDir();
        string install = t.Dir("install");
        string json = System.Text.Json.JsonSerializer.Serialize(new { files = new[] { Path.Combine(install, "A.dll"), @"C:\Başka\B.dll" } });
        File.WriteAllText(Path.Combine(install, "install.log.json"), json);
        Assert.Equal(["A.dll"], UpdateService.PreviousFiles(install));
    }
}

public class MenuCatalogV1Tests
{
    [Fact]
    public void Catalog_HasNewPages()
    {
        foreach (var key in new[] { "favorites", "archive", "convert", "split", "colors" })
            Assert.NotNull(MenuCatalog.Find(key));
    }
}
