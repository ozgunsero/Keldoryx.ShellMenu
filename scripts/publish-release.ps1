<#
.SYNOPSIS
  Yeni bir sürümü tek komutla yayımlar: sürümü yazar, derler, test eder, paketler,
  etiketler, GitHub Actions'ı bekler ve imzalı paketleri release'e yükler.

.DESCRIPTION
  Adımlar:
    1. Ön denetim: master dalı, temiz çalışma ağacı, origin ile eşit, etiket/release yok, sürüm büyük.
    2. Sürüm yazılır: Directory.Build.props (<Version>) ve eklenti DLL'inin sürüm bilgisi (resource.rc).
    3. build.ps1 ile derleme ve testler.
    4. build-setup.ps1: güncelleme zip'i (imzalı sparse paket + sertifika dahil) ve Setup.exe.
    5. "Sürüm X" commit'i, vX etiketi, master ve etiket gönderilir.
    6. Etiketin GitHub Actions çalışması beklenir; release'i o oluşturur.
    7. CI'nin zip'i (imzasız; imza sertifikası yalnızca bu bilgisayarda) yerel imzalı zip ile
       değiştirilir, Setup.exe eklenir, boyutlar doğrulanır.

  Bir adım başarısız olursa betik durur. Gönderimden sonra (6. adım ve sonrası) bir sorun olursa
  düzelttikten sonra -UploadOnly ile yalnızca yükleme yapılabilir.

.EXAMPLE
  pwsh scripts/publish-release.ps1 -Version 0.11.0             # tam yayın
  pwsh scripts/publish-release.ps1 -Version 0.11.0 -DryRun     # her şeyi üret, commit/gönderim yapma, sürüm dosyalarını geri al
  pwsh scripts/publish-release.ps1 -Version 0.11.0 -Prerelease # ön sürüm (güncelleyici ön sürümleri görmez)
  pwsh scripts/publish-release.ps1 -UploadOnly                 # mevcut sürümün paketlerini mevcut release'e yükle
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')] [string]$Version,
    [switch]$DryRun,
    [switch]$Prerelease,
    [switch]$SkipTests,
    # İmzalı sparse paket üretilemese de yayımla (menü yeni kurulumlarda klasik modda kaydolur).
    [switch]$AllowNoSparse,
    [switch]$UploadOnly,
    [int]$CiTimeoutMinutes = 30,
    [string]$Repo = 'ozgunsero/Keldoryx.ShellMenu'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$propsPath = Join-Path $root 'Directory.Build.props'
$rcPath = Join-Path $root 'src\Keldoryx.ShellMenu.ShellExt\resource.rc'
$releaseDir = Join-Path $root 'artifacts\release'

function Step([string]$m) { Write-Host "`n==> $m" -ForegroundColor Cyan }
function Git { & git.exe -C $root @args; if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') başarısız ($LASTEXITCODE)" } }
function Get-CurrentVersion {
    [xml]$p = Get-Content $propsPath -Raw
    $p.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
}
function Test-RemoteTag([string]$tag) { [bool](git -C $root ls-remote --tags origin "refs/tags/$tag") }
function Test-Release([string]$tag) { gh release view $tag --repo $Repo *> $null; $LASTEXITCODE -eq 0 }

# Dosyayı kodlamasını (BOM) koruyarak düzenler; desen bulunamazsa hata.
function Edit-File([string]$path, [string]$pattern, [string]$replacement) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [Text.UTF8Encoding]::new($false).GetString($bytes, $(if ($bom) { 3 } else { 0 }), $bytes.Length - $(if ($bom) { 3 } else { 0 }))
    if ($text -notmatch $pattern) { throw "$(Split-Path $path -Leaf): '$pattern' bulunamadı." }
    [IO.File]::WriteAllText($path, [regex]::Replace($text, $pattern, $replacement), [Text.UTF8Encoding]::new($bom))
}

