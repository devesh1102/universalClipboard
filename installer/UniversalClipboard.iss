#define AppName "UniversalClipboard"
#if Ver < EncodeVer(6, 6, 0)
  #error Inno Setup 6.6 or newer is required for consistent DPI sizing.
#endif
#ifndef AppVersion
#define AppVersion "1.0.0"
#endif
#ifndef VersionInfoVersion
#define VersionInfoVersion "1.0.0.0"
#endif
#ifndef SourceDir
#define SourceDir "..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
#define OutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{8F6B42B8-7F38-4D86-A7B7-B7D3B4B3B5E2}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#VersionInfoVersion}
VersionInfoProductVersion={#VersionInfoVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
WizardStyle=modern
WizardSizePercent=100
WizardKeepAspectRatio=yes
OutputDir={#OutputDir}
OutputBaseFilename=UniversalClipboard-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\UniversalClipboard.exe
CloseApplications=yes
CloseApplicationsFilter=UniversalClipboard.exe

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "systemclipboardsync"; Description: "Keep Windows clipboard updated from synced clips (for Win+V history)"; Flags: unchecked

[Icons]
Name: "{group}\UniversalClipboard"; Filename: "{app}\UniversalClipboard.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\UniversalClipboard.exe"; Description: "Launch UniversalClipboard"; Parameters: "{code:GetLaunchParameters}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
procedure StopRunningInstance();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM UniversalClipboard.exe',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningInstance();
  Result := '';
end;

function GetLaunchParameters(Param: String): String;
begin
  if WizardIsTaskSelected('systemclipboardsync') then
    Result := '--enable-system-clipboard-sync'
  else
    Result := '';
end;
