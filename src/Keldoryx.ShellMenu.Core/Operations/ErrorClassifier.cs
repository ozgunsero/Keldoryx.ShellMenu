using System.ComponentModel;
using System.Security.AccessControl;
using Keldoryx.ShellMenu.Core.Interop;

namespace Keldoryx.ShellMenu.Core.Operations;

public static class ErrorClassifier
{
    /// <summary>Hata, yönetici olarak yeniden denemekle çözülebilecek türden mi?</summary>
    public static bool IsAccessProblem(Exception ex) => ex switch
    {
        UnauthorizedAccessException => true,
        Win32Exception w => w.NativeErrorCode is NativeMethods.ERROR_ACCESS_DENIED or NativeMethods.ERROR_PRIVILEGE_NOT_HELD,
        IOException io => (io.HResult & 0xFFFF) is NativeMethods.ERROR_ACCESS_DENIED or NativeMethods.ERROR_PRIVILEGE_NOT_HELD,
        AggregateException a => a.InnerExceptions.Any(IsAccessProblem),
        _ => false,
    };

    public static bool IsLockProblem(Exception ex) => ex is IOException io &&
        (io.HResult & 0xFFFF) is NativeMethods.ERROR_SHARING_VIOLATION or NativeMethods.ERROR_LOCK_VIOLATION;
}
