; Daxon installer (Inno Setup 6). Installs the tray host and the settings app for the current user; no administrator rights needed.
;
; Built by the release workflow (and by CI, as a test) from the published package folder:
;   ISCC.exe /DAppVersion=0.1.0 /DSourceDir=<repo>\artifacts\package /DOutputDir=<repo>\artifacts installer\Daxon.iss
;
; Settings, contacts and learned aliases live in %APPDATA%\Daxon, and speech models, caches and usage in %LOCALAPPDATA%\Daxon. Upgrades
; never touch them. Uninstalling offers to remove them, and keeps them unless you say yes.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\package"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "Daxon"
#define HostExe "Daxon.TrayHost.exe"
#define SettingsExe "Daxon.Settings.exe"

[Setup]
; The AppId identifies Daxon to Windows across versions, so upgrades replace it in place. Never change it.
AppId={{5E0FBFF0-C0AC-4136-94CE-915BBB1722BA}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
; Per-user install: no UAC prompt, and the files sit next to the user's own settings.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
; The folder is fixed: it holds nothing but Daxon, which is what lets [InstallDelete] clear it safely on an upgrade.
DisableDirPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 version 2004 (build 19041) or later, as the README says.
MinVersion=10.0.19041
LicenseFile=EULA.txt
SetupIconFile=..\src\Daxon.Settings\Assets\Daxon.ico
UninstallDisplayIcon={app}\{#HostExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
OutputDir={#OutputDir}
OutputBaseFilename=Daxon-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
; Daxon is closed by the [Code] below (it has no window that Restart Manager could ask to close).
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start Daxon when I sign in to Windows"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
; The whole published package: the Native AOT host, the self-contained settings app with its .NET runtime, and the docs.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Files left by an older version that the new package no longer has would otherwise linger; the package folder is ours alone.
Type: filesandordirs; Name: "{app}\*"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#HostExe}"; Comment: "Hold Ctrl+Win and speak"
Name: "{autoprograms}\{#AppName} Settings"; Filename: "{app}\{#SettingsExe}"; Comment: "Daxon settings and speech models"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#HostExe}"; Tasks: desktopicon

[Registry]
; Start at sign-in when the task is chosen, and remove the entry on a later install where it is not.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#HostExe}"""; Flags: uninsdeletevalue; Tasks: startup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: deletevalue; Tasks: not startup

[Run]
; Daxon needs a speech model before it can listen, and models are installed from Settings.
Filename: "{app}\{#SettingsExe}"; Description: "Open Daxon Settings (install a speech model here first)"; Flags: nowait postinstall skipifsilent; Check: not HasSpeechModel
Filename: "{app}\{#HostExe}"; Description: "Start Daxon now"; Flags: nowait postinstall skipifsilent

[Code]
// Ends Daxon's processes for this user so their files can be replaced or removed. Both programs keep their state on disk as it changes,
// so nothing is lost.
procedure StopDaxon();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM {#HostExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM {#SettingsExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500); // let Windows release the files
end;

// True when Settings has already installed a model (a folder under %LOCALAPPDATA%\Daxon\models), so an upgrade does not reopen Settings.
function HasSpeechModel(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{localappdata}\Daxon\models\*'), FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (Copy(FindRec.Name, 1, 1) <> '.') then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopDaxon();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // After "Are you sure?" and before any file is removed, so cancelling the uninstall leaves Daxon running.
  if CurUninstallStep = usUninstall then
    StopDaxon();
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    if MsgBox('Also delete your Daxon settings, contacts and downloaded speech models?' + #13#10#13#10 +
              'Choose No to keep them for a later install.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\Daxon'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\Daxon'), True, True, True);
    end;
  end;
end;
