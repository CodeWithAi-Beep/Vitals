; Vitals installer — per-user, no administrator prompt, no .NET prerequisite.
; Build with ..\installer\Build-Installer.ps1 (or ISCC.exe /DAppVersion=1.4.2 Vitals.iss).

#ifndef AppVersion
  #define AppVersion "1.4.2"
#endif

#define AppName "Vitals"
#define AppPublisher "Vitals"
#define AppExeName "Vitals.exe"

[Setup]
AppId={{B0137A7A-3182-430D-982F-404A4A8300C1}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=Copyright (C) 2026 {#AppPublisher}
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
DisableStartupPrompt=yes
PrivilegesRequired=lowest
OutputDir=..\release
OutputBaseFilename=Vitals-{#AppVersion}-Setup
SetupIconFile=..\Assets\vitals.ico
WizardImageFile=assets\wizard.bmp
WizardSmallImageFile=assets\wizard-small.bmp
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
#ifndef TestMode
AppMutex=Local\Vitals.SingleInstance
#endif
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousTasks=yes
ShowLanguageDialog=no
SetupLogging=yes
ChangesAssociations=no
ChangesEnvironment=no
DirExistsWarning=no
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoCopyright=Copyright (C) 2026 {#AppPublisher}
VersionInfoOriginalFileName=Vitals-{#AppVersion}-Setup.exe

[Messages]
SetupAppRunningError=Setup has detected that Vitals is still running.%n%nRight-click the Vitals icon in the notification area and choose Exit Vitals, then click OK to continue. Exiting Vitals restores any active gaming boost.
UninstallAppRunningError=Uninstall has detected that Vitals is still running.%n%nRight-click the Vitals icon in the notification area and choose Exit Vitals, then click OK to continue.

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "Smart PC care, with you in control"
Name: "{autoprograms}\{#AppName}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "Smart PC care, with you in control"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent
