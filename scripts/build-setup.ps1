<#
.SYNOPSIS
  Kurulum paketini (Setup.exe) Setup Builder ile üretir:
  artifacts\release\Keldoryx.ShellMenu-<sürüm>-Setup.exe ve .sha256 yan dosyası.

.DESCRIPTION
  1. scripts\package-release.ps1 ile uygulama dosyaları hazırlanır (varsa imzalı sparse paket dahil).
  2. packaging\setup\Keldoryx.ShellMenu.sbproj.json şablonundan bir Setup Builder projesi üretilir.
  3. Setup Builder pencere açmadan derler: SetupBuilder.exe --build <proje>.

  Kurulum kullanıcıya özeldir (yönetici gerekmez): %LOCALAPPDATA%\Programs\Keldoryx\ShellMenu.
  Kurulum sonunda "Keldoryx.ShellMenu.App.exe --register" menüyü kaydeder; kaldırmadan önce
  "--unregister --release" kaydı siler ve Explorer'ın kilitlediği DLL'i klasörden çıkarır.

  Setup Builder varsayılan olarak bu deponun yanındaki SetupBuilder klasöründe aranır
  (..\SetupBuilder); başka yerdeyse -SetupBuilderDir ya da KELDORYX_SETUPBUILDER ortam değişkeni.
  Builder ve motor şablonu yoksa önce Setup Builder'da build\build-all.ps1 çalıştırın.

.EXAMPLE
  pwsh scripts/build-setup.ps1                 # derle + paketle + Setup.exe
  pwsh scripts/build-setup.ps1 -SkipBuild      # mevcut derleme çıktısıyla
  pwsh scripts/build-setup.ps1 -Upload         # Setup.exe'yi mevcut v<sürüm> release'ine yükle (gh CLI)
#>
[CmdletBinding()]
param(
    [switch]$SkipBuild,
    [string]$SetupBuilderDir = $(if ($env:KELDORYX_SETUPBUILDER) { $env:KELDORYX_SETUPBUILDER } else { Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'SetupBuilder' }),
    [string]$BuilderExe,
    [string]$EngineTemplate,
    [switch]$Upload
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

if (-not $BuilderExe) { $BuilderExe = Join-Path $SetupBuilderDir 'src\SetupBuilder.App\bin\Release\net10.0-windows\SetupBuilder.exe' }
if (-not $EngineTemplate) { $EngineTemplate = Join-Path $SetupBuilderDir 'artifacts\engine\win-x64\InstallerEngine.exe' }
foreach ($f in $BuilderExe, $EngineTemplate) {
    if (-not (Test-Path $f)) { throw "Setup Builder bulunamadı: $f`nSetup Builder klasöründe build\build-all.ps1 çalıştırın ya da -SetupBuilderDir verin." }
}

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$version = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)

# ---- 1) Uygulama dosyaları ----
$pkgArgs = @{ KeepStage = $true }
if ($SkipBuild) { $pkgArgs.SkipBuild = $true }
& (Join-Path $PSScriptRoot 'package-release.ps1') @pkgArgs
$outDir = Join-Path $root 'artifacts\release'
$stage = Join-Path $outDir 'pkg'

# ---- 2) Proje dosyası ----
$setupExe = Join-Path $outDir "Keldoryx.ShellMenu-$version-Setup.exe"
function JsonText([string]$s) { ($s | ConvertTo-Json).Trim('"') }   # yolları JSON dizesine kaçışla
$project = (Get-Content (Join-Path $root 'packaging\setup\Keldoryx.ShellMenu.sbproj.json') -Raw -Encoding UTF8).
    Replace('__VERSION__', $version).
    Replace('__STAGE__', (JsonText $stage)).
    Replace('__ENGINE__', (JsonText (Resolve-Path $EngineTemplate).Path)).
    Replace('__OUTPUT__', (JsonText $setupExe)).
    Replace('__ROOT__', (JsonText $root)).
    Replace('__SB__', (JsonText (Resolve-Path $SetupBuilderDir).Path))
$projectFile = Join-Path $outDir 'Keldoryx.ShellMenu.sbproj'
[IO.File]::WriteAllText($projectFile, $project, [Text.UTF8Encoding]::new($false))

# ---- 3) Derle ----
Remove-Item $setupExe, "$setupExe.sha256", "$setupExe.build.log" -ErrorAction SilentlyContinue
$p = Start-Process $BuilderExe -ArgumentList '--build', "`"$projectFile`"" -PassThru -Wait -WindowStyle Hidden
if (Test-Path "$setupExe.build.log") { Get-Content "$setupExe.build.log" | Write-Host }
if ($p.ExitCode -ne 0 -or -not (Test-Path $setupExe)) { throw "Setup Builder derlemesi başarısız (çıkış kodu $($p.ExitCode))." }

Remove-Item $stage -Recurse -Force
$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setupExe.sha256", "$hash  $(Split-Path $setupExe -Leaf)`n", [Text.UTF8Encoding]::new($false))
Write-Host "Kurulum: $setupExe"
Write-Host "SHA-256: $hash"

if ($Upload) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'gh CLI bulunamadı.' }
    gh release upload "v$version" $setupExe "$setupExe.sha256" --clobber
    if ($LASTEXITCODE -ne 0) { throw "gh release upload başarısız. Önce v$version release'ini oluşturun (package-release.ps1 -Publish)." }
}
