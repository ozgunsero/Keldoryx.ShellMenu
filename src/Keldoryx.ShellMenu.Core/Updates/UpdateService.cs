using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keldoryx.ShellMenu.Core.Updates;

/// <summary>GitHub Releases API yanıtının kullanılan alanları.</summary>
public sealed class GitHubRelease
{
    public string TagName { get; set; } = "";
    public string? Name { get; set; }
    public string? Body { get; set; }
    public string? HtmlUrl { get; set; }
    public bool Draft { get; set; }
    public bool Prerelease { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public List<GitHubAsset> Assets { get; set; } = [];
}

public sealed class GitHubAsset
{
    public string Name { get; set; } = "";
    public string BrowserDownloadUrl { get; set; } = "";
    public long Size { get; set; }
    /// <summary>GitHub'ın hesapladığı özet, ör. "sha256:ab12…" (eski sürümlerde boş olabilir).</summary>
    public string? Digest { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(GitHubRelease))]
[JsonSerializable(typeof(List<GitHubRelease>))]
internal partial class GitHubJsonContext : JsonSerializerContext;

/// <summary>Kurulu sürümden yeni bir sürüm bulundu.</summary>
public sealed record UpdateInfo(Version Current, Version Latest, GitHubRelease Release, GitHubAsset Package)
{
    public string LatestText => Release.TagName.TrimStart('v', 'V');
    public string? Notes => Release.Body;
}

/// <summary>
/// GitHub Releases tabanlı güncelleme: denetleme, indirme (SHA-256 doğrulamalı), paketi açma ve kurulum klasörüne uygulama.
/// Sürüm paketi "Keldoryx.ShellMenu-&lt;sürüm&gt;-win-x64.zip" adlı bir release varlığıdır; özet GitHub'ın varlık
/// özetinden ya da "&lt;zip&gt;.sha256" yan dosyasından alınır. Özeti doğrulanamayan paket asla kurulmaz.
/// </summary>
public sealed class UpdateService
{
    public const string DefaultRepository = "ozgunsero/Keldoryx.ShellMenu";
    public const string PackageSuffix = "-win-x64.zip";

    /// <summary>Paketin içinde bulunması gereken dosyalar; eksikse paket reddedilir.</summary>
    public static readonly string[] RequiredFiles =
        ["Keldoryx.ShellMenu.App.exe", "Keldoryx.ShellMenu.Core.dll", "Keldoryx.ShellMenu.Elevated.exe", "Keldoryx.ShellMenu.ShellExt.dll"];

    /// <summary>Kilitli dosyaların bir kenara alındığı ad soneki (Explorer'ın yüklediği DLL gibi).</summary>
    public const string OldFileMarker = ".keldoryx-old";

    private readonly HttpClient _http;

    public UpdateService(HttpClient http, string repository = DefaultRepository)
    {
        if (!IsValidRepository(repository)) throw new ArgumentException($"Geçersiz depo adı: {repository} (beklenen: sahip/depo)", nameof(repository));
        _http = http;
        Repository = repository;
    }

    public string Repository { get; }

    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Keldoryx-ShellMenu-Updater", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return http;
    }

    public static bool IsValidRepository(string? repo)
    {
        if (string.IsNullOrWhiteSpace(repo)) return false;
        var parts = repo.Split('/');
        return parts.Length == 2 && parts.All(p => p.Length > 0 && p.Trim('.').Length > 0 &&
                                              p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
    }

    /// <summary>Kurulu sürümü döndürür (derleme sürümü, ör. 1.0.0).</summary>
    public static Version CurrentVersion(System.Reflection.Assembly? assembly = null)
        => Normalize((assembly ?? typeof(UpdateService).Assembly).GetName().Version ?? new Version(0, 0, 0));

    /// <summary>"v1.2.3", "1.2", "v1.2.3-beta.1" gibi etiketlerden sürüm çıkarır.</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var s = tag.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s.Contains('.') ? s : s + ".0", out var v)) return false;
        version = Normalize(v);
        return true;
    }

