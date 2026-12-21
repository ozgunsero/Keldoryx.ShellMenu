using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using static Keldoryx.ShellMenu.Core.Interop.NativeMethods;

namespace Keldoryx.ShellMenu.Core.Interop;

public static class Privileges
{
    public const string TakeOwnership = "SeTakeOwnershipPrivilege";
    public const string Restore = "SeRestorePrivilege";
    public const string Backup = "SeBackupPrivilege";

    public static bool IsElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>İşlem belirtecinde ayrıcalığı etkinleştirir. Belirteç ayrıcalığa sahip değilse false döner.</summary>
    public static bool TryEnable(string privilege)
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out nint token))
            return false;
        try
        {
            if (!LookupPrivilegeValue(null, privilege, out LUID luid)) return false;
            var tp = new TOKEN_PRIVILEGES_1 { PrivilegeCount = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
            if (!AdjustTokenPrivileges(token, false, ref tp, 0, 0, 0)) return false;
            // AdjustTokenPrivileges başarılı dönse de ERROR_NOT_ALL_ASSIGNED (1300) olabilir.
            return Marshal.GetLastPInvokeError() == 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    public static void EnableAll(params string[] privileges)
    {
        foreach (var p in privileges) TryEnable(p);
    }
}
