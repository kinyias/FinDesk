; FinDesk (LanAccountingSuite) — Client Workstation Installer (Inno Setup 6)
; Gói nhẹ cho máy trạm LAN: chỉ cài Accounting.DesktopShell + WebView2 Runtime Bootstrapper
; KHÔNG cài PostgreSQL, KHÔNG cài Windows Service. Lần mở đầu tiên tự hiện hộp thoại nhập IP Server LAN.

#define MyAppName "FinDesk Client"
#define MyAppShortName "FinDesk"
#ifndef MyAppVersion
#define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "FinDesk Accounting"
#define MyAppExeName "Accounting.DesktopShell.exe"

[Setup]
AppId={{8F6E872A-5A6C-4C10-9F53-0D7F4B1E2002}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\FinDesk Client
DefaultGroupName=FinDesk
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=Output
OutputBaseFilename=ClientSetup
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
; WPF DesktopShell Self-Contained (Mode = Client, IsConfigured = false -> tự bật dialog nhập IP Server)
Source: "staging\Client\App\*"; DestDir: "{app}\App"; Flags: ignoreversion recursesubdirs createallsubdirs

#ifndef SkipRedist
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Source: "redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: ignoreversion deleteafterinstall nocompression
#endif
#endif

[Icons]
Name: "{autoprograms}\{#MyAppShortName}\FinDesk (Máy trạm LAN)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"
Name: "{autodesktop}\FinDesk (Máy trạm LAN)"; Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Tasks: desktopicon

[Run]
#ifexist "redist\MicrosoftEdgeWebview2Setup.exe"
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; Check: NeedsWebView2Runtime; StatusMsg: "Đang cài đặt Microsoft Edge WebView2 Runtime..."
#endif
Filename: "{app}\App\{#MyAppExeName}"; WorkingDir: "{app}\App"; Description: "Mở FinDesk ngay để nhập địa chỉ IP Máy chủ LAN"; Flags: nowait postinstall skipifsilent

[Code]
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

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then
  begin
    WizardForm.FinishedLabel.Caption :=
      'Đã cài đặt FinDesk (Máy trạm LAN) hoàn tất.' + #13#10 + #13#10 +
      'Ở lần mở đầu tiên, FinDesk sẽ tự động hiển thị hộp thoại "Cấu hình Máy chủ LAN" ' +
      'để bạn nhập địa chỉ máy chủ (ví dụ: http://192.168.1.100:5000) và kiểm tra kết nối.';
  end;
end;
