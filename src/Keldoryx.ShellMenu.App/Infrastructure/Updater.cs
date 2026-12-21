using System.Net.Http;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Keldoryx.ShellMenu.Core.Updates;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// Uygulama tarafı güncelleme akışı:
/// denetle → indir (SHA-256 doğrulamalı) → %TEMP% altında hazırlık klasörüne aç →
/// hazırlık klasöründeki YENİ App.exe'yi "--apply-update" ile başlat ve kapan →
/// yeni sürüm eski işlemin çıkmasını bekler, dosyaları kurulum klasörüne kopyalar, kurulu uygulamayı yeniden açar.
/// </summary>
public static class Updater
{
    private const string ApplyArg = "--apply-update";
    private const string UpdatedArg = "--updated=";
    private const string ExplorerArg = "--explorer-restart";

    public static Version CurrentVersion { get; } = UpdateService.CurrentVersion(typeof(Updater).Assembly);

    /// <summary>Son denetimde bulunan güncelleme (yoksa null).</summary>
    public static UpdateInfo? Available { get; private set; }

    /// <summary>Bu oturumda başarılı bir denetim yapıldı mı (yapılmadıysa "güncel" denemez).</summary>
    public static bool CheckedThisSession { get; private set; }

    public static event Action? AvailableChanged;

    public static string Repository =>
        UpdateService.IsValidRepository(AppHost.Settings.UpdateRepository) ? AppHost.Settings.UpdateRepository : UpdateService.DefaultRepository;

    public static string InstallDir => AppContext.BaseDirectory;

    private static UpdateService CreateService() => new(UpdateService.CreateHttpClient(), Repository);

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        var info = await CreateService().CheckAsync(CurrentVersion, AppHost.Settings.IncludePrereleases, ct);
        AppHost.Settings.LastUpdateCheck = DateTimeOffset.Now;
        AppHost.SaveSettings();
        Available = info;
        CheckedThisSession = true;
        AvailableChanged?.Invoke();
        return info;
    }

    /// <summary>Açılışta, ayar açıksa ve son denetimin üzerinden bir gün geçtiyse sessizce denetler.</summary>
    public static async Task CheckOnStartupAsync()
    {
        var s = AppHost.Settings;
        if (!s.CheckUpdatesOnStartup) return;
        if (s.LastUpdateCheck is { } last && DateTimeOffset.Now - last < TimeSpan.FromHours(20)) return;
        try
        {
            var info = await CheckAsync();
            if (info is not null && info.LatestText == s.SkippedVersion)
            {
                Available = null;          // kullanıcı bu sürümü atladı: açılışta rahatsız etme
                AvailableChanged?.Invoke();
            }
        }
        catch (Exception ex) when (ex is UpdateException or HttpRequestException or TaskCanceledException or IOException)
        {
            // Çevrimdışı ya da GitHub'a ulaşılamıyor: açılış denetimi sessizce geçilir.
        }
    }

    /// <summary>Paketi indirir, açar ve yeni sürümün uygulayıcısını başlatır. Başarılıysa uygulama kapanır.</summary>
    public static async Task DownloadAndInstallAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct = default)
    {
        string work = Path.Combine(AppHost.Paths.UpdatesDir, info.LatestText);
        string zip = await CreateService().DownloadAsync(info, work, progress, ct);
        string stage = await Task.Run(() => UpdateService.ExtractPackage(zip, Path.Combine(work, "app")), ct);

        var psi = new ProcessStartInfo(Path.Combine(stage, "Keldoryx.ShellMenu.App.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = stage,
        };
        psi.ArgumentList.Add(ApplyArg);
        psi.ArgumentList.Add(InstallDir);
        psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add(info.LatestText);
        Process.Start(psi);
        Application.Current.Shutdown();
    }

    public static bool IsApplyMode(string[] args) => args.Length >= 4 && args[0] == ApplyArg;

    /// <summary>
    /// Hazırlık klasöründen çalışan yeni sürüm: eski işlemin çıkmasını bekler, dosyaları kurulum klasörüne
    /// uygular ve kurulu uygulamayı yeniden başlatır. Pencere açmaz; yalnızca hata olursa ileti gösterir.
    /// </summary>
    public static int RunApplyMode(string[] args)
    {
        string installDir = args[1];
        string version = args[3];
        try
        {
            if (int.TryParse(args[2], out int pid))
            {
                try
                {
                    using var old = Process.GetProcessById(pid);
                    if (!old.WaitForExit(30_000))
                        throw new UpdateException("Önceki Keldoryx penceresi kapanmadı; güncelleme uygulanamadı.");
                }
                catch (ArgumentException) { /* zaten kapanmış */ }
            }

            var result = UpdateService.ApplyStaged(AppContext.BaseDirectory, installDir);

            var psi = new ProcessStartInfo(Path.Combine(installDir, "Keldoryx.ShellMenu.App.exe")) { UseShellExecute = false, WorkingDirectory = installDir };
            psi.ArgumentList.Add(UpdatedArg + version);
            if (result.NeedsExplorerRestart) psi.ArgumentList.Add(ExplorerArg);
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(Core.Localization.Loc.T("Güncelleme uygulanamadı:") + $"\n{ex.Message}\n\n" +
                Core.Localization.Loc.T("Kurulu sürüm değiştirilmeden bırakıldıysa yeniden deneyebilirsiniz."),
                Core.Localization.Loc.T("Keldoryx — güncelleme"), MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    /// <summary>Güncellemeden sonraki ilk açılışta gösterilecek ileti (yoksa null).</summary>
    public static string? PostUpdateMessage(string[] args)
    {
        var v = args.FirstOrDefault(a => a.StartsWith(UpdatedArg, StringComparison.Ordinal))?[UpdatedArg.Length..];
        if (v is null) return null;
        return args.Contains(ExplorerArg)
            ? $"Keldoryx {v} sürümüne güncellendi. Sağ tık menüsündeki yeni sürüm Explorer yeniden başlatılınca (ya da oturum yeniden açılınca) devreye girer."
            : $"Keldoryx {v} sürümüne güncellendi.";
    }

    /// <summary>Önceki güncellemelerden kalan dosyaları arka planda temizler.</summary>
    public static void CleanupInBackground() => Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        UpdateService.CleanupOldFiles(InstallDir);
        try
        {
            string dir = AppHost.Paths.UpdatesDir;
            // Hazırlık klasöründen çalışıyorsak (olmamalı) kendi klasörümüzü silmeye çalışma.
            if (Directory.Exists(dir) && !InstallDir.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    });
}
