# FinDesk Installer & Release Packaging (`installer/`)

Thư mục này chứa toàn bộ script đóng gói bản phát hành Windows (`win-x64` self-contained) và bộ cài đặt Inno Setup 6 cho mô hình Máy chủ – Máy trạm mạng LAN:

* [build-release.ps1](build-release.ps1): Build tĩnh `accounting-web` (`dist/` -> `wwwroot/`), `dotnet publish` self-contained `.NET 10` cho `Accounting.Api` & `Accounting.DesktopShell`, tạo cấu hình `appsettings.json` riêng cho bản Server và Client, tùy chọn tải WebView2 Bootstrapper, tùy chọn cài Inno Setup 6 (`-InstallInnoSetup`) và biên dịch file `.exe` bằng `ISCC.exe`.
* [ServerSetup.iss](ServerSetup.iss): Script Inno Setup 6 xuất `Output/ServerSetup.exe`.
* [ClientSetup.iss](ClientSetup.iss): Script Inno Setup 6 xuất `Output/ClientSetup.exe`.
* [scripts/setup-server.ps1](scripts/setup-server.ps1): Cài đặt/khởi tạo PostgreSQL 16, database `findesk_prod`, chạy `Accounting.Api.exe --migrate-only`, đăng ký Windows Service `LanAccountingServer` (`Automatic` + auto-recovery), mở Windows Firewall Inbound TCP `5000` (`Private, Domain`) và xuất địa chỉ IP LAN. Toàn bộ nhật ký chạy được lưu tại `C:\ProgramData\FinDesk\logs\setup-server.log`.
* [scripts/uninstall-server.ps1](scripts/uninstall-server.ps1): Gỡ service `LanAccountingServer` và firewall rule khi gỡ cài đặt (bảo toàn DB và thư mục backup).
* [scripts/detect-lan-ip.ps1](scripts/detect-lan-ip.ps1): Dò địa chỉ IPv4 LAN khả dụng trên máy chủ.

## Hướng dẫn Build Bộ cài Đầy đủ trên Máy Đóng gói

1. Cài đặt [Inno Setup 6](https://jrsoftware.org/isdl.php) (cần `ISCC.exe`), hoặc cài nhanh bằng `winget`:
   ```powershell
   winget install --id JRSoftware.InnoSetup -e
   ```
2. *(Tùy chọn cho bản cài offline hoàn toàn)* Đặt bộ cài PostgreSQL 16 Windows x64 vào `installer\redist\postgresql-16-windows-x64.exe` (script `#ifexist` sẽ tự nhúng nếu tồn tại).
3. Chạy PowerShell tại gốc repo:
   ```powershell
   .\installer\build-release.ps1 -DownloadWebView2Bootstrapper
   ```
   *(Hoặc thêm `-InstallInnoSetup` nếu muốn script tự cài Inno Setup 6 qua `winget` khi máy chưa có `ISCC.exe`.)*
4. File cài đặt hoàn chỉnh sẽ được tạo tại:
   * `installer\Output\ServerSetup.exe`
   * `installer\Output\ClientSetup.exe`

Nếu máy CI chưa cài Inno Setup, có thể chạy `-SkipInnoSetup` để kiểm chứng toàn bộ bước build & đóng gói self-contained vào `installer\staging\`.

## Hành vi Gỡ cài đặt (Uninstall) & Bảo toàn Dữ liệu

* **Khi gỡ `FinDesk Server`:** Trình gỡ cài đặt dừng và xóa Windows Service `LanAccountingServer`, xóa rule Firewall cổng `5000` và xóa mã chương trình trong `{app}`.
* **Dữ liệu được giữ nguyên hoàn toàn:** PostgreSQL 16, database `findesk_prod`, role `findesk`, thư mục sao lưu `C:\ProgramData\FinDesk\Backups`, log hệ thống và cấu hình kết nối cục bộ `{app}\Api\appsettings.Local.json` **không bị xóa** để phòng tránh mất dữ liệu kế toán.
* *Lưu ý khi cài lại trên cùng máy chủ:* Nếu gỡ và cài lại vào cùng thư mục cũ, `setup-server.ps1` sẽ giữ lại `appsettings.Local.json` hiện có (chế độ nâng cấp an toàn). Nếu muốn khởi tạo cấu hình kết nối DB mới hoàn toàn, hãy xóa hoặc đổi tên `appsettings.Local.json` trước khi chạy lại bộ cài.
* **Khi gỡ `FinDesk Client`:** Chỉ gỡ ứng dụng `Accounting.DesktopShell` và shortcut; giữ lại cấu hình máy trạm trong `%LOCALAPPDATA%\FinDesk\` và WebView2 Runtime.
