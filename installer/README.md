# FinDesk Installer & Release Packaging (`installer/`)

Thư mục này chứa toàn bộ script đóng gói bản phát hành Windows (`win-x64` self-contained) và bộ cài đặt Inno Setup 6 cho mô hình Máy chủ – Máy trạm mạng LAN:

* [build-release.ps1](build-release.ps1): Build tĩnh `accounting-web` (`dist/` -> `wwwroot/`), `dotnet publish` self-contained `.NET 10` cho `Accounting.Api` & `Accounting.DesktopShell`, tạo cấu hình `appsettings.json` riêng cho bản Server và Client, tùy chọn tải WebView2 Bootstrapper, tùy chọn cài Inno Setup 6 (`-InstallInnoSetup`) và biên dịch file `.exe` bằng `ISCC.exe`.
* [ServerSetup.iss](ServerSetup.iss): Script Inno Setup 6 xuất `Output/ServerSetup.exe`.
* [ClientSetup.iss](ClientSetup.iss): Script Inno Setup 6 xuất `Output/ClientSetup.exe`.
* [scripts/setup-server.ps1](scripts/setup-server.ps1): Cài đặt/khởi tạo PostgreSQL 16, database `findesk_prod`, chạy `Accounting.Api.exe --migrate-only`, đăng ký Windows Service `LanAccountingServer` (`Automatic` + auto-recovery), mở Windows Firewall Inbound TCP `5000` (`Private, Domain`) và xuất địa chỉ IP LAN. Toàn bộ nhật ký chạy được lưu tại `C:\ProgramData\FinDesk\logs\setup-server.log`.
* [scripts/uninstall-server.ps1](scripts/uninstall-server.ps1): Gỡ service `LanAccountingServer` và firewall rule khi gỡ cài đặt (bảo toàn DB và thư mục backup).
* [scripts/detect-lan-ip.ps1](scripts/detect-lan-ip.ps1): Dò địa chỉ IPv4 LAN khả dụng trên máy chủ.

---

## 1. Chuẩn bị Gói Offline (Tùy chọn nhưng Khuyến nghị)

Để `ServerSetup.exe` và `ClientSetup.exe` cài đặt được **offline 100%** trên máy Windows sạch không có Internet, đặt 2 file cài đặt gốc (đúng tên bên dưới) vào thư mục `installer\redist\`:

* `installer\redist\postgresql-16-windows-x64.exe` — Tải bản **PostgreSQL 16.x (Windows x86-64)** từ https://www.enterprisedb.com/downloads/postgres-postgresql-downloads (cần cho `ServerSetup.exe`).
* `installer\redist\MicrosoftEdgeWebview2Setup.exe` — Tải bản **Evergreen Standalone Installer (x64)** từ https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download-section rồi đổi tên thành `MicrosoftEdgeWebview2Setup.exe` (cần cho cả `ServerSetup.exe` & `ClientSetup.exe`).

*(Ghi chú: Trong `ServerSetup.iss` và `ClientSetup.iss` đã bật `nocompression` cho 2 file này vì bản thân bộ cài gốc đã được nén sẵn, giúp quá trình biên dịch và giải nén nhanh hơn nhiều.)*

---

## 2. Các Lệnh Build Bộ cài đặt (Chạy tại Gốc Repo)

### Lệnh chuẩn: Build toàn bộ từ đầu và xuất `.exe`
Build lại Frontend (`accounting-web`), Backend (`Accounting.Api`), Desktop (`Accounting.DesktopShell`) và biên dịch `ServerSetup.exe` + `ClientSetup.exe`:
```powershell
.\installer\build-release.ps1
```

### Build lần đầu trên máy chưa cài Inno Setup 6
Tự động cài Inno Setup 6 qua `winget` (`JRSoftware.InnoSetup`) nếu chưa có `ISCC.exe`, sau đó build và xuất `.exe`:
```powershell
.\installer\build-release.ps1 -InstallInnoSetup
```

### Build nhanh bỏ qua Frontend (khi chỉ sửa C# Backend / DesktopShell / Installer)
```powershell
.\installer\build-release.ps1 -SkipFrontend
```

### Chỉ biên dịch lại nhanh 2 file `.exe` từ `installer\staging\` sẵn có
Dùng khi chỉ chỉnh sửa `.iss` hoặc đã đặt thêm file vào `installer\redist\`:
```powershell
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
& $iscc .\installer\ServerSetup.iss
& $iscc .\installer\ClientSetup.iss
```

### Build staging trên CI (không cần Inno Setup 6)
```powershell
.\installer\build-release.ps1 -SkipInnoSetup
```

### Kết quả đầu ra
* `installer\Output\ServerSetup.exe` — Bộ cài đặt cho Máy chủ LAN.
* `installer\Output\ClientSetup.exe` — Bộ cài đặt nhẹ cho Máy trạm LAN.

---

## 3. Hành vi Gỡ cài đặt (Uninstall) & Bảo toàn Dữ liệu

* **Khi gỡ `FinDesk Server`:** Trình gỡ cài đặt dừng và xóa Windows Service `LanAccountingServer`, xóa rule Firewall cổng `5000` và xóa mã chương trình trong `{app}`.
* **Dữ liệu được giữ nguyên hoàn toàn:** PostgreSQL 16, database `findesk_prod`, role `findesk`, thư mục sao lưu `C:\ProgramData\FinDesk\Backups`, log hệ thống và cấu hình kết nối cục bộ `{app}\Api\appsettings.Local.json` **không bị xóa** để phòng tránh mất dữ liệu kế toán.
* *Lưu ý khi cài lại trên cùng máy chủ:* Nếu gỡ và cài lại vào cùng thư mục cũ, `setup-server.ps1` sẽ giữ lại `appsettings.Local.json` hiện có (chế độ nâng cấp an toàn). Nếu muốn khởi tạo cấu hình kết nối DB mới hoàn toàn, hãy xóa hoặc đổi tên `appsettings.Local.json` trước khi chạy lại bộ cài.
* **Khi gỡ `FinDesk Client`:** Chỉ gỡ ứng dụng `Accounting.DesktopShell` và shortcut; giữ lại cấu hình máy trạm trong `%LOCALAPPDATA%\FinDesk\` và WebView2 Runtime.
