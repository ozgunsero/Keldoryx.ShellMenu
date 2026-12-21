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
    [switch]$Prerelease,
    # Hazırlık klasörünü (artifacts\release\pkg) silme; kurulum paketi betiği bunu kaynak olarak kullanır.
    [switch]$KeepStage,
    # İmzalı sparse paket (Windows 11 üst menü) üretme.
    [switch]$NoSparse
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

# İmzalı sparse paket: kurulumda Windows 11'in yeni menüsüne üst seviye girdi için
# (Keldoryx.ShellMenu.App.exe --register onu bulursa kullanır). Geliştirici sertifikası
# (register.ps1 -Mode Sparse ile oluşur) ve Windows SDK yoksa atlanır; uygulama klasik menüye kaydolur.
if (-not $NoSparse) {
    . (Join-Path $PSScriptRoot 'common.ps1')
    $publisher = 'CN=Sero Teknoloji Keldoryx Dev'
    $cert = Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
        Where-Object { $_.Subject -eq $publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) } | Select-Object -First 1
    try {
        if (-not $cert) { throw "imzalama sertifikası ($publisher) yok" }
        # Uygulama yalnızca koda gömülü parmak izine güven ekler (KeldoryxCertificate.Thumbprint).
        $pinned = [regex]::Match((Get-Content (Join-Path $root 'src\Keldoryx.ShellMenu.Core\Registration\CertificateTrust.cs') -Raw),
            'Thumbprint\s*=\s*"([0-9A-Fa-f]{40})"').Groups[1].Value
        if ($cert.Thumbprint -ne $pinned) {
            throw "imzalama sertifikası ($($cert.Thumbprint)) koddaki parmak iziyle ($pinned) eşleşmiyor; KeldoryxCertificate.Thumbprint'i güncelleyin"
        }
        $pkgDir = Join-Path $outDir 'sparse'
        Remove-Item $pkgDir -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force (Join-Path $pkgDir 'Assets') | Out-Null
        $manifest = (Get-Content (Join-Path $root 'packaging\AppxManifest.xml') -Raw -Encoding UTF8).
            Replace('__PUBLISHER__', [Security.SecurityElement]::Escape($publisher)).Replace('__VERSION__', (($version + '.0.0.0').Split('.')[0..3] -join '.'))
        [IO.File]::WriteAllText((Join-Path $pkgDir 'AppxManifest.xml'), $manifest, [Text.UTF8Encoding]::new($false))
        Copy-Item (Join-Path $root 'packaging\Assets\*.png') (Join-Path $pkgDir 'Assets')
        $msix = Join-Path $stage 'Keldoryx.ShellMenu.Sparse.msix'
        & (Get-SdkTool 'makeappx.exe') pack /d $pkgDir /p $msix /nv /o | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "makeappx başarısız ($LASTEXITCODE)" }
        & (Get-SdkTool 'signtool.exe') sign /fd SHA256 /sha1 $cert.Thumbprint /s My $msix | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "signtool başarısız ($LASTEXITCODE)" }
        Remove-Item $pkgDir -Recurse -Force
        # Yalnızca açık sertifika (özel anahtarsız): --register bunu UAC ile TrustedPeople'a ekler.
        [IO.File]::WriteAllBytes((Join-Path $stage 'Keldoryx.ShellMenu.Dev.cer'),
            $cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
        Write-Host "Sparse paket imzalandı: $(Split-Path $msix -Leaf) (+ Keldoryx.ShellMenu.Dev.cer)"
    } catch {
        Remove-Item (Join-Path $stage 'Keldoryx.ShellMenu.Sparse.msix'), (Join-Path $stage 'Keldoryx.ShellMenu.Dev.cer') -ErrorAction SilentlyContinue
        Write-Warning "Sparse paket atlandı ($($_.Exception.Message)). Menü klasik modda kaydolur."
    }
}

$required = 'Keldoryx.ShellMenu.App.exe', 'Keldoryx.ShellMenu.Core.dll', 'Keldoryx.ShellMenu.Elevated.exe', 'Keldoryx.ShellMenu.ShellExt.dll'
$missing = $required | Where-Object { -not (Test-Path (Join-Path $stage $_)) }
if ($missing) { throw "Paket eksik: $($missing -join ', ')" }

$name = "Keldoryx.ShellMenu-$version-win-x64.zip"
$zip = Join-Path $outDir $name
Remove-Item $zip, "$zip.sha256" -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n", [Text.UTF8Encoding]::new($false))
if (-not $KeepStage) { Remove-Item $stage -Recurse -Force }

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
