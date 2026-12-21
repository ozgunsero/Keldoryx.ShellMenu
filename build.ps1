<#
.SYNOPSIS
  Keldoryx Shell Menu'nün tamamını derler: C++ shell eklentisi (MSBuild/v145) + .NET 10 Core/App/Elevated + birim testleri.
  Tüm çıktılar artifacts\bin\<Configuration>\ altında toplanır.

.EXAMPLE
  pwsh ./build.ps1                         # Release derle + test
  pwsh ./build.ps1 -SkipTests
  pwsh ./build.ps1 -Register               # derle, test et, Classic kayıt
  pwsh ./build.ps1 -Register -Mode Sparse  # derle, test et, Win11 yeni menü (sparse MSIX)
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')] [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$Register,
    [ValidateSet('Classic', 'Sparse')] [string]$Mode = 'Classic',
    # Varsayılan v145 (VS 2026). GitHub Actions'taki VS 2022 için: -PlatformToolset v143
    [string]$PlatformToolset
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

function Step([string]$m) { Write-Host "`n==> $m" -ForegroundColor Cyan }

Step 'MSBuild bulunuyor'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'C++ (MSVC) araç takımı yüklü Visual Studio bulunamadı.' }
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\amd64\MSBuild.exe'

Step "Shell eklentisi (C++/WRL, $Configuration|x64)"
$toolsetArg = if ($PlatformToolset) { "/p:PlatformToolset=$PlatformToolset" } else { $null }
& $msbuild (Join-Path $root 'src\Keldoryx.ShellMenu.ShellExt\Keldoryx.ShellMenu.ShellExt.vcxproj') `
    /p:Configuration=$Configuration /p:Platform=x64 /nologo /v:m /m $toolsetArg
if ($LASTEXITCODE -ne 0) {
    throw "Shell eklentisi derlenemedi. DLL Explorer'da yüklüyse: pwsh scripts/unregister.ps1 -RestartExplorer"
}

Step '.NET: Core + Elevated + App'
dotnet build (Join-Path $root 'src\Keldoryx.ShellMenu.App\Keldoryx.ShellMenu.App.csproj') -c $Configuration -nologo -v q
if ($LASTEXITCODE -ne 0) { throw '.NET derlemesi başarısız.' }

if (-not $SkipTests) {
    Step 'Birim testleri'
    dotnet test --project (Join-Path $root 'tests\Keldoryx.ShellMenu.Core.Tests') -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Birim testleri başarısız.' }
}

$bin = Join-Path $root "artifacts\bin\$Configuration"
Step "Çıktı: $bin"
Get-ChildItem $bin -File | Where-Object { $_.Name -like 'Keldoryx.ShellMenu.*' -and $_.Extension -in '.dll', '.exe' } | ForEach-Object { '{0,-45} {1,10:N0} B' -f $_.Name, $_.Length }

if ($Register) {
    Step "Kayıt ($Mode)"
    & (Join-Path $root 'scripts\register.ps1') -Mode $Mode -Configuration $Configuration
}
