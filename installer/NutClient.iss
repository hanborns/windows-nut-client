; Built by build.ps1, which passes AppVersion and puts the published files into artifacts\publish\ARCH.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define Service "NutClient"
#define Repository "https://github.com/hanborns/windows-nut-client"

[Setup]
AppId={{6B0B6A53-0C5E-4C0F-9D0B-6E9C4B0F5A11}
AppName=NUT Client
AppVersion={#AppVersion}
AppPublisher=Hanno Borns
AppPublisherURL={#Repository}
AppSupportURL={#Repository}/issues
AppUpdatesURL={#Repository}/releases
AppCopyright=Copyright 2026 Hanno Borns
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\NUT Client
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=admin
MinVersion=10.0.17763
ArchitecturesAllowed=x86compatible
ArchitecturesInstallIn64BitMode=x64compatible arm64
OutputDir=..\artifacts
OutputBaseFilename=NutClient-{#AppVersion}-setup
SetupIconFile=..\src\NutClient.App\Assets\app.ico
UninstallDisplayIcon={app}\NutClient.App.exe
UninstallDisplayName=NUT Client
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; The service and the app are stopped by the code below.
CloseApplications=no
RestartApplications=no

; The licence page must be accepted before the installation; licenses.ps1 puts its text together.
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"; LicenseFile: "..\artifacts\license-en.txt"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"; LicenseFile: "..\artifacts\license-de.txt"

[CustomMessages]
en.ServiceDescription=Monitors the UPS through a NUT server and shuts the PC down in time.
de.ServiceDescription=Überwacht die USV über einen NUT-Server und fährt den PC rechtzeitig herunter.
en.StartApp=Start NUT Client
de.StartApp=NUT Client starten
en.StopFailed=The NUT Client service could not be stopped. Please restart the PC and try again.
de.StopFailed=Der NUT-Client-Dienst konnte nicht beendet werden. Bitte starten Sie den PC neu und versuchen Sie es noch einmal.
en.ServiceFailed=The NUT Client service could not be installed. The PC is not protected against power failures.
de.ServiceFailed=Der NUT-Client-Dienst konnte nicht eingerichtet werden. Der PC ist bei Stromausfall nicht geschützt.
en.RemoveSettings=Also delete the settings and the event history?
de.RemoveSettings=Auch die Einstellungen und den Ereignisverlauf löschen?

[Files]
Source: "..\artifacts\publish\arm64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Check: IsArm64
Source: "..\artifacts\publish\x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs solidbreak; Check: IsX64OS
Source: "..\artifacts\publish\x86\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs solidbreak; Check: IsX86OS

[Icons]
Name: "{autoprograms}\NUT Client"; Filename: "{app}\NutClient.App.exe"

[Registry]
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NutClient"; ValueData: """{app}\NutClient.App.exe"" --tray"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\NutClient.App.exe"; Description: "{cm:StartApp}"; Flags: postinstall nowait runasoriginaluser skipifsilent

[Code]
function RunHidden(const FileName, Params: String): Integer;
begin
  if not Exec(ExpandConstant('{sys}\') + FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
end;

function ServiceExists: Boolean;
begin
  Result := RunHidden('sc.exe', 'query {#Service}') = 0;
end;

{ net stop waits until the service has ended; exit code 2 means it was not running. }
function StopPrograms: Boolean;
var
  Code: Integer;
begin
  RunHidden('taskkill.exe', '/F /IM NutClient.App.exe');
  Result := True;
  if ServiceExists then
  begin
    Code := RunHidden('net.exe', 'stop {#Service}');
    Result := (Code = 0) or (Code = 2);
    Sleep(500);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if StopPrograms then
    Result := ''
  else
    Result := CustomMessage('StopFailed');
end;

procedure InstallService;
var
  Exe: String;
  Ok: Boolean;
begin
  Exe := '"\"' + ExpandConstant('{app}\NutClient.Service.exe') + '\""';
  if ServiceExists then
    Ok := RunHidden('sc.exe', 'config {#Service} binPath= ' + Exe + ' start= auto') = 0
  else
    Ok := RunHidden('sc.exe', 'create {#Service} binPath= ' + Exe + ' start= auto DisplayName= "NUT Client"') = 0;
  RunHidden('sc.exe', 'description {#Service} "' + CustomMessage('ServiceDescription') + '"');
  { Restart after a crash: at once, then after 5 and 30 seconds. }
  RunHidden('sc.exe', 'failure {#Service} reset= 86400 actions= restart/1000/restart/5000/restart/30000');
  Ok := (RunHidden('sc.exe', 'start {#Service}') = 0) and Ok;
  if not Ok then
    SuppressibleMsgBox(CustomMessage('ServiceFailed'), mbCriticalError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    InstallService;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopPrograms;
    RunHidden('sc.exe', 'delete {#Service}');
  end;
  if (CurUninstallStep = usPostUninstall) and DirExists(ExpandConstant('{commonappdata}\NutClient')) then
    if SuppressibleMsgBox(CustomMessage('RemoveSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{commonappdata}\NutClient'), True, True, True);
end;
