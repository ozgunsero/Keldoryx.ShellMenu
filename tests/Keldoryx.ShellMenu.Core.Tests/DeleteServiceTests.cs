using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core.Tests;

/// <summary>Tüm silme testleri yalnızca testin kendi geçici klasörü (%TEMP%\KeldoryxTests\...) içinde çalışır.</summary>
public class DeleteServiceTests
{
    private readonly DeleteService _svc = new();

    [Fact]
    public void Delete_RemovesReadOnlyHiddenSystemTree()
    {
        using var t = new TempDir();
        string root = t.Dir("agac");
        string f = t.File(@"agac\alt\derin\dosya.txt");
        File.SetAttributes(f, FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(t.Combine(@"agac\alt"), FileAttributes.Directory | FileAttributes.ReadOnly | FileAttributes.Hidden);

        var r = _svc.Delete([root], new DeleteOptions());

        Assert.Equal(DeleteStatus.Deleted, Assert.Single(r.Items).Status);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Delete_JunctionInsideTree_DoesNotTouchTarget()
    {
        using var t = new TempDir();
        string target = t.Dir("hedef");
        string precious = t.File(@"hedef\onemli.txt", "korunmalı");
        string root = t.Dir("silinecek");
        new LinkService().CreateJunction(t.Combine(@"silinecek\baglanti"), target);

        var r = _svc.Delete([root], new DeleteOptions());

        Assert.True(r.AllSucceeded);
        Assert.False(Directory.Exists(root));
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void Delete_LongPathBeyondMaxPath()
    {
        using var t = new TempDir();
        string top = Path.Combine(t.Path, new string('k', 40));
        string deep = top;
        while (deep.Length < 400) deep = Path.Combine(deep, new string('k', 40));
        Directory.CreateDirectory(PathUtil.ToLongPath(deep));
        string file = PathUtil.ToLongPath(Path.Combine(deep, "uzun.txt"));
        File.WriteAllText(file, "x");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        var r = _svc.Delete([top], new DeleteOptions());

        Assert.True(r.AllSucceeded, string.Join("; ", r.Items.Select(i => i.Error)));
        Assert.False(Directory.Exists(PathUtil.ToLongPath(top)));
    }

    [Fact]
    public void Analyze_ReportsLockedFileAndLocker_AndDeleteFails()
    {
        using var t = new TempDir();
        string f = t.File("kilitli.txt");
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var a = Assert.Single(_svc.Analyze([f]));
            Assert.Equal(1, a.LockedFileCount);
            Assert.Contains(a.Lockers, l => l.IsCurrentProcess);

            var item = Assert.Single(_svc.Delete([f], new DeleteOptions()).Items);
            Assert.Equal(DeleteStatus.Failed, item.Status);
            Assert.False(item.AccessDenied);
        }
        Assert.True(_svc.Delete([f], new DeleteOptions()).AllSucceeded);
    }

    [Fact]
    public void Analyze_CountsFilesAndBytes()
    {
        using var t = new TempDir();
        t.File(@"d\a.txt", "12345");
        t.File(@"d\e\b.txt", "123");
        var a = Assert.Single(_svc.Analyze([t.Combine("d")]));
        Assert.Equal(2, a.FileCount);
        Assert.Equal(1, a.DirectoryCount);
        Assert.Equal(8, a.TotalBytes);
        Assert.Equal(0, a.LockedFileCount);
    }

    [Fact]
    public void Delete_NamesExplorerCannotDelete_TrailingDotSpaceAndReservedName()
    {
        using var t = new TempDir();
        string root = t.Dir("garip");
        // Win32 yolu bu adları kırpar/reddeder; yalnızca \\?\ ile oluşturulabilir ve silinebilir.
        string dotFile = PathUtil.ToLongPath(Path.Combine(root, "dosya.")) ;
        string spaceDir = PathUtil.ToLongPath(Path.Combine(root, "klasör ")) ;
        string reserved = PathUtil.ToLongPath(Path.Combine(root, "aux"));
        File.WriteAllText(dotFile, "x");
        Directory.CreateDirectory(spaceDir);
        File.WriteAllText(Path.Combine(spaceDir, "içerik.txt"), "x");
        File.WriteAllText(reserved, "x");
        Assert.True(File.Exists(dotFile) && Directory.Exists(spaceDir) && File.Exists(reserved));

        // Tek tek (Explorer seçimi gibi) sil
        var r = _svc.Delete([PathUtil.StripLongPrefix(dotFile), PathUtil.StripLongPrefix(spaceDir), PathUtil.StripLongPrefix(reserved)], new DeleteOptions());

        Assert.True(r.AllSucceeded, string.Join("; ", r.Items.Select(i => i.Error)));
        Assert.All(r.Items, i => Assert.Equal(DeleteStatus.Deleted, i.Status));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void Delete_MissingPath_ReportsNotFound()
    {
        using var t = new TempDir();
        var r = _svc.Delete([t.Combine("yok")], new DeleteOptions());
        Assert.Equal(DeleteStatus.NotFound, Assert.Single(r.Items).Status);
    }
}
