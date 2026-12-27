; Inno Setup 6.3 or newer. build-installer.bat builds the exe and then this; the setup is written to dist-installer\.
;
; The app needs the .NET 10 Desktop Runtime. When it is missing, setup downloads Microsoft's installer and runs it,
; which asks for admin rights once. The app itself installs for the current user only, without admin rights: it writes
; settings.ini and its logs next to the exe, which a Program Files folder would not allow.

#define AppName "SMTC Bridge Enhanced"
#define AppExe "SMTC-Bridge.exe"
#define AppSource AddBackslash(SourcePath) + "..\dist-framework\" + AppExe
#define AppVersion GetVersionNumbersString(AppSource)
; Microsoft's link to the newest .NET 10 Desktop Runtime for x64.
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
; Never change AppId: setup uses it to find an installed copy to upgrade.
AppId={{8D61D5B2-BFAD-4BD6-9153-5EA8471AFF43}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=FrankieFms
AppPublisherURL=https://github.com/FrankieFms/smtc-bridge-enhanced
AppSupportURL=https://github.com/FrankieFms/smtc-bridge-enhanced/issues
; Current user only: {autopf} is then %LOCALAPPDATA%\Programs. The folder can't be changed, so it stays writable.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
; The app holds this mutex while it runs: setup and uninstall ask for it to be closed first.
AppMutex=Local\SMTCBridgeEnhanced
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
OutputDir=..\dist-installer
OutputBaseFilename=SMTC-Bridge-Setup-{#AppVersion}
SetupIconFile=..\smtc-bridge.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start with Windows"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppSource}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
; Same name as the app's own "Start with Windows" item, so the tray menu shows it ticked.
Name: "{userstartup}\SMTCBridge"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; The app writes these itself, so uninstall doesn't know about them otherwise.
Type: files; Name: "{userstartup}\SMTCBridge.lnk"
Type: files; Name: "{app}\settings.ini"
Type: filesandordirs; Name: "{app}\logs"

[Code]
var
  DownloadPage: TDownloadWizardPage;
  StartupTaskSet: Boolean;

{ The app runs on any .NET 10 Desktop Runtime (10.x); 11 or later does not count. }
function RuntimeInstalled: Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Found);
  if Result then
    FindClose(Found);
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), nil);
end;

{ Setup remembers which tasks were ticked last time, but "Start with Windows" can since have been turned off in the
  tray menu, which deletes the shortcut. Don't turn it back on when updating. Tasks named on the command line win. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpSelectTasks) or StartupTaskSet then
    Exit;
  StartupTaskSet := True;
  if FileExists(AddBackslash(WizardDirValue) + '{#AppExe}') and
     not FileExists(ExpandConstant('{userstartup}\SMTCBridge.lnk')) and
     (ExpandConstant('{param:TASKS|}') = '') and (ExpandConstant('{param:MERGETASKS|}') = '') then
    WizardSelectTasks('!startup');
end;

{ After the Ready page: download the runtime installer if the runtime is missing. }
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or RuntimeInstalled then
    Exit;
  DownloadPage.Clear;
  DownloadPage.Add('{#RuntimeUrl}', 'windowsdesktop-runtime-win-x64.exe', '');
  DownloadPage.SetText('Downloading the .NET 10 Desktop Runtime...', 'SMTC Bridge needs it to run.');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if not DownloadPage.AbortedByUser then
        SuppressibleMsgBox('The .NET 10 Desktop Runtime could not be downloaded: ' + GetExceptionMessage + #13#10#13#10 +
          'Check the internet connection and try again.', mbCriticalError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

{ Before the files are copied: run the downloaded runtime installer. It asks for admin rights. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Installer: String;
  ErrorCode: Integer;
begin
  Result := '';
  if RuntimeInstalled then
    Exit;
  Installer := ExpandConstant('{tmp}\windowsdesktop-runtime-win-x64.exe');
  if not ShellExec('runas', Installer, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ErrorCode) then
    Log('Runtime installer did not start: ' + SysErrorMessage(ErrorCode));
  if not RuntimeInstalled then
    Result := 'The .NET 10 Desktop Runtime was not installed, and SMTC Bridge needs it.' + #13#10#13#10 +
      'Run setup again and allow the admin prompt, or install the runtime from ' +
      'https://dotnet.microsoft.com/download/dotnet/10.0 first.';
end;
