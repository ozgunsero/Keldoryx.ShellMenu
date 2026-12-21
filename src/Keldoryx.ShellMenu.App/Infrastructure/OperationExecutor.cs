using System.Windows;
using Keldoryx.ShellMenu.Core.Interop;
using Keldoryx.ShellMenu.Core.Operations;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// İşlemi önce normal yetkiyle çalıştırır; erişim reddedilirse kullanıcıya sorup UAC ile
/// yükseltilmiş yardımcıda yeniden dener. Her sonucu işlem günlüğüne yazar.
/// </summary>
public static class OperationExecutor
{
    public static async Task<OperationResult> RunAsync(OperationRequest request, Window? owner, bool forceElevated = false,
        Action<OperationRequest>? adjustForElevation = null)
    {
        request.DataDir ??= AppHost.Paths.Root;
        OperationResult result;

        if (forceElevated && !Privileges.IsElevated)
        {
            adjustForElevation?.Invoke(request);
            result = await AppHost.Elevation.RunAsync(request);
        }
        else
        {
            result = await Task.Run(() => AppHost.Runner.Execute(request));
            if (result.NeedsElevation && !Privileges.IsElevated)
            {
                Log(result);
                var answer = MessageBox.Show(owner!,
                    $"{Core.Localization.Loc.T(result.Message)}\n\n{Core.Localization.Loc.T("Bu işlem için yönetici yetkisi gerekiyor. Yönetici olarak yeniden denensin mi?")}",
                    Core.Localization.Loc.T("Yönetici yetkisi gerekli"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes) return result;
                adjustForElevation?.Invoke(request);
                result = await AppHost.Elevation.RunAsync(request);
            }
        }

        Log(result);
        return result;
    }

    private static void Log(OperationResult result)
    {
        if (result.Cancelled) return;
        foreach (var r in result.Records)
        {
            try { AppHost.Log.Append(r); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        }
        if (result.Records.Count > 0) AppHost.RaiseLogChanged();
    }
}
