#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

[Setup]
AppId={{9C3A6E14-4F82-4D95-A71E-5B20D84C6E11}
AppName=San AMD-Enhanced
AppVersion={#MyAppVersion}
AppVerName=San AMD-Enhanced {#MyAppVersion}
AppPublisher=san7712 (Upstream: llama-spec/larp-amd-enhanced)
AppPublisherURL=https://github.com/san7712/San-AMD-Enhanced
AppSupportURL=https://github.com/san7712/San-AMD-Enhanced/issues
AppUpdatesURL=https://github.com/san7712/San-AMD-Enhanced/releases
DefaultDirName={localappdata}\San-AMD-Enhanced
DefaultGroupName=San AMD-Enhanced
PrivilegesRequired=lowest
DisableWelcomePage=yes
DisableProgramGroupPage=yes
CloseApplications=yes
CloseApplicationsFilter=*.exe
UsePreviousAppDir=yes
OutputDir=..\dist
OutputBaseFilename=San-AMD-Enhanced-{#MyAppVersion}-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\launcher\app.ico
UninstallDisplayIcon={app}\SanLauncher.exe
VersionInfoTextVersion={#MyAppVersion}

[Tasks]
Name: "desktopicon"; Description: "Create a Desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "..\stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Dirs]
Name: "{app}\cache"
Name: "{app}\data"

[Icons]
Name: "{group}\San AMD-Enhanced"; Filename: "{app}\SanLauncher.exe"
Name: "{group}\Uninstall San AMD-Enhanced"; Filename: "{uninstallexe}"
Name: "{autodesktop}\San AMD-Enhanced"; Filename: "{app}\SanLauncher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SanLauncher.exe"; Description: "Launch San AMD-Enhanced"; Flags: nowait postinstall skipifsilent
Filename: "{app}\SanLauncher.exe"; Flags: nowait skipifnotsilent
