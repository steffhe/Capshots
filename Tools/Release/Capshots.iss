; Capshots Windows installer wizard. Built on Windows by Tools/Release/package-windows.sh with ISCC:
;   ISCC /DAppVersion=1.2.3 /DPayload=<Velopack Setup.exe> /O<dir> /F<name> Capshots.iss
; The player chooses the install folder; the wizard then runs the release's Velopack Setup.exe
; silently with --installto, so the layout, shortcuts, Apps & Features entry, uninstaller and
; launcher updates are exactly those of a direct Velopack install. Inno itself registers nothing.
#ifndef AppVersion
  #error Define AppVersion (/DAppVersion=1.2.3)
#endif
#ifndef Payload
  #error Define Payload (/DPayload=path\to\Velopack-Setup.exe)
#endif

; Velopack's package id: its uninstall key records an existing installation's folder
#ifndef PackId
  #define PackId "HelgelandGames.Capshots"
#endif
#define LauncherMutex "Local\HelgelandGames.Capshots.Launcher"

[Setup]
AppId={#PackId}.Installer
AppName=Capshots
AppVersion={#AppVersion}
AppVerName=Capshots {#AppVersion}
AppPublisher=HelgelandGames
AppPublisherURL=https://github.com/steffhe/Capshots
; Per-user, like Velopack: updates later rewrite this folder without administrator rights
PrivilegesRequired=lowest
DefaultDirName={code:DefaultInstallDir}
AppendDefaultDirName=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
Uninstallable=no
CreateUninstallRegKey=no
SetupIconFile=..\..\Launcher\Capshots.ico
WizardSmallImageFile=..\..\Launcher\Capshots.png
WizardImageFile=WizardImage.png
WizardImageStretch=no
WizardImageBackColor=$2A1A10
WizardStyle=modern
ShowLanguageDialog=no
; The payload is already compressed
Compression=none
SolidCompression=no
OutputDir=Output
OutputBaseFilename=Capshots-{#AppVersion}-Setup

[Messages]
WelcomeLabel2=This will install Capshots {#AppVersion} on your computer.%n%nThe Capshots launcher keeps the game up to date. Your profile and settings are kept when you reinstall or update.
SelectDirDesc=Where should Capshots be installed?
SelectDirLabel3=Capshots will be installed in the following folder. Pick a folder on any drive you can write to.
ReadyLabel2a=Click Install to install Capshots. A desktop and Start menu shortcut will be created.
FinishedLabelNoIcons=Capshots is installed. Start it from the desktop or Start menu shortcut.

[Files]
Source: "{#Payload}"; DestName: "CapshotsVelopackSetup.exe"; Flags: dontcopy

[Run]
Filename: "{app}\current\Capshots.Launcher.exe"; Description: "Launch Capshots"; Flags: postinstall nowait skipifsilent

[Code]
function ExistingInstallDir(var Dir: String): Boolean;
begin
  Result := RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#PackId}', 'InstallLocation', Dir)
    and (Dir <> '') and FileExists(AddBackslash(Dir) + 'Update.exe');
  if Result then Dir := RemoveBackslashUnlessRoot(Dir);
end;

function DefaultInstallDir(Param: String): String;
begin
  if not ExistingInstallDir(Result) then
    Result := ExpandConstant('{localappdata}\Programs\Capshots');
end;

// Writable without elevation? Program Files, for example, would also block every later update.
function CanWrite(Dir: String): Boolean;
var
  Created: Boolean;
  Probe: String;
begin
  Created := not DirExists(Dir);
  Result := ForceDirectories(Dir);
  if not Result then exit;
  Probe := AddBackslash(Dir) + 'capshots-write-test.tmp';
  Result := SaveStringToFile(Probe, 'ok', False);
  DeleteFile(Probe);
  if Created then RemoveDir(Dir);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Existing, Chosen: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then exit;
  Chosen := RemoveBackslashUnlessRoot(WizardDirValue);
  if ExistingInstallDir(Existing) and (CompareText(Existing, Chosen) <> 0) then
  begin
    MsgBox('Capshots is already installed in:' + #13#10 + Existing + #13#10#13#10 +
      'To move it, uninstall Capshots first (Settings > Apps), then run Setup again. ' +
      'Your profile is kept.', mbInformation, MB_OK);
    Result := False;
    exit;
  end;
  if not CanWrite(Chosen) then
  begin
    MsgBox('Setup can''t write to this folder without administrator rights:' + #13#10 + Chosen + #13#10#13#10 +
      'Choose another folder, for example on another drive or in your user folder.', mbError, MB_OK);
    Result := False;
  end;
end;

// Runs the Velopack installer into the chosen folder before the (empty) file copy step
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if CheckForMutexes('{#LauncherMutex}') then
  begin
    Result := 'Capshots is running. Close the Capshots launcher and game, then click Back and Next to try again.';
    exit;
  end;
  WizardForm.PreparingLabel.Caption := 'Installing Capshots. This can take a minute...';
  WizardForm.PreparingLabel.Visible := True;
  ExtractTemporaryFile('CapshotsVelopackSetup.exe');
  if not Exec(ExpandConstant('{tmp}\CapshotsVelopackSetup.exe'),
      '--silent --installto "' + RemoveBackslashUnlessRoot(ExpandConstant('{app}')) + '"',
      '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := 'The Capshots installer could not be started: ' + SysErrorMessage(Code)
  else if Code <> 0 then
    Result := Format('Capshots could not be installed (error %d). Check that the folder is writable and has enough free space, then try again.', [Code])
  else if not FileExists(ExpandConstant('{app}\current\Capshots.Launcher.exe')) then
    Result := 'Capshots could not be installed: the launcher is missing after installation.';
end;
