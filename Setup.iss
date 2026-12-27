[Setup]
AppId=Songwriter.Sufler.Desktop
AppName=Суфлёр
AppVersion=2.1.7
AppPublisher=Songwriter Sufler
DefaultDirName={localappdata}\Programs\Songwriter Sufler
DefaultGroupName=Суфлёр
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=Sufler.ico
UninstallDisplayIcon={app}\Sufler.exe
OutputDir=dist
OutputBaseFilename=Sufler-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
[Files]
Source: "work\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{userdesktop}\Суфлёр"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
Name: "{userprograms}\Суфлёр"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
[Run]
Filename: "{app}\Sufler.exe"; Description: "Открыть Суфлёр"; Flags: nowait postinstall skipifsilent
