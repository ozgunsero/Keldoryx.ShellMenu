using System.Text;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core.Tests;

public class HashServiceTests
{
    private readonly HashService _svc = new();

    // Resmî test vektörleri (FIPS 180-2 ve BLAKE3 referans uygulaması).
    [Theory]
    [InlineData("", HashAlgorithmKind.Sha256, "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", HashAlgorithmKind.Sha256, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("", HashAlgorithmKind.Blake3, "af1349b9f5f9a1a6a0404dea36dcc9499bcb25c9adc112b7cc9a93cae41f3262")]
    [InlineData("abc", HashAlgorithmKind.Blake3, "6437b3ac38465133ffb63b75273a8db548c558465d79db03fd359c6cd5bd9d85")]
    public async Task Compute_MatchesKnownVectors(string input, HashAlgorithmKind alg, string expected)
    {
        using var t = new TempDir();
        string f = t.File("v.bin", input);
        Assert.Equal(expected, await _svc.ComputeAsync(f, alg, ct: TestContext.Current.CancellationToken));
        Assert.Equal(expected, HashService.ComputeBytes(Encoding.UTF8.GetBytes(input), alg));
    }

    [Theory]
    [InlineData(HashAlgorithmKind.Sha256)]
    [InlineData(HashAlgorithmKind.Blake3)]
    public async Task Streaming_EqualsOneShot_ForMultiBufferFile(HashAlgorithmKind alg)
    {
        using var t = new TempDir();
        var data = new byte[3 * 1024 * 1024 + 12345];
        new Random(42).NextBytes(data);
        string f = t.Combine("big.bin");
        await File.WriteAllBytesAsync(f, data, TestContext.Current.CancellationToken);
        var reports = new List<double>();
        string streamed = await _svc.ComputeAsync(f, alg, new SyncProgress(reports.Add), TestContext.Current.CancellationToken);
        Assert.Equal(HashService.ComputeBytes(data, alg), streamed);
        Assert.Equal(1.0, reports[^1]);
    }

    [Fact]
    public async Task Verify_DetectsOtherAlgorithm()
    {
        using var t = new TempDir();
        string f = t.File("a.txt", "abc");
        var r = await _svc.VerifyAsync(f, "6437B3AC38465133FFB63B75273A8DB548C558465D79DB03FD359C6CD5BD9D85  a.txt",
            HashAlgorithmKind.Sha256, ct: TestContext.Current.CancellationToken);
        Assert.True(r.Match);
        Assert.Equal(HashAlgorithmKind.Blake3, r.MatchedAlgorithm);
    }

    [Fact]
    public async Task Verify_Mismatch()
    {
        using var t = new TempDir();
        string f = t.File("a.txt", "abd");
        var r = await _svc.VerifyAsync(f, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            HashAlgorithmKind.Sha256, ct: TestContext.Current.CancellationToken);
        Assert.False(r.Match);
    }

    [Fact]
    public void ParseChecksumFile_HandlesSha256sumFormats()
    {
        var lines = HashService.ParseChecksumFile(
            "# yorum\r\nba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  a.txt\n" +
            "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855 *bos dosya.bin\ngeçersiz satır\n");
        Assert.Equal(2, lines.Count);
        Assert.Equal("bos dosya.bin", lines[1].FileName);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", lines[1].Hash);
    }

    [Fact]
    public async Task WriteSidecar_RoundTrips()
    {
        using var t = new TempDir();
        string f = t.File("a.txt", "abc");
        string side = await _svc.WriteSidecarAsync(f, HashAlgorithmKind.Blake3, TestContext.Current.CancellationToken);
        Assert.EndsWith(".b3", side);
        var line = Assert.Single(HashService.ParseChecksumFile(File.ReadAllText(side)));
        Assert.Equal("a.txt", line.FileName);
    }

    private sealed class SyncProgress(Action<double> a) : IProgress<double>
    {
        public void Report(double value) => a(value);
    }
}
