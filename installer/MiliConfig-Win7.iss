#define MyAppName "MiliConfig Desktop (Windows 7 Legacy)"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "MiliConfig"
#define MyAppExeName "MiliConfig.exe"

[Setup]
AppId={{8C7E5A12-3D7E-4C59-B75D-56E4C8A73C22}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\MiliConfig Desktop
DefaultGroupName=MiliConfig Desktop
AllowNoIcons=yes
OutputDir=..\dist
OutputBaseFilename=MiliConfig-Desktop-Win7-SP1-x64-Setup
SetupIconFile=..\src\MiliConfig.Desktop\Assets\app_icon.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=6.1sp1
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\dist\win7-sp1-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\MiliConfig Desktop"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\MiliConfig Desktop"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,MiliConfig Desktop}"; Flags: nowait postinstall skipifsilent
