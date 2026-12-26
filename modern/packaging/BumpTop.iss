; Inno Setup script for BumpTop, modelled on Event Labs'. Build it through build-release.ps1,
; which publishes the app first and passes the version in.

#define AppName "BumpTop"
#define AppExe "BumpTop.exe"

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
; Never change AppId: it is what ties an update to the installation it replaces.
AppId={{D9D8ADF3-E8A6-4245-AFB2-129E16A0E3CD}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Protagonist Labs
VersionInfoVersion={#AppVersion}
; Per machine, in the studio's common folder: installing and every update ask for UAC.
PrivilegesRequired=admin
DefaultDirName={autopf}\ProtagonistLabs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
; "Start with Windows" and the room's layout are the signed-in user's, on purpose
UsedUserAreasWarning=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
RestartApplications=no
OutputDir=..\publish
OutputBaseFilename=BumpTop-v{#AppVersion}-setup
SetupIconFile=..\assets\bumptop.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; the build passes the "certum" sign tool when the certificate is there; Inno signs the installer and the uninstaller
#ifdef Signed
SignTool=certum
SignedUninstaller=yes
#endif

[Languages]
; English only, as the app is; the studio's other languages come with the app's translation
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\publish\stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"

[Registry]
; the app's own "Start with Windows" writes this value; uninstalling takes it away
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: dontcreatekey uninsdeletevalue

[Run]
; Through explorer.exe, so it runs as the signed-in user: an elevated room would get no drag and drop from Explorer.
Filename: "{win}\explorer.exe"; Parameters: """{app}\{#AppExe}"""; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

; The layout in %APPDATA%\BumpTop stays after an uninstall: a later install opens the room as it was.

[Code]
{ Asks the running room to close, so it saves where things are; only then stops one that did not. }
procedure StopApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode = 128 then exit;      { not running }
  Sleep(1500);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopApp();
  Result := True;
end;
