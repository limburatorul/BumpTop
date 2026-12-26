; Inno Setup script for Desk Labs, modelled on Event Labs'. Build it through build-release.ps1,
; which publishes the app first and passes the version in.

#define AppName "Desk Labs"
#define AppExe "DeskLabs.exe"

#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif

[Setup]
; Never change AppId: it is what ties an update to the installation it replaces.
AppId={{1DBFACA2-2486-4FF0-B10A-72E590461D5E}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Protagonist Labs
AppPublisherURL=https://protagonistlabs.app/desklabs/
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
OutputBaseFilename=DeskLabs-v{#AppVersion}-setup
SetupIconFile=..\assets\desklabs.ico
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
; An update from inside the app is silent: it opens the room again by itself.
Filename: "{win}\explorer.exe"; Parameters: """{app}\{#AppExe}"""; Flags: nowait runasoriginaluser; Check: WizardSilent

; The layout in %APPDATA%\DeskLabs stays after an uninstall: a later install opens the room as it was.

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

{ An update that ends without installing has already closed the room: open the one that is there again. }
var
  Closed, Installed: Boolean;

<event('CurStepChanged')>
procedure NoteStep(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then Closed := True;
  if CurStep = ssPostInstall then Installed := True;
end;

procedure DeinitializeSetup();
var
  ResultCode: Integer;
begin
  if WizardSilent and Closed and not Installed and FileExists(ExpandConstant('{app}\{#AppExe}')) then
    ExecAsOriginalUser(ExpandConstant('{win}\explorer.exe'), '"' + ExpandConstant('{app}\{#AppExe}') + '"', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
end;
