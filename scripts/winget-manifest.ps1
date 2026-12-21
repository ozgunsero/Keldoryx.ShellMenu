<#
.SYNOPSIS
  Yayımlanmış bir sürüm için winget manifestlerini üretir (microsoft/winget-pkgs biçimi).

.DESCRIPTION
  GitHub release'indeki Setup.exe'nin SHA-256 özetini (yerel artifacts\release kopyası varsa ondan,
  yoksa release'ten indirerek) hesaplar ve şu klasöre dört dosya yazar:
    packaging\winget\manifests\s\SeroTeknoloji\KeldoryxShellMenu\<sürüm>\
  Bu klasör winget-pkgs deposundaki yolla aynıdır; PR için olduğu gibi kopyalanabilir.
  Doğrulama: winget validate --manifest <klasör>   /   deneme: winget install --manifest <klasör>

.EXAMPLE
  pwsh scripts/winget-manifest.ps1               # Directory.Build.props'taki sürüm
  pwsh scripts/winget-manifest.ps1 -Version 0.50.0
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')] [string]$Version,
    [string]$Repo = 'ozgunsero/Keldoryx.ShellMenu'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Version) {
    [xml]$p = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $Version = $p.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
}

$id = 'SeroTeknoloji.KeldoryxShellMenu'
$schema = '1.10.0'
$setupName = "Keldoryx.ShellMenu-$Version-Setup.exe"
$url = "https://github.com/$Repo/releases/download/v$Version/$setupName"

$local = Join-Path $root "artifacts\release\$setupName"
if (Test-Path $local) {
    $file = $local
} else {
    $file = Join-Path ([IO.Path]::GetTempPath()) $setupName
    Write-Host "İndiriliyor: $url"
    Invoke-WebRequest $url -OutFile $file -UseBasicParsing
}
$sha = (Get-FileHash $file -Algorithm SHA256).Hash.ToUpperInvariant()

# Yerel kopyanın release'tekiyle aynı olduğunu denetle (yükleme sonrası değişmişse yanlış özet yazılmasın).
try {
    $remote = gh release view "v$Version" --repo $Repo --json assets | ConvertFrom-Json
    $asset = $remote.assets | Where-Object name -eq $setupName
    if ($asset -and $asset.size -ne (Get-Item $file).Length) { throw "Yerel $setupName release'tekiyle aynı boyutta değil." }
    if (-not $asset) { Write-Warning "Release'te $setupName bulunamadı; manifest yine de yazılıyor." }
} catch [System.Management.Automation.CommandNotFoundException] { Write-Warning 'gh bulunamadı; release denetimi atlandı.' }

$dir = Join-Path $root "packaging\winget\manifests\s\SeroTeknoloji\KeldoryxShellMenu\$Version"
New-Item -ItemType Directory -Force $dir | Out-Null
$header = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.{0}.$schema.schema.json`n`n"
$releaseDate = (Get-Date).ToString('yyyy-MM-dd')

$files = [ordered]@{
"$id.yaml" = ($header -f 'version') + @"
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@
"$id.installer.yaml" = ($header -f 'installer') + @"
PackageIdentifier: $id
PackageVersion: $Version
Platform:
- Windows.Desktop
MinimumOSVersion: 10.0.22000.0
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
InstallerSwitches:
  Silent: /silent
  SilentWithProgress: /silent
  InstallLocation: --dir="<INSTALLPATH>"
UpgradeBehavior: install
Dependencies:
  PackageDependencies:
  - PackageIdentifier: Microsoft.DotNet.DesktopRuntime.10
ReleaseDate: $releaseDate
Installers:
- Architecture: x64
  InstallerUrl: $url
  InstallerSha256: $sha
ManifestType: installer
ManifestVersion: $schema
"@
"$id.locale.en-US.yaml" = ($header -f 'defaultLocale') + @"
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: Sero Teknoloji
PublisherUrl: https://github.com/ozgunsero
PackageName: Keldoryx Shell Menu
PackageUrl: https://github.com/$Repo
License: MIT
LicenseUrl: https://github.com/$Repo/blob/master/LICENSE
Copyright: Copyright (c) 2026 Sero Teknoloji / Keldoryx
ShortDescription: Adds a "Special Features" entry with file and folder power tools to the Windows 11 right-click menu.
Description: |-
  Keldoryx Shell Menu adds a single entry to the Windows 11 right-click menu (optionally with a submenu) that opens a toolbox for the selected files and folders:
  force delete, secure delete, who is locking a file, folder icons and colors, permissions (ACL) with backup, path copy, SHA-256 and BLAKE3 hashing, bulk rename, file dates, folder size analysis, copying file contents to the clipboard, copy/move to favorite folders, ZIP archives, image and text conversion, file split/join, links, attributes, terminal launchers, a command palette and an operation log with undo.
Tags:
- context-menu
- explorer
- file-manager
- force-delete
- hash
- rename
- shell-extension
- windows-11
ReleaseNotesUrl: https://github.com/$Repo/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema
"@
"$id.locale.tr-TR.yaml" = ($header -f 'locale') + @"
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: tr-TR
Publisher: Şero Teknoloji
PackageName: Keldoryx Shell Menu
License: MIT
ShortDescription: Windows 11 sağ tık menüsüne dosya ve klasörler için güçlü araçlar içeren "Özel Özellikler" girdisi ekler.
ManifestType: locale
ManifestVersion: $schema
"@
}

foreach ($name in $files.Keys) {
    $text = $files[$name].Replace("`r`n", "`n")
    [IO.File]::WriteAllText((Join-Path $dir $name), $text, [Text.UTF8Encoding]::new($false))
}
Write-Host "Manifestler yazıldı: $dir"
Write-Host "SHA-256: $sha"
if (Get-Command winget -ErrorAction SilentlyContinue) {
    winget validate --manifest $dir
}
