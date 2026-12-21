# Kayıt betiklerinin ortak sabitleri ve yardımcıları (dot-source edilir).

$Clsid = '{7394CFC1-E3FC-4FD6-9153-F281A3186D9A}'
$VerbName = 'KeldoryxShellMenu'
$VerbTargets = @('*', 'Directory', 'Directory\Background', 'Drive')
$ShellExtDll = 'Keldoryx.ShellMenu.ShellExt.dll'
$AppExe = 'Keldoryx.ShellMenu.App.exe'
$ElevatedExe = 'Keldoryx.ShellMenu.Elevated.exe'
$PackageName = 'SeroTeknoloji.Keldoryx.ShellMenu'
$StateKeyPath = 'Software\Keldoryx\ShellMenu\Install'

function Open-StateKey { [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($StateKeyPath) }

function Register-ComClass([string]$DllPath) {
    # PowerShell'in registry sağlayıcısı '*' karakterini joker sayar; doğrudan .NET API kullanılır.
    $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Classes\CLSID\$Clsid")
    $k.SetValue('', 'Keldoryx Shell Menu - Özel Özellikler'); $k.Close()
    $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Classes\CLSID\$Clsid\InprocServer32")
    $k.SetValue('', $DllPath); $k.SetValue('ThreadingModel', 'Apartment'); $k.Close()
}

function Register-Verb([string]$Target) {
    $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Classes\$Target\shell\$VerbName")
    $k.SetValue('ExplorerCommandHandler', $Clsid)
    $k.SetValue('MultiSelectModel', 'Player')   # 15 öğe sınırını kaldırır
    $k.SetValue('Position', 'Middle')
    $k.Close()
}

function Unregister-All {
    $cu = [Microsoft.Win32.Registry]::CurrentUser
    foreach ($t in $VerbTargets) { $cu.DeleteSubKeyTree("Software\Classes\$t\shell\$VerbName", $false) }
    $cu.DeleteSubKeyTree("Software\Classes\CLSID\$Clsid", $false)
}

function Test-IsAdmin {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-SdkTool([string]$Name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $tool = Get-ChildItem $kits -Directory -ErrorAction SilentlyContinue | Where-Object Name -like '10.*' |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$Name" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $tool) { throw "$Name bulunamadı (Windows SDK gerekli)." }
    $tool
}

function Invoke-ShellAssocChanged {
    if (-not ('Keldoryx.ShellNotify' -as [type])) {
        Add-Type -Namespace Keldoryx -Name ShellNotify -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int wEventId, uint uFlags, System.IntPtr dwItem1, System.IntPtr dwItem2);
'@
    }
    [Keldoryx.ShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)  # SHCNE_ASSOCCHANGED
}

function Stop-Explorer {
    Write-Host 'Explorer yeniden başlatılıyor (DLL kilidini bırakmak için)...'
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
}

function Start-Explorer {
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
}
