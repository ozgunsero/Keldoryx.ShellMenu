namespace Keldoryx.ShellMenu.Core.Tests;

public class PathUtilTests
{
    private const string P = @"C:\Klasör Adı\dosya.txt";

    [Theory]
    [InlineData(PathFormat.Windows, @"C:\Klasör Adı\dosya.txt")]
    [InlineData(PathFormat.ForwardSlash, "C:/Klasör Adı/dosya.txt")]
    [InlineData(PathFormat.Quoted, "\"C:\\Klasör Adı\\dosya.txt\"")]
    [InlineData(PathFormat.QuotedForwardSlash, "\"C:/Klasör Adı/dosya.txt\"")]
    [InlineData(PathFormat.LongPath, @"\\?\C:\Klasör Adı\dosya.txt")]
    [InlineData(PathFormat.Escaped, @"C:\\Klasör Adı\\dosya.txt")]
    [InlineData(PathFormat.Wsl, "/mnt/c/Klasör Adı/dosya.txt")]
    [InlineData(PathFormat.FileName, "dosya.txt")]
    public void Format_ProducesExpected(PathFormat format, string expected)
        => Assert.Equal(expected, PathUtil.Format(P, format));

    [Fact]
    public void FileUri_IsEscaped() => Assert.Equal("file:///C:/Klas%C3%B6r%20Ad%C4%B1/dosya.txt", PathUtil.Format(P, PathFormat.FileUri));

    [Fact]
    public void Format_StripsLongPrefixFirst() => Assert.Equal("C:/a/b", PathUtil.Format(@"\\?\C:\a\b", PathFormat.ForwardSlash));

    [Theory]
    [InlineData(@"C:\a", @"\\?\C:\a")]
    [InlineData(@"\\server\share\x", @"\\?\UNC\server\share\x")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\a")]
    public void ToLongPath(string input, string expected) => Assert.Equal(expected, PathUtil.ToLongPath(input));

    [Fact]
    public void StripLongPrefix_Unc() => Assert.Equal(@"\\server\share", PathUtil.StripLongPrefix(@"\\?\UNC\server\share"));

    [Fact]
    public void FormatMany_JoinsWithSeparator()
        => Assert.Equal("\"C:\\a\" \"C:\\b\"", PathUtil.FormatMany([@"C:\a", @"C:\b"], PathFormat.Quoted, " "));

    [Theory]
    [InlineData(@"C:\", true)]
    [InlineData(@"D:", true)]
    [InlineData(@"C:\Windows", false)]
    public void IsDriveRoot(string p, bool expected) => Assert.Equal(expected, PathUtil.IsDriveRoot(p));

    [Theory]
    [InlineData(@"C:\a\dosya.", @"\\?\C:\a\dosya.")]
    [InlineData(@"C:\a\klasör \x", @"\\?\C:\a\klasör \x")]
    [InlineData(@"c:\a\.\b\..\c", @"\\?\C:\a\c")]
    [InlineData(@"\\srv\pay\a.", @"\\?\UNC\srv\pay\a.")]
    public void ToLongPath_PreservesTrailingDotsAndSpaces(string input, string expected)
        => Assert.Equal(expected, PathUtil.ToLongPath(input));

    [Fact]
    public void Normalize_KeepsTrailingDot() => Assert.Equal(@"C:\x\a.", PathUtil.Normalize("\"C:\\x\\a.\""));

    [Fact]
    public void Normalize_TrimsQuotesAndTrailingSlash()
        => Assert.Equal(@"C:\Temp\x", PathUtil.Normalize("\"C:\\Temp\\x\\\""));
}

public class SelectionTests
{
    [Fact]
    public void FromArgs_ReadsSelectionFile_AndDeletesIt()
    {
        using var t = new TempDir();
        string sel = t.File("sel.json", """{"version":1,"source":"explorer","paths":["C:\\Windows","C:\\Windows\\","C:\\Program Files"]}""");
        var s = SelectionPayload.FromArgs(["--selection-file", sel]);
        Assert.Equal([@"C:\Windows", @"C:\Program Files"], s.Paths);
        Assert.Equal("explorer", s.Source);
        Assert.False(File.Exists(sel));
    }

    [Fact]
    public void FromArgs_AcceptsPlainPaths() => Assert.Equal([@"C:\Windows"], SelectionPayload.FromArgs([@"C:\Windows"]).Paths);
}
