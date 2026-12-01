# FinDesk Installer & Release Packaging (`installer/`)

Thư mục này chứa toàn bộ script đóng gói bản phát hành Windows (`win-x64` self-contained) và bộ cài đặt Inno Setup 6 cho mô hình Máy chủ – Máy trạm mạng LAN:

* [build-release.ps1](build-release.ps1): Build tĩnh `accounting-web` (`dist/` -> `wwwroot/`), `dotnet publish` self-contained `.NET 10` cho `Accounting.Api` & `Accounting.DesktopShell`, tạo cấu hình `appsettings.json` riêng cho bản Server và Client, tùy chọn tải WebView2 Bootstrapper và biên dịch file `.exe` bằng `ISCC.exe`.
* [ServerSetup.iss](ServerSetup.iss): Script Inno Setup 6 xuất `Output/ServerSetup.exe`.
* [ClientSetup.iss](ClientSetup.iss): Script Inno Setup 6 xuất `Output/ClientSetup.exe`.
* [scripts/setup-server.ps1](scripts/setup-server.ps1): Cài đặt/khởi tạo PostgreSQL 16, database `findesk_prod`, chạy `Accounting.Api.exe --migrate-only`, đăng ký Windows Service `LanAccountingServer` (`Automatic` + auto-recovery), mở Windows Firewall Inbound TCP `5000` (`Private, Domain`) và xuất địa chỉ IP LAN.
* [scripts/uninstall-server.ps1](scripts/uninstall-server.ps1): Gỡ service `LanAccountingServer` và firewall rule khi gỡ cài đặt (bảo toàn DB và thư mục backup).
* [scripts/detect-lan-ip.ps1](scripts/detect-lan-ip.ps1): Dò địa chỉ IPv4 LAN khả dụng trên máy chủ.

## Hướng dẫn Build Bộ cài Đầy đủ trên Máy Đóng gói

1. Cài đặt [Inno Setup 6](https://jrsoftware.org/isdl.php) (cần `ISCC.exe`).
2. *(Tùy chọn cho bản cài offline hoàn toàn)* Đặt bộ cài PostgreSQL 16 Windows x64 vào `installer\redist\postgresql-16-windows-x64.exe` (script `#ifexist` sẽ tự nhúng nếu tồn tại).
3. Chạy PowerShell tại gốc repo:
   ```powershell
   .\installer\build-release.ps1 -DownloadWebView2Bootstrapper
   ```
4. File cài đặt hoàn chỉnh sẽ được tạo tại:
   * `installer\Output\ServerSetup.exe`
   * `installer\Output\ClientSetup.exe`

Nếu máy CI chưa cài Inno Setup, có thể chạy `-SkipInnoSetup` để kiểm chứng toàn bộ bước build & đóng gói self-contained vào `installer\staging\`.
