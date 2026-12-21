using Keldoryx.ShellMenu.Core.Registration;
using Keldoryx.ShellMenu.Core.Updates;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.Core.Tests;

/// <summary>
/// Gerçek menü anahtarlarına dokunulmaz: sınıflar ve durum HKCU\Software\KeldoryxTests\&lt;guid&gt;
/// altına yazılır, test sonunda silinir. Sparse paket işlemleri sahtedir.
/// </summary>
public sealed class ShellRegistrationTests : IDisposable
{
    private readonly string _base = $@"Software\KeldoryxTests\{Guid.NewGuid():N}";
    private readonly FakeSparse _sparse = new();
    private readonly TempDir _dir = new();
    private readonly ShellRegistration _reg;

    public ShellRegistrationTests()
    {
        _reg = new ShellRegistration(Registry.CurrentUser, _base + @"\Classes", _base + @"\State", _sparse);
        _dir.File(ShellRegistration.ShellExtDll, "dll");
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_base, throwOnMissingSubKey: false);
        try { Registry.CurrentUser.DeleteSubKey(@"Software\KeldoryxTests", throwOnMissingSubKey: false); }
        catch (InvalidOperationException) { }   // başka bir test hâlâ kullanıyor (boş değil)
        _dir.Dispose();
    }

    private sealed class FakeSparse : ISparsePackageManager
    {
        public string? AddError { get; set; }
        public List<string> Calls { get; } = [];
        public string? Add(string msixPath, string externalLocation) { Calls.Add($"add {Path.GetFileName(msixPath)}"); return AddError; }
        public void Remove(string packageName) => Calls.Add($"remove {packageName}");
    }

    private string? Value(string subKey, string name = "")
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"{_base}\{subKey}");
        return k?.GetValue(name) as string;
    }

    [Fact]
    public void Classic_WritesComClassAndAllVerbs()
    {
        var result = _reg.Register(_dir.Path);

        Assert.Equal(RegistrationMode.Classic, result.Mode);
        Assert.Equal(Path.Combine(_dir.Path, ShellRegistration.ShellExtDll),
            Value($@"Classes\CLSID\{ShellRegistration.Clsid}\InprocServer32"));
        Assert.Equal("Apartment", Value($@"Classes\CLSID\{ShellRegistration.Clsid}\InprocServer32", "ThreadingModel"));
        foreach (var t in ShellRegistration.VerbTargets)
            Assert.Equal(ShellRegistration.Clsid, Value($@"Classes\{t}\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
        Assert.Equal(RegistrationMode.Classic, _reg.CurrentMode());
        Assert.Equal(Path.GetFullPath(_dir.Path), _reg.CurrentInstallDir());
        Assert.DoesNotContain(_sparse.Calls, c => c.StartsWith("add"));   // msix yok: denenmez
    }

    [Fact]
    public void Sparse_WhenPackageInstalls_OnlyDriveVerbIsClassic()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");

        var result = _reg.Register(_dir.Path);

        Assert.Equal(RegistrationMode.Sparse, result.Mode);
        Assert.NotNull(Value($@"Classes\Drive\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
        Assert.Null(Value($@"Classes\*\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
        Assert.Null(Value($@"Classes\Directory\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
        Assert.NotNull(Value($@"Classes\CLSID\{ShellRegistration.Clsid}\InprocServer32"));
        Assert.Equal(RegistrationMode.Sparse, _reg.CurrentMode());
    }

    [Fact]
    public void Sparse_WhenPackageFails_FallsBackToClassic()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");
        _sparse.AddError = "0x800B0109 sertifika güvenilir değil";

        var result = _reg.Register(_dir.Path);

        Assert.Equal(RegistrationMode.Classic, result.Mode);
        Assert.Contains("sertifika", result.SparseError);
        Assert.NotNull(Value($@"Classes\*\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
    }

    [Fact]
    public void ClassicSwitch_SkipsSparseEvenIfPackagePresent()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");
        Assert.Equal(RegistrationMode.Classic, _reg.Register(_dir.Path, trySparse: false).Mode);
        Assert.DoesNotContain(_sparse.Calls, c => c.StartsWith("add"));
    }

    [Fact]
    public void Register_MissingDll_Throws()
    {
        using var empty = new TempDir();
        Assert.Throws<FileNotFoundException>(() => _reg.Register(empty.Path));
    }

    [Fact]
    public void Unregister_RemovesEverything()
    {
        _reg.Register(_dir.Path);
        _reg.Unregister(_dir.Path, releaseInstallDir: false);

        Assert.Empty(_reg.FindLeftovers());
        Assert.Equal(RegistrationMode.None, _reg.CurrentMode());
        Assert.Contains($"remove {ShellRegistration.PackageName}", _sparse.Calls);
        Assert.True(File.Exists(Path.Combine(_dir.Path, ShellRegistration.ShellExtDll)));   // dosyalara dokunmaz
    }

    [Fact]
    public void Reregister_ReplacesPreviousMode()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");
        _reg.Register(_dir.Path);
        _reg.Register(_dir.Path, trySparse: false);

        Assert.Equal(RegistrationMode.Classic, _reg.CurrentMode());
        Assert.NotNull(Value($@"Classes\*\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string path, nint file, uint flags);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(nint module);

    [Fact]
    public void ReleaseLockedFiles_MovesLoadedDllOutAndDeletesOldFiles()
    {
        // Explorer'daki gibi yüklü bir DLL: görüntü olarak eşlenir (kod çalışmaz); silinemez ama taşınabilir.
        string dll = Path.Combine(_dir.Path, ShellRegistration.ShellExtDll);
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), dll, overwrite: true);
        string old = _dir.File("Assets\\logo.png" + UpdateService.OldFileMarker + "123");
        string trash = _dir.Combine("trash");

        nint module = LoadLibraryExW(dll, 0, 0x20 /* LOAD_LIBRARY_AS_IMAGE_RESOURCE */);
        Assert.NotEqual(0, module);
        try
        {
            Assert.ThrowsAny<Exception>(() => File.Delete(dll));   // ön koşul: gerçekten kilitli

            var moved = ShellRegistration.ReleaseLockedFiles(_dir.Path, trash);

            Assert.False(File.Exists(dll));
            Assert.False(File.Exists(old));
            Assert.Single(moved);
            Assert.StartsWith(trash, moved[0]);
        }
        finally
        {
            FreeLibrary(module);
        }
    }
    private sealed class FakeTrust(bool grant) : ICertificateTrust
    {
        public bool Trusted { get; private set; }
        public List<string> Calls { get; } = [];
        public bool IsTrusted() => Trusted;
        public bool EnsureTrusted(string installDir) { Calls.Add("ensure"); if (grant) Trusted = true; return Trusted; }
        public void Untrust() { Calls.Add("untrust"); Trusted = false; }
    }

    private ShellRegistration WithTrust(FakeTrust trust)
        => new(Registry.CurrentUser, _base + @"\Classes", _base + @"\State", _sparse, trust);

    [Fact]
    public void Sparse_TrustGranted_AddsPackageAfterTrust()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");
        var trust = new FakeTrust(grant: true);

        var result = WithTrust(trust).Register(_dir.Path);

        Assert.Equal(RegistrationMode.Sparse, result.Mode);
        Assert.Equal(["ensure"], trust.Calls);
        Assert.Contains($"add {ShellRegistration.SparsePackageFile}", _sparse.Calls);
    }

    [Fact]
    public void Sparse_TrustDeclined_FallsBackToClassicWithoutTryingPackage()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");

        var result = WithTrust(new FakeTrust(grant: false)).Register(_dir.Path);

        Assert.Equal(RegistrationMode.Classic, result.Mode);
        Assert.Contains("güvenilir değil", result.SparseError);
        Assert.DoesNotContain(_sparse.Calls, c => c.StartsWith("add"));
        foreach (var t in ShellRegistration.VerbTargets)
            Assert.NotNull(Value($@"Classes\{t}\shell\{ShellRegistration.VerbName}", "ExplorerCommandHandler"));
    }

    [Fact]
    public void Trust_NotRequestedWithoutPackage()
    {
        var trust = new FakeTrust(grant: true);
        WithTrust(trust).Register(_dir.Path);
        Assert.Empty(trust.Calls);   // msix yok: UAC sorulmaz
    }

    [Fact]
    public void Unregister_RemovesTrustOnlyWhenAsked()
    {
        _dir.File(ShellRegistration.SparsePackageFile, "msix");
        var trust = new FakeTrust(grant: true);
        var reg = WithTrust(trust);
        reg.Register(_dir.Path);

        reg.Unregister(_dir.Path, releaseInstallDir: false);
        Assert.DoesNotContain("untrust", trust.Calls);

        reg.Unregister(_dir.Path, releaseInstallDir: false, removeTrust: true);
        Assert.Contains("untrust", trust.Calls);
    }

    [Fact]
    public void CertificateValidate_RejectsForeignOrMissingCertificate()
    {
        Assert.NotNull(KeldoryxCertificate.Validate(Path.Combine(_dir.Path, "yok.cer"), out _));

        using var key = System.Security.Cryptography.RSA.Create(2048);
        var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=Sero Teknoloji Keldoryx Dev", key, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var foreign = req.CreateSelfSigned(DateTimeOffset.Now, DateTimeOffset.Now.AddDays(1));
        var cer = Path.Combine(_dir.Path, "sahte.cer");
        File.WriteAllBytes(cer, foreign.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));

        // Aynı konu adı ama farklı anahtar/parmak izi: reddedilmeli.
        Assert.Contains("reddedildi", KeldoryxCertificate.Validate(cer, out var loaded));
        Assert.Null(loaded);
    }
}
