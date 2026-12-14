; ZSWatchDog - Inno Setup script (per-user install, no administrator rights).
;
; Built by installer/build.ps1 -Setup, which passes:
;   /DAppVersion=1.2.0  /DSourceDir=<folder with the self-contained ZSWatchDog.exe>  /DOutputDir=<publish folder>

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\ZSWatchDog-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

#define AppName "ZSWatchDog"
#define AppExe  "ZSWatchDog.exe"

[Setup]
; Keep AppId stable forever: upgrades and the uninstaller are matched by it.
AppId={{6F2B1C1E-5B7A-4C1D-9E35-2D8A0F7C4B91}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL=https://github.com/pavolbogdan-soft/ZSWatchDog
AppSupportURL=https://github.com/pavolbogdan-soft/ZSWatchDog/issues
AppUpdatesURL=https://github.com/pavolbogdan-soft/ZSWatchDog/releases
VersionInfoVersion={#AppVersion}
; Per-user install: {autopf} resolves to %LocalAppData%\Programs, same as Install.ps1.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=ZSWatchDog-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The tray app has no window, so Restart Manager cannot close it; [Code] stops it instead.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Start {#AppName} automatically after Windows sign-in"; GroupDescription: "Startup:"

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "Zscaler watchdog in the system tray"

[Registry]
; Same value the app manages from its tray menu ("Spustiť po štarte Windows").
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden waituntilterminated; RunOnceId: "StopZSWatchDog"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Unticking the autostart task on upgrade must also remove an existing Run value.
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
end;
