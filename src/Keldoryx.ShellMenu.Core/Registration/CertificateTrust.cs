using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Keldoryx.ShellMenu.Core.Interop;

namespace Keldoryx.ShellMenu.Core.Registration;

/// <summary>Sparse paketin imza sertifikasına makine düzeyinde güven (gerçekte UAC + TrustedPeople; testte sahte).</summary>
public interface ICertificateTrust
{
    bool IsTrusted();

    /// <summary>Güvenilir değilse güven ekler (yönetici onayı ister). Sonunda güvenilirse true.</summary>
    bool EnsureTrusted(string installDir);

    /// <summary>Güveni kaldırır (gerekirse yönetici onayı ister). Hata fırlatmaz.</summary>
    void Untrust();
}

/// <summary>
/// Keldoryx imza sertifikası. Yalnızca parmak izi <see cref="Thumbprint"/> olan sertifika
/// LocalMachine\TrustedPeople deposuna eklenebilir/kaldırılabilir: yükseltilmiş yardımcı başka bir
/// sertifikayla çağrılsa bile reddeder. scripts/package-release.ps1 de sparse paketi yalnızca bu
/// sertifikayla imzalanmışsa pakete koyar. Sertifika değişirse bu sabit güncellenmelidir.
/// </summary>
public static class KeldoryxCertificate
{
    public const string Thumbprint = "F5AB23A6B0BEA5ADBA9CF2C235B231A4C003903E";
    public const string CerFile = "Keldoryx.ShellMenu.Dev.cer";
    public const string TrustArg = "--trust-cert";
    public const string UntrustArg = "--untrust-cert";

    /// <summary>Makine deposunda (TrustedPeople) var mı?</summary>
    public static bool IsInMachineStore()
    {
        try
        {
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, Thumbprint, validOnly: false);
            bool any = found.Count > 0;
            foreach (var c in found) c.Dispose();
            foreach (var c in store.Certificates) c.Dispose();
            return any;
        }
        catch (CryptographicException) { return false; }
    }

    /// <summary>.cer dosyasını yükler; parmak izi eşleşmezse veya özel anahtar içeriyorsa hata metni döner.</summary>
    public static string? Validate(string cerPath, out X509Certificate2? certificate)
    {
        certificate = null;
        if (!File.Exists(cerPath)) return $"Sertifika dosyası yok: {cerPath}";
        X509Certificate2 cert;
        try { cert = X509CertificateLoader.LoadCertificateFromFile(cerPath); }
        catch (CryptographicException ex) { return $"Sertifika okunamadı: {ex.Message}"; }

        if (!string.Equals(cert.Thumbprint, Thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            cert.Dispose();
            return "Sertifika Keldoryx imza sertifikası değil; reddedildi.";
        }
        if (cert.HasPrivateKey)
        {
            cert.Dispose();
            return "Sertifika özel anahtar içeriyor; reddedildi.";
        }
        certificate = cert;
        return null;
    }
}

/// <summary>Güveni yükseltilmiş yardımcıyı (UAC) çalıştırarak yönetir.</summary>
public sealed class ElevatedCertificateTrust(string elevatedExePath) : ICertificateTrust
{
    public static ElevatedCertificateTrust ForCurrentApp()
        => new(Path.Combine(AppContext.BaseDirectory, "Keldoryx.ShellMenu.Elevated.exe"));

    /// <summary>Son işlemin açıklaması (günlük için).</summary>
    public string? LastMessage { get; private set; }

    public bool IsTrusted() => KeldoryxCertificate.IsInMachineStore();

    public bool EnsureTrusted(string installDir)
    {
        if (IsTrusted()) return true;
        var cer = Path.Combine(installDir, KeldoryxCertificate.CerFile);
        var error = KeldoryxCertificate.Validate(cer, out var cert);
        cert?.Dispose();
        if (error is not null) { LastMessage = error; return false; }

        RunElevated($"{KeldoryxCertificate.TrustArg} \"{cer}\"");
        return IsTrusted();
    }

    public void Untrust()
    {
        if (IsTrusted()) RunElevated(KeldoryxCertificate.UntrustArg);
    }

    private void RunElevated(string arguments)
    {
        if (!File.Exists(elevatedExePath)) { LastMessage = $"Yükseltilmiş yardımcı yok: {elevatedExePath}"; return; }
        var psi = new ProcessStartInfo(elevatedExePath, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi);
            if (p is null) { LastMessage = "Yardımcı başlatılamadı."; return; }
            if (!p.WaitForExit(TimeSpan.FromMinutes(2))) { LastMessage = "Yardımcı zaman aşımına uğradı."; return; }
            LastMessage = p.ExitCode == 0 ? null : $"Yardımcı çıkış kodu {p.ExitCode}.";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == NativeMethods.ERROR_CANCELLED)
        {
            LastMessage = "Yönetici onayı verilmedi.";
        }
        catch (Win32Exception ex)
        {
            LastMessage = ex.Message;
        }
    }
}

/// <summary>Yükseltilmiş yardımcı tarafı: <c>--trust-cert &lt;dosya&gt;</c> / <c>--untrust-cert</c>.</summary>
public static class CertificateTrustHost
{
    public static bool IsRequested(string[] args)
        => args.Length > 0 && (args[0] == KeldoryxCertificate.TrustArg || args[0] == KeldoryxCertificate.UntrustArg);

    /// <returns>0 başarılı, 1 hata, 2 geçersiz argüman.</returns>
    public static int Run(string[] args)
    {
        try
        {
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);

            if (args[0] == KeldoryxCertificate.UntrustArg)
            {
                foreach (var c in store.Certificates.Find(X509FindType.FindByThumbprint, KeldoryxCertificate.Thumbprint, false))
                {
                    store.Remove(c);
                    c.Dispose();
                }
                return 0;
            }

            if (args.Length < 2) return 2;
            if (KeldoryxCertificate.Validate(args[1], out var cert) is not null) return 1;
            using (cert) store.Add(cert!);
            return 0;
        }
        catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException)
        {
            return 1;
        }
    }
}