    /// <summary>Üç parçaya indirger; dördüncü parça (ör. 1.5.0.1) yalnız sıfır değilse korunur.</summary>
    private static Version Normalize(Version v) => v.Revision > 0
        ? new(v.Major, v.Minor, Math.Max(v.Build, 0), v.Revision)
        : new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>Release içinden Windows x64 paketini seçer.</summary>
    public static GitHubAsset? SelectPackage(GitHubRelease release)
        => release.Assets.FirstOrDefault(a => a.Name.EndsWith(PackageSuffix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// En yeni yayımlanmış sürümü denetler. Daha yeni bir sürüm ve uygun paket varsa döndürür, yoksa null.
    /// </summary>
    public async Task<UpdateInfo?> CheckAsync(Version current, bool includePrerelease = false, CancellationToken ct = default)
    {
        var releases = await GetReleasesAsync(includePrerelease, ct).ConfigureAwait(false);
        UpdateInfo? best = null;
        foreach (var r in releases)
        {
            if (r.Draft || (r.Prerelease && !includePrerelease)) continue;
            if (!TryParseVersion(r.TagName, out var v) || v <= current) continue;
            if (SelectPackage(r) is not { } pkg) continue;
            if (best is null || v > best.Latest) best = new UpdateInfo(current, v, r, pkg);
        }
        return best;
    }

    private async Task<List<GitHubRelease>> GetReleasesAsync(bool includePrerelease, CancellationToken ct)
    {
        string url = includePrerelease
            ? $"https://api.github.com/repos/{Repository}/releases?per_page=15"
            : $"https://api.github.com/repos/{Repository}/releases/latest";
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return [];   // henüz yayımlanmış sürüm yok
        if ((int)resp.StatusCode is 403 or 429)
            throw new UpdateException("GitHub istek sınırına ulaşıldı; bir süre sonra yeniden deneyin.");
        if (!resp.IsSuccessStatusCode)
            throw new UpdateException($"GitHub yanıtı: {(int)resp.StatusCode} {resp.ReasonPhrase}");
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        try
        {
            if (includePrerelease)
                return await JsonSerializer.DeserializeAsync(s, GitHubJsonContext.Default.ListGitHubRelease, ct).ConfigureAwait(false) ?? [];
            var one = await JsonSerializer.DeserializeAsync(s, GitHubJsonContext.Default.GitHubRelease, ct).ConfigureAwait(false);
            return one is null ? [] : [one];
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub yanıtı okunamadı.", ex);
        }
    }

    /// <summary>Paketin beklenen SHA-256 özetini bulur: önce GitHub varlık özeti, sonra .sha256 yan dosyası.</summary>
    public async Task<string> ResolveSha256Async(UpdateInfo info, CancellationToken ct = default)
    {
        if (info.Package.Digest is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && IsSha256Hex(d[7..]))
            return d[7..].ToLowerInvariant();

        var sidecar = info.Release.Assets.FirstOrDefault(a => a.Name.Equals(info.Package.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
        if (sidecar is not null)
        {
            var text = await _http.GetStringAsync(sidecar.BrowserDownloadUrl, ct).ConfigureAwait(false);
            var token = text.Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (token is not null && IsSha256Hex(token)) return token.ToLowerInvariant();
        }
        throw new UpdateException("Paketin SHA-256 özeti bulunamadı; güvenlik nedeniyle kurulmayacak.");
    }

    private static bool IsSha256Hex(string s) => s.Length == 64 && s.All(char.IsAsciiHexDigit);

    /// <summary>Paketi indirir ve özetini doğrular. Doğrulanan zip dosyasının yolunu döndürür.</summary>
    public async Task<string> DownloadAsync(UpdateInfo info, string workDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        string expected = await ResolveSha256Async(info, ct).ConfigureAwait(false);
        Directory.CreateDirectory(workDir);
        string zip = Path.Combine(workDir, Path.GetFileName(info.Package.Name));

        using (var resp = await _http.GetAsync(info.Package.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            if (!resp.IsSuccessStatusCode) throw new UpdateException($"İndirme başarısız: {(int)resp.StatusCode} {resp.ReasonPhrase}");
            long total = resp.Content.Headers.ContentLength ?? info.Package.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
            }
        }

        string actual = await Sha256FileAsync(zip, ct).ConfigureAwait(false);
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(zip);
            throw new UpdateException($"İndirilen paketin özeti uyuşmuyor (beklenen {expected[..12]}…, gelen {actual[..12]}…). Paket silindi.");
        }
        progress?.Report(1.0);
        return zip;
    }

    public static async Task<string> Sha256FileAsync(string file, CancellationToken ct = default)
    {
        await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
    }

    /// <summary>Zip'i boş bir hazırlık klasörüne açar ve gerekli dosyaları denetler.</summary>
    public static string ExtractPackage(string zip, string stagingDir)
    {
        if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true);
        Directory.CreateDirectory(stagingDir);
        // ExtractToDirectory, hedef klasörün dışına çıkan girdileri ("..\") reddeder.
        ZipFile.ExtractToDirectory(zip, stagingDir);
        var missing = RequiredFiles.Where(f => !File.Exists(Path.Combine(stagingDir, f))).ToList();
        if (missing.Count > 0) throw new UpdateException("Paket eksik: " + string.Join(", ", missing));
        return stagingDir;
    }

    /// <summary>
    /// Hazırlık klasöründeki dosyaları kurulum klasörüne kopyalar. Kullanımda olan bir dosya (Explorer'ın yüklediği
    /// shell eklentisi gibi) üzerine yazılamazsa yeniden adlandırılıp kenara alınır; yeni sürüm bir sonraki
    /// yüklemede devreye girer, eski kopya <see cref="CleanupOldFiles"/> ile temizlenir.
    /// </summary>
    public static ApplyResult ApplyStaged(string stagingDir, string installDir)
    {
        var result = new ApplyResult();
        stagingDir = Path.GetFullPath(stagingDir);
        installDir = Path.GetFullPath(installDir);
        if (string.Equals(stagingDir.TrimEnd('\\'), installDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("Hazırlık ve kurulum klasörü aynı olamaz.");
        Directory.CreateDirectory(installDir);

        foreach (var src in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(stagingDir, src);
            string dst = Path.Combine(installDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            try
            {
                File.Copy(src, dst, overwrite: true);
                result.Replaced.Add(rel);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string aside = dst + OldFileMarker + DateTime.UtcNow.Ticks;
                File.Move(dst, aside);           // yüklü DLL yeniden adlandırılabilir ama üzerine yazılamaz
                File.Copy(src, dst, overwrite: false);
                result.MovedAside.Add(rel);
            }
        }
        RemoveObsolete(stagingDir, installDir, result);
        return result;
    }

    /// <summary>Kurulum klasöründeki uygulama dosyalarının listesi (bir sonraki güncellemede eskileri bulmak için).</summary>
    public const string FileListName = "app-files.txt";

    /// <summary>Kurulum programına ait olup güncelleme paketinde bulunmayan, asla silinmeyecek dosyalar.</summary>
    public static readonly string[] KeepFiles = ["Uninstall.exe", "install.log.json", "uninstall.ico", "keldoryx.ico", FileListName];

    /// <summary>
    /// Önceki sürümde kurulmuş ama yeni pakette olmayan dosyaları kaldırır. Önceki liste app-files.txt'den,
    /// yoksa kurulum programının install.log.json kaydından okunur; liste hiç yoksa hiçbir şey silinmez.
    /// Yüklü olduğu için silinemeyen dosya kenara alınır ve sonra temizlenir.
    /// </summary>
    public static void RemoveObsolete(string stagingDir, string installDir, ApplyResult result)
    {
        var fresh = Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(stagingDir, f)).ToList();
        var freshSet = new HashSet<string>(fresh, StringComparer.OrdinalIgnoreCase);
        foreach (var rel in PreviousFiles(installDir))
        {
            if (freshSet.Contains(rel) || KeepFiles.Contains(Path.GetFileName(rel), StringComparer.OrdinalIgnoreCase)) continue;
            if (rel.Contains(OldFileMarker, StringComparison.Ordinal)) continue;
            string full = Path.GetFullPath(Path.Combine(installDir, rel));
            if (!full.StartsWith(installDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) continue;
            try
            {
                File.SetAttributes(full, FileAttributes.Normal);
                File.Delete(full);
                result.Removed.Add(rel);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Move(full, full + OldFileMarker + DateTime.UtcNow.Ticks); result.Removed.Add(rel); }
                catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException) { }
            }
        }
        // Boşalan alt klasörleri kaldır.
        foreach (var dir in Directory.EnumerateDirectories(installDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        try { File.WriteAllLines(Path.Combine(installDir, FileListName), fresh); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static IEnumerable<string> PreviousFiles(string installDir)
    {
        string list = Path.Combine(installDir, FileListName);
        if (File.Exists(list)) return File.ReadAllLines(list).Where(l => l.Trim().Length > 0).Select(l => l.Trim());
        string log = Path.Combine(installDir, "install.log.json");
        if (!File.Exists(log)) return [];
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(log));
            if (!doc.RootElement.TryGetProperty("files", out var files)) return [];
            string root = Path.GetFullPath(installDir).TrimEnd('\\') + "\\";
            return files.EnumerateArray().Select(e => e.GetString() ?? "")
                .Where(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                .Select(f => f[root.Length..]).ToList();
        }
        catch (System.Text.Json.JsonException) { return []; }
    }

    /// <summary>Önceki güncellemelerden kalan kenara alınmış dosyaları silmeyi dener (hâlâ yüklü olanlar kalır).</summary>
    public static int CleanupOldFiles(string installDir)
    {
        if (!Directory.Exists(installDir)) return 0;
        int removed = 0;
        foreach (var f in Directory.EnumerateFiles(installDir, "*" + OldFileMarker + "*", SearchOption.AllDirectories))
        {
            try { File.Delete(f); removed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }
}

public sealed class ApplyResult
{
    public List<string> Replaced { get; } = [];
    public List<string> MovedAside { get; } = [];
    public List<string> Removed { get; } = [];
    public bool NeedsExplorerRestart => MovedAside.Any(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
    public UpdateException(string message, Exception inner) : base(message, inner) { }
}
