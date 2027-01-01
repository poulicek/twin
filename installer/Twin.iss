; One-click installer (Inno Setup 6). Built by .github/workflows/release.yml:
;   ISCC /DAppVersion=1.2.3 /DSourceDir=<folder with "Twin.exe"> installer\Twin.iss
; Per-user install (no administrator rights) into %LOCALAPPDATA%\Twin - the folder the app keeps its
; settings in and the updater replaces the exe in. No wizard pages: double-click installs, starts the app and closes.
; If the .NET 10 Desktop Runtime is missing it is downloaded from Microsoft and installed (one UAC prompt).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\bin\publish"
#endif
#define AppName "Twin"
#define AppExe "Twin.exe"
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
; AppId must never change: it identifies the installation for upgrades and uninstall (Updater.InstallerAppId).
AppId={{B7C1E0A4-6D52-4F0B-9A3E-2C8D5F71A9E6}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Twin
AppPublisherURL=https://github.com/poulicek/twin
AppSupportURL=https://github.com/poulicek/twin/issues
AppUpdatesURL=https://github.com/poulicek/twin/releases
DefaultDirName={localappdata}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
DisableWelcomePage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=no
OutputDir=..\out
OutputBaseFilename=Twin-Setup
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\pad.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\icons\pad-fold.ico"; DestDir: "{app}"; DestName: "pad-file.ico"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Minimal dual-pane file manager"
Name: "{userprograms}\Twinpad"; Filename: "{app}\{#AppExe}"; Parameters: "--pad"; IconFilename: "{app}\pad.ico"; AppUserModelID: "Twin.Pad"; Comment: "Text and Markdown editor"

[Registry]
; Written by Twinpad when the user makes it an editor for text files (PadRegister.cs); only taken away here.
Root: HKCU; Subkey: "Software\Classes\Twinpad.Text"; ValueType: none; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Twin\Pad"; ValueType: none; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: none; ValueName: "Twinpad"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.txt\OpenWithProgids"; ValueType: none; ValueName: "Twinpad.Text"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: none; ValueName: "Twinpad.Text"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.markdown\OpenWithProgids"; ValueType: none; ValueName: "Twinpad.Text"; Flags: dontcreatekey uninsdeletevalue
; Written by Twin at every start (AutoPlay.cs: the same names); only taken away here.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\Handlers\Twin.Import"; ValueType: none; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\ShowPicturesOnArrival"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\PlayVideoFilesOnArrival"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\CameraMemoryOnArrival"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\WPD\ImageSource"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\WPD\Source\{{EF2107D5-A52A-4243-A26B-62D4176D7603}"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\EventHandlers\WPD\Source\{{9261B03C-3D78-4519-85E3-02C5E1F50BB9}"; ValueType: none; ValueName: "Twin.Import"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Flags: nowait

[UninstallDelete]
; settings.json, log files and leftovers of self-updates (.old / .new). Not what is in recovered: it may be all there is of somebody's text.
Type: files; Name: "{app}\*"
Type: dirifempty; Name: "{app}\recovered"
Type: dirifempty; Name: "{app}"

[Code]

// Only this user's copies count: another user of the computer may have Twin open, too.
function GetCurrentProcessId(): DWORD; external 'GetCurrentProcessId@kernel32.dll stdcall';
function ProcessIdToSessionId(ProcessId: DWORD; var SessionId: DWORD): BOOL; external 'ProcessIdToSessionId@kernel32.dll stdcall';

function AppFilter(): String;
var
  Session: DWORD;
begin
  Result := '/fi "imagename eq {#AppExe}"';
  if ProcessIdToSessionId(GetCurrentProcessId(), Session) then
    Result := Result + ' /fi "session eq ' + IntToStr(Session) + '"';
end;

function IsAppRunning(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), ExpandConstant('/c ""{sys}\tasklist.exe" ') + AppFilter() + ExpandConstant(' /nh | "{sys}\find.exe" /i "{#AppExe}""'), '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// Asks every running copy to close, as its close button does, and waits for it. Never by force: it may be changing an archive or moving files.
// Returns False when one is still running (it is busy, or asks the user something).
function CloseRunningApp(): Boolean;
var
  Code, I: Integer;
begin
  Result := not IsAppRunning();
  if Result then Exit;
  Exec(ExpandConstant('{sys}\taskkill.exe'), AppFilter(), '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 20 do
  begin
    Sleep(500);
    Result := not IsAppRunning();
    if Result then Exit;
  end;
end;

function IsDesktopRuntimeInstalled(): Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Found);
  if Result then FindClose(Found);
end;

function InstallDesktopRuntime(): String;
var
  Code: Integer;
  Installer: String;
begin
  Result := '';
  WizardForm.PreparingLabel.Caption := 'Downloading the .NET 10 Desktop Runtime from Microsoft...';
  WizardForm.PreparingLabel.Visible := True;
  try
    DownloadTemporaryFile('{#RuntimeUrl}', 'windowsdesktop-runtime-win-x64.exe', '', nil);
  except
    Result := 'The .NET 10 Desktop Runtime could not be downloaded: ' + GetExceptionMessage + #13#10 +
              'Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this setup again.';
    Exit;
  end;
  Installer := ExpandConstant('{tmp}\windowsdesktop-runtime-win-x64.exe');
  WizardForm.PreparingLabel.Caption := 'Installing the .NET 10 Desktop Runtime...';
  if not ShellExec('runas', Installer, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code) or
     not IsDesktopRuntimeInstalled() then
    Result := 'The .NET 10 Desktop Runtime was not installed. Install it from ' +
              'https://dotnet.microsoft.com/download/dotnet/10.0 and run this setup again.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not IsDesktopRuntimeInstalled() then
  begin
    Result := InstallDesktopRuntime();
    if Result <> '' then Exit;
  end;
  if not CloseRunningApp() then
    Result := 'Twin is still running, perhaps it is copying files. Close it and run this setup again.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not CloseRunningApp() then
    begin
      SuppressibleMsgBox('Twin is still running, perhaps it is copying files. Close it and uninstall again.', mbError, MB_OK, IDOK);
      Abort;
    end;
  end;
end;
