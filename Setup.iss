[Setup]
AppId=Songwriter.Sufler.Desktop541
AppName=Суфлёр 5.4.1
AppVersion=5.4.1
AppPublisher=Songwriter Sufler
DefaultDirName={localappdata}\Programs\Songwriter Sufler 5.4.1
DefaultGroupName=Суфлёр 5.4.1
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
Name: "{userdesktop}\Суфлёр 5.4.1"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
Name: "{userprograms}\Суфлёр 5.4.1"; Filename: "{app}\Sufler.exe"; WorkingDir: "{app}"
[Run]
Filename: "{app}\Sufler.exe"; Description: "Открыть Суфлёр 5.4.1"; Flags: nowait postinstall skipifsilent


[Code]
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Target: String;
begin
  Result := True;
  if CurPageID = wpSelectDir then begin
    Target := AddBackslash(WizardDirValue);
    if FileExists(Target + 'Sufler.exe') and not FileExists(Target + 'sufler541.marker') then begin
      MsgBox('В этой папке уже установлен другой Суфлёр. Выбери отдельную папку для версии 5.4.1.', mbError, MB_OK);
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
  if FileExists(Target + 'Sufler.exe') and not FileExists(Target + 'sufler541.marker') then
    Result := 'Для Суфлёра 5.4.1 нужна отдельная папка.';
end;
