<#
.SYNOPSIS
    Removes ZSWatchDog installed by Install.ps1 for the current user.

.PARAMETER RemoveConfig
    Also delete the configuration in %AppData%\ZSWatchDog.

.PARAMETER Quiet
    No confirmation or message boxes (for scripted uninstalls).
#>
[CmdletBinding()]
param(
    [switch]$RemoveConfig,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$AppName      = 'ZSWatchDog'
$RunKey       = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$UninstallKey = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ZSWatchDog'
$ShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'ZSWatchDog.lnk'
$ConfigDir    = Join-Path $env:APPDATA 'ZSWatchDog'

# Prefer the location recorded at install time; fall back to the default.
$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\ZSWatchDog'
$recorded = Get-ItemProperty -Path $UninstallKey -Name InstallLocation -ErrorAction SilentlyContinue
if ($recorded -and $recorded.InstallLocation) { $InstallDir = $recorded.InstallLocation }

if (-not $Quiet) {
    Add-Type -AssemblyName System.Windows.Forms
    $answer = [System.Windows.Forms.MessageBox]::Show(
        "Uninstall ZSWatchDog from`n$InstallDir ?", 'ZSWatchDog', 'YesNo', 'Question')
    if ($answer -ne 'Yes') { exit 0 }
}

try {
    $running = @(Get-Process -Name $AppName -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        Write-Host 'Stopping running ZSWatchDog...'
        $running | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 700
    }

    Remove-ItemProperty -Path $RunKey -Name $AppName -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $ShortcutPath) { Remove-Item -LiteralPath $ShortcutPath -Force }
    if (Test-Path -Path $UninstallKey) { Remove-Item -Path $UninstallKey -Recurse -Force }

    if ($RemoveConfig -and (Test-Path -LiteralPath $ConfigDir)) {
        Remove-Item -LiteralPath $ConfigDir -Recurse -Force
    }

    if (Test-Path -LiteralPath $InstallDir) {
        # Leave the folder first so it is not this process's working directory.
        Set-Location -LiteralPath $env:TEMP
        try {
            Remove-Item -LiteralPath $InstallDir -Recurse -Force
        }
        catch {
            # Something still holds a file (e.g. the exe is shutting down): retry after we exit.
            $cmd = "/c timeout /t 3 /nobreak >nul & rmdir /s /q `"$InstallDir`""
            Start-Process -FilePath 'cmd.exe' -ArgumentList $cmd -WindowStyle Hidden
        }
    }

    $message = 'ZSWatchDog was uninstalled.'
    if (-not $RemoveConfig) { $message += "`nSettings were kept in $ConfigDir." }
    Write-Host $message
    if (-not $Quiet) {
        [void][System.Windows.Forms.MessageBox]::Show($message, 'ZSWatchDog', 'OK', 'Information')
    }
}
catch {
    $err = "Uninstall failed: $($_.Exception.Message)"
    Write-Error $err -ErrorAction Continue
    if (-not $Quiet) {
        [void][System.Windows.Forms.MessageBox]::Show($err, 'ZSWatchDog', 'OK', 'Error')
    }
    exit 1
}