function Get-Assets([string]$ver) {
    $assets = "Keldoryx.ShellMenu-$ver-win-x64.zip", "Keldoryx.ShellMenu-$ver-Setup.exe" |
        ForEach-Object { $f = Join-Path $releaseDir $_; $f; "$f.sha256" }
    $missing = $assets | Where-Object { -not (Test-Path $_) }
    if ($missing) { throw "Yüklenecek dosyalar yok: $($missing -join ', ')" }
    $assets
}

function Publish-Assets([string]$ver) {
    $tag = "v$ver"
    $assets = Get-Assets $ver
    Step "Paketler $tag release'ine yükleniyor (CI'nin imzasız zip'i değiştirilir)"
    gh release upload $tag @assets --clobber --repo $Repo
    if ($LASTEXITCODE -ne 0) { throw 'gh release upload başarısız.' }
    if ($Prerelease) { gh release edit $tag --prerelease --repo $Repo | Out-Null }

    $remote = gh release view $tag --repo $Repo --json assets,url | ConvertFrom-Json
    foreach ($a in $assets) {
        $name = Split-Path $a -Leaf
        $r = $remote.assets | Where-Object name -eq $name
        if (-not $r -or $r.size -ne (Get-Item $a).Length) { throw "Doğrulama başarısız: $name release'te yok ya da boyutu farklı." }
    }
    Write-Host "Yayında: $($remote.url)" -ForegroundColor Green
    Get-Content (Join-Path $releaseDir "Keldoryx.ShellMenu-$ver-*.sha256") | ForEach-Object { Write-Host "  $_" }
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'gh CLI bulunamadı.' }
gh auth status *> $null
if ($LASTEXITCODE -ne 0) { throw 'gh CLI oturumu yok: gh auth login' }

if ($UploadOnly) {
    $ver = Get-CurrentVersion
    if (-not (Test-Release "v$ver")) { throw "v$ver release'i yok. CI çalışmasını denetleyin." }
    Publish-Assets $ver
    return
}

if (-not $Version) { throw '-Version gerekli (ör. -Version 0.11.0).' }
$tag = "v$Version"
$current = Get-CurrentVersion

# ---- 1) Ön denetim ----
Step 'Ön denetim'
$branch = (git -C $root rev-parse --abbrev-ref HEAD)
if ($branch -ne 'master') { throw "master dalında değilsiniz ($branch)." }
if (git -C $root status --porcelain) { throw 'Çalışma ağacında commit edilmemiş değişiklik var.' }
Git fetch -q origin master --tags
if ((git -C $root rev-parse HEAD) -ne (git -C $root rev-parse origin/master)) { throw 'Yerel master, origin/master ile aynı değil (önce pull/push).' }
if (git -C $root tag -l $tag) { throw "$tag etiketi yerelde zaten var." }
if (Test-RemoteTag $tag) { throw "$tag etiketi GitHub'da zaten var." }
if (Test-Release $tag) { throw "$tag release'i zaten var." }
if ([version]$Version -le [version]$current -and (Test-RemoteTag "v$current")) {
    throw "Yeni sürüm ($Version) mevcut sürümden ($current) büyük olmalı."
}
Write-Host "Sürüm: $current -> $Version$(if ($DryRun) { ' (kuru çalıştırma)' })"

