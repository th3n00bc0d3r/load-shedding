; Built by build-installer.cmd, which passes AppVersion.
#define App "Load Shedding"
#define Exe "LoadShedding.exe"

[Setup]
AppId={{6B0E6C1E-3E0B-4C52-9E63-6A1C6F0C7E21}
AppName={#App}
AppVersion={#AppVersion}
AppPublisher=Muhammad Bilal
AppPublisherURL=https://loadshedding.tech
AppSupportURL=https://github.com/th3n00bc0d3r/load-shedding/issues
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#App}
; For the current user only, so no administrator password is needed.
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableDirPage=auto
LicenseFile=..\LICENSE
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#App}
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
Compression=lzma2/max
SolidCompression=yes
; The app has no ordinary window when it sits by the clock, so it is asked to quit in code below.
CloseApplications=no
OutputDir=..\dist
OutputBaseFilename=LoadSheddingSetup

[Tasks]
Name: startup; Description: "Start with Windows (needed for warnings)"
Name: desktop; Description: "Add a desktop shortcut"; Flags: unchecked

[InstallDelete]
; Files of an older version that the new one may no longer have.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "..\src\bin\installer\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#App}"; Filename: "{app}\{#Exe}"; Tasks: desktop

[Registry]
; The same entry as "Start with Windows" in the app.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LoadShedding"; ValueData: """{app}\{#Exe}"" --tray"; Tasks: startup

[Run]
Filename: "{app}\{#Exe}"; Description: "Open {#App}"; Flags: nowait postinstall skipifsilent

[Messages]
FinishedLabel=[name] is installed. It sits by the clock, at the right of the taskbar. Add the times your power goes off, then try Practice mode.

[Code]
const RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function InstanceName: String;
begin
  // The same name as in App.xaml.cs.
  Result := GetEnv('LOADSHEDDING_DATA');
  StringChangeEx(Result, '\', '/', True);
  Result := 'LoadShedding.SingleInstance' + Result;
end;

{ Asks a running copy to quit, and waits up to 10 seconds. }
function AppClosed: Boolean;
var Code, I: Integer;
begin
  if CheckForMutexes(InstanceName) and FileExists(ExpandConstant('{app}\{#Exe}')) then
    Exec(ExpandConstant('{app}\{#Exe}'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 40 do
    if CheckForMutexes(InstanceName) then Sleep(250) else break;
  Result := not CheckForMutexes(InstanceName);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if AppClosed then Result := ''
  else Result := '{#App} is still running. Right-click its icon by the clock, choose Quit, then try again.';
end;

function InitializeUninstall: Boolean;
begin
  Result := AppClosed;
  if not Result then
    SuppressibleMsgBox('{#App} is still running. Right-click its icon by the clock, choose Quit, then try again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Value: String;
begin
  { "Start with Windows" may have been turned on in the app. Leave it if it belongs to another copy. }
  if (Step = usPostUninstall) and RegQueryStringValue(HKCU, RunKey, 'LoadShedding', Value) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Value)) > 0) then
    RegDeleteValue(HKCU, RunKey, 'LoadShedding');
end;
