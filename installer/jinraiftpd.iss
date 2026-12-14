; ============================================================================
; ファイル名 : jinraiftpd.iss
; 機能概要   : JinraiFTPD Windows x64 用 Inno Setup 6 インストーラースクリプト
; 作成者     : momo-i
; 作成日     : 2026-12-14
; 更新日     : 2026-12-14
; ============================================================================

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#ifndef ServerSourceDir
  #define ServerSourceDir "..\artifacts\_staging\singlefile-win-x64\server"
#endif

#ifndef DesktopSourceDir
  #define DesktopSourceDir "..\artifacts\_staging\singlefile-win-x64\desktop"
#endif

[Setup]
AppId={{B7D5A8E2-6C4E-4B1B-9F2D-8A3F1C5E7D90}
AppName=JinraiFTPD
AppVersion={#AppVersion}
AppVerName=JinraiFTPD v{#AppVersion}
AppPublisher=JinraiFTPD Contributors
DefaultDirName={autopf}\JinraiFTPD
DefaultGroupName=JinraiFTPD
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=..\artifacts
OutputBaseFilename=JinraiFTPD-Setup-v{#AppVersion}
SetupIconFile=..\assets\app-icon.ico
UninstallDisplayIcon={app}\JinraiFTPD.Host.exe
UninstallDisplayName=JinraiFTPD v{#AppVersion}
LicenseFile=..\LICENSE.txt
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
japanese.CompServerDesc=JinraiFTPD サーバー本体(Host / Engine / Web 管理 UI)
english.CompServerDesc=JinraiFTPD Server (Host / Engine / Web Management UI)
japanese.CompDesktopDesc=JinraiFTPD デスクトップ管理アプリ(JinraiFTPD.Desktop)
english.CompDesktopDesc=JinraiFTPD Desktop Management App (JinraiFTPD.Desktop)
japanese.TaskInstallService=Windows サービスとして登録し、自動起動する
english.TaskInstallService=Register and auto-start as a Windows Service
japanese.TaskAllowFirewall=Windows ファイアウォールで FTPS ポート(21, 990, 50000-50100)を許可する
english.TaskAllowFirewall=Allow FTPS ports (21, 990, 50000-50100) in Windows Firewall
japanese.TaskCreateDesktopIcon=デスクトップに管理アプリのショートカットを作成する
english.TaskCreateDesktopIcon=Create a desktop shortcut for the Desktop Management App
japanese.StoppingServiceStatus=既存の JinraiFTPD Windows サービスを停止しています...
english.StoppingServiceStatus=Stopping existing JinraiFTPD Windows Service...
japanese.InstallingServiceStatus=JinraiFTPD Windows サービスを登録・起動しています...
english.InstallingServiceStatus=Installing and starting JinraiFTPD Windows Service...

[Types]
Name: "full"; Description: "Full installation"
Name: "compact"; Description: "Server only"
Name: "custom"; Description: "Custom installation"; Flags: iscustom

[Components]
Name: "server"; Description: "{cm:CompServerDesc}"; Types: full compact custom; Flags: fixed
Name: "desktop"; Description: "{cm:CompDesktopDesc}"; Types: full

[Tasks]
Name: "installservice"; Description: "{cm:TaskInstallService}"; Components: server
Name: "firewall"; Description: "{cm:TaskAllowFirewall}"; Components: server; Flags: unchecked
Name: "desktopicon"; Description: "{cm:TaskCreateDesktopIcon}"; Components: desktop; Flags: unchecked

[Dirs]
Name: "{commonappdata}\JinraiFTPD"; Flags: uninsneveruninstall
Name: "{commonappdata}\JinraiFTPD\data"; Flags: uninsneveruninstall
Name: "{commonappdata}\JinraiFTPD\logs"; Flags: uninsneveruninstall

[Files]
Source: "{#ServerSourceDir}\JinraiFTPD.Host.exe"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "{#ServerSourceDir}\jinraiftpd-engine.exe"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "{#ServerSourceDir}\wwwroot\*"; DestDir: "{app}\wwwroot"; Components: server; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#ServerSourceDir}\appsettings.Production.json.example"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "{#DesktopSourceDir}\JinraiFTPD.Desktop.exe"; DestDir: "{app}"; Components: desktop; Flags: ignoreversion

[Icons]
Name: "{group}\JinraiFTPD Management Console"; Filename: "{app}\JinraiFTPD.Desktop.exe"; Components: desktop
Name: "{group}\{cm:UninstallProgram,JinraiFTPD}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\JinraiFTPD Management Console"; Filename: "{app}\JinraiFTPD.Desktop.exe"; Components: desktop; Tasks: desktopicon

[Run]
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service install --data-dir ""{commonappdata}\JinraiFTPD\data"" --log-dir ""{commonappdata}\JinraiFTPD\logs"""; Tasks: installservice; StatusMsg: "{cm:InstallingServiceStatus}"; Flags: runhidden waituntilterminated
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service start"; Tasks: installservice; StatusMsg: "{cm:InstallingServiceStatus}"; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Control"""; Tasks: firewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""JinraiFTPD FTPS Control"" dir=in action=allow protocol=TCP localport=21,990"; Tasks: firewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Passive"""; Tasks: firewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""JinraiFTPD FTPS Passive"" dir=in action=allow protocol=TCP localport=50000-50100"; Tasks: firewall; Flags: runhidden waituntilterminated

[UninstallRun]
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service uninstall"; RunOnceId: "UninstallJinraiFTPDService"; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Control"""; RunOnceId: "RemoveJinraiFTPDFirewallControl"; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Passive"""; RunOnceId: "RemoveJinraiFTPDFirewallPassive"; Flags: runhidden waituntilterminated

[Code]
const
  SC_MANAGER_CONNECT = $0001;
  SERVICE_QUERY_STATUS = $0004;
  SERVICE_STOP = $0020;
  SERVICE_CONTROL_STOP = $00000001;
  SERVICE_STOPPED = $00000001;
  SERVICE_STOP_PENDING = $00000003;
  SERVICE_RUNNING = $00000004;

type
  TServiceStatus = record
    dwServiceType: DWORD;
    dwCurrentState: DWORD;
    dwControlsAccepted: DWORD;
    dwWin32ExitCode: DWORD;
    dwServiceSpecificExitCode: DWORD;
    dwCheckPoint: DWORD;
    dwWaitHint: DWORD;
  end;

function OpenSCManagerW(lpMachineName: string; lpDatabaseName: string; dwDesiredAccess: DWORD): THandle;
  external 'OpenSCManagerW@advapi32.dll stdcall';
function OpenServiceW(hSCManager: THandle; lpServiceName: string; dwDesiredAccess: DWORD): THandle;
  external 'OpenServiceW@advapi32.dll stdcall';
function QueryServiceStatus(hService: THandle; var lpServiceStatus: TServiceStatus): BOOL;
  external 'QueryServiceStatus@advapi32.dll stdcall';
function ControlService(hService: THandle; dwControl: DWORD; var lpServiceStatus: TServiceStatus): BOOL;
  external 'ControlService@advapi32.dll stdcall';
function CloseServiceHandle(hSCObject: THandle): BOOL;
  external 'CloseServiceHandle@advapi32.dll stdcall';

function StopJinraiServiceIfRunning(const ServiceName: string): Boolean;
var
  hSCM: THandle;
  hSvc: THandle;
  Status: TServiceStatus;
  Retries: Integer;
  ResultCode: Integer;
begin
  Result := True;
  hSCM := OpenSCManagerW('', '', SC_MANAGER_CONNECT);
  if hSCM = 0 then
    Exit;

  try
    hSvc := OpenServiceW(hSCM, ServiceName, SERVICE_QUERY_STATUS or SERVICE_STOP);
    if hSvc = 0 then
      Exit;

    try
      if not QueryServiceStatus(hSvc, Status) then
        Exit;

      if Status.dwCurrentState = SERVICE_STOPPED then
        Exit;

      if (Status.dwCurrentState = SERVICE_RUNNING) or (Status.dwCurrentState <> SERVICE_STOP_PENDING) then
      begin
        if not ControlService(hSvc, SERVICE_CONTROL_STOP, Status) then
        begin
          Exec(ExpandConstant('{sys}\sc.exe'), 'stop "' + ServiceName + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
        end;
      end;

      Retries := 0;
      while Retries < 30 do
      begin
        if not QueryServiceStatus(hSvc, Status) then
          Break;
        if Status.dwCurrentState = SERVICE_STOPPED then
        begin
          Result := True;
          Exit;
        end;
        Sleep(500);
        Retries := Retries + 1;
      end;

      Result := (Status.dwCurrentState = SERVICE_STOPPED);
    finally
      CloseServiceHandle(hSvc);
    end;
  finally
    CloseServiceHandle(hSCM);
  end;
end;

procedure KillResidualProcess(const ImageName: string);
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM ' + ImageName, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function StopAndTerminateJinraiProcesses(const DeleteService: Boolean): Boolean;
var
  ResultCode: Integer;
begin
  Result := StopJinraiServiceIfRunning('JinraiFTPD');

  // Ensure any lingering worker/child/desktop processes release file locks
  KillResidualProcess('JinraiFTPD.Host.exe');
  KillResidualProcess('jinraiftpd-engine.exe');
  KillResidualProcess('JinraiFTPD.Desktop.exe');
  Sleep(1000);

  if DeleteService then
  begin
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete JinraiFTPD', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(500);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopAndTerminateJinraiProcesses(False) then
  begin
    Result := 'Existing JinraiFTPD Windows Service could not be stopped within 15 seconds. Please stop the service manually and retry.';
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopAndTerminateJinraiProcesses(True);
  end;
end;
