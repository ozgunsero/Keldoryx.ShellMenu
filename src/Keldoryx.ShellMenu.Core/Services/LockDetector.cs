using System.Diagnostics;
using System.Text;
using Keldoryx.ShellMenu.Core.Interop;
using static Keldoryx.ShellMenu.Core.Interop.NativeMethods;

namespace Keldoryx.ShellMenu.Core.Services;

public sealed record LockingProcess(int ProcessId, string Name, string? ServiceName, bool IsCurrentProcess);

/// <summary>Restart Manager ile dosyaları kilitleyen işlemleri bulur ve isteğe bağlı kapatır.</summary>
public static class LockDetector
{
    /// <summary>Dosyalar kullanımdaysa kilitleyen işlemleri döndürür. Klasörler için içindeki dosyalar verilmelidir.</summary>
    public static IReadOnlyList<LockingProcess> FindLockers(IReadOnlyCollection<string> files)
    {
        if (files.Count == 0) return [];
        var key = new StringBuilder(CCH_RM_SESSION_KEY + 1);
        if (RmStartSession(out uint session, 0, key) != 0) return [];
        try
        {
            if (RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, null, 0, null) != 0) return [];
            uint count = 0;
            int rc = RmGetList(session, out uint needed, ref count, null, out _);
            if (rc == 0 || needed == 0) return [];
            if (rc != ERROR_MORE_DATA) return [];
            var info = new RM_PROCESS_INFO[needed];
            count = needed;
            rc = RmGetList(session, out needed, ref count, info, out _);
            if (rc != 0) return [];

            int self = Environment.ProcessId;
            return info.Take((int)count)
                .Select(p => new LockingProcess(p.Process.dwProcessId,
                    string.IsNullOrEmpty(p.strAppName) ? SafeProcessName(p.Process.dwProcessId) : p.strAppName,
                    string.IsNullOrEmpty(p.strServiceShortName) ? null : p.strServiceShortName,
                    p.Process.dwProcessId == self))
                .DistinctBy(p => p.ProcessId)
                .ToList();
        }
        finally
        {
            RmEndSession(session);
        }
    }

    /// <summary>Dosyaları kilitleyen işlemleri Restart Manager ile kapatır (kaydedilmemiş veriler kaybolabilir).</summary>
    public static bool ShutdownLockers(IReadOnlyCollection<string> files)
    {
        if (files.Count == 0) return true;
        var key = new StringBuilder(CCH_RM_SESSION_KEY + 1);
        if (RmStartSession(out uint session, 0, key) != 0) return false;
        try
        {
            if (RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, null, 0, null) != 0) return false;
            return RmShutdown(session, RmForceShutdown, 0) == 0;
        }
        finally
        {
            RmEndSession(session);
        }
    }

    /// <summary>Dosya paylaşımsız açılamıyorsa kilitli kabul edilir.</summary>
    public static bool IsFileLocked(string path)
    {
        try
        {
            using var fs = new FileStream(PathUtil.ToLongPath(path), FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException ex) when (Operations.ErrorClassifier.IsLockProblem(ex))
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string SafeProcessName(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName; }
        catch (ArgumentException) { return $"PID {pid}"; }
        catch (InvalidOperationException) { return $"PID {pid}"; }
    }
}
