<#
.SYNOPSIS
  Keldoryx Shell Menu kaydını kaldırır: HKCU COM/fiil anahtarları, sparse paket, (isteğe bağlı) geliştirici sertifikası ve kurulum klasörü.

.EXAMPLE
  pwsh scripts/unregister.ps1                     # kaydı ve dosyaları kaldır
  pwsh scripts/unregister.ps1 -RestartExplorer    # DLL Explorer'da yüklüyse kilidi bırakıp klasörü de sil
  pwsh scripts/unregister.ps1 -Verify             # kaldırma sonrası kalıntı kontrolü
#>
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$KeepFiles,
    [switch]$RemoveUserData,
    [switch]$RestartExplorer,
    [switch]$Verify,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

function Say([string]$m) { if (-not $Quiet) { Write-Host $m } }

$state = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($StateKeyPath)
if (-not $InstallDir) {
    $InstallDir = if ($state) { $state.GetValue('InstallDir') } else { $null }
    if (-not $InstallDir) { $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Keldoryx\ShellMenu' }
}
$thumb = if ($state) { $state.GetValue('CertThumbprint') } else { $null }
$trusted = if ($state) { $state.GetValue('CertTrusted') } else { $null }
if ($state) { $state.Close() }

# 1) Sparse paket
$pkg = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
if ($pkg) { Remove-AppxPackage -Package $pkg.PackageFullName; Say "Paket kaldırıldı: $($pkg.PackageFullName)" }

# 2) Klasik COM + fiiller
Unregister-All
Say 'HKCU COM/fiil kayıtları kaldırıldı.'

# 3) Sertifika (yalnızca betiğin oluşturduğu)
if ($thumb -and -not $KeepFiles) {
    Get-ChildItem Cert:\CurrentUser\My | Where-Object Thumbprint -eq $thumb | Remove-Item -ErrorAction SilentlyContinue
    if ($trusted) {
        if (Test-IsAdmin) { Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $thumb | Remove-Item }
        else { Write-Warning "Sertifika LocalMachine\TrustedPeople deposunda kaldı (thumbprint $thumb). Yönetici olarak tekrar çalıştırın." }
    }
}

Invoke-ShellAssocChanged

# 4) Dosyalar
if (-not $KeepFiles) {
    if ($RestartExplorer) { Stop-Explorer }
    if (Test-Path $InstallDir) {
        try { Remove-Item $InstallDir -Recurse -Force; Say "Kurulum klasörü silindi: $InstallDir" }
        catch { Write-Warning "Kurulum klasörü silinemedi (DLL Explorer'da yüklü olabilir): $InstallDir. -RestartExplorer ile tekrar deneyin." }
    }
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($StateKeyPath, $false)
    if ($RemoveUserData) {
        Remove-Item (Join-Path $env:LOCALAPPDATA 'Keldoryx\ShellMenu') -Recurse -Force -ErrorAction SilentlyContinue
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree('Software\Keldoryx\ShellMenu', $false)
        Say 'Kullanıcı verileri (log, ACL yedekleri, ayarlar) silindi.'
    }
    if ($RestartExplorer) { Start-Explorer }
}

if ($Verify) {
    $left = @()
    $cu = [Microsoft.Win32.Registry]::CurrentUser
    if ($cu.OpenSubKey("Software\Classes\CLSID\$Clsid")) { $left += "HKCU\Software\Classes\CLSID\$Clsid" }
    foreach ($t in $VerbTargets) { if ($cu.OpenSubKey("Software\Classes\$t\shell\$VerbName")) { $left += "HKCU\Software\Classes\$t\shell\$VerbName" } }
    if (Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue) { $left += "AppxPackage $PackageName" }
    if (-not $KeepFiles -and (Test-Path $InstallDir)) { $left += $InstallDir }
    if ($left) { Write-Warning ("Kalıntılar:`n  " + ($left -join "`n  ")); exit 1 }
    Write-Host 'Doğrulandı: kalıntı yok.'
}
