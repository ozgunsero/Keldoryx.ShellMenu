using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Keldoryx.ShellMenu.Core.Updates;

namespace Keldoryx.ShellMenu.Core.Tests;

/// <summary>Ağ kullanılmaz: GitHub yanıtları sahte bir HttpMessageHandler ile verilir.</summary>
public sealed class UpdateServiceTests
{
    private const string Repo = "ozgunsero/Keldoryx.ShellMenu";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } = [];
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.ToString();
            Requests.Add(url);
            return Task.FromResult(Routes.TryGetValue(url, out var f) ? f() : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };

    private static string ReleaseJson(string tag, string? digest = null, bool prerelease = false, bool withSidecar = false)
    {
        string name = $"Keldoryx.ShellMenu-{tag.TrimStart('v')}-win-x64.zip";
        string d = digest is null ? "null" : $"\"{digest}\"";
        string sidecar = withSidecar
            ? $$""", { "name": "{{name}}.sha256", "browser_download_url": "https://dl.test/{{name}}.sha256", "size": 100 }"""
            : "";
        return $$"""
        { "tag_name": "{{tag}}", "name": "Keldoryx {{tag}}", "body": "Notlar", "html_url": "https://github.com/{{Repo}}/releases/tag/{{tag}}",
          "draft": false, "prerelease": {{(prerelease ? "true" : "false")}}, "published_at": "2026-12-21T10:00:00Z",
          "assets": [ { "name": "{{name}}", "browser_download_url": "https://dl.test/{{name}}", "size": 4, "digest": {{d}} }{{sidecar}} ] }
        """;
    }

    private static (UpdateService Svc, FakeHandler H) Create()
    {
        var h = new FakeHandler();
        return (new UpdateService(new HttpClient(h), Repo), h);
    }

    private static byte[] MakePackage(params string[] extraFiles)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var f in UpdateService.RequiredFiles.Concat(extraFiles))
            {
                using var w = new StreamWriter(zip.CreateEntry(f).Open());
                w.Write("new:" + f);
            }
        }
        return ms.ToArray();
    }

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("V2.0", 2, 0, 0)]
    [InlineData("v1.4.0-beta.2", 1, 4, 0)]
    [InlineData("v3", 3, 0, 0)]
    public void TryParseVersion_Parses(string tag, int a, int b, int c)
    {
        Assert.True(UpdateService.TryParseVersion(tag, out var v));
        Assert.Equal(new Version(a, b, c), v);
    }

    [Theory]
    [InlineData("v1.5.0.1", "1.5.0.1")]
    [InlineData("v1.5.0.0", "1.5.0")]
    public void TryParseVersion_KeepsNonZeroRevision(string tag, string expected)
    {
        Assert.True(UpdateService.TryParseVersion(tag, out var v));
        Assert.Equal(Version.Parse(expected), v);
        Assert.True(Version.Parse("1.5.0.1") > Version.Parse("1.5.0"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("vx.y")]
    public void TryParseVersion_RejectsGarbage(string tag) => Assert.False(UpdateService.TryParseVersion(tag, out _));

    [Theory]
    [InlineData("ozgunsero/Keldoryx.ShellMenu", true)]
    [InlineData("a/b", true)]
    [InlineData("noslash", false)]
    [InlineData("a/b/c", false)]
    [InlineData("a/b?x=1", false)]
    [InlineData("../x", false)]
    public void IsValidRepository(string repo, bool ok) => Assert.Equal(ok, UpdateService.IsValidRepository(repo));

    [Fact]
    public async Task Check_FindsNewerRelease()
    {
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => Json(ReleaseJson("v1.1.0", "sha256:" + new string('a', 64)));
        var info = await svc.CheckAsync(new Version(1, 0, 0), ct: Ct);
        Assert.NotNull(info);
        Assert.Equal(new Version(1, 1, 0), info.Latest);
        Assert.Equal("1.1.0", info.LatestText);
        Assert.EndsWith("-win-x64.zip", info.Package.Name);
    }

    [Fact]
    public async Task Check_SameOrOlder_ReturnsNull()
    {
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => Json(ReleaseJson("v1.0.0"));
        Assert.Null(await svc.CheckAsync(new Version(1, 0, 0), ct: Ct));
        Assert.Null(await svc.CheckAsync(new Version(1, 2, 0), ct: Ct));
    }

    [Fact]
    public async Task Check_NoReleasesYet_ReturnsNull()
    {
        var (svc, _) = Create();   // 404
        Assert.Null(await svc.CheckAsync(new Version(1, 0, 0), ct: Ct));
    }

    [Fact]
    public async Task Check_RateLimited_Throws()
    {
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => new HttpResponseMessage(HttpStatusCode.Forbidden);
        await Assert.ThrowsAsync<UpdateException>(() => svc.CheckAsync(new Version(1, 0, 0), ct: Ct));
    }

    [Fact]
    public async Task Check_Prerelease_OnlyWhenOptedIn()
    {
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases?per_page=15"] =
            () => Json($"[{ReleaseJson("v2.0.0-beta.1", prerelease: true)},{ReleaseJson("v1.1.0")}]");
        var info = await svc.CheckAsync(new Version(1, 0, 0), includePrerelease: true, Ct);
        Assert.Equal(new Version(2, 0, 0), info!.Latest);
    }

    [Fact]
    public async Task Download_VerifiesGitHubDigest()
    {
        using var t = new TempDir();
        var pkg = MakePackage();
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] =
            () => Json(ReleaseJson("v1.1.0", "sha256:" + Convert.ToHexStringLower(SHA256.HashData(pkg))));
        h.Routes["https://dl.test/Keldoryx.ShellMenu-1.1.0-win-x64.zip"] = () => Bytes(pkg);

        var info = (await svc.CheckAsync(new Version(1, 0, 0), ct: Ct))!;
        string zip = await svc.DownloadAsync(info, t.Combine("dl"), ct: Ct);
        Assert.Equal(pkg, File.ReadAllBytes(zip));
    }

    [Fact]
    public async Task Download_UsesSidecarWhenNoDigest()
    {
        using var t = new TempDir();
        var pkg = MakePackage();
        var (svc, h) = Create();
        string name = "Keldoryx.ShellMenu-1.1.0-win-x64.zip";
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => Json(ReleaseJson("v1.1.0", withSidecar: true));
        h.Routes[$"https://dl.test/{name}"] = () => Bytes(pkg);
        h.Routes[$"https://dl.test/{name}.sha256"] = () => Json($"{Convert.ToHexStringLower(SHA256.HashData(pkg))}  {name}\n");

        var info = (await svc.CheckAsync(new Version(1, 0, 0), ct: Ct))!;
        Assert.True(File.Exists(await svc.DownloadAsync(info, t.Combine("dl"), ct: Ct)));
    }

    [Fact]
    public async Task Download_DigestMismatch_DeletesAndThrows()
    {
        using var t = new TempDir();
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => Json(ReleaseJson("v1.1.0", "sha256:" + new string('0', 64)));
        h.Routes["https://dl.test/Keldoryx.ShellMenu-1.1.0-win-x64.zip"] = () => Bytes(MakePackage());

        var info = (await svc.CheckAsync(new Version(1, 0, 0), ct: Ct))!;
        await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(info, t.Combine("dl"), ct: Ct));
        Assert.Empty(Directory.GetFiles(t.Combine("dl")));
    }

    [Fact]
    public async Task Download_NoDigestAnywhere_Refuses()
    {
        using var t = new TempDir();
        var (svc, h) = Create();
        h.Routes[$"https://api.github.com/repos/{Repo}/releases/latest"] = () => Json(ReleaseJson("v1.1.0"));
        var info = (await svc.CheckAsync(new Version(1, 0, 0), ct: Ct))!;
        await Assert.ThrowsAsync<UpdateException>(() => svc.DownloadAsync(info, t.Combine("dl"), ct: Ct));
        Assert.DoesNotContain(h.Requests, r => r.EndsWith(".zip"));   // özet yoksa hiç indirilmez
    }

    [Fact]
    public void Extract_RejectsIncompletePackage()
    {
        using var t = new TempDir();
        string zip = t.Combine("bad.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("readme.txt");
        Assert.Throws<UpdateException>(() => UpdateService.ExtractPackage(zip, t.Combine("stage")));
    }

    [Fact]
    public void Extract_RejectsPathTraversal()
    {
        using var t = new TempDir();
        string zip = t.Combine("evil.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("..\\..\\evil.txt");
        Assert.ThrowsAny<IOException>(() => UpdateService.ExtractPackage(zip, t.Combine("stage")));
        Assert.False(File.Exists(t.Combine("..", "evil.txt")));
    }

    [Fact]
    public void ApplyStaged_ReplacesFiles_AndMovesLockedAside()
    {
        using var t = new TempDir();
        string zip = t.Combine("pkg.zip");
        File.WriteAllBytes(zip, MakePackage("Assets\\logo.png"));
        string stage = UpdateService.ExtractPackage(zip, t.Combine("stage"));

        string install = t.Dir("install");
        foreach (var f in UpdateService.RequiredFiles) File.WriteAllText(Path.Combine(install, f), "old");
        string dll = Path.Combine(install, "Keldoryx.ShellMenu.ShellExt.dll");

        ApplyResult result;
        // Explorer'ın yüklediği DLL gibi: yazılamaz ama yeniden adlandırılabilir.
        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            result = UpdateService.ApplyStaged(stage, install);
        }

        foreach (var f in UpdateService.RequiredFiles) Assert.Equal("new:" + f, File.ReadAllText(Path.Combine(install, f)));
        Assert.True(File.Exists(Path.Combine(install, "Assets", "logo.png")));
        Assert.Equal(["Keldoryx.ShellMenu.ShellExt.dll"], result.MovedAside);
        Assert.True(result.NeedsExplorerRestart);
        Assert.Single(Directory.GetFiles(install, "*" + UpdateService.OldFileMarker + "*"));

        Assert.Equal(1, UpdateService.CleanupOldFiles(install));
        Assert.Empty(Directory.GetFiles(install, "*" + UpdateService.OldFileMarker + "*"));
    }

    [Fact]
    public void ApplyStaged_SameDirectory_Throws()
    {
        using var t = new TempDir();
        Assert.Throws<UpdateException>(() => UpdateService.ApplyStaged(t.Path, t.Path + "\\"));
    }
}
