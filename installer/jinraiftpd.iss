; ============================================================================
; ファイル名 : jinraiftpd.iss
; 機能概要   : JinraiFTPD Windows x64 用 Inno Setup 6 インストーラースクリプト
; 作成者     : momo-i
; 作成日     : 2026-12-14
; 更新日     : 2026-12-27
; ============================================================================

#ifndef AppVersion
  #define VersionFile FileOpen("..\VERSION")
  #define AppVersion Trim(FileRead(VersionFile))
  #expr FileClose(VersionFile)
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
WizardImageFile=assets\wizard-banner.bmp
WizardSmallImageFile=assets\wizard-small.bmp
WizardImageStretch=yes
UninstallDisplayIcon={app}\JinraiFTPD.Host.exe
UninstallDisplayName=JinraiFTPD v{#AppVersion}
LicenseFile=..\LICENSE.txt
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UsePreviousLanguage=yes
ShowLanguageDialog=auto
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
japanese.TaskRegisterService=Windows サービスとして登録する
english.TaskRegisterService=Register as a Windows Service
japanese.TaskAutoStartService=Windows 起動時にサービスを自動起動する
english.TaskAutoStartService=Auto-start service on Windows boot
japanese.TaskAllowFirewall=Windows ファイアウォールで FTPS ポートを許可する
english.TaskAllowFirewall=Allow configured FTPS ports in Windows Firewall
japanese.TaskCreateDesktopIcon=デスクトップに管理アプリのショートカットを作成する
english.TaskCreateDesktopIcon=Create a desktop shortcut for the Desktop Management App
japanese.StoppingServiceStatus=既存の JinraiFTPD Windows サービスを停止しています...
english.StoppingServiceStatus=Stopping existing JinraiFTPD Windows Service...
japanese.SavingConfigStatus=初回ポート設定を保存しています...
english.SavingConfigStatus=Saving initial port configuration...
japanese.InstallingServiceStatus=JinraiFTPD Windows サービスを登録しています...
english.InstallingServiceStatus=Registering JinraiFTPD Windows Service...
japanese.StartingServiceStatus=JinraiFTPD Windows サービスを開始しています...
english.StartingServiceStatus=Starting JinraiFTPD Windows Service...
japanese.PortPageTitle=ポート設定(初回セットアップ)
english.PortPageTitle=Port Configuration (Initial Setup)
japanese.PortPageSubtitle=FTP / FTPS サーバーおよび管理 Web UI が使用する待受ポートを設定します。
english.PortPageSubtitle=Configure listening ports for the FTP/FTPS server and Management Web UI.
japanese.PortPageDesc=既存サービスと競合しない場合は既定値のまま「次へ」をクリックしてください。PASV 範囲は「開始-終了」形式で入力します(例: 50000-50100)。
english.PortPageDesc=Keep defaults unless ports conflict with existing services. Specify PASV range as "min-max" (e.g., 50000-50100).
japanese.PortLabelFtp=FTP 制御ポート(既定: 21):
english.PortLabelFtp=FTP Control Port (default: 21):
japanese.PortLabelFtps=Implicit FTPS ポート(既定: 990):
english.PortLabelFtps=Implicit FTPS Port (default: 990):
japanese.PortLabelMgmt=管理 Web UI ポート(既定: 8443):
english.PortLabelMgmt=Management Web UI Port (default: 8443):
japanese.PortLabelPasv=PASV ポート範囲(既定: 50000-50100):
english.PortLabelPasv=PASV Port Range (default: 50000-50100):
japanese.DataDirPageTitle=データフォルダの選択
english.DataDirPageTitle=Select Data Directory
japanese.DataDirPageSubtitle=JinraiFTPD のデータ保存先フォルダを指定します。
english.DataDirPageSubtitle=Specify the folder where JinraiFTPD operational data will be stored.
japanese.DataDirPageDesc=データベース・TLS 証明書・監査ログ・バックアップ・ローカルマニュアル等の運用データが保存されます。通常は既定値のまま「次へ」をクリックしてください。
english.DataDirPageDesc=Database, TLS certificates, audit logs, backups, and offline manuals are stored here. Keep the default value unless you need a custom location.
japanese.DataDirLabel=データフォルダ:
english.DataDirLabel=Data directory:
japanese.DataDirErrEmpty=データフォルダのパスを入力してください。
english.DataDirErrEmpty=Please enter a path for the data directory.
japanese.DataDirErrInvalid=有効な絶対パスを指定してください。使用できない文字や相対指定 (..) は含められません。
english.DataDirErrInvalid=Please specify a valid absolute path without invalid characters or relative segments (..).
japanese.DataDirErrDriveRoot=ドライブ直下 (例: C:\) は指定できません。専用のサブフォルダを指定してください。
english.DataDirErrDriveRoot=A drive root (e.g., C:\) cannot be used. Please choose a dedicated subfolder.
japanese.DataDirErrConflictApp=インストール先フォルダと同一または親子関係にあるフォルダは指定できません。
english.DataDirErrConflictApp=The data directory cannot be the same as, inside, or a parent of the installation directory.
japanese.DataDirErrSystemDir=Windows システムフォルダ配下は指定できません。
english.DataDirErrSystemDir=The data directory cannot be placed under the Windows system directory.
japanese.LaunchWebUiDesc=Web UI を起動する
english.LaunchWebUiDesc=Launch Web UI
japanese.StartServiceDesc=JinraiFTPD サービスを開始する
english.StartServiceDesc=Start JinraiFTPD Service
japanese.LaunchDesktopDesc=デスクトップ管理アプリを起動する
english.LaunchDesktopDesc=Launch Desktop Management App

[Types]
Name: "full"; Description: "Full installation"
Name: "compact"; Description: "Server only"
Name: "custom"; Description: "Custom installation"; Flags: iscustom

[Components]
Name: "server"; Description: "{cm:CompServerDesc}"; Types: full compact custom; Flags: fixed
Name: "desktop"; Description: "{cm:CompDesktopDesc}"; Types: full

[Tasks]
Name: "service"; Description: "{cm:TaskRegisterService}"; Components: server
Name: "service\autostart"; Description: "{cm:TaskAutoStartService}"; Components: server
Name: "firewall"; Description: "{cm:TaskAllowFirewall}"; Components: server; Flags: unchecked
Name: "desktopicon"; Description: "{cm:TaskCreateDesktopIcon}"; Components: desktop; Flags: unchecked

[Dirs]
Name: "{code:GetDataDir}"; Flags: uninsneveruninstall
Name: "{code:GetLogDir}"; Flags: uninsneveruninstall

[Registry]
Root: HKLM; Subkey: "SOFTWARE\JinraiFTPD"; ValueType: string; ValueName: "DataDirectory"; ValueData: "{code:GetDataDir}"
Root: HKLM; Subkey: "SOFTWARE\JinraiFTPD"; ValueType: string; ValueName: "LogDirectory"; ValueData: "{code:GetLogDir}"

[Files]
Source: "{#ServerSourceDir}\JinraiFTPD.Host.exe"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "{#ServerSourceDir}\jinraiftpd-engine.exe"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "{#ServerSourceDir}\appsettings.Production.json.example"; DestDir: "{app}"; Components: server; Flags: ignoreversion
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DesktopSourceDir}\JinraiFTPD.Desktop.exe"; DestDir: "{app}"; Components: desktop; Flags: ignoreversion

[InstallDelete]
Type: filesandordirs; Name: "{app}\wwwroot\*"; Components: server
Type: filesandordirs; Name: "{app}\wwwroot"; Components: server
Type: dirifempty; Name: "{app}\wwwroot"; Components: server

[Icons]
Name: "{group}\JinraiFTPD Management Console"; Filename: "{app}\JinraiFTPD.Desktop.exe"; Components: desktop
Name: "{group}\{cm:UninstallProgram,JinraiFTPD}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\JinraiFTPD Management Console"; Filename: "{app}\JinraiFTPD.Desktop.exe"; Components: desktop; Tasks: desktopicon; Check: ShouldCreateDesktopShortcut

