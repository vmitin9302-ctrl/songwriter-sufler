[Setup]
AppId=Songwriter.Sufler.Desktop4
AppName=Суфлёр 4
AppVersion=4.3.1
AppPublisher=Songwriter Sufler
DefaultDirName={localappdata}\Programs\Songwriter Sufler 4
DefaultGroupName=Суфлёр 4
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
[InstallDelete]
Type: files; Name: "{app}\Rehearsal\Sufler-Rehearsal.html"
Type: files; Name: "{app}\Rehearsal\licenses\Liquid-Glass.txt"
Type: files; Name: "{app}\Rehearsal\licenses\React.txt"
Type: files; Name: "{app}\Rehearsal\licenses\Manrope-OFL.txt"
Type: dirifempty; Name: "{app}\Rehearsal\licenses"
Type: dirifempty; Name: "{app}\Rehearsal"
[Icons]
Name: "{userdesktop}\Суфлёр 4"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
Name: "{userprograms}\Суфлёр 4"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
[Run]
Filename: "{app}\Sufler.exe"; Description: "Открыть Суфлёр 4"; Flags: nowait postinstall skipifsilent


[Code]
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Target: String;
begin
  Result := True;
  if CurPageID = wpSelectDir then begin
    Target := AddBackslash(WizardDirValue);
    if FileExists(Target + 'Sufler.exe') and not FileExists(Target + 'sufler4.marker') then begin
      MsgBox('В этой папке уже установлен другой Суфлёр. Выбери отдельную папку для версии 4.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target: String;
begin
  Target := AddBackslash(WizardDirValue);
  Result := '';
  if FileExists(Target + 'Sufler.exe') and not FileExists(Target + 'sufler4.marker') then
    Result := 'Для Суфлёра 4 нужна отдельная папка.';
end;
