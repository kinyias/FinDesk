; FinDesk (LanAccountingSuite) — Server All-in-One Installer (Inno Setup 6)
; Bao gồm: Accounting.Api (Windows Service LanAccountingServer) + accounting-web (wwwroot)
;          Accounting.DesktopShell (Mode=Server) + PostgreSQL 16 Silent Setup + WebView2 Runtime

#define MyAppName "FinDesk Server"
#define MyAppShortName "FinDesk"
#ifndef MyAppVersion
#define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "FinDesk Accounting"
#define MyAppExeName "Accounting.DesktopShell.exe"

[Setup]
AppId={{8F6E872A-5A6C-4C10-9F53-0D7F4B1E1001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\FinDesk Server
DefaultGroupName=FinDesk
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=Output
OutputBaseFilename=ServerSetup
Compression=lzma2/normal
SolidCompression=no
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartIfNeededByRun=no
#ifexist "..\src\Accounting.DesktopShell\Assets\app.ico"
SetupIconFile=..\src\Accounting.DesktopShell\Assets\app.ico
#endif
UninstallDisplayIcon={app}\App\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Tạo biểu tượng FinDesk trên màn hình Desktop"; GroupDescription: "Tùy chọn khác:"

[Files]
; ASP.NET Core .NET 10 Self-Contained API + React SPA tĩnh trong wwwroot\
Source: "staging\Server\Api\*"; DestDir: "{app}\Api"; Flags: ignoreversion recursesubdirs createallsubdirs

; WPF DesktopShell Self-Contained (Mode = Server)
Source: "staging\Server\App\*"; DestDir: "{app}\App"; Flags: ignoreversion recursesubdirs createallsubdirs

; Scripts cấu hình PostgreSQL, Migration, Windows Service, Firewall, dò IP LAN
Source: "scripts\setup-server.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\uninstall-server.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\detect-lan-ip.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion

; Tài liệu triển khai & xử lý sự cố
#ifexist "..\docs\DEPLOYMENT_GUIDE.md"
Source: "..\docs\DEPLOYMENT_GUIDE.md"; DestDir: "{app}\docs"; Flags: ignoreversion
#endif

; Redistributables tùy chọn (nhúng tự động nếu đặt trong installer\redist\ và không truyền /DSkipRedist)
#ifndef SkipRedist
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Source: "redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: ignoreversion deleteafterinstall nocompression
#endif
#ifexist "redist\postgresql-16-windows-x64.exe"
Source: "redist\postgresql-16-windows-x64.exe"; DestDir: "{app}\redist"; Flags: ignoreversion nocompression
#endif
#endif

[Icons]
Name: "{autoprograms}\{#MyAppShortName}\FinDesk (Máy chủ)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"
Name: "{autodesktop}\FinDesk (Máy chủ)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Tasks: desktopicon

[Run]
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; Check: NeedsWebView2Runtime; StatusMsg: "Đang cài đặt Microsoft Edge WebView2 Runtime..."
#endif
Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Description: "Mở ứng dụng FinDesk ngay sau khi hoàn tất"; Check: ShouldLaunchServerApp; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\scripts\uninstall-server.ps1"" -ApiPort 5000"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveFinDeskServerService"

[Code]
var
  DbConfigPage: TInputQueryWizardPage;
  ServerSetupFailed: Boolean;
  ServerSetupExitCode: Integer;

procedure InitializeWizard;
begin
  ServerSetupFailed := False;
  ServerSetupExitCode := 0;

  DbConfigPage := CreateInputQueryPage(
    wpSelectDir,
    'Cấu hình Cơ sở dữ liệu PostgreSQL',
    'Thiết lập kết nối PostgreSQL 16 cục bộ cho máy chủ LAN FinDesk',
    'Nếu máy chủ đã cài sẵn PostgreSQL, nhập đúng mật khẩu user postgres bên dưới. ' +
    'Nếu chưa cài PostgreSQL, bộ cài sẽ tự động cài đặt mới với mật khẩu này.'
  );
  DbConfigPage.Add('Mật khẩu quản trị PostgreSQL (user postgres):', True);
  DbConfigPage.Add('Mật khẩu tài khoản dữ liệu FinDesk (findesk):', True);
  DbConfigPage.Values[0] := 'root';
  DbConfigPage.Values[1] := 'Admin@123';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = DbConfigPage.ID then
  begin
    if Trim(DbConfigPage.Values[0]) = '' then
    begin
      MsgBox('Vui lòng nhập mật khẩu quản trị PostgreSQL (user postgres).', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Trim(DbConfigPage.Values[1]) = '' then
    begin
      MsgBox('Vui lòng nhập mật khẩu tài khoản dữ liệu FinDesk (findesk).', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Length(DbConfigPage.Values[1]) < 8 then
    begin
      MsgBox('Mật khẩu tài khoản dữ liệu FinDesk (findesk) phải có ít nhất 8 ký tự.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { Dừng Windows Service LanAccountingServer và đóng DesktopShell (nếu đang mở) để tránh khóa tệp khi nâng cấp }
  Exec(
    'powershell.exe',
    '-NoProfile -ExecutionPolicy Bypass -Command "$svc = Get-Service -Name ''LanAccountingServer'' -ErrorAction SilentlyContinue; if ($svc -and $svc.Status -ne ''Stopped'') { Stop-Service -Name ''LanAccountingServer'' -Force -ErrorAction SilentlyContinue; $svc.WaitForStatus(''Stopped'', [TimeSpan]::FromSeconds(25)) }; Get-Process -Name ''Accounting.DesktopShell'' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue"',
    '',
    SW_HIDE,
    ewWaitUntilTerminated,
    ResultCode
  );
  Result := '';
end;

function NeedsWebView2Runtime: Boolean;
var
  Version: String;
  ClientKey: String;
begin
  ClientKey := 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  if RegQueryStringValue(HKLM, ClientKey, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0') then
  begin
    Result := False;
    Exit;
  end;

  ClientKey := 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  if RegQueryStringValue(HKCU, ClientKey, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0') then
  begin
    Result := False;
    Exit;
  end;

  Result := True;
end;

function ShouldLaunchServerApp: Boolean;
begin
  Result := not ServerSetupFailed;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  InstallDir, RedistDir, SecretsFile, Params: String;
  SecretLines: TArrayOfString;
  ExecOk: Boolean;
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    InstallDir := ExpandConstant('{app}');
    RedistDir := ExpandConstant('{app}\redist');
    SecretsFile := ExpandConstant('{tmp}\findesk-setup-secrets.tmp');

    SetArrayLength(SecretLines, 2);
    SecretLines[0] := DbConfigPage.Values[0];
    SecretLines[1] := DbConfigPage.Values[1];
    SaveStringsToUTF8File(SecretsFile, SecretLines, False);

    WizardForm.StatusLabel.Caption :=
      'Đang cấu hình PostgreSQL, khởi tạo dữ liệu, Windows Service và Firewall LAN (TCP 5000)...';

    Params :=
      '-NoProfile -ExecutionPolicy Bypass -File "' + InstallDir + '\scripts\setup-server.ps1" ' +
      '-InstallDir "' + InstallDir + '" ' +
      '-SecretsFile "' + SecretsFile + '" ' +
      '-RedistDir "' + RedistDir + '"';

    ExecOk := Exec('powershell.exe', Params, InstallDir, SW_HIDE, ewWaitUntilTerminated, ResultCode);

    if FileExists(SecretsFile) then
    begin
      DeleteFile(SecretsFile);
    end;

    if (not ExecOk) or (ResultCode <> 0) then
    begin
      ServerSetupFailed := True;
      ServerSetupExitCode := ResultCode;
      MsgBox(
        'Quá trình cấu hình máy chủ FinDesk gặp lỗi (mã lỗi: ' + IntToStr(ResultCode) + ').' + #13#10 + #13#10 +
        'Vui lòng kiểm tra chi tiết tại:' + #13#10 +
        'C:\ProgramData\FinDesk\logs\setup-server.log',
        mbError,
        MB_OK
      );
    end;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  LanInfoFile: String;
  LanLines: TArrayOfString;
  DisplayUrls: String;
  I: Integer;
begin
  if CurPageID = wpFinished then
  begin
    if ServerSetupFailed then
    begin
      WizardForm.FinishedHeadingLabel.Caption := 'Cài đặt FinDesk Server chưa hoàn tất cấu hình';
      WizardForm.FinishedLabel.Caption :=
        'Các tệp chương trình đã được sao chép vào máy, nhưng bước cấu hình cơ sở dữ liệu / Windows Service gặp lỗi (mã lỗi: ' +
        IntToStr(ServerSetupExitCode) + ').' + #13#10 + #13#10 +
        'Vui lòng mở tệp nhật ký để xem nguyên nhân cụ thể và khắc phục:' + #13#10 +
        'C:\ProgramData\FinDesk\logs\setup-server.log';
      Exit;
    end;

    LanInfoFile := ExpandConstant('{commonappdata}\FinDesk\server-lan-info.txt');
    if FileExists(LanInfoFile) and LoadStringsFromFile(LanInfoFile, LanLines) then
    begin
      DisplayUrls := '';
      for I := 0 to GetArrayLength(LanLines) - 1 do
      begin
        if Trim(LanLines[I]) <> '' then
        begin
          if DisplayUrls <> '' then
            DisplayUrls := DisplayUrls + #13#10;
          DisplayUrls := DisplayUrls + Trim(LanLines[I]);
        end;
      end;

      if DisplayUrls <> '' then
      begin
        WizardForm.FinishedLabel.Caption :=
          'FinDesk Server đã cài đặt thành công và Windows Service "LanAccountingServer" đang hoạt động.' + #13#10 + #13#10 +
          'Địa chỉ IP LAN của máy chủ (nhập địa chỉ này trên các máy trạm ClientSetup):' + #13#10 +
          DisplayUrls + #13#10 + #13#10 +
          'Tài khoản quản trị mặc định: admin / Admin@123 (khuyến nghị đổi mật khẩu sau khi đăng nhập).';
      end;
    end;
  end;
end;
