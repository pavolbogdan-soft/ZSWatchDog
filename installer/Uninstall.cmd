@echo off
rem Uninstalls ZSWatchDog. Add -RemoveConfig to also delete settings.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Uninstall.ps1" %*