$versionFiles = @($propsPath, $rcPath)
try {
    # ---- 2) Sürümü yaz ----
    Step 'Sürüm yazılıyor'
    $n = ($Version + '.0.0.0').Split('.')[0..3]   # dört parçalı: 1.5.0 -> 1.5.0.0, 1.5.0.1 aynen
    Edit-File $propsPath '<Version>[^<]+</Version>' "<Version>$Version</Version>"
    Edit-File $rcPath '(FILEVERSION|PRODUCTVERSION) \d+,\d+,\d+,\d+' "`$1 $($n -join ',')"
    Edit-File $rcPath '"(FileVersion|ProductVersion)", "[\d.]+"' "`"`$1`", `"$($n -join '.')`""

    # ---- 3) Derle ve test et ----
    $buildArgs = @{}
    if ($SkipTests) { $buildArgs.SkipTests = $true }
    & (Join-Path $root 'build.ps1') @buildArgs
    if (-not $?) { throw 'build.ps1 başarısız.' }

    # ---- 4) Paketler ----
    Step 'Güncelleme zip''i ve Setup.exe'
    Get-ChildItem $releaseDir -Filter "Keldoryx.ShellMenu-$Version-*" -ErrorAction SilentlyContinue | Remove-Item
    & (Join-Path $PSScriptRoot 'build-setup.ps1') -SkipBuild
    $assets = Get-Assets $Version

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($assets[0])
    try { $names = $zip.Entries.Name } finally { $zip.Dispose() }
    $sparseOk = ('Keldoryx.ShellMenu.Sparse.msix' -in $names) -and ('Keldoryx.ShellMenu.Dev.cer' -in $names)
    if (-not $sparseOk -and -not $AllowNoSparse) {
        throw 'Zip''te imzalı sparse paket yok (Windows 11 üst menü çalışmaz). İmza sertifikasını denetleyin ya da -AllowNoSparse verin.'
    }

    if ($DryRun) {
        Step 'Kuru çalıştırma: commit, etiket ve gönderim atlandı'
        $assets | ForEach-Object { Write-Host "  $_ ($([math]::Round((Get-Item $_).Length / 1MB, 1)) MB)" }
        return
    }

    # ---- 5) Commit, etiket, gönder ----
    Step "Commit ve $tag etiketi"
    Git add -- $versionFiles
    # Yayınlanmamış bir sürüm yinelenirken sürüm dosyaları zaten günceldir; boş commit atma.
    git -C $root diff --cached --quiet
    if ($LASTEXITCODE -ne 0) { Git commit -q -m "Sürüm $Version" }
    Git tag -a $tag -m "Keldoryx Shell Menu $Version"
    $versionFiles = @()   # artık commit'te; geri alınmaz
    Git push -q origin master
    Git push -q origin $tag
}
finally {
    # Kuru çalıştırma ya da gönderimden önceki bir hata: sürüm dosyalarını eski hâline getir.
    if ($versionFiles.Count -gt 0) {
        git -C $root checkout -- $versionFiles 2>$null
        Write-Host "Sürüm dosyaları geri alındı ($current)." -ForegroundColor Yellow
    }
}

# ---- 6) CI'yi bekle ----
Step "GitHub Actions bekleniyor ($tag)"
$sha = git -C $root rev-parse HEAD
$runId = $null
for ($i = 0; $i -lt 24 -and -not $runId; $i++) {
    Start-Sleep 5
    $runId = gh run list --repo $Repo --branch $tag --limit 5 --json databaseId,headSha |
        ConvertFrom-Json | Where-Object headSha -eq $sha | Select-Object -First 1 -ExpandProperty databaseId
}
if (-not $runId) { throw "CI çalışması başlamadı. Actions sekmesini denetleyin; sonra: pwsh scripts/publish-release.ps1 -UploadOnly" }
$watch = Start-Job { gh run watch $using:runId --repo $using:Repo --exit-status *> $null; $LASTEXITCODE }
if (-not (Wait-Job $watch -Timeout ($CiTimeoutMinutes * 60))) {
    Stop-Job $watch; Remove-Job $watch -Force
    throw "CI $CiTimeoutMinutes dakikada bitmedi (çalışma $runId). Bitince: pwsh scripts/publish-release.ps1 -UploadOnly"
}
$ciCode = Receive-Job $watch; Remove-Job $watch
if ($ciCode -ne 0) { throw "CI başarısız (çalışma $runId): gh run view $runId --repo $Repo --log-failed" }
if (-not (Test-Release $tag)) { throw "CI bitti ama $tag release'i yok." }

# ---- 7) Yükle ve doğrula ----
Publish-Assets $Version
