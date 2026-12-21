<#
.SYNOPSIS
  Güncelleme paketini üretir: artifacts\release\Keldoryx.ShellMenu-<sürüm>-win-x64.zip ve .sha256 yan dosyası.
  Uygulamanın güncelleyicisi bu adla biten release varlığını arar ve özetini doğrulamadan kurmaz.

.DESCRIPTION
  Sürüm Directory.Build.props içindeki <Version> değeridir. Yeni bir sürüm yayımlamak için:
    1. Directory.Build.props içinde <Version> değerini artırın (ör. 1.1.0) ve commit edin.
    2. pwsh scripts/package-release.ps1 -Publish     (yerelde paketleyip GitHub release oluşturur)
       ya da: git tag v1.1.0; git push origin v1.1.0  (GitHub Actions paketleyip yayımlar)

.EXAMPLE
  pwsh scripts/package-release.ps1                  # derle + paketle
  pwsh scripts/package-release.ps1 -SkipBuild       # mevcut artifacts\bin\Release çıktısını paketle
  pwsh scripts/package-release.ps1 -Publish         # paketle ve v<sürüm> release'ini oluştur (gh CLI)
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')] [string]$Configuration = 'Release',
    [switch]$SkipBuild,
    [string]$PlatformToolset,
    [switch]$Publish,
    [switch]$Prerelease
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$version = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw 'Directory.Build.props içinde <Version> bulunamadı.' }
$tag = "v$version"

if (-not $SkipBuild) {
    $buildArgs = @{ Configuration = $Configuration; SkipTests = $true }
    if ($PlatformToolset) { $buildArgs.PlatformToolset = $PlatformToolset }
    & (Join-Path $root 'build.ps1') @buildArgs
}

$bin = Join-Path $root "artifacts\bin\$Configuration"
$outDir = Join-Path $root 'artifacts\release'
$stage = Join-Path $outDir 'pkg'
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Join-Path $stage 'Assets') | Out-Null

# Çalışma zamanı dosyaları (hata ayıklama ve bağlayıcı çıktıları hariç).
$exclude = '.pdb', '.exp', '.lib', '.ilk', '.iobj', '.ipdb'
Get-ChildItem $bin -File | Where-Object { $_.Extension -notin $exclude } | Copy-Item -Destination $stage
Copy-Item (Join-Path $root 'packaging\Assets\*.png') (Join-Path $stage 'Assets')

$required = 'Keldoryx.ShellMenu.App.exe', 'Keldoryx.ShellMenu.Core.dll', 'Keldoryx.ShellMenu.Elevated.exe', 'Keldoryx.ShellMenu.ShellExt.dll'
$missing = $required | Where-Object { -not (Test-Path (Join-Path $stage $_)) }
if ($missing) { throw "Paket eksik: $($missing -join ', ')" }

$name = "Keldoryx.ShellMenu-$version-win-x64.zip"
$zip = Join-Path $outDir $name
Remove-Item $zip, "$zip.sha256" -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n", [Text.UTF8Encoding]::new($false))
Remove-Item $stage -Recurse -Force

Write-Host "Paket: $zip"
Write-Host "SHA-256: $hash"

if ($Publish) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'gh CLI bulunamadı.' }
    gh release view $tag 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { throw "$tag release'i zaten var. Directory.Build.props içindeki sürümü artırın." }
    $ghArgs = @('release', 'create', $tag, $zip, "$zip.sha256", '--title', "Keldoryx Shell Menu $version", '--generate-notes',
                '--target', (git -C $root rev-parse HEAD))
    if ($Prerelease) { $ghArgs += '--prerelease' }
    gh @ghArgs
    if ($LASTEXITCODE -ne 0) { throw 'gh release create başarısız.' }
}
