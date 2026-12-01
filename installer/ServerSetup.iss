; FinDesk (LanAccountingSuite) — Server All-in-One Installer (Inno Setup 6)
; Bao gồm: Accounting.Api (Windows Service LanAccountingServer) + accounting-web (wwwroot)
;          Accounting.DesktopShell (Mode=Server) + PostgreSQL 16 Silent Setup + WebView2 Runtime

#define MyAppName "FinDesk Server"
#define MyAppShortName "FinDesk"
#define MyAppVersion "1.0.0"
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
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartIfNeededByRun=no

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

; Redistributables tùy chọn (nhúng tự động nếu đặt trong installer\redist\)
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Source: "redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: ignoreversion deleteafterinstall
#endif
#ifexist "redist\postgresql-16-windows-x64.exe"
Source: "redist\postgresql-16-windows-x64.exe"; DestDir: "{app}\redist"; Flags: ignoreversion
#endif

[Icons]
Name: "{autoprograms}\{#MyAppShortName}\FinDesk (Máy chủ)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"
Name: "{autodesktop}\FinDesk (Máy chủ)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Tasks: desktopicon

[Run]
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; Check: NeedsWebView2Runtime; StatusMsg: "Đang cài đặt Microsoft Edge WebView2 Runtime..."
#endif
Filename: "powershell.exe"; Parameters: "{code:GetSetupServerArgs}"; Flags: runhidden waituntilterminated; StatusMsg: "Đang cấu hình PostgreSQL, khởi tạo dữ liệu, Windows Service và Firewall LAN (TCP 5000)..."
Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Description: "Mở ứng dụng FinDesk ngay sau khi hoàn tất"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\scripts\uninstall-server.ps1"" -ApiPort 5000"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveFinDeskServerService"

[Code]
var
  DbConfigPage: TInputQueryWizardPage;

procedure InitializeWizard;
begin
  DbConfigPage := CreateInputQueryPage(
    wpSelectDir,
    'Cấu hình Cơ sở dữ liệu PostgreSQL',
    'Thiết lập kết nối PostgreSQL 16 cục bộ cho máy chủ LAN FinDesk',
    'Nếu máy chủ đã cài sẵn PostgreSQL, nhập đúng mật khẩu user postgres bên dưới. ' +
    'Nếu chưa cài PostgreSQL, bộ cài sẽ tự động cài đặt mới với mật khẩu này.'
  );
  DbConfigPage.Add('Mật khẩu quản trị PostgreSQL (user postgres):', True);
  DbConfigPage.Add('Mật khẩu tài khoản dữ liệu FinDesk (findesk):', True);
  DbConfigPage.Values[0] := 'postgres_admin_change_me';
  DbConfigPage.Values[1] := 'FinDesk_Lan_2026!';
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

function EscapePsSingleQuote(const Value: String): String;
begin
  Result := Value;
  StringChangeEx(Result, '''', '''''', True);
end;

function GetSetupServerArgs(Param: String): String;
var
  InstallDir, RedistDir, PgPass, AppPass: String;
begin
  InstallDir := ExpandConstant('{app}');
  RedistDir := ExpandConstant('{app}\redist');
  PgPass := EscapePsSingleQuote(DbConfigPage.Values[0]);
  AppPass := EscapePsSingleQuote(DbConfigPage.Values[1]);

  Result := '-NoProfile -ExecutionPolicy Bypass -Command "& ''' +
    InstallDir + '\scripts\setup-server.ps1'' -InstallDir ''' + InstallDir +
    ''' -PgSuperPassword ''' + PgPass +
    ''' -AppDbPassword ''' + AppPass +
    ''' -RedistDir ''' + RedistDir + '''"';
end;

procedure CurPageChanged(CurPageID: Integer);
var
  LanInfoFile: String;
  LanUrls: AnsiString;
  DisplayUrls: String;
begin
  if CurPageID = wpFinished then
  begin
    LanInfoFile := ExpandConstant('{commonappdata}\FinDesk\server-lan-info.txt');
    if FileExists(LanInfoFile) and LoadStringFromFile(LanInfoFile, LanUrls) then
    begin
      DisplayUrls := Trim(String(LanUrls));
      WizardForm.FinishedLabel.Caption :=
        'FinDesk Server đã cài đặt thành công và Windows Service "LanAccountingServer" đang hoạt động.' + #13#10 + #13#10 +
        'Địa chỉ IP LAN của máy chủ (nhập địa chỉ này trên các máy trạm ClientSetup):' + #13#10 +
        DisplayUrls + #13#10 + #13#10 +
        'Tài khoản quản trị mặc định: admin / Admin@123 (khuyến nghị đổi mật khẩu sau khi đăng nhập).';
    end;
  end;
end;
