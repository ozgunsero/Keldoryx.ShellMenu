using System.Diagnostics;
using Keldoryx.ShellMenu.Core.Interop;
using Microsoft.Win32;

namespace Keldoryx.ShellMenu.Core.Registration;

/// <summary>Kayıt modu: Classic = HKCU COM + fiiller, Sparse = Windows 11 üst menü (MSIX sparse paket).</summary>
public enum RegistrationMode { None, Classic, Sparse }

/// <summary>Kayıt sonucu.</summary>
public sealed record RegistrationResult(RegistrationMode Mode, string? SparseError);

/// <summary>Sparse paketi kuran/kaldıran işlemler (gerçekte PowerShell Appx; testte sahte).</summary>
public interface ISparsePackageManager
{
    /// <summary>Paketi dış konumla kaydeder. Başarısızsa hata metnini döner.</summary>
    string? Add(string msixPath, string externalLocation);
    void Remove(string packageName);
}

/// <summary>
/// "Özel Özellikler" bağlam menüsü girdisinin kaydı. scripts/register.ps1 ve unregister.ps1
/// ile aynı anahtarları yazar; kurulum paketi uygulamayı <c>--register</c> / <c>--unregister</c>
/// ile çağırarak bunu kullanır. Yönetici gerekmez (yalnızca HKCU ve kullanıcı paketi).
/// </summary>
/// <remarks>
/// Sparse paket (kurulum klasöründe <see cref="SparsePackageFile"/>) varsa ve imzası bu
/// makinede güvenilirse girdi Windows 11'in yeni menüsünde üst seviyede görünür; aksi halde
/// klasik kayda düşülür ("Daha fazla seçenek göster" menüsü).
/// </remarks>
public sealed class ShellRegistration
{
    public const string Clsid = "{7394CFC1-E3FC-4FD6-9153-F281A3186D9A}";
    public const string VerbName = "KeldoryxShellMenu";
    public const string PackageName = "SeroTeknoloji.Keldoryx.ShellMenu";
    public const string SparsePackageFile = "Keldoryx.ShellMenu.Sparse.msix";
    public const string ShellExtDll = "Keldoryx.ShellMenu.ShellExt.dll";
    public const string StateKeyPath = @"Software\Keldoryx\ShellMenu\Install";
    public static readonly string[] VerbTargets = ["*", "Directory", @"Directory\Background", "Drive"];

    private readonly RegistryKey _root;
    private readonly string _classesPath;
    private readonly string _statePath;
    private readonly ISparsePackageManager _sparse;
    private readonly ICertificateTrust? _trust;

    /// <param name="root">Kayıt kökü (gerçekte HKCU).</param>
    /// <param name="classesPath">Sınıflar yolu (gerçekte Software\Classes).</param>
    /// <param name="statePath">Durum anahtarı (gerçekte <see cref="StateKeyPath"/>).</param>
    /// <param name="trust">Sparse paketten önce imza sertifikasına güven sağlayan adım (null: atlanır).</param>
    public ShellRegistration(RegistryKey root, string classesPath, string statePath, ISparsePackageManager sparse,
        ICertificateTrust? trust = null)
    {
        _trust = trust;
        _root = root;
        _classesPath = classesPath;
        _statePath = statePath;
        _sparse = sparse;
    }

    public static ShellRegistration Default { get; } = new(
        Registry.CurrentUser, @"Software\Classes", StateKeyPath, new PowerShellSparsePackageManager(), ElevatedCertificateTrust.ForCurrentApp());

    /// <summary>Menüyü <paramref name="installDir"/> içindeki DLL'e kaydeder (önceki kaydı temizleyerek).</summary>
    public RegistrationResult Register(string installDir, bool trySparse = true)
    {
        installDir = Path.GetFullPath(installDir);
        var dll = Path.Combine(installDir, ShellExtDll);
        if (!File.Exists(dll)) throw new FileNotFoundException("Menü eklentisi bulunamadı.", dll);

        RemoveRegistrations();

        var mode = RegistrationMode.Classic;
        string? sparseError = null;
        var msix = Path.Combine(installDir, SparsePackageFile);
        if (trySparse && File.Exists(msix))
        {
            // İmza güvenilir değilse paket kurulamaz: önce (gerekirse UAC ile) güven eklenir.
            if (_trust is not null && !_trust.EnsureTrusted(installDir))
                sparseError = "İmza sertifikası bu bilgisayarda güvenilir değil" +
                    (_trust is ElevatedCertificateTrust { LastMessage: { } m } ? $": {m}" : ".");
            else
                sparseError = _sparse.Add(msix, installDir);
            if (sparseError is null) mode = RegistrationMode.Sparse;
        }

        RegisterComClass(dll);
        // Sparse paket bildirimi sürücüleri kapsamaz: sürücü kökleri her zaman klasik fiil ile.
        foreach (var target in mode == RegistrationMode.Sparse ? ["Drive"] : VerbTargets)
            RegisterVerb(target);

        using (var state = _root.CreateSubKey(_statePath))
        {
            state.SetValue("InstallDir", installDir);
            state.SetValue("Mode", mode.ToString());
            if (mode == RegistrationMode.Sparse) state.SetValue("PackageName", PackageName);
            else state.DeleteValue("PackageName", throwOnMissingValue: false);
        }

        NotifyShell();
        return new RegistrationResult(mode, sparseError);
    }

