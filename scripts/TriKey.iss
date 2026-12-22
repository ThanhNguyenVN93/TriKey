#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif
#ifndef MyPublishDir
  #define MyPublishDir "..\dist\publish"
#endif
#ifndef MyOutputDir
  #define MyOutputDir "D:\programs"
#endif

[Setup]
AppId={{8D6B2A1E-5B9C-4E12-A9C4-2E7B7D9B4A10}
AppName=TriKey
AppVersion={#MyAppVersion}
AppPublisher=ThanhNguyenVN93
AppPublisherURL=https://github.com/ThanhNguyenVN93/frm_trikey
DefaultDirName=D:\Programs\TriKey
DefaultGroupName=TriKey
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#MyOutputDir}
OutputBaseFilename=TriKey-Setup-v{#MyAppVersion}-win-x64
SetupIconFile=..\src\TriKey.App\Assets\trikey.ico
UninstallDisplayIcon={app}\TriKey.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=TriKey.exe
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\TriKey"; Filename: "{app}\TriKey.exe"
Name: "{group}\{cm:UninstallProgram,TriKey}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\TriKey"; Filename: "{app}\TriKey.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\TriKey.exe"; Description: "{cm:LaunchProgram,TriKey}"; Flags: nowait postinstall skipifsilent

[Code]
procedure KillRunningTriKey();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM TriKey.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  KillRunningTriKey();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  KillRunningTriKey();
  Result := True;
end;
