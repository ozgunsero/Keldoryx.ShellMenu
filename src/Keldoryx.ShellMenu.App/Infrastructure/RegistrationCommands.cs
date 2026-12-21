using System.IO;
using Keldoryx.ShellMenu.Core;
using Keldoryx.ShellMenu.Core.Registration;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// Kurulum paketinin çağırdığı pencere açmayan komutlar:
/// <c>--register [--classic]</c> menüyü bu kurulum klasörüne kaydeder,
/// <c>--unregister [--release]</c> kaydı kaldırır (--release: klasörün silinebilmesi için kilitli DLL'i taşır
/// ve imza sertifikasına verilen güveni geri alır).
/// Sparse paket varsa ve sertifika güvenilir değilse --register bir kez yönetici onayı (UAC) ister;
/// reddedilirse menü klasik moda kaydolur.
/// Sonuç %LOCALAPPDATA%\Keldoryx\ShellMenu\logs\registration.log dosyasına yazılır.
/// Çıkış kodu: 0 başarılı, 1 hata.
/// </summary>
public static class RegistrationCommands
{
    public static bool IsRequested(string[] args)
        => args.Any(a => a.Equals("--register", StringComparison.OrdinalIgnoreCase)
                      || a.Equals("--unregister", StringComparison.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        bool Has(string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        var installDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

        try
        {
            if (Has("--unregister"))
            {
                // --release yalnızca kaldırıcıdan gelir: imza sertifikasına verilen güven de geri alınır.
                ShellRegistration.Default.Unregister(installDir, releaseInstallDir: Has("--release"), removeTrust: Has("--release"));
                if (Has("--release")) Core.Menu.ShellMenuConfig.Default.Remove();
                Log($"Kayıt kaldırıldı: {installDir}");
                return 0;
            }

            // Menü düzeni önce yazılsın: klasik kayıt alt menü değerini buna göre ekler.
            MenuSync.TryApply(AppHost.Settings);
            var result = ShellRegistration.Default.Register(installDir, trySparse: !Has("--classic"));
            Log(result.Mode == RegistrationMode.Sparse
                ? $"Kaydedildi (Windows 11 üst menü, sparse paket): {installDir}"
                : $"Kaydedildi (klasik menü): {installDir}" +
                  (result.SparseError is null ? "" : $" — sparse paket kurulamadı: {result.SparseError}"));
            return 0;
        }
        catch (Exception ex)
        {
            Log("HATA: " + ex);
            return 1;
        }
    }

    private static void Log(string message)
    {
        try
        {
            var file = Path.Combine(AppPaths.Default.EnsureDir(Path.Combine(AppPaths.Default.Root, "logs")), "registration.log");
            File.AppendAllText(file, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
