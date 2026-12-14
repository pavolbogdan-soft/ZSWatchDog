ZSWatchDog - installation
=========================

ZSWatchDog runs as a per-user background app in the system tray (not a Windows Service:
a service cannot show a tray icon). No administrator rights are needed to install it.

Install
  1. Extract the whole ZIP to any folder.
  2. Double-click Install.cmd
     - copies ZSWatchDog.exe to %LocalAppData%\Programs\ZSWatchDog
     - adds a Start Menu shortcut
     - starts it automatically after Windows sign-in
     - adds it to Settings > Apps > Installed apps
     - starts it right away
  Options: Install.cmd -NoAutostart   (no start after sign-in)
           Install.cmd -NoStart       (do not launch now)
           Install.cmd -Quiet         (no message boxes)
  Running Install.cmd again upgrades an existing installation.

Uninstall
  Settings > Apps > Installed apps > ZSWatchDog > Uninstall
  or run Uninstall.cmd (add -RemoveConfig to also delete %AppData%\ZSWatchDog).

The Kill Switch inside the app still asks for administrator rights (UAC) when used.
