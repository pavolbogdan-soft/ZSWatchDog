<#
.SYNOPSIS
    Installs ZSWatchDog for the current user (no administrator rights required).

.DESCRIPTION
    - copies ZSWatchDog.exe to %LocalAppData%\Programs\ZSWatchDog
    - creates a Start Menu shortcut
    - enables autostart via HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run
    - registers the app in "Installed apps" (Settings > Apps) with an uninstaller
    - starts the app in the system tray

    Running it again upgrades an existing installation in place.

.PARAMETER NoAutostart
    Do not start ZSWatchDog automatically after Windows sign-in.

.PARAMETER NoStart
    Do not start ZSWatchDog when the installation finishes.

.PARAMETER Quiet
    No message box at the end (for scripted installs).
#>
[CmdletBinding()]
param(
    [switch]$NoAutostart,
    [switch]$NoStart,
    [switch]$Quiet,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ZSWatchDog')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$AppName      = 'ZSWatchDog'
$ExeName      = 'ZSWatchDog.exe'
$RunKey       = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$UninstallKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ZSWatchDog'
$ShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'ZSWatchDog.lnk'

function Stop-ZSWatchDog {
    $running = @(Get-Process -Name $AppName -ErrorAction SilentlyContinue)
    if ($running.Count -eq 0) { return }

    Write-Host 'Stopping running ZSWatchDog...'
    foreach ($p in $running) {
        # Ask nicely first so the tray icon disappears cleanly, then force.
        [void]$p.CloseMainWindow()
    }
    Start-Sleep -Milliseconds 500
    Get-Process -Name $AppName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}

try {
    $sourceExe = Join-Path $PSScriptRoot $ExeName
    if (-not (Test-Path -LiteralPath $sourceExe)) {
        throw "$ExeName was not found next to Install.ps1. Extract the whole ZIP package first."
    }

    Stop-ZSWatchDog

    Write-Host "Installing to $InstallDir ..."
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

    foreach ($file in $ExeName, 'Uninstall.ps1', 'Uninstall.cmd') {
        $src = Join-Path $PSScriptRoot $file
        if (Test-Path -LiteralPath $src) {
            Copy-Item -LiteralPath $src -Destination $InstallDir -Force
        }
    }

    $installedExe = Join-Path $InstallDir $ExeName

    # Files extracted from a downloaded ZIP carry the "mark of the web"; remove it so SmartScreen
    # does not prompt on every autostart.
    Get-ChildItem -LiteralPath $InstallDir -File | Unblock-File -ErrorAction SilentlyContinue

    # Start Menu shortcut
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $installedExe
    $shortcut.WorkingDirectory = $InstallDir
    $shortcut.IconLocation = "$installedExe,0"
    $shortcut.Description = 'Zscaler watchdog in the system tray'
    $shortcut.Save()
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell)

    # Autostart (same value the app itself manages from its tray menu)
    if ($NoAutostart) {
        Remove-ItemProperty -Path $RunKey -Name $AppName -ErrorAction SilentlyContinue
    }
    else {
        New-Item -Path $RunKey -Force | Out-Null
        Set-ItemProperty -Path $RunKey -Name $AppName -Value "`"$installedExe`""
    }

    # "Installed apps" entry
    $version = (Get-Item -LiteralPath $installedExe).VersionInfo.ProductVersion
    if ([string]::IsNullOrWhiteSpace($version)) { $version = '1.0.0' }
    $version = ($version -split '\+')[0]   # strip SourceLink commit suffix
    $sizeKb = [int][Math]::Ceiling(((Get-ChildItem -LiteralPath $InstallDir -File | Measure-Object -Property Length -Sum).Sum) / 1KB)
    $uninstallCmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'Uninstall.ps1')`""

    New-Item -Path $UninstallKey -Force | Out-Null
    $props = @{
        DisplayName          = $AppName
        DisplayVersion       = $version
        Publisher            = $AppName
        DisplayIcon          = "$installedExe,0"
        InstallLocation      = $InstallDir
        UninstallString      = $uninstallCmd
        QuietUninstallString = "$uninstallCmd -Quiet"
    }
    foreach ($name in $props.Keys) {
        Set-ItemProperty -Path $UninstallKey -Name $name -Value $props[$name]
    }
    New-ItemProperty -Path $UninstallKey -Name 'EstimatedSize' -PropertyType DWord -Value $sizeKb -Force | Out-Null
    New-ItemProperty -Path $UninstallKey -Name 'NoModify' -PropertyType DWord -Value 1 -Force | Out-Null
    New-ItemProperty -Path $UninstallKey -Name 'NoRepair' -PropertyType DWord -Value 1 -Force | Out-Null

    if (-not $NoStart) {
        Start-Process -FilePath $installedExe -WorkingDirectory $InstallDir
    }

    $message = "ZSWatchDog $version was installed to:`n$InstallDir"
    if (-not $NoStart) { $message += "`n`nThe app is running in the system tray." }
    Write-Host $message

    if (-not $Quiet) {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show($message, 'ZSWatchDog', 'OK', 'Information')
    }
}
catch {
    $err = "Installation failed: $($_.Exception.Message)"
    Write-Error $err -ErrorAction Continue
    if (-not $Quiet) {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show($err, 'ZSWatchDog', 'OK', 'Error')
    }
    exit 1
}