    /// <summary>
    /// Kaydı kaldırır. <paramref name="releaseInstallDir"/> ise kurulum klasörünün silinebilmesi için
    /// Explorer'ın kilitli tuttuğu DLL ve güncellemeden kalan eski dosyalar geçici klasöre taşınır.
    /// <paramref name="removeTrust"/> ise imza sertifikasına verilen güven de kaldırılır (kaldırma sırasında).
    /// </summary>
    public void Unregister(string? installDir, bool releaseInstallDir, string? trashDir = null, bool removeTrust = false)
    {
        installDir ??= CurrentInstallDir();
        RemoveRegistrations();
        if (removeTrust) _trust?.Untrust();
        _root.DeleteSubKeyTree(_statePath, throwOnMissingSubKey: false);
        NotifyShell();

        if (releaseInstallDir && installDir is not null && Directory.Exists(installDir))
            ReleaseLockedFiles(installDir, trashDir ?? Path.Combine(AppPaths.Default.TempDir, "trash"));
    }

    public RegistrationMode CurrentMode()
    {
        using var state = _root.OpenSubKey(_statePath);
        return Enum.TryParse<RegistrationMode>(state?.GetValue("Mode") as string, out var m) ? m : RegistrationMode.None;
    }

    public string? CurrentInstallDir()
    {
        using var state = _root.OpenSubKey(_statePath);
        return state?.GetValue("InstallDir") as string;
    }

    /// <summary>Kayıt sonrası kalıntı listesi (boşsa temiz).</summary>
    public IReadOnlyList<string> FindLeftovers()
    {
        var left = new List<string>();
        if (KeyExists($@"{_classesPath}\CLSID\{Clsid}")) left.Add($@"{_classesPath}\CLSID\{Clsid}");
        foreach (var t in VerbTargets)
            if (KeyExists($@"{_classesPath}\{t}\shell\{VerbName}")) left.Add($@"{_classesPath}\{t}\shell\{VerbName}");
        return left;
    }

    private void RemoveRegistrations()
    {
        _sparse.Remove(PackageName);
        foreach (var t in VerbTargets)
            _root.DeleteSubKeyTree($@"{_classesPath}\{t}\shell\{VerbName}", throwOnMissingSubKey: false);
        _root.DeleteSubKeyTree($@"{_classesPath}\CLSID\{Clsid}", throwOnMissingSubKey: false);
    }

    private void RegisterComClass(string dll)
    {
        using (var k = _root.CreateSubKey($@"{_classesPath}\CLSID\{Clsid}"))
            k.SetValue("", "Keldoryx Shell Menu - Özel Özellikler");
        using (var k = _root.CreateSubKey($@"{_classesPath}\CLSID\{Clsid}\InprocServer32"))
        {
            k.SetValue("", dll);
            k.SetValue("ThreadingModel", "Apartment");
        }
    }

    private void RegisterVerb(string target)
    {
        using var k = _root.CreateSubKey($@"{_classesPath}\{target}\shell\{VerbName}");
        k.SetValue("ExplorerCommandHandler", Clsid);
        k.SetValue("MultiSelectModel", "Player");   // 15 öğe sınırını kaldırır
        k.SetValue("Position", "Middle");
        // Menü özelleştirmesi alt menü istiyorsa klasik menüde de alt komutlar sorulsun.
        if (new Menu.ShellMenuConfig(_root, Menu.ShellMenuConfig.KeyPath, _classesPath).IsSubmenuEnabled())
            k.SetValue("SubCommands", "");
    }

    private bool KeyExists(string path)
    {
        using var k = _root.OpenSubKey(path);
        return k is not null;
    }

    private void NotifyShell()
    {
        if (ReferenceEquals(_root, Registry.CurrentUser))
            NativeMethods.SHChangeNotifyPtr(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, 0, 0);
    }

    /// <summary>
    /// Yüklü (kilitli) bir DLL silinemez ama aynı birimde taşınabilir. Kurulum klasörünü
    /// boşaltmak için menü DLL'i ve güncelleme kalıntıları geçici klasöre taşınır;
    /// taşınamayanlar yerinde bırakılır (kaldırıcı raporlar).
    /// </summary>
    public static IReadOnlyList<string> ReleaseLockedFiles(string installDir, string trashDir)
    {
        var moved = new List<string>();
        var candidates = new List<string> { Path.Combine(installDir, ShellExtDll) };
        candidates.AddRange(Directory.EnumerateFiles(installDir, "*" + Updates.UpdateService.OldFileMarker + "*", SearchOption.AllDirectories));

        foreach (var file in candidates.Where(File.Exists))
        {
            try
            {
                File.Delete(file);
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

            try
            {
                var target = Path.Combine(trashDir, Guid.NewGuid().ToString("N"), Path.GetFileName(file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target);
                moved.Add(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return moved;
    }
}

/// <summary>Sparse paketi Windows PowerShell'in Appx modülüyle kurar/kaldırır.</summary>
public sealed class PowerShellSparsePackageManager : ISparsePackageManager
{
    public string? Add(string msixPath, string externalLocation)
    {
        var (code, output) = Run($"Add-AppxPackage -Path {Quote(msixPath)} -ExternalLocation {Quote(externalLocation)} -ErrorAction Stop");
        return code == 0 ? null : (string.IsNullOrWhiteSpace(output) ? $"Add-AppxPackage çıkış kodu {code}" : output.Trim());
    }

    public void Remove(string packageName)
        => Run($"Get-AppxPackage -Name {Quote(packageName)} | Remove-AppxPackage -ErrorAction SilentlyContinue");

    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

    private static (int Code, string Output) Run(string script)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     "$ErrorActionPreference='Stop'; try { " + script + " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }" })
            psi.ArgumentList.Add(a);

        try
        {
            using var p = Process.Start(psi)!;
            var stderr = p.StandardError.ReadToEndAsync();
            var stdout = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromMinutes(2)))
            {
                try { p.Kill(true); } catch (InvalidOperationException) { }
                return (-1, "PowerShell zaman aşımı.");
            }
            return (p.ExitCode, stderr.Result + stdout.Result);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, ex.Message);
        }
    }
}
