#ifndef AppVersion
 #define AppVersion "0.4.0"
#endif
[Setup]
AppId={{D83BFF6F-65F3-4FA7-8C88-1AC1E3CE2C51}
AppName=FloatTodo
AppVersion={#AppVersion}
AppPublisher=FloatTodo
DefaultDirName={autopf}\FloatTodo
DefaultGroupName=FloatTodo
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
OutputDir=..\artifacts\installer
OutputBaseFilename=FloatTodo-Setup-{#AppVersion}
SetupIconFile=..\src\FloatTodo.WinUI\Assets\app.ico
UninstallDisplayIcon={app}\FloatTodo.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
DisableProgramGroupPage=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start FloatTodo when I sign in"; Flags: unchecked; Check: not IsAdminInstallMode

[Files]
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\FloatTodo"; Filename: "{app}\FloatTodo.exe"
Name: "{autodesktop}\FloatTodo"; Filename: "{app}\FloatTodo.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FloatTodo"; ValueData: """{app}\FloatTodo.exe"""; Tasks: startup; Flags: uninsdeletevalue; Check: not IsAdminInstallMode

[Run]
Filename: "{app}\FloatTodo.exe"; Description: "Open FloatTodo"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\FloatTodo.exe"; Flags: nowait skipifnotsilent runasoriginaluser; Check: ShouldRestartAfterUpdate

; User data under LOCALAPPDATA\FloatTodo is deliberately excluded from uninstall.

[Code]
const
  SynchronizeAccess = $00100000;
  WaitObject0 = 0;
  WaitTimeout = $00000102;

function OpenProcess(Access: LongWord; InheritHandle: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function ShouldRestartAfterUpdate: Boolean;
begin
  Result := ExpandConstant('{param:RESTARTAPP|0}') = '1';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ProcessId: Integer;
  ProcessHandle: THandle;
  WaitResult: LongWord;
begin
  Result := '';
  ProcessId := StrToIntDef(ExpandConstant('{param:WAITFORPID|0}'), 0);
  if ProcessId <= 0 then Exit;

  ProcessHandle := OpenProcess(SynchronizeAccess, False, ProcessId);
  if ProcessHandle = 0 then
  begin
    Log('Update process already exited or is inaccessible; checking file locks.');
    Exit;
  end;
  try
    Log(Format('Waiting for FloatTodo process %d to exit.', [ProcessId]));
    WaitResult := WaitForSingleObject(ProcessHandle, 15000);
    if WaitResult = WaitObject0 then
      Log('FloatTodo exited; continuing installation.')
    else if WaitResult = WaitTimeout then
      // Allow normal shutdown first. Restart Manager then handles remaining
      // holders of the EXE/DLL files in this installation, including hung apps.
      Log('FloatTodo exit timed out; Restart Manager will close remaining file holders.')
    else
      Result := 'Could not wait for FloatTodo to exit. Close FloatTodo and retry the update.';
  finally
    CloseHandle(ProcessHandle);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'FloatTodo', Command) then
      if CompareText(Command, '"' + ExpandConstant('{app}\FloatTodo.exe') + '"') = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'FloatTodo');
end;
