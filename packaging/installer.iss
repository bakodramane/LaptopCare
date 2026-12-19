; LaptopCare per-user Windows installer (Inno Setup 7).
; Build from the verified staged portable payload:
;   ISCC.exe /DStageDir="<absolute stage dir>" /DOutputDir="<absolute output dir>" /DAppVersion="0.1.0" packaging\installer.iss
; The installer does not rebuild or add application binaries. It packages the
; verified stage, adds no launch-at-sign-in, service, scheduled task, file
; association, telemetry or updater, and never launches the app itself.

#ifndef StageDir
  #define StageDir "..\artifacts\portable-package"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}
AppName=LaptopCare
AppVersion={#AppVersion}
AppVerName=LaptopCare {#AppVersion}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=LaptopCare
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription=LaptopCare per-user installer (unsigned development build)
DefaultDirName={autopf}\LaptopCare
DefaultGroupName=LaptopCare
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=LaptopCare-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=yes
UninstallDisplayName=LaptopCare
UninstallDisplayIcon={app}\LaptopCare.exe
UsePreviousAppDir=yes
AppMutex=LaptopCare.AppMutex
SetupMutex=LaptopCare.SetupMutex
CloseApplications=no
RestartApplications=no

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\LaptopCare"; Filename: "{app}\LaptopCare.exe"; WorkingDir: "{app}"; Comment: "LaptopCare maintenance dashboard"

; No [Registry], [Tasks], [Run], [UninstallRun] or [UninstallDelete] entries.
; The Start-menu shortcut is installer-owned and removed by the uninstaller.
; LaptopCare settings, history and exported reports live elsewhere and are kept.