[Run]
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "setup --non-interactive --ftp-port {code:GetFtpPort} --ftps-port {code:GetFtpsPort} --mgmt-port {code:GetMgmtPort} --pasv-min {code:GetPasvMinPort} --pasv-max {code:GetPasvMaxPort} --data-dir ""{code:GetDataDir}"""; Check: ShouldRunInitialSetup; StatusMsg: "{cm:SavingConfigStatus}"; Flags: runhidden waituntilterminated
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service install --start-mode auto --data-dir ""{code:GetDataDir}"" --log-dir ""{code:GetLogDir}"""; Tasks: service\autostart; Check: ShouldInstallNewServiceAuto; StatusMsg: "{cm:InstallingServiceStatus}"; Flags: runhidden waituntilterminated
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service install --start-mode manual --data-dir ""{code:GetDataDir}"" --log-dir ""{code:GetLogDir}"""; Tasks: service and not service\autostart; Check: ShouldInstallNewServiceManual; StatusMsg: "{cm:InstallingServiceStatus}"; Flags: runhidden waituntilterminated
Filename: "{app}\JinraiFTPD.Host.exe"; Parameters: "service start"; Check: ShouldStartServiceSilently; StatusMsg: "{cm:StartingServiceStatus}"; Flags: runhidden waituntilterminated skipifnotsilent
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Control"""; Tasks: firewall; Check: ShouldConfigureFirewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""JinraiFTPD FTPS Control"" dir=in action=allow protocol=TCP localport={code:GetFirewallControlPorts}"; Tasks: firewall; Check: ShouldConfigureFirewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""JinraiFTPD FTPS Passive"""; Tasks: firewall; Check: ShouldConfigureFirewall; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""JinraiFTPD FTPS Passive"" dir=in action=allow protocol=TCP localport={code:GetFirewallPasvRange}"; Tasks: firewall; Check: ShouldConfigureFirewall; Flags: runhidden waituntilterminated
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "{code:GetSafeStartServicePsArgs}"; Description: "{cm:StartServiceDesc}"; Check: IsServiceAvailableForFinishPage; Flags: postinstall skipifsilent runhidden runascurrentuser waituntilterminated
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "{code:GetWaitAndOpenWebUiPsArgs}"; Description: "{cm:LaunchWebUiDesc}"; Check: IsServiceAvailableForFinishPage; Flags: postinstall skipifsilent runhidden nowait runasoriginaluser
Filename: "{app}\JinraiFTPD.Desktop.exe"; Description: "{cm:LaunchDesktopDesc}"; Components: desktop; Flags: postinstall nowait skipifsilent unchecked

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
  SERVICE_START_PENDING = $00000002;
  SERVICE_STOP_PENDING = $00000003;
  SERVICE_RUNNING = $00000004;
  VER_CMP_UNKNOWN = -99;
  VER_CMP_DOWNGRADE = -1;
  VER_CMP_SAME = 0;
  VER_CMP_UPGRADE = 1;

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

var
  PortConfigPage: TInputQueryWizardPage;
  DataDirPage: TInputDirWizardPage;
  SelectedDataDir: string;
  SelectedLogDir: string;
  CachedUninstallDataDir: string;
  StartServiceRunIndex: Integer;
  LaunchWebUiRunIndex: Integer;
  LastStartServiceChecked: Boolean;
  ExistingServerConfigFound: Boolean;
  CachedIsExistingInstall: Boolean;
  CachedHasExistingService: Boolean;
  CachedHasExistingFirewall: Boolean;
  CachedHasExistingShortcut: Boolean;
  CachedIsWindowsFirewallAvailable: Boolean;
  CachedExternalFirewallName: string;
  CachedInstalledVersion: string;
  CachedVersionCompareResult: Integer;
  ServiceWasRunningBeforeInstall: Boolean;
  FinishedLabelBaseCaption: string;
  FinishedLabelBaseCaptured: Boolean;
  SelectedFtpPort: Integer;
  SelectedFtpsPort: Integer;
  SelectedMgmtPort: Integer;
  SelectedPasvMin: Integer;
  SelectedPasvMax: Integer;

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

function IsJinraiServiceRunning(const ServiceName: string): Boolean;
var
  hSCM: THandle;
  hSvc: THandle;
  Status: TServiceStatus;
begin
  Result := False;
  hSCM := OpenSCManagerW('', '', SC_MANAGER_CONNECT);
  if hSCM = 0 then
    Exit;

  try
    hSvc := OpenServiceW(hSCM, ServiceName, SERVICE_QUERY_STATUS);
    if hSvc = 0 then
      Exit;

    try
      if QueryServiceStatus(hSvc, Status) then
      begin
        Result := (Status.dwCurrentState = SERVICE_RUNNING) or (Status.dwCurrentState = SERVICE_START_PENDING);
      end;
    finally
      CloseServiceHandle(hSvc);
    end;
  finally
    CloseServiceHandle(hSCM);
  end;
end;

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

function TryParsePortString(const Raw: string; var Port: Integer): Boolean;
var
  S: string;
  I: Integer;
  Parsed: Integer;
begin
  Result := False;
  S := Trim(Raw);
  if (Length(S) = 0) or (Length(S) > 5) then
    Exit;

  for I := 1 to Length(S) do
  begin
    if (S[I] < '0') or (S[I] > '9') then
      Exit;
  end;

  Parsed := StrToIntDef(S, 0);
  if (Parsed < 1) or (Parsed > 65535) then
    Exit;

  Port := Parsed;
  Result := True;
end;

function TryParsePasvRangeString(const Raw: string; var MinPort, MaxPort: Integer): Boolean;
var
  S: string;
  DashPos: Integer;
  MinStr, MaxStr: string;
begin
  Result := False;
  S := Trim(Raw);
  DashPos := Pos('-', S);
  if DashPos <= 1 then
    Exit;

  MinStr := Copy(S, 1, DashPos - 1);
  MaxStr := Copy(S, DashPos + 1, Length(S) - DashPos);
  if not TryParsePortString(MinStr, MinPort) then
    Exit;
  if not TryParsePortString(MaxStr, MaxPort) then
    Exit;
  if MinPort > MaxPort then
    Exit;

  Result := True;
end;

function ReadPortFromServerConfigText(const TextLower, JsonKey: string; const DefaultPort: Integer): Integer;
var
  KeyPos, ColonPos, NumStart, NumEnd: Integer;
  NumStr: string;
  Parsed: Integer;
begin
  Result := DefaultPort;
  KeyPos := Pos('"' + Lowercase(JsonKey) + '"', TextLower);
  if KeyPos <= 0 then
    Exit;

  ColonPos := Pos(':', Copy(TextLower, KeyPos, Length(TextLower) - KeyPos + 1));
  if ColonPos <= 0 then
    Exit;

  NumStart := KeyPos + ColonPos;
  while (NumStart <= Length(TextLower)) and not ((TextLower[NumStart] >= '0') and (TextLower[NumStart] <= '9')) do
    NumStart := NumStart + 1;

  NumEnd := NumStart;
  while (NumEnd <= Length(TextLower)) and (TextLower[NumEnd] >= '0') and (TextLower[NumEnd] <= '9') do
    NumEnd := NumEnd + 1;

  if NumEnd > NumStart then
  begin
    NumStr := Copy(TextLower, NumStart, NumEnd - NumStart);
    if TryParsePortString(NumStr, Parsed) then
      Result := Parsed;
  end;
end;

function ExtractCliOptionPath(const CmdLine, OptionName: string): string;
var
  LowerCmd: string;
  LowerOpt: string;
  OptPos: Integer;
  ValStart: Integer;
  ValEnd: Integer;
  QuoteChar: Char;
