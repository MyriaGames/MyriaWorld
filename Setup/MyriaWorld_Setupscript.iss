; Myria World (Mono client) Inno Setup script (FG7), modelled on Myria.Wpf/Setup/myriaRPG_Setupscript.iss.
; release.ps1 publishes the client self-contained for win-x64 (a folder, not single-file: MonoGame
; loads its Content folder from disk) and passes /DMyAppVersion=x.y.z and /DPublishDir=<folder>.
#ifndef MyAppVersion
  #define MyAppVersion "0.3.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\bin\publish-win-x64"
#endif

#define MyAppName "Myria World (Alpha)"
#define MyAppPublisher "Rhyen"
#define MyAppExeName "Myria.Mono.exe"

[Setup]
; Its own AppId: installs next to Myria RPG (WPF), never over it.
AppId={{7C2E9D41-5B8A-4F36-9E07-3D1A6B2C8F54}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\MyriaWorld
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=.
OutputBaseFilename=MyriaWorld_Setup
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\Icon.ico
InfoBeforeFile=AlphaDisclaimer.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Everything from the publish folder, Content\ and Data\ with their subfolders. overwritereadonly:
; Inno otherwise skips read-only destination files (a data file would silently never update).
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion overwritereadonly recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Myria World"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\Myria World"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
; Silent install = the in-game update (UpdateService runs this with /VERYSILENT and quits): start the
; new version once every file is in place.
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Flags: nowait runasoriginaluser; Check: WizardSilent
