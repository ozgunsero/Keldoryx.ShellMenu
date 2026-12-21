<#
.SYNOPSIS
  Keldoryx Shell Menu'yü kurar ve "Özel Özellikler" bağlam menüsü girdisini kaydeder.

.DESCRIPTION
  İki kayıt modu vardır:
    Classic : Paketsiz. HKCU altında COM sınıfı + ExplorerCommandHandler fiilleri yazılır.
              Girdi Windows 11'de "Daha fazla seçenek göster" (klasik) menüsünde görünür. Yönetici gerekmez.
    Sparse  : Sparse (external location) MSIX paketi kaydedilir; girdi Windows 11'in YENİ menüsünde üst seviyede görünür.
              Windows, Executable içeren imzasız paketleri reddettiği için paket kendinden imzalı bir geliştirici
              sertifikasıyla imzalanır. Sertifikaya güven eklemek (LocalMachine\TrustedPeople) bir kez yönetici gerektirir:
              -TrustCertificate. Üretimde paketi güvenilir bir kod imzalama sertifikasıyla imzalayın.

  Dosyalar derleme çıktısından InstallDir'e kopyalanır; böylece Explorer'ın kilitlediği DLL derleme klasörünü kilitlemez.

.EXAMPLE
  pwsh scripts/register.ps1                       # Classic, Release çıktısı
  pwsh scripts/register.ps1 -Mode Sparse -TrustCertificate   # Yönetici, ilk kurulum: sertifika güveni + paket
  pwsh scripts/register.ps1 -Mode Sparse                     # Sertifika zaten güvenilirse (yeniden kurulum)
#>
[CmdletBinding()]
param(
    [ValidateSet('Classic', 'Sparse')] [string]$Mode = 'Classic',
    [ValidateSet('Release', 'Debug')] [string]$Configuration = 'Release',
    [string]$BinDir,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Keldoryx\ShellMenu'),
    [switch]$TrustCertificate,
    [switch]$RestartExplorer
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

$root = Split-Path $PSScriptRoot -Parent
if (-not $BinDir) { $BinDir = Join-Path $root "artifacts\bin\$Configuration" }
$required = @($ShellExtDll, $AppExe, $ElevatedExe)
foreach ($f in $required) {
    if (-not (Test-Path (Join-Path $BinDir $f))) { throw "Derleme çıktısı eksik: $(Join-Path $BinDir $f). Önce build.ps1 çalıştırın." }
}

# Önceki kaydı temizle (yeniden kurulum)
& (Join-Path $PSScriptRoot 'unregister.ps1') -KeepFiles -Quiet -InstallDir $InstallDir

if ($RestartExplorer) { Stop-Explorer }

# ---- 1) Dosyaları kopyala ----
New-Item -ItemType Directory -Force $InstallDir | Out-Null
try {
    Copy-Item -Path (Join-Path $BinDir '*') -Destination $InstallDir -Recurse -Force -Exclude '*.pdb', '*.lib', '*.exp'
} catch {
    throw "Dosyalar kopyalanamadı ($($_.Exception.Message)). DLL Explorer tarafından kilitli olabilir: -RestartExplorer ile tekrar deneyin."
}
$dllPath = Join-Path $InstallDir $ShellExtDll
Write-Host "Kuruldu: $InstallDir"

# ---- 2) Kayıt ----
$state = Open-StateKey
$state.SetValue('InstallDir', $InstallDir)
$state.SetValue('Mode', $Mode)

if ($Mode -eq 'Classic') {
    Register-ComClass -DllPath $dllPath
    foreach ($t in $VerbTargets) { Register-Verb -Target $t }
    Write-Host "Klasik kayıt tamamlandı (HKCU). Windows 11'de 'Daha fazla seçenek göster' menüsünde görünür."
}
else {
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $version = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
    $version = ($version + '.0.0.0').Split('.')[0..3] -join '.'   # MSIX dört parçalı sürüm ister
    $publisher = 'CN=Sero Teknoloji Keldoryx Dev'

    $stage = Join-Path ([IO.Path]::GetTempPath()) "Keldoryx.ShellMenu.pkg.$PID"
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force (Join-Path $stage 'Assets') | Out-Null
    $manifest = Get-Content (Join-Path $root 'packaging\AppxManifest.xml') -Raw -Encoding UTF8
    $manifest = $manifest.Replace('__PUBLISHER__', [Security.SecurityElement]::Escape($publisher)).Replace('__VERSION__', $version)
    [IO.File]::WriteAllText((Join-Path $stage 'AppxManifest.xml'), $manifest, [Text.UTF8Encoding]::new($false))
    Copy-Item (Join-Path $root 'packaging\Assets\*.png') (Join-Path $stage 'Assets')
    # Paket varlıkları dış konumda da çözümlenir; logoları kurulum klasörüne de koy.
    New-Item -ItemType Directory -Force (Join-Path $InstallDir 'Assets') | Out-Null
    Copy-Item (Join-Path $root 'packaging\Assets\*.png') (Join-Path $InstallDir 'Assets') -Force

    $msix = Join-Path $InstallDir 'Keldoryx.ShellMenu.Sparse.msix'
    & (Get-SdkTool 'makeappx.exe') pack /d $stage /p $msix /nv /o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makeappx başarısız ($LASTEXITCODE)" }
    Remove-Item $stage -Recurse -Force

    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $publisher | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -KeyUsage DigitalSignature `
            -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') `
            -NotAfter (Get-Date).AddYears(3)
    }
    $state.SetValue('CertThumbprint', $cert.Thumbprint)
    & (Get-SdkTool 'signtool.exe') sign /fd SHA256 /sha1 $cert.Thumbprint /s My $msix | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "signtool başarısız ($LASTEXITCODE)" }

    if ($TrustCertificate) {
        if (-not (Test-IsAdmin)) { throw '-TrustCertificate yönetici yetkisi gerektirir (LocalMachine\TrustedPeople).' }
        $cer = Join-Path $InstallDir 'Keldoryx.ShellMenu.Dev.cer'
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
        $state.SetValue('CertTrusted', 1)
        Write-Host 'Geliştirici sertifikası LocalMachine\TrustedPeople deposuna eklendi.'
    }
    try { Add-AppxPackage -Path $msix -ExternalLocation $InstallDir }
    catch {
        throw "Sparse paket kurulamadı: $($_.Exception.Message)`n" +
              "Sertifika güvenilir değilse yönetici PowerShell'de '-Mode Sparse -TrustCertificate' ile çalıştırın ya da '-Mode Classic' kullanın."
    }
    $state.SetValue('PackageName', $PackageName)
    # Paket bildirimi sürücüleri kapsamaz: sürücü kökleri için klasik menüye COM + Drive fiili.
    Register-ComClass -DllPath $dllPath
    Register-Verb -Target 'Drive'
    Write-Host "Sparse paket kaydedildi: $PackageName. Girdi Windows 11'in yeni bağlam menüsünde görünür."
}

$state.Close()
Invoke-ShellAssocChanged
if ($RestartExplorer) { Start-Explorer }
Write-Host 'Tamam.'