begin
  Result := '';
  LowerCmd := Lowercase(CmdLine);
  LowerOpt := Lowercase(OptionName);
  OptPos := Pos(LowerOpt, LowerCmd);
  if OptPos <= 0 then
    Exit;

  ValStart := OptPos + Length(LowerOpt);
  while (ValStart <= Length(CmdLine)) and ((CmdLine[ValStart] = ' ') or (CmdLine[ValStart] = #9) or (CmdLine[ValStart] = '=')) do
    ValStart := ValStart + 1;

  if ValStart > Length(CmdLine) then
    Exit;

  if CmdLine[ValStart] = '"' then
  begin
    QuoteChar := '"';
    ValStart := ValStart + 1;
    ValEnd := ValStart;
    while (ValEnd <= Length(CmdLine)) and (CmdLine[ValEnd] <> QuoteChar) do
      ValEnd := ValEnd + 1;
  end
  else
  begin
    ValEnd := ValStart;
    while (ValEnd <= Length(CmdLine)) and (CmdLine[ValEnd] <> ' ') and (CmdLine[ValEnd] <> #9) do
      ValEnd := ValEnd + 1;
  end;

  if ValEnd > ValStart then
    Result := RemoveBackslashUnlessRoot(Trim(Copy(CmdLine, ValStart, ValEnd - ValStart)));
end;

function GetExistingServiceImagePath: string;
var
  ImgPath: string;
begin
  Result := '';
  if RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\JinraiFTPD', 'ImagePath', ImgPath) then
    Result := Trim(ImgPath);
end;

function TryReadDataDirFromAppSettings(const AppDir: string): string;
var
  CfgPath: string;
  RawAnsi: AnsiString;
  TextStr: string;
  TextLower: string;
  KeyPos: Integer;
  QuotePos: Integer;
  EndPos: Integer;
  RawVal: string;
  EqPos: Integer;
  SemiPos: Integer;
begin
  Result := '';
  if AppDir = '' then
    Exit;

  CfgPath := AddBackslash(AppDir) + 'appsettings.json';
  if not FileExists(CfgPath) then
    Exit;
  if not LoadStringFromFile(CfgPath, RawAnsi) then
    Exit;

  TextStr := String(RawAnsi);
  TextLower := Lowercase(TextStr);

  // 1) Explicit DataDirectory key
  KeyPos := Pos('"datadirectory"', TextLower);
  if KeyPos > 0 then
  begin
    QuotePos := Pos(':', Copy(TextStr, KeyPos, Length(TextStr) - KeyPos + 1));
    if QuotePos > 0 then
    begin
      QuotePos := KeyPos + QuotePos;
      while (QuotePos <= Length(TextStr)) and (TextStr[QuotePos] <> '"') do
        QuotePos := QuotePos + 1;
      if QuotePos < Length(TextStr) then
      begin
        QuotePos := QuotePos + 1;
        EndPos := QuotePos;
        while (EndPos <= Length(TextStr)) and (TextStr[EndPos] <> '"') do
          EndPos := EndPos + 1;
        RawVal := Copy(TextStr, QuotePos, EndPos - QuotePos);
        StringChangeEx(RawVal, '\\', '\', True);
        RawVal := Trim(RawVal);
        if (Length(RawVal) >= 3) and (RawVal[2] = ':') then
        begin
          Result := RemoveBackslashUnlessRoot(RawVal);
          Exit;
        end;
      end;
    end;
  end;

  // 2) Absolute SQLite Data Source path
  KeyPos := Pos('data source=', TextLower);
  if KeyPos > 0 then
  begin
    EqPos := KeyPos + Length('data source=');
    SemiPos := Pos(';', Copy(TextStr, EqPos, Length(TextStr) - EqPos + 1));
    if SemiPos > 0 then
      RawVal := Copy(TextStr, EqPos, SemiPos - 1)
    else
      RawVal := Copy(TextStr, EqPos, Length(TextStr) - EqPos + 1);
    EndPos := Pos('"', RawVal);
    if EndPos > 0 then
      RawVal := Copy(RawVal, 1, EndPos - 1);
    StringChangeEx(RawVal, '\\', '\', True);
    RawVal := Trim(RawVal);
    if (Length(RawVal) >= 3) and (RawVal[2] = ':') then
    begin
      Result := RemoveBackslashUnlessRoot(ExtractFileDir(RawVal));
    end;
  end;
end;

function ResolveExistingDataDirectory: string;
var
  RegVal: string;
  ImgPath: string;
  Extracted: string;
begin
  Result := '';

  // Priority 1: Registry saved DataDirectory
  if RegQueryStringValue(HKLM, 'SOFTWARE\JinraiFTPD', 'DataDirectory', RegVal) then
  begin
    RegVal := RemoveBackslashUnlessRoot(Trim(RegVal));
    if RegVal <> '' then
    begin
      Result := RegVal;
      Exit;
    end;
  end;

  if RegQueryStringValue(
    HKLM,
    'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B7D5A8E2-6C4E-4B1B-9F2D-8A3F1C5E7D90}_is1',
    'JinraiDataDirectory',
    RegVal) then
  begin
    RegVal := RemoveBackslashUnlessRoot(Trim(RegVal));
    if RegVal <> '' then
    begin
      Result := RegVal;
      Exit;
    end;
  end;

  // Priority 2: Existing Windows Service ImagePath (--data-dir)
  ImgPath := GetExistingServiceImagePath;
  if ImgPath <> '' then
  begin
    Extracted := ExtractCliOptionPath(ImgPath, '--data-dir');
    if Extracted <> '' then
    begin
      Result := Extracted;
      Exit;
    end;
  end;

  // Priority 2b: Existing appsettings.json in install directory
  Extracted := TryReadDataDirFromAppSettings(ExpandConstant('{autopf}\JinraiFTPD'));
  if Extracted <> '' then
  begin
    Result := Extracted;
    Exit;
  end;

  // Priority 3: Default ProgramData path
  Result := RemoveBackslashUnlessRoot(ExpandConstant('{commonappdata}\JinraiFTPD\data'));
end;

function DeriveLogDirectory(const DataDir: string): string;
var
  RegLog: string;
  ImgPath: string;
  Extracted: string;
  DefaultData: string;
  NormData: string;
  LeafName: string;
  ParentDir: string;
begin
  if RegQueryStringValue(HKLM, 'SOFTWARE\JinraiFTPD', 'LogDirectory', RegLog) then
  begin
    RegLog := RemoveBackslashUnlessRoot(Trim(RegLog));
    if RegLog <> '' then
    begin
      Result := RegLog;
      Exit;
    end;
  end;

  ImgPath := GetExistingServiceImagePath;
  if ImgPath <> '' then
  begin
    Extracted := ExtractCliOptionPath(ImgPath, '--log-dir');
    if Extracted <> '' then
    begin
      Result := Extracted;
      Exit;
    end;
  end;

  NormData := RemoveBackslashUnlessRoot(Trim(DataDir));
  DefaultData := RemoveBackslashUnlessRoot(ExpandConstant('{commonappdata}\JinraiFTPD\data'));
  if CompareText(NormData, DefaultData) = 0 then
  begin
    Result := RemoveBackslashUnlessRoot(ExpandConstant('{commonappdata}\JinraiFTPD\logs'));
    Exit;
  end;

  LeafName := Lowercase(ExtractFileName(NormData));
  ParentDir := RemoveBackslashUnlessRoot(ExtractFileDir(NormData));
  if (LeafName = 'data') and (ParentDir <> '') then
    Result := AddBackslash(ParentDir) + 'logs'
  else
    Result := AddBackslash(NormData) + 'logs';
end;

function IsSubOrEqualPath(const Candidate, BaseDir: string): Boolean;
var
  C, B: string;
begin
  Result := False;
  if (Trim(Candidate) = '') or (Trim(BaseDir) = '') then
    Exit;

  C := Lowercase(AddBackslash(RemoveBackslashUnlessRoot(Trim(Candidate))));
  B := Lowercase(AddBackslash(RemoveBackslashUnlessRoot(Trim(BaseDir))));
  Result := (Pos(B, C) = 1);
end;

function HasInvalidPathChars(const RawPath: string): Boolean;
var
  I: Integer;
  Ch: Char;
  StartIdx: Integer;
begin
  Result := False;
  StartIdx := 1;
  if (Length(RawPath) >= 2) and (RawPath[2] = ':') then
    StartIdx := 3;

  for I := StartIdx to Length(RawPath) do
  begin
    Ch := RawPath[I];
    if (Ch = '*') or (Ch = '?') or (Ch = '"') or (Ch = '<') or (Ch = '>') or (Ch = '|') or (Ch = ':') or (Ord(Ch) < 32) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function ValidateDataDirectoryPath(const RawPath, AppDir: string; var ErrorMsg: string): Boolean;
var
  P: string;
  CheckNorm: string;
  WinDir: string;
begin
  Result := False;
  ErrorMsg := '';
  P := Trim(RawPath);
  if P = '' then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrEmpty}');
    Exit;
  end;

  StringChangeEx(P, '/', '\', True);
  if HasInvalidPathChars(P) then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrInvalid}');
    Exit;
  end;

  if (Pos('\..\', P) > 0) or (Copy(P, Length(P) - 2, 3) = '\..') or (P = '..') then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrInvalid}');
    Exit;
  end;

  // Require absolute drive path (X:\...) or UNC path (\\server\share...)
  if not (((Length(P) >= 3) and (((P[1] >= 'A') and (P[1] <= 'Z')) or ((P[1] >= 'a') and (P[1] <= 'z'))) and (P[2] = ':') and (P[3] = '\')) or
          ((Length(P) >= 5) and (P[1] = '\') and (P[2] = '\'))) then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrInvalid}');
    Exit;
  end;

  P := RemoveBackslashUnlessRoot(P);
  // Reject drive root (e.g., C:\)
  if (Length(P) <= 3) and (Length(P) >= 2) and (P[2] = ':') then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrDriveRoot}');
    Exit;
  end;

  CheckNorm := Lowercase(AddBackslash(P));
  if (AppDir <> '') and (IsSubOrEqualPath(P, AppDir) or IsSubOrEqualPath(AppDir, P)) then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrConflictApp}');
    Exit;
  end;

  WinDir := ExpandConstant('{win}');
  if (WinDir <> '') and IsSubOrEqualPath(CheckNorm, WinDir) then
  begin
    ErrorMsg := ExpandConstant('{cm:DataDirErrSystemDir}');
    Exit;
  end;

  Result := True;
end;

function GetDataDir(Param: string): string;
begin
  if Trim(SelectedDataDir) = '' then
    SelectedDataDir := RemoveBackslashUnlessRoot(ExpandConstant('{commonappdata}\JinraiFTPD\data'));
  Result := SelectedDataDir;
end;

function GetLogDir(Param: string): string;
begin
  if Trim(SelectedLogDir) = '' then
    SelectedLogDir := DeriveLogDirectory(GetDataDir(''));
  Result := SelectedLogDir;
end;

function ReadManagementPortFromServerConfig: Integer;
var
  CfgPath: string;
  RawAnsi: AnsiString;
begin
  Result := 8443;
  CfgPath := AddBackslash(GetDataDir('')) + 'server-config.json';
  if not FileExists(CfgPath) then
    Exit;
  if not LoadStringFromFile(CfgPath, RawAnsi) then
    Exit;

  Result := ReadPortFromServerConfigText(Lowercase(String(RawAnsi)), 'managementport', 8443);
end;

procedure LoadPortsFromServerConfig;
var
  CfgPath: string;
  RawAnsi: AnsiString;
  TextLower: string;
  FtpP, FtpsP, MgmtP, PasvMinP, PasvMaxP: Integer;
begin
  CfgPath := AddBackslash(GetDataDir('')) + 'server-config.json';
  if not FileExists(CfgPath) then
    Exit;
  if not LoadStringFromFile(CfgPath, RawAnsi) then
    Exit;

  TextLower := Lowercase(String(RawAnsi));
  FtpP := ReadPortFromServerConfigText(TextLower, 'ftpport', SelectedFtpPort);
  FtpsP := ReadPortFromServerConfigText(TextLower, 'implicitftpsport', SelectedFtpsPort);
  MgmtP := ReadPortFromServerConfigText(TextLower, 'managementport', SelectedMgmtPort);
  PasvMinP := ReadPortFromServerConfigText(TextLower, 'pasvminport', SelectedPasvMin);
  PasvMaxP := ReadPortFromServerConfigText(TextLower, 'pasvmaxport', SelectedPasvMax);

  SelectedFtpPort := FtpP;
  SelectedFtpsPort := FtpsP;
  SelectedMgmtPort := MgmtP;
  if PasvMinP <= PasvMaxP then
  begin
    SelectedPasvMin := PasvMinP;
    SelectedPasvMax := PasvMaxP;
  end;
end;

function IsTcpPortInUse(const Port: Integer): Boolean;
var
  PsScript: string;
  PsArgs: string;
  ResultCode: Integer;
begin
  Result := False;
  PsScript :=
    'try { ' +
    '  $l = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Any, ' + IntToStr(Port) + '); ' +
    '  $l.ExclusiveAddressUse = $true; ' +
    '  $l.Start(); $l.Stop(); ' +
    '  if ([System.Net.Sockets.Socket]::OSSupportsIPv6) { ' +
    '    $l6 = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::IPv6Any, ' + IntToStr(Port) + '); ' +
    '    $l6.Server.DualMode = $false; $l6.ExclusiveAddressUse = $true; ' +
    '    $l6.Start(); $l6.Stop(); ' +
    '  }; ' +
    '  exit 0 ' +
    '} catch { exit 1 }';
  PsArgs := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' + PsScript + '"';
  if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), PsArgs, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := (ResultCode <> 0);
  end;
end;

function DetectExistingService: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\JinraiFTPD');
end;

function DetectExistingFirewall: Boolean;
var
  ResultCodeControl: Integer;
  ResultCodePassive: Integer;
begin
  Result := False;
  if Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall show rule name="JinraiFTPD FTPS Control"', '', SW_HIDE, ewWaitUntilTerminated, ResultCodeControl) then
  begin
    if ResultCodeControl = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;

  if Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall show rule name="JinraiFTPD FTPS Passive"', '', SW_HIDE, ewWaitUntilTerminated, ResultCodePassive) then
  begin
    if ResultCodePassive = 0 then
      Result := True;
  end;
end;

function DetectExternalFirewallProduct: string;
var
  WbemLocator: Variant;
  WbemServices: Variant;
  FWProducts: Variant;
  FWProduct: Variant;
  I: Integer;
  Count: Integer;
  StateVar: Variant;
  StateVal: Integer;
  NameVar: Variant;
  DisplayName: string;
  LowerName: string;
begin
  Result := '';
  try
    WbemLocator := CreateOleObject('WbemScripting.SWbemLocator');
    WbemServices := WbemLocator.ConnectServer('.', 'root\SecurityCenter2');
    FWProducts := WbemServices.ExecQuery('SELECT displayName, productState FROM FirewallProduct');
    Count := FWProducts.Count;
    for I := 0 to Count - 1 do
    begin
      FWProduct := FWProducts.ItemIndex(I);
      StateVar := FWProduct.productState;
      NameVar := FWProduct.displayName;
      if (not VarIsNull(StateVar)) and (not VarIsEmpty(StateVar)) and
         (not VarIsNull(NameVar)) and (not VarIsEmpty(NameVar)) then
      begin
        StateVal := StateVar;
        if ((StateVal shr 12) and $0F) = $01 then
        begin
          DisplayName := Trim(String(NameVar));
          LowerName := Lowercase(DisplayName);
          if (DisplayName <> '') and
             (Pos('windows defender', LowerName) = 0) and
             (Pos('microsoft defender', LowerName) = 0) and
             (Pos('windows firewall', LowerName) = 0) then
          begin
            Result := DisplayName;
            Exit;
          end;
        end;
      end;
    end;
  except
    // Windows Server 等 root\SecurityCenter2 非対応環境では未検知として安全にフォールバック
    Result := '';
  end;
end;

function DetectExistingShortcut: Boolean;
begin
  Result := FileExists(ExpandConstant('{commondesktop}\JinraiFTPD Management Console.lnk'))
    or FileExists(ExpandConstant('{userdesktop}\JinraiFTPD Management Console.lnk'));
end;

function NormalizeVersionString(const Raw: string): string;
var
  S: string;
  DashPos: Integer;
  PlusPos: Integer;
begin
  S := Trim(Raw);
  if (Length(S) > 0) and ((S[1] = 'v') or (S[1] = 'V')) then
  begin
    Delete(S, 1, 1);
    S := Trim(S);
  end;

  DashPos := Pos('-', S);
  if DashPos > 0 then
    S := Copy(S, 1, DashPos - 1);

  PlusPos := Pos('+', S);
  if PlusPos > 0 then
    S := Copy(S, 1, PlusPos - 1);

  Result := Trim(S);
end;

function GetInstalledVersion: string;
var
  RawVer: string;
  ExePath: string;
begin
  Result := '';
  if RegQueryStringValue(
    HKLM,
    'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B7D5A8E2-6C4E-4B1B-9F2D-8A3F1C5E7D90}_is1',
    'DisplayVersion',
    RawVer) then
  begin
    Result := NormalizeVersionString(RawVer);
    if Result <> '' then
      Exit;
  end;

  ExePath := ExpandConstant('{autopf}\JinraiFTPD\JinraiFTPD.Host.exe');
  if FileExists(ExePath) and GetVersionNumbersString(ExePath, RawVer) then
  begin
    Result := NormalizeVersionString(RawVer);
  end;
end;

function CompareInstallVersions(const NewVer, InstalledVer: string): Integer;
var
  NormNew: string;
  NormInstalled: string;
  NewPacked: Int64;
  InstalledPacked: Int64;
  Cmp: Integer;
begin
  Result := VER_CMP_UNKNOWN;
  NormNew := NormalizeVersionString(NewVer);
  NormInstalled := NormalizeVersionString(InstalledVer);
  if (NormNew = '') or (NormInstalled = '') then
    Exit;

  if not StrToVersion(NormNew, NewPacked) then
    Exit;
  if not StrToVersion(NormInstalled, InstalledPacked) then
    Exit;

  Cmp := ComparePackedVersion(NewPacked, InstalledPacked);
  if Cmp < 0 then
    Result := VER_CMP_DOWNGRADE
  else if Cmp = 0 then
    Result := VER_CMP_SAME
  else
    Result := VER_CMP_UPGRADE;
end;

function DetectExistingInstall: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B7D5A8E2-6C4E-4B1B-9F2D-8A3F1C5E7D90}_is1')
    or FileExists(ExpandConstant('{autopf}\JinraiFTPD\JinraiFTPD.Host.exe'));
end;

function InitializeSetup(): Boolean;
var
  Msg: string;
  CliDataDir: string;
  ErrMsg: string;
begin
  Result := True;
  CachedInstalledVersion := GetInstalledVersion;
  CachedVersionCompareResult := CompareInstallVersions('{#AppVersion}', CachedInstalledVersion);
  CachedIsExistingInstall := DetectExistingInstall;
  SelectedDataDir := ResolveExistingDataDirectory;
  CliDataDir := Trim(ExpandConstant('{param:DATADIR|}'));
  if (not CachedIsExistingInstall) and (CliDataDir <> '') then
  begin
    if ValidateDataDirectoryPath(CliDataDir, ExpandConstant('{autopf}\JinraiFTPD'), ErrMsg) then
      SelectedDataDir := RemoveBackslashUnlessRoot(CliDataDir)
    else
    begin
      if not WizardSilent then
        MsgBox(ErrMsg, mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;
  SelectedLogDir := DeriveLogDirectory(SelectedDataDir);

  if CachedVersionCompareResult = VER_CMP_DOWNGRADE then
  begin
    if not WizardSilent then
    begin
      if ActiveLanguage = 'english' then
        Msg :=
          'A newer version of JinraiFTPD (v' + CachedInstalledVersion + ') is already installed. Downgrading to v{#AppVersion} is not supported.' + #13#10 + #13#10 +
          'To install an older version, please uninstall the current version first.'
      else
        Msg :=
          'より新しいバージョンの JinraiFTPD (v' + CachedInstalledVersion + ') がすでにインストールされているため、v{#AppVersion} へのダウングレードはできません。' + #13#10 + #13#10 +
          '古いバージョンをインストールする場合は、先に現在のバージョンをアンインストールしてください。';

      MsgBox(Msg, mbError, MB_OK);
    end;
    Result := False;
  end;
end;

function IsExistingInstall: Boolean;
begin
  Result := CachedIsExistingInstall;
  if (not Result) and (WizardForm <> nil) then
  begin
    Result := FileExists(AddBackslash(WizardDirValue) + 'JinraiFTPD.Host.exe');
  end;
end;

function HasExistingService: Boolean;
begin
  Result := CachedHasExistingService;
end;

function IsExistingServiceStopped: Boolean;
begin
  Result := HasExistingService and (not ServiceWasRunningBeforeInstall);
end;

function HasExistingFirewall: Boolean;
begin
  Result := CachedHasExistingFirewall;
end;

function HasExistingShortcut: Boolean;
begin
  Result := CachedHasExistingShortcut;
end;

function IsWindowsFirewallAvailable: Boolean;
begin
  Result := CachedIsWindowsFirewallAvailable;
end;

function AreAllApplicableTasksExisting: Boolean;
begin
  Result := HasExistingService
    and (HasExistingFirewall or (not IsWindowsFirewallAvailable))
    and ((not WizardIsComponentSelected('desktop')) or HasExistingShortcut);
end;

procedure InitializeWizard;
var
  CfgPath: string;
begin
  SelectedFtpPort := 21;
  SelectedFtpsPort := 990;
  SelectedMgmtPort := 8443;
  SelectedPasvMin := 50000;
  SelectedPasvMax := 50100;
  StartServiceRunIndex := -1;
  LaunchWebUiRunIndex := -1;
  LastStartServiceChecked := True;
  ServiceWasRunningBeforeInstall := False;
  FinishedLabelBaseCaption := '';
  FinishedLabelBaseCaptured := False;

  if Trim(SelectedDataDir) = '' then
    SelectedDataDir := ResolveExistingDataDirectory;
  if Trim(SelectedLogDir) = '' then
    SelectedLogDir := DeriveLogDirectory(SelectedDataDir);

  CfgPath := AddBackslash(SelectedDataDir) + 'server-config.json';
  ExistingServerConfigFound := FileExists(CfgPath);
  if ExistingServerConfigFound then
  begin
    LoadPortsFromServerConfig;
  end;

  CachedHasExistingService := DetectExistingService;
  ServiceWasRunningBeforeInstall := CachedHasExistingService and IsJinraiServiceRunning('JinraiFTPD');
  CachedExternalFirewallName := DetectExternalFirewallProduct;
  CachedIsWindowsFirewallAvailable := IsJinraiServiceRunning('MpsSvc') and (CachedExternalFirewallName = '');
  if CachedIsWindowsFirewallAvailable then
    CachedHasExistingFirewall := DetectExistingFirewall
  else
    CachedHasExistingFirewall := False;
  CachedHasExistingShortcut := DetectExistingShortcut;
  CachedIsExistingInstall := DetectExistingInstall;

  DataDirPage := CreateInputDirPage(
    wpSelectDir,
    ExpandConstant('{cm:DataDirPageTitle}'),
    ExpandConstant('{cm:DataDirPageSubtitle}'),
    ExpandConstant('{cm:DataDirPageDesc}'),
    False,
    '');
  DataDirPage.Add(ExpandConstant('{cm:DataDirLabel}'));
  DataDirPage.Values[0] := SelectedDataDir;

  PortConfigPage := CreateInputQueryPage(
    wpSelectComponents,
    ExpandConstant('{cm:PortPageTitle}'),
    ExpandConstant('{cm:PortPageSubtitle}'),
    ExpandConstant('{cm:PortPageDesc}'));
  PortConfigPage.Add(ExpandConstant('{cm:PortLabelFtp}'), False);
  PortConfigPage.Add(ExpandConstant('{cm:PortLabelFtps}'), False);
  PortConfigPage.Add(ExpandConstant('{cm:PortLabelMgmt}'), False);
  PortConfigPage.Add(ExpandConstant('{cm:PortLabelPasv}'), False);

  PortConfigPage.Values[0] := '21';
  PortConfigPage.Values[1] := '990';
  PortConfigPage.Values[2] := '8443';
  PortConfigPage.Values[3] := '50000-50100';
end;

procedure ApplyExistingTaskStates;
var
  I: Integer;
  CaptionText: string;
  SvcCaption: string;
  AutoStartCaption: string;
  FwCaption: string;
  ShortcutCaption: string;
begin
  if (WizardForm = nil) or (WizardForm.TasksList = nil) then
    Exit;

  SvcCaption := ExpandConstant('{cm:TaskRegisterService}');
  AutoStartCaption := ExpandConstant('{cm:TaskAutoStartService}');
  FwCaption := ExpandConstant('{cm:TaskAllowFirewall}');
  ShortcutCaption := ExpandConstant('{cm:TaskCreateDesktopIcon}');

  for I := 0 to WizardForm.TasksList.Items.Count - 1 do
  begin
    CaptionText := WizardForm.TasksList.ItemCaption[I];
    if HasExistingService and (Pos(SvcCaption, CaptionText) = 1) then
    begin
      WizardForm.TasksList.Checked[I] := False;
      WizardForm.TasksList.ItemEnabled[I] := False;
      if ActiveLanguage = 'english' then
      begin
        if ServiceWasRunningBeforeInstall then
          WizardForm.TasksList.ItemCaption[I] := SvcCaption + ' (Already registered - Running)'
        else
          WizardForm.TasksList.ItemCaption[I] := SvcCaption + ' (Already registered - Stopped)';
      end
      else
      begin
        if ServiceWasRunningBeforeInstall then
          WizardForm.TasksList.ItemCaption[I] := SvcCaption + ' (登録済み・稼働中)'
        else
          WizardForm.TasksList.ItemCaption[I] := SvcCaption + ' (登録済み・停止中)';
      end;
    end
    else if HasExistingService and (CaptionText = AutoStartCaption) then
    begin
      WizardForm.TasksList.Checked[I] := False;
      WizardForm.TasksList.ItemEnabled[I] := False;
    end
    else if (not IsWindowsFirewallAvailable) and (Pos(FwCaption, CaptionText) = 1) then
    begin
      WizardForm.TasksList.Checked[I] := False;
      WizardForm.TasksList.ItemEnabled[I] := False;
      if ActiveLanguage = 'english' then
      begin
        if CachedExternalFirewallName <> '' then
          WizardForm.TasksList.ItemCaption[I] := FwCaption + ' (Managed by ' + CachedExternalFirewallName + ' — manual configuration required)'
        else
          WizardForm.TasksList.ItemCaption[I] := FwCaption + ' (Windows Firewall is disabled — manual configuration required)';
      end
      else
      begin
        if CachedExternalFirewallName <> '' then
          WizardForm.TasksList.ItemCaption[I] := FwCaption + ' (' + CachedExternalFirewallName + ' で管理中のため手動設定が必要)'
        else
          WizardForm.TasksList.ItemCaption[I] := FwCaption + ' (Windows ファイアウォール無効のため手動設定が必要)';
      end;
    end
    else if HasExistingFirewall and (Pos(FwCaption, CaptionText) = 1) then
    begin
      WizardForm.TasksList.Checked[I] := False;
      WizardForm.TasksList.ItemEnabled[I] := False;
    end
    else if HasExistingShortcut and (CaptionText = ShortcutCaption) then
    begin
      WizardForm.TasksList.Checked[I] := False;
      WizardForm.TasksList.ItemEnabled[I] := False;
    end;
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (DataDirPage <> nil) and (PageID = DataDirPage.ID) and IsExistingInstall then
  begin
    Result := True;
    Exit;
  end;

  if (PortConfigPage <> nil) and (PageID = PortConfigPage.ID) and ExistingServerConfigFound then
  begin
    Result := True;
    Exit;
  end;

  if (PageID = wpSelectTasks) and AreAllApplicableTasksExisting then
  begin
    Result := True;
  end;
end;

procedure SyncFinishRunListCheckStates(const IsInitial: Boolean);
var
  StartChecked: Boolean;
begin
  if (WizardForm = nil) or (WizardForm.RunList = nil) then
    Exit;
  if (StartServiceRunIndex < 0) or (LaunchWebUiRunIndex < 0) then
    Exit;

  StartChecked := WizardForm.RunList.Checked[StartServiceRunIndex];
  if IsInitial then
  begin
    if StartChecked then
    begin
      WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := True;
      WizardForm.RunList.Checked[LaunchWebUiRunIndex] := True;
    end
    else
    begin
      WizardForm.RunList.Checked[LaunchWebUiRunIndex] := False;
      WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := False;
    end;
    LastStartServiceChecked := StartChecked;
    Exit;
  end;

  if not StartChecked then
  begin
    WizardForm.RunList.Checked[LaunchWebUiRunIndex] := False;
    WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := False;
  end
  else if not LastStartServiceChecked then
  begin
    WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := True;
    WizardForm.RunList.Checked[LaunchWebUiRunIndex] := True;
  end;

  LastStartServiceChecked := StartChecked;
end;

procedure OnFinishRunListClickCheck(Sender: TObject);
begin
  SyncFinishRunListCheckStates(False);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  InstalledVer: string;
  FallbackVer: string;
  VerCmp: Integer;
  FinishedNotice: string;
  MinRunListTop: Integer;
  RunListBottom: Integer;
  I: Integer;
  ItemText: string;
  StartSvcCaption: string;
  LaunchWebCaption: string;
begin
  if CurPageID = wpSelectTasks then
  begin
    ApplyExistingTaskStates;
    Exit;
  end;

  if CurPageID = wpFinished then
  begin
    if (WizardForm <> nil) and (WizardForm.FinishedLabel <> nil) then
    begin
      if not FinishedLabelBaseCaptured then
      begin
        FinishedLabelBaseCaption := WizardForm.FinishedLabel.Caption;
        FinishedLabelBaseCaptured := True;
      end;

      if IsExistingServiceStopped then
      begin
        if ActiveLanguage = 'english' then
          FinishedNotice :=
            'The existing Windows service (JinraiFTPD) was stopped before installation. You can start it using the checkbox below or manually from Windows Services (services.msc).'
        else
          FinishedNotice :=
            '既存の Windows サービス (JinraiFTPD) はインストール前から停止状態でした。必要に応じて下のチェックボックスから開始するか、Windows の「サービス (services.msc)」から手動で開始してください。';

        WizardForm.FinishedLabel.Caption := FinishedLabelBaseCaption + #13#10 + #13#10 + FinishedNotice;
      end
      else
      begin
        WizardForm.FinishedLabel.Caption := FinishedLabelBaseCaption;
      end;

      WizardForm.FinishedLabel.WordWrap := True;
      WizardForm.FinishedLabel.AdjustHeight;

      if WizardForm.RunList <> nil then
      begin
        MinRunListTop := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(12);
        if WizardForm.RunList.Top < MinRunListTop then
        begin
          RunListBottom := WizardForm.RunList.Top + WizardForm.RunList.Height;
          WizardForm.RunList.Top := MinRunListTop;
          if RunListBottom - MinRunListTop >= ScaleY(64) then
            WizardForm.RunList.Height := RunListBottom - MinRunListTop
          else
            WizardForm.RunList.Height := ScaleY(64);
        end;

        StartServiceRunIndex := -1;
        LaunchWebUiRunIndex := -1;
        StartSvcCaption := ExpandConstant('{cm:StartServiceDesc}');
        LaunchWebCaption := ExpandConstant('{cm:LaunchWebUiDesc}');
        for I := 0 to WizardForm.RunList.Items.Count - 1 do
        begin
          ItemText := WizardForm.RunList.ItemCaption[I];
          if ItemText = StartSvcCaption then
            StartServiceRunIndex := I
          else if ItemText = LaunchWebCaption then
            LaunchWebUiRunIndex := I;
        end;

        WizardForm.RunList.OnClickCheck := @OnFinishRunListClickCheck;
        SyncFinishRunListCheckStates(True);
      end;
    end;
    Exit;
  end;

  if CurPageID = wpReady then
  begin
    if IsExistingInstall then
    begin
      InstalledVer := CachedInstalledVersion;
      VerCmp := CachedVersionCompareResult;
      if (VerCmp = VER_CMP_UNKNOWN) and (WizardForm <> nil) then
      begin
        if GetVersionNumbersString(AddBackslash(WizardDirValue) + 'JinraiFTPD.Host.exe', FallbackVer) then
        begin
          InstalledVer := NormalizeVersionString(FallbackVer);
          VerCmp := CompareInstallVersions('{#AppVersion}', InstalledVer);
        end;
      end;

      if VerCmp = VER_CMP_SAME then
      begin
        if ActiveLanguage = 'english' then
        begin
          WizardForm.NextButton.Caption := '&Reinstall';
          WizardForm.PageNameLabel.Caption := 'Ready to Reinstall';
          WizardForm.PageDescriptionLabel.Caption := 'The same version (v{#AppVersion}) is already installed. Setup is ready to reinstall (repair) JinraiFTPD.';
          WizardForm.ReadyLabel.Caption := 'Existing configuration, database, certificates, and registered tasks will be preserved. Click Reinstall to repair the existing installation.';
        end
        else
        begin
          WizardForm.NextButton.Caption := '再インストール(&R)';
          WizardForm.PageNameLabel.Caption := '再インストールの準備完了';
          WizardForm.PageDescriptionLabel.Caption := 'すでに同じバージョン (v{#AppVersion}) がインストールされています。再インストール(修復)を行う準備が整いました。';
          WizardForm.ReadyLabel.Caption := '既存の設定・データベース・証明書・登録済みタスクは保持されます。「再インストール」をクリックすると実行ファイルの修復・再配置を開始します。';
        end;
      end
      else
      begin
        if ActiveLanguage = 'english' then
        begin
          WizardForm.NextButton.Caption := '&Update';
          WizardForm.PageNameLabel.Caption := 'Ready to Update';
          if InstalledVer <> '' then
            WizardForm.PageDescriptionLabel.Caption := 'Setup is now ready to update JinraiFTPD on your computer (v' + InstalledVer + ' -> v{#AppVersion}).'
          else
            WizardForm.PageDescriptionLabel.Caption := 'Setup is now ready to update JinraiFTPD on your computer.';
          WizardForm.ReadyLabel.Caption := 'Existing configuration, database, and certificates will be preserved. Click Update to overwrite the existing installation.';
        end
        else
        begin
          WizardForm.NextButton.Caption := '更新(&U)';
          WizardForm.PageNameLabel.Caption := '更新の準備完了';
          if InstalledVer <> '' then
            WizardForm.PageDescriptionLabel.Caption := 'JinraiFTPD (v' + InstalledVer + ' → v{#AppVersion}) へ上書き更新する準備が整いました。'
          else
            WizardForm.PageDescriptionLabel.Caption := 'JinraiFTPD を最新バージョンへ上書き更新する準備が整いました。';
          WizardForm.ReadyLabel.Caption := '既存の設定・データベース・証明書・登録済みタスクは保持されます。「更新」をクリックすると上書き更新を開始します。';
        end;
      end;
    end
    else
    begin
      WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
      WizardForm.PageNameLabel.Caption := SetupMessage(msgWizardReady);
      WizardForm.PageDescriptionLabel.Caption := FmtMessage(SetupMessage(msgReadyLabel1), ['JinraiFTPD']);
    end;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  FtpP, FtpsP, MgmtP, PasvMinP, PasvMaxP: Integer;
  CheckPorts: array[0..2] of Integer;
  Idx: Integer;
  Msg: string;
  DataDirErr: string;
  ChosenDataDir: string;
  CfgPath: string;
begin
  Result := True;
  if (DataDirPage <> nil) and (CurPageID = DataDirPage.ID) then
  begin
    ChosenDataDir := Trim(DataDirPage.Values[0]);
    if not ValidateDataDirectoryPath(ChosenDataDir, WizardDirValue, DataDirErr) then
    begin
      MsgBox(DataDirErr, mbError, MB_OK);
      Result := False;
      Exit;
    end;

    SelectedDataDir := RemoveBackslashUnlessRoot(ChosenDataDir);
    SelectedLogDir := DeriveLogDirectory(SelectedDataDir);
    CfgPath := AddBackslash(SelectedDataDir) + 'server-config.json';
    ExistingServerConfigFound := FileExists(CfgPath);
    if ExistingServerConfigFound then
      LoadPortsFromServerConfig;
    Exit;
  end;

  if (PortConfigPage = nil) or (CurPageID <> PortConfigPage.ID) then
    Exit;

  if not TryParsePortString(PortConfigPage.Values[0], FtpP) then
  begin
    MsgBox('FTP 制御ポートには 1〜65535 の整数を指定してください。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not TryParsePortString(PortConfigPage.Values[1], FtpsP) then
  begin
    MsgBox('Implicit FTPS ポートには 1〜65535 の整数を指定してください。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not TryParsePortString(PortConfigPage.Values[2], MgmtP) then
  begin
    MsgBox('管理 Web UI ポートには 1〜65535 の整数を指定してください。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not TryParsePasvRangeString(PortConfigPage.Values[3], PasvMinP, PasvMaxP) then
  begin
    MsgBox('PASV ポート範囲は "開始-終了" 形式(例: 50000-50100、1〜65535、開始 <= 終了)で指定してください。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if (FtpP = FtpsP) or (FtpP = MgmtP) or (FtpsP = MgmtP) then
  begin
    MsgBox('FTP 制御ポート・Implicit FTPS ポート・管理 Web UI ポートに同じ番号は指定できません。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if ((FtpP >= PasvMinP) and (FtpP <= PasvMaxP)) or
     ((FtpsP >= PasvMinP) and (FtpsP <= PasvMaxP)) or
     ((MgmtP >= PasvMinP) and (MgmtP <= PasvMaxP)) then
  begin
    MsgBox('FTP / FTPS / 管理 Web UI ポートが PASV ポート範囲と重複しています。', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  CheckPorts[0] := FtpP;
  CheckPorts[1] := FtpsP;
  CheckPorts[2] := MgmtP;
  for Idx := 0 to 2 do
  begin
    if IsTcpPortInUse(CheckPorts[Idx]) then
    begin
      if ActiveLanguage = 'english' then
        Msg := 'Port ' + IntToStr(CheckPorts[Idx]) + ' is already in use by another program. Do you want to change to another port? (Choose "No" to continue anyway.)'
      else
        Msg := 'ポート ' + IntToStr(CheckPorts[Idx]) + ' はすでに他のプログラムで使用されています。別のポートに変更しますか？(「いいえ」を選ぶとこのまま続行します)';
      if MsgBox(Msg, mbConfirmation, MB_YESNO) = IDYES then
      begin
        Result := False;
        Exit;
      end;
    end;
  end;

  SelectedFtpPort := FtpP;
  SelectedFtpsPort := FtpsP;
  SelectedMgmtPort := MgmtP;
  SelectedPasvMin := PasvMinP;
  SelectedPasvMax := PasvMaxP;
end;

function ShouldRunInitialSetup: Boolean;
begin
  Result := not ExistingServerConfigFound;
end;

function ShouldInstallNewServiceAuto: Boolean;
begin
  Result := (not HasExistingService) and WizardIsTaskSelected('service\autostart');
end;

function ShouldInstallNewServiceManual: Boolean;
begin
  Result := (not HasExistingService) and WizardIsTaskSelected('service') and (not WizardIsTaskSelected('service\autostart'));
end;

function ShouldRestartExistingService: Boolean;
begin
  Result := HasExistingService and ServiceWasRunningBeforeInstall;
end;

function ShouldConfigureFirewall: Boolean;
begin
  Result := IsWindowsFirewallAvailable and (not HasExistingFirewall) and WizardIsTaskSelected('firewall');
end;

function ShouldCreateDesktopShortcut: Boolean;
begin
  Result := (not HasExistingShortcut) and WizardIsTaskSelected('desktopicon');
end;

function ShouldStartServiceSilently: Boolean;
begin
  Result := WizardSilent
    and (not IsJinraiServiceRunning('JinraiFTPD'))
    and (ShouldInstallNewServiceAuto or ShouldRestartExistingService);
end;

function IsServiceAvailableForFinishPage: Boolean;
begin
  Result := HasExistingService or WizardIsTaskSelected('service');
end;

function ShouldShowOpenWebUi: Boolean;
begin
  Result := IsServiceAvailableForFinishPage;
end;

function ResolveEffectiveManagementPort: Integer;
var
  CfgPath: string;
  RawAnsi: AnsiString;
begin
  Result := 8443;
  CfgPath := AddBackslash(GetDataDir('')) + 'server-config.json';
  if FileExists(CfgPath) then
  begin
    Result := ReadManagementPortFromServerConfig;
    if (Result >= 1) and (Result <= 65535) then
      Exit;
  end;

  CfgPath := AddBackslash(ExpandConstant('{app}')) + 'appsettings.json';
  if FileExists(CfgPath) and LoadStringFromFile(CfgPath, RawAnsi) then
  begin
    Result := ReadPortFromServerConfigText(Lowercase(String(RawAnsi)), 'httpsport', 8443);
    if (Result >= 1) and (Result <= 65535) then
      Exit;
  end;

  if (SelectedMgmtPort >= 1) and (SelectedMgmtPort <= 65535) then
    Result := SelectedMgmtPort
  else
    Result := 8443;
end;

function GetSafeStartServicePsArgs(Param: string): string;
begin
  Result :=
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' +
    '$s = Get-Service -Name ''JinraiFTPD'' -ErrorAction SilentlyContinue; ' +
    'if ($null -ne $s -and $s.Status -ne ''Running'' -and $s.Status -ne ''StartPending'') { ' +
    '  Start-Service -Name ''JinraiFTPD'' -ErrorAction Stop ' +
    '}"';
end;

function GetWaitAndOpenWebUiPsArgs(Param: string): string;
var
  Port: Integer;
  PortStr: string;
begin
  Port := ResolveEffectiveManagementPort;
  PortStr := IntToStr(Port);
  Result :=
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' +
    '$p = ' + PortStr + '; ' +
    '$sw = [System.Diagnostics.Stopwatch]::StartNew(); ' +
    'while ($sw.ElapsedMilliseconds -lt 15000) { ' +
    '  $c = $null; ' +
    '  try { ' +
    '    $c = New-Object System.Net.Sockets.TcpClient; ' +
    '    $ar = $c.BeginConnect(''127.0.0.1'', $p, $null, $null); ' +
    '    if ($ar.AsyncWaitHandle.WaitOne(500) -and $c.Connected) { break } ' +
    '  } catch {} finally { if ($null -ne $c) { $c.Close() } }; ' +
    '  $rem = 500 - [int]($sw.ElapsedMilliseconds % 500); ' +
    '  if ($rem -gt 0 -and $sw.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds $rem } ' +
    '}; ' +
    'Start-Process ''https://localhost:' + PortStr + '/''"';
end;

function GetFtpPort(Param: string): string;
begin
  Result := IntToStr(SelectedFtpPort);
end;

function GetFtpsPort(Param: string): string;
begin
  Result := IntToStr(SelectedFtpsPort);
end;

function GetMgmtPort(Param: string): string;
begin
  Result := IntToStr(SelectedMgmtPort);
end;

function GetPasvMinPort(Param: string): string;
begin
  Result := IntToStr(SelectedPasvMin);
end;

function GetPasvMaxPort(Param: string): string;
begin
  Result := IntToStr(SelectedPasvMax);
end;

function GetFirewallControlPorts(Param: string): string;
begin
  Result := IntToStr(SelectedFtpPort) + ',' + IntToStr(SelectedFtpsPort);
end;

function GetFirewallPasvRange(Param: string): string;
begin
  Result := IntToStr(SelectedPasvMin) + '-' + IntToStr(SelectedPasvMax);
end;

function GetWebUiUrl(Param: string): string;
var
  Port: Integer;
begin
  Port := ResolveEffectiveManagementPort;
  if (Port < 1) or (Port > 65535) then
    Port := 8443;
  Result := 'https://localhost:' + IntToStr(Port) + '/';
end;

function AppendReadyMemoSection(const Current, Section, NewLine: string): string;
begin
  if Section = '' then
  begin
    Result := Current;
    Exit;
  end;

  if Current <> '' then
    Result := Current + NewLine + NewLine + Section
  else
    Result := Section;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  DataDirMemo: string;
  Notice: string;
  PortsLine: string;
begin
  if ActiveLanguage = 'english' then
    DataDirMemo := 'Data directory:' + NewLine + Space + GetDataDir('')
  else
    DataDirMemo := 'データフォルダ:' + NewLine + Space + GetDataDir('');

  Result := '';
  Result := AppendReadyMemoSection(Result, MemoUserInfoInfo, NewLine);
  Result := AppendReadyMemoSection(Result, MemoDirInfo, NewLine);
  Result := AppendReadyMemoSection(Result, DataDirMemo, NewLine);
  Result := AppendReadyMemoSection(Result, MemoTypeInfo, NewLine);
  Result := AppendReadyMemoSection(Result, MemoComponentsInfo, NewLine);
  Result := AppendReadyMemoSection(Result, MemoGroupInfo, NewLine);
  Result := AppendReadyMemoSection(Result, MemoTasksInfo, NewLine);

  if not IsWindowsFirewallAvailable then
  begin
    if ActiveLanguage = 'english' then
    begin
      PortsLine :=
        Space + Space + 'FTP Control: ' + IntToStr(SelectedFtpPort) +
        ' / Implicit FTPS: ' + IntToStr(SelectedFtpsPort) +
        ' / PASV Range: ' + IntToStr(SelectedPasvMin) + '-' + IntToStr(SelectedPasvMax);
      if CachedExternalFirewallName <> '' then
      begin
        Notice :=
          '[Firewall Configuration Notice]' + NewLine +
          Space + 'Firewall is managed by third-party security software (' + CachedExternalFirewallName + '), so automatic Windows Firewall configuration will be skipped.' + NewLine +
          Space + 'To allow external connections, please manually open the following TCP ports in your security software:' + NewLine +
          PortsLine;
      end
      else
      begin
        Notice :=
          '[Firewall Configuration Notice]' + NewLine +
          Space + 'Windows Firewall is disabled, so automatic Windows Firewall configuration will be skipped.' + NewLine +
          Space + 'To allow external connections, please manually open the following TCP ports in your security software or firewall:' + NewLine +
          PortsLine;
      end;
    end
    else
    begin
      PortsLine :=
        Space + Space + 'FTP 制御: ' + IntToStr(SelectedFtpPort) +
        ' / Implicit FTPS: ' + IntToStr(SelectedFtpsPort) +
        ' / PASV 範囲: ' + IntToStr(SelectedPasvMin) + '-' + IntToStr(SelectedPasvMax);
      if CachedExternalFirewallName <> '' then
      begin
        Notice :=
          '[ファイアウォール設定に関する注意]' + NewLine +
          Space + '外部セキュリティソフト (' + CachedExternalFirewallName + ') で管理されているため、Windows ファイアウォールの自動設定はスキップされます。' + NewLine +
          Space + '外部から接続する場合は、セキュリティソフト側で以下の TCP ポートを手動許可してください:' + NewLine +
          PortsLine;
      end
      else
      begin
        Notice :=
          '[ファイアウォール設定に関する注意]' + NewLine +
          Space + 'Windows ファイアウォールが無効のため、Windows ファイアウォールの自動設定はスキップされます。' + NewLine +
          Space + '外部から接続する場合は、セキュリティソフトまたはファイアウォール側で以下の TCP ポートを手動許可してください:' + NewLine +
          PortsLine;
      end;
    end;

    Result := AppendReadyMemoSection(Result, Notice, NewLine);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  ServiceWasRunningBeforeInstall := HasExistingService and IsJinraiServiceRunning('JinraiFTPD');
  if not StopAndTerminateJinraiProcesses(False) then
  begin
    Result := 'Existing JinraiFTPD Windows Service could not be stopped within 15 seconds. Please stop the service manually and retry.';
  end;
end;

procedure RemoveLegacyWwwRootDir;
var
  WwwRootDir: string;
  Attempt: Integer;
  ResultCode: Integer;
begin
  WwwRootDir := ExpandConstant('{app}\wwwroot');
  if not DirExists(WwwRootDir) then
    Exit;

  for Attempt := 1 to 10 do
  begin
    DelTree(WwwRootDir, True, True, True);
    RemoveDir(WwwRootDir);
    if not DirExists(WwwRootDir) then
      Exit;

    if Attempt >= 2 then
    begin
      Exec(
        ExpandConstant('{sys}\attrib.exe'),
        '-R -S -H "' + WwwRootDir + '\*.*" /S /D',
        '',
        SW_HIDE,
        ewWaitUntilTerminated,
        ResultCode);
      Exec(
        ExpandConstant('{cmd}'),
        '/C rmdir /S /Q "' + WwwRootDir + '"',
        '',
        SW_HIDE,
        ewWaitUntilTerminated,
        ResultCode);
      if not DirExists(WwwRootDir) then
        Exit;
    end;

    Sleep(300);
  end;

  Log('Warning: Failed to remove legacy wwwroot directory: ' + WwwRootDir);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssInstall) or (CurStep = ssPostInstall) then
  begin
    RemoveLegacyWwwRootDir;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  CachedUninstallDataDir := ResolveExistingDataDirectory;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: string;
  Msg: string;
  ErrorCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopAndTerminateJinraiProcesses(True);
  end
  else if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
  begin
    DataDir := Trim(CachedUninstallDataDir);
    if DataDir = '' then
      DataDir := ResolveExistingDataDirectory;
    if (not DirExists(DataDir)) and (ExtractFileDir(DataDir) <> '') then
      DataDir := ExtractFileDir(DataDir);
    if DirExists(DataDir) then
    begin
      if ActiveLanguage = 'english' then
        Msg :=
          'JinraiFTPD has been uninstalled.' + #13#10 + #13#10 +
          'Configuration, database, and log files (' + DataDir + ') were preserved to protect your data.' + #13#10 +
          'To completely remove JinraiFTPD, please delete this folder manually.' + #13#10 + #13#10 +
          'Would you like to open the data folder in File Explorer now?'
      else
        Msg :=
          'JinraiFTPD のアンインストールが完了しました。' + #13#10 + #13#10 +
          '設定・データベース・ログ(' + DataDir + ')はデータ保護のため残されています。' + #13#10 +
          '完全に削除する場合は、このフォルダを手動で削除してください。' + #13#10 + #13#10 +
          '今すぐデータフォルダをエクスプローラーで開きますか？';

      if MsgBox(Msg, mbConfirmation, MB_YESNO) = IDYES then
      begin
        ShellExec('open', 'explorer.exe', '"' + DataDir + '"', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
      end;
    end;
  end;
end;
