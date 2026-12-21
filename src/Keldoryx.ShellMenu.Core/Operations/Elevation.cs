using System.ComponentModel;
using System.Diagnostics;
using Keldoryx.ShellMenu.Core.Interop;

namespace Keldoryx.ShellMenu.Core.Operations;

/// <summary>
/// Yükseltilmiş yardımcıyı (Keldoryx.ShellMenu.Elevated.exe) UAC ile başlatır.
/// Protokol: istek JSON dosyası + komut satırında içerik özeti (SHA-256). Yardımcı özeti doğrular,
/// <see cref="OperationRunner"/> ile yürütür ve yanıtı &lt;istek&gt;.response.json dosyasına yazar.
/// </summary>
public sealed class ElevationClient(string elevatedExePath, string tempDir)
{
    public static ElevationClient ForCurrentApp()
        => new(Path.Combine(AppContext.BaseDirectory, "Keldoryx.ShellMenu.Elevated.exe"), AppPaths.Default.TempDir);

    public bool IsAvailable => File.Exists(elevatedExePath);

    public async Task<OperationResult> RunAsync(OperationRequest request, CancellationToken ct = default)
    {
        if (!IsAvailable) return OperationResult.Fail($"Yükseltilmiş yardımcı bulunamadı: {elevatedExePath}");
        request.DataDir ??= AppPaths.Default.Root;
        Directory.CreateDirectory(tempDir);
        string id = Guid.NewGuid().ToString("N");
        string reqFile = Path.Combine(tempDir, $"elev-{id}.json");
        string respFile = reqFile + ".response.json";
        string json = request.ToJson();
        await File.WriteAllTextAsync(reqFile, json, ct).ConfigureAwait(false);

        try
        {
            var psi = new ProcessStartInfo(elevatedExePath, $"--request \"{reqFile}\" --digest {OperationRequest.Digest(json)}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process? proc;
            try { proc = Process.Start(psi); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == NativeMethods.ERROR_CANCELLED)
            {
                return new OperationResult { Cancelled = true, Message = "Yönetici onayı iptal edildi." };
            }
            if (proc is null) return OperationResult.Fail("Yardımcı başlatılamadı.");
            using (proc) await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            if (!File.Exists(respFile)) return OperationResult.Fail("Yardımcıdan yanıt alınamadı.");
            return OperationResult.FromJson(await File.ReadAllTextAsync(respFile, ct).ConfigureAwait(false));
        }
        finally
        {
            TryDelete(reqFile);
            TryDelete(respFile);
        }
    }

    private static void TryDelete(string f)
    {
        try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Yükseltilmiş yardımcının çekirdeği: argümanları çözer, özeti doğrular, yürütür, yanıtı yazar.</summary>
public static class ElevatedHost
{
    public static int Run(string[] args)
    {
        string? reqFile = null, digest = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--request") reqFile = args[i + 1];
            else if (args[i] == "--digest") digest = args[i + 1];
        }
        if (reqFile is null || digest is null || !File.Exists(reqFile)) return 2;

        string respFile = reqFile + ".response.json";
        OperationResult result;
        try
        {
            string json = File.ReadAllText(reqFile);
            if (!string.Equals(OperationRequest.Digest(json), digest, StringComparison.OrdinalIgnoreCase))
            {
                result = OperationResult.Fail("İstek dosyası onaydan sonra değiştirilmiş; işlem reddedildi.");
            }
            else
            {
                var req = OperationRequest.FromJson(json);
                result = new OperationRunner().Execute(req);
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            result = OperationResult.Fail(ex.Message);
        }

        File.WriteAllText(respFile, result.ToJson());
        return result.Success ? 0 : 1;
    }
}
