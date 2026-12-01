# Tài liệu Triển khai & Xử lý Sự cố FinDesk LAN (Deployment & Troubleshooting Checklist)

Tài liệu hướng dẫn từng bước cài đặt hệ thống kế toán & bán hàng nội địa **FinDesk** (LanAccountingSuite) trên máy chủ và các máy trạm Windows trong mạng LAN doanh nghiệp, không phụ thuộc Internet.

---

## 1. Chuẩn bị Trước khi Cài đặt

### Yêu cầu phần cứng & hệ điều hành
* **Máy chủ (Server):** Windows 10/11 (64-bit) hoặc Windows Server 2019/2022, RAM khuyến nghị >= 8 GB, ổ cứng trống >= 20 GB (nên có thêm ổ đĩa thứ 2 / NAS / Google Drive hoặc OneDrive đồng bộ thư mục backup).
* **Máy trạm (Client):** Windows 10/11 (64-bit), RAM >= 4 GB, kết nối cùng mạng LAN (dây hoặc Wi-Fi nội bộ).
* **Gói phần mềm:** `ServerSetup.exe` cho 1 máy chủ trung tâm; `ClientSetup.exe` cho các máy trạm bán hàng / kế toán phụ.

### Tài khoản mặc định sau khi cài đặt lần đầu
* Tài khoản quản trị: `admin` / `Admin@123` (bắt buộc đổi mật khẩu trong mục **Thiết lập -> Người dùng & Phân quyền** ngay sau lần đăng nhập đầu tiên).

---

## 2. Đặt Địa chỉ IP LAN Tĩnh cho Máy chủ (Bắt buộc)

Nếu máy chủ dùng IP động (DHCP), mỗi lần khởi động lại modem/router có thể bị đổi IP khiến các máy trạm mất kết nối. Thực hiện một trong hai cách sau:

### Cách A: Khuyến nghị — Gán cố định trên Router (DHCP Reservation)
1. Đăng nhập trang quản trị Router/Modem doanh nghiệp (thường là `192.168.1.1` hoặc `192.168.0.1`).
2. Vào mục **DHCP Reservation / Static Lease**, chọn địa chỉ MAC của card mạng máy chủ và gắn cố định thành `192.168.1.100` (hoặc IP tương ứng dải LAN hiện tại).

### Cách B: Đặt IP tĩnh trực tiếp trên Windows 10/11
1. Mở **Settings -> Network & internet -> Ethernet** (hoặc **Wi-Fi** nếu máy chủ nối Wi-Fi) -> bấm **Properties**.
2. Kiểm tra mục **Network profile type** đang chọn **Private network** (Rất quan trọng để Firewall LAN cho phép truy cập).
3. Tại mục **IP assignment**, bấm **Edit -> Manual -> Bật IPv4**:
   * **IP address:** `192.168.1.100` (trùng lớp mạng với Router, tránh dải DHCP đang cấp).
   * **Subnet mask / Prefix length:** `255.255.255.0` (hoặc Prefix `24`).
   * **Gateway:** IP của Router (ví dụ `192.168.1.1`).
   * **Preferred DNS:** `192.168.1.1` (và `8.8.8.8` làm dự phòng nếu có Internet).
4. Bấm **Save**.

---

## 3. Quy trình Cài đặt Bộ cài `ServerSetup.exe` & `ClientSetup.exe`

### Trên Máy chủ (Server — 1 máy duy nhất)
1. Chạy `ServerSetup.exe` với quyền Administrator.
2. Nhập mật khẩu quản trị PostgreSQL (`postgres`) và mật khẩu dữ liệu `findesk` ở màn hình cấu hình Database.
3. Bộ cài tự động thực hiện:
   * Cài đặt **WebView2 Runtime** (nếu máy chưa có).
   * Kiểm tra hoặc cài đặt **PostgreSQL 16** silent, khởi tạo database `findesk_prod` & user `findesk`.
   * Chạy EF Core Migration (`Accounting.Api.exe --migrate-only`) và seed phân quyền gốc.
   * Đăng ký & khởi động Windows Service **`LanAccountingServer`** (`Automatic`, tự restart sau 5s/15s/30s nếu gặp lỗi).
   * Thêm Windows Firewall Inbound Rule mở cổng TCP **`5000`** **chỉ cho profile `Private` và `Domain`** (chặn `Public`).
4. Ở màn hình hoàn tất, ghi lại địa chỉ truy cập LAN hiển thị (ví dụ `http://192.168.1.100:5000`).

### Trên Máy trạm LAN (Client — nhiều máy)
1. Chạy `ClientSetup.exe` (chỉ cài `Accounting.DesktopShell` + WebView2 Runtime, không cài PostgreSQL hay Windows Service).
2. Khi mở FinDesk lần đầu, hộp thoại **Cấu hình Máy chủ LAN** sẽ tự động mở ra -> chọn **Máy trạm (Client Mode)** -> nhập `http://192.168.1.100:5000` -> bấm **Kiểm tra kết nối** -> thấy báo xanh **Kết nối thành công** -> bấm **Lưu cấu hình**.
3. *Mẹo nhanh:* Từ điện thoại hoặc trình duyệt bất kỳ trong mạng LAN cũng có thể mở trực tiếp `http://192.168.1.100:5000` để truy cập giao diện Web.

---

## 4. Xử lý Sự cố Thường gặp (Troubleshooting Checklist)

### 4.1. Máy trạm không kết nối được tới máy chủ (`Quá thời gian chờ / Connection Refused`)
1. **Kiểm tra trên máy chủ Windows Service đang chạy chưa:**
   * Mở `services.msc`, tìm **`LanAccountingServer`** (hoặc FinDesk Accounting LAN Server) -> đảm bảo trạng thái là **Running**, Startup Type là **Automatic**.
   * Kiểm tra trực tiếp trên máy chủ bằng PowerShell:
     ```powershell
     Invoke-RestMethod http://localhost:5000/api/health
     ```
2. **Kiểm tra Firewall Profile bị nhận nhầm sang `Public`:**
   * Windows thường đặt mạng LAN mới là `Public` khiến rule cổng `5000` (chỉ mở cho `Private/Domain`) tự động chặn máy trạm.
   * Chuyển mạng máy chủ sang `Private` bằng PowerShell (Admin):
     ```powershell
     Get-NetConnectionProfile | Set-NetConnectionProfile -NetworkCategory Private
     ```
   * Kiểm tra rule tường lửa cổng 5000:
     ```powershell
     Get-NetFirewallRule -DisplayName "*FinDesk*" | Format-Table DisplayName, Enabled, Profile, Action
     ```
3. **Kiểm tra phần mềm Antivirus bên thứ ba:** Nếu máy chủ có Kaspersky / Bkav / ESET bật Firewall riêng, cần cho phép cổng Inbound TCP `5000` trong mạng nội bộ.

### 4.2. Lỗi `Couldn't find a compatible Webview2 Runtime installation`
* Nguyên nhân: Máy Windows sạch chưa cài Microsoft Edge WebView2 Runtime hoặc biến môi trường/registry cũ bị lệch phiên bản sau khi Edge tự cập nhật.
* Cách xử lý:
  1. Tải hoặc chạy file `MicrosoftEdgeWebview2Setup.exe` (WebView2 Evergreen Standalone / Bootstrapper) với quyền Administrator.
  2. Bấm nút **Thử kết nối lại** trên màn hình FinDesk hoặc khởi động lại ứng dụng (FinDesk từ bản Sprint 12 đã tích hợp tự dò thư mục runtime từ Registry, `EdgeWebView\Application` và `Edge\Application`).

### 4.3. Đổi Máy in mặc định & Cấu hình In Kép (A4 / A5 / K80)
1. Cài driver máy in nhiệt (K80) và máy in văn phòng (A4/A5) trên từng máy trạm cần in; đặt tên máy in ngắn gọn, không dấu nếu cần chia sẻ qua LAN.
2. In thử 1 trang từ Windows (`Printer Properties -> Print Test Page`) để bảo đảm máy in hoạt động bình thường.
3. Trong FinDesk Desktop, vào **Thiết lập -> Máy in & Khổ giấy**:
   * **Mẫu 1 — Phiếu giao hàng (không giá/nợ):** chọn máy in kho và khổ giấy `A5` hoặc `K80`.
   * **Mẫu 2 — Phiếu tính tiền / Hóa đơn (đủ giá & công nợ):** chọn máy in quầy thu ngân và khổ giấy `A4` / `A5` / `K80`.
   * Nhấn **Lưu cấu hình**. Khi bán hàng nhấn **`F9`**, FinDesk sẽ in im lặng 2 mẫu song song tới đúng 2 máy in cục bộ của máy trạm đó.

---

## 5. Quy trình Sao lưu & Khôi phục Dữ liệu khi Thay Máy chủ (Disaster Recovery)

### Kiểm tra Sao lưu Hằng ngày
* Mặc định lúc **`22:00`** hằng ngày, `LanAccountingServer` chạy `pg_dump -Fc`, nén thành `.zip` kèm `metadata.json` vào thư mục chính (mặc định `C:\ProgramData\FinDesk\Backups`), tự động đồng bộ sang thư mục phụ (ổ đĩa thứ 2 / NAS / Google Drive hoặc OneDrive) và giữ vòng xoay **30 ngày**.
* Admin có thể tạo bản sao lưu tức thời bất kỳ lúc nào tại **Thiết lập -> Sao lưu & Phục hồi DB -> Sao lưu ngay**.

### Khôi phục khi Hỏng ổ cứng hoặc Đổi Máy chủ Mới
1. Cài đặt **`ServerSetup.exe`** trên máy chủ mới (tương tự Bước 3).
2. Chuẩn bị file sao lưu `.zip` gần nhất lấy từ thư mục đồng bộ phụ (ổ đĩa thứ 2 / NAS / Google Drive / OneDrive), chép vào thư mục sao lưu chính trên máy chủ mới (mặc định `C:\ProgramData\FinDesk\Backups`).
3. Đăng nhập FinDesk trên máy chủ mới với tài khoản **Admin** -> vào **Thiết lập -> Sao lưu & Phục hồi DB** -> bấm **Khôi phục** ở dòng bản sao lưu mới nhất -> xác nhận.
   * Hệ thống tự bật chế độ bảo trì `503`, ngắt các kết nối active tới database, chạy `pg_restore --clean --if-exists --no-owner --no-privileges`, kiểm tra lại schema và ghi Audit Log khôi phục.
4. Nếu máy chủ mới đổi IP LAN (ví dụ từ `.100` sang `.105`), vào hộp thoại **Cấu hình Máy chủ LAN** trên các máy trạm để cập nhật lại IP mới.
5. *(Dự phòng CLI khi không vào được Web UI):* Giải nén file `database.dump` bên trong `.zip` và chạy:
   ```powershell
   $env:PGPASSWORD = "<mật_khẩu_postgres>"
   & "C:\Program Files\PostgreSQL\16\bin\pg_restore.exe" -h localhost -p 5432 -U findesk -d findesk_prod --clean --if-exists --no-owner --no-privileges "C:\Temp\database.dump"
   Restart-Service LanAccountingServer
   ```
